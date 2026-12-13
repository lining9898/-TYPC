using System;
using System.Collections.Generic;

namespace CadDrawingNumber;

// Only display paths are bounded. Counts and review geometry are complete.
internal sealed class LayerPreviewIndex<T> where T:notnull
{
    internal const int MaxSamples=32;
    internal readonly Dictionary<T,int> Counts=new Dictionary<T,int>();
    private readonly Dictionary<T,List<T[]>> paths=new Dictionary<T,List<T[]>>();

    internal void Add(T layer,List<T> containers,T leaf)
    {
        Counts.TryGetValue(layer,out int count);
        Counts[layer]=count+1;
        if(count>=MaxSamples)return;
        if(!paths.TryGetValue(layer,out var list))paths[layer]=list=new List<T[]>();
        var path=new T[containers.Count+1];
        containers.CopyTo(path);
        path[containers.Count]=leaf;
        list.Add(path);
    }
    internal IEnumerable<T[]> Samples(T layer)
    {
        if(paths.TryGetValue(layer,out var list))return list;
        return new T[0][];
    }
}
