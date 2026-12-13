using System;

namespace CadDrawingNumber;

internal static class SlabLayerPolicy
{
    internal static string Leaf(string name)
    {
        int last=Math.Max(name.LastIndexOf('$'),name.LastIndexOf('|'));
        return name.Substring(last+1);
    }

    internal static bool Beam(string layer)
    {
        switch(Leaf(layer).ToUpperInvariant())
        {
            case "S-BEAM":case "S-BEAM-DASH":case "S-BEAM-SECD":case "S-BEAM-SECD-DASH":
                return true;
            default:return false;
        }
    }

    internal static int Initial(string layer,int saved,bool explicitIgnore)
    {
        if(saved!=0||explicitIgnore)return saved;
        return Beam(layer)?3:0;
    }

    internal static bool Readable(string dxf)
    {
        switch(dxf.ToUpperInvariant())
        {
            case "LINE":case "LWPOLYLINE":case "POLYLINE":case "INSERT":case "MLINE":return true;
            default:return false;
        }
    }
}
