using System.Collections.Generic;

namespace CadDrawingNumber;

// One entry per in-window instance, even for repeated inserts of the same block.
internal sealed class LayerPreviewIndex<T> where T:notnull
{
    internal sealed class Entry
    {
        internal readonly T[] Path;
        internal readonly BeamEdge[] Edges;
        internal Entry(T[] path,BeamEdge[] edges){Path=path;Edges=edges;}
    }
    internal readonly Dictionary<T,int> Counts=new Dictionary<T,int>();
    private readonly Dictionary<T,List<Entry>> entries=new Dictionary<T,List<Entry>>();

    internal void Add(T layer,List<T> containers,T leaf,BeamEdge[] edges)
    {
        if(edges.Length==0)return;
        if(!entries.TryGetValue(layer,out var list))entries[layer]=list=new List<Entry>();
        var path=new T[containers.Count+1];
        containers.CopyTo(path);
        path[containers.Count]=leaf;
        list.Add(new Entry(path,edges));
        Counts[layer]=list.Count;
    }
    internal IEnumerable<Entry> Objects(T layer)
    {
        if(entries.TryGetValue(layer,out var list))return list;
        return new Entry[0];
    }
}
