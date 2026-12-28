using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CadDrawingNumber;

internal static class StairNotes
{
    internal const string Default="1、除另有注明外，图中尺寸单位为 mm。\r\n"+
        "2、本梯段混凝土强度等级为 Q。\r\n"+
        "3、除另有注明外，钢筋保护层厚度为 C mm。\r\n"+
        "4、钢筋表所列长度为理论值，批量生产前应翻样核实下料长度。";
    internal const string Layer="预制楼梯_详图说明";
    static readonly Regex Tokens=new(@"\{(编号|混凝土|保护层|板厚|踏步数|梯宽|梯高|踏宽)\}|(?<![A-Za-z0-9_])(?:Q(?![A-Za-z0-9_-])|C(?=mm(?![A-Za-z0-9_])|\s|[，。、；,.;）)]|$)|[dDfFastv](?=[0-9]|[^A-Za-z0-9_]|$))");
    internal static string Resolve(StairSpec s,string template,bool steel){
        return Tokens.Replace(template,m=>{
            string key=m.Groups[1].Success?m.Groups[1].Value:m.Value;
            return key switch{
                "编号"=>s.编号,"混凝土" or "Q"=>s.混凝土,"保护层" or "C"=>StairSheet.Millimetres(s.保护层),
                "板厚"=>StairSheet.Millimetres(s.t),"踏步数"=>s.N.ToString(),"梯宽"=>StairSheet.Millimetres(s.B),
                "梯高"=>StairSheet.Millimetres(s.H),"踏宽"=>StairSheet.Millimetres(s.b),
                _ when !steel=>m.Value,
                _=> (key switch{"d"=>"HPB300","D"=>"HRB335","f"=>"HRB400","F"=>"HRB500","a"=>"CRB550",
                    "s"=>"CRB600H","t"=>"HTRB600","v"=>"HTRB630",_=>key})+
                    (m.Index+1<template.Length&&char.IsDigit(template[m.Index+1])?" Φ":"")
            };
        });
    }
    // Keep the original template in the spec, including manual numbering and paragraph breaks.
    internal static string WindowsLines(string text)=>text.Replace("\r\n","\n").Replace('\r','\n').Replace("\n","\r\n");
    internal static IEnumerable<(string text,int indent)> Lines(StairSpec s){
        if(!s.布置说明||string.IsNullOrWhiteSpace(s.说明))yield break;
        var body=Resolve(s,s.说明,s.说明钢筋简写);
        foreach(var line in WindowsLines(body).TrimEnd().Split('\n')){
            string text=line.TrimEnd().Replace("\t","    ");
            int indent=0,start=0;
            int hanging=Regex.IsMatch(text,@"^\s*\d+[、.．)]")?2:0;
            do{
                int end=Math.Min(text.Length,start+60-indent);
                if(end<text.Length){
                    if("，。；、）】,.!?".Contains(text[end]))end--;
                    int cut=end;
                    while(cut>start&&text[cut-1]<128&&text[cut]<128&&!char.IsWhiteSpace(text[cut-1]))cut--;
                    if(cut-start>(end-start)/2)end=cut;
                    if(char.IsHighSurrogate(text[end-1]))end--;
                }
                yield return (text.Substring(start,end-start),indent);
                start=end;indent=hanging;
                while(start<text.Length&&text[start]==' ')start++;
            }while(start<text.Length);
        }
    }
}
