using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CadDrawingNumber;

internal sealed class PrintSheet
{
    internal readonly string Name;
    internal readonly double Left, Bottom, Right, Top;
    internal string Number="", Title="";
    internal string Caption=>string.Join("-",new[]{Number,Title}.Where(x=>x.Length>0));
    internal string[] IndexRow(int page)=>new[]{page.ToString(),Number,Title,Paper.Length>0?Paper:"非标 / 待核"};
    internal bool Selected = true;
    internal double Width => Right - Left;
    internal double Height => Top - Bottom;
    internal PrintSheet(string name,double left,double bottom,double right,double top)
    {
        Name=name; Left=left; Bottom=bottom; Right=right; Top=top;
    }

    internal string Paper
    {
        get
        {
            double w=Math.Max(Width,Height),h=Math.Min(Width,Height);
            int[] lengths={1189,841,594,420,297,210};
            foreach(double scale in new double[]{1,2,5,10,20,25,30,40,50,60,75,80,100,125,150,200,250,300,400,500,1000})
                for(int i=0;i<5;i++)
                    if(Math.Abs(w/scale-lengths[i])<=2 && Math.Abs(h/scale-lengths[i+1])<=2)
                        return "A"+i;
            return "";
        }
    }

    internal bool LikelyFrame=>Paper.Length>0 || Caption.Length>0 || Name.Contains("图框") ||
        Name.IndexOf("TITLEBLOCK",StringComparison.OrdinalIgnoreCase)>=0;
    internal static void Suggest(List<PrintSheet> sheets)
    {
        var known=sheets.Where(s=>s.LikelyFrame).OrderByDescending(s=>s.Width*s.Height)
            .ThenByDescending(s=>s.Caption.Length).ToArray();
        var outer=new List<PrintSheet>();
        foreach(var s in sheets)s.Selected=false;
        foreach(var s in known)
        {
            if(outer.Any(t=>s.Left>=t.Left-0.001 && s.Right<=t.Right+0.001 &&
                s.Bottom>=t.Bottom-0.001 && s.Top<=t.Top+0.001))continue;
            outer.Add(s);s.Selected=true;
        }
        if(sheets.Count==1)sheets[0].Selected=true;
    }

    internal static string SafeTitle(string title)
    {
        var invalid=Path.GetInvalidFileNameChars();
        return new string(title.Select(c=>invalid.Contains(c)||char.IsControl(c)||"\\/:*?\"<>|".Contains(c)?'_' :c)
            .Take(90).ToArray()).Trim().TrimEnd('.');
    }

    internal string OutputName(string prefix,int page)
    {
        string title=SafeTitle(Caption);
        return title.Length==0 ? FileName(prefix,page) : prefix+"-"+page.ToString("000")+"-"+title+".pdf";
    }

    // Group nearly aligned frames before sorting within a row or column.
    internal static List<PrintSheet> Sort(IEnumerable<PrintSheet> sheets,int direction)
    {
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
