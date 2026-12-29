using System;
using System.Collections.Generic;
using System.Linq;

namespace CadDrawingNumber;

internal static class BlockLayerPath
{
    // Native nested picks can include the owning entity of a subgraphic
    // among the containers. Only INSERTs belong in a highlight/edit path.
    internal static (T[] Path,T Member) Resolve<T>(T space,HashSet<T> selected,
        IEnumerable<T> containers,T hit,Func<T,T> ownerOf,Func<T,T?> definitionOf) where T:struct
    {
        var ids=EqualityComparer<T>.Default;
        var candidates=containers.Distinct().ToArray();
        var roots=candidates.Where(selected.Contains).ToArray();
        if(roots.Length!=1||!ids.Equals(ownerOf(roots[0]),space)||ids.Equals(ownerOf(hit),space))
            throw new InvalidOperationException("请点选已选父块内的图元。");

        var members=candidates.Concat(new[]{hit}).Distinct().ToLookup(ownerOf);
        var path=new List<T>();
        var seen=new HashSet<T>{space};
        var current=roots[0];
        while(true)
        {
            var definition=definitionOf(current);
            if(!definition.HasValue)
            {
                if(path.Count==0)throw new InvalidOperationException("无法确认所选父块，请重新选择。");
                return (path.ToArray(),current);
            }
            if(!seen.Add(definition.Value))
                throw new InvalidOperationException("图块存在循环引用，已跳过本次点选。");
            path.Add(current);
            var children=members[definition.Value].Take(2).ToArray();
            if(children.Length!=1)
                throw new InvalidOperationException(children.Length==0
                    ?"未找到可编辑的块内图元，请点选图元的其他位置。"
                    :"该位置对应多个块内对象，请点选不重叠的位置。");
            current=children[0];
        }
    }
}
