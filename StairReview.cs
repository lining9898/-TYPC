using System;
using System.Collections.Generic;
using System.Linq;

namespace CadDrawingNumber;

public partial class StairBar
{
    public double 对照单长 {get;set;}
    public string 单长差值=>对照单长<=0?"—":(料表单长-对照单长).ToString("+0.#;-0.#;0");
    public string 首跨=>Layout.FirstGap?.ToString("0.##")??"—";
    public string 尾跨=>Layout.LastGap?.ToString("0.##")??"—";
}

public partial class StairSpec
{
    public double 对照砼重;
    internal static StairSpec Tb1(){
        var s=ForSchedule();
        s.编号="TB-1";s.图号="SPC3-PLAN 03";s.H=1475.1;s.hs=s.hw=163.9;s.B=1170;
        s.挑出方向="左侧";s.E1=360;s.E2=s.E3=s.E4=280;s.D3=50;s.S2=0;
        s.对照砼重=1.948;s.单长取整=true;
        s.说明+="\r\n5、TB-1 对照样例，吊装件为示意。钢筋等级、局部定位、理论单长及砼重请按项目复核。";
        s.Bars.RemoveAt(8); // This drawing has a single pin-bar mark, with two bars per hole.
        int[] counts={12,7,28,8,9,6,9,8,8,2,2,2};
        int[] lengths={3297,3029,1251,1210,1156,1130,1072,713,783,1130,3268,3254};
        for(int i=0;i<counts.Length;i++){
            var r=s.Bars[i];r.对照单长=lengths[i];r.根数=counts[i];
            r.布筋方式="按根数均分";
            switch(i+1){
                case 1:case 2:
                    r.直径=10;r.间距=i==0?100:200;r.布筋方式="两端调距";r.端头净距=20;
                    r.纵筋端型=i==0?"仅底折弯":"斜直筋";break;
                case 3:
                    r.长度方式="弯折分布筋";r.布筋方式="首跨调距";r.左距=176.032;r.右距=50;r.间距=200;break;
                case 5:case 7:
                    r.长度方式="双钩箍筋";r.箍筋取值="规范";r.布筋方式="两端调距";r.间距=150;
                    r.左距=r.右距=i==4?60:45;break;
                case 8:
                    r.直径=10;r.局部定位="销键回弯";r.局部边距=45;r.底下边距=47;
                    r.单长=713;r.分段="270+172.7876+270";break;
                case 9:
                    r.局部定位="吊点弯筋";r.局部纵偏=96;r.局部边距=50;r.局部端扣=15;r.局部半径=20;
                    r.单长=783;r.分段="115+352+216+115";break;
                case 10:
                    r.局部定位="吊点横筋";r.局部纵偏=81.657;r.局部边距=38.343;break;
                case 11:case 12:
                    r.层位=i==10?"上层":"下层";r.左距=r.右距=44;
                    r.斜段内移=18;r.顶面距=47;r.底面距=55;r.端头净距=20;
                    r.纵筋端型=i==10?"两端折弯":"仅底折弯";break;
            }
        }
        return s;
    }

    internal IEnumerable<StairPoint[]> BarAxes(StairBar r){
        if(!r.Regular)return LocalAxes(r);
        if(!r.IsRun)return BendAxes(r);
        var axis=RunAxis(r);
        return Enumerable.Range(0,r.根数).Select(i=>axis.Select(p=>new StairPoint(p.x,r.Layout.At(i),p.y)).ToArray());
    }

    internal bool SimpleBore(bool top,double y){
        double radius=(top?Math.Max(D1,D2):Math.Max(D3,D4))/2;
        if(top?J1+radius>X0:L-J2-radius<X1)return false;
        if(滴水线&&y+radius>滴水边距&&y-radius<滴水边距+滴水宽)return false;
        if(top&&防滑槽&&y+radius>20&&y-radius<B-20)for(int k=0;k<槽数;k++)
            if(Math.Abs(b1-槽边距-k*槽距-J1)<radius+槽宽/2)return false;
        return true;
    }
    internal double HookProfileCover(StairBar r){
        var outline=Profile().Select(p=>new StairPoint(p.x,0,p.y)).ToArray();
        double gap=double.PositiveInfinity;
        foreach(var path in LocalAxes(r).GroupBy(a=>(a[0].X,a[0].Z)).Select(g=>g.First())){
            var points=path.Select(p=>new StairPoint(p.X,0,p.Z)).ToArray();
            for(int i=1;i<points.Length;i++)
                for(int j=0;j<outline.Length;j++)
                    gap=Math.Min(gap,StairClashes.Closest(points[i-1],points[i],outline[j],
                        outline[(j+1)%outline.Length],out _));
        }
        return gap-r.直径/2;
    }
    internal IEnumerable<string> Review(){
        if(销键孔&&(!SimpleBore(true,E1-Left)||!SimpleBore(true,B+Right-E2)||!SimpleBore(false,E3)||!SimpleBore(false,B-E4)))
            yield return "销键孔临近槽口或斜板折点，三维仅示意该孔孔口，请复核节点。";
        foreach(var entry in RunWarnings())yield return entry;
        foreach(var r in Bars){
            if(r.长度方式=="双钩箍筋"){
                if(r.UsesCenterlineFormula)
                    yield return $"{r.编号} 号料表单长使用独立公式，弯钩尺寸未同步，请核对或将中心线公式改为原方式。";
                if(!r.StandardHoop){
                    var basis=HoopDefaults(r);
                    if(basis.radius==0)
                        yield return $"{r.编号} 号 {r.Grade} 请按项目要求复核手填半径和弯脚长。";
                    else if(r.折弯半径<basis.radius||r.弯脚长<basis.tail)
                        yield return $"{r.编号} 号手填值小于双钩参考值，请复核中心线 R{basis.radius}、每钩直段 {basis.tail} mm。";
                }
            }
            if(r.对照单长>0&&Math.Abs(r.料表单长-r.对照单长)>=.5)
                yield return $"{r.编号} 号单长 {r.料表单长:0.#}，对照 {r.对照单长:0.#}，差 {r.单长差值} mm。";
            if(r.Shape=="U形"&&r.部位.Contains("分布")&&r.根数>=2&&Math.Abs(r.上层错距)<r.直径)
                yield return $"{r.编号} 号上下弯脚可能重叠，请在「弯折与定位」核对上层错距。";
            if(!r.Regular&&r.局部定位=="未定位")
                yield return $"{r.编号} 号仅计入料表，尚未设置局部定位。";
            if(r.局部定位=="吊点弯筋"){
                double gap=HookProfileCover(r);
                if(gap<保护层-1e-6)
                    yield return $"{r.编号} 号吊点弯筋距梯段侧视轮廓最小净距 {gap:0.##} mm，小于保护层 {保护层:0.##} mm，请复核分段及定位。";
                yield return $"{r.编号} 号吊点弯筋按外包标注换算，端扣 {r.局部端扣:0.##} mm、角度和定位请按节点复核。";
            }
            if(r.局部定位=="吊点横筋"&&r.对照单长>0)
                yield return $"{r.编号} 号吊点横筋的原图符号与单重需核对，当前输入 Φ{r.直径:0.##}。";
        }
        if(对照砼重>0){
            double mass=Volume()*砼密度/1000;
            if(Math.Abs(mass-对照砼重)>=.0005)yield return $"砼毛重 {mass:0.000} t，对照 {对照砼重:0.000} t，请复核体积及密度口径。";
        }
    }
}
