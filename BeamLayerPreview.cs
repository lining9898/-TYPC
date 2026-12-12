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
    private readonly List<ObjectId[]> _highlighted = new();
    private readonly HashSet<string> _activePaths = new();

    internal BeamLayerPreview(Database database, Editor editor)
    {
        _database = database;
        _editor = editor;
    }

    internal int HighlightLayer(Transaction transaction, ObjectId layer, BeamReviewRole role, bool edgeLayer)
    {
        int count = 0;
        var space = (BlockTableRecord)transaction.GetObject(_database.CurrentSpaceId, OpenMode.ForRead);
        var walker = new BeamEntityWalker(transaction, (entity, effectiveLayer, _, containers) =>
        {
            if (effectiveLayer != layer || !BeamReviewSelection.IsSample(entity, transaction, role, edgeLayer))
                return;
            var path = new ObjectId[containers.Count + 1];
            containers.CopyTo(path);
            path[containers.Count] = entity.ObjectId;
            if (HighlightPath(transaction, path)) count++;
        });
        foreach (ObjectId id in space) walker.Visit(id);
        return count;
    }

    internal bool HighlightPath(Transaction transaction, ObjectId[] path)
    {
        string key = string.Join("/", Array.ConvertAll(path, id => id.Handle.ToString()));
        if (_activePaths.Contains(key)) return true;
        if (!SetHighlight(transaction, path, true)) return false;
        _activePaths.Add(key);
        _highlighted.Add(path);
        return true;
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
        _activePaths.Clear();
        if (refresh)
            _editor.Regen();
        else
            _editor.UpdateScreen();
    }
}
