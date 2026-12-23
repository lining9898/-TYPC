using System;
using System.Linq;

namespace CadDrawingNumber;

// One model-space station list per layer, measured from the start of its run.
internal sealed class StairSpacing
{
    internal string Range="";
    internal int Layers=1;
    internal double Span,Start,Step,End,Extra;
    internal int PerLayer;
    internal double At(int i)=>Start+i*Step;
    internal string Actual=>PerLayer>1?Step.ToString("0.##"):"—";
    internal string Chain=>PerLayer<=1?"单根":$"{Start:0.##} + {PerLayer-1}×{Actual} + {End:0.##}";

    internal static string Calculate(StairSpec s,StairBar r){
        r.Layout=new StairSpacing();
        if(r.根数方式!="自动"&&r.根数方式!="手填"&&r.根数方式!="按斜长双层"&&r.根数方式!="按梯宽"&&r.根数方式!="按顶宽")
            return "未知排布范围";
        if(!r.Regular)return r.根数>=1&&r.根数<=500?"":"根数应在 1 至 500 之间";
        var plan=new StairSpacing();
        double left=r.左距,right=r.右距;
        bool top=r.部位.Contains("顶部");
        if(r.部位.Contains("分布")){
            plan.Range="斜长双层";plan.Span=s.Incline;plan.Layers=2;
        }else if(r.AutoMargin){
            plan.Range=top?"顶端双排":"底端双排";plan.Span=top?s.b1:s.b2;plan.Layers=2;
            double hoop=s.Bars.Where(q=>q.部位!=null&&q.部位.Contains(top?"顶部":"底部")&&q.部位.Contains("箍"))
                .Select(q=>q.直径).DefaultIfEmpty(0).Max();
            left=right=s.保护层+hoop+r.直径/2;
        }else{
            bool full=top&&r.部位.Contains("箍");
            plan.Range=full?"顶宽":"梯宽";plan.Span=full?s.B+s.Left+s.Right:s.B;
        }
        double run=plan.Span-left-right;
        if(!(left>=0&&right>=0&&run>0))return "排布净距不足，请检查边距";
        if(r.布筋方式=="按根数均分"){
            if(r.根数<1||r.根数>500)return "根数应在 1 至 500 之间";
            if(plan.Layers==2&&r.根数%2!=0&&r.显式布筋)return "双层或双排请填写偶数总根数";
            plan.PerLayer=(r.根数+plan.Layers-1)/plan.Layers;
        }else{
            if(!(r.间距>0&&r.间距<100000))return "请填写正间距";
            // Old files permitted a count basis different from the actual placement axis.
            // Retain that count until a new mode is chosen, then always use the physical run.
            bool legacy=r.LegacyBasis;
            double basis=legacy?r.根数方式 switch{
                "按梯宽"=>s.B-r.左距-r.右距,
                "按顶宽"=>s.B+s.Left+s.Right-r.左距-r.右距,
                _=>s.Incline-r.左距-r.右距
            }:run;
            if(!(basis>0))return "原有根数计算范围不足，请检查边距";
            double ratio=basis/r.间距;
            if(Math.Abs(ratio-Math.Round(ratio))<1e-10)ratio=Math.Round(ratio);
            double intervals;
            if(r.布筋方式=="固定间距")intervals=Math.Floor(ratio);
            else if(r.布筋方式=="按间距均分")intervals=Math.Ceiling(ratio);
            else return "请选择布筋方式";
            int layers=legacy?(r.根数方式=="按斜长双层"?2:1):plan.Layers;
            if((intervals+1)*layers>500)return "计算根数超过 500，请检查间距";
            r.根数=((int)intervals+1)*layers;
            plan.PerLayer=(r.根数+plan.Layers-1)/plan.Layers;
        }
        bool fixedPitch=r.布筋方式=="固定间距";
        plan.Start=plan.PerLayer==1&&!fixedPitch?left+run/2:left;
        plan.Step=plan.PerLayer==1?0:fixedPitch?r.间距:run/(plan.PerLayer-1);
        plan.End=plan.Span-plan.At(plan.PerLayer-1);
        plan.Extra=fixedPitch?Math.Max(0,plan.End-right):0;
        r.Layout=plan;
        return "";
    }
}