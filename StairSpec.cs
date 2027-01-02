using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace CadDrawingNumber;

public partial class StairBar
{
    public string 编号 {get;set;} = "";
    public string 部位 {get;set;} = "";
    public double 直径 {get;set;}=8;
    public int 根数 {get;set;}=1;
    public double 单长 {get;set;}
    public double 间距 {get;set;}
    public double 左距 {get;set;}=40;
    public double 右距 {get;set;}=35;
    public string 等级 {get;set;}="HRB400";
    public string 长度方式 {get;set;}="手填";
    public string 形状 {get;set;}="自动";
    internal static readonly string[] Shapes={"自动","直筋","L形","U形","Z形","纵筋折线","单折斜筋","双端斜钩","矩形箍","回弯筋"};
    internal bool EditableLength=>长度方式=="手填"||长度方式=="固定单长";
    internal bool ChooseShape=>EditableLength||长度方式=="分段求和";
    internal string Shape=>长度方式 switch{
        "纵筋折线"=>纵筋端型 switch{"斜直筋"=>"直筋","仅底折弯" or "仅顶折弯"=>"单折斜筋",_=>"纵筋折线"},
        "弯折分布筋"=>"U形",
        "双钩箍筋"=>"矩形箍",
        "梯宽直筋" or "顶宽直筋"=>"直筋",
        "顶部箍筋" or "底部箍筋"=>"矩形箍",
        _=>形状
    };
    public string 分段 {get;set;}="";
    public double 钩角 {get;set;}
    public double 顶段 {get;set;}
    public double 底段 {get;set;}
    public string 销键端 {get;set;}="两端";
    public string 层位 {get;set;}="自动";
    internal string Group=>部位==null?"梯板":部位.Contains("加强")?"加强筋":
        部位.Contains("顶部")||部位.Contains("底部")?"端部":"梯板";
    internal bool IsRun=>Group=="梯板"&&!部位.Contains("分布")||部位.Contains("边缘加强");
    public double 调整 {get;set;}
    // Keep the previous XML field for templates and stair blocks saved before 1.27.
    public string 根数方式 {get;set;}="手填";
    string? spacingMode;
    public string 布筋方式 {
        get=>!Regular?"按件计数":spacingMode??(根数方式=="手填"?"按根数均分":"按间距均分");
        set=>spacingMode=value=="按件计数"?null:value;
    }
    public bool ShouldSerialize布筋方式()=>spacingMode!=null;
    internal bool 显式布筋=>spacingMode!=null;
    internal bool LegacyBasis=>!显式布筋&&根数方式!="自动"&&根数方式!="手填";
    internal bool Regular=>部位==null||(!部位.Contains("销键")&&!部位.Contains("吊点"));
    internal bool AutoMargin=>Group=="端部"&&!部位.Contains("箍");
    internal bool ByCount=>!Regular||布筋方式=="按根数均分";
    internal StairSpacing Layout=new();
    public string 实际间距=>Layout.Actual;
    public string 排布范围=>Regular?Layout.Range:"局部加强";
    public string 末端余量=>布筋方式=="固定间距"&&Layout.PerLayer>0?Layout.Extra.ToString("0.##"):"—";
    public double 总长米=>料表单长*根数/1000;
    internal static readonly string[] Models={"待核","HPB300","HRB335","HRB400","HRB400E","HRB500","HRB500E","HRB600","HRBF400","HRBF400E","HRBF500","HRBF500E","CRB550","CRB600H"};
    internal string Grade=>string.IsNullOrWhiteSpace(等级)?"待核":等级.Trim();
    internal string Callout{
        get{
            string grade=Grade is "HRB400" or "HRB400E"?"":Grade+"  ";
            string pitch=Regular&&!EdgeRun&&间距>0&&Layout.PerLayer>1?"@"+StairSheet.Millimetres(间距):"";
            return grade+根数+"Φ"+直径+pitch;
        }
    }
    internal double Kg(double density)=> Math.PI*直径*直径/4*料表单长*根数*density/1e9;
}
public class StairPart
{
    [Browsable(false)] public EmbedModel? Model {get;set;}
    public string 代号 {get;set;}="M1";
    public string 图源=>Model?.Kind??"外部/示意";
    public string 名称 {get;set;}="圆头吊钉";
    public string 规格 {get;set;}="M20";
    public string 位置 {get;set;}="踏面";
    public int 踏步 {get;set;}=1;
    public double L1 {get;set;}=130;
    public double H1 {get;set;}=300;
    public double 距斜板底 {get;set;}=75;
    internal bool SideHook=>位置!="踏面"&&(Model?.Hook??(名称?.Contains("吊环")==true||名称?.Contains("吊钩")==true));
    public bool 居中 {get;set;}=true;
    public bool 镜像 {get;set;}
    public double 立面偏移 {get;set;}
}
public partial class StairSpec
{
    public string 编号="ST-31-25", 图号="SPC5-01", 混凝土="C30", 图名="预制楼梯构件详图", 说明=StairNotes.Default;
    public bool 布置说明=true,说明钢筋简写;
    public double H=1549.8,B=1205,b=260,t=130,b1=400,b2=400,t1=180,t2=180,hs=172.2,hw=172.2,标高=0;
    public int N=9;
    public string 挑出方向="右侧";
    public double tc=80,D1=50,D2=50,D3=60,D4=50,S1=0,S2=40,J1=100,J2=100,E1=300,E2=380,E3=300,E4=300;
    public bool 销键孔=true,防滑槽=true,滴水线=true,图框=true,钢筋表=true,附件表=true,信息表=true,显示编号=true,分图=false;
    public double 槽距=30,槽边距=30,槽宽=15,槽深=6,滴水边距=30,滴水宽=10,滴水深=10,保护层=20,砼密度=2500,钢密度=7850,比例=20,字高=3,行距=10,列距=10;
    public bool 加强筋详图;
    public bool 埋件详图,优先天正,单长取整;
    internal bool UseTianzheng=>优先天正&&标注比例==0;
    public double 标注比例=0;
    public bool 逐级标注;
    internal double DimensionScale=>标注比例==0?比例:标注比例;
    public int 槽数=2;
    public BindingList<StairBar> Bars=new();
    public BindingList<StairPart> Parts=new();
    internal string GeometryKey()=>string.Join("|",H,B,b,t,b1,b2,t1,t2,hs,hw,N,挑出方向,tc,保护层);
    internal void ResetLengths(){foreach(var r in Bars)if(r.长度方式!="固定单长")r.单长=0;}
    internal static bool IsUpper(StairBar r)=>r.层位=="上层"||r.层位=="自动"&&
        (r.部位.Contains("上部")||r.部位.Contains("边缘加强")&&r.编号=="12");
    // In the side view a transverse bar must clear the thickest visible longitudinal bar.
    internal double LongitudinalDepth(bool upper)=>保护层+Bars
        .Where(r=>r.IsRun&&!r.EdgeRun&&IsUpper(r)==upper)
        .Select(r=>r.直径).DefaultIfEmpty(0).Max();
    internal (double x,double y)[] DetailAxis(StairBar r){
        if(r.局部定位!="未定位")return LocalDetail(r);
        var d=NominalSegments(r);
        switch(r.Shape){
            case "直筋" when d.Length==1:return new[]{(0d,0d),(d[0],0d)};
            case "回弯筋" when d.Length==3:
                double radius=d[1]/Math.PI;
                var axis=new List<(double,double)>{(d[0],radius)};
                for(int i=0;i<=64;i++){
                    double theta=Math.PI*i/64;
                    axis.Add((-radius*Math.Sin(theta),radius*Math.Cos(theta)));
                }
                axis.Add((d[2],-radius));return axis.ToArray();
            case "双端斜钩" when d.Length==4&&r.钩角>0:
                double ang=r.钩角*Math.PI/180,c=Math.Cos(ang),v=Math.Sin(ang);
                return new[]{(-d[0]*c,d[0]*v),(0d,0d),(d[1],0d),(d[1],-d[2]),(d[1]+d[3]*c,-d[2]-d[3]*v)};
            default:return Array.Empty<(double,double)>();
        }
    }
    internal double Incline=>Math.Sqrt(Math.Pow(X1-X0,2)+Math.Pow(H-t1+t2,2));
    internal double[] NominalSegments(StairBar r){
        if(r.AutoBend)return BendDimensions(r);
        double c=保护层+r.直径/2;
        switch(r.长度方式){
            case "纵筋折线":
                var axis=RunAxis(r);
                return axis.Zip(axis.Skip(1),(a,b)=>Math.Sqrt(Math.Pow(b.x-a.x,2)+Math.Pow(b.y-a.y,2))).ToArray();
            case "顶宽直筋":return new[]{B+Left+Right-2*保护层};
            case "梯宽直筋":return new[]{B-2*保护层};
            case "顶部箍筋":
            case "底部箍筋":
                bool top=r.长度方式=="顶部箍筋";
                double w=(top?b1:b2)-2*c,d=(top?t1:t2)-2*c;
                return new[]{w,d,w,d};
            case "固定单长" when !string.IsNullOrWhiteSpace(r.分段):
            case "分段求和":
                return (r.分段??"").Split('+','＋').Select(part=>
                    double.TryParse(part.Trim(),System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out double mm)?mm:0).ToArray();
            default:return r.Shape=="直筋"&&r.单长>0?new[]{r.单长}:Array.Empty<double>();
        }
    }
    internal string CalculateBar(StairBar r){
        string spacingError=StairSpacing.Calculate(this,r);
        if(spacingError!="")return spacingError;
        string stationError=DistributionIssue(r);if(stationError!="")return stationError;
        string lengthError=CalculateLength(r);
        return lengthError!=""||!r.UsesCenterlineFormula?lengthError:r.CenterlineCut().error;
    }
    internal string CalculateLength(StairBar r){
        if(r.销键端!="两端"&&r.销键端!="顶端"&&r.销键端!="底端")return "销键端无效";
        if(r.层位!="上层"&&r.层位!="下层"&&r.层位!="自动")return "请选择有效的层位";
        if(!StairBar.Shapes.Contains(r.形状))return "请选择有效的钢筋形状";
        if(r.局部定位!="未定位")return LocalCheck(r);
        if(r.AutoBend)return BendCheck(r);
        var segments=NominalSegments(r);
        switch(r.长度方式){
            case "固定单长" when string.IsNullOrWhiteSpace(r.分段):
            case "手填":return "";
            case "纵筋折线":
                if(!r.IsRun)return "纵筋折线用于梯板纵筋和边缘加强筋";
                var issue=RunIssue(r);if(issue!="")return issue;
                break;
            case "梯宽直筋":
            case "顶宽直筋":break;
            case "顶部箍筋":
            case "底部箍筋":
                if(segments.Min()<=r.直径)return "箍筋净尺寸不足";
                break;
            case "固定单长":
            case "分段求和":
                if(segments.Any(mm=>!(mm>0&&mm<1e6)))return "分段请填正数，如 90+1140+90";
                int required=r.Shape switch{
                    "直筋"=>1,"L形" or "单折斜筋"=>2,"U形" or "Z形" or "纵筋折线" or "回弯筋"=>3,
                    "矩形箍" or "双端斜钩"=>4,_=>0
                };
                if(required!=0&&segments.Length!=required)return r.Shape+"需要 "+required+" 个分段尺寸";
                if(r.部位?.Contains("分布")==true&&r.Shape=="U形"&&segments.Length==3){
                    var bend=BendCheck(r);if(bend!="")return bend;
                }
                if(r.Shape=="回弯筋"&&segments[1]/Math.PI<=r.直径/2)return "回弯中心线半径不能小于或等于钢筋半径";
                if(r.Shape=="双端斜钩"&&!(r.钩角>=0&&r.钩角<90))return "钩角请填 0 至小于 90 度，0 表示未指定";
                if(r.Shape=="矩形箍"&&(segments[0]!=segments[2]||segments[1]!=segments[3]))return "矩形箍按宽+高+宽+高填写";
                if(r.长度方式=="固定单长"){
                    double total=segments.Sum(),delta=total-r.单长;
                    return Math.Abs(delta)<1e-7?"":$"分段合计 {total:0.####} mm，固定单长 {r.单长:0.####} mm，差 {delta:+0.####;-0.####;0} mm";
                }
                break;
            default:return "长度方式无效";
        }
        double length=segments.Sum();
        r.单长=Math.Round(length+r.调整,单长取整?0:1,MidpointRounding.AwayFromZero);
        return length>0&&r.单长>0&&r.单长<1e6?"":"请检查单长及调整值";
    }
    internal double Rise=>(H-hs-hw)/(N-2);
    internal double L=>b1+b2+(N-1)*b;
    internal double Slope=>Rise/b;
    internal double V=>t*Math.Sqrt(1+Slope*Slope);
    internal double X0=>b1+(t1-hw-V)/Slope;
    internal double X1=>X0+(H-t1+t2)/Slope;
    internal double Left=>挑出方向=="左侧"?tc:0;
    internal double Right=>挑出方向=="右侧"?tc:0;
    internal double Level(int i)=>i==0?H:i==N?0:H-hw-(i-1)*Rise;
    // Local width of a side hook runs down the soffit in the XZ side view.
    // Insertion depth remains transverse to the flight, along Y.
    internal (double x,double z) SoffitDirection {
        get{
            double c=1/Math.Sqrt(1+Slope*Slope);
            return (c,-Slope*c);
        }
    }
    internal double PartElevation(StairPart part,double x){
        if(part.SideHook){
            // Preserve the plan station. A normal distance d corresponds to d / cos(slope) vertically.
            double soffit=H-t1-(x-X0)*Slope;
            return soffit+part.距斜板底*Math.Sqrt(1+Slope*Slope)+part.立面偏移;
        }
        return Level(N-part.踏步)+part.立面偏移-(part.位置=="踏面"?0:part.H1);
    }
    internal IEnumerable<(double x,double y)> Profile(){
        yield return (0,H);
        for(int i=1;i<=N;i++){
            double x=b1+(i-1)*b;
            yield return (x,Level(i-1));yield return (x,Level(i));
        }
        yield return (L,0);yield return (L,-t2);yield return (X1,-t2);
        yield return (X0,H-t1);yield return (0,H-t1);
    }
    internal double Volume(){
        var pts=Profile().ToArray();double a=0;
        for(int i=0;i<pts.Length;i++){
            var p=pts[i];var q=pts[(i+1)%pts.Length];a+=p.x*q.y-q.x*p.y;
        }
        return (Math.Abs(a)*B/2+(Left+Right)*b1*t1)/1e9;
    }
    internal IEnumerable<(StairPart part,double x,double y)> Locations(){
        foreach(var p in Parts){
            double x=b1+(N-1-p.踏步)*b+(p.居中?b/2:p.L1);
            double y=p.位置=="左侧"?0:p.位置=="右侧"?B:p.H1;
            yield return (p,x,y);
            if(p.镜像 && y!=B/2)yield return (p,x,B-y);
        }
    }
    // Explicit example geometry only. Never infer a fabrication shape from a total
    // length when opening an existing XML file or a placed block.
    internal static StairSpec NewFlight(){
        var s=ForSchedule();
        s.ApplyHoopDefaults();
        var top=s.Bars.Single(r=>r.编号=="8");
        var bottom=s.Bars.Single(r=>r.编号=="8a");
        top.销键端="顶端";bottom.销键端="底端";
        top.局部定位=bottom.局部定位="销键回弯";
        top.局部边距=bottom.局部边距=45;
        top.分段="284+126+284";bottom.分段="284+142+284";
        var hook=s.Bars.Single(r=>r.编号=="9");
        hook.局部定位="吊点弯筋";hook.局部边距=50;
        hook.分段="120+370+252.1681+120";hook.单长=847;
        var cross=s.Bars.Single(r=>r.编号=="10");
        cross.局部定位="吊点横筋";cross.局部纵偏=80;cross.局部边距=40;
        s.说明+="\r\n5、销键及吊点加强筋按示例定位，分段与偏距须按项目节点复核。";
        return s;
    }
    internal static StairSpec ForSchedule(){
        var s=Sample();
        foreach(var r in s.Bars){
            if(r.长度方式=="固定单长"||r.长度方式=="梯宽直筋")continue;
            r.单长=0;
            if(r.部位=="边缘加强")r.层位=r.编号=="12"?"上层":"下层";
            if(r.间距>0)r.根数方式="自动";
            r.长度方式=r.部位 switch{
                "上部纵筋" or "下部纵筋" or "边缘加强"=>"纵筋折线",
                "分布筋" or "底部纵筋"=>"梯宽直筋",
                "顶部纵筋"=>"顶宽直筋",
                "顶部箍筋" or "底部箍筋"=>r.部位,
                _=>"手填"
            };
        }
        return s;
    }
    public static StairSpec Sample(){
        var s=new StairSpec();
        string[] names={"下部纵筋","上部纵筋","分布筋","顶部纵筋","顶部箍筋","底部纵筋","底部箍筋","销键加强","销键加强","吊点加强","吊点加强","边缘加强","边缘加强"};
        int[] count={10,9,28,6,9,6,9,4,4,8,2,2,2},dia={10,8,8,12,8,12,8,8,8,8,8,14,14},
            len={3354,3018,1302,1245,1157,1165,1136,694,710,859,1165,3338,3285},pitch={130,150,200,0,150,0,150,0,0,0,0,0,0};
        for(int i=0;i<len.Length;i++)s.Bars.Add(new StairBar{编号=i==8?"8a":(i<8?i+1:i).ToString(),部位=names[i],根数=count[i],直径=dia[i],单长=len[i],间距=pitch[i]});
        foreach(var bar in s.Bars.Where(r=>r.编号=="8"||r.编号=="8a"||r.编号=="9")){
            bar.长度方式="固定单长";
            bar.形状=bar.编号=="9"?"双端斜钩":"回弯筋";
        }
        s.Bars.Single(r=>r.编号=="10").长度方式="梯宽直筋";
        foreach(int i in new[]{2,7}){
            var pin=EmbedModel.Catalog().Single(m=>m.Kind=="DJ");
            var loop=EmbedModel.Catalog().Single(m=>m.Kind=="DH");
            s.Parts.Add(new StairPart{Model=pin,代号="M1",名称=pin.Name,规格=pin.Size,踏步=i,镜像=true});
            s.Parts.Add(new StairPart{Model=loop,代号="M2",名称=loop.Name,规格=loop.Size,踏步=i,位置="右侧",H1=0});
        }
        return s;
    }
    internal string Check(){
        if(typeof(StairSpec).GetFields().Any(f=>f.GetValue(this) is double d && !(d>=0&&d<=100000)&&f.Name!="标高")||!(Math.Abs(标高)<1e8))return "尺寸或标高超出范围";
        if(B<=40||N<3||N>80||!(Rise>0&&hs>0&&hw>0&&t>0&&b>0&&B>0&&t1>0&&t2>0&&X0>0&&X1<L&&X1>X0&&H>t1))return "检查踏步高度、端板宽厚或斜板交点";
        if(!(DimensionScale>=1&&DimensionScale<=200))return "标注比例请填 1 至 200，填 0 跟随详图比例";
        if(!(比例>=1&&比例<=200&&字高>=1&&字高<=8&&保护层*2<Math.Min(t,Math.Min(t1,t2))&&砼密度>0&&钢密度>0))return "检查比例、字高、密度及保护层";
        if(string.IsNullOrWhiteSpace(编号)||string.IsNullOrWhiteSpace(图号))return "请填写编号和图号";
        bool Hole(double a,double z,double depth,double j,double e,double f,double w,double h,double width){
            double r=Math.Max(a,z)/2;return Math.Min(a,z)>0&&depth<h&&j>=r&&j+r<=w&&Math.Min(e,f)>=r&&width-e-f>2*r;
        }
        if(销键孔&&(!Hole(D1,D2,S1,J1,E1,E2,b1,t1,B+Left+Right)||!Hole(D3,D4,S2,J2,E3,E4,b2,t2,B)))return "销键孔越界、重叠或深度不符";
        if(防滑槽&&(槽数<1||槽数>10||槽宽<=0||槽深>=t||槽距<槽宽||槽边距<槽宽/2||槽边距+(槽数-1)*槽距+槽宽/2>=Math.Min(b,b1)))return "防滑槽尺寸越界";
        if(滴水线&&(滴水宽<=0||滴水边距+滴水宽>=B||滴水深>=t))return "滴水线尺寸越界";
        foreach(var part in Parts.Where(p=>p.Model!=null)){
            var model=part.Model!;
            string issue=model.Check();
            if(issue!="")return part.代号+" "+issue;
            if(part.名称!=model.Name||part.规格!=model.Size)return "请通过埋件图库修改内置规格";
            if(Parts.Any(p=>p!=part&&p.代号==part.代号&&(p.Model?.Kind!=model.Kind||p.规格!=part.规格||!p.Model.Values.SequenceEqual(model.Values))))
                return "同代号埋件型号或尺寸不同，请修改代号";
        }
        if(Parts.Count>60||Parts.Any(p=>!(Math.Abs(p.立面偏移)<10000)||p.踏步<1||p.踏步>=N||!(p.居中||p.L1>=0&&p.L1<=b)||!new[]{"踏面","左侧","右侧"}.Contains(p.位置)||string.IsNullOrWhiteSpace(p.代号)))return "检查埋件位置、踏步和偏距";
        foreach(var p in Parts){
            if(p.SideHook){
                if(!(p.距斜板底>0&&p.距斜板底<=t))return p.代号+" 吊环距斜板底应大于 0 且不超过板厚";
            }else if(!(p.H1>=0&&p.H1<=(p.位置=="踏面"?B:Level(N-p.踏步)+t2)))return p.代号+" 请检查埋件横距或侧面下距";
        }
        if(Bars.Any(r=>string.IsNullOrWhiteSpace(r.部位)))return "请填写钢筋部位";
        foreach(var r in Bars){
            if(!(r.直径>0&&r.直径<500&&r.对照单长>=0&&r.对照单长<1e6))return r.编号+"号筋 请检查直径和对照单长";
        }
        string hoopError=ResolveHoops();
        if(hoopError!="")return hoopError;
        foreach(var r in Bars){
            if(r.部位.Contains("箍")&&(r.部位.Contains("顶部")||r.部位.Contains("底部"))){
                double side=r.部位.Contains("顶部")?Math.Min(b1,t1):Math.Min(b2,t2);
                if(side<=2*(保护层+r.直径))return r.编号+"号箍筋内轮廓尺寸不足";
            }
            string issue=CalculateBar(r);
            if(issue!="")return r.编号+"号筋 "+issue;
        }
        double free=t-LongitudinalDepth(false)-LongitudinalDepth(true);
        foreach(var r in Bars.Where(p=>p.部位.Contains("分布"))){
            if(free<r.直径*(r.根数>1?2:1))return r.编号+"号分布筋与纵筋排布空间不足，请复核板厚、保护层和直径";
        }
        if(Bars.Count>60||Bars.GroupBy(p=>p.编号).Any(g=>g.Count()>1)||Bars.Any(p=>string.IsNullOrWhiteSpace(p.编号)||string.IsNullOrWhiteSpace(p.部位)||!(p.直径>0&&p.直径<500&&p.根数>0&&p.根数<=500&&p.单长>=0&&p.单长<1e6&&(p.ByCount||p.间距>0&&p.间距<1e5)&&p.左距>=0&&p.右距>=0)))return "检查钢筋编号、数量和尺寸";
        return "";
    }
}
