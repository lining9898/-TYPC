using System;
using System.Collections.Generic;
using System.Linq;

namespace CadDrawingNumber;

public partial class StairBar
{
    public string 纵筋端型 {get;set;}="两端折弯";
    public double 斜段内移 {get;set;}
    public double 顶面距 {get;set;}
    public double 底面距 {get;set;}
    public double 端头净距 {get;set;}
    internal bool EdgeRun=>部位?.Contains("边缘加强")==true;
    internal bool TopReturn=>纵筋端型=="两端折弯"||纵筋端型=="仅顶折弯";
    internal bool BottomReturn=>纵筋端型=="两端折弯"||纵筋端型=="仅底折弯";
}

public partial class StairSpec
{
    // Perpendicular distance from the nearest inclined face. Edge bars lie
    // behind the longitudinal and transverse layers unless explicitly placed.
    internal double RunDepth(StairBar r){
        double cover=保护层+r.直径/2;
        if(r.斜段内移>0||!r.EdgeRun)return cover+r.斜段内移;
        double transverse=Bars.Where(q=>q.部位?.Contains("分布")==true)
            .Select(q=>q.直径).DefaultIfEmpty().Max();
        return LongitudinalDepth(IsUpper(r))+transverse+r.直径/2;
    }

    // An inclined straight end stops at the first horizontal or vertical
    // clipping plane. A bent end continues horizontally from the intersection.
    internal (double x,double y)[] RunSlope(StairBar r){
        bool upper=IsUpper(r);
        double c=保护层+r.直径/2,depth=RunDepth(r);
        double normal=Math.Sqrt(1+Slope*Slope);
        double offset=(upper?t-depth:depth)*normal;
        double topZ=H-t1+offset,bottomZ=-t2+offset;
        double first=r.顶面距>0?H-r.顶面距:H-保护层;
        double last=r.底面距>0?-t2+r.底面距:-t2+保护层;
        if(r.TopReturn){
            double inset=r.顶面距>0?r.顶面距:r.EdgeRun?(upper?t1-offset:offset):c;
            first=upper?H-inset:H-t1+inset;
        }
        if(r.BottomReturn){
            double inset=r.底面距>0?r.底面距:r.EdgeRun?(upper?t2-offset:offset):c;
            last=upper?-inset:-t2+inset;
        }
        double x=X0+(topZ-first)/Slope,y=X1+(bottomZ-last)/Slope;
        double gap=r.端头净距>0?r.端头净距:保护层;
        if(!r.TopReturn&&x<gap){x=gap;first=topZ+(X0-x)*Slope;}
        if(!r.BottomReturn&&y>L-gap){y=L-gap;last=bottomZ+(X1-y)*Slope;}
        return new[]{(x,first),(y,last)};
    }

    double RunEndGap(StairBar r)=>r.端头净距>0?r.端头净距:保护层+r.直径/2;

    internal (double x,double y)[] RunAxis(StairBar r){
        var slope=RunSlope(r);
        var axis=new List<(double x,double y)>(4);
        double gap=RunEndGap(r);
        if(r.TopReturn)axis.Add((r.长度方式=="纵筋折线"&&r.顶段>0?slope[0].x-r.顶段:gap,slope[0].y));
        axis.AddRange(slope);
        if(r.BottomReturn)axis.Add((r.长度方式=="纵筋折线"&&r.底段>0?slope[1].x+r.底段:L-gap,slope[1].y));
        return axis.ToArray();
    }

    internal string RunIssue(StairBar r){
        if(r.纵筋端型!="两端折弯"&&r.纵筋端型!="仅顶折弯"&&r.纵筋端型!="仅底折弯"&&r.纵筋端型!="斜直筋")
            return "请选择纵筋端型";
        if(!(r.顶面距>=0&&r.顶面距<t1&&r.底面距>=0&&r.底面距<t2&&r.端头净距>=0&&r.端头净距<L/2&&r.斜段内移>=0))
            return "纵筋面距、内移或端头净距越界";
        double c=保护层+r.直径/2,depth=RunDepth(r),gap=RunEndGap(r);
        var slope=RunSlope(r);
        double top=slope[0].x-gap,bottom=L-gap-slope[1].x;
        if((r.TopReturn&&!(r.顶段>=0&&r.顶段<=top+1e-6))||
           (r.BottomReturn&&!(r.底段>=0&&r.底段<=bottom+1e-6)))
            return $"端段超出可用长度，顶段最多 {Math.Max(0,Math.Floor(top))}，底段最多 {Math.Max(0,Math.Floor(bottom))} mm，填 0 自动";
        if(!(2*c<t&&2*c<t1&&2*c<t2&&depth+r.直径/2<t&&slope[1].x>slope[0].x&&
            slope[0].y<=H&&slope[1].y>=-t2&&(!r.TopReturn||top>0)&&(!r.BottomReturn||bottom>0)))
            return "纵筋折点越界，请核对保护层、端型和内移";
        return "";
    }

    // The middle view is perpendicular to the incline. End views cut the
    // actual polyline, including returns and any shortened or clipped ends.
    internal double? RunSection(StairBar r,int section,double cut){
        if(section==2)return IsUpper(r)?t-RunDepth(r):RunDepth(r);
        var axis=RunAxis(r);
        for(int i=1;i<axis.Length;i++){
            var a=axis[i-1];var b=axis[i];
            if(cut<a.x||cut>b.x||b.x<=a.x)continue;
            double z=a.y+(b.y-a.y)*(cut-a.x)/(b.x-a.x);
            double local=section==1?z-H+t1:z+t2;
            return local>=0&&local<=(section==1?t1:t2)?local:null;
        }
        return null;
    }

    // Each parallel row is a set of identical XZ paths translated in Y.
    // Combining the nearest pair of stations with the XZ path distance tests
    // all pairs without expanding a potentially large Cartesian product.
    internal IEnumerable<string> RunWarnings(){
        var rows=Bars.Where(r=>r.IsRun&&r.Regular&&r.Layout.PerLayer>0)
            .Select(r=>(bar:r,axis:RunAxis(r))).ToArray();
        for(int i=0;i<rows.Length;i++){
            var a=rows[i].bar;
            for(int m=1;m<a.根数;m++)
                if(a.Layout.At(m)-a.Layout.At(m-1)<a.直径-1e-6){
                    yield return a.编号+" 号纵筋相邻中心距小于直径";break;
                }
            for(int j=0;j<i;j++){
                var b=rows[j].bar;
                double min=double.PositiveInfinity,radius=(a.直径+b.直径)*.5;
                int m=0,n=0;
                while(m<a.根数&&n<b.根数){
                    double delta=a.Layout.At(m)-b.Layout.At(n);
                    min=Math.Min(min,Math.Abs(delta));
                    if(delta<0)m++;else n++;
                }
                if(min>=radius-1e-6)continue;
                var side=RunDistance(rows[i].axis,rows[j].axis,out double station);
                var area=station<b1?"顶端":station>L-b2?"底端":"斜板段";
                double d=Math.Sqrt(min*min+side*side);
                if(d<radius-1e-6)
                    yield return $"{b.编号}、{a.编号} 号纵筋相交（{area}，距顶端约 {station:0.#} mm），最近中心距 {d:0.##} mm，半径和 {radius:0.##} mm";
            }
        }
    }

    static double RunDistance((double x,double y)[] a,(double x,double y)[] b,out double station){
        double best=double.PositiveInfinity,nearest=0;
        void Consider((double x,double y) p,(double x,double y) start,(double x,double y) end){
            double dx=end.x-start.x,dy=end.y-start.y,x=p.x-start.x,y=p.y-start.y;
            double ss=dx*dx+dy*dy,u=ss==0?0:Math.Max(0,Math.Min(1,(x*dx+y*dy)/ss));
            x-=u*dx;y-=u*dy;
            double squared=x*x+y*y;
            if(squared<best){best=squared;nearest=(p.x+start.x+u*dx)/2;}
        }
        for(int i=1;i<a.Length;i++)for(int j=1;j<b.Length;j++){
            var p=a[i-1];var q=a[i];var r=b[j-1];var s=b[j];
            double ax=q.x-p.x,ay=q.y-p.y,bx=s.x-r.x,by=s.y-r.y;
            double det=ax*by-ay*bx;
            if(Math.Abs(det)>1e-8){
                double u=((r.x-p.x)*by-(r.y-p.y)*bx)/det;
                double v=((r.x-p.x)*ay-(r.y-p.y)*ax)/det;
                if(u>=0&&u<=1&&v>=0&&v<=1){station=p.x+u*ax;return 0;}
            }
            Consider(p,r,s);Consider(q,r,s);
            Consider(r,p,q);Consider(s,p,q);
        }
        station=nearest;
        return Math.Sqrt(best);
    }
}
