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

    // Extents are in WCS. Transform all eight corners to UCS before comparing,
    // so a rotated UCS still produces the same window region.
    internal bool Intersects(Extents3d extents)
    {
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        for (int ix = 0; ix < 2; ix++)
            for (int iy = 0; iy < 2; iy++)
                for (int iz = 0; iz < 2; iz++)
                {
                    var corner = new Point3d(
                        ix == 0 ? extents.MinPoint.X : extents.MaxPoint.X,
                        iy == 0 ? extents.MinPoint.Y : extents.MaxPoint.Y,
                        iz == 0 ? extents.MinPoint.Z : extents.MaxPoint.Z).TransformBy(_worldToUcs);
                    minX = Math.Min(minX, corner.X); maxX = Math.Max(maxX, corner.X);
                    minY = Math.Min(minY, corner.Y); maxY = Math.Max(maxY, corner.Y);
                }
        const double epsilon = 1e-7;
        return minX <= Upper.X + epsilon && maxX >= Lower.X - epsilon &&
               minY <= Upper.Y + epsilon && maxY >= Lower.Y - epsilon;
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
    private readonly HashSet<ObjectId> _centralLayers;
    private readonly HashSet<ObjectId> _localLayers;
    private readonly HashSet<ObjectId> _leaderLayers;
    private readonly HashSet<ObjectId> _supportLayers;

    internal readonly List<BeamEdge> Edges = new();
    internal readonly List<BeamLeaderPath> LeaderStrokes = new();
    internal readonly List<SectionLabel> Labels = new();
    internal readonly List<BeamSupport> Supports = new();
    internal int SkippedSupports { get; private set; }
    internal int UnreadLabels { get; private set; }
    internal int WrongRoleLabels { get; private set; }
    internal int UnselectedLocalLabels { get; private set; }
    internal int SkippedArcs { get; private set; }
    internal int NestedBeamEdges { get; private set; }

    internal BeamReviewSelection(Transaction transaction, BeamReviewWindow window,
        HashSet<ObjectId> edgeLayers, HashSet<ObjectId> centralLayers, HashSet<ObjectId> localLayers,
        HashSet<ObjectId> leaderLayers, HashSet<ObjectId> supportLayers)
    {
        _transaction = transaction;
        _window = window;
        _edgeLayers = edgeLayers;
        _centralLayers = centralLayers;
        _localLayers = localLayers;
        _leaderLayers = leaderLayers;
        _supportLayers = supportLayers;
    }

    internal static HashSet<ObjectId>? PickLayers(Editor editor, Database database, BeamLayerPreview preview,
        BeamReviewRole role, HashSet<ObjectId>? beamLayers = null, bool allowEmpty = false, string? edgeDescription = null,
        LayerPreviewIndex<ObjectId>? previews = null)
    {
        var layers = new HashSet<ObjectId>();
        string description = role switch
        {
            BeamReviewRole.Edge => edgeDescription ?? "梁边线",
            BeamReviewRole.Central => "集中标注",
            BeamReviewRole.Local => "原位截面尺寸",
            BeamReviewRole.Leader => "独立引线",
            _ => "柱/墙支座闭合轮廓"
        };
        if (role == BeamReviewRole.Support)
            editor.WriteMessage("\n可补选柱/墙支座图层；回车跳过。跨界无法确定时标为待核。");
        else if (role == BeamReviewRole.Central)
            editor.WriteMessage("\n集中组：点文字取所在图层，正式校审再筛集中标注；若只核原位截面可回车跳过。");
        else if (role == BeamReviewRole.Local)
            editor.WriteMessage("\n原位组：点选 400×800 一类的原位截面尺寸；与集中标注共层时，两组各选一次；确认图内没有要核的原位尺寸再跳过。");
        else if (role == BeamReviewRole.Leader)
            editor.WriteMessage("\n引线组：点选独立引线；MLeader 自带箭头从标注自动读取，不需要重复选。普通短线与梁边共层时不作为引线。");

        using var session=new ToolboxPrompt.LayerSession(editor,description);
        while (true)
        {
            var options = new PromptNestedEntityOptions(
                $"\n点选{description}（可点块内图元，已选 {layers.Count} 个图层，回车结束本组）: ")
            {
                AllowNone = true
            };
            options.Keywords.Add("Layers", "L", "图层列表(L)");
            var pick = session.Pick(options,layers.Count);
            if (pick.Status == PromptStatus.None)
            {
                if (layers.Count > 0 || role != BeamReviewRole.Edge || allowEmpty)
                    return layers;
                editor.WriteMessage($"\n请至少选一个{description}图层，按 Esc 可取消。");
                continue;
            }
            if (pick.Status == PromptStatus.Cancel)
                return null;
            if (pick.Status != PromptStatus.OK && pick.Status != PromptStatus.Keyword)
            {
                editor.WriteMessage("\n未能取得块内图元，可输入 L 从图层列表选择，或按 Esc 取消。");
                continue;
            }

            using var transaction = database.TransactionManager.StartOpenCloseTransaction();
            ObjectId layerId;
            ObjectId[]? clicked=null;
            if (pick.Status == PromptStatus.Keyword)
            {
                layerId = previews==null?ChooseLayer(editor, database, transaction, ObjectId.Null, role, beamLayers):
                    SelectLayerName(editor,transaction,ObjectId.Null,previews.Counts);
            }
            else
            {
                if (transaction.GetObject(pick.ObjectId, OpenMode.ForRead) is not Entity picked)
                {
                    editor.WriteMessage($"\n请点选{description}。");
                    continue;
                }
                Entity entity = BeamPolylineGeometry.ResolvePickedEntity(transaction, picked);
                if (entity is BlockReference block)
                    layerId = ChooseLayer(editor, database, transaction, block.ObjectId, role, beamLayers);
                else
                {
                    bool textLayerPick = entity.Layer != "梁截面校审_结果" &&
                        BeamReviewRolePolicy.CanPickLayerFromText(role, entity is DBText || entity is MText ||
                            entity is MLeader textLeader && textLeader.ContentType == ContentType.MTextContent);
                    if (!textLayerPick && !(previews!=null && role==BeamReviewRole.Edge && entity is Mline) && !IsSample(entity, transaction, role))
                    {
                        editor.WriteMessage($"\n选中对象为 {entity.GetType().Name}，不属于可读取的{description}；可输入 L 列出图层。");
                        continue;
                    }
                    var containers = new List<LayerContainer<ObjectId, ObjectId>>();
                    if (entity is AttributeReference && transaction.GetObject(entity.OwnerId, OpenMode.ForRead) is BlockReference owner)
                        containers.Add(new LayerContainer<ObjectId, ObjectId>(owner.ObjectId, owner.OwnerId, owner.LayerId));
                    var instances=new Dictionary<ObjectId,ObjectId>();
                    foreach (ObjectId parent in pick.GetContainers() ?? new ObjectId[0])
                        if (transaction.GetObject(parent, OpenMode.ForRead) is BlockReference container)
                        {
                            instances[container.BlockTableRecord]=parent;
                            containers.Add(new LayerContainer<ObjectId, ObjectId>(container.BlockTableRecord, container.OwnerId, container.LayerId));
                        }
                    var layerTable = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
                    layerId = BeamNestedLayer.Resolve(entity.LayerId, entity.OwnerId, layerTable["0"], containers);
                    if(previews!=null)
                    {
                        var path=new List<ObjectId>{entity.ObjectId};
                        var parentId=entity.OwnerId;
                        for(int depth=0;depth<containers.Count;depth++)
                        {
                            var parent=containers.Find(c=>c.Definition==parentId);
                            if(parent==null)break;
                            parentId=parent.Owner;
                            path.Add(instances[parent.Definition]);
                        }
                        path.Reverse();
                        if(path.Count==containers.Count+1)clicked=path.ToArray();
                    }
                }
            }
            if (layerId.IsNull) continue;
            if (role == BeamReviewRole.Leader && beamLayers != null && beamLayers.Contains(layerId))
                editor.WriteMessage("\n引线与梁边共层：只读取标准 LEADER，不把普通线段或折线当作引线。");
            string layerName = ((LayerTableRecord)transaction.GetObject(layerId, OpenMode.ForRead)).Name;
            if (layers.Add(layerId))
            {
                int count=0;
                if(previews==null)
                    count=preview.HighlightLayer(transaction,layerId,role,beamLayers?.Contains(layerId)==true);
                else
                {
                    if(!previews.Counts.ContainsKey(layerId))
                    {
                        layers.Remove(layerId);
                        editor.WriteMessage($"\n图层 {layerName} 在检查范围内没有可用线段。");
                        continue;
                    }
                    if(clicked!=null&&preview.HighlightPath(transaction,clicked))count++;
                    foreach(var path in previews.Samples(layerId))
                    {
                        if(count>=LayerPreviewIndex<ObjectId>.MaxSamples)break;
                        if(clicked!=null&&System.Linq.Enumerable.SequenceEqual(path,clicked))continue;
                        if(preview.HighlightPath(transaction,path))count++;
                    }
                }
                transaction.Commit();
                editor.UpdateScreen();
                editor.WriteMessage(previews==null?$"\n已加入图层 {layerName}，高亮 {count} 个图元。":
                    $"\n已加入图层 {layerName}，框内共 {previews.Counts[layerId]} 个图元，预览 {count} 个，检查全部。");
                if (count == 0)
                    editor.WriteMessage("\n该层已选，但没高亮到可读取对象。请核对图层和标注格式；可以继续选层。");
            }
            else
                editor.WriteMessage($"\n图层 {layerName} 已选，跳过重复选择。");
        }
    }

    internal static bool IsSample(Entity entity, Transaction transaction, BeamReviewRole role,
        bool edgeLayer = false)
    {
        if (entity.Layer == "梁截面校审_结果") return false;
        if (role == BeamReviewRole.Support) return IsSupport(entity, transaction);
        if (role == BeamReviewRole.Edge) return IsEdge(entity);
        if (role == BeamReviewRole.Leader)
            return BeamReviewRolePolicy.AcceptLeader(entity is Leader, edgeLayer, true) &&
                TryGetLeaderPoints(entity, transaction, out _);

        string? text = null;
        if (entity is DBText single) text = single.TextString;
        else if (entity is MText multi) text = multi.Text;
        else if (entity is MLeader leader && leader.ContentType == ContentType.MTextContent)
        {
            using MText? mtext = leader.MText;
            text = mtext?.Text;
        }
        if (text == null) return false;
        var label = SectionLabel.ReadAnnotation(text, 0, 0, 1);
        return label != null && BeamReviewRolePolicy.AcceptLabel(label.Id.Length > 0,
            role == BeamReviewRole.Central, role == BeamReviewRole.Local);
    }

    private static ObjectId ChooseLayer(Editor editor, Database database, Transaction transaction,
        ObjectId root, BeamReviewRole role, HashSet<ObjectId>? beamLayers)
    {
        var counts = new Dictionary<ObjectId, int>();
        var walker = new BeamEntityWalker(transaction, (entity, layer, _, __) =>
        {
            if (!IsSample(entity, transaction, role, beamLayers?.Contains(layer) == true)) return;
            counts.TryGetValue(layer, out int count);
            counts[layer] = count + 1;
        });
        if (!root.IsNull) walker.Visit(root);
        else
        {
            var space = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForRead);
            foreach (ObjectId id in space) walker.Visit(id);
        }
        return SelectLayerName(editor,transaction,root,counts);
    }

    private static ObjectId SelectLayerName(Editor editor,Transaction transaction,ObjectId root,Dictionary<ObjectId,int> counts)
    {
        if (counts.Count == 0)
        {
            editor.WriteMessage("\n未找到可读取的对应图元；请检查对象是否为代理对象、外部参照，或图层是否关闭/冻结。");
            return ObjectId.Null;
        }
        var names = new Dictionary<ObjectId, string>();
        foreach (ObjectId id in counts.Keys)
            names[id] = ((LayerTableRecord)transaction.GetObject(id, OpenMode.ForRead)).Name;
        var layers = new List<ObjectId>(counts.Keys);
        layers.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(names[a], names[b]));
        if (!root.IsNull && layers.Count == 1) return layers[0];
        editor.WriteMessage(root.IsNull ? "\n可读取的图层（含嵌套图块）：" : "\n该图块内包含多个图层，请选择所需图层：");
        for (int i = 0; i < layers.Count; i++)
            editor.WriteMessage($"\n{i + 1}. {names[layers[i]]}（{counts[layers[i]]} 个图元）");
        var result = editor.GetInteger(new PromptIntegerOptions("\n输入图层序号，回车返回点选: ")
        { AllowNone = true, LowerLimit = 1, UpperLimit = layers.Count });
        return result.Status == PromptStatus.OK ? layers[result.Value - 1] : ObjectId.Null;
    }

    internal void Read(IEnumerable<ObjectId> ids, double leaderEndpointTolerance)
    {
        var loose = new Dictionary<string, List<BeamEdge>>();
        var walker = new BeamEntityWalker(_transaction, (entity, layer, transform, containers) =>
        {
            if (entity.Layer == "梁截面校审_结果") return;
            if (_edgeLayers.Contains(layer))
            {
                int before = Edges.Count;
                ReadEdge(entity, transform);
                if (containers.Count > 0)
                    NestedBeamEdges += Edges.Count - before;
            }
            if (_supportLayers.Contains(layer) && IsSupport(entity, _transaction))
                ReadSupport(entity, transform);
            bool central = _centralLayers.Contains(layer);
            bool local = _localLayers.Contains(layer);
            if (central || local)
            {
                int first=Labels.Count;
                ReadLabel(entity,transform,central,local);
                for(int i=first;i<Labels.Count;i++)
                    Labels[i].Source=DrawingReader.Capture(_transaction,entity,layer,containers);
            }
            if (BeamReviewRolePolicy.AcceptLeader(entity is Leader, _edgeLayers.Contains(layer),
                    _leaderLayers.Contains(layer)) &&
                TryGetLeaderPoints(entity, _transaction, out var points))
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
                // Preserve actual endpoints, even when one lies outside the review window.
                if (intersects)
                {
                    if (entity is Line && segments.Count == 1 && segments[0].Length > 0.001)
                    {
                        // Do not assemble across layers or across distinct block insertions.
                        string key = layer.Handle.ToString() + "/" + string.Join("/", containers);
                        if (!loose.TryGetValue(key, out var fragments)) loose.Add(key, fragments = new List<BeamEdge>());
                        fragments.Add(segments[0]);
                    }
                    else
                        LeaderStrokes.Add(new BeamLeaderPath(segments, entity is Leader));
                }
            }
        });
        foreach (ObjectId id in ids)
            walker.Visit(id);
        foreach (var fragments in loose.Values)
            LeaderStrokes.AddRange(LeaderFragmentJoin.Join(fragments, leaderEndpointTolerance));
    }

    internal static bool IsEdge(Entity entity) => entity is Line || BeamPolylineGeometry.IsPolyline(entity);
    private static bool IsSupport(Entity entity, Transaction transaction)
    {
        return BeamPolylineGeometry.Read(entity, transaction, out var points, out var bulges, out bool closed) &&
            closed && points.Count >= 3 && BeamPolylineGeometry.IsStraight(bulges);
    }

    private void ReadSupport(Entity entity, Matrix3d transform)
    {
        if (!BeamPolylineGeometry.Read(entity, _transaction, out var points, out _, out _)) return;
        var outline = new List<BeamEdge>();
        bool intersects = false;
        for (int i = 0; i < points.Count; i++)
        {
            var a = points[i].TransformBy(transform);
            var b = points[(i + 1) % points.Count].TransformBy(transform);
            intersects |= _window.Intersects(a, b);
            outline.Add(new BeamEdge(a.X, a.Y, b.X, b.Y));
        }
        if (!intersects) return;
        var support = BeamSupport.Create(outline);
        if (support != null) Supports.Add(support);
        else SkippedSupports++;
    }
    internal static bool IsLabel(Entity entity) => entity is DBText || entity is MText || entity is MLeader;


    private static bool TryGetLeaderPoints(Entity entity, Transaction transaction, out List<Point3d> points)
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
        else if (BeamPolylineGeometry.Read(entity, transaction, out var vertices, out var bulges, out bool closed) &&
                 !closed && vertices.Count <= 4 && BeamPolylineGeometry.IsStraight(bulges))
        {
            points.AddRange(vertices);
        }
        return points.Count >= 2 && points[0].DistanceTo(points[points.Count - 1]) > 0.001;
    }

    private void ReadEdge(Entity entity, Matrix3d transform)
    {
        if (entity is Line line)
        {
            _window.AddEdge(line.StartPoint.TransformBy(transform), line.EndPoint.TransformBy(transform), Edges);
        }
        else if (BeamPolylineGeometry.Read(entity, _transaction, out var points, out var bulges, out bool closed))
        {
            int vertices = points.Count;
            int segments = closed ? vertices : vertices - 1;
            for (int i = 0; i < segments; i++)
            {
                if (Math.Abs(bulges[i]) > 1e-10)
                {
                    SkippedArcs++;
                    continue;
                }
                _window.AddEdge(points[i].TransformBy(transform),
                    points[(i + 1) % vertices].TransformBy(transform), Edges);
            }
        }
    }

    private void ReadLabel(Entity entity, Matrix3d transform, bool central, bool local)
    {
        if (entity is DBText text)
        {
            Point3d point = text.IsDefaultAlignment ? text.Position : text.AlignmentPoint;
            AddLabel(text.TextString, point, text.Height, transform, point, text.Rotation, central, local, text);
        }
        else if (entity is MText multiText)
        {
            AddLabel(multiText.Text, multiText.Location, multiText.TextHeight, transform, multiText.Location, multiText.Rotation, central, local, multiText);
        }
        else if (entity is MLeader leader && leader.ContentType == ContentType.MTextContent)
        {
            using MText? leaderText = leader.MText;
            if (leaderText == null)
                return;
            Point3d? arrow = null;
            Point3d? nextVertex = null;
            int arrowCount = 0;
            foreach (int group in leader.GetLeaderIndexes())
                foreach (int line in leader.GetLeaderLineIndexes(group))
                {
                    arrowCount++;
                    arrow = leader.GetFirstVertex(line);
                    if (arrowCount == 1 && leader.VerticesCount(line) > 1)
                        nextVertex = leader.GetVertex(line, 1);
                }
            AddLabel(leaderText.Text, leader.TextLocation, leaderText.TextHeight, transform,
                arrowCount == 1 ? arrow : null, leaderText.Rotation, central, local, explicitLeader: true,
                nextVertex: nextVertex);
        }
    }

    private void AddLabel(string content, Point3d point, double height, Matrix3d transform,
        Point3d? localAnchor, double rotation, bool central, bool local, Entity? textEntity = null, bool explicitLeader = false,
        Point3d? nextVertex = null)
    {
        Point3d origin = point.TransformBy(transform);
        Point3d? anchor = localAnchor?.TransformBy(transform);
        bool useAnchor = anchor.HasValue && _window.Contains(anchor.Value);
        if (!_window.Contains(origin) && !useAnchor)
            return;

        var direction = new Vector3d(Math.Cos(rotation), Math.Sin(rotation), 0).TransformBy(transform);
        var up = new Vector3d(-height * Math.Sin(rotation), height * Math.Cos(rotation), 0).TransformBy(transform);
        var frame = new BeamAnnotationFrame(direction.X, direction.Y, up.X, up.Y);
        if (!frame.Valid) { UnreadLabels++; return; }
        height = frame.Height;
        SectionLabel? label = SectionLabel.ReadAnnotation(content, origin.X, origin.Y, height);
        if (label == null)
        {
            UnreadLabels++;
            return;
        }
        if (!BeamReviewRolePolicy.AcceptLabel(label.Id.Length > 0, central, local))
        {
            WrongRoleLabels++;
            if (label.Id.Length == 0) UnselectedLocalLabels++;
            return;
        }
        label.AnchorX = useAnchor ? anchor!.Value.X : double.NaN;
        label.AnchorY = useAnchor ? anchor!.Value.Y : double.NaN;
        if (useAnchor && nextVertex.HasValue)
        {
            var tail = nextVertex.Value.TransformBy(transform);
            var terminal = new BeamEdge(tail.X, tail.Y, label.AnchorX, label.AnchorY);
            label.AnchorDirectionX = terminal.U;
            label.AnchorDirectionY = terminal.V;
        }
        if (textEntity?.Bounds is Extents3d bounds)
        {
            bounds.TransformBy(transform);
            label.Bounds = bounds;
        }
        label.TextRegion = TextRegion(textEntity, point, rotation, transform);
        label.AxisX = frame.U;
        label.AxisY = frame.V;
        label.HasExplicitLeader = explicitLeader;
        Labels.Add(label);
    }

    private static AnnotationBox? TextRegion(Entity? entity, Point3d point, double rotation, Matrix3d transform)
    {
        try
        {
            var corners = new List<Point3d>();
            if (entity is DBText text && Math.Abs(text.Normal.Z) > 0.999999)
            {
                // Flatten a transient clone before measuring glyph extents.
                // Rotating an already axis-aligned bounding box inflates it.
                using var clone = (DBText)text.Clone();
                var flatten = Matrix3d.Rotation(-rotation, text.Normal, point);
                clone.TransformBy(flatten);
                var bounds = clone.GeometricExtents;
                var restore = flatten.Inverse();
                corners.Add(bounds.MinPoint.TransformBy(restore));
                corners.Add(new Point3d(bounds.MaxPoint.X, bounds.MinPoint.Y, bounds.MinPoint.Z).TransformBy(restore));
                corners.Add(bounds.MaxPoint.TransformBy(restore));
                corners.Add(new Point3d(bounds.MinPoint.X, bounds.MaxPoint.Y, bounds.MinPoint.Z).TransformBy(restore));
            }
            else if (entity is MText multi)
            {
                var bounds = multi.GetBoundingPoints();
                if (bounds.Count < 4) return null;
                // AutoCAD returns top-left, top-right, bottom-left, bottom-right.
                corners.Add(bounds[0]); corners.Add(bounds[1]); corners.Add(bounds[3]); corners.Add(bounds[2]);
            }
            else return null;
            var xy = new double[8];
            for (int i = 0; i < 4; i++)
            {
                var world = corners[i].TransformBy(transform);
                xy[2 * i] = world.X; xy[2 * i + 1] = world.Y;
            }
            return AnnotationBox.FromCorners(xy);
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            // Some proxy/font combinations cannot calculate extents. Keep the
            // existing bounds/point fallback rather than aborting the review.
            return null;
        }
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
