using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;

namespace CadDrawingNumber;

public sealed partial class BeamSectionCommands
{
    private const string ResultLayer = "梁截面校审_结果";
    private const string ResultApp = "BeamSectionReview";
    private const short MismatchColor = 1;
    private const short ReviewColor = 30;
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
        out WindowSelectionStats stats, bool slab=false)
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
            if (slab ? !SlabLayerPolicy.Readable(dxf) : !ReadableDxfNames.Contains(dxf))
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
    public void Check() => CheckWidthCore(null,null);

    private void CheckWidthCore(BeamReviewWindow? preset,WidthWorkbenchSettings? options)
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
            HashSet<ObjectId>? centralLayers, localLayers, leaderLayers;
            HashSet<ObjectId>? supportLayers;
            BeamReviewWindow window;
            if(preset!=null && options!=null)
            {
                window=preset;
                beamLayers=options.Layers[0]; centralLayers=options.Layers[1]; localLayers=options.Layers[2];
                leaderLayers=options.Layers[3]; supportLayers=options.Layers[4];
                _unitsPerMillimeter=options.Units; _maxWidth=options.MaxWidth; _tolerance=options.Tolerance;
                if(!options.PreviewOnly) SaveSettings(database);
            }
            else using (var preview = new BeamLayerPreview(database, editor))
            {
                beamLayers = BeamReviewSelection.PickLayers(editor, database, preview, BeamReviewRole.Edge);
                if (beamLayers == null)
                    return;
                centralLayers = BeamReviewSelection.PickLayers(editor, database, preview, BeamReviewRole.Central);
                if (centralLayers == null) return;
                localLayers = BeamReviewSelection.PickLayers(editor, database, preview, BeamReviewRole.Local);
                if (localLayers == null) return;
                if (centralLayers.Count == 0 && localLayers.Count == 0)
                {
                    editor.WriteMessage("\n至少选择一组截面标注图层；本次未校审。");
                    return;
                }
                leaderLayers = BeamReviewSelection.PickLayers(editor, database, preview, BeamReviewRole.Leader, beamLayers);
                if (leaderLayers == null) return;
                supportLayers = BeamReviewSelection.PickLayers(editor, database, preview, BeamReviewRole.Support);
                if (supportLayers == null)
                    return;

                var first = editor.GetPoint("\n指定校审范围的第一个角点: ");
                if (first.Status != PromptStatus.OK)
                    return;
                var second = WindowPreview.Pick(editor, "\n指定校审范围的另一个角点: ", first.Value);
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
                scope = new BeamReviewSelection(transaction, window, beamLayers, centralLayers, localLayers, leaderLayers, supportLayers);
                scope.Read(picked, Math.Max(1e-6, _unitsPerMillimeter));
            }
            editor.WriteMessage(
                $"\n框内识别到直线梁边段 {scope.Edges.Count} 个、引线路径 {scope.LeaderStrokes.Count} 条、矩形截面标注 {scope.Labels.Count} 条。" +
                $"支座轮廓 {scope.Supports.Count} 个，跳过非凸支座 {scope.SkippedSupports} 个。" +
                $"同层未识别文字 {scope.UnreadLabels} 条，类型与选层不符 {scope.WrongRoleLabels} 条，跳过弧段 {scope.SkippedArcs} 个。");
            WriteDiagnostics(editor, selectionStats, scope);
            if (scope.UnselectedLocalLabels > 0)
            {
                editor.WriteMessage($"\n发现 {scope.UnselectedLocalLabels} 条原位尺寸在未选入原位组的集中标注图层上。" +
                    "为避免误用集中值，本次未写结果。请重新运行命令，把对应图层也加入原位组。");
                return;
            }
            if (scope.Labels.Count == 0)
                return;

            int passed = 0;
            int differences = 0;
            int unresolved = 0;
            int covered = 0;
            int unresolvedRanges = 0;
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
            if (options?.PreviewOnly == true)
            {
                int good = 0;
                foreach(var entry in located)
                    if(entry.Value.Status == WidthStatus.Measured) good++;
                    else editor.WriteMessage($"\n识别待核 {entry.Key.Id} {entry.Key.Size}：{(entry.Value.Detail.Length>0?entry.Value.Detail:entry.Value.Status==WidthStatus.Ambiguous?"候选梁边不唯一":"梁边或引线未能归属")}");
                editor.WriteMessage($"\n识别预览：{located.Count} 条截面标注，{good} 条已找到可量宽点，{located.Count-good} 条待核。未判差、未写标记。");
                return;
            }
            var adoptedLocals = new HashSet<SectionLabel>();
            foreach (var label in scope.Labels)
            {
                if (label.Id.Length == 0)
                    continue;
                string name = $"{label.Id} {label.Size}";
                try
                {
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
                        markers.Add(new Marker(label, ReviewColor, $"{name} 梁宽待核：{reason}（LJJSFH 单项复核）", allowManual: true));
                        continue;
                    }
                    ReviewSpans(scope, label, result, located, maxWidth, markers,
                        ref passed, ref differences, ref unresolved, ref unresolvedRanges, ref covered, adoptedLocals, options?.ShowMatches == true);
                }
                catch (System.Exception error)
                {
                    unresolved++;
                    markers.Add(new Marker(label, ReviewColor,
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
                    if (result.Status != WidthStatus.Measured)
                    {
                        unresolved++;
                        string reason = result.Status == WidthStatus.Ambiguous
                            ? "附近有多组候选梁边，无法唯一归属"
                            : result.Detail.Length > 0 ? result.Detail
                            : "没有找到能唯一归属的梁边或引线";
                        markers.Add(new Marker(label, ReviewColor, $"{name} 梁宽待核：{reason}（LJJSFH 单项复核）", allowManual: true));
                        continue;
                    }
                    CompareAtPoint(label, result, name, markers, ref passed, ref differences, showMatches: options?.ShowMatches == true);
                }
                catch (System.Exception error)
                {
                    unresolved++;
                    markers.Add(new Marker(label, ReviewColor,
                        $"{name}  梁宽待核：处理异常 {error.Message}"));
                }
            }

            NumberDifferences(markers);
            bool layerUnlocked = WriteMarkers(database, markers, window);
            if (layerUnlocked)
                editor.WriteMessage("\n结果图层原为锁定状态，已临时解锁写入并恢复。");
            editor.Regen();
            WriteReviewDetails(editor, markers);
            editor.WriteMessage($"\n梁宽校审完成：测点/抽测一致 {passed} 项，不一致 {differences} 项，宽度待核 {unresolved} 项，" +
                $"连续范围待核 {unresolvedRanges} 项，原位覆盖集中值 {covered} 跨。仅实测不一致画红云线；未测到或范围待核可在 LJJSJG 单独查看。");
            StoreWidthDetails(database, markers);
            if (options != null) OpenWidthPanel(doc, window);
        }
        catch (System.Exception error)
        {
            editor.WriteMessage($"\n梁截面校审中止：{error.Message}");
        }
    }

    // Width-only review: compare the section size written in the drawing with
    // the measured distance between the two beam edge lines. No span count or
    // support outline is required. Unlocated labels stay in the result list.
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
            HashSet<ObjectId>? centralLayers, localLayers, leaderLayers;
            BeamReviewWindow window;
            using (var preview = new BeamLayerPreview(database, editor))
            {
                beamLayers = BeamReviewSelection.PickLayers(editor, database, preview, BeamReviewRole.Edge);
                if (beamLayers == null)
                    return;
                centralLayers = BeamReviewSelection.PickLayers(editor, database, preview, BeamReviewRole.Central);
                if (centralLayers == null) return;
                localLayers = BeamReviewSelection.PickLayers(editor, database, preview, BeamReviewRole.Local);
                if (localLayers == null) return;
                if (centralLayers.Count == 0 && localLayers.Count == 0)
                {
                    editor.WriteMessage("\n至少选择一组截面标注图层；本次未校审。");
                    return;
                }
                leaderLayers = BeamReviewSelection.PickLayers(editor, database, preview, BeamReviewRole.Leader, beamLayers);
                if (leaderLayers == null) return;

                var first = editor.GetPoint("\n指定梁宽校审范围的第一个角点: ");
                if (first.Status != PromptStatus.OK)
                    return;
                var second = WindowPreview.Pick(editor, "\n指定梁宽校审范围的另一个角点: ", first.Value);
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
                scope = new BeamReviewSelection(transaction, window, beamLayers, centralLayers, localLayers, leaderLayers, new HashSet<ObjectId>());
                scope.Read(picked, Math.Max(1e-6, _unitsPerMillimeter));
            }
            editor.WriteMessage(
                $"\n框内识别到直线梁边段 {scope.Edges.Count} 个、截面标注 {scope.Labels.Count} 条。");
            WriteDiagnostics(editor, selectionStats, scope);
            if (scope.UnselectedLocalLabels > 0)
            {
                editor.WriteMessage($"\n发现 {scope.UnselectedLocalLabels} 条原位尺寸在未选入原位组的集中标注图层上。" +
                    "为避免误用集中值，本次未写结果。请重新运行命令，把对应图层也加入原位组。");
                return;
            }
            if (scope.Labels.Count == 0)
                return;

            double maxWidth = _maxWidth * _unitsPerMillimeter;
            int passed = 0, differences = 0, unresolved = 0;
            var markers = new List<Marker>();
            var localCandidates = new Dictionary<SectionLabel, WidthResult>();
            foreach (var local in scope.Labels)
                if (local.Id.Length == 0)
                {
                    try { localCandidates.Add(local, LocateLabel(scope, local, maxWidth)); }
                    catch (System.Exception error)
                    { localCandidates.Add(local, new WidthResult(WidthStatus.NoPair, detail: error.Message)); }
                }
            foreach (var label in scope.Labels)
            {
                string name = label.Id.Length == 0 ? $"原位 {label.Size}" : $"{label.Id} {label.Size}";
                try
                {
                    WidthResult result = localCandidates.TryGetValue(label, out var localResult)
                        ? localResult : LocateLabel(scope, label, maxWidth);
                    if (result.Status != WidthStatus.Measured)
                    {
                        unresolved++;
                        string diagnostic = result.Status == WidthStatus.Ambiguous
                            ? "附近有多组候选梁边，无法唯一归属"
                            : result.Detail.Length > 0 ? result.Detail : "附近未找到成对梁边";
                        markers.Add(new Marker(label, ReviewColor, $"{name} 梁宽待核：{diagnostic}（LJJSFH 单项复核）", allowManual: true));
                        continue;
                    }
                    if (label.Id.Length > 0)
                    {
                        bool checkSpan = false;
                        foreach (var local in localCandidates)
                            if (result.HasSameEdges(local.Value) || LocalNearAnchorEdges(result, local.Key, maxWidth))
                            {
                                checkSpan = true;
                                break;
                            }
                        if (checkSpan)
                        {
                            unresolved++;
                            markers.Add(new Marker(result, label, ReviewColor,
                                $"{name} 梁宽待核：附近有原位截面，快速模式不套用集中值，请用 LJJS 分跨核定"));
                            continue;
                        }
                    }
                    CompareAtPoint(label, result, name, markers, ref passed, ref differences);
                }
                catch (System.Exception error)
                {
                    unresolved++;
                    markers.Add(new Marker(label, ReviewColor, $"{name} 梁宽待核：处理异常 {error.Message}"));
                }
            }
            NumberDifferences(markers);
            bool layerUnlocked = WriteMarkers(database, markers, window);
            if (layerUnlocked)
                editor.WriteMessage("\n结果图层原为锁定状态，已临时解锁写入并恢复。");
            editor.Regen();
            StoreWidthDetails(database, markers);
            WriteReviewDetails(editor, markers);
            editor.WriteMessage(
                $"\n梁宽校审完成：一致 {passed} 项，红色云线为不一致 {differences} 项，未测到/归属待核 {unresolved} 项仅在 LJJSJG 中显示。");
        }
        catch (System.Exception error)
        {
            editor.WriteMessage($"\n梁宽校审中止：{error.Message}");
        }
    }

    [CommandMethod("LJJSFH", CommandFlags.Modal)]
    public void RecheckSelectedIssue()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var db = doc.Database;
        var editor = doc.Editor;
        try
        {
            LoadSettings(db, editor);
            var issue = editor.GetEntity(new PromptEntityOptions("\n点选旧版橙色待核标记，或回车直接选两侧梁边: ") { AllowNone = true });
            if (issue.Status != PromptStatus.OK && issue.Status != PromptStatus.None) return;

            string group = "";
            double nominal = 0;
            bool isCentral = true;
            Point3d source = Point3d.Origin;
            if (issue.Status == PromptStatus.OK)
            using (var tx = db.TransactionManager.StartOpenCloseTransaction())
            {
                if (tx.GetObject(issue.ObjectId, OpenMode.ForRead) is not Entity entity ||
                    entity.OwnerId != db.CurrentSpaceId ||
                    !ReadManualIssue(entity, out group, out nominal, out isCentral, out source))
                {
                    editor.WriteMessage("\n此对象不是旧版可复核标记。请运行 LJJSFH 后回车，直接选梁边。");
                    return;
                }
            }

            using var preview = new BeamLayerPreview(db, editor);
            var first = PickManualEdge(editor, db, preview, "\n点选第一侧梁边直线段（点在本次测宽的位置）: ");
            if (first == null) return;
            var second = PickManualEdge(editor, db, preview, "\n点选同一梁段的另一侧梁边直线段: ");
            if (second == null) return;
            var result = PlanWidth.MeasureSelectedPair(first.Edge, second.Edge, first.Point.X, first.Point.Y,
                _maxWidth * _unitsPerMillimeter);
            if (result.Status != WidthStatus.Measured)
            {
                editor.WriteMessage($"\n未更新待核项：{result.Detail}。");
                return;
            }

            double width = result.Width / _unitsPerMillimeter;
            editor.WriteMessage($"\n两边在第一点处实测 {width:0.##} mm。" + (group.Length == 0 ? "" : $"原待核标注宽 {nominal:0.##} mm。"));
            var desired = isCentral
                ? editor.GetDouble(new PromptDoubleOptions("\n输入该处当前有效截面宽度（适用原位值优先，mm）: ")
                    { AllowNegative = false, AllowZero = false })
                : ReadNumber(editor, "确认该处当前有效截面宽度（mm）", nominal, allowZero: false);
            if (desired.Status != PromptStatus.OK || double.IsNaN(desired.Value) || double.IsInfinity(desired.Value)) return;
            var confirm = new PromptKeywordOptions(
                "\n确认这两条边和有效宽度只对应此处？[确认(Y)/取消(N)] <N>: ") { AllowNone = true };
            confirm.Keywords.Add("Yes", "Y", "确认(Y)");
            confirm.Keywords.Add("No", "N", "取消(N)");
            var decision = ToolboxPrompt.Keywords(editor,confirm);
            if (decision.Status != PromptStatus.OK || decision.StringResult != "Yes") return;

            bool mismatch = Math.Abs(width - desired.Value) > _tolerance + 1e-9;
            string summary = $"人工确认：此处梁宽{(mismatch ? "不一致" : "一致")}，" +
                $"有效标注 {desired.Value:0.##} mm，实测 {width:0.##} mm；梁高未核";
            if (isCentral) summary += "，其他跨及悬挑未核";
            // Retain the original source anchor so re-running a window review can clear this result.
            var resultLabel = new SectionLabel { TextHeight = first.TextHeight };
            var replacement = new Marker(result, resultLabel, mismatch ? MismatchColor : (short)3, summary);
            replacement.CleanupPoint = group.Length == 0 ? first.Point : source;
            if (mismatch)
            {
                replacement.Difference = new BeamWidthDifference("", "单项复核", "确认宽度", width, desired.Value);
                NumberDifferences(new[] { replacement });
            }
            if (group.Length == 0)
            {
                if (mismatch)
                {
                    using var tx = db.TransactionManager.StartTransaction();
                    RegisterMarkers(db, tx);
                    var layers = (LayerTable)tx.GetObject(db.LayerTableId, OpenMode.ForRead);
                    var layer = (LayerTableRecord)tx.GetObject(layers[ResultLayer], OpenMode.ForWrite);
                    bool locked = layer.IsLocked;
                    layer.IsLocked = false;
                    layer.IsOff = false;
                    layer.IsFrozen = false;
                    var space = (BlockTableRecord)tx.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
                    DrawMarker(db, tx, space, replacement);
                    layer.IsLocked = locked;
                    tx.Commit();
                }
                editor.Regen();
                editor.WriteMessage("\n" + summary + "。一致不落图，只给确认不一致画红云线。");
                return;
            }
            if (!ReplaceManualIssue(db, group, replacement))
            {
                editor.WriteMessage("\n待核标记不完整或已复制，未修改。请重新运行校审生成标记。");
                return;
            }
            editor.Regen();
            editor.WriteMessage("\n" + summary + "。只更新了选中的待核项，未改原图。");
        }
        catch (System.Exception error)
        {
            editor.WriteMessage($"\n单项复核中止，未完成更新：{error.Message}");
        }
    }

    private sealed class ManualEdgePick
    {
        internal readonly BeamEdge Edge;
        internal readonly Point3d Point;
        internal readonly double TextHeight;
        internal ManualEdgePick(BeamEdge edge, Point3d point, double textHeight)
        { Edge = edge; Point = point; TextHeight = textHeight; }
    }

    private static ManualEdgePick? PickManualEdge(Editor editor, Database db, BeamLayerPreview preview, string prompt)
    {
        var selection = editor.GetNestedEntity(new PromptNestedEntityOptions(prompt));
        if (selection.Status != PromptStatus.OK) return null;
        using var tx = db.TransactionManager.StartOpenCloseTransaction();
        if (tx.GetObject(selection.ObjectId, OpenMode.ForRead) is not Entity picked) return null;
        Entity entity = BeamPolylineGeometry.ResolvePickedEntity(tx, picked);
        if (entity.Layer == ResultLayer) return null;
        var parents = selection.GetContainers() ?? new ObjectId[0];
        var transform = Matrix3d.Identity;
        var path = new List<ObjectId>();
        for (int i = parents.Length - 1; i >= 0; i--)
        {
            if (tx.GetObject(parents[i], OpenMode.ForRead) is not BlockReference block) return null;
            if (((BlockTableRecord)tx.GetObject(block.BlockTableRecord, OpenMode.ForRead)).IsFromExternalReference)
            {
                editor.WriteMessage("\n本次手动复核不支持外部参照中的梁边。");
                return null;
            }
            transform = transform * block.BlockTransform;
            path.Add(block.ObjectId);
        }
        path.Add(entity.ObjectId);
        Point3d point = selection.PickedPoint;
        BeamEdge? best = null; double nearest = double.PositiveInfinity, runnerUp = double.PositiveInfinity;
        void Add(Point3d a, Point3d b)
        {
            a = a.TransformBy(transform);
            b = b.TransformBy(transform);
            var segment = new BeamEdge(a.X, a.Y, b.X, b.Y);
            if (segment.Length <= 0.001) return;
            double s = Math.Max(0, Math.Min(segment.Length,
                (point.X - segment.X) * segment.U + (point.Y - segment.Y) * segment.V));
            double dx = point.X - segment.X - s * segment.U;
            double dy = point.Y - segment.Y - s * segment.V;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance < nearest)
            {
                best = segment;
                runnerUp = nearest;
                nearest = distance;
            }
            else if (distance < runnerUp)
                runnerUp = distance;
        }
        if (entity is Line line) Add(line.StartPoint, line.EndPoint);
        else if (BeamPolylineGeometry.Read(entity, tx, out var points, out var bulges, out bool closed))
        {
            if (!BeamPolylineGeometry.IsStraight(bulges))
            {
                editor.WriteMessage("\n带弧段的多段线不支持此项复核。");
                return null;
            }
            for (int i = 0; i < (closed ? points.Count : points.Count - 1); i++)
                Add(points[i], points[(i + 1) % points.Count]);
        }
        if (best == null || runnerUp - nearest <= 0.01 * _unitsPerMillimeter)
        {
            editor.WriteMessage("\n未选中唯一的直梁边，请避开多段线转角，点在线段中部。");
            return null;
        }
        preview.HighlightPath(tx, path.ToArray());
        tx.Commit();
        editor.UpdateScreen();
        return new ManualEdgePick(best, point, 100 * _unitsPerMillimeter);
    }

    private static bool ReadManualIssue(Entity entity, out string group, out double width,
        out bool isCentral, out Point3d point)
    {
        group = ""; width = 0; isCentral = false; point = Point3d.Origin;
        if (entity.Layer != ResultLayer) return false;
        using var data = entity.GetXDataForApplication(ResultApp);
        if (data == null) return false;
        var values = data.AsArray();
        if ((values.Length != 6 && values.Length != 7) || values[1].Value as string != "ManualWidth" ||
            values[2].Value is not Point3d anchor || values[3].Value is not string key ||
            !Guid.TryParseExact(key, "N", out _) || values[4].Value is not double nominal || !(nominal > 0) ||
            values[5].Value is not short central || (central != 0 && central != 1))
            return false;
        group = key; width = nominal; isCentral = central == 1; point = anchor;
        return true;
    }

    private static bool ReplaceManualIssue(Database db, string group, Marker replacement)
    {
        using var tx = db.TransactionManager.StartTransaction();
        var space = (BlockTableRecord)tx.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
        var ids = new List<ObjectId>();
        foreach (ObjectId id in space)
            if (tx.GetObject(id, OpenMode.ForRead) is Entity e &&
                ReadManualIssue(e, out var key, out _, out _, out _) && key == group) ids.Add(id);
        if (ids.Count != 3) return false;
        var layers = (LayerTable)tx.GetObject(db.LayerTableId, OpenMode.ForRead);
        var layer = (LayerTableRecord)tx.GetObject(layers[ResultLayer], OpenMode.ForRead);
        bool locked = layer.IsLocked;
        if (locked) { layer.UpgradeOpen(); layer.IsLocked = false; }
        foreach (ObjectId id in ids) tx.GetObject(id, OpenMode.ForWrite).Erase();
        space.UpgradeOpen();
        if (replacement.Difference != null) DrawMarker(db, tx, space, replacement);
        if (locked) layer.IsLocked = true;
        tx.Commit();
        return true;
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
    public void Clear() => ClearWidthMarks(null);

    [CommandMethod("LJJSQF", CommandFlags.Modal)]
    public void ClearWidthArea()
    {
        var doc=Application.DocumentManager.MdiActiveDocument;
        if(doc==null)return;
        var ed=doc.Editor;
        var a=ed.GetPoint("\n框选要清除校审标记的范围，第一个角点: ");
        if(a.Status!=PromptStatus.OK)return;
        var b=WindowPreview.Pick(ed, "\n另一个角点: ",a.Value);
        if(b.Status!=PromptStatus.OK)return;
        var window=new BeamReviewWindow(a.Value,b.Value,ed.CurrentUserCoordinateSystem);
        if(window.Lower.X==window.Upper.X||window.Lower.Y==window.Upper.Y)return;
        ClearWidthMarks(window);
    }

    private void ClearWidthMarks(BeamReviewWindow? window)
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
                RemoveMarkers(transaction, space, window);
                if (wasLocked)
                    resultLayer.IsLocked = true;
                transaction.Commit();
            }
            ClearWidthDetails(doc.Database, window);
            _widthPanel?.Close();
            doc.Editor.Regen();
            doc.Editor.WriteMessage(window == null ? "\n已清除当前空间的梁宽校审标记。" : "\n已清除框内梁宽校审标记，框外结果和原图不变。");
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
        // Allow a short drafting gap at a leader tip, scaled to the drawing.
        double tipReach = Math.Min(150 * _unitsPerMillimeter, label.TextHeight / 2);
        if (label.HasExplicitLeader)
        {
            if (double.IsNaN(label.AnchorX))
                return new WidthResult(WidthStatus.NoPair, detail: "多重引线没有框内唯一箭头");
            return LeaderWidth.AtTip(scope.Edges, scope.Edges, label.AnchorX, label.AnchorY,
                label.AxisX, label.AxisY, label.AnchorDirectionX, label.AnchorDirectionY, maxWidth, tipReach);
        }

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
                text, label.AxisX, label.AxisY, label.TextHeight, maxWidth, tipReach);
            // A central callout can be far from its beam. Missing/unusable
            // leaders must not silently fall back to an unrelated nearby beam.
            return linked;
        }
        var local = PlanWidth.Locate(scope.Edges, x, y, label.AxisX, label.AxisY, maxWidth, label.TextHeight);
        if (local.Status == WidthStatus.NoPair &&
            PlanWidth.Locate(scope.Edges, x, y, label.AxisX, label.AxisY, maxWidth, label.TextHeight,
                maxWidth, 0.26).Status == WidthStatus.Measured)
            return new WidthResult(WidthStatus.NoPair, detail: "扩大距离和方向范围后找到候选梁，需人工确认");
        return local;
    }

    private static void CompareAtPoint(SectionLabel label, WidthResult result, string name, List<Marker> markers,
        ref int passed, ref int differences, string? pendingRange = null, bool showMatches = false, int verifiedPoints = 1)
    {
        double width = result.Width / _unitsPerMillimeter;
        if (Math.Abs(width - (double)label.Width) <= _tolerance + 1e-8)
        {
            passed++;
            if (showMatches && pendingRange == null)
                markers.Add(new Marker(result, label, 8, $"{name} 梁宽一致：{width:0.##} mm")
                    { MeasuredWidth = width, ExpectedWidth = (double)label.Width });
            if (pendingRange != null)
                markers.Add(new Marker(result, label, ReviewColor,
                    $"{name} {verifiedPoints} 个有效测点一致；其余范围未核：{pendingRange}") { MeasuredWidth = width, ExpectedWidth = (double)label.Width, Partial = true });
        }
        else
        {
            differences++;
            string note = $"{name} 梁宽不一致：图面 {width:0.##} mm / 标注 {label.Width:0.##} mm";
            if (pendingRange != null) note += $"。连续范围待核：{pendingRange}";
            markers.Add(new Marker(result, label, MismatchColor, note)
            {
                Difference = new BeamWidthDifference("", name, label.Id.Length == 0 ? "原位" : "集中",
                    width, (double)label.Width)
            });
        }
    }

    private static void ReviewSpans(BeamReviewSelection scope, SectionLabel label, WidthResult anchor,
        Dictionary<SectionLabel, WidthResult> located, double maxWidth, List<Marker> markers,
        ref int passed, ref int differences, ref int unresolved, ref int unresolvedRanges, ref int covered,
        HashSet<SectionLabel> adoptedLocals, bool showMatches)
    {
        string name = $"{label.Id} {label.Size}";
        var trace = label.SpanCount > 0
            ? SpanWidth.Trace(scope.Edges, scope.Supports, anchor, maxWidth, 0.1 * _unitsPerMillimeter)
            : null;
        if (trace == null || trace.AnchorSpan < 0 || label.SpanCount > 1 && trace.Spans.Count != label.SpanCount)
        {
            string reason = trace == null ? "标注未提供可用跨数" :
                $"标注 {label.SpanCount} 跨，图面可追踪 {trace.Spans.Count} 跨";
            if (label.EndCode.Length > 0)
                reason += $"，含 {label.EndCode} 端部标记，悬挑段未核定";
            bool possibleOverride = false;
            foreach (var entry in located)
            {
                if (entry.Key.Id.Length != 0) continue;
                bool inAnchorSpan = trace != null && trace.AnchorSpan >= 0 &&
                    SpanWidth.Owns(trace, trace.Spans[trace.AnchorSpan], entry.Value, scope.Edges, maxWidth);
                if (inAnchorSpan || anchor.HasSameEdges(entry.Value) ||
                    (entry.Value.Status != WidthStatus.Measured && LocalNearAnchorEdges(anchor, entry.Key, maxWidth)))
                {
                    possibleOverride = true;
                    break;
                }
            }
            unresolvedRanges++;
            if (possibleOverride)
            {
                unresolved++;
                markers.Add(new Marker(anchor, label, ReviewColor, $"{name} 连续范围待核：{reason}。" +
                    $"引线处实测 {anchor.Width / _unitsPerMillimeter:0.##} mm，原位尺寸适用范围待确认"));
            }
            else
            {
                var probes = SpanWidth.SampleKnownSegment(scope.Edges, anchor, maxWidth, 0.1 * _unitsPerMillimeter);
                var measured = anchor;
                foreach (var probe in probes)
                    if (Math.Abs(probe.Width / _unitsPerMillimeter - (double)label.Width) >
                        Math.Abs(measured.Width / _unitsPerMillimeter - (double)label.Width))
                        measured = probe;
                int count = probes.Count > 0 ? probes.Count + (probes.Exists(p =>
                    Math.Abs(p.X - anchor.X) + Math.Abs(p.Y - anchor.Y) <= 0.1 * _unitsPerMillimeter) ? 0 : 1) : 1;
                CompareAtPoint(label, measured, name, markers, ref passed, ref differences, reason,
                    verifiedPoints: Math.Min(count, 3));
            }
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
                        unresolvedRanges++;
                        markers.Add(new Marker(other.Value, label, ReviewColor,
                            $"{name} 连续范围待核：与 {other.Key.Id} {other.Key.Size} 的标注范围重叠"));
                        unresolved++;
                        return;
                    }
        var locals = new List<LocalBeamWidth>();
        foreach (var entry in located)
            if (entry.Key.Id.Length == 0) locals.Add(new LocalBeamWidth(entry.Value, entry.Key.Width));
        for (int i = 0; i < spans.Count; i++)
        {
            var span = spans[i];
            string spanName = $"{label.Id} 第{i + 1}/{spans.Count}跨";
            if (span.SpotChecks.Count == 0)
            {
                unresolved++;
                markers.Add(new Marker(SpanPoint(trace, span.FirstGapStation ?? (span.Low + span.High) / 2),
                    label, ReviewColor, $"{spanName} 未测到：两个抽测点及补测点均未取得有效梁宽") { NoMeasurement = true });
                continue;
            }
            var sample = span.SpotChecks[0];
            var basis = SpanWidth.Resolve(trace, span, scope.Edges, locals, maxWidth, label.Width, out decimal expected);
            string issue = basis == SpanWidthBasis.Conflict
                ? "同一跨有不同宽度的原位尺寸，局部适用范围需确认" : string.Empty;
            foreach (var entry in located)
                if (entry.Key.Id.Length == 0 && entry.Value.Status != WidthStatus.Measured)
                {
                    double dx = entry.Key.X - trace.X, dy = entry.Key.Y - trace.Y;
                    if (Math.Abs(entry.Key.AxisX * trace.V - entry.Key.AxisY * trace.U) <= 0.087155743 &&
                        span.Contains(dx * trace.U + dy * trace.V) &&
                        Math.Abs(trace.U * dy - trace.V * dx) <= maxWidth)
                        issue = "附近存在未定位的原位尺寸，覆盖范围需确认";
                }
            foreach (var item in span.Samples)
                if (Math.Abs(item.Width - sample.Width) > _tolerance * _unitsPerMillimeter + 1e-8)
                {
                    issue = "跨内实测梁宽发生变化，局部适用范围需确认";
                    sample = item;
                    break;
                }
            if (issue.Length > 0)
            {
                unresolved++;
                markers.Add(new Marker(sample, label, ReviewColor, $"{spanName} 梁宽待核：{issue}"));
                continue;
            }
            if (basis == SpanWidthBasis.Local)
            {
                covered++;
                foreach (var entry in located)
                    if (entry.Key.Id.Length == 0 && SpanWidth.Owns(trace, span, entry.Value, scope.Edges, maxWidth))
                        adoptedLocals.Add(entry.Key);
            }
            foreach (var check in span.SpotChecks)
                if (Math.Abs(check.Width / _unitsPerMillimeter - (double)expected) >
                    Math.Abs(sample.Width / _unitsPerMillimeter - (double)expected))
                    sample = check;
            double width = sample.Width / _unitsPerMillimeter;
            if (Math.Abs(width - (double)expected) <= _tolerance + 1e-8)
            {
                passed++;
                if (span.HasGap || span.SpotChecks.Count < 2)
                {
                    unresolvedRanges++;
                    markers.Add(new Marker(sample, label, ReviewColor, $"{spanName} {span.SpotChecks.Count} 个有效测点一致；其余范围未核")
                        { MeasuredWidth = width, ExpectedWidth = (double)expected, Partial = true });
                }
                else if (showMatches) markers.Add(new Marker(sample, label, 8, $"{spanName} {span.SpotChecks.Count} 个测点一致（{(basis == SpanWidthBasis.Local ? "原位" : "集中")}）")
                    { MeasuredWidth = width, ExpectedWidth = (double)expected });
            }
            else
            {
                differences++;
                string source = basis == SpanWidthBasis.Local ? $"原位梁宽 {expected:0.##}" : $"集中 {label.Size}";
                markers.Add(new Marker(sample, label, MismatchColor,
                    $"{spanName} 梁宽不一致：图面 {width:0.##} mm / {source}")
                {
                    Difference = new BeamWidthDifference("", spanName, basis == SpanWidthBasis.Local ? "原位" : "集中",
                        width, (double)expected)
                });
            }
        }
        if (label.EndCode.Length > 0)
        {
            unresolvedRanges++;
            markers.Add(new Marker(label, ReviewColor, $"{name} 连续范围待核：含 {label.EndCode} 端部标记，悬挑段未核定"));
        }
    }

    private static Point3d SpanPoint(BeamSpanTrace trace, double station) =>
        new(trace.X + station * trace.U, trace.Y + station * trace.V, 0);

    private static bool LocalNearAnchorEdges(WidthResult anchor, SectionLabel local, double maxWidth)
    {
        if (anchor.First is not BeamEdge edge || anchor.Second is not BeamEdge other ||
            Math.Abs(local.AxisX * edge.V - local.AxisY * edge.U) > 0.087155743)
            return false;
        double dx = local.X - edge.X, dy = local.Y - edge.Y;
        double station = dx * edge.U + dy * edge.V;
        double otherStation = (local.X - other.X) * other.U + (local.Y - other.Y) * other.V;
        return station >= 0 && station <= edge.Length && otherStation >= 0 && otherStation <= other.Length &&
            Math.Abs(edge.U * dy - edge.V * dx) <= Math.Min(maxWidth, 6 * local.TextHeight);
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
        int central = scope.Labels.FindAll(item => item.Id.Length > 0).Count;
        editor.WriteMessage($"\n分组读取：集中截面 {central} 条、原位截面 {scope.Labels.Count - central} 条、" +
            $"独立引线 {scope.LeaderStrokes.Count} 条，不符合所选标注类型 {scope.WrongRoleLabels} 条。");
        editor.WriteMessage(
            $"\n诊断：遍历图元 {stats.Visited} 个，类型过滤排除 {stats.FilteredByType} 个，" +
            $"GeometricExtents 失败 {stats.ExtentsFailed} 个，INSERT 块参照 {stats.Inserts} 个；{nested}");
    }


    private static void NumberDifferences(IEnumerable<Marker> markers)
    {
        string batch = BeamWidthDifference.NewBatch();
        int n = 0;
        foreach (var marker in markers)
            if (marker.Color == MismatchColor && marker.Difference is BeamWidthDifference d)
                marker.Difference = new BeamWidthDifference(BeamWidthDifference.Id(batch, ++n),
                    d.Target, d.Basis, d.Measured, d.Expected);
    }

    private static void WriteReviewDetails(Editor editor, List<Marker> markers)
    {
        int count = 0;

        editor.WriteMessage("\n--- 本轮梁宽不符汇总（不含待核） ---");
        foreach (var marker in markers)
            if (marker.Difference is BeamWidthDifference d)
            {
                count++;
                editor.WriteMessage($"\n{d.Line} | 测点 ({marker.Point.X:0.##}, {marker.Point.Y:0.##})");
            }
        editor.WriteMessage($"\n本轮不符 {count} 项。F2 查看；LJJSYC 汇总当前空间已保留的红云线。");
    }

    [CommandMethod("LJJSYC", CommandFlags.Modal)]
    public void ShowWidthDifferences()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var db = doc.Database;
        var editor = doc.Editor;
        try
        {
            using var tx = db.TransactionManager.StartOpenCloseTransaction();
            var space = (BlockTableRecord)tx.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
            editor.WriteMessage("\n--- 当前空间已保留的梁宽不符红云线（不含待核） ---");
            var issues = new List<WidthIssueLocation>();
            int count = 0, older = 0;
            foreach (ObjectId id in space)
            {
                if (tx.GetObject(id, OpenMode.ForRead) is not Polyline cloud ||
                    !cloud.Closed || cloud.Layer != ResultLayer || cloud.ColorIndex != MismatchColor)
                    continue;
                using var data = cloud.GetXDataForApplication(ResultApp);
                if (data == null) continue;
                var v = data.AsArray();
                if (v.Length == 9 && v[1].Value as string == "WidthDiffV1" &&
                    v[8].Value is Point3d anchor && v[3].Value is string code &&
                    v[4].Value is string target && v[5].Value is string basis &&
                    v[6].Value is double measured && v[7].Value is double expected)
                {
                    var d = new BeamWidthDifference(code, target, basis, measured, expected);
                    issues.Add(new WidthIssueLocation(id, anchor, cloud.GeometricExtents));
                    editor.WriteMessage($"\n{++count}. {d.Line}");
                }
                else older++;
            }
            editor.WriteMessage($"\n可定位 {count} 项；旧版无数据红云线 {older} 项（在相应范围重跑后才会纳入）。");
            if (issues.Count == 0) return;
            var answer = editor.GetInteger(new PromptIntegerOptions("\n输入序号定位对应云线，回车退出: ")
            { LowerLimit = 1, UpperLimit = issues.Count, AllowNone = true });
            if (answer.Status != PromptStatus.OK) return;
            var item = issues[answer.Value - 1];
            FocusWidthIssue(editor, item);
        }
        catch (System.Exception error)
        {
            editor.WriteMessage($"\n梁宽不符汇总中止：{error.Message}");
        }
    }


    private sealed class WidthIssueLocation
    {
        internal WidthIssueLocation(ObjectId id, Point3d anchor, Extents3d bounds)
        { Id = id; Anchor = anchor; Bounds = bounds; }
        internal ObjectId Id { get; }
        internal Point3d Anchor { get; }
        internal Extents3d Bounds { get; }
    }

    private static void FocusWidthIssue(Editor editor, WidthIssueLocation item)
    {
        using var view = editor.GetCurrentView();
        var dcsToWcs = Matrix3d.PlaneToWorld(view.ViewDirection);
        dcsToWcs = Matrix3d.Displacement(view.Target - Point3d.Origin) * dcsToWcs;
        dcsToWcs = Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target) * dcsToWcs;
        var toDcs = dcsToWcs.Inverse();
        var center = item.Anchor.TransformBy(toDcs);
        var min = item.Bounds.MinPoint;
        var max = item.Bounds.MaxPoint;
        double dx = 0, dy = 0;
        foreach (double x in new[]{min.X,max.X})
            foreach (double y in new[]{min.Y,max.Y})
            {
                var corner = new Point3d(x,y,min.Z).TransformBy(toDcs);
                dx = Math.Max(dx, Math.Abs(corner.X - center.X));
                dy = Math.Max(dy, Math.Abs(corner.Y - center.Y));
            }
        double aspect = view.Height > 0 ? view.Width / view.Height : 1;
        if (!(aspect > 0)) aspect = 1;
        double height = Math.Max(2.9 * dy, 2.9 * dx / aspect);
        if (!(height > 1e-9)) height = view.Height;
        view.CenterPoint = new Point2d(center.X,center.Y);
        view.Height = height;
        view.Width = height * aspect;
        editor.SetCurrentView(view);
        editor.SetImpliedSelection(item.Id.IsNull ? new ObjectId[0] : new[]{item.Id});
    }

    private static bool WriteMarkers(Database database, List<Marker> markers, BeamReviewWindow window)
    {
        using var transaction = database.TransactionManager.StartTransaction();
        RegisterMarkers(database, transaction);
        var layers = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
        var resultLayer = (LayerTableRecord)transaction.GetObject(layers[ResultLayer], OpenMode.ForRead);
        bool wasLocked = resultLayer.IsLocked;
        bool showResults = markers.Exists(m => m.Difference != null) && (resultLayer.IsOff || resultLayer.IsFrozen);
        if (wasLocked || showResults)
        {
            resultLayer.UpgradeOpen();
            if (wasLocked) resultLayer.IsLocked = false;
            if (showResults)
            {
                resultLayer.IsOff = false;
                resultLayer.IsFrozen = false;
            }
        }
        var space = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForRead);
        RemoveMarkers(transaction, space, window);
        if (markers.Exists(m => m.Difference != null))
        {
            space.UpgradeOpen();
            foreach (var marker in markers)
            {
                if (marker.Difference != null) DrawMarker(database, transaction, space, marker);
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

    private static void DrawMarker(Database database, Transaction transaction, BlockTableRecord space, Marker marker)
    {
        double height = marker.Height > 0 ? marker.Height : 100 * _unitsPerMillimeter;
        if (marker.Color == 8)
        {
            using var dot = new Circle(marker.Point, Vector3d.ZAxis, height * 0.30);
            AppendMarker(transaction, space, dot, marker, isCloud: true);
            return;
        }
        var min = marker.Bounds?.MinPoint ?? marker.Point - new Vector3d(height, height, 0);
        var max = marker.Bounds?.MaxPoint ?? marker.Point + new Vector3d(height, height, 0);
        double margin = height * 0.45;
        Point2d lowerLeft = new(min.X - margin, min.Y - margin);
        Point2d upperRight = new(max.X + margin, max.Y + margin);
        using var cloud = CreateCloud(lowerLeft, upperRight, height);
        AppendMarker(transaction, space, cloud, marker, isCloud: true);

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
        note.Contents = marker.Difference is BeamWidthDifference d
            ? $"[{d.Code}] {d.Target}\\P{d.Measured:0.##} / {d.Expected:0.##} mm（实测 / {d.Basis}）"
            : marker.Text;
        AppendMarker(transaction, space, note, marker);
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

    private static void AppendMarker(Transaction transaction, BlockTableRecord space, Entity entity, Marker marker, bool isCloud = false)
    {
        entity.Layer = ResultLayer;
        entity.Color = Color.FromColorIndex(ColorMethod.ByAci, marker.Color);
        space.AppendEntity(entity);
        transaction.AddNewlyCreatedDBObject(entity, true);
        var values = new List<TypedValue>
        {
            new TypedValue((int)DxfCode.ExtendedDataRegAppName, ResultApp),
            new TypedValue((int)DxfCode.ExtendedDataAsciiString,
                isCloud && marker.Difference != null ? "WidthDiffV1" : marker.ManualKey != null ? "ManualWidth"
                    : isCloud && (marker.Color == 8 || marker.Color == ReviewColor) ? "WidthStateV1" : "Result"),
            new TypedValue((int)DxfCode.ExtendedDataWorldXCoordinate, marker.CleanupPoint ?? marker.Point)
        };
        if (marker.ManualKey != null)
        {
            values.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, marker.ManualKey));
            values.Add(new TypedValue((int)DxfCode.ExtendedDataReal, marker.ManualNominal));
            values.Add(new TypedValue((int)DxfCode.ExtendedDataInteger16, (short)(marker.ManualCentral ? 1 : 0)));
        }
        if (isCloud && marker.Difference is BeamWidthDifference d)
        {
            values.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, d.Code));
            values.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, d.Target.Length <= 70 ? d.Target : d.Target.Substring(0, 70)));
            values.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString, d.Basis));
            values.Add(new TypedValue((int)DxfCode.ExtendedDataReal, d.Measured));
            values.Add(new TypedValue((int)DxfCode.ExtendedDataReal, d.Expected));
            values.Add(new TypedValue((int)DxfCode.ExtendedDataWorldXCoordinate, marker.Point));
        }
        if (isCloud && marker.Difference == null && (marker.Color == 8 || marker.Color == ReviewColor))
            values.Add(new TypedValue((int)DxfCode.ExtendedDataAsciiString,
                marker.Text.Length <= 74 ? marker.Text : marker.Text.Substring(0, 73) + "…"));
        using var data = new ResultBuffer(values.ToArray());
        entity.XData = data;
    }

    private sealed class Marker
    {
        internal readonly Point3d Point;
        internal readonly double Height;
        internal readonly Extents3d? Bounds;
        internal readonly short Color;
        internal readonly string Text;
        internal readonly DrawingSource? Source;
        internal readonly string Component;
        internal BeamWidthDifference? Difference;
        internal double? MeasuredWidth, ExpectedWidth;
        internal bool Partial, NoMeasurement;
        internal Point3d? CleanupPoint;
        internal readonly string? ManualKey;
        internal readonly double ManualNominal;
        internal readonly bool ManualCentral;

        internal Marker(SectionLabel label, short color, string text, bool allowManual = false)
            : this(new Point3d(label.X, label.Y, 0), label, color, text)
        {
            Bounds = label.Bounds;
            if (allowManual)
            {
                ManualKey = Guid.NewGuid().ToString("N");
                ManualNominal = (double)label.Width;
                ManualCentral = label.Id.Length > 0;
                NoMeasurement = true;
            }
        }

        internal Marker(WidthResult measurement, SectionLabel label, short color, string text)
            : this(new Point3d(measurement.X, measurement.Y, 0), label, color, text)
        {
            if (measurement.First is not BeamEdge axis) return;
            double halfLength = Height;
            double halfWidth = measurement.Width / 2;
            double extentX = Math.Abs(axis.U) * halfLength + Math.Abs(axis.V) * halfWidth;
            double extentY = Math.Abs(axis.V) * halfLength + Math.Abs(axis.U) * halfWidth;
            var extent = new Vector3d(extentX, extentY, 0);
            Bounds = new Extents3d(Point - extent, Point + extent);
        }

        internal Marker(Point3d point, SectionLabel label, short color, string text)
        {
            Source=label.Source;
            Component=label.Id.Length>0?label.Id:"梁";
            Point = point;
            Height = label.TextHeight > 0 ? label.TextHeight : 100 * _unitsPerMillimeter;
            Color = color;
            Text = text;
        }
    }
}
