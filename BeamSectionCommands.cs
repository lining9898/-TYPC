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

            var filter = new SelectionFilter(new[] {
                new TypedValue((int)DxfCode.Start, "LINE,LWPOLYLINE,LEADER,TEXT,MTEXT,MULTILEADER,INSERT")
            });
            var crossing = editor.SelectCrossingWindow(window.Lower, window.Upper, filter);
            if (crossing.Status != PromptStatus.OK)
            {
                editor.WriteMessage("\n框选范围内未找到可读取的图元。");
                return;
            }

            BeamReviewSelection scope;
            using (var transaction = database.TransactionManager.StartOpenCloseTransaction())
            {
                scope = new BeamReviewSelection(transaction, window, beamLayers, labelLayers);
                scope.Read(crossing.Value.GetObjectIds());
            }
            editor.WriteMessage(
                $"\n框内识别到直线梁边段 {scope.Edges.Count} 个、矩形截面标注 {scope.Labels.Count} 条。" +
                $"同层未识别文字 {scope.UnreadLabels} 条，跳过弧段 {scope.SkippedArcs} 个。");
            if (scope.Labels.Count == 0)
                return;

            int passed = 0;
            int differences = 0;
            int unresolved = 0;
            var markers = new List<Marker>();
            double maxWidth = _maxWidth * _unitsPerMillimeter;
            var located = new Dictionary<SectionLabel, WidthResult>();
            foreach (var item in scope.Labels)
                located.Add(item, LocateLabel(scope, item, maxWidth));
            foreach (var label in scope.Labels)
            {
                bool local = label.Id.Length == 0;
                string name = local ? $"原位 {label.Size}" : $"{label.Id} {label.Size}";
                Point3d origin = new(label.X, label.Y, 0);
                WidthResult result = located[label];
                if (result.Status != WidthStatus.Measured)
                {
                    unresolved++;
                    string reason = result.Status == WidthStatus.Ambiguous
                        ? "附近有多组候选梁边，无法唯一归属" : "没有找到能唯一归属的梁边或引线";
                    markers.Add(new Marker(origin, label, 30, $"{name}  梁宽待核：{reason}"));
                    continue;
                }
                Point3d anchor = new(result.X, result.Y, 0);
                bool overrideWidth = false;
                if (!local)
                    foreach (var entry in located)
                        if (entry.Key.Id.Length == 0 && entry.Key.Width != label.Width &&
                            entry.Value.Status == WidthStatus.Measured && SameEdges(result, entry.Value))
                        {
                            overrideWidth = true;
                            break;
                        }
                if (overrideWidth)
                {
                    unresolved++;
                    markers.Add(new Marker(anchor, label, 30, $"{name}  梁宽待核：同组边线有不同宽度的原位尺寸，集中值适用梁跨需确认"));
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

            WriteMarkers(database, markers, window);
            editor.Regen();
            foreach (var marker in markers)
                editor.WriteMessage($"\n{marker.Text}  ({marker.Point.X:0.##}, {marker.Point.Y:0.##})");
            editor.WriteMessage($"\n梁宽校审完成：一致 {passed} 条，不一致 {differences} 条，待复核 {unresolved} 条。");
        }
        catch (System.Exception error)
        {
            editor.WriteMessage($"\n梁截面校审中止：{error.Message}");
        }
    }

    [CommandMethod("LJJSSZ", CommandFlags.Modal)]
    public void Settings()
    {
        var editor = Application.DocumentManager.MdiActiveDocument?.Editor;
        if (editor == null)
            return;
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
        editor.WriteMessage("\n已更新本次 CAD 会话的梁截面校审设置。");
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
            using (var transaction = doc.Database.TransactionManager.StartTransaction())
            {
                var space = (BlockTableRecord)transaction.GetObject(doc.Database.CurrentSpaceId, OpenMode.ForRead);
                RemoveMarkers(transaction, space, null);
                transaction.Commit();
            }
            doc.Editor.Regen();
            doc.Editor.WriteMessage("\n已清除当前空间的梁截面校审标记。");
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

        if (label.Id.Length > 0 && label.TextHeight > 0)
        {
            double near = 0.8 * label.TextHeight;
            WidthResult? linked = null;
            foreach (var line in scope.LeaderStrokes)
            {
                if (line.Length < near || line.Length > 12 * label.TextHeight)
                    continue;
                double endX = line.X + line.U * line.Length, endY = line.Y + line.V * line.Length;
                bool headNear = TextDistance(label, line.X, line.Y) <= near;
                bool tailNear = TextDistance(label, endX, endY) <= near;
                if (headNear == tailNear)
                    continue;
                double ax = headNear ? endX : line.X, ay = headNear ? endY : line.Y;
                var check = PlanWidth.Check(scope.Edges, ax, ay, maxWidth);
                if (check.Status == WidthStatus.Ambiguous)
                    return check;
                if (check.Status != WidthStatus.Measured)
                    continue;
                if (linked != null && !SameEdges(linked, check))
                    return new WidthResult(WidthStatus.Ambiguous);
                linked = check;
            }
            if (linked != null)
                return linked;
        }
        return PlanWidth.Locate(scope.Edges, x, y, label.AxisX, label.AxisY, maxWidth, label.TextHeight);
    }

    private static bool SameEdges(WidthResult a, WidthResult b) =>
        a.First != null && a.Second != null &&
        (a.First == b.First && a.Second == b.Second || a.First == b.Second && a.Second == b.First);

    private static double TextDistance(SectionLabel label, double x, double y)
    {
        if (label.Bounds is Extents3d bounds)
        {
            x = Math.Max(0, Math.Max(bounds.MinPoint.X - x, x - bounds.MaxPoint.X));
            y = Math.Max(0, Math.Max(bounds.MinPoint.Y - y, y - bounds.MaxPoint.Y));
        }
        else
        {
            x -= label.X;
            y -= label.Y;
        }
        return Math.Sqrt(x * x + y * y);
    }

    private static PromptDoubleResult ReadNumber(Editor editor, string prompt, double fallback, bool allowZero) =>
        editor.GetDouble(new PromptDoubleOptions($"\n{prompt}: ")
        {
            AllowNegative = false,
            AllowZero = allowZero,
            DefaultValue = fallback,
            UseDefaultValue = true
        });

    private static void WriteMarkers(Database database, List<Marker> markers, BeamReviewWindow window)
    {
        using var transaction = database.TransactionManager.StartTransaction();
        var space = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForRead);
        RemoveMarkers(transaction, space, window);
        if (markers.Count > 0)
        {
            RegisterMarkers(database, transaction);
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
                note.Contents = marker.Text;
                AppendMarker(transaction, space, note, marker);
            }
        }
        transaction.Commit();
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

        internal Marker(Point3d point, SectionLabel label, short color, string text)
        {
            Point = point;
            Height = label.TextHeight;
            Bounds = label.Bounds;
            Color = color;
            Text = text;
        }
    }
}
