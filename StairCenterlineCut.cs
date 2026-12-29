using System;
using System.Globalization;
using System.Linq;

namespace CadDrawingNumber;

public partial class StairBar
{
    public string 中心线公式 { get; set; } = "原方式";
    public string 公式参数 { get; set; } = "";
    internal const string OriginalLength = "原方式";
    internal static readonly string[] CenterlineShapes = {
        OriginalLength,"直筋","90°单钩","135°单钩","侧开口双钩箍","135°双钩","矩形箍","角开口双钩箍","双弯折"
    };
    internal bool UsesCenterlineFormula => 中心线公式 != OriginalLength && !string.IsNullOrWhiteSpace(中心线公式);
    public bool ShouldSerialize中心线公式() => UsesCenterlineFormula;
    public bool ShouldSerialize公式参数() => !string.IsNullOrWhiteSpace(公式参数);
    public double 料表单长 => UsesCenterlineFormula ? CenterlineCut().length : 单长;

    // Share the same input order and decimal parsing with the schedule sketch.
    double[] FormulaValues()=>(公式参数??"").Split('+','＋').Select(part=>
        double.TryParse(part.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out double value)?value:0).ToArray();

    internal double[] FormulaSegments(){
        var values=FormulaValues();
        // Exclude the bend diameter D and, for a double bend, both angles.
        int extra=中心线公式 switch{"直筋"=>0,"双弯折"=>3,_=>1};
        return values.Take(values.Length-extra).ToArray();
    }

    internal (double length,string error) CenterlineCut()
    {
        int shape=Array.IndexOf(CenterlineShapes,中心线公式);
        string keys=shape switch {
            1=>"b1",
            2 or 3 or 4=>"b1+b2+b3+b4+D",
            5 or 6=>"b1+b2+D",
            7=>"b1+b2+b3+D",
            8=>"b1+b2+b3+D+α+β",
            _=>""
        };
        if(keys=="")return (0,"请选择有效的中心线公式");
        var values=FormulaValues();
        if(values.Length!=keys.Split('+').Length||values.Any(n=>!(n>0&&n<1e6)))
            return (0,"公式参数按 "+keys+" 输入正数，用 + 分隔");
        if(shape==8&&(values[4]>=180||values[5]>=180))
            return (0,"弯折角 α、β 应大于 0° 且小于 180°");
        double b1=values[0],b2=values.ElementAtOrDefault(1),b3=values.ElementAtOrDefault(2),b4=values.ElementAtOrDefault(3);
        double D=shape switch {1=>0,8=>values[3],_=>values[values.Length-1]};
        double d=直径;
        double Arc(double degrees,double radius)=>Math.PI*degrees/180*radius;
        double length=shape switch {
            1=>b1,
            2=>b1+b2+b3+b4+Arc(90,(D+d)/2)-(D/2+d),
            3=>b1+b2+b3+b4+Arc(135,(D+d)/2)-(D/2+d),
            4=>2*b1+2*b2+b3+2*b4+Arc(90,2*D+d)+Arc(135,2*D+d)-(3*D+6*d),
            5=>b1+2*b2+Arc(135,D+d)-(D+2*d),
            6=>2*b1+2*b2+Arc(90,2*D+2*d)-(4*D+8*d),
            7=>2*b1+2*b2+2*b3+Arc(90,1.5*(D+d))+Arc(135,D+d)-(4*D+8*d),
            8=>b1+b2+b3+Arc(values[4],(D+d)/2)+Arc(values[5],(D+d)/2),
            _=>0
        };
        length=Math.Round(length,MidpointRounding.AwayFromZero);
        return length>0&&length<1e6?(length,""):(0,"中心线计算结果超出有效范围");
    }
}
