using System.Collections.Generic;

namespace CadDrawingNumber;

internal sealed class LayerContainer<TId, TLayer>
{
    internal readonly TId Definition, Owner;
    internal readonly TLayer Layer;
    internal LayerContainer(TId definition, TId owner, TLayer layer)
    { Definition = definition; Owner = owner; Layer = layer; }
}

internal static class BeamNestedLayer
{
    // Resolve from the leaf's owner outward, rather than depending on the order
    // in which a selection API returns its nested block references.
    internal static TLayer Resolve<TId, TLayer>(TLayer layer, TId owner, TLayer zero,
        IList<LayerContainer<TId, TLayer>> containers)
    {
        var ids = EqualityComparer<TId>.Default;
        var layers = EqualityComparer<TLayer>.Default;
        var visited = new HashSet<TId>();
        while (layers.Equals(layer, zero) && visited.Add(owner))
        {
            LayerContainer<TId, TLayer>? parent = null;
            foreach (var container in containers)
                if (ids.Equals(container.Definition, owner)) { parent = container; break; }
            if (parent == null) break;
            layer = parent.Layer;
            owner = parent.Owner;
        }
        return layer;
    }
}
