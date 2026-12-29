using System;
using System.Collections.Generic;
using System.Linq;

namespace CadDrawingNumber;

// Model coordinates in mm, shared with the plan (X,Y) and side elevation (X,Z).
internal readonly struct StairPoint
{
    internal readonly double X,Y,Z;
    internal StairPoint(double x,double y,double z){X=x;Y=y;Z=z;}
}
internal enum StairLayer { Concrete, Run, Cross, Ends, Fittings, Local }
internal sealed partial class StairScene
{
    internal readonly List<(StairPoint a,StairPoint b,StairPoint c,int rgb)> Faces=new();
    internal readonly List<(StairPoint a,StairPoint b,double diameter,StairLayer layer,StairBar? bar,int rgb)> Lines=new();
    internal readonly List<string> Unplaced=new();
    // Each range belongs to one physical bar or fitting. Adjacent segments
    // of a bend must never be reported as clashing with one another.
    internal readonly List<(int start,int end,string name,StairBar? bar)> Members=new();
    internal readonly string Title;
    internal readonly StairPoint Centre;
    internal readonly double Length,Width,Height;
    internal int PartCount,BarCount,External;
    internal const int Edge=0x587286;
    internal StairScene(StairSpec s){
        Length=s.L;Width=s.B+s.Left+s.Right;Height=s.H+s.t2;
        Centre=new(s.L/2,(s.B-s.Left+s.Right)/2,(s.H-s.t2)/2);
        Title=$"{s.编号}    {s.N} 级    梯长 {s.L:0.##}    梯宽 {s.B:0.##}    高差 {StairSheet.Millimetres(s.H)} mm";
        Body(s);
        foreach(var r in s.Bars)Reinforcement(s,r);
        foreach(var item in s.Locations()){
            var p=item.part;
            double z=s.PartElevation(p,item.x);
            int first=Lines.Count;
            Fitting(p.Model,new(item.x,item.y,z),p.位置=="踏面"?0:item.y==0?-1:1,
                p.SideHook&&p.Model!=null?s.SoffitDirection:(1d,0d));
            if(p.Model!=null)Members.Add((first,Lines.Count,"埋件 "+p.代号+" #"+(PartCount+1),null));
            PartCount++;
        }
    }
    void Quad(StairPoint a,StairPoint b,StairPoint c,StairPoint d,int rgb){
        Faces.Add((a,b,c,rgb));Faces.Add((a,c,d,rgb));
    }
    void EdgeLine(StairPoint a,StairPoint b,int rgb=Edge)=>Lines.Add((a,b,0,StairLayer.Concrete,null,rgb));
    void Reinforcement(StairSpec s,StairBar r){
        var group=!r.Regular?StairLayer.Local:r.IsRun?StairLayer.Run:r.部位.Contains("分布")?StairLayer.Cross:StairLayer.Ends;
        int count=0;
        foreach(var axis in s.BarAxes(r)){
            if(axis.Length<2)continue;
            count++;
            Members.Add((Lines.Count,Lines.Count+axis.Length-1,r.编号+" 号筋",r));
            for(int i=1;i<axis.Length;i++)
                Lines.Add((axis[i-1],axis[i],r.直径,group,r,0));
        }
        if(count!=r.根数)Unplaced.Add(r.编号);
        BarCount+=count;
    }
    void Fitting(EmbedModel? m,StairPoint at,int side,(double x,double z) axis){
        StairPoint P(double u,double v,double h)=>side==0?new(at.X+u,at.Y+v,at.Z+h):
            new(at.X+u*axis.x-v*axis.z,at.Y+side*h,at.Z+u*axis.z+v*axis.x);
        void Rod(StairPoint a,StairPoint b,double d)=>Lines.Add((a,b,d,StairLayer.Fittings,null,0));
        if(m==null){
            External++;Rod(P(-30,0,0),P(30,0,0),8);Rod(P(0,-30,0),P(0,30,0),8);return;
        }
        double w=m.Width,d=m.Diameter,h=m.Height,z=m.Depth,l=m.Length;
        if(m.Hook){
            double top=h-w/2-d/2,rad=Math.Min(m.Return*.5,d*1.6),low=-z+rad+d/2;
            void Arc(Func<double,StairPoint> point){
                for(int i=0;i<18;i++)Rod(point(Math.PI*i/18),point(Math.PI*(i+1)/18),d);
            }
            Arc(t=>P(w/2*Math.Cos(t),0,top+w/2*Math.Sin(t)));
            foreach(int sign in new[]{-1,1}){
                Rod(P(sign*w/2,0,top),P(sign*w/2,0,low),d);
                Arc(t=>P(sign*(w/2+rad-rad*Math.Cos(t)),0,low-rad*Math.Sin(t)));
                double x=sign*(w/2+2*rad);
                Rod(P(x,0,low),P(x,0,-z+m.Return),d);
            }
        }else if(m.Kind=="GB"){
            foreach(double y in new[]{-w/2,w/2})Rod(P(-l/2,y,-z/2),P(l/2,y,-z/2),z);
            foreach(double x in new[]{-l/2,l/2})Rod(P(x,-w/2,-z/2),P(x,w/2,-z/2),z);
        }else{
            Rod(P(0,0,0),P(0,0,-z),d);
            if(m.Kind=="DJ"||m.Kind=="DD"){
                Rod(P(0,0,0),P(0,0,-h),w);Rod(P(0,0,-z+h),P(0,0,-z),w);
            }
            if(m.Kind=="M1")Rod(P(-l/2,0,-z+30),P(l/2,0,-z+30),m.Return);
        }
    }
}
