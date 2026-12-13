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
    internal readonly bool Crossing;
    internal readonly string ReviewReason;
    // Keep the measured interval in world coordinates, including the sign of
    // the support offset. A result row must not re-pick a nearby support.
    internal readonly BeamEdge Segment,Contour;
    internal readonly double FaceX,FaceY;
    internal SlabDepth(BeamEdge edge,double mid,double length,double signedDepth,bool atEnd=false,bool crossing=false,string reviewReason="")
    {
        Contour=edge;
        Depth=Math.Abs(signedDepth);X=edge.X+mid*edge.U;Y=edge.Y+mid*edge.V;
        AtEnd=atEnd;Crossing=crossing;ReviewReason=reviewReason;
        Segment=new BeamEdge(X-length/2*edge.U,Y-length/2*edge.V,
            X+length/2*edge.U,Y+length/2*edge.V);
        FaceX=X-edge.V*signedDepth;FaceY=Y+edge.U*signedDepth;
    }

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
                        worst=new SlabDepth(edge,t,cuts[i]-cuts[i-1],inside<0?-flush:flush);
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
                worst=new SlabDepth(edge,t,cuts[i]-cuts[i-1],inside<0||inside==0&&left<=positive?-depth:depth);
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

    // Compare the complete edge set at 0.001 mm precision, independent of
    // winding and first vertex. Equal extents alone do not imply equal outlines.
    internal string GeometryKey()
    {
        string Point(double x,double y)=>Math.Round(x*1000)+","+Math.Round(y*1000);
        return string.Join(";",Edges.Select(e=>{
            string a=Point(e.X,e.Y),b=Point(e.X+e.Length*e.U,e.Y+e.Length*e.V);
            return string.CompareOrdinal(a,b)<=0?a+":"+b:b+":"+a;
        }).OrderBy(s=>s,StringComparer.Ordinal));
    }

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
        return new SlabDepth(edge,mid,length,length,atEnd:true);
    }
}

// Distances along a finite contour segment. A crossing must have a real
// entry and exit, with contour remaining on the outside at both ends.
internal static class SlabCrossings
{
    private const double Eps=1e-6;
    internal static bool Continues(BeamEdge a,BeamEdge b)=>
        a.Length>Eps&&b.Length>Eps&&a.U*b.U+a.V*b.V>0&&
        Math.Abs(a.U*b.V-a.V*b.U)*Math.Max(a.Length,b.Length)<=Eps;

    internal sealed class Cut
    {
        internal readonly double T;
        internal readonly BeamEdge Face;
        internal readonly int Sides;
        internal Cut(double t,BeamEdge face,int sides){T=t;Face=face;Sides=sides;}
    }

    internal static Cut? Intersect(BeamEdge e,BeamEdge face,bool polygon)
    {
        double x=face.X-e.X,y=face.Y-e.Y;
        double a=e.U*y-e.V*x;
        double b=a+face.Length*(e.U*face.V-e.V*face.U);
        if(Math.Abs(a)<Eps)a=0;
        if(Math.Abs(b)<Eps)b=0;
        // Keep split beam endpoints until both continuations have been checked.
        if(polygon?(a>0)==(b>0):a*b>0||a==b)return null;
        double t=x*e.U+y*e.V+face.Length*(e.U*face.U+e.V*face.V)*a/(a-b);
        if(!polygon&&(t < -Eps||t>e.Length+Eps))return null;
        int sides=(a>0||b>0?1:0)|(a<0||b<0?2:0);
        return new Cut(t,face,sides);
    }

    private static bool Parallel(BeamEdge a,BeamEdge b)=>
        Math.Abs(a.U*b.V-a.V*b.U)<Eps;

    private static SlabDepth Hit(BeamEdge edge,double first,double last)
    {
        double mid=(first+last)/2;
        return new SlabDepth(edge,mid,last-first,last-first,crossing:true);
    }

    internal static IEnumerable<SlabDepth> Beams(BeamEdge edge,BeamEdge[] faces,double maximum,
        bool includePending=false,List<Cut>? diagnostics=null)
    {
        const double merge=0.01;
        var cuts=new List<Cut>();
        foreach(var face in faces)
        {
            var c=Intersect(edge,face,false);
            if(c==null)continue;
            diagnostics?.Add(c);
            if(c.T>Eps&&c.T<edge.Length-Eps)cuts.Add(c);
        }
        cuts.Sort((a,b)=>a.T.CompareTo(b.T));
        var confirmed=new List<SlabDepth>();
        var used=new bool[cuts.Count];
        for(int i=0;i<cuts.Count;i++)
        {
            if(used[i])continue;
            var first=cuts[i];var f=first.Face;
            double sine=Math.Abs(edge.U*f.V-edge.V*f.U);
            if(sine<Eps)continue;
            var positions=new List<double>();
            double current=first.T;
            int sides=first.Sides;
            for(int j=i+1;j<cuts.Count;j++)
            {
                // Allow small drafting skew (up to half a degree) on beam faces.
                if(used[j]||Math.Abs(f.U*cuts[j].Face.V-f.V*cuts[j].Face.U)>0.0087265355)continue;
                used[j]=true;
                if(cuts[j].T-current>merge)
                {
                    if(sides==3)positions.Add(current);
                    current=cuts[j].T;
                    sides=0;
                }
                sides|=cuts[j].Sides;
            }
            if(sides==3)positions.Add(current);
            for(int k=0;k+1<positions.Count;k++)
            {
                double a=positions[k],b=positions[k+1];
                if((b-a)*sine>maximum+Eps)continue;
                // Do not pair the gap to the next beam when a closer face follows.
                if(k+2<positions.Count&&positions[k+2]-b<b-a-Eps&&
                    (k+3>=positions.Count||positions[k+3]-positions[k+2]>b-a+Eps))continue;
                var hit=Hit(edge,a,b);
                confirmed.Add(hit);
                yield return hit;
                k++;
            }
        }
        if(!includePending||cuts.Count<2)yield break;
        // Count distinct finite intersections even if their directions could not
        // be paired. Never turn two touches into a confirmed penetration.
        Cut? previous=null;
        foreach(var c in cuts)
        {
            if(previous!=null&&c.T-previous.T<=merge)continue;
            double t=c.T;
            if(confirmed.Any(h=>{
                double mid=(h.X-edge.X)*edge.U+(h.Y-edge.Y)*edge.V;
                return Math.Abs(t-mid)<=h.Depth/2+merge;
            })){previous=null;continue;}
            if(previous!=null)
            {
                double length=t-previous.T;
                double sine=Math.Max(Math.Abs(edge.U*c.Face.V-edge.V*c.Face.U),
                    Math.Abs(edge.U*previous.Face.V-edge.V*previous.Face.U));
                if(length*sine<=maximum+Eps)
                {
                    string reason=c.Sides!=3||previous.Sides!=3?"支座端点相接":"支座方向或配对待核";
                    yield return new SlabDepth(edge,(previous.T+t)/2,length,length,crossing:true,reviewReason:reason);
                }
            }
            previous=c;
        }
    }

    internal static IEnumerable<SlabDepth> Column(BeamEdge edge,ColumnOutline column)
    {
        var cuts=new List<Cut>();
        foreach(var face in column.Edges)
        {
            var cut=Intersect(edge,face,true);
            if(cut!=null)cuts.Add(cut);
        }
        cuts.Sort((a,b)=>a.T.CompareTo(b.T));
        for(int i=1;i<cuts.Count;i+=2)
        {
            var a=cuts[i-1];var b=cuts[i];
            if(a.T<=Eps||b.T>=edge.Length-Eps||b.T-a.T<=Eps)continue;
            // A corner clip between adjacent sides is not a full crossing.
            if(!Parallel(a.Face,b.Face))
            {
                // A diagonal passing exactly through two opposite vertices can
                // meet different face directions under the half-open rule.
                bool Vertex(double t)=>column.Edges.Any(f=>
                    Math.Abs(f.X-edge.X-t*edge.U)<Eps&&Math.Abs(f.Y-edge.Y-t*edge.V)<Eps);
                if(!Vertex(a.T)||!Vertex(b.T))continue;
            }
            var hit=Hit(edge,a.T,b.T);
            bool alongBoundary=false;
            foreach(var face in column.Edges)
            {
                double x=hit.X-face.X,y=hit.Y-face.Y,t=x*face.U+y*face.V;
                if(t>=-Eps&&t<=face.Length+Eps&&Math.Abs(x*face.V-y*face.U)<Eps)
                {alongBoundary=true;break;}
            }
            if(!alongBoundary)yield return hit;
        }
    }
}
