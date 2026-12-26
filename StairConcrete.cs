using System;
using System.Collections.Generic;
namespace CadDrawingNumber;
internal sealed partial class StairScene
{
    // Cut the rectangular strips at the edges of each feature. Circle rims
    // fill a square patch and match the stepped cylindrical wall exactly.
    void Body(StairSpec s){
        double w=s.B;
        double Base(double x)=>x<=s.X0?s.H-s.t1:x>=s.X1?-s.t2:
            s.H-s.t1-(x-s.X0)*(s.H-s.t1+s.t2)/(s.X1-s.X0);
        const int topColor=0xD6E3E9,bottomColor=0x8297A6;
        var openings=new List<(double x,double y,double r,bool up)>();
        void Bore(double x,double y,double z,double thickness,double outer,double inner,double depth){
            if(depth==0)outer=inner;
            openings.Add((x,y,outer,true));openings.Add((x,y,inner,false));
            const int count=48;
            StairPoint At(int i,double r,double level,bool square=false){
                double angle=i*2*Math.PI/count,c=Math.Cos(angle),d=Math.Sin(angle);
                if(square)r/=Math.Max(Math.Abs(c),Math.Abs(d));
                return new(x+r*c,y+r*d,level);
            }
            for(int j=0;j<count;j++){
                void Band(double r,double level,double other,double end,int color,bool rim=false){
                    var a=At(j,r,level);var b=At(j+1,r,level);
                    Quad(a,b,At(j+1,other,end,rim),At(j,other,end,rim),color);
                    if(rim)EdgeLine(a,b);
                }
                Band(outer,z,outer,z,topColor,true);
                if(depth>0)Band(outer,z,outer,z-depth,0x526C80);
                if(outer!=inner)Band(outer,z-depth,inner,z-depth,0x718696);
                Band(inner,z-depth,inner,z-thickness,0x455D70);
                Band(inner,z-thickness,inner,z-thickness,bottomColor,true);
            }
        }
        if(s.销键孔)foreach(bool top in new[]{true,false}){
            double x=top?s.J1:s.L-s.J2,z=top?s.H:0;
            foreach(double y in top?new[]{s.E1-s.Left,w+s.Right-s.E2}:new[]{s.E3,w-s.E4}){
                double r=(top?s.D1:s.D3)/2,r2=(top?s.D2:s.D4)/2;
                if(!s.SimpleBore(top,y)){
                    // Non-planar or intersecting recesses require a node detail.
                    Lines.Add((new(x,y,z),new(x,y,z),2*r,StairLayer.Concrete,null,0x233849));
                    continue;
                }
                Bore(x,y,z,top?s.t1:s.t2,r,r2,top?s.S1:s.S2);
            }
        }
        var slots=new List<(double left,double right)>();
        void Surface(double x,double end,double y0,double y1,double z,bool upper,bool wing){
            int color=upper?topColor:bottomColor;
            StairPoint P(double u,double v,double recess=0)=>new(u,v,upper?z-recess:wing?s.H-s.t1:Base(u)+recess);
            void Fill(double l,double r,double b,double t,int start=0){
                if(r<=l||t<=b)return;
                for(int i=start;i<openings.Count;i++){
                    var o=openings[i];
                    if(o.up!=upper)continue;
                    double a=Math.Max(l,o.x-o.r),c=Math.Min(r,o.x+o.r);
                    double m=Math.Max(b,o.y-o.r),n=Math.Min(t,o.y+o.r);
                    if(c<=a||n<=m)continue;
                    Fill(l,a,b,t,i+1);Fill(c,r,b,t,i+1);
                    Fill(a,c,b,m,i+1);Fill(a,c,n,t,i+1);return;
                }
                Quad(P(l,b),P(r,b),P(r,t),P(l,t),color);
            }
            double cursor=x;
            void Groove(double a,double b,double lo,double hi,double depth){
                double l=Math.Max(a,x),r=Math.Min(b,end);if(r<=l)return;
                Fill(cursor,l,y0,y1);Fill(l,r,y0,lo);Fill(l,r,hi,y1);cursor=r;
                var p=P(l,lo,depth);var q=P(r,lo,depth);var u=P(r,hi,depth);var v=P(l,hi,depth);
                Quad(p,q,u,v,0x768EA0);
                Quad(P(l,lo),P(r,lo),q,p,Edge);Quad(P(l,hi),P(r,hi),u,v,Edge);
                if(upper&&l==a)Quad(P(l,lo),P(l,hi),v,p,Edge);
                if(upper&&r==b)Quad(P(r,lo),P(r,hi),u,q,Edge);
                EdgeLine(P(l,lo),P(r,lo));EdgeLine(P(l,hi),P(r,hi));
            }
            if(upper&&!wing)foreach(var slot in slots)Groove(slot.left,slot.right,20,w-20,s.槽深);
            if(!upper&&!wing&&s.滴水线)Groove(0,s.L,s.滴水边距,s.滴水边距+s.滴水宽,s.滴水深);
            Fill(cursor,end,y0,y1);
        }
        void Strip(double x,double end,double z,double y0,double y1,double za,double zb){
            StairPoint a=new(x,y0,z),b=new(end,y0,z),c=new(end,y1,z),d=new(x,y1,z);
            StairPoint e=new(x,y0,za),f=new(end,y0,zb),g=new(end,y1,zb),h=new(x,y1,za);
            bool wing=y0<0||y1>w;
            Surface(x,end,y0,y1,z,true,wing);Surface(x,end,y0,y1,z,false,wing);
            Quad(a,b,f,e,0x96AFC1);Quad(d,c,g,h,0x96AFC1);
            EdgeLine(a,b);EdgeLine(d,c);EdgeLine(e,f);EdgeLine(g,h);
        }
        void Riser(double x,double y,double v,double low,double high){
            StairPoint a=new(x,y,low),b=new(x,v,low),c=new(x,v,high),d=new(x,y,high);
            Quad(a,b,c,d,0xAEC2CE);EdgeLine(a,b);EdgeLine(b,c);EdgeLine(c,d);EdgeLine(d,a);
        }
        void End(double x,double low,double high){
            if(!s.滴水线){Riser(x,0,w,low,high);return;}
            double l=s.滴水边距,r=l+s.滴水宽;
            Riser(x,0,l,low,high);Riser(x,l,r,low+s.滴水深,high);Riser(x,r,w,low,high);
        }
        End(0,s.H-s.t1,s.H);End(s.L,-s.t2,0);
        // Split the side faces at both underside folds, including non-standard landings.
        for(int i=0;i<=s.N;i++){
            double x=i==0?0:s.b1+(i-1)*s.b,end=i==s.N?s.L:s.b1+i*s.b,z=s.Level(i);
            slots.Clear();
            if(s.防滑槽&&i<s.N)for(int k=s.槽数-1;k>=0;k--){
                double u=end-s.槽边距-k*s.槽距;
                slots.Add((u-s.槽宽/2,u+s.槽宽/2));
            }
            foreach(double p in new[]{s.X0,s.X1,end}){
                if(p>x&&p<=end){Strip(x,p,z,0,w,Base(x),Base(p));x=p;}
            }
            if(i==s.N)break;
            Riser(end,0,w,s.Level(i+1),z);
        }
        if(s.Left+s.Right>0){
            double y0=s.Left>0?-s.Left:w,y1=s.Left>0?0:w+s.Right;
            Strip(0,s.b1,s.H,y0,y1,s.H-s.t1,s.H-s.t1);
            Riser(0,y0,y1,s.H-s.t1,s.H);Riser(s.b1,y0,y1,s.H-s.t1,s.H);
        }

    }
}
