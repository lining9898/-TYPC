using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using Autodesk.AutoCAD.Runtime;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
using Document=Autodesk.AutoCAD.ApplicationServices.Document;

namespace CadDrawingNumber;

public sealed class BatchPlotCommands
{
    [CommandMethod("PLDY",CommandFlags.Modal|CommandFlags.NoBlockEditor)]
    public void Print()=>Run(false);

    [CommandMethod("TZML",CommandFlags.Modal|CommandFlags.NoBlockEditor)]
    public void Index()=>Run(true);

    private static void Run(bool onlyIndex)
    {
        var doc=AcApp.DocumentManager.MdiActiveDocument;
        if(doc==null)return;
        var ed=doc.Editor;
        try
        {
            if(!doc.Database.TileMode){ed.WriteMessage("\n请切换到模型选项卡后运行 PLDY。");return;}
            using var view=ed.GetCurrentView();
            if(view.PerspectiveEnabled || !view.ViewDirection.GetNormal().IsEqualTo(Vector3d.ZAxis) ||
                Math.Abs(Math.Sin(view.ViewTwist/2))>1e-7)
            {ed.WriteMessage("\n请先切换到未旋转的世界俯视图。");return;}
            var input=ed.GetSelection(new PromptSelectionOptions{MessageForAdding="\n框选图框块或闭合矩形，回车核对清单："},
                new SelectionFilter(new[]{new TypedValue((int)DxfCode.Start,"INSERT,LWPOLYLINE")}));
            if(input.Status!=PromptStatus.OK)return;
            var sheets=ReadSheets(doc.Database,input.Value.GetObjectIds());
            if(sheets.Count==0){ed.WriteMessage("\n未找到有效图框块或水平闭合矩形。");return;}
            PrintSheet.Suggest(sheets);
            var v=PlotSettingsValidator.Current;
            string[] Media(string device)
            {
                using var ps=new PlotSettings(true);
                v.SetPlotConfigurationName(ps,device,null);
                v.RefreshLists(ps);
                return v.GetCanonicalMediaNameList(ps).Cast<string>().ToArray();
            }
            var dir=Path.GetDirectoryName(doc.Name);
            using var form=new BatchPlotForm(sheets,v.GetPlotDeviceList().Cast<string>().ToArray(),
                v.GetPlotStyleSheetList().Cast<string>().Where(s=>s.EndsWith(doc.Database.PlotStyleMode?".ctb":".stb",StringComparison.OrdinalIgnoreCase)).ToArray(),
                Media,Directory.Exists(dir)?dir!:Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Path.GetFileNameWithoutExtension(doc.Name),onlyIndex);
            while(true)
            {
                var result=AcApp.ShowModalDialog(form);
                if(result==System.Windows.Forms.DialogResult.OK)break;
                if(result!=System.Windows.Forms.DialogResult.Retry)return;
                ReadTitles(doc,form.Pages);
                form.RefreshList();
                form.DialogResult=System.Windows.Forms.DialogResult.None;
            }
            if(form.Mode!=3 && PlotFactory.ProcessPlotState!=ProcessPlotState.NotPlotting)
                throw new InvalidOperationException("已有打印任务，请稍后重试。");
            if(form.MakeIndex)CreateIndex(doc,form);
            else Output(doc,form);
        }
        catch(System.Exception ex){ed.WriteMessage("\n批量打印停止："+ex.Message);}
    }

    private static List<PrintSheet> ReadSheets(Database db,ObjectId[] ids)
    {
        var sheets=new List<PrintSheet>();
        using var tr=db.TransactionManager.StartOpenCloseTransaction();
        foreach(var id in ids)
        {
            if(!(tr.GetObject(id,OpenMode.ForRead) is Entity e)||e.OwnerId!=db.CurrentSpaceId)continue;
            string label,no="",title="";
            if(e is BlockReference block)
            {
                label="块 · "+BlockNameSupport.GetEffectiveName(block,tr);

                foreach(ObjectId att in block.AttributeCollection)
                {
                    if(!(tr.GetObject(att,OpenMode.ForRead) is AttributeReference a))continue;
                    string tag=a.Tag.ToUpperInvariant().Replace("_","").Replace("-","").Replace(" ","");
                    if(tag=="图号"||tag=="图纸编号"||tag=="DWGNO"||tag=="SHEETNO")no=a.TextString.Trim();
                    if(tag=="图名"||tag=="图纸名称"||tag=="DWGNAME"||tag=="TITLE")title=a.TextString.Trim();
                }

            }
            else if(e is Polyline pl && Rectangular(pl))label="矩形 · "+pl.Layer;
            else continue;
            Extents3d box;
            try{box=e.GeometricExtents;}catch(Autodesk.AutoCAD.Runtime.Exception){continue;}
            var a1=box.MinPoint;var b=box.MaxPoint;
            if(b.X-a1.X>1e-6&&b.Y-a1.Y>1e-6)
                sheets.Add(new PrintSheet(label,a1.X,a1.Y,b.X,b.Y){Number=no,Title=title});
        }
        return sheets;
    }

    private static void ReadTitles(Document doc,PrintSheet[] pages)
    {
        var ed=doc.Editor;
        var db=doc.Database;
        var labels=new List<Tuple<Point3d,string>>();
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForRead);
            foreach(ObjectId id in space)
            {
                if(id.ObjectClass.Name!="AcDbText" && id.ObjectClass.Name!="AcDbMText")continue;
                var e=(Entity)tr.GetObject(id,OpenMode.ForRead);
                if(!e.Visible)continue;
                string text=e is DBText t?t.TextString:((MText)e).Text;
                if(string.IsNullOrWhiteSpace(text))continue;
                try
                {
                    var box=e.GeometricExtents;
                    labels.Add(Tuple.Create(box.MinPoint+(box.MaxPoint-box.MinPoint)*0.5,text.Trim()));
                }
                catch(Autodesk.AutoCAD.Runtime.Exception){ }
            }
        }
        PrintSheet? sample=null;
        foreach(string field in new[]{"图号","图名"})
        {
            var first=ed.GetPoint(new PromptPointOptions($"\n在同一张已勾选的样图内框选{field}文字，第一角点（回车跳过）："){AllowNone=true});
            if(first.Status==PromptStatus.None)continue;
            if(first.Status!=PromptStatus.OK)return;
            var second=ed.GetCorner("\n指定对角点：",first.Value);
            if(second.Status!=PromptStatus.OK)return;
            var a=first.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            var b=second.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            double left=Math.Min(a.X,b.X),right=Math.Max(a.X,b.X),bottom=Math.Min(a.Y,b.Y),top=Math.Max(a.Y,b.Y);
            bool Inside(PrintSheet s)=>left>=s.Left&&right<=s.Right&&bottom>=s.Bottom&&top<=s.Top;
            sample??=pages.Where(Inside).OrderBy(s=>s.Width*s.Height).FirstOrDefault();
            if(sample==null||!Inside(sample)){ed.WriteMessage("\n请在已勾选的同一图框内取样。");return;}
            double x1=(left-sample.Left)/sample.Width,x2=(right-sample.Left)/sample.Width;
            double y1=(bottom-sample.Bottom)/sample.Height,y2=(top-sample.Bottom)/sample.Height;
            foreach(var page in pages)
            {
                var texts=labels.Where(pair=>pair.Item1.X>=page.Left+x1*page.Width && pair.Item1.X<=page.Left+x2*page.Width &&
                    pair.Item1.Y>=page.Bottom+y1*page.Height && pair.Item1.Y<=page.Bottom+y2*page.Height)
                    .OrderByDescending(p=>p.Item1.Y).ThenBy(p=>p.Item1.X).Select(p=>p.Item2);
                var value=string.Join(" ",texts);
                if(value.Length==0)continue;
                if(field=="图号")page.Number=value;else page.Title=value;
            }
        }
    }

    private static bool Rectangular(Polyline pl)
    {
        if(!pl.Closed||pl.NumberOfVertices!=4)return false;
        int last=0;
        for(int i=0;i<4;i++)
        {
            if(Math.Abs(pl.GetBulgeAt(i))>1e-9)return false;
            var d=pl.GetPoint3dAt((i+1)%4)-pl.GetPoint3dAt(i);
            int axis=Math.Abs(d.X)<1e-6?1:Math.Abs(d.Y)<1e-6?2:0;
            if(axis==0||axis==last||d.Length<1e-6||Math.Abs(d.Z)>1e-6)return false;
            last=axis;
        }
        return true;
    }

    private static void CreateIndex(Document doc,BatchPlotForm form)
    {
        string target=Path.Combine(form.Folder,form.Prefix+"-图纸目录.xlsx");
        if(File.Exists(target))throw new IOException("请修改前缀，目录已存在："+target);
        var pages=form.IndexPages;
        var ed=doc.Editor;
        var pick=ed.GetPoint("\n指定图纸目录左上角（建议放在图框外，Esc 取消本次任务）：");
        if(pick.Status!=PromptStatus.OK)return;
        var size=ed.GetDouble(new PromptDoubleOptions("\n目录文字高度（图形单位）："){
            AllowNegative=false,AllowZero=false,UseDefaultValue=true,
            DefaultValue=Math.Max(1,Math.Round(Math.Max(pages[0].Width,pages[0].Height)/180,1))});
        if(size.Status!=PromptStatus.OK)return;
        var point=pick.Value.TransformBy(ed.CurrentUserCoordinateSystem);
        var db=doc.Database;
        using var data=new MemoryStream();
        DrawingIndex.WriteExcel(data,pages);
        if(form.Mode!=3)Output(doc,form);
        using var tr=db.TransactionManager.StartTransaction();
        var model=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
        using var table=new Table{TableStyle=db.Tablestyle,Position=point};
        table.SetSize(pages.Length+2,4);
        double h=size.Value;
        table.SetRowHeight(2.5*h);
        table.Cells[0,0].TextString="图纸目录";
        table.Cells[0,0].TextHeight=1.25*h;
        table.Cells[0,0].Alignment=CellAlignment.MiddleCenter;
        for(int j=0;j<4;j++)table.Columns[j].Width=new[]{6,18,40,12}[j]*h;
        for(int i=0;i<=pages.Length;i++)
        {
            var cells=i==0?DrawingIndex.Headings:pages[i-1].IndexRow(i);
            for(int j=0;j<4;j++)
            {
                var cell=table.Cells[i+1,j];
                cell.TextHeight=h;cell.Alignment=CellAlignment.MiddleCenter;
                cell.TextString=cells[j].Replace("\\","\\\\").Replace("{","\\{").Replace("}","\\}");
            }
        }
        table.GenerateLayout();model.AppendEntity(table);tr.AddNewlyCreatedDBObject(table,true);
        using(var file=new FileStream(target,FileMode.CreateNew,FileAccess.Write))data.WriteTo(file);
        tr.Commit();
        ed.WriteMessage($"\n已插入 {pages.Length} 张图纸的目录，Excel：{target}");
    }

    private static void Output(Document doc,BatchPlotForm form)
    {
        var pages=form.Pages;
        var files=form.Mode==2?new string[0]:form.Mode==1?
            new[]{Path.Combine(form.Folder,form.Prefix+".pdf")}:
            pages.Select((s,i)=>Path.Combine(form.Folder,s.OutputName(form.Prefix,i+1))).ToArray();
        foreach(string file in files)
            if(File.Exists(file)||Directory.Exists(file))throw new IOException("已存在同名文件，请修改前缀："+file);
        var db=doc.Database;
        using var tr=db.TransactionManager.StartTransaction();
        var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForRead);
        var layout=(Layout)tr.GetObject(space.LayoutId,OpenMode.ForRead);
        using var view=doc.Editor.GetCurrentView();
        var dcs=(Matrix3d.Rotation(-view.ViewTwist,view.ViewDirection,view.Target)*
            Matrix3d.Displacement(view.Target-Point3d.Origin)*Matrix3d.PlaneToWorld(view.ViewDirection)).Inverse();
        object old=AcApp.GetSystemVariable("BACKGROUNDPLOT");
        int done=0;
        try
        {
            AcApp.SetSystemVariable("BACKGROUNDPLOT",0);
            int step=form.Mode==1?pages.Length:1;
            for(int i=0;i<pages.Length;i+=step)
            {
                var settings=new List<PlotSettings>();
                var infos=new List<PlotInfo>();
                try
                {
                    for(int j=i;j<i+step;j++)
                    {
                        var s=pages[j];
                        var ps=new PlotSettings(true);settings.Add(ps);ps.CopyFrom(layout);
                        var v=PlotSettingsValidator.Current;
                        v.SetPlotConfigurationName(ps,form.Device,form.PaperFor(s));v.RefreshLists(ps);
                        v.SetPlotPaperUnits(ps,PlotPaperUnit.Millimeters);
                        v.SetPlotRotation(ps,PlotRotation.Degrees000);
                        var paper=ps.PlotPaperSize;
                        if((paper.X>paper.Y)!=(s.Width>s.Height))v.SetPlotRotation(ps,PlotRotation.Degrees090);
                        var ext=new Extents3d(new Point3d(s.Left,s.Bottom,0),new Point3d(s.Right,s.Top,0));
                        ext.TransformBy(dcs);
                        v.SetPlotType(ps,Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
                        v.SetPlotWindowArea(ps,new Extents2d(ext.MinPoint.X,ext.MinPoint.Y,ext.MaxPoint.X,ext.MaxPoint.Y));
                        v.SetUseStandardScale(ps,true);v.SetStdScaleType(ps,StdScaleType.ScaleToFit);
                        v.SetPlotCentered(ps,true);
                        if(form.Style.Length>0){v.SetCurrentStyleSheet(ps,form.Style);ps.PlotPlotStyles=true;}
                        var info=new PlotInfo{Layout=layout.ObjectId,OverrideSettings=ps};infos.Add(info);
                        using var validator=new PlotInfoValidator{MediaMatchingPolicy=MatchingPolicy.MatchEnabled};
                        validator.Validate(info);
                    }
                    string? path=form.Mode==2?null:files[i];
                    doc.Editor.WriteMessage($"\n正在输出第 {i+1} 至 {i+step} 张，共 {pages.Length} 张。");
                    Publish(infos,doc.Name,path);
                    done+=step;
                }
                finally
                {
                    foreach(var info in infos)info.Dispose();
                    foreach(var ps in settings)ps.Dispose();
                }
            }
        }
        finally
        {
            AcApp.SetSystemVariable("BACKGROUNDPLOT",old);
            doc.Editor.WriteMessage($"\n已提交 {done}/{pages.Length} 张。");
        }
    }

    private static void Publish(List<PlotInfo> pages,string name,string? path)
    {
        string? tmp=path==null?null:Path.Combine(Path.GetDirectoryName(path)!,"TYPC-"+Guid.NewGuid().ToString("N")+".pdf");
        try
        {
            using(var engine=PlotFactory.CreatePublishEngine())
            {
                engine.BeginPlot(null,null);
                try
                {
                    engine.BeginDocument(pages[0],name,null,1,tmp!=null,tmp);
                    try
                    {
                        for(int i=0;i<pages.Count;i++)
                        {
                            using var page=new PlotPageInfo();
                            engine.BeginPage(page,pages[i],i==pages.Count-1,null);
                            try {engine.BeginGenerateGraphics(null);engine.EndGenerateGraphics(null);}
                            finally {engine.EndPage(null);}
                        }
                    }
                    finally {engine.EndDocument(null);}
                }
                finally {engine.EndPlot(null);}
            }
            if(tmp!=null)
            {
                if(!File.Exists(tmp)||new FileInfo(tmp).Length==0)throw new IOException("PDF 未生成。");
                File.Move(tmp,path!);
            }
        }
        finally {if(tmp!=null&&File.Exists(tmp))File.Delete(tmp);}
    }
}
