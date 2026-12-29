using System;
using System.Collections.Generic;
using System.Linq;

namespace CadDrawingNumber;

public partial class StairBar
{
    public double 上层错距 {get;set;}     // along the inclined axis, positive downhill
    public double 折弯半径 {get;set;}=20;  // centreline radius
    public double 弯脚长 {get;set;}=80;   // outside U-leg dimension, or straight hook tail
    // No mode in a legacy XML means the stored dimensions belong to the project.
    public string 箍筋取值 {get;set;}="手填";
    public bool ShouldSerialize箍筋取值()=>箍筋取值!="手填";
    internal bool StandardHoop=>长度方式=="双钩箍筋"&&箍筋取值=="规范";
    internal bool AutoBend=>长度方式=="弯折分布筋"||长度方式=="双钩箍筋";
}

public partial class StairSpec
{
    internal int ApplyHoopDefaults(){
        int count=0;
        foreach(var r in Bars){
            if(r.部位 is not ("顶部箍筋" or "底部箍筋")||
               r.长度方式 is not ("顶部箍筋" or "底部箍筋" or "双钩箍筋")||r.UsesCenterlineFormula)continue;
            r.长度方式="双钩箍筋";
            r.箍筋取值="规范";
            count++;
        }
        return count;
    }

    // L20G302 pp. 2, 7, 13–14. GB 50666-2011 5.3.4 gives the INSIDE diameter.
    // Use the 135-degree seismic/special-detail case of 5.3.6 for both tails.
    internal (double radius,double tail) HoopDefaults(StairBar r){
        double d=r.直径;
        double factor=r.Grade switch{
            "HPB300"=>2.5,
            "HRB335" or "HRB400" or "HRB400E" or "HRBF400" or "HRBF400E"=>4,
            "HRB500" or "HRB500E" or "HRBF500" or "HRBF500E"=>d<28?6:7,
            _=>0
        };
        if(factor==0)return (0,0);
        bool top=r.部位.Contains("顶部");
        double longitudinal=Bars.Where(b=>b.AutoMargin&&b.部位.Contains("顶部")==top)
            .Select(b=>b.直径).DefaultIfEmpty(0).Max();
        double inside=Math.Max(factor*d,longitudinal);
        return (Math.Ceiling((inside+d)/2),Math.Ceiling(Math.Max(10*d,75)));
    }

    // Resolve both cages before placing any longitudinal bars, regardless of row order.
    string ResolveHoops(){
        foreach(var r in Bars.Where(b=>b.长度方式=="双钩箍筋")){
            if(r.箍筋取值=="手填")continue;
            if(!r.StandardHoop)return r.编号+" 号请选择箍筋取值方式";
            var value=HoopDefaults(r);
            if(value.radius==0)return $"{r.编号} 号 {r.Grade} 暂无自动弯折规则，请在弯折与定位中改为手填并复核";
            r.折弯半径=value.radius;
            r.弯脚长=value.tail;
        }
        return "";
    }

    // Accumulate exact line and circular arc lengths while producing preview chords.
    // Rounding a chord sum or first rounding to 0.1 mm changes the TB-1 stirrup totals.
    sealed class BendPath
    {
        internal readonly List<(double x,double y)> Points=new();
        internal double Length;
        internal void To(double x,double y){
            if(Points.Count>0){
                var p=Points[Points.Count-1];
                double dx=x-p.x,dy=y-p.y,d=Math.Sqrt(dx*dx+dy*dy);
                if(d<1e-7)return;
                Length+=d;
            }
            Points.Add((x,y));
        }
        internal void Arc(double x,double y,double radius,double degrees,double sweep){
            double start=degrees*Math.PI/180,angle=sweep*Math.PI/180;
            To(x+radius*Math.Cos(start),y+radius*Math.Sin(start));
            Length+=radius*Math.Abs(angle);
            int count=(int)Math.Ceiling(Math.Abs(sweep)/3.75);
            for(int i=1;i<=count;i++){
                double a=start+angle*i/count;
                Points.Add((x+radius*Math.Cos(a),y+radius*Math.Sin(a)));
            }
        }
    }

    IEnumerable<StairBar> Hoops(bool top)=>Bars.Where(q=>q.部位?.Contains(top?"顶部":"底部")==true&&q.部位.Contains("箍"));
    // For a detailed lower cage the span starts at the underside break, dimensioned
    // to a whole millimetre on the template. Keep the old rectangular mode unchanged.
    double HeelSpan=>Math.Round(L-X1,MidpointRounding.AwayFromZero);
    internal double EndSpan(bool top)=>top?b1:Hoops(false).Any(r=>r.长度方式=="双钩箍筋")?HeelSpan:b2;
    internal double EndMargin(StairBar r){
        var hoops=Hoops(r.部位.Contains("顶部"));
        return 保护层+hoops.Select(q=>q.长度方式=="双钩箍筋"
            ?q.直径/2+Math.Max(q.折弯半径,(q.直径+r.直径)/2)
            :q.直径+r.直径/2).DefaultIfEmpty(r.直径/2).Max();
    }
    internal double EndRowDepth(StairBar r,bool upper){
        var hoops=Hoops(r.部位.Contains("顶部"));
        double inset=保护层+hoops.Select(q=>q.直径).DefaultIfEmpty(0).Max();
        return r.直径/2+(hoops.Any(q=>q.长度方式=="双钩箍筋")?inset:Math.Max(LongitudinalDepth(upper),inset));
    }
    internal IEnumerable<(double x,double z)> EndPoints(StairBar r){
        bool top=r.部位.Contains("顶部");
        double a=top?0:L-EndSpan(false),b=top?H:0,height=top?t1:t2;
        double upper=EndRowDepth(r,true),lower=EndRowDepth(r,false);
        for(int j=0;j<r.根数;j++)
            yield return (a+r.Layout.At(j/2),b-(j%2==0?upper:height-lower));
    }

    // Outside dimensions used to construct and check bent bars.
    internal double[] BendDimensions(StairBar r){
        if(r.长度方式=="弯折分布筋")return new[]{r.弯脚长,B-2*保护层,r.弯脚长};
        if(r.长度方式!="双钩箍筋")return NominalSegments(r);
        bool top=r.部位.Contains("顶部");
        double width=(top?b1:HeelSpan)-2*保护层,height=(top?t1:t2)-2*保护层;
        return new[]{width,height,width,height};
    }
    BendPath HoopPath(StairBar r){
        bool top=r.部位.Contains("顶部"),hooked=r.长度方式=="双钩箍筋";
        double offset=保护层+r.直径/2,span=top?b1:hooked?HeelSpan:b2;
        double x0=(top?0:L-span)+offset,x1=(top?span:L)-offset;
        double z1=(top?H:0)-offset,z0=(top?H-t1:-t2)+offset;
        var path=new BendPath();
        if(!hooked){
            path.To(x0,z0);path.To(x1,z0);path.To(x1,z1);path.To(x0,z1);path.To(x0,z0);
            return path;
        }
        return HookedHoop(x0,z0,x1,z1,r.折弯半径,r.弯脚长);
    }
    // 135-degree returns and three 90-degree corners, tangent to the four sides.
    static BendPath HookedHoop(double x0,double z0,double x1,double z1,double rad,double hook){
        var path=new BendPath();
        double a=x1-rad,b=z1-rad,tail=hook/Math.Sqrt(2),d=rad/Math.Sqrt(2);
        path.To(a+d-tail,b-d-tail);
        path.Arc(a,b,rad,-45,135);
        path.Arc(x0+rad,b,rad,90,90);
        path.Arc(x0+rad,z0+rad,rad,180,90);
        path.Arc(a,z0+rad,rad,270,90);
        path.Arc(a,b,rad,0,135);
        path.To(a-d-tail,b+d-tail);
        return path;
    }
    // Schematic proportions in the schedule keep both hook tails legible at paper scale.
    internal static (double x,double y)[] HoopSketch(bool sideOpening){
        if(!sideOpening)return HookedHoop(4,1.32,17,3.68,.44,1.52).Points.ToArray();
        var path=new BendPath();
        double d=.5/Math.Sqrt(2),tail=1.25/Math.Sqrt(2);
        path.To(4.5-d+tail,3.5-d-tail);
        path.Arc(4.5,3.5,.5,225,-135);
        path.Arc(16.5,3.5,.5,90,-90);
        path.Arc(16.5,1.5,.5,0,-90);
        path.Arc(4.5,1.5,.5,-90,-135);
        path.To(4.5-d+tail,1.5+d+tail);
        return path.Points.ToArray();
    }
    internal (double x,double y)[] HoopAxis(StairBar r)=>HoopPath(r).Points.ToArray();
    static bool BentCross(StairBar r)=>r.长度方式=="弯折分布筋"||r.Shape=="U形";
    double CrossDepth(StairBar r,bool upper)=>LongitudinalDepth(upper)+r.直径/2;
    BendPath CrossPath(StairBar r){
        var path=new BendPath();
        if(!BentCross(r)){
            path.To(保护层,0);path.To(B-保护层,0);return path;
        }
        double[] dims=BendDimensions(r);
        if(dims.Length!=3)dims=new[]{r.弯脚长,B-2*保护层,r.弯脚长};
        double rad=r.折弯半径,half=r.直径/2,x=(B-dims[1])/2+half;
        path.To(x,dims[0]-half);
        path.Arc(x+rad,rad,rad,180,90);
        path.Arc(B-x-rad,rad,rad,270,90);
        path.To(B-x,dims[2]-half);
        return path;
    }
    // Local section: y across flight, depth measured normally from soffit.
    internal (double x,double y)[] CrossAxis(StairBar r,bool upper){
        double depth=CrossDepth(r,upper);
        return CrossPath(r).Points.Select(p=>(p.x,upper?t-depth-p.y:depth+p.y)).ToArray();
    }
    internal double BendLength(StairBar r)=>r.部位.Contains("箍")?HoopPath(r).Length:CrossPath(r).Length;
    internal string BendCheck(StairBar r){
        if(!(r.折弯半径>r.直径/2&&r.折弯半径<100000))return "中心线折弯半径须大于钢筋半径";
        if(r.AutoBend&&!(r.弯脚长>0&&r.弯脚长<100000))return "请输入有效弯脚长";
        double[] dims=BendDimensions(r);
        double corner=r.折弯半径+r.直径/2;
        if(r.长度方式=="双钩箍筋"){
            if(!r.部位.Contains("箍")||r.Group!="端部")return "双钩箍筋用于顶部或底部箍筋";
            double side=Math.Min(dims[0],dims[1]);
            if(side<=corner*2)return "箍筋直段不足，请核对折弯半径或端部宽厚";
            if(corner+(r.弯脚长+r.折弯半径)/Math.Sqrt(2)>side-r.直径/2)return $"弯钩超出箍筋外框，请复核端板尺寸、保护层和钢筋规格（中心线 R{r.折弯半径}，直段 {r.弯脚长} mm）";
        }else{
            if(!r.部位.Contains("分布"))return "弯折分布筋用于梯板分布筋";
            if(dims.Length!=3||dims[0]<=corner||dims[2]<=corner||dims[1]<=2*corner)return "U 形尺寸不足，请核对折弯半径和弯脚长";
            if(r.AutoBend&&Math.Max(CrossDepth(r,true),CrossDepth(r,false))+r.弯脚长-r.直径/2>t-保护层+1e-7)
                return "弯脚超出可用板厚，请核对弯脚长或保护层";
        }
        if(!r.AutoBend)return "";
        r.单长=Math.Round(BendLength(r)+r.调整,MidpointRounding.AwayFromZero);
        return r.单长>0&&r.单长<1e6?"":"请核对单长或调整值";
    }

    internal string DistributionIssue(StairBar r){
        int count=r.根数-r.Layout.PerLayer;
        if(!r.部位.Contains("分布")||count<=0)return "";
        double first=r.Layout.At(0),last=r.Layout.At(count-1);
        if(!(first+r.上层错距>=-1e-7&&last+r.上层错距<=Incline+1e-7))
            return $"上层错距超出斜板，允许 {-first:0.##} 至 {Incline-last:0.##} mm";
        return "";
    }
    internal IEnumerable<(double x,double z)> DistributionPoints(StairBar r){
        double lower=CrossDepth(r,false),upper=CrossDepth(r,true);
        double normal=Math.Sqrt(1+Slope*Slope);
        int n=r.Layout.PerLayer;
        for(int j=0;j<r.根数;j++){
            double f=(r.Layout.At(j%n)+(j<n?0:r.上层错距))/Incline;
            double depth=j<n?lower:t-upper;
            double x=X0+f*(X1-X0),z=H-t1-f*(H-t1+t2);
            if(BentCross(r)){
                // The two layers share a station along the incline, not a global X.
                yield return (x+depth*Slope/normal,z+depth/normal);
            }else{
                // Keep existing vertical station convention for old straight bar layouts.
                yield return (x,Math.Min(H-upper,Math.Max(-t2+lower,z+depth*normal)));
            }
        }
    }
    internal IEnumerable<StairPoint[]> BendAxes(StairBar r){
        if(r.部位.Contains("分布")){
            var path=CrossPath(r).Points;
            int i=0;
            double normal=Math.Sqrt(1+Slope*Slope);
            foreach(var p in DistributionPoints(r)){
                double sign=i++<r.Layout.PerLayer?1:-1;
                yield return path.Select(q=>new StairPoint(p.x+q.y*sign*Slope/normal,q.x,p.z+q.y*sign/normal)).ToArray();
            }
        }else if(r.部位.Contains("箍")){
            bool top=r.部位.Contains("顶部");
            var axis=HoopAxis(r);
            for(int j=0;j<r.根数;j++){
                double y=r.Layout.At(j)-(top?Left:0);
                yield return axis.Select(p=>new StairPoint(p.x,y,p.y)).ToArray();
            }
        }else{
            bool top=r.部位.Contains("顶部");
            foreach(var p in EndPoints(r))
                yield return new[]{new StairPoint(p.x,保护层-(top?Left:0),p.z),new StairPoint(p.x,B-保护层+(top?Right:0),p.z)};
        }
    }
}
