using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace CadDrawingNumber;

internal sealed class BeamLayerPreview : IDisposable
{
    private readonly Database _database;
    private readonly Editor _editor;
    private readonly Dictionary<ObjectId, List<ObjectId[]>> _edges = new();
    private readonly Dictionary<ObjectId, List<ObjectId[]>> _labels = new();
    private readonly List<ObjectId[]> _highlighted = new();
    private bool _indexed;

    internal BeamLayerPreview(Database database, Editor editor)
    {
        _database = database;
        _editor = editor;
    }

    internal int HighlightLayer(Transaction transaction, ObjectId layer, bool beamEdges)
    {
        if (!_indexed)
        {
            var space = (BlockTableRecord)transaction.GetObject(_database.CurrentSpaceId, OpenMode.ForRead);
            var walker = new BeamEntityWalker(transaction, (entity, id, transform, containers) =>
                IndexEntity(transaction, entity, id, transform, containers));
            foreach (ObjectId id in space)
                walker.Visit(id);
            _indexed = true;
        }

        var index = beamEdges ? _edges : _labels;
        if (!index.TryGetValue(layer, out var paths))
            return 0;
        int before = _highlighted.Count;
        foreach (var path in paths)
            if (SetHighlight(transaction, path, true))
                _highlighted.Add(path);
        return _highlighted.Count - before;
    }

    private void IndexEntity(Transaction transaction, Entity entity, ObjectId layer, Matrix3d transform, List<ObjectId> containers)
    {
        if (BeamReviewSelection.IsEdge(entity))
            IndexPath(_edges, entity, layer, containers);
        if (BeamReviewSelection.IsAnnotationSample(entity, transaction))
            IndexPath(_labels, entity, layer, containers);
    }

    private static void IndexPath(Dictionary<ObjectId, List<ObjectId[]>> index, Entity entity,
        ObjectId layer, List<ObjectId> containers)
    {
        if (!index.TryGetValue(layer, out var paths))
        {
            paths = new List<ObjectId[]>();
            index.Add(layer, paths);
        }
        var path = new ObjectId[containers.Count + 1];
        containers.CopyTo(path);
        path[containers.Count] = entity.ObjectId;
        paths.Add(path);
    }

    private static bool SetHighlight(Transaction transaction, ObjectId[] path, bool enable)
    {
        try
        {
            if (path[0].IsErased || transaction.GetObject(path[0], OpenMode.ForRead) is not Entity root)
                return false;
            if (path.Length == 1)
            {
                if (enable) root.Highlight();
                else root.Unhighlight();
            }
            else
            {
                // Only the selected leaf of this insertion should light up.
                var subentity = new FullSubentityPath(path, new SubentityId(SubentityType.Null, IntPtr.Zero));
                if (enable) root.Highlight(subentity, false);
                else root.Unhighlight(subentity, false);
            }
            return true;
        }
        catch (Autodesk.AutoCAD.Runtime.Exception)
        {
            // One unsupported graphics marker must not interrupt cleanup of the other instances.
            return false;
        }
    }

    public void Dispose()
    {
        if (_highlighted.Count == 0)
            return;
        using var transaction = _database.TransactionManager.StartOpenCloseTransaction();
        bool refresh = false;
        foreach (var path in _highlighted)
            if (!SetHighlight(transaction, path, false))
                refresh = true;
        transaction.Commit();
        _highlighted.Clear();
        if (refresh)
            _editor.Regen();
        else
            _editor.UpdateScreen();
    }
}
