using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;

namespace CadDrawingNumber;

// Per-user preferences only. Never store entity IDs or the extracted title text.
internal sealed class PlotMemory
{
    private readonly string file;
    private readonly Dictionary<string,string> values=new Dictionary<string,string>();
    internal PlotMemory(string? folder=null,string name="plot")
    {
        file=Path.Combine(folder??Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"TYPC"),name+".prefs");
        try
        {
            if(!File.Exists(file))return;
            foreach(string line in File.ReadAllLines(file))
            {
                int sep=line.IndexOf('=');
                if(sep>0)values[line.Substring(0,sep)]=line.Substring(sep+1);
            }
        }
        catch(IOException){}
        catch(UnauthorizedAccessException){}
    }
    internal string Get(string key,string fallback="")=>values.TryGetValue(key,out var value)?value:fallback;
    internal int Num(string key,int fallback,int min,int max)=>
        int.TryParse(Get(key),out int n)&&n>=min&&n<=max?n:fallback;
    internal void Set(string key,object value)=>values[key]=(Convert.ToString(value,CultureInfo.InvariantCulture)??"").Replace("\r","").Replace("\n","");
    internal bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllLines(file,values.Select(v=>v.Key+"="+v.Value));
            return true;
        }
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    internal void ReadRules(TitleRules rules)
    {
        rules.Mode=Num("method",0,0,3);rules.Depth=Num("depth",2,0,2);
        for(int i=0;i<3;i++)
        {
            rules.Layers[i]=Get("layer"+i);
            rules.Tags[i]=Get("tag"+i,rules.Tags[i]);
        }
    }
    internal void StoreRules(TitleRules rules)
    {
        Set("method",rules.Mode);Set("depth",rules.Depth);
        for(int i=0;i<3;i++){Set("layer"+i,rules.Layers[i]);Set("tag"+i,rules.Tags[i]);}
    }

    private static string Signature(PrintSheet page)=>page.Name+"|"+page.Orientation+"|"+page.Paper+"|"+page.Dimensions;
    internal void StoreRegions(PrintSheet sample,string[] boxes)
    {
        Set("frame",Signature(sample));
        for(int i=0;i<boxes.Length;i++)Set("region"+i,boxes[i]);
    }
    internal static string Box(PrintSheet s,double left,double bottom,double right,double top)=>
        string.Join(",",new[]{(left-s.Left)/s.Width,(bottom-s.Bottom)/s.Height,(right-s.Left)/s.Width,(top-s.Bottom)/s.Height}
            .Select(x=>x.ToString("R",CultureInfo.InvariantCulture)));

    internal Func<PrintSheet,TitleLabel,bool>? Region(PrintSheet s,int field,out string encoded)
    {
        encoded="";
        if(s.Format==null||Get("frame")!=Signature(s))return null;
        var tokens=Get("region"+field).Split(',');
        if(tokens.Length!=4)return null;
        var c=new double[4];
        for(int i=0;i<c.Length;i++)
            if(!double.TryParse(tokens[i],NumberStyles.Float,CultureInfo.InvariantCulture,out c[i])||
                double.IsNaN(c[i])||c[i]<0||c[i]>1)return null;
        if(c[0]>=c[2]||c[1]>=c[3])return null;
        encoded=Get("region"+field);
        return TitleRules.Region(s,s.Left+c[0]*s.Width,s.Bottom+c[1]*s.Height,
            s.Left+c[2]*s.Width,s.Bottom+c[3]*s.Height);
    }
}
