using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Graphics=Autodesk.AutoCAD.GraphicsInterface;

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

    private readonly List<Polyline> _overlays=new();
    private readonly IntegerCollection _viewports=new();
    private double _width;

    // Use clipped world-space geometry. Native nested highlights can address
    // the same definition leaf in many different (including mirrored) inserts.
    internal bool HighlightWindowObject(Transaction tx,LayerPreviewIndex<ObjectId>.Entry item)
    {
        int first=_overlays.Count;
        try
        {
            if(_width<=0)
            {
                using var view=_editor.GetCurrentView();
                _width=Math.Max(0.001,Math.Min(view.Width,view.Height)/450);
            }
            var edges=item.Edges;
            for(int i=0;i<edges.Length;)
            {
                int start=i;
                var point=new Point2d(edges[i].X,edges[i].Y);
                var p=new Polyline();
                bool added=false;
                try
                {
                    p.ColorIndex=6;
                    p.AddVertexAt(0,point,0,_width,_width);
                    while(i<edges.Length)
                    {
                        var e=edges[i];
                        if(point.GetDistanceTo(new Point2d(e.X,e.Y))>1e-6)break;
                        point=new Point2d(e.X+e.U*e.Length,e.Y+e.V*e.Length);
                        i++;
                        if(i-start>=3&&point.GetDistanceTo(p.GetPoint2dAt(0))<1e-6)
                        {
                            p.Closed=true;
                            break;
                        }
                        p.AddVertexAt(i-start,point,0,_width,_width);
                    }
                    added=Graphics.TransientManager.CurrentTransientManager.AddTransient(p,
                        Graphics.TransientDrawingMode.DirectTopmost,128,_viewports);
                    if(!added)throw new InvalidOperationException();
                    _overlays.Add(p);
                }
                finally{if(!added)p.Dispose();}
            }
            return true;
        }
        catch(Exception ex) when(ex is Autodesk.AutoCAD.Runtime.Exception||ex is InvalidOperationException)
        {
            RemoveOverlays(first);
            return HighlightPath(tx,item.Path);
        }
    }

    private void RemoveOverlays(int first)
    {
        for(int i=_overlays.Count-1;i>=first;i--)
        {
            var p=_overlays[i];
            try{Graphics.TransientManager.CurrentTransientManager.EraseTransient(p,_viewports);}
            catch(Autodesk.AutoCAD.Runtime.Exception){_refresh=true;}
            finally{p.Dispose();_overlays.RemoveAt(i);}
        }
    }
    private bool _refresh;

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

    internal static string PathKey(ObjectId[] path) => string.Join("/", Array.ConvertAll(path, id => id.Handle.ToString()));

    internal bool HighlightPath(Transaction transaction, ObjectId[] path)
    {
        string key = PathKey(path);
        if (_activePaths.Contains(key)) return true;
        if (!SetHighlight(transaction, path, true)) return false;
        _activePaths.Add(key);
        _highlighted.Add(path);
        return true;
    }

    internal int SyncPaths(Dictionary<string,ObjectId[]> desired)
    {
        using var tx = _database.TransactionManager.StartOpenCloseTransaction();
        bool refresh = false;
        for (int i = _highlighted.Count - 1; i >= 0; i--)
        {
            var path = _highlighted[i];
            string key = PathKey(path);
            if (desired.ContainsKey(key)) continue;
            if (!SetHighlight(tx, path, false)) refresh = true;
            _activePaths.Remove(key);
            _highlighted.RemoveAt(i);
        }
        if (refresh)
        {
            // A view refresh clears transient graphics; rebuild the active set.
            foreach (var path in _highlighted) SetHighlight(tx, path, false);
            _highlighted.Clear();
            _activePaths.Clear();
            _editor.Regen();
        }
        foreach (var path in desired.Values) HighlightPath(tx, path);
        tx.Commit();
        _editor.UpdateScreen();
        return _highlighted.Count;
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
        if (_highlighted.Count == 0 && _overlays.Count==0 && !_refresh)return;
        RemoveOverlays(0);
        using var transaction = _database.TransactionManager.StartOpenCloseTransaction();
        bool refresh = false;
        foreach (var path in _highlighted)
            if (!SetHighlight(transaction, path, false))
                refresh = true;
        transaction.Commit();
        _highlighted.Clear();
        _activePaths.Clear();
        if (refresh||_refresh)
            _editor.Regen();
        else
            _editor.UpdateScreen();
    }
}
