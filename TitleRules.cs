using System;
using System.Linq;
using System.Collections.Generic;

namespace CadDrawingNumber;

internal sealed class TitleRules
{
    internal static readonly string[] Fields={"图号","图名","图纸比例"};
    internal readonly string[] Layers={"","",""};
    internal readonly string[] Tags={"图号|图纸编号|DWGNO|SHEETNO","图名|图纸名称|DWGNAME|TITLE","比例|图纸比例|SCALE|DWGSCALE"};
    internal int Mode,Depth=2;
    internal bool UsesBox=>Mode==0||Mode==3;
    internal bool UsesTag=>Mode==1||Mode==3;
    internal bool UsesLayer=>Mode==2||Mode==3;

    internal static string Normalize(string tag)=>tag.ToUpperInvariant().Replace("_","").Replace("-","").Replace(" ","");
    private static string[] Names(string text)=>text.Split(new[]{'|',';','；'},StringSplitOptions.RemoveEmptyEntries)
        .Select(s=>s.Trim()).Where(s=>s.Length>0).ToArray();

    // Use the nearest paper edges so extending the opposite end of a frame
    // does not stretch the sampled title block. Unknown sizes use fractions.
    internal static Func<PrintSheet,TitleLabel,bool> Region(PrintSheet sample,double left,double bottom,double right,double top)
    {
        bool east=left+right>sample.Left+sample.Right,north=bottom+top>sample.Bottom+sample.Top;
        double PaperWidth(PrintSheet s)=>s.Width>s.Height?s.Format!.Long:s.Format!.Short;
        double PaperHeight(PrintSheet s)=>s.Width>s.Height?s.Format!.Short:s.Format!.Long;
        double x1=(east?sample.Right-right:left-sample.Left)/sample.Width;
        double x2=(east?sample.Right-left:right-sample.Left)/sample.Width;
        double y1=(north?sample.Top-top:bottom-sample.Bottom)/sample.Height;
        double y2=(north?sample.Top-bottom:top-sample.Bottom)/sample.Height;
        return (page,t)=>{
            double x=(east?page.Right-t.X:t.X-page.Left)/page.Width;
            double y=(north?page.Top-t.Y:t.Y-page.Bottom)/page.Height;
            if(sample.Format!=null&&page.Format!=null)
            {
                x*=PaperWidth(page)/PaperWidth(sample);
                y*=PaperHeight(page)/PaperHeight(sample);
            }
            return x>=x1&&x<=x2&&y>=y1&&y<=y2;
        };
    }

    internal string Resolve(int field,IEnumerable<TitleLabel> items,Func<TitleLabel,bool>? region)
    {
        var labels=items.Where(t=>Depth==2||t.Depth<=Depth).ToArray();
        if(UsesTag)
        {
            foreach(string tag in Names(Tags[field]))
            {
                var attr=labels.FirstOrDefault(t=>t.Tag.Length>0&&Normalize(t.Tag)==Normalize(tag));
                if(attr!=null)return attr.Text;
            }
        }
        string Join(IEnumerable<TitleLabel> texts)=>string.Join(" ",texts.OrderByDescending(t=>t.Y)
            .ThenBy(t=>t.X).Select(t=>t.Text).Distinct());
        var layers=Names(Layers[field]);
        bool OnLayer(TitleLabel label)=>layers.Contains(label.Layer,StringComparer.OrdinalIgnoreCase);
        if(UsesLayer&&layers.Length>0)
        {
            var text=Join(labels.Where(OnLayer));
            if(text.Length>0)return text;
        }
        return UsesBox&&region!=null?Join(labels.Where(t=>region(t)&&(Mode==3||layers.Length==0||OnLayer(t)))):"";
    }
}

internal sealed class TitleLabel
{
    internal readonly double X,Y;
    internal readonly string Text,Layer,Tag;
    internal readonly int Depth;
    internal TitleLabel(double x,double y,string text,string layer,string tag,int depth)
    {X=x;Y=y;Text=text;Layer=layer;Tag=tag;Depth=depth;}
}
