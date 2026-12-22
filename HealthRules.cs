using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace CadDrawingNumber;

internal static class HealthRules
{
    internal static string FontFile(string name)
    {
        name=(name??"").Trim();
        return name.Length==0||System.IO.Path.HasExtension(name)?name:name+".shx";
    }
    internal static string Number(double v)=>v.ToString("R",CultureInfo.InvariantCulture);
    internal static string Point(double x,double y,double z)=>Number(x)+","+Number(y)+","+Number(z);
    internal static string Line(string a,string b)=>string.CompareOrdinal(a,b)<0?"L"+a+"|"+b:"L"+b+"|"+a;
    internal static string Issue(string value,bool missing)
    {
        if(missing)return "缺字体文字";
        return value.Contains("�")||value.Contains("??")||value.Contains("□□")?"疑似乱码":"文字";
    }
    internal static Dictionary<T,int> Depths<T>(Dictionary<T,List<T>> graph) where T:notnull
    {
        var depths=new Dictionary<T,int>();
        var active=new HashSet<T>();
        int Visit(T id)
        {
            if(depths.TryGetValue(id,out var result))return result;
            if(!graph.TryGetValue(id,out var children))return 0;
            if(!active.Add(id))throw new InvalidOperationException("检测到循环块引用。");
            int max=0;
            foreach(var child in children)max=Math.Max(max,1+Visit(child));
            active.Remove(id);
            return depths[id]=max;
        }
        foreach(var id in graph.Keys)Visit(id);
        return depths;
    }
}

internal sealed class HealthRow
{
    internal readonly string Kind,Name,Detail,Location;
    internal HealthRow(string kind,string name,string detail,string location="")
    {Kind=kind;Name=name;Detail=detail;Location=location;}
    internal string[] Values=>new[]{Kind,Name,Detail,Location};
    internal string Line=>string.Join("\t",Values).Replace("\r"," ").Replace("\n"," ");
}
