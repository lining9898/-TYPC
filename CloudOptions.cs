using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using App=Autodesk.AutoCAD.ApplicationServices.Application;

namespace CadDrawingNumber;

internal sealed class CloudOptions
{
    internal static readonly string[] Shapes={"矩形","菱形","椭圆","多边形"};
    internal int Shape,Jitter=50;
    internal double Radius=2,Height=3,Width=.2;
    internal short Stroke=6,Leader=7,Text=7;
    internal string Style="",Author=Environment.UserName,Layer="TYPC-校审-云线批注";
    internal bool Print,Body=true,Date=true,By=true,Frame=true;
    internal bool HasLabel=>Body||Date||By;
    internal string Caption(string body,DateTime created)
    {
        var stamp=string.Join("\n",new[]{Date?created.ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture):"",By?Author:""}.Where(s=>s!=""));
        return string.Join("\n",new[]{Body?body.Trim():"",stamp}.Where(s=>s!=""));
    }
    internal static CloudOptions Read(PlotMemory prefs,string suffix,double height)
    {
        double Number(string key,double fallback,double min=1e-7)=>double.TryParse(prefs.Get(key+suffix),NumberStyles.Float,
            CultureInfo.InvariantCulture,out double v)&&v>=min&&v<=1e9?v:fallback;
        double h=Number("height",height);
        return new CloudOptions{
            Shape=prefs.Num("shape",0,0,3),Height=h,Width=Number("width",.2,0),
            Radius=Number("radius",Number("chord",Math.Max(1,Math.Round(h*2/3,2))*CloudReview.ChordFactor)/CloudReview.ChordFactor),
            Jitter=prefs.Num("jitter",50,0,100),Print=prefs.Get("print")=="1",
            Frame=prefs.Get("frame")!="0",Body=prefs.Get("body")!="0",Date=prefs.Get("date")!="0",By=prefs.Get("by")!="0",
            Style=prefs.Get("style"),Author=prefs.Get("author",Environment.UserName),
            Layer=prefs.Get("layer","TYPC-校审-云线批注"),Stroke=(short)prefs.Num("stroke",6,1,7),
            Leader=(short)prefs.Num("leader",7,1,7),Text=(short)prefs.Num("text",7,1,7)
        };
    }
    internal bool Save(PlotMemory prefs,string suffix)
    {
        prefs.Set("frame",Frame?1:0);prefs.Set("shape",Shape);prefs.Set("height"+suffix,Height);prefs.Set("width"+suffix,Width);
        prefs.Set("radius"+suffix,Radius);prefs.Set("jitter",Jitter);
        prefs.Set("print",Print?1:0);prefs.Set("body",Body?1:0);prefs.Set("date",Date?1:0);prefs.Set("by",By?1:0);
        prefs.Set("style",Style);prefs.Set("author",Author);prefs.Set("layer",Layer);
        prefs.Set("stroke",Stroke);prefs.Set("leader",Leader);prefs.Set("text",Text);
        return prefs.Save();
    }
    internal static string Variant(string name,bool print)=>name+(print?"-打印":"-不打印");
    internal bool Edit(Database db)
    {
        using var form=Settings(db);
        return App.ShowModalDialog(form)==DialogResult.OK;
    }
    internal Form Settings(Database db)
    {
        using var tr=db.TransactionManager.StartOpenCloseTransaction();
        var layers=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        foreach(ObjectId id in (LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead)){
            var layer=(LayerTableRecord)tr.GetObject(id,OpenMode.ForRead);
            if(!layer.IsDependent)layers[layer.Name]=layer.IsPlottable;
        }
        var styles=new List<string>();
        foreach(ObjectId id in (TextStyleTable)tr.GetObject(db.TextStyleTableId,OpenMode.ForRead)){
            var style=(TextStyleTableRecord)tr.GetObject(id,OpenMode.ForRead);
            if(!style.IsDependent&&!style.IsShapeFile)styles.Add(style.Name);
        }
        return new CloudSettingsForm(this,styles.OrderBy(x=>x).ToArray(),layers);
    }
}
