using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CadDrawingNumber;

internal static class PlotCompletion
{
    // Reserve the last percent for publication and any requested index. Rendering
    // is the expensive part of a combined PDF, so it gets 90% of the progress bar.
    internal static int Percent(int mode,int total,int completed,int merged,bool success)
    {
        if(success)return 100;
        if(total<=0)return 0;
        long rendered=Math.Min(total,Math.Max(0,completed));
        long added=Math.Min(rendered,Math.Max(0,merged));
        return mode==1?(int)((90*rendered+9*added)/total):(int)Math.Min(99,100*rendered/total);
    }
}

// Keep the first failed CAD operation visible even if the driver also fails on cleanup.
internal sealed class PlotPageTrace
{
    internal string Step="读取模型打印设置",Device="",Medium="",Style="",Window="";
    internal PrintSheet? Sheet;
    internal int Page;
    internal string Describe(Exception ex)
    {
        string id=Sheet==null?"":(Page>0?$"序号 {Page} ":"预览 ")+$"{Sheet.Number} {Sheet.Paper} · ";
        string message=id+Step+" · "+ex.Message;
        if(Sheet!=null)
            message+=$"\r\n设备 {Device}   纸张 {Medium}\r\n样式 {(Style==""?"沿用模型设置":Style)}   窗口 {Window}";
        return message;
    }

    internal string MatchMedium(IEnumerable<string> available)
    {
        Step="核对设备纸张";
        if(!string.IsNullOrWhiteSpace(Medium)){
            var name=available.FirstOrDefault(n=>string.Equals(n,Medium,StringComparison.OrdinalIgnoreCase));
            if(name!=null)return name;
        }
        throw new InvalidOperationException("当前设备没有这张纸，请重新选择设备和纸张");
    }

    internal void SetWindow(double left,double bottom,double right,double top,
        Action selectWindow,Action setArea,Func<Exception,bool> invalidInput)
    {
        Step="检查打印窗口";
        Window=$"({left:0.###}, {bottom:0.###}) – ({right:0.###}, {top:0.###})";
        double w=right-left,h=top-bottom;
        if(!(w>1e-6&&h>1e-6)||double.IsInfinity(w)||double.IsInfinity(h))
            throw new InvalidOperationException("图框转换后的窗口无效，请检查图框和当前视图");
        Step="启用窗口打印";
        try {selectWindow();}
        catch(Exception ex) when(invalidInput(ex))
        {
            // Some layouts have no previous window. Seed it before switching plot type.
            Step="预设窗口范围";
            setArea();
            Step="重新启用窗口打印";
            selectWindow();
            return;
        }
        Step="设置窗口范围";
        setArea();
    }
}

internal sealed class PrintSheet
{
    internal readonly string Name;
    internal readonly double Left, Bottom, Right, Top;
    internal string Number="", Title="", DrawingScale="", Subproject="", TitlePaper="";
    internal long Handle {get;set;}
    internal string Orientation="";
    internal bool SameFrame(PrintSheet other)
    {
        if(!Name.Equals(other.Name,StringComparison.OrdinalIgnoreCase)||Orientation!=other.Orientation)return false;
        if(Name.StartsWith("矩形",StringComparison.Ordinal))
            return Math.Abs(other.Width-Width)<Width*0.0001 && Math.Abs(other.Height-Height)<Height*0.0001;
        return (Width>=Height)==(other.Width>=other.Height) &&
            Math.Abs(Width*other.Height/(Height*other.Width)-1)<0.005;
    }
    internal readonly SheetFormat[] Candidates;
    private SheetFormat? automatic,manual;
    internal SheetFormat? Format {get=>manual??automatic;set=>manual=value;}
    private SheetFormat? remembered;
    private string SizeKey=>string.Format(System.Globalization.CultureInfo.InvariantCulture,
        "format.{0:0.00}x{1:0.00}",Math.Min(Width,Height),Math.Max(Width,Height));
    internal void RestoreFormat(PlotMemory memory)
    {
        string label=memory.Get(SizeKey);
        remembered=Candidates.FirstOrDefault(f=>f.Label==label);
    }
    internal bool SameSize(PrintSheet other)=>SizeKey==other.SizeKey;
    internal void ChooseFormat(SheetFormat? format,PlotMemory memory)
    {
        if(format!=null&&!Candidates.Contains(format))return;
        manual=format;
        remembered=format;
        memory.Set(SizeKey,format?.Label??"");
    }
    internal bool Inferred {get;private set;}
    internal bool NeedsChoice=>Candidates.Length>1 && manual==null && Inferred;
    internal string EffectiveScale=>string.IsNullOrWhiteSpace(DrawingScale)?FrameScale:DrawingScale;
    internal string FrameScale=>Format==null?"":"1:"+Denominator(Format);
    internal int Denominator(SheetFormat f)=>SheetFormat.NearestScale(Width,Height,f);

    internal string OutputScale(string medium)
    {
        if(medium.Length==0)return FrameScale;
        if(!SheetFormat.MediaSize(medium,out double a,out double b))return "待核";
        double ratio=Math.Max(Math.Max(Width,Height)/Math.Max(a,b),Math.Min(Width,Height)/Math.Min(a,b));
        return "1:"+ratio.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture);
    }
    internal static void DetectFormats(IEnumerable<PrintSheet> sheets)
    {
        var rows=sheets.ToArray();
        foreach(var s in rows.Where(s=>s.Candidates.Length>1))
        {
            string paper=s.TitlePaper.ToUpperInvariant().Replace(" ","").Replace("＋","+");
            var scale=System.Text.RegularExpressions.Regex.Match(s.DrawingScale,@"^\s*1\s*[:：∶/]\s*(\d+)\s*$");
            int.TryParse(scale.Groups[1].Value,out int denominator);
            s.automatic=s.Candidates.FirstOrDefault(f=>f.Label==paper)??
                s.Candidates.FirstOrDefault(f=>s.Denominator(f)==denominator);
            s.Inferred=s.automatic==null;
        }
        var counts=rows.Where(s=>s.Format!=null).GroupBy(s=>s.Denominator(s.Format!)).ToDictionary(g=>g.Key,g=>g.Count());
        foreach(var s in rows.Where(s=>s.NeedsChoice))
            s.automatic=s.remembered??s.Candidates.OrderBy(f=>SheetFormat.Error(s.Width,s.Height,f)).ThenByDescending(f=>counts.TryGetValue(s.Denominator(f),out int n)?n:0)
                .ThenBy(f=>Math.Abs(Math.Log(s.Denominator(f)/100.0))).First();
    }
    internal string Paper=>Format?.Label??"";
    internal string Dimensions=>Format==null?"待核":Width>=Height?
        $"{Format.Long}×{Format.Short}":$"{Format.Short}×{Format.Long}";
    internal string Caption=>string.Join("-",new[]{Number,Title}.Where(x=>x.Length>0));
    internal string[] IndexRow(int page)=>new[]{page.ToString(),Number,Title,EffectiveScale,Paper.Length>0?Paper:"非标 / 待核"};
    internal bool Selected = true;
    internal double Width => Right - Left;
    internal double Height => Top - Bottom;
    internal PrintSheet(string name,double left,double bottom,double right,double top)
    {
        Name=name; Left=left; Bottom=bottom; Right=right; Top=top;
        Candidates=SheetFormat.Matches(Width,Height,true);
        automatic=Candidates.Length==1?Candidates[0]:null;
        if(Candidates.Length>1)DetectFormats(new[]{this});
    }

    internal static List<PrintSheet> InWindow(IEnumerable<PrintSheet> sheets,
        double x1,double y1,double x2,double y2)
    {
        const double eps=1e-6;
        double left=Math.Min(x1,x2),right=Math.Max(x1,x2);
        double bottom=Math.Min(y1,y2),top=Math.Max(y1,y2);
        var known=sheets.Where(s=>s.Candidates.Length>0 &&
            s.Left>=left-eps && s.Right<=right+eps && s.Bottom>=bottom-eps && s.Top<=top+eps)
            .OrderByDescending(s=>s.Width*s.Height)
            .ThenByDescending(s=>s.Caption.Length).ThenBy(s=>s.Name.StartsWith("矩形")).ToArray();
        var outer=new List<PrintSheet>();
        foreach(var s in known)
        {
            if(outer.Any(t=>s.Left>=t.Left-0.001 && s.Right<=t.Right+0.001 &&
                s.Bottom>=t.Bottom-0.001 && s.Top<=t.Top+0.001))continue;
            outer.Add(s);
        }
        return outer;
    }
    internal static string SafeTitle(string title)
    {
        var invalid=Path.GetInvalidFileNameChars();
        return new string(title.Select(c=>invalid.Contains(c)||char.IsControl(c)||"\\/:*?\"<>|".Contains(c)?'_' :c)
            .Take(90).ToArray()).Trim().TrimEnd('.');
    }

    internal string NamedPdf(string template,string prefix,int page)
    {
        string stem=System.Text.RegularExpressions.Regex.Replace(template,@"\[(图号|图名|序号|前缀|图幅|比例|子项|图签图幅)\]",m=>m.Groups[1].Value switch
        {
            "子项"=>Subproject,"图签图幅"=>TitlePaper,
            "图号"=>Number,"图名"=>Title,"前缀"=>prefix,"图幅"=>Paper,"比例"=>EffectiveScale,
            _=>page.ToString("00")
        });
        stem=SafeTitle(stem).Trim('_','-',' ');
        return (stem.Length==0?page.ToString("00"):stem)+".pdf";
    }

    internal string OutputName(string prefix,int page)
    {
        string title=SafeTitle(Caption);
        return title.Length==0 ? FileName(prefix,page) : prefix+"-"+page.ToString("000")+"-"+title+".pdf";
    }

    // Group nearly aligned frames before sorting within a row or column.
    internal static List<PrintSheet> Sort(IEnumerable<PrintSheet> sheets,int direction)
    {
        if(direction==5)return sheets.OrderBy(s=>s.Number.Length==0).ThenBy(s=>
            System.Text.RegularExpressions.Regex.Replace(s.Number,@"[0-9]+",m=>m.Value.PadLeft(20,'0')),
            StringComparer.OrdinalIgnoreCase).ToList();
        bool rows=direction<2;
        var pending=(rows?sheets.OrderByDescending(s=>s.Top):sheets.OrderBy(s=>s.Left)).ToList();
        var result=new List<PrintSheet>();
        while(pending.Count>0)
        {
            var first=pending[0];
            var band=pending.Where(s=>rows?
                Math.Abs(first.Top-s.Top)<=0.2*Math.Min(first.Height,s.Height):
                Math.Abs(first.Left-s.Left)<=0.2*Math.Min(first.Width,s.Width)).ToList();
            result.AddRange(direction switch {
                1=>band.OrderByDescending(s=>s.Left),
                2=>band.OrderByDescending(s=>s.Top),
                3=>band.OrderBy(s=>s.Top),
                _=>band.OrderBy(s=>s.Left)
            });
            var done=new HashSet<PrintSheet>(band);
            pending.RemoveAll(done.Contains);
        }
        return result;
    }

    internal static string FileName(string prefix,int page) =>
        prefix+"-"+page.ToString("000")+".pdf";

    internal static bool ValidPrefix(string prefix) =>
        !string.IsNullOrWhiteSpace(prefix) && prefix.IndexOfAny(Path.GetInvalidFileNameChars())<0 &&
        prefix.IndexOfAny("\\/:*?\"<>|".ToCharArray())<0 && prefix!="." && prefix!="..";
}

// GB/T 50001-2017, tables 3.1.1 and 3.1.3. Dimensions refer to the
// outside sheet, not the printed border or title block.
internal sealed class SheetFormat
{
    internal readonly int Short,Long;
    internal readonly string Label;
    private SheetFormat(int shortEdge,int longEdge,string label)
    {Short=shortEdge;Long=longEdge;Label=label;}

    private static readonly int[] Scales={1,2,5,10,15,20,25,30,40,50,60,75,80,100,125,150,200,250,300,400,500,600,800,1000,1500,2000,2500,5000,10000};
    internal static readonly SheetFormat[] Formats=Build();
    private static SheetFormat[] Build()
    {
        var result=new List<SheetFormat>();
        void Add(string name,int width,int length,params int[] extended)
        {
            result.Add(new SheetFormat(width,length,name));
            for(int i=0;i<extended.Length;i++)
            {
                int q=(i+1)*(name=="A3"?2:1);
                string extra=q%4==0?(q/4).ToString():q%2==0?(q/2)+"/2":q+"/4";
                result.Add(new SheetFormat(width,extended[i],name+"+"+extra));
            }
        }
        Add("A0",841,1189,1486,1783,2080,2378);
        Add("A1",594,841,1051,1261,1471,1682,1892,2102);
        Add("A2",420,594,743,891,1041,1189,1338,1486,1635,1783,1932,2080);
        Add("A3",297,420,630,841,1051,1261,1471,1682,1892);
        Add("A4",210,297);
        result.Add(new SheetFormat(841,891,"特殊 841×891"));
        result.Add(new SheetFormat(1189,1261,"特殊 1189×1261"));
        return result.ToArray();
    }
    internal static SheetFormat? Identify(double width,double height)
    {
        var choices=Matches(width,height);
        return choices.Length==1?choices[0]:null;
    }
    internal static double Error(double width,double height,SheetFormat f)
    {
        int scale=NearestScale(width,height,f);
        double x=Math.Min(width,height)/scale-f.Short,y=Math.Max(width,height)/scale-f.Long;
        return Math.Round(x*x+y*y,8);
    }
    internal static SheetFormat[] Matches(double width,double height,bool includeAlternatives=false)
    {
        double a=Math.Min(width,height),b=Math.Max(width,height);
        var best=new List<SheetFormat>();
        double error=double.MaxValue;
        foreach(int scale in Scales)
        {
            double x=a/scale,y=b/scale;
            if(x<208 || x>1191)continue;
            foreach(var f in Formats)
            {
                double dx=Math.Abs(x-f.Short),dy=Math.Abs(y-f.Long);
                if(dx>2||dy>2)continue;
                if(includeAlternatives){best.Add(f);continue;}
                double score=dx*dx+dy*dy;
                if(score<error-1e-8){best.Clear();error=score;}
                if(Math.Abs(score-error)<1e-8)best.Add(f);
            }
        }
        return best.ToArray();
    }
    internal static int NearestScale(double width,double height,SheetFormat format)
    {
        double ratio=Math.Max(width,height)/format.Long;
        return Scales.OrderBy(n=>Math.Abs(n-ratio)).First();
    }
    internal static bool MediaSize(string name,out double a,out double b)
    {
        var m=System.Text.RegularExpressions.Regex.Match(name,
            @"(?<![\d.])(\d{3,4}(?:\.\d+)?)\s*_?[xX×*]_?\s*(\d{3,4}(?:\.\d+)?)(?![\d.])");
        a=b=0;
        if(!m.Success)return false;
        a=double.Parse(m.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);
        b=double.Parse(m.Groups[2].Value,System.Globalization.CultureInfo.InvariantCulture);
        return a>0&&b>0;
    }
    internal string Match(IEnumerable<string> names)
    {
        string fallback="";
        foreach(var name in names)
        {
            if(!MediaSize(name,out double a,out double b))continue;
            if(Math.Abs(Math.Min(a,b)-Short)>0.5 || Math.Abs(Math.Max(a,b)-Long)>0.5)continue;
            if(name.IndexOf("full_bleed",StringComparison.OrdinalIgnoreCase)>=0)return name;
            if(fallback.Length==0)fallback=name;
        }
        return fallback;
    }
}