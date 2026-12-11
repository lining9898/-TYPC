using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;

namespace CadDrawingNumber;

public sealed class BeamSectionCommands
{
    private const string ResultLayer = "梁截面校审_结果";
    private const string ResultApp = "BeamSectionReview";
    private static double _unitsPerMillimeter = 1;
    private static double _maxWidth = 1500;
    private static double _tolerance = 1;

    internal sealed class WindowSelectionStats
    {
        internal int Visited;
        internal int FilteredByType;
        internal int ExtentsFailed;
        internal int Inserts;
    }

    private static readonly HashSet<string> ReadableDxfNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "LINE", "LWPOLYLINE", "POLYLINE", "LEADER", "TEXT", "MTEXT", "MULTILEADER", "INSERT"
    };

    // Crossing-window selection depends on what is currently displayed and can
    // miss entities outside the screen. Walk the current space instead and use
    // the geometric extents, which are independent of the view.
    private static ObjectId[] SelectWindowIds(Database database, BeamReviewWindow window,
        out WindowSelectionStats stats)
    {
        stats = new WindowSelectionStats();
        var ids = new List<ObjectId>();
        using var transaction = database.TransactionManager.StartOpenCloseTransaction();
        var space = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForRead);
        foreach (ObjectId id in space)
        {
            stats.Visited++;
            string dxf;
            try { dxf = id.ObjectClass?.DxfName ?? string.Empty; }
            catch (Autodesk.AutoCAD.Runtime.Exception) { dxf = string.Empty; }
            if (!ReadableDxfNames.Contains(dxf))
            {
                stats.FilteredByType++;
                continue;
            }
            if (transaction.GetObject(id, OpenMode.ForRead) is not Entity entity)
            {
                stats.FilteredByType++;
                continue;
            }
            if (entity is BlockReference) stats.Inserts++;
            try
            {
                if (!window.Intersects(entity.GeometricExtents))
                    continue;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                stats.ExtentsFailed++;
                continue;
            }
            catch (System.Exception)
            {
                stats.ExtentsFailed++;
                continue;
            }
            ids.Add(id);
        }
        return ids.ToArray();
    }

    [CommandMethod("LJJS", CommandFlags.Modal)]
    [CommandMethod("BEAMSECTIONCHECK", CommandFlags.Modal)]
    public void Check()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null)
            return;
        var editor = doc.Editor;
        var database = doc.Database;
        try
        {
            LoadSettings(database, editor);
            HashSet<ObjectId>? beamLayers;
            HashSet<ObjectId>? labelLayers;
            HashSet<ObjectId>? supportLayers;
            BeamReviewWindow window;
            using (var preview = new BeamLayerPreview(database, editor))
            {
                beamLayers = BeamReviewSelection.PickLayers(editor, database, preview, beamEdges: true);
                if (beamLayers == null)
                    return;
                labelLayers = BeamReviewSelection.PickLayers(editor, database, preview, beamEdges: false);
                if (labelLayers == null)
                    return;
                supportLayers = BeamReviewSelection.PickLayers(editor, database, preview, beamEdges: true, supports: true);
                if (supportLayers == null)
                    return;

                var first = editor.GetPoint("\n指定校审范围的第一个角点: ");
                if (first.Status != PromptStatus.OK)
                    return;
                var second = editor.GetCorner("\n指定校审范围的另一个角点: ", first.Value);
                if (second.Status != PromptStatus.OK)
                    return;
                window = new BeamReviewWindow(first.Value, second.Value, editor.CurrentUserCoordinateSystem);
            }
            if (window.Lower.X == window.Upper.X || window.Lower.Y == window.Upper.Y)
            {
                editor.WriteMessage("\n框选区域需要有宽度和高度。");
                return;
            }

            ObjectId[] picked = SelectWindowIds(database, window, out var selectionStats);
            if (picked.Length == 0)
            {
                editor.WriteMessage("\n框选范围内未找到可读取的图元。");
                return;
            }

            BeamReviewSelection scope;
            using (var transaction = database.TransactionManager.StartOpenCloseTransaction())
            {
                scope = new BeamReviewSelection(transaction, window, beamLayers, labelLayers, supportLayers);
                scope.Read(picked);
            }
            editor.WriteMessage(
                $"\n框内识别到直线梁边段 {scope.Edges.Count} 个、引线路径 {scope.LeaderStrokes.Count} 条、矩形截面标注 {scope.Labels.Count} 条。" +
                $"支座轮廓 {scope.Supports.Count} 个，跳过非凸支座 {scope.SkippedSupports} 个。" +
                $"同层未识别文字 {scope.UnreadLabels} 条，跳过弧段 {scope.SkippedArcs} 个。");
            WriteDiagnostics(editor, selectionStats, scope);
            if (scope.Labels.Count == 0)
                return;

            int passed = 0;
            int differences = 0;
            int unresolved = 0;
            int covered = 0;
            var markers = new List<Marker>();
            double maxWidth = _maxWidth * _unitsPerMillimeter;
            var located = new Dictionary<SectionLabel, WidthResult>();
            foreach (var item in scope.Labels)
            {
                try { located.Add(item, LocateLabel(scope, item, maxWidth)); }
                catch (System.Exception error)
                {
                    located.Add(item, new WidthResult(WidthStatus.NoPair,
                        detail: $"定位异常 {error.Message}"));
                }
            }
            var adoptedLocals = new HashSet<SectionLabel>();
            foreach (var label in scope.Labels)
            {
                if (label.Id.Length == 0)
                    continue;
                string name = $"{label.Id} {label.Size}";
                try
                {
                    Point3d origin = new(label.X, label.Y, 0);
                    WidthResult result = located[label];
                    if (result.Status != WidthStatus.Measured)
                    {
                        unresolved++;
                        string reason = result.Status == WidthStatus.Ambiguous
                            ? "附近有多组候选梁边，无法唯一归属"
                            : result.Detail.Length > 0 ? result.Detail
                            : !label.HasExplicitLeader
                                ? "未找到能唯一定位梁边的引线，请核对引线图层与框选范围"
                                : "没有找到能唯一归属的梁边或引线";
                        markers.Add(new Marker(origin, label, 30, $"{name}  梁宽待核：{reason}"));
                        continue;
                    }
                    ReviewSpans(scope, label, result, located, maxWidth, markers,
                        ref passed, ref differences, ref unresolved, ref covered, adoptedLocals);
                }
                catch (System.Exception error)
                {
                    unresolved++;
                    markers.Add(new Marker(new Point3d(label.X, label.Y, 0), label, 30,
                        $"{name}  梁宽待核：处理异常 {error.Message}"));
                }
            }
            // A local size already used by a central callout's span is counted
            // there; only the remaining local labels are checked here.
            foreach (var label in scope.Labels)
            {
                if (label.Id.Length != 0 || adoptedLocals.Contains(label))
                    continue;
                string name = $"原位 {label.Size}";
                try
                {
                    WidthResult result = located[label];
                    Point3d anchor = new(result.X, result.Y, 0);
                    if (result.Status != WidthStatus.Measured)
                    {
                        unresolved++;
                        string reason = result.Status == WidthStatus.Ambiguous
                            ? "附近有多组候选梁边，无法唯一归属"
                            : result.Detail.Length > 0 ? result.Detail
                            : "没有找到能唯一归属的梁边或引线";
                        markers.Add(new Marker(anchor, label, 30, $"{name}  梁宽待核：{reason}"));
                        continue;
                    }
                    double width = result.Width / _unitsPerMillimeter;
                    if (Math.Abs(width - (double)label.Width) <= _tolerance + 1e-8)
                    {
                        passed++;
                        continue;
                    }
                    differences++;
                    markers.Add(new Marker(anchor, label, 1,
                        $"{name}  梁宽不一致：图面 {width:0.##} mm / 标注 {label.Width:0.##} mm"));
                }
                catch (System.Exception error)
                {
                    unresolved++;
                    markers.Add(new Marker(new Point3d(label.X, label.Y, 0), label, 30,
                        $"{name}  梁宽待核：处理异常 {error.Message}"));
                }
            }

            bool layerUnlocked = WriteMarkers(database, markers, window);
            if (layerUnlocked)
                editor.WriteMessage("\n结果图层原为锁定状态，已临时解锁写入并恢复。");
            editor.Regen();
            foreach (var marker in markers)
                editor.WriteMessage($"\n{marker.Text}  ({marker.Point.X:0.##}, {marker.Point.Y:0.##})");
            editor.WriteMessage($"\n梁宽校审完成（含逐跨检查项）：一致 {passed} 项，不一致 {differences} 项，待复核 {unresolved} 项；原位覆盖集中值 {covered} 跨。");
        }
        catch (System.Exception error)
        {
            editor.WriteMessage($"\n梁截面校审中止：{error.Message}");
        }
    }

    // Width-only review: compare the section size written in the drawing with
    // the measured distance between the two beam edge lines. No span count,
    // support outline or leader endpoint is required, and labels that cannot be
    // located are reported on the command line instead of cluttering the drawing.
    [CommandMethod("LJKZ", CommandFlags.Modal)]
    [CommandMethod("BEAMWIDTHCHECK", CommandFlags.Modal)]
    public void CheckWidthOnly()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null)
            return;
        var editor = doc.Editor;
        var database = doc.Database;
        try
        {
            LoadSettings(database, editor);
            HashSet<ObjectId>? beamLayers;
            HashSet<ObjectId>? labelLayers;
            BeamReviewWindow window;
            using (var preview = new BeamLayerPreview(database, editor))
            {
                beamLayers = BeamReviewSelection.PickLayers(editor, database, preview, beamEdges: true);
                if (beamLayers == null)
                    return;
                labelLayers = BeamReviewSelection.PickLayers(editor, database, preview, beamEdges: false);
                if (labelLayers == null)
                    return;

                var first = editor.GetPoint("\n指定梁宽校审范围的第一个角点: ");
                if (first.Status != PromptStatus.OK)
                    return;
                var second = editor.GetCorner("\n指定梁宽校审范围的另一个角点: ", first.Value);
                if (second.Status != PromptStatus.OK)
                    return;
                window = new BeamReviewWindow(first.Value, second.Value, editor.CurrentUserCoordinateSystem);
            }
            if (window.Lower.X == window.Upper.X || window.Lower.Y == window.Upper.Y)
            {
                editor.WriteMessage("\n框选区域需要有宽度和高度。");
                return;
            }

            ObjectId[] picked = SelectWindowIds(database, window, out var selectionStats);
            if (picked.Length == 0)
            {
                editor.WriteMessage("\n框选范围内未找到可读取的图元。");
                return;
            }

            BeamReviewSelection scope;
            using (var transaction = database.TransactionManager.StartOpenCloseTransaction())
            {
                scope = new BeamReviewSelection(transaction, window, beamLayers, labelLayers, new HashSet<ObjectId>());
                scope.Read(picked);
            }
            editor.WriteMessage(
                $"\n框内识别到直线梁边段 {scope.Edges.Count} 个、截面标注 {scope.Labels.Count} 条。");
            WriteDiagnostics(editor, selectionStats, scope);
            if (scope.Labels.Count == 0)
                return;

            double maxWidth = _maxWidth * _unitsPerMillimeter;
            int passed = 0, differences = 0, unresolved = 0;
            var markers = new List<Marker>();
            var unresolvedNotes = new List<string>();
            foreach (var label in scope.Labels)
            {
                string name = label.Id.Length == 0 ? $"原位 {label.Size}" : $"{label.Id} {label.Size}";
                try
                {
                WidthResult result = LocateLabel(scope, label, maxWidth);
                string? diagnostic = null;
                if (result.Status == WidthStatus.Ambiguous)
                {
                    diagnostic = "附近有多组候选梁边，无法唯一归属";
                }
                else if (result.Status == WidthStatus.NoPair)
                {
                    if (label.Id.Length > 0)
                    {
                        // A centralized callout without a usable leader must never be
                        // silently assigned to a nearby beam.
                        diagnostic = result.Detail.Length > 0
                            ? result.Detail
                            : "集中标注没有可靠引线，不与附近梁自动匹配";
                    }
                    else
                    {
                        Point3d center = label.Bounds is Extents3d box
                            ? new Point3d((box.MinPoint.X + box.MaxPoint.X) / 2,
                                          (box.MinPoint.Y + box.MaxPoint.Y) / 2, 0)
                            : new Point3d(label.X, label.Y, 0);
                        WidthResult fallback = PlanWidth.Locate(scope.Edges, center.X, center.Y,
                            label.AxisX, label.AxisY, maxWidth, label.TextHeight);
                        if (fallback.Status == WidthStatus.Measured)
                        {
                            result = fallback;
                        }
                        else if (fallback.Status == WidthStatus.Ambiguous)
                        {
                            diagnostic = "附近有多组候选梁边，无法唯一归属";
                        }
                        else
                        {
                            // A looser direction match is only a hint: report it,
                            // but never turn it into a pass/fail width result.
                            WidthResult relaxed = PlanWidth.Locate(scope.Edges, center.X, center.Y,
                                label.AxisX, label.AxisY, maxWidth, label.TextHeight, maxWidth, 0.26);
                            diagnostic = relaxed.Status == WidthStatus.Measured
                                ? "方向宽松匹配，需人工确认"
                                : "附近未找到成对梁边";
                        }
                    }
                }
                if (result.Status != WidthStatus.Measured)
                {
                    unresolved++;
                    unresolvedNotes.Add($"{name}：{diagnostic ?? (result.Detail.Length > 0 ? result.Detail : "附近未找到成对梁边")}");
                    continue;
                }
                double width = result.Width / _unitsPerMillimeter;
                if (Math.Abs(width - (double)label.Width) <= _tolerance + 1e-8)
                {
                    passed++;
                    continue;
                }
                differences++;
                markers.Add(new Marker(new Point3d(result.X, result.Y, 0), label, 1,
                    $"{name} 梁宽不一致：图面 {width:0.##} mm / 标注 {label.Width:0.##} mm", true));
                }
                catch (System.Exception error)
                {
                    unresolved++;
                    unresolvedNotes.Add($"{name}：处理异常 {error.Message}");
                }
            }
            bool layerUnlocked = WriteMarkers(database, markers, window);
            if (layerUnlocked)
                editor.WriteMessage("\n结果图层原为锁定状态，已临时解锁写入并恢复。");
            editor.Regen();
            foreach (string note in unresolvedNotes)
                editor.WriteMessage($"\n未定位，{note}");
            editor.WriteMessage(
                $"\n梁宽校审完成：一致 {passed} 项，不一致 {differences} 项，未定位 {unresolved} 项（未定位项不在图面标记）。");
        }
        catch (System.Exception error)
        {
            editor.WriteMessage($"\n梁宽校审中止：{error.Message}");
        }
    }

    [CommandMethod("LJJSSZ", CommandFlags.Modal)]
    public void Settings()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null)
            return;
        var editor = doc.Editor;
        LoadSettings(doc.Database, editor);
        var units = ReadNumber(editor, "每毫米对应的图纸单位数", _unitsPerMillimeter, allowZero: false);
        if (units.Status != PromptStatus.OK)
            return;
        var width = ReadNumber(editor, "用于找边的最大梁宽（毫米）", _maxWidth, allowZero: false);
        if (width.Status != PromptStatus.OK)
            return;
        var tolerance = ReadNumber(editor, "梁宽允许差（毫米）", _tolerance, allowZero: true);
        if (tolerance.Status != PromptStatus.OK)
            return;
        _unitsPerMillimeter = units.Value;
        _maxWidth = width.Value;
        _tolerance = tolerance.Value;
        SaveSettings(doc.Database);
        editor.WriteMessage("\n已更新梁截面校审设置，并保存到当前图纸。");
    }

    [CommandMethod("LJJSQC", CommandFlags.Modal)]
    [CommandMethod("BEAMSECTIONCLEAR", CommandFlags.Modal)]
    public void Clear()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null)
            return;
        try
        {
            bool wasLocked = false;
            using (var transaction = doc.Database.TransactionManager.StartTransaction())
            {
                RegisterMarkers(doc.Database, transaction);
                var layers = (LayerTable)transaction.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);
                var resultLayer = (LayerTableRecord)transaction.GetObject(layers[ResultLayer], OpenMode.ForRead);
                wasLocked = resultLayer.IsLocked;
                if (wasLocked)
                {
                    resultLayer.UpgradeOpen();
                    resultLayer.IsLocked = false;
                }
                var space = (BlockTableRecord)transaction.GetObject(doc.Database.CurrentSpaceId, OpenMode.ForRead);
                RemoveMarkers(transaction, space, null);
                if (wasLocked)
                    resultLayer.IsLocked = true;
                transaction.Commit();
            }
            doc.Editor.Regen();
            doc.Editor.WriteMessage("\n已清除当前空间的梁截面校审标记。");
            if (wasLocked)
                doc.Editor.WriteMessage("\n结果图层原为锁定状态，已临时解锁并在清除后恢复。");
        }
        catch (System.Exception error)
        {
            doc.Editor.WriteMessage($"\n清除校审标记中止：{error.Message}");
        }
    }


    private static WidthResult LocateLabel(BeamReviewSelection scope, SectionLabel label, double maxWidth)
    {
        if (label.HasExplicitLeader)
            return double.IsNaN(label.AnchorX) ? new WidthResult(WidthStatus.NoPair) :
                PlanWidth.Check(scope.Edges, label.AnchorX, label.AnchorY, maxWidth);

        double x = label.X, y = label.Y;
        if (label.Bounds is Extents3d bounds)
        {
            x = (bounds.MinPoint.X + bounds.MaxPoint.X) / 2;
            y = (bounds.MinPoint.Y + bounds.MaxPoint.Y) / 2;
        }

        if (label.Id.Length > 0)
        {
            var text = label.TextRegion ?? (label.Bounds is Extents3d box
                ? new AnnotationBox(box.MinPoint.X, box.MinPoint.Y, box.MaxPoint.X, box.MaxPoint.Y)
                : new AnnotationBox(label.X, label.Y, label.X, label.Y));
            WidthResult linked = LeaderWidth.Locate(scope.Edges, scope.LeaderStrokes,
                text, label.AxisX, label.AxisY, label.TextHeight, maxWidth);
            // A central callout can be far from its beam. Missing/unusable
            // leaders must not silently fall back to an unrelated nearby beam.
            return linked;
        }
        return PlanWidth.Locate(scope.Edges, x, y, label.AxisX, label.AxisY, maxWidth, label.TextHeight);
    }

    private static void ReviewSpans(BeamReviewSelection scope, SectionLabel label, WidthResult anchor,
        Dictionary<SectionLabel, WidthResult> located, double maxWidth, List<Marker> markers,
        ref int passed, ref int differences, ref int unresolved, ref int covered,
        HashSet<SectionLabel> adoptedLocals)
    {
        var trace = SpanWidth.Trace(scope.Edges, scope.Supports, anchor, maxWidth, 0.1 * _unitsPerMillimeter);
        string name = $"{label.Id} {label.Size}";
        if (label.SpanCount < 1)
        {
            unresolved++;
            markers.Add(new Marker(new Point3d(anchor.X, anchor.Y, 0), label, 30,
                $"{name} 梁宽待核：未识别集中标注跨数，不能确定整梁适用范围"));
            return;
        }
        if (trace.Spans.Count == 0 || label.SpanCount > 1 && trace.Spans.Count != label.SpanCount)
        {
            var ranges = new List<string>();
            foreach (var span in trace.Spans)
                ranges.Add($"({span.Low:0.##}~{span.High:0.##})");
            unresolved++;
            markers.Add(new Marker(new Point3d(anchor.X, anchor.Y, 0), label, 30,
                $"{name} 梁宽待核：标注 {label.SpanCount} 跨，图面可追踪 {trace.Spans.Count} 跨；" +
                $"追踪跨度 [{string.Join("，", ranges)}]；跳过无效支座 {scope.SkippedSupports} 个；请补选支座轮廓并框入整根梁"));
            return;
        }
        if (label.SpanCount <= 1 &&
            (trace.AnchorSpan < 0 || trace.AnchorSpan >= trace.Spans.Count))
        {
            unresolved++;
            markers.Add(new Marker(new Point3d(anchor.X, anchor.Y, 0), label, 30,
                $"{name} 梁宽待核：未能确定标注所在跨"));
            return;
        }
        var spans = label.SpanCount <= 1
            ? new List<BeamSpan> { trace.Spans[trace.AnchorSpan] } : trace.Spans;
        foreach (var other in located)
            if (other.Key.Id.Length > 0 && !ReferenceEquals(other.Key, label) &&
                (other.Key.Id != label.Id || other.Key.Width != label.Width ||
                 other.Key.SpanCount != label.SpanCount || other.Key.EndCode != label.EndCode))
                foreach (var span in spans)
                    if (SpanWidth.Owns(trace, span, other.Value, scope.Edges, maxWidth))
                    {
                        unresolved++;
                        markers.Add(new Marker(new Point3d(anchor.X, anchor.Y, 0), label, 30,
                            $"{name} 梁宽待核：连续路径上另有 {other.Key.Id} {other.Key.Size} 集中标注，适用范围或数值需确认"));
                        return;
                    }
        var locals = new List<LocalBeamWidth>();
        foreach (var entry in located)
            if (entry.Key.Id.Length == 0) locals.Add(new LocalBeamWidth(entry.Value, entry.Key.Width, entry.Key));
        for (int i = 0; i < spans.Count; i++)
        {
            var span = spans[i];
            string spanName = $"{label.Id} 第{i + 1}/{spans.Count}跨";
            var point = new Point3d(anchor.X, anchor.Y, 0);
            if (span.Samples.Count == 0)
            {
                unresolved++;
                markers.Add(new Marker(point, label, 30, $"{spanName} 梁宽待核：跨内未取到梁宽采样", true));
                continue;
            }
            var sample = span.Samples[span.Samples.Count / 2];
            point = new Point3d(sample.X, sample.Y, 0);
            var basis = SpanWidth.Resolve(trace, span, scope.Edges, locals, maxWidth, label.Width, out decimal expected);
            if (basis == SpanWidthBasis.Local) covered++;
            foreach (var local in locals)
                if (local.Label != null && SpanWidth.Owns(trace, span, local.Position, scope.Edges, maxWidth))
                    adoptedLocals.Add(local.Label);
            string issue = basis == SpanWidthBasis.Conflict
                ? "同一跨有不同宽度的原位尺寸，局部适用范围需确认" : string.Empty;
            foreach (var entry in located)
                if (entry.Key.Id.Length == 0 && entry.Value.Status != WidthStatus.Measured)
                {
                    double dx = entry.Key.X - trace.X, dy = entry.Key.Y - trace.Y;
                    if (span.Contains(dx * trace.U + dy * trace.V) &&
                        Math.Abs(trace.U * dy - trace.V * dx) <= maxWidth)
                        issue = "附近存在未定位的原位尺寸，覆盖范围需确认";
                }
            if (span.HasGap) issue = "跨内梁边中断或不能唯一配对";
            foreach (var item in span.Samples)
                if (Math.Abs(item.Width - sample.Width) > _tolerance * _unitsPerMillimeter + 1e-8)
                    issue = "跨内实测梁宽发生变化，局部适用范围需确认";
            if (issue.Length > 0)
            {
                unresolved++;
                markers.Add(new Marker(point, label, 30, $"{spanName} 梁宽待核：{issue}", true));
                continue;
            }
            double width = sample.Width / _unitsPerMillimeter;
            if (Math.Abs(width - (double)expected) <= _tolerance + 1e-8) passed++;
            else
            {
                differences++;
                string source = basis == SpanWidthBasis.Local ? $"原位梁宽 {expected:0.##}" : $"集中 {label.Size}";
                markers.Add(new Marker(point, label, 1,
                    $"{spanName} 梁宽不一致：图面 {width:0.##} mm / {source}", true));
            }
        }
        if (label.EndCode.Length > 0)
        {
            unresolved++;
            markers.Add(new Marker(new Point3d(anchor.X, anchor.Y, 0), label, 30,
                $"{name} 梁宽待核：含 {label.EndCode} 端部标记，端部悬挑范围需另行确认"));
        }
    }

    private static PromptDoubleResult ReadNumber(Editor editor, string prompt, double fallback, bool allowZero) =>
        editor.GetDouble(new PromptDoubleOptions($"\n{prompt}: ")
        {
            AllowNegative = false,
            AllowZero = allowZero,
            DefaultValue = fallback,
            UseDefaultValue = true
        });

    private const string SettingsKey = "BeamSectionReview_Settings";

    private static void LoadSettings(Database database, Editor editor)
    {
        try
        {
            using var transaction = database.TransactionManager.StartOpenCloseTransaction();
            var nod = (DBDictionary)transaction.GetObject(database.NamedObjectsDictionaryId, OpenMode.ForRead);
            if (nod.Contains(SettingsKey))
            {
                if (transaction.GetObject(nod.GetAt(SettingsKey), OpenMode.ForRead) is Xrecord record &&
                    record.Data != null)
                {
                    var values = new List<double>();
                    foreach (TypedValue value in record.Data)
                        if (value.TypeCode == (int)DxfCode.Real && value.Value is double number)
                            values.Add(number);
                    if (values.Count >= 3)
                    {
                        _unitsPerMillimeter = values[0];
                        _maxWidth = values[1];
                        _tolerance = values[2];
                    }
                }
            }
            transaction.Commit();
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            // Keep in-memory defaults when the dictionary cannot be read.
        }
        editor.WriteMessage(
            $"\n当前梁宽校审设置：每毫米 {_unitsPerMillimeter:0.####} 图纸单位，" +
            $"最大梁宽 {_maxWidth:0.##} mm，允许差 {_tolerance:0.####} mm。");
    }

    private static void SaveSettings(Database database)
    {
        using var transaction = database.TransactionManager.StartTransaction();
        var nod = (DBDictionary)transaction.GetObject(database.NamedObjectsDictionaryId, OpenMode.ForWrite);
        Xrecord record;
        if (nod.Contains(SettingsKey))
            record = (Xrecord)transaction.GetObject(nod.GetAt(SettingsKey), OpenMode.ForWrite);
        else
        {
            record = new Xrecord();
            nod.SetAt(SettingsKey, record);
            transaction.AddNewlyCreatedDBObject(record, true);
        }
        record.Data = new ResultBuffer(
            new TypedValue((int)DxfCode.Real, _unitsPerMillimeter),
            new TypedValue((int)DxfCode.Real, _maxWidth),
            new TypedValue((int)DxfCode.Real, _tolerance));
        transaction.Commit();
    }

    private static void WriteDiagnostics(Editor editor, WindowSelectionStats stats, BeamReviewSelection scope)
    {
        string nested = scope.NestedBeamEdges > 0
            ? $"块内梁线 {scope.NestedBeamEdges} 段已读取。"
            : "块内梁线未读取到；如需读取，可检查块内图层是否已选，或考虑遍历块定义并用 BlockTransform 换算坐标。";
        editor.WriteMessage(
            $"\n诊断：遍历图元 {stats.Visited} 个，类型过滤排除 {stats.FilteredByType} 个，" +
            $"GeometricExtents 失败 {stats.ExtentsFailed} 个，INSERT 块参照 {stats.Inserts} 个；{nested}");
    }

    private static bool WriteMarkers(Database database, List<Marker> markers, BeamReviewWindow window)
    {
        using var transaction = database.TransactionManager.StartTransaction();
        RegisterMarkers(database, transaction);
        var layers = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
        var resultLayer = (LayerTableRecord)transaction.GetObject(layers[ResultLayer], OpenMode.ForRead);
        bool wasLocked = resultLayer.IsLocked;
        if (wasLocked)
        {
            resultLayer.UpgradeOpen();
            resultLayer.IsLocked = false;
        }
        var space = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForRead);
        RemoveMarkers(transaction, space, window);
        if (markers.Count > 0)
        {
            space.UpgradeOpen();
            foreach (var marker in markers)
            {
                double height = marker.Height > 0 ? marker.Height : 100 * _unitsPerMillimeter;
                var min = marker.Bounds?.MinPoint ?? marker.Point - new Vector3d(height, height, 0);
                var max = marker.Bounds?.MaxPoint ?? marker.Point + new Vector3d(height, height, 0);
                double margin = height * 0.45;
                Point2d lowerLeft = new(min.X - margin, min.Y - margin);
                Point2d upperRight = new(max.X + margin, max.Y + margin);
                using var cloud = CreateCloud(lowerLeft, upperRight, height);
                AppendMarker(transaction, space, cloud, marker);

                var elbow = upperRight + new Vector2d(1.6 * height, 1.6 * height);
                var landing = elbow + new Vector2d(height, 0);
                using var leader = new Polyline(3);
                leader.AddVertexAt(0, upperRight, 0, 0, 0);
                leader.AddVertexAt(1, elbow, 0, 0, 0);
                leader.AddVertexAt(2, landing, 0, 0, 0);
                AppendMarker(transaction, space, leader, marker);
                using var note = new MText();
                note.SetDatabaseDefaults(database);
                note.Attachment = AttachmentPoint.MiddleLeft;
                note.Location = new Point3d(landing.X + 0.2 * height, landing.Y, 0);
                note.TextHeight = height * 0.75;
                note.Width = 22 * height;
                note.Contents = marker.Text;
                AppendMarker(transaction, space, note, marker);
            }
        }
        if (wasLocked)
        {
            // resultLayer is already open for write from the unlock step.
            resultLayer.IsLocked = true;
        }
        transaction.Commit();
        return wasLocked;
    }

    private static Polyline CreateCloud(Point2d lowerLeft, Point2d upperRight, double height)
    {
        var lowerRight = new Point2d(upperRight.X, lowerLeft.Y);
        var upperLeft = new Point2d(lowerLeft.X, upperRight.Y);
        var cloud = new Polyline();
        AddCloudSide(cloud, lowerLeft, lowerRight, height);
        AddCloudSide(cloud, lowerRight, upperRight, height);
        AddCloudSide(cloud, upperRight, upperLeft, height);
        AddCloudSide(cloud, upperLeft, lowerLeft, height);
        cloud.Closed = true;
        return cloud;
    }

    private static void AddCloudSide(Polyline cloud, Point2d start, Point2d end, double height)
    {
        Vector2d side = end - start;
        int count = (int)Math.Min(128, Math.Max(2, Math.Ceiling(side.Length / height)));
        for (int i = 0; i < count; i++)
            cloud.AddVertexAt(cloud.NumberOfVertices, start + side * ((double)i / count), 0.5, 0, 0);
    }

    private static void RegisterMarkers(Database database, Transaction transaction)
    {
        var apps = (RegAppTable)transaction.GetObject(database.RegAppTableId, OpenMode.ForRead);
        if (!apps.Has(ResultApp))
        {
            apps.UpgradeOpen();
            var record = new RegAppTableRecord { Name = ResultApp };
            apps.Add(record);
            transaction.AddNewlyCreatedDBObject(record, true);
        }
        var layers = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
        if (!layers.Has(ResultLayer))
        {
            layers.UpgradeOpen();
            var layer = new LayerTableRecord { Name = ResultLayer, IsPlottable = false };
            layers.Add(layer);
            transaction.AddNewlyCreatedDBObject(layer, true);
        }
    }

    private static void RemoveMarkers(Transaction transaction, BlockTableRecord space, BeamReviewWindow? window)
    {
        var resultIds = new List<ObjectId>();
        foreach (ObjectId id in space)
        {
            if (transaction.GetObject(id, OpenMode.ForRead) is not Entity entity || entity.Layer != ResultLayer)
                continue;
            using var data = entity.GetXDataForApplication(ResultApp);
            if (data != null && (window == null || MarkerInWindow(entity, data, window)))
                resultIds.Add(id);
        }
        foreach (ObjectId id in resultIds)
            transaction.GetObject(id, OpenMode.ForWrite).Erase();
    }

    private static bool MarkerInWindow(Entity entity, ResultBuffer data, BeamReviewWindow window)
    {
        // Track all parts of a callout by its original issue point, even when the note is outside the window.
        foreach (TypedValue value in data)
            if (value.TypeCode == (int)DxfCode.ExtendedDataWorldXCoordinate && value.Value is Point3d anchor)
                return window.Contains(anchor);

        // Older releases used circles and offset text without an anchor in XData.
        if (entity is Circle circle)
            return window.Contains(circle.Center);
        if (entity is MText note)
        {
            double height = note.TextHeight / 0.75;
            return window.Contains(note.Location - new Vector3d(height, -height, 0));
        }
        return false;
    }

    private static void AppendMarker(Transaction transaction, BlockTableRecord space, Entity entity, Marker marker)
    {
        entity.Layer = ResultLayer;
        entity.Color = Color.FromColorIndex(ColorMethod.ByAci, marker.Color);
        space.AppendEntity(entity);
        transaction.AddNewlyCreatedDBObject(entity, true);
        using var data = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, ResultApp),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString, "Result"),
            new TypedValue((int)DxfCode.ExtendedDataWorldXCoordinate, marker.Point));
        entity.XData = data;
    }

    private sealed class Marker
    {
        internal readonly Point3d Point;
        internal readonly double Height;
        internal readonly Extents3d? Bounds;
        internal readonly short Color;
        internal readonly string Text;

        internal Marker(Point3d point, SectionLabel label, short color, string text, bool aroundMeasurement = false)
        {
            Point = point;
            Height = label.TextHeight;
            Bounds = aroundMeasurement ? null : label.Bounds;
            Color = color;
            Text = text;
        }
    }
}
