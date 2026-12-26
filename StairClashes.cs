using System;
using System.Collections.Generic;
using System.Linq;

namespace CadDrawingNumber;

// Geometric screening of the modelled axes, not a structural or code check.
internal static class StairClashes
{
    internal sealed class Hit{
        internal string First="",Second="";
        internal StairPoint At;
        internal double Depth;
        internal StairBar? Bar;
        internal int Pairs;
        internal (int start,int end) RangeA,RangeB;
        internal bool Contains(int i)=>(i>=RangeA.start&&i<RangeA.end)||(i>=RangeB.start&&i<RangeB.end);
        public override string ToString()=>$"{First} × {Second}    重叠约 {Depth:0.##} mm    X {At.X:0}   Y {At.Y:0}   Z {At.Z:0}";
    }
    readonly struct Segment{
        internal readonly StairPoint A,B;
        internal readonly double Radius;
        internal Segment(StairPoint a,StairPoint b,double d){A=a;B=b;Radius=d/2;}
    }
    sealed class Piece{
        internal string Name;
        internal StairBar? Bar;
        internal Segment[] Lines;
        internal (int start,int end) Range;
        internal double X0,X1,Y0,Y1,Z0,Z1;
        internal Piece(string name,StairBar? bar,params Segment[] lines){
            Name=name;Bar=bar;Lines=lines;
            X0=Y0=Z0=double.PositiveInfinity;X1=Y1=Z1=double.NegativeInfinity;
            foreach(var l in lines){
                X0=Math.Min(X0,Math.Min(l.A.X,l.B.X)-l.Radius);X1=Math.Max(X1,Math.Max(l.A.X,l.B.X)+l.Radius);
                Y0=Math.Min(Y0,Math.Min(l.A.Y,l.B.Y)-l.Radius);Y1=Math.Max(Y1,Math.Max(l.A.Y,l.B.Y)+l.Radius);
                Z0=Math.Min(Z0,Math.Min(l.A.Z,l.B.Z)-l.Radius);Z1=Math.Max(Z1,Math.Max(l.A.Z,l.B.Z)+l.Radius);
            }
        }
    }
    static StairPoint Sub(StairPoint a,StairPoint b)=>new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
    static StairPoint Along(StairPoint a,StairPoint v,double t)=>new(a.X+t*v.X,a.Y+t*v.Y,a.Z+t*v.Z);
    static double Dot(StairPoint a,StairPoint b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
    static double Unit(double t)=>Math.Min(1,Math.Max(0,t));
    internal static double Closest(StairPoint a,StairPoint b,StairPoint c,StairPoint d,out StairPoint point){
        var u=Sub(b,a);var v=Sub(d,c);var w=Sub(a,c);
        double uu=Dot(u,u),uv=Dot(u,v),vv=Dot(v,v),uw=Dot(u,w),vw=Dot(v,w);
        double det=uu*vv-uv*uv;
        double t=det>1e-12*uu*vv?Unit((uv*vw-vv*uw)/det):0;
        double s=vv>1e-12?Unit((vw+t*uv)/vv):0;
        t=uu>1e-12?Unit((s*uv-uw)/uu):0;
        var p=Along(a,u,t);var q=Along(c,v,s);
        var delta=Sub(q,p);point=Along(p,delta,.5);
        return Math.Sqrt(Dot(delta,delta));
    }
    internal static Hit[] Check(StairSpec spec,StairScene scene){
        var pieces=new List<Piece>();
        foreach(var part in scene.Members){
            var lines=new Segment[part.end-part.start];
            for(int i=part.start;i<part.end;i++){
                var line=scene.Lines[i];lines[i-part.start]=new Segment(line.a,line.b,line.diameter);
            }
            pieces.Add(new Piece(part.name,part.bar,lines){Range=(part.start,part.end)});
        }
        if(spec.销键孔){
            void Hole(string name,double x,double y,double z,double thick,double bore,double mouth,double depth){
                var core=new Segment(new(x,y,z-thick),new(x,y,z-depth),bore);
                if(depth>0)pieces.Add(new Piece(name,null,core,new Segment(new(x,y,z-depth),new(x,y,z),mouth)));
                else pieces.Add(new Piece(name,null,core));
            }
            foreach(bool left in new[]{true,false}){
                string end=left?"左":"右";
                Hole("顶"+end+"销键孔",spec.J1,left?spec.E1-spec.Left:spec.B+spec.Right-spec.E2,spec.H,spec.t1,spec.D2,spec.D1,spec.S1);
                Hole("底"+end+"销键孔",spec.L-spec.J2,left?spec.E3:spec.B-spec.E4,0,spec.t2,spec.D4,spec.D3,spec.S2);
            }
        }
        pieces.Sort((a,b)=>a.X0.CompareTo(b.X0));
        var hits=new Dictionary<(string,string),Hit>();
        int tests=0;
        for(int i=0;i<pieces.Count;i++){
            var a=pieces[i];
            for(int j=i+1;j<pieces.Count&&pieces[j].X0<a.X1;j++){
                var b=pieces[j];
                if(a.Y1<=b.Y0||a.Y0>=b.Y1||a.Z1<=b.Z0||a.Z0>=b.Z1)continue;
                double depth=.01;StairPoint at=default;
                foreach(var u in a.Lines)foreach(var v in b.Lines){
                    if(++tests>12000000)throw new InvalidOperationException("模型过密，本次未完成全部空间校核。");
                    double overlap=u.Radius+v.Radius-Closest(u.A,u.B,v.A,v.B,out var mid);
                    if(overlap>depth){depth=overlap;at=mid;}
                }
                if(depth<=.01)continue;
                var key=string.CompareOrdinal(a.Name,b.Name)<=0?(a.Name,b.Name):(b.Name,a.Name);
                if(!hits.TryGetValue(key,out var hit)){
                    hit=new Hit{First=key.Item1,Second=key.Item2,Bar=a.Bar??b.Bar};hits.Add(key,hit);
                }
                hit.Pairs++;
                if(depth>hit.Depth){
                    hit.Depth=depth;hit.At=at;hit.Bar=a.Bar??b.Bar;
                    hit.RangeA=a.Range;hit.RangeB=b.Range;
                }
            }
        }
        return hits.Values.OrderByDescending(h=>h.Depth).ThenBy(h=>h.First).ToArray();
    }
}
