using System;
using System.Linq;
using System.Collections.Generic;

namespace CadDrawingNumber;

// Follow real support linework through a closed slab, independently of the
// edge-by-edge test. No drawing entity is extended or edited.
internal static class SlabPanelCheck
{
    private const double Eps=1e-6;
    private const double MaxGap=20;
    private const double Skew=0.0087265355;
    private sealed class Run
    {
        internal readonly BeamEdge Face;
        internal readonly double A,B,Gap;
        internal Run(BeamEdge face,double a,double b,double gap)
        {Face=face;A=a;B=b;Gap=gap;}
    }

    // Return distances from the start of the slab edge and of the support.
    private static bool Project(BeamEdge side,BeamEdge face,out double along,out double station)
    {
        along=station=0;
        double det=side.U*face.V-side.V*face.U;
        if(Math.Abs(det)<Eps)return false;
        double dx=face.X-side.X,dy=face.Y-side.Y;
        along=(dx*face.V-dy*face.U)/det;
        station=(dx*side.V-dy*side.U)/det;
        return along>Eps&&along<side.Length-Eps;
    }

    // A known beam wider than the configured pairing limit is evidence for
    // review only. Keep the original width restriction for confirmed results.
    internal static IEnumerable<SlabDepth> Support(BeamEdge[] perimeter,string layer,BeamEdge[] faces,double maximum)
    {
        double search=SlabLayerPolicy.Beam(layer)?Math.Max(1500,maximum):maximum;
        foreach(var hit in Find(perimeter,faces,maximum,search))yield return hit;
    }

    // Unassigned layers provide hints only. Never pair lines across layers.
    internal static IEnumerable<SlabDepth> Candidates(BeamEdge[] perimeter,
        Dictionary<string,BeamEdge[]> layers,double maximum)
    {
        foreach(var layer in layers)
        foreach(var hit in Find(perimeter,layer.Value,maximum))
        {
            double mid=(hit.X-hit.Contour.X)*hit.Contour.U+(hit.Y-hit.Contour.Y)*hit.Contour.V;
            string note="未指定支座层："+layer.Key;
            if(hit.ReviewReason.Length>0)note+="，"+hit.ReviewReason;
            yield return new SlabDepth(hit.Contour,mid,hit.Depth,hit.Depth,crossing:true,reviewReason:note);
        }
    }

    internal static IEnumerable<SlabDepth> Find(BeamEdge[] perimeter,BeamEdge[] faces,double maximum,double? reviewWidth=null)
    {
        if(perimeter.Length<4||faces.Length<2)yield break;
        double x1=perimeter.Min(e=>e.X),x2=perimeter.Max(e=>e.X);
        double y1=perimeter.Min(e=>e.Y),y2=perimeter.Max(e=>e.Y);
        var local=faces.Where(e=>{
            double x=e.X+e.U*e.Length,y=e.Y+e.V*e.Length;
            return Math.Max(e.X,x)>=x1&&Math.Min(e.X,x)<=x2&&Math.Max(e.Y,y)>=y1&&Math.Min(e.Y,y)<=y2;
        }).ToArray();
        for(int i=0;i<perimeter.Length;i++)
        for(int j=i+2;j<perimeter.Length;j++)
        {
            var a=perimeter[i];var b=perimeter[j];
            if(a.U*b.U+a.V*b.V>=0||Math.Abs(a.U*b.V-a.V*b.U)>Skew)continue;
            var runs=new List<Run>();
            foreach(var f in local)
            {
                if(!Project(a,f,out var u,out var t)||!Project(b,f,out var v,out var s))continue;
                double lo=Math.Min(t,s),hi=Math.Max(t,s);
                if(hi-lo<Eps||lo>=f.Length||hi<=0)continue;
                // Reject pairs separated by a notch or another boundary.
                bool blocked=false;
                foreach(var side in perimeter)
                {
                    if(side==a||side==b)continue;
                    var cut=SlabCrossings.Intersect(f,side,true);
                    if(cut!=null&&cut.T>lo+Eps&&cut.T<hi-Eps){blocked=true;break;}
                }
                if(blocked)continue;
                double gap=Math.Max(0,Math.Max(-lo,hi-f.Length));
                if(gap>Eps)
                {
                    var intervals=new List<Tuple<double,double>>();
                    foreach(var part in local)
                    {
                        double dx=part.X-f.X,dy=part.Y-f.Y;
                        if(Math.Abs(f.U*part.V-f.V*part.U)>Eps||Math.Abs(dx*f.V-dy*f.U)>0.01)continue;
                        double p=dx*f.U+dy*f.V,q=p+part.Length*(part.U*f.U+part.V*f.V);
                        intervals.Add(Tuple.Create(Math.Min(p,q),Math.Max(p,q)));
                    }
                    double end=lo,totalGap=0;
                    gap=0;
                    foreach(var segment in intervals.OrderBy(r=>r.Item1))
                    {
                        if(segment.Item2<=end||segment.Item1>=hi)continue;
                        double d=Math.Max(0,segment.Item1-end);
                        gap=Math.Max(gap,d);totalGap+=d;
                        end=Math.Max(end,segment.Item2);
                    }
                    gap=Math.Max(gap,hi-end);
                    totalGap+=Math.Max(0,hi-end);
                    if(gap>MaxGap+Eps||totalGap>(hi-lo)*0.1)continue;
                }
                if(!runs.Any(r=>Math.Abs(r.A-u)<0.01&&Math.Abs(r.B-v)<0.01))
                    runs.Add(new Run(f,u,v,gap));
            }
            runs.Sort((l,r)=>l.A.CompareTo(r.A));
            for(int n=0;n+1<runs.Count;n++)
            {
                var l=runs[n];var r=runs[n+1];
                if(l.B<=r.B||Math.Abs(l.Face.U*r.Face.V-l.Face.V*r.Face.U)>Skew)continue;
                double width=(r.A-l.A)*Math.Abs(a.U*l.Face.V-a.V*l.Face.U);
                if(width<0.01||width>(reviewWidth??maximum)+Eps)continue;
                if(width>maximum+Eps)
                {
                    // Do not consume the next face, which may have a valid narrower partner.
                    if(n+2<runs.Count&&runs[n+2].A-r.A<r.A-l.A)continue;
                    string note=$"梁宽 {width:0.###} 超过配对上限 {maximum:0.###} mm";
                    yield return new SlabDepth(a,(r.A+l.A)/2,r.A-l.A,r.A-l.A,crossing:true,reviewReason:note);
                    yield return new SlabDepth(b,(r.B+l.B)/2,l.B-r.B,l.B-r.B,crossing:true,reviewReason:note);
                    n++;
                    continue;
                }
                double gap=Math.Max(l.Gap,r.Gap);
                string reason=gap>Eps?$"整板缺口 {gap:0.###} mm":"";
                yield return new SlabDepth(a,(r.A+l.A)/2,r.A-l.A,r.A-l.A,crossing:true,reviewReason:reason);
                yield return new SlabDepth(b,(r.B+l.B)/2,l.B-r.B,l.B-r.B,crossing:true,reviewReason:reason);
                n++;
            }
        }
    }
}
