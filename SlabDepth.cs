using System;
using System.Collections.Generic;
using System.Linq;

namespace CadDrawingNumber;

internal sealed class SlabDepth
{
    private sealed class Span
    {
        internal readonly double start,end,offset;
        internal Span(double a,double b,double d){start=a;end=b;offset=d;}
    }
    internal readonly double Depth,X,Y;
    internal readonly bool AtEnd;
    internal SlabDepth(double depth,double x,double y,bool atEnd=false){Depth=depth;X=x;Y=y;AtEnd=atEnd;}

    // Work in the contour edge's tangent/normal frame. Never pair faces
    // that do not cover the same portion of the edge.
    internal static SlabDepth? Measure(BeamEdge edge,int inside,IEnumerable<BeamEdge> supports,double maxWidth)
    {
        const double eps=1e-6;
        var spans=new List<Span>();
        foreach(var face in supports)
        {
            if(Math.Abs(edge.U*face.V-edge.V*face.U)>eps)continue;
            double x=face.X-edge.X,y=face.Y-edge.Y;
            double offset=edge.U*y-edge.V*x;
            if(Math.Abs(offset)>2*maxWidth+eps)continue;
            double a=x*edge.U+y*edge.V;
            double b=a+face.Length*(edge.U*face.U+edge.V*face.V);
            double start=Math.Max(0,Math.Min(a,b)),end=Math.Min(edge.Length,Math.Max(a,b));
            if(end-start>eps)spans.Add(new Span(start,end,offset));
        }
        if(spans.Count<2)return null;
        var cuts=spans.SelectMany(s=>new[]{s.start,s.end}).Distinct().OrderBy(d=>d).ToArray();
        SlabDepth? worst=null;
        for(int i=1;i<cuts.Length;i++)
        {
            if(cuts[i]-cuts[i-1]<eps)continue;
            double t=(cuts[i]+cuts[i-1])/2;
            var offsets=new List<double>();
            foreach(double d in spans.Where(s=>s.start<t&&s.end>t).Select(s=>s.offset).OrderBy(d=>d))
                if(offsets.Count==0||d-offsets.Last()>eps)offsets.Add(d);
            int right=offsets.FindIndex(d=>d>=-eps);
            if(right<0)continue;
            if(Math.Abs(offsets[right])<=eps)
            {
                bool negativeFace=right>0&&-offsets[right-1]<=maxWidth+eps;
                bool positiveFace=right+1<offsets.Count&&offsets[right+1]<=maxWidth+eps;
                if(negativeFace||positiveFace)
                {
                    double flush=inside>0&&!negativeFace?offsets[right+1]:
                        inside<0&&!positiveFace?-offsets[right-1]:0;
                    if(worst==null||flush>worst.Depth)
                        worst=new SlabDepth(flush,edge.X+edge.U*t,edge.Y+edge.V*t);
                }
                continue;
            }
            if(right==0)continue;
            double left=-offsets[right-1],positive=offsets[right],width=left+positive;
            if(width>maxWidth+eps)continue;
            // Reject gaps between two adjacent, narrower parallel supports.
            if(right>=2&&offsets[right-1]-offsets[right-2]<width-eps ||
               right+1<offsets.Count&&offsets[right+1]-offsets[right]<width-eps)continue;
            double depth=inside>0?positive:inside<0?left:Math.Min(left,positive);
            if(worst==null||depth>worst.Depth)
                worst=new SlabDepth(depth,edge.X+edge.U*t,edge.Y+edge.V*t);
        }
        return worst;
    }
    internal bool Exceeds(double limit)=>Depth>limit+1e-6;
}

internal sealed class ColumnOutline
{
    internal readonly string Layer;
    internal readonly BeamEdge[] Edges;
    internal ColumnOutline(string layer,BeamEdge[] edges){Layer=layer;Edges=edges;}

    internal SlabDepth? Measure(BeamEdge edge,int inside,double maxWidth,bool originalStart=true,bool originalEnd=true)
    {
        var hit=SlabDepth.Measure(edge,inside,Edges,maxWidth);
        if(hit==null||hit.Depth<=0)return hit;
        // Find the connected interval inside this column containing the measured point.
        // A crossing-window clip must never create a new physical slab endpoint.
        const double eps=1e-6;
        double t=(hit.X-edge.X)*edge.U+(hit.Y-edge.Y)*edge.V;
        double lo=double.NegativeInfinity,hi=double.PositiveInfinity;
        foreach(var face in Edges)
        {
            double x=face.X-edge.X,y=face.Y-edge.Y;
            double a=edge.U*y-edge.V*x;
            double b=a+face.Length*(edge.U*face.V-edge.V*face.U);
            if(Math.Abs(a)<eps)a=0;
            if(Math.Abs(b)<eps)b=0;
            if((a>0)==(b>0))continue;
            double cross=x*edge.U+y*edge.V+face.Length*(edge.U*face.U+edge.V*face.V)*a/(a-b);
            if(cross<t)lo=Math.Max(lo,cross);
            else hi=Math.Min(hi,cross);
        }
        if(double.IsInfinity(lo)||double.IsInfinity(hi))return hit;
        double length,mid;
        if(originalEnd&&lo>eps&&hi>edge.Length+eps)
        {
            length=edge.Length-lo;mid=(lo+edge.Length)/2;
        }
        else if(originalStart&&lo < -eps&&hi<edge.Length-eps)
        {
            length=hi;mid=hi/2;
        }
        else return hit;
        // A long run along a column face is a side overlap, not a short end intrusion.
        if(length<=eps||length>=hit.Depth)return hit;
        return new SlabDepth(length,edge.X+mid*edge.U,edge.Y+mid*edge.V,true);
    }
}
