using System;
using System.Globalization;

namespace CadDrawingNumber;

internal sealed class CalculatorExpression
{
    readonly string text;
    int pos;
    CalculatorExpression(string expression)
    {
        text=expression.Trim().Replace('×','*').Replace('÷','/').Replace('−','-')
            .Replace('（','(').Replace('）',')').Replace('％','%');
    }
    internal static string Evaluate(string expression)
    {
        if(expression.Length>256)throw new FormatException("算式过长");
        var parser=new CalculatorExpression(expression);
        decimal result=parser.Sum();
        if(parser.pos!=parser.text.Length)throw new FormatException("请检查第 "+(parser.pos+1)+" 个字符");
        return result.ToString("0.############################",CultureInfo.InvariantCulture);
    }
    bool Take(char symbol)
    {
        while(pos<text.Length&&char.IsWhiteSpace(text[pos]))pos++;
        if(pos>=text.Length||text[pos]!=symbol)return false;
        pos++;return true;
    }
    decimal Sum()
    {
        decimal x=Product();
        while(true){
            if(Take('+'))x+=Product();
            else if(Take('-'))x-=Product();
            else return x;
        }
    }
    decimal Product()
    {
        decimal x=Factor();
        while(true){
            if(Take('*'))x*=Factor();
            else if(Take('/'))x/=Factor();
            else return x;
        }
    }
    decimal Factor()
    {
        if(Take('-'))return -Factor();
        if(Take('+'))return Factor();
        decimal x;
        if(Take('(')){
            x=Sum();
            if(!Take(')'))throw new FormatException("缺少右括号");
        }else if(Take('π'))x=3.1415926535897932384626433833m;
        else if(Take('√')){
            var value=Factor();
            if(value<0)throw new FormatException("负数不能开平方");
            x=(decimal)Math.Sqrt((double)value);
        }else{
            int start=pos;
            while(pos<text.Length&&(char.IsDigit(text[pos])||text[pos]=='.'))pos++;
            if(!decimal.TryParse(text.Substring(start,pos-start),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out x))
                throw new FormatException("请检查数字和运算符");
        }
        while(true){
            if(Take('%'))x/=100;
            else if(Take('²'))x*=x;
            else return x;
        }
    }
}
