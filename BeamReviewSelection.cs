using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace CadDrawingNumber;

internal sealed class BeamReviewWindow
{
    internal readonly Point3d Lower;
    internal readonly Point3d Upper;
    private readonly Matrix3d _worldToUcs;

    internal BeamReviewWindow(Point3d first, Point3d second, Matrix3d ucs)
    {
        Lower = new Point3d(Math.Min(first.X, second.X), Math.Min(first.Y, second.Y), first.Z);
        Upper = new Point3d(Math.Max(first.X, second.X), Math.Max(first.Y, second.Y), first.Z);
        _worldToUcs = ucs.Inverse();
    }

    internal bool Contains(Point3d world)
    {
        Point3d point = world.TransformBy(_worldToUcs);
        const double epsilon = 1e-7;
        return point.X >= Lower.X - epsilon && point.X <= Upper.X + epsilon &&
            point.Y >= Lower.Y - epsilon && point.Y <= Upper.Y + epsilon;
    }

    internal void AddEdge(Point3d start, Point3d end, List<BeamEdge> edges)
    {
        var a = start.TransformBy(_worldToUcs);
        var b = end.TransformBy(_worldToUcs);
        double first = 0;
        double last = 1;
        if (!ClipAxis(a.X, b.X - a.X, Lower.X, Upper.X, ref first, ref last) ||
            !ClipAxis(a.Y, b.Y - a.Y, Lower.Y, Upper.Y, ref first, ref last))
            return;

        Vector3d delta = end - start;
        Point3d clippedStart = start + delta * first;
        Point3d clippedEnd = start + delta * last;
        var edge = new BeamEdge(clippedStart.X, clippedStart.Y, clippedEnd.X, clippedEnd.Y);
        if (edge.Length > 0.001)
            edges.Add(edge);
    }

    internal bool Intersects(Point3d start, Point3d end)
    {
        var a = start.TransformBy(_worldToUcs);
        var b = end.TransformBy(_worldToUcs);
        double first = 0, last = 1;
        return ClipAxis(a.X, b.X - a.X, Lower.X, Upper.X, ref first, ref last) &&
            ClipAxis(a.Y, b.Y - a.Y, Lower.Y, Upper.Y, ref first, ref last);
    }

    private static bool ClipAxis(double origin, double delta, double low, double high, ref double first, ref double last)
    {
        if (Math.Abs(delta) < 1e-10)
            return origin >= low && origin <= high;
        double near = (low - origin) / delta;
        double far = (high - origin) / delta;
        first = Math.Max(first, Math.Min(near, far));
        last = Math.Min(last, Math.Max(near, far));
        return first <= last;
    }
}

internal sealed class BeamReviewSelection
{
    private readonly Transaction _transaction;
    private readonly BeamReviewWindow _window;
    private readonly HashSet<ObjectId> _edgeLayers;
    private readonly HashSet<ObjectId> _labelLayers;
    private readonly HashSet<ObjectId> _supportLayers;

    internal readonly List<BeamEdge> Edges = new();
    internal readonly List<BeamLeaderPath> LeaderStrokes = new();
    internal readonly List<SectionLabel> Labels = new();
    internal readonly List<BeamSupport> Supports = new();
    internal int SkippedSupports { get; private set; }
    internal int UnreadLabels { get; private set; }
    internal int SkippedArcs { get; private set; }

    internal BeamReviewSelection(Transaction transaction, BeamReviewWindow window,
        HashSet<ObjectId> edgeLayers, HashSet<ObjectId> labelLayers, HashSet<ObjectId> supportLayers)
    {
        _transaction = transaction;
        _window = window;
        _edgeLayers = edgeLayers;
        _labelLayers = labelLayers;
        _supportLayers = supportLayers;
    }

    internal static HashSet<ObjectId>? PickLayers(Editor editor, Database database, BeamLayerPreview preview, bool beamEdges, bool supports = false)
    {
        var layers = new HashSet<ObjectId>();
        string description = supports ? "柱/墙支座闭合轮廓" : beamEdges ? "梁边线" : "梁截面文字或引线";
        if (supports)
            editor.WriteMessage("\n连续跨可补选柱/墙的闭合直线轮廓图层；回车跳过。跨界无法确定时将标为待核。");
        else if (!beamEdges)
            editor.WriteMessage("\n文字与引线不同层时，请分别点选文字和引线，将两类图层都加入本组。");
        while (true)
        {
            var options = new PromptNestedEntityOptions(
                $"\n点选{description}（可点块内图元，已选 {layers.Count} 个图层，回车结束本组）: ")
            {
                AllowNone = true
            };
            var pick = editor.GetNestedEntity(options);
            if (pick.Status == PromptStatus.None)
            {
                if (layers.Count > 0 || supports)
                    return layers;
                editor.WriteMessage($"\n请至少选一个{description}图层，按 Esc 可取消。");
                continue;
            }
            if (pick.Status != PromptStatus.OK)
                return null;

            using var transaction = database.TransactionManager.StartOpenCloseTransaction();
            if (transaction.GetObject(pick.ObjectId, OpenMode.ForRead) is not Entity entity ||
                (supports ? !IsSupport(entity) : beamEdges ? !IsEdge(entity) : !IsAnnotationSample(entity)))
            {
                editor.WriteMessage($"\n请点选{description}。");
                continue;
            }

            Entity layerSource = entity;
            if (layerSource.Layer == "0" && entity is AttributeReference &&
                transaction.GetObject(entity.OwnerId, OpenMode.ForRead) is BlockReference owner)
                layerSource = owner;

            foreach (ObjectId parent in pick.GetContainers() ?? new ObjectId[0])
            {
                if (layerSource.Layer != "0")
                    break;
                if (transaction.GetObject(parent, OpenMode.ForRead) is BlockReference container)
                    layerSource = container;
            }
            if (layers.Add(layerSource.LayerId))
            {
                string name = layerSource.Layer;
                int count = preview.HighlightLayer(transaction, layerSource.LayerId, beamEdges || supports);
                transaction.Commit();
                editor.UpdateScreen();
                editor.WriteMessage($"\n已加入图层 {name}，高亮 {count} 个图元。");
            }
            else
                editor.WriteMessage($"\n图层 {layerSource.Layer} 已选，跳过重复选择。");
        }
    }

    internal void Read(IEnumerable<ObjectId> ids)
    {
        var walker = new BeamEntityWalker(_transaction, (entity, layer, transform, _) =>
        {
            if (_edgeLayers.Contains(layer))
                ReadEdge(entity, transform);
            if (_supportLayers.Contains(layer) && IsSupport(entity))
                ReadSupport((Polyline)entity, transform);
            if (_labelLayers.Contains(layer))
            {
                ReadLabel(entity, transform);
                // Native LEADER is distinct from beam geometry even on a shared layer.
                // Plain lines/polylines on a beam layer remain excluded to prevent self-matching.
                if ((entity is Leader || !_edgeLayers.Contains(layer)) &&
                    TryGetLeaderPoints(entity, out var points))
                {
                    var segments = new List<BeamEdge>();
                    bool intersects = false;
                    for (int i = 1; i < points.Count; i++)
                    {
                        var a = points[i - 1].TransformBy(transform);
                        var b = points[i].TransformBy(transform);
                        intersects |= _window.Intersects(a, b);
                        segments.Add(new BeamEdge(a.X, a.Y, b.X, b.Y));
                    }
                    // Preserve real endpoints: clipping the tail would invent
                    // an anchor, while dropping crossing paths loses callouts.
                    if (intersects)
                        LeaderStrokes.Add(new BeamLeaderPath(segments, entity is Leader));
                }
            }
        });
        foreach (ObjectId id in ids)
            walker.Visit(id);
    }

    internal static bool IsEdge(Entity entity) => entity is Line || entity is Polyline;
    private static bool IsSupport(Entity entity)
    {
        if (entity is not Polyline path || !path.Closed || path.NumberOfVertices < 3) return false;
        for (int i = 0; i < path.NumberOfVertices; i++)
            if (Math.Abs(path.GetBulgeAt(i)) > 1e-10) return false;
        return true;
    }

    private void ReadSupport(Polyline path, Matrix3d transform)
    {
        var outline = new List<BeamEdge>();
        bool intersects = false;
        for (int i = 0; i < path.NumberOfVertices; i++)
        {
            var a = path.GetPoint3dAt(i).TransformBy(transform);
            var b = path.GetPoint3dAt((i + 1) % path.NumberOfVertices).TransformBy(transform);
            intersects |= _window.Intersects(a, b);
            outline.Add(new BeamEdge(a.X, a.Y, b.X, b.Y));
        }
        if (!intersects) return;
        var support = BeamSupport.Create(outline);
        if (support != null) Supports.Add(support);
        else SkippedSupports++;
    }
    internal static bool IsLabel(Entity entity) => entity is DBText || entity is MText || entity is MLeader;

    internal static bool IsAnnotationSample(Entity entity) => IsLabel(entity) ||
        TryGetLeaderPoints(entity, out _);

    private static bool TryGetLeaderPoints(Entity entity, out List<Point3d> points)
    {
        points = new List<Point3d>();
        if (entity is Line line)
        {
            points.Add(line.StartPoint);
            points.Add(line.EndPoint);
        }
        else if (entity is Leader leader && !leader.IsSplined && leader.NumVertices >= 2)
        {
            for (int i = 0; i < leader.NumVertices; i++)
                points.Add(leader.VertexAt(i));
        }
        else if (entity is Polyline path && !path.Closed && path.NumberOfVertices >= 2 &&
                 path.NumberOfVertices <= 4)
        {
            for (int i = 0; i < path.NumberOfVertices - 1; i++)
                if (Math.Abs(path.GetBulgeAt(i)) > 1e-10)
                    return false;
            for (int i = 0; i < path.NumberOfVertices; i++)
                points.Add(path.GetPoint3dAt(i));
        }
        return points.Count >= 2 && points[0].DistanceTo(points[points.Count - 1]) > 0.001;
    }

    private void ReadEdge(Entity entity, Matrix3d transform)
    {
        if (entity is Line line)
        {
            _window.AddEdge(line.StartPoint.TransformBy(transform), line.EndPoint.TransformBy(transform), Edges);
        }
        else if (entity is Polyline path)
        {
            int vertices = path.NumberOfVertices;
            int segments = path.Closed ? vertices : vertices - 1;
            for (int i = 0; i < segments; i++)
            {
                if (Math.Abs(path.GetBulgeAt(i)) > 1e-10)
                {
                    SkippedArcs++;
                    continue;
                }
                _window.AddEdge(path.GetPoint3dAt(i).TransformBy(transform),
                    path.GetPoint3dAt((i + 1) % vertices).TransformBy(transform), Edges);
            }
        }
    }

    private void ReadLabel(Entity entity, Matrix3d transform)
    {
        if (entity is DBText text)
        {
            Point3d point = text.IsDefaultAlignment ? text.Position : text.AlignmentPoint;
            AddLabel(text.TextString, point, text.Height, transform, point, text.Rotation, text);
        }
        else if (entity is MText multiText)
        {
            AddLabel(multiText.Text, multiText.Location, multiText.TextHeight, transform, multiText.Location, multiText.Rotation, multiText);
        }
        else if (entity is MLeader leader && leader.ContentType == ContentType.MTextContent)
        {
            using MText? leaderText = leader.MText;
            if (leaderText == null)
                return;
            Point3d? arrow = null;
            int arrowCount = 0;
            foreach (int group in leader.GetLeaderIndexes())
                foreach (int line in leader.GetLeaderLineIndexes(group))
                {
                    arrowCount++;
                    arrow = leader.GetFirstVertex(line);
                }
            AddLabel(leaderText.Text, leader.TextLocation, leaderText.TextHeight, transform,
                arrowCount == 1 ? arrow : null, leaderText.Rotation, explicitLeader: true);
        }
    }

    private void AddLabel(string content, Point3d point, double height, Matrix3d transform,
        Point3d? localAnchor, double rotation, Entity? textEntity = null, bool explicitLeader = false)
    {
        Point3d origin = point.TransformBy(transform);
        Point3d? anchor = localAnchor?.TransformBy(transform);
        bool useAnchor = anchor.HasValue && _window.Contains(anchor.Value);
        if (!_window.Contains(origin) && !useAnchor)
            return;

        height = new Vector3d(0, height, 0).TransformBy(transform).Length;
        SectionLabel? label = SectionLabel.ReadAnnotation(content, origin.X, origin.Y, height);
        if (label == null)
        {
            UnreadLabels++;
            return;
        }
        label.AnchorX = useAnchor ? anchor!.Value.X : double.NaN;
        label.AnchorY = useAnchor ? anchor!.Value.Y : double.NaN;
        if (textEntity?.Bounds is Extents3d bounds)
        {
            bounds.TransformBy(transform);
            label.Bounds = bounds;
        }
        var direction = new Vector3d(Math.Cos(rotation), Math.Sin(rotation), 0).TransformBy(transform);
        double planar = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
        label.AxisX = planar > 1e-10 ? direction.X / planar : 0;
        label.AxisY = planar > 1e-10 ? direction.Y / planar : 0;
        label.HasExplicitLeader = explicitLeader;
        Labels.Add(label);
    }
}

// Preview and measurement follow the same block instances and effective layers.
internal sealed class BeamEntityWalker
{
    private readonly Transaction _transaction;
    private readonly Dictionary<ObjectId, bool> _layerVisibility = new();
    private readonly List<ObjectId> _containers = new();
    private readonly Action<Entity, ObjectId, Matrix3d, List<ObjectId>> _onLeaf;

    internal BeamEntityWalker(Transaction transaction, Action<Entity, ObjectId, Matrix3d, List<ObjectId>> onLeaf)
    {
        _transaction = transaction;
        _onLeaf = onLeaf;
    }

    internal void Visit(ObjectId id) => ReadEntity(id, Matrix3d.Identity, ObjectId.Null);

    private void ReadEntity(ObjectId id, Matrix3d transform, ObjectId inheritedLayer)
    {
        if (_transaction.GetObject(id, OpenMode.ForRead) is not Entity entity || !entity.Visible)
            return;

        if (entity is AttributeDefinition definitionText && (!definitionText.Constant || definitionText.Invisible) ||
            entity is AttributeReference attributeText && attributeText.Invisible)
            return;
        ObjectId layer = entity.Layer == "0" && !inheritedLayer.IsNull ? inheritedLayer : entity.LayerId;
        if (!IsVisible(layer))
            return;

        if (entity is BlockReference block)
        {
            _containers.Add(id);
            foreach (ObjectId attribute in block.AttributeCollection)
                ReadEntity(attribute, transform, layer);

            var definition = (BlockTableRecord)_transaction.GetObject(block.BlockTableRecord, OpenMode.ForRead);
            if (!definition.IsFromExternalReference && !definition.IsFromOverlayReference)
            {
                Matrix3d nested = transform * block.BlockTransform;
                foreach (ObjectId child in definition)
                    ReadEntity(child, nested, layer);
            }
            _containers.RemoveAt(_containers.Count - 1);
            return;
        }

        _onLeaf(entity, layer, transform, _containers);
    }

    private bool IsVisible(ObjectId layer)
    {
        if (_layerVisibility.TryGetValue(layer, out bool visible))
            return visible;
        var record = (LayerTableRecord)_transaction.GetObject(layer, OpenMode.ForRead);
        visible = !record.IsOff && !record.IsFrozen;
        _layerVisibility.Add(layer, visible);
        return visible;
    }
}
