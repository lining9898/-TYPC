using System;
using System.Collections.Generic;
using System.Linq;

namespace CadDrawingNumber;

public partial class StairBar
{
    // Local placement is opt-in. Existing files only specify schematic details.
    public string 局部定位 {get;set;}="未定位";
    public double 局部边距 {get;set;}
    public double 底下边距 {get;set;}
    string? hookMode;
    public string 弯筋定位 {
        // Older files used 96 mm as the preset. Keep custom offsets manual.
        get=>hookMode??(编号=="9"&&局部纵偏==96?"按保护层":"手填纵偏");
        set=>hookMode=value;
    }
    internal bool AutoHook=>局部定位=="吊点弯筋"&&弯筋定位=="按保护层";
    public double 局部纵偏 {get;set;}=96;
    public double 局部半径 {get;set;}=20;
    public double 局部端扣 {get;set;}=15;
    internal StairBar LocalCopy()=>(StairBar)MemberwiseClone();
}

public partial class StairSpec
{
    // Convert nominal dimensions into the local centreline. Use exact arc lengths
    // for the schedule; sampled vertices are only used for drawing and preview.
    string LocalProfile(StairBar r,out (double x,double y)[] axis,out double length){
        axis=Array.Empty<(double,double)>();length=0;
        if(!(r.直径>0&&r.直径<500))return "请检查局部钢筋直径";
        if(r.局部定位!="销键回弯"&&r.局部定位!="吊点弯筋"&&r.局部定位!="吊点横筋")return "请选择局部定位方式";
        if(r.局部定位=="吊点横筋"){
            if(r.长度方式!="梯宽直筋")return "吊点横筋请选择梯宽直筋";
            length=B-2*保护层;
            if(length<=0)return "梯宽不足";
            axis=new[]{(0d,0d),(length,0d)};return "";
        }
        if(r.长度方式!="分段求和"&&r.长度方式!="固定单长")return "局部弯筋请选择固定单长或分段求和";
        if(string.IsNullOrWhiteSpace(r.分段)||r.分段.Length>128)return "局部定位请填有效分段";
        var d=NominalSegments(r);
        if(d.Any(v=>!(v>0&&v<1e6)))return "分段请填写正数";
        var points=new List<(double,double)>();
        void Arc(double x,double y,double radius,int start,int end){
            int n=Math.Abs(end-start)*64/180;
            for(int j=0;j<=n;j++){
                double ang=(start+(end-start)*(double)j/n)*Math.PI/180;
                points.Add((x+radius*Math.Cos(ang),y+radius*Math.Sin(ang)));
            }
        }
        if(r.局部定位=="销键回弯"){
            if(r.Shape!="回弯筋"||d.Length!=3)return "销键请选择回弯筋，填直段+弧长+直段";
            double rad=d[1]/Math.PI;
            if(rad<=r.直径/2)return "回弯半径不足";
            points.Add((d[0],rad));Arc(0,0,rad,90,270);points.Add((d[2],-rad));
            length=d.Sum();
        }else if(r.局部定位=="吊点弯筋"){
            if(r.Shape!="双端斜钩"||d.Length!=4)return "吊点请选择双端斜钩，填斜段+水平+竖段+斜段";
            // TB-1: the drawing labels the outside projections. The two end
            // allowances come from its 115 labels vs 100 straight runs.
            // The drawn end arcs each sweep 45 degrees, irrespective of the
            // adjacent straight run's slope. Do not apply to generic hooks.
            double radius=r.局部半径==0?20:r.局部半径,outer=radius+r.直径/2;
            if(!(radius>r.直径/2&&radius<1e5&&r.局部端扣>=0&&r.局部端扣<1e5&&r.钩角>=0&&r.钩角<90))
                return "检查中心半径、端扣及钩角";
            double start=d[0]-r.局部端扣,end=d[3]-r.局部端扣;
            double w=d[1]-outer,h=d[2]-outer;
            if(!(start>0&&end>0&&w>0&&h>0))return "扣除端扣或外弯半径后直段不足";
            double theta=r.钩角==0?Math.Atan(Slope):r.钩角*Math.PI/180;
            double dx=Math.Cos(theta),dy=Math.Sin(theta);
            double x=-radius-w,y=-radius-h;
            Arc(x,radius,radius,225,270);
            var p=points[0];points.Insert(0,(p.Item1-start*dx,p.Item2+start*dy));
            Arc(-radius,-radius,radius,90,0);
            Arc(radius,y,radius,180,225);
            var q=points[points.Count-1];points.Add((q.Item1+end*dx,q.Item2-end*dy));
            length=start+w+h+end+Math.PI*radius;
        }else return "请选择局部定位方式";
        axis=points.ToArray();return "";
    }

    internal (double x,double y)[] LocalDetail(StairBar r){
        LocalProfile(r,out var axis,out _);return axis;
    }
    internal string LocalLengthCheck(StairBar r){
        string error=LocalProfile(r,out _,out double length);
        if(error!="")return error;
        if(r.长度方式=="固定单长"){
            // The TB-1 schedule gives whole millimetres, not the exact arc length.
            if(r.单长>0&&(Math.Abs(length-r.单长)<1e-7||
                Math.Round(length,MidpointRounding.AwayFromZero)==r.单长))return "";
            return $"中心线 {length:0.##} mm，固定单长 {r.单长:0.##} mm，请核对分段";
        }
        double adjusted=Math.Round(length+r.调整,单长取整?0:1,MidpointRounding.AwayFromZero);
        if(!(adjusted>0&&adjusted<1e6))return "局部筋单长无效，请复核调整";
        r.单长=adjusted;
        return "";
    }

    internal StairPoint[][] LocalAxes(StairBar r){
        if(r.局部定位=="未定位"||LocalPlacement(r,out var result)!="")return Array.Empty<StairPoint[]>();
        return result.ToArray();
    }
    internal string LocalCheck(StairBar r){
        string error=LocalLengthCheck(r);
        return error!=""?error:LocalPlacement(r,out _);
    }
    internal int AnchoredCount(StairBar r){
        if(r.Regular||r.局部定位=="未定位")return 0;
        var temp=r.LocalCopy();temp.根数=1;
        LocalPlacement(temp,out var paths);
        return paths.Count;
    }
    string LocalPlacement(StairBar r,out List<StairPoint[]> paths){
        paths=new List<StairPoint[]>();
        if(r.根数<1||r.根数>500)return "请检查局部筋根数";
        if(!(r.局部边距>=0&&r.局部边距<1e5&&Math.Abs(r.局部纵偏)<1e5))return "请检查局部边距及纵偏";
        string error=LocalProfile(r,out var axis,out _);if(error!="")return error;
        double half=r.直径/2;
        if(r.局部定位=="销键回弯"){
            if(r.部位?.Contains("销键")!=true||!销键孔)return "销键回弯需启用销键孔并选择销键加强筋";
            if(!(r.底下边距>=0&&r.底下边距<1e5))return "底下边距不能为负值或超限";
            if(!(r.销键端 is "两端" or "顶端" or "底端")||!(r.层位 is "上层" or "下层" or "自动"))return "销键端或层位无效";
            double inset=r.局部边距>0?r.局部边距:45;
            foreach(bool top in new[]{true,false}){
                if(r.销键端==(top?"底端":"顶端"))continue;
                double z=top?H:0,thickness=top?t1:t2,origin=top?J1:L-J2;
                double opening=top?Math.Max(D1,D2):Math.Max(D3,D4);
                double underside=!top&&r.底下边距>0?r.底下边距:inset;
                if(Math.Min(inset,underside)<half||thickness-inset-underside<r.直径)return "销键回弯的两层边距不足";
                if(axis[0].y-half<opening/2)return "回弯段净宽不足以绕过销键孔";
                double[] holes=top?new[]{E1-Left,B+Right-E2}:new[]{E3,B-E4};
                foreach(double y in holes)foreach(bool upper in new[]{true,false}){
                    if(r.层位==(upper?"下层":"上层"))continue;
                    double level=z-(upper?inset:thickness-underside);
                    paths.Add(axis.Select(p=>new StairPoint(origin+(top?p.x:-p.x),y+p.y,level)).ToArray());
                }
            }
        }else{
            if(r.部位?.Contains("吊点")!=true)return "吊点定位仅用于吊点加强筋";
            var pins=Locations().Where(p=>p.part.位置=="踏面"&&
                (p.part.Model?.Kind is "DJ" or "DD" or "M1")).Select(p=>
                (p.x,p.y,z:PartElevation(p.part,p.x),step:p.part.踏步)).Distinct().ToArray();
            if(pins.Length==0)return "找不到踏面吊钉或吊装预埋件";
            if(r.局部定位=="吊点横筋"){
                // One transverse bar per station, even with mirrored pins.
                if(r.局部边距<half)return "请输入吊点横筋中心距踏面的下距";
                foreach(var pin in pins.Select(p=>(p.x,p.z)).Distinct()){
                    paths.Add(axis.Select(p=>new StairPoint(pin.x+r.局部纵偏,保护层+p.x,pin.z-r.局部边距)).ToArray());
                }
            }else{
                double offset=r.局部边距>0?r.局部边距:50;
                if(offset<half)return "吊点两侧偏距不足";
                foreach(var pin in pins)foreach(double dy in new[]{-offset,offset}){
                    // The local origin is the intersection of the two straight centrelines.
                    double inset=保护层+half;
                    double x=r.AutoHook?b1+(N-pin.step)*b-inset:pin.x+r.局部纵偏;
                    double z=(r.AutoHook?Level(N-pin.step):pin.z)-inset;
                    paths.Add(axis.Select(p=>new StairPoint(x+p.x,pin.y+dy,z+p.y)).ToArray());
                }
            }
        }
        if(paths.Count!=r.根数)return $"定位需要 {paths.Count} 根，当前 {r.根数} 根，请核对数量、层位或锚点";
        if(paths.SelectMany(p=>p).Any(p=>!(p.X>=half&&p.X<=L-half&&p.Z>=-t2+half&&p.Z<=H-half&&
            p.Y>=(p.X<b1?-Left:0)+half&&p.Y<=B+(p.X<b1?Right:0)-half)))return "局部筋超出梯段包围范围，请检查偏距、位置及形状";
        return "";
    }
}
