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
internal enum StairLayer { Concrete, Run, Cross, Ends, Fittings }
internal sealed class StairScene
{
    internal readonly List<(StairPoint a,StairPoint b,StairPoint c,int rgb)> Faces=new();
    internal readonly List<(StairPoint a,StairPoint b,double diameter,StairLayer layer,StairBar? bar,int rgb)> Lines=new();
    internal readonly List<string> Unplaced=new();
    internal readonly string Title;
    internal readonly StairPoint Centre;
    internal readonly double Length,Width,Height;
    internal int PartCount,BarCount,External;
    internal const int Edge=0x587286;
    internal StairScene(StairSpec s){
        Length=s.L;Width=s.B+s.Left+s.Right;Height=s.H+s.t2;
        Centre=new(s.L/2,(s.B-s.Left+s.Right)/2,(s.H-s.t2)/2);
        Title=$"{s.编号}    {s.N} 级    梯长 {s.L:0.##}    梯宽 {s.B:0.##}    高差 {s.H:0.##} mm";
        Body(s);
        foreach(var r in s.Bars)Reinforcement(s,r);
        foreach(var item in s.Locations()){
            var p=item.part;
            double z=s.Level(s.N-p.踏步)+p.立面偏移-(p.位置=="踏面"?0:p.H1);
            Fitting(p.Model,new(item.x,item.y,z),p.位置=="踏面"?0:item.y==0?-1:1);
            PartCount++;
        }
    }
    void Quad(StairPoint a,StairPoint b,StairPoint c,StairPoint d,int rgb){
        Faces.Add((a,b,c,rgb));Faces.Add((a,c,d,rgb));
    }
    void EdgeLine(StairPoint a,StairPoint b,int rgb=Edge)=>Lines.Add((a,b,0,StairLayer.Concrete,null,rgb));
    void Body(StairSpec s){
        double w=s.B;
        double Base(double x)=>x<=s.X0?s.H-s.t1:x>=s.X1?-s.t2:
            s.H-s.t1-(x-s.X0)*(s.H-s.t1+s.t2)/(s.X1-s.X0);
        void Strip(double x,double end,double z,double y0,double y1,double za,double zb){
            StairPoint a=new(x,y0,z),b=new(end,y0,z),c=new(end,y1,z),d=new(x,y1,z);
            StairPoint e=new(x,y0,za),f=new(end,y0,zb),g=new(end,y1,zb),h=new(x,y1,za);
            Quad(a,b,c,d,0xD6E3E9);Quad(e,f,g,h,0x8297A6);
            Quad(a,b,f,e,0x96AFC1);Quad(d,c,g,h,0x96AFC1);
            EdgeLine(a,b);EdgeLine(d,c);EdgeLine(e,f);EdgeLine(g,h);
        }
        void Riser(double x,double y,double v,double low,double high){
            StairPoint a=new(x,y,low),b=new(x,v,low),c=new(x,v,high),d=new(x,y,high);
            Quad(a,b,c,d,0xAEC2CE);EdgeLine(a,b);EdgeLine(b,c);EdgeLine(c,d);EdgeLine(d,a);
        }
        Riser(0,0,w,s.H-s.t1,s.H);Riser(s.L,0,w,-s.t2,0);
        // Split the side faces at both underside folds, including non-standard landings.
        for(int i=0;i<=s.N;i++){
            double x=i==0?0:s.b1+(i-1)*s.b,end=i==s.N?s.L:s.b1+i*s.b,z=s.Level(i);
            foreach(double p in new[]{s.X0,s.X1,end}){
                if(p>x&&p<=end){Strip(x,p,z,0,w,Base(x),Base(p));x=p;}
            }
            if(i==s.N)break;
            Riser(end,0,w,s.Level(i+1),z);
            if(s.防滑槽)for(int k=0;k<s.槽数;k++){
                double u=end-s.槽边距-k*s.槽距;
                Lines.Add((new(u,20,z),new(u,w-20,z),s.槽宽,StairLayer.Concrete,null,0x768EA0));
            }
        }
        if(s.Left+s.Right>0){
            double y0=s.Left>0?-s.Left:w,y1=s.Left>0?0:w+s.Right;
            Strip(0,s.b1,s.H,y0,y1,s.H-s.t1,s.H-s.t1);
            Riser(0,y0,y1,s.H-s.t1,s.H);Riser(s.b1,y0,y1,s.H-s.t1,s.H);
        }
        if(s.滴水线){
            double x=0,y=s.滴水边距+s.滴水宽/2;
            foreach(double u in new[]{s.X0,s.X1,s.L}){
                Lines.Add((new(x,y,Base(x)),new(u,y,Base(u)),s.滴水宽,StairLayer.Concrete,null,Edge));x=u;
            }
        }
        // Hole mouths are surface symbols, not Boolean cuts.
        if(s.销键孔)foreach(bool top in new[]{true,false}){
            double x=top?s.J1:s.L-s.J2,z=top?s.H:0;
            foreach(double y in top?new[]{s.E1-s.Left,w+s.Right-s.E2}:new[]{s.E3,w-s.E4}){
                foreach(bool up in new[]{true,false}){
                    double d=top?(up?s.D1:s.D2):(up?s.D3:s.D4);
                    double level=up?z:z-(top?s.t1:s.t2);
                    Lines.Add((new(x,y,level),new(x,y,level),d,StairLayer.Concrete,null,0x233849));
                }
            }
        }
    }
    void Reinforcement(StairSpec s,StairBar r){
        double radius=r.直径/2,c=s.保护层+radius;
        void Rod(StairPoint a,StairPoint b,StairLayer group)=>Lines.Add((a,b,r.直径,group,r,0));
        if(r.IsRun&&r.Regular){
            var axis=s.RunAxis(r);
            for(int i=0;i<r.根数;i++){
                double y=r.Layout.At(i);
                for(int k=1;k<axis.Length;k++)
                    Rod(new(axis[k-1].x,y,axis[k-1].y),new(axis[k].x,y,axis[k].y),StairLayer.Run);
            }
        }else if(r.部位.Contains("分布")&&r.Regular){
            foreach(var p in s.DistributionPoints(r))
                Rod(new(p.x,s.保护层,p.z),new(p.x,s.B-s.保护层,p.z),StairLayer.Cross);
        }else if(r.Group=="端部"&&r.Regular){
            bool top=r.部位.Contains("顶部");
            double a=top?0:s.L-s.b2,b=top?s.b1:s.L,z=top?s.H:0,t=top?s.t1:s.t2;
            if(r.部位.Contains("箍")){
                for(int i=0;i<r.根数;i++){
                    double y=r.Layout.At(i)-(top?s.Left:0);
                    StairPoint p=new(a+c,y,z-c),q=new(b-c,y,z-c),v=new(b-c,y,z-t+c),u=new(a+c,y,z-t+c);
                    Rod(p,q,StairLayer.Ends);Rod(q,v,StairLayer.Ends);Rod(v,u,StairLayer.Ends);Rod(u,p,StairLayer.Ends);
                }
            }else{
                foreach(var p in s.EndPoints(r))
                    Rod(new(p.x,s.保护层-(top?s.Left:0),p.z),new(p.x,s.B-s.保护层+(top?s.Right:0),p.z),StairLayer.Ends);
            }
        }else{Unplaced.Add(r.编号);return;}
        BarCount+=r.根数;
    }
    void Fitting(EmbedModel? m,StairPoint at,int side){
        StairPoint P(double u,double v,double h)=>side==0?new(at.X+u,at.Y+v,at.Z+h):new(at.X+u,at.Y+side*h,at.Z+v);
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
