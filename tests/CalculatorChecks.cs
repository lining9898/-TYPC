using System;
using CadDrawingNumber;
internal static class CalculatorChecks
{
    internal static void Run(Action<bool,string> check)
    {
        foreach(var pair in new[]{
            ("2+3*4","14"),("（6000−200×2）÷4","1400"),("0.1+0.2","0.3"),
            ("-(-5+2)","3"),("2*-3","-6"),("2400×12.5%","300"),("√(3²+4²)","5"),
            ("(1.25+0.75)²","4"),("  12 / 4  ","3"),("1÷1000000000000","0.000000000001")
        })check(CalculatorExpression.Evaluate(pair.Item1)==pair.Item2,pair.Item1);
        foreach(string bad in new[]{"","(1+2","3*","1.1.1","4 2","√(-9)","1/(3-3)","2+foo","5)","999999999999999999999²"}){
            bool failed=false;
            try{CalculatorExpression.Evaluate(bad);}
            catch(Exception e) when(e is FormatException||e is ArithmeticException){failed=true;}
            check(failed,"reject "+bad);
        }
    }
}
