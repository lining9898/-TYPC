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

    private static string StyleFolders()
    {
        static object Read(object value,string name)=>value.GetType().InvokeMember(name,
            System.Reflection.BindingFlags.GetProperty,null,value,null)!;
        return Convert.ToString(Read(Read(AcApp.Preferences,"Files"),"PrinterStyleSheetPath"))??"";
    }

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
            var first=ed.GetPoint("\n框选要识别的图纸范围，指定第一个角点：");
            if(first.Status!=PromptStatus.OK)return;
            var second=WindowPreview.Pick(ed, "\n指定对角点，仅识别完整落在范围内的国标图框：",first.Value);
            if(second.Status!=PromptStatus.OK)return;
            var a=first.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            var b=second.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            if(Math.Abs(a.X-b.X)<1e-6||Math.Abs(a.Y-b.Y)<1e-6)
            {ed.WriteMessage("\n框选范围不能为零。");return;}
            var input=ed.SelectCrossingWindow(first.Value,second.Value,
                new SelectionFilter(new[]{new TypedValue((int)DxfCode.Start,"INSERT,LWPOLYLINE,TEXT,MTEXT")}));
            if(input.Status!=PromptStatus.OK){ed.WriteMessage("\n框选范围内没有图框块或闭合矩形。");return;}
            var scope=input.Value.GetObjectIds();
            var candidates=ReadSheets(doc.Database,scope);
            var sheets=PrintSheet.InWindow(candidates,a.X,a.Y,b.X,b.Y);
            if(sheets.Count==0)
            {ed.WriteMessage("\n未找到完整的国标外框。请检查范围、外框尺寸和模型单位（毫米）。");return;}
            ed.WriteMessage($"\n范围内识别到 {sheets.Count} 张图纸，已排除跨界、重复、内框及不匹配的尺寸。");
            var v=PlotSettingsValidator.Current;
            string[] Media(string device)
            {
                using var ps=new PlotSettings(true);
                v.SetPlotConfigurationName(ps,device,null);
                v.RefreshLists(ps);
                return v.GetCanonicalMediaNameList(ps).Cast<string>().ToArray();
            }
            var dir=Path.GetDirectoryName(doc.Name);
            string[] Styles()=>v.GetPlotStyleSheetList().Cast<string>()
                .Where(s=>s.EndsWith(doc.Database.PlotStyleMode?".ctb":".stb",StringComparison.OrdinalIgnoreCase)).ToArray();
            using var form=new BatchPlotForm(sheets,v.GetPlotDeviceList().Cast<string>().ToArray(),Styles(),
                Media,Directory.Exists(dir)?dir!:Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Path.GetFileNameWithoutExtension(doc.Name),onlyIndex);
            form.StyleFolders=StyleFolders;
            form.ReloadStyles=()=>{
                using var ps=new PlotSettings(true);
                v.RefreshLists(ps);
                return Styles();
            };
            using(var tx=doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                var space=(BlockTableRecord)tx.GetObject(doc.Database.CurrentSpaceId,OpenMode.ForRead);
                var model=(Layout)tx.GetObject(space.LayoutId,OpenMode.ForRead);
                form.ModelStyle=model.CurrentStyleSheet??"";
                form.ModelOptions=new PlotStyleOptions(model.PlotPlotStyles,model.PrintLineweights,model.PlotTransparency);
                var layers=(LayerTable)tx.GetObject(doc.Database.LayerTableId,OpenMode.ForRead);
                form.LayerNames=layers.Cast<ObjectId>().Select(id=>((LayerTableRecord)tx.GetObject(id,OpenMode.ForRead)).Name).OrderBy(n=>n).ToArray();
            }
            while(true)
            {
                var result=AcApp.ShowModalDialog(form);
                if(result==System.Windows.Forms.DialogResult.OK)break;
                if(result==System.Windows.Forms.DialogResult.Yes && form.PreviewPage!=null)
                {
                    try
                    {
                        if(PlotFactory.ProcessPlotState!=ProcessPlotState.NotPlotting)throw new InvalidOperationException("已有打印任务。");
                        Output(doc,form,form.PreviewPage);
                    }
                    catch(System.Exception ex){ed.WriteMessage("\n预览未完成："+ex.Message);}
                }
                else if(result==System.Windows.Forms.DialogResult.Ignore)
                {
                    var sample=form.SamplePage;
                    if(sample==null)
                    {
                        var pick=ed.GetEntity("\n点选清单中已勾选的一张样框：");
                        if(pick.Status==PromptStatus.OK)
                        {
                            sample=form.Pages.FirstOrDefault(p=>p.Handle==pick.ObjectId.Handle.Value);
                            if(sample==null)ed.WriteMessage("\n该图框未在当前勾选列表中。");
                        }
                    }
                    if(sample!=null)
                    {
                        var matches=form.Pages.Where(sample.SameFrame).ToArray();
                        ed.WriteMessage($"\n本次同步 {matches.Length} 张同类图框。");
                        WithSample(doc,sample,()=>ReadTitles(doc,matches,new TitleRules{Depth=form.Rules.Depth},scope,sample));
                    }
                }
                else if(result==System.Windows.Forms.DialogResult.Retry)ReadTitles(doc,form.Pages,form.Rules,scope);
                else return;
                form.RefreshList();
                form.DialogResult=System.Windows.Forms.DialogResult.None;
            }
            if(form.Mode!=3 && PlotFactory.ProcessPlotState!=ProcessPlotState.NotPlotting)
                throw new InvalidOperationException("已有打印任务，请稍后重试。");
            var progress=new PlotProgress();
            try
            {
                if(form.MakeIndex)CreateIndex(doc,form,progress);
                else Output(doc,form,progress:progress);
                progress.Finish();
            }
            catch(OperationCanceledException) when(progress.CancelRequested)
            {
                progress.Finish();
                ed.WriteMessage("\n已取消批量打印。");
            }
            catch(System.Exception ex){progress.Finish(ex.Message);throw;}
        }
        catch(System.Exception ex){ed.WriteMessage("\n批量打印停止："+ex.Message);}
    }

    private static void WithSample(Document doc,PrintSheet sheet,Action action)
    {
        var ed=doc.Editor;
        using var original=ed.GetCurrentView();
        using var zoom=ed.GetCurrentView();
        double aspect=zoom.Width/zoom.Height;
        zoom.Height=Math.Max(sheet.Height,sheet.Width/aspect)*1.12;
        zoom.Width=zoom.Height*aspect;
        zoom.CenterPoint=new Point2d((sheet.Left+sheet.Right)/2-zoom.Target.X,(sheet.Top+sheet.Bottom)/2-zoom.Target.Y);
        var db=doc.Database;
        ObjectId id=db.GetObjectId(false,new Handle(sheet.Handle),0);
        void Mark(bool on)
        {
            using var tx=db.TransactionManager.StartOpenCloseTransaction();
            var entity=(Entity)tx.GetObject(id,OpenMode.ForRead);
            if(on)entity.Highlight();else entity.Unhighlight();
        }
        try
        {
            ed.SetCurrentView(zoom);Mark(true);ed.UpdateScreen();action();
        }
        finally
        {
            try{Mark(false);}finally{ed.SetCurrentView(original);ed.UpdateScreen();}
        }
    }

    private static List<PrintSheet> ReadSheets(Database db,ObjectId[] ids)
    {
        var sheets=new List<PrintSheet>();
        using var tr=db.TransactionManager.StartOpenCloseTransaction();
        foreach(var id in ids)
        {
            if(id.ObjectClass.Name!="AcDbBlockReference" && id.ObjectClass.Name!="AcDbPolyline")continue;
            if(!(tr.GetObject(id,OpenMode.ForRead) is Entity e)||e.OwnerId!=db.CurrentSpaceId||!e.Visible)continue;
            string label,no="",title="",scale="",paperTag="";
            if(e is BlockReference block)
            {
                label="块 · "+BlockNameSupport.GetEffectiveName(block,tr);


                foreach(ObjectId att in block.AttributeCollection)
                {
                    if(!(tr.GetObject(att,OpenMode.ForRead) is AttributeReference a))continue;
                    string tag=a.Tag.ToUpperInvariant().Replace("_","").Replace("-","").Replace(" ","");
                    if(tag=="图号"||tag=="图纸编号"||tag=="DWGNO"||tag=="SHEETNO")no=a.TextString.Trim();
                    if(tag=="图幅"||tag=="图纸幅面"||tag=="图纸规格"||tag=="图签图幅"||tag=="SIZE"||tag=="PAPERSIZE")paperTag=a.TextString.Trim();
                    if(tag=="比例"||tag=="图纸比例"||tag=="SCALE"||tag=="DWGSCALE")scale=a.TextString.Trim();
                    if(tag=="图名"||tag=="图纸名称"||tag=="DWGNAME"||tag=="TITLE")title=a.TextString.Trim();
                }

            }
            else if(e is Polyline pl && Rectangular(pl))label="矩形 · "+pl.Layer;
            else continue;
            Extents3d box;
            try{box=e.GeometricExtents;}catch(Autodesk.AutoCAD.Runtime.Exception){continue;}
            var a1=box.MinPoint;var b=box.MaxPoint;
            if(b.X-a1.X>1e-6&&b.Y-a1.Y>1e-6)
            {
                var sheet=new PrintSheet(label,a1.X,a1.Y,b.X,b.Y){Number=no,Title=title,DrawingScale=scale,TitlePaper=paperTag,Handle=id.Handle.Value};
                if(e is BlockReference br)
                    sheet.Orientation=$"{Math.Round(br.Rotation,5)}:{Math.Sign(br.ScaleFactors.X)}:{Math.Sign(br.ScaleFactors.Y)}";
                sheets.Add(sheet);
            }
        }
        return sheets;
    }

    private static void ReadTitles(Document doc,PrintSheet[] pages,TitleRules rules,ObjectId[] scope,PrintSheet? sample=null)
    {
        var ed=doc.Editor;
        var db=doc.Database;
        var labels=new List<TitleLabel>();
        var stack=new HashSet<ObjectId>();
        using(var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForRead);
            void AddLabel(Entity entity,Matrix3d transform)
            {
                if(!entity.Visible || entity is AttributeReference attr && attr.Invisible)return;
                string text=entity is DBText t?t.TextString:((MText)entity).Text;
                if(string.IsNullOrWhiteSpace(text))return;
                try
                {
                    var box=entity.GeometricExtents;
                    var center=box.MinPoint+(box.MaxPoint-box.MinPoint)*0.5;
                    var q=center.TransformBy(transform);
                    string tag=entity is AttributeReference ar?ar.Tag:entity is AttributeDefinition ad?ad.Tag:"";
                    labels.Add(new TitleLabel(q.X,q.Y,text.Trim(),entity.Layer,tag,
                        stack.Count-1+(entity is AttributeReference?1:0)));
                }
                catch(Autodesk.AutoCAD.Runtime.Exception){ }
            }

            void Scan(BlockTableRecord record,Matrix3d transform)
            {
                if(record.IsFromExternalReference || record.IsFromOverlayReference ||
                    stack.Count>=12 || !stack.Add(record.ObjectId))return;
                try
                {
                    foreach(ObjectId id in stack.Count==1?scope:record.Cast<ObjectId>())
                    {
                        string type=id.ObjectClass.Name;
                        if(type!="AcDbText"&&type!="AcDbMText"&&type!="AcDbBlockReference"&&type!="AcDbAttributeDefinition")continue;
                        if(!(tr.GetObject(id,OpenMode.ForRead) is Entity entity)||!entity.Visible)continue;
                        if(entity is BlockReference br)
                        {
                            if(rules.Depth<2&&stack.Count>rules.Depth)continue;
                            // Attribute references already include the owning insert transform.
                            foreach(ObjectId aid in br.AttributeCollection)
                                if(tr.GetObject(aid,OpenMode.ForRead) is AttributeReference att)AddLabel(att,transform);
                            if(tr.GetObject(br.BlockTableRecord,OpenMode.ForRead) is BlockTableRecord child)
                                Scan(child,transform*br.BlockTransform);
                        }
                        else if(entity is AttributeDefinition def && (!def.Constant||def.Invisible))continue;
                        else AddLabel(entity,transform);
                    }
                }
                finally {stack.Remove(record.ObjectId);}
            }
            Scan(space,Matrix3d.Identity);
        }
        var bySheet=pages.ToDictionary(page=>page,page=>labels.Where(t=>t.X>=page.Left&&t.X<=page.Right&&
            t.Y>=page.Bottom&&t.Y<=page.Top).ToArray());
        if(sample!=null)
        {
            PickRegions(ed,sample,pages,bySheet);
            return;
        }
        var results=new string[pages.Length,3];

        for(int i=0;i<3;i++)
        {
            var field=TitleRules.Fields[i];
            for(int j=0;j<pages.Length;j++)results[j,i]=rules.Resolve(i,bySheet[pages[j]],null);
            if(!rules.UsesBox || Enumerable.Range(0,pages.Length).All(j=>results[j,i].Length>0))continue;
            var first=ed.GetPoint(new PromptPointOptions($"\n在同一张已勾选的样图内框选{field}文字，第一角点（回车跳过）："){AllowNone=true});
            if(first.Status==PromptStatus.None)continue;
            if(first.Status!=PromptStatus.OK)return;
            var second=WindowPreview.Pick(ed, "\n指定对角点：",first.Value);
            if(second.Status!=PromptStatus.OK)return;
            var a=first.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            var b=second.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            double left=Math.Min(a.X,b.X),right=Math.Max(a.X,b.X),bottom=Math.Min(a.Y,b.Y),top=Math.Max(a.Y,b.Y);
            bool Inside(PrintSheet s)=>left>=s.Left&&right<=s.Right&&bottom>=s.Bottom&&top<=s.Top;
            sample??=pages.Where(Inside).OrderBy(s=>s.Width*s.Height).FirstOrDefault();
            if(sample==null||!Inside(sample)){ed.WriteMessage("\n请在已勾选的同一图框内取样。");return;}
            var region=TitleRules.Region(sample,left,bottom,right,top);
            for(int j=0;j<pages.Length;j++)
            {
                if(results[j,i].Length!=0)continue;
                var page=pages[j];
                results[j,i]=rules.Resolve(i,bySheet[page],t=>region(page,t));
            }
        }
        for(int j=0;j<pages.Length;j++)
        {
            if(results[j,0].Length>0)pages[j].Number=results[j,0];
            if(results[j,1].Length>0)pages[j].Title=results[j,1];
            if(results[j,2].Length>0)pages[j].DrawingScale=results[j,2];
        }
    }
    private static void PickRegions(Editor ed,PrintSheet sample,PrintSheet[] pages,
        Dictionary<PrintSheet,TitleLabel[]> labels)
    {
        using var form=new FrameRegionForm(sample,pages.Length);
        var fields=new[]{"子项","图名","图号","图签图幅","图纸比例"};
        string Read(PrintSheet page,Func<PrintSheet,TitleLabel,bool> region)=>
            string.Join(" ",labels[page].Where(t=>region(page,t)).OrderByDescending(t=>t.Y)
                .ThenBy(t=>t.X).Select(t=>t.Text).Distinct());
        var memory=new PlotMemory(name:"regions");
        form.Restore(memory,sample,region=>Read(sample,region));
        while(true)
        {
            form.DialogResult=System.Windows.Forms.DialogResult.None;
            var answer=AcApp.ShowModalDialog(form);
            if(answer==System.Windows.Forms.DialogResult.OK)break;
            if(answer!=System.Windows.Forms.DialogResult.Retry)return;
            var p=ed.GetPoint($"\n框选样图的{fields[form.Field]}文字，指定第一角点：");
            if(p.Status!=PromptStatus.OK)continue;
            var q=WindowPreview.Pick(ed, "\n指定文字区域对角点：",p.Value);
            if(q.Status!=PromptStatus.OK)continue;
            var a=p.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            var b=q.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            double x1=Math.Min(a.X,b.X),x2=Math.Max(a.X,b.X),y1=Math.Min(a.Y,b.Y),y2=Math.Max(a.Y,b.Y);
            if(x1<sample.Left||x2>sample.Right||y1<sample.Bottom||y2>sample.Top||x1==x2||y1==y2)
            {ed.WriteMessage("\n请在高亮样框内框选文字。");continue;}
            var region=TitleRules.Region(sample,x1,y1,x2,y2);
            form.SetRegion(region,Read(sample,region),PlotMemory.Box(sample,x1,y1,x2,y2));
        }
        memory.StoreRegions(sample,form.Boxes);
        if(!memory.Save())ed.WriteMessage("\n本次图签位置未能保存。");
        foreach(var page in pages)
        {
            for(int i=0;i<fields.Length;i++)
            {
                var region=form.Regions[i];
                if(region==null)continue;
                var value=Read(page,region);
                if(value.Length==0)continue;
                switch(i)
                {
                    case 0:page.Subproject=value;break;
                    case 1:page.Title=value;break;
                    case 2:page.Number=value;break;
                    case 3:page.TitlePaper=value;break;
                    case 4:page.DrawingScale=value;break;
                }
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

    private static void CreateIndex(Document doc,BatchPlotForm form,PlotProgress progress)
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
        DrawingIndex.WriteExcel(data,pages,form.StartNumber);
        if(form.Mode!=3)Output(doc,form,progress:progress);
        using var tr=db.TransactionManager.StartTransaction();
        var model=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
        using var table=new Table{TableStyle=db.Tablestyle,Position=point};
        table.SetSize(pages.Length+2,DrawingIndex.Headings.Length);
        double h=size.Value;
        table.SetRowHeight(2.5*h);
        table.Cells[0,0].TextString="图纸目录";
        table.Cells[0,0].TextHeight=1.25*h;
        table.Cells[0,0].Alignment=CellAlignment.MiddleCenter;
        for(int j=0;j<DrawingIndex.Headings.Length;j++)table.Columns[j].Width=new[]{6,18,40,14,22}[j]*h;
        for(int i=0;i<=pages.Length;i++)
        {
            var cells=i==0?DrawingIndex.Headings:pages[i-1].IndexRow(form.StartNumber+i-1);
            for(int j=0;j<DrawingIndex.Headings.Length;j++)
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

    private static void Output(Document doc,BatchPlotForm form,PrintSheet? preview=null,PlotProgress? progress=null)
    {
        var pages=preview==null?form.Pages:new[]{preview};
        var files=preview!=null||form.Mode==2?new string[0]:form.Mode==1?
            new[]{Path.Combine(form.Folder,form.Prefix+".pdf")}:
            pages.Select((s,i)=>Path.Combine(form.Folder,form.FileFor(s,i))).ToArray();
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
        string[] parts=preview==null&&form.Mode==1?pages.Select(_=>Path.Combine(Path.GetTempPath(),"TYPC-"+Guid.NewGuid().ToString("N")+".pdf")).ToArray():new string[0];
        progress?.Start(AcApp.MainWindow.Handle,pages.Select((s,i)=>new[]{
            (form.StartNumber+i).ToString(),s.Number,s.Title,s.Paper,"等待打印"}).ToArray(),
            form.Mode,form.Mode==2&&!form.MakeIndex?"":form.Folder);
        int done=0;
        object? transparencyOverride=null;
        var options=form.Options;
        var trace=new PlotPageTrace{Step="切换前台打印"};
        try
        {
            AcApp.SetSystemVariable("BACKGROUNDPLOT",0);
            if(options!=null)
            {
                trace.Step="应用透明度选项";
                object previous=AcApp.GetSystemVariable("PLOTTRANSPARENCYOVERRIDE");
                if(Convert.ToInt32(previous)!=1){
                    AcApp.SetSystemVariable("PLOTTRANSPARENCYOVERRIDE",(short)1);
                    transparencyOverride=previous;
                }
            }
            for(int i=0;i<pages.Length;i++)
            {
                progress?.Begin(i);
                var s=pages[i];
                int position=preview==null?i:Array.IndexOf(form.Pages,s);
                trace=new PlotPageTrace{Sheet=s,Page=position<0?0:position+form.StartNumber,
                    Device=form.Device,Style=form.Style,Medium=form.PaperFor(s)};
                using var ps=new PlotSettings(true);
                ps.CopyFrom(layout);
                var v=PlotSettingsValidator.Current;
                // Bind to the device before resolving the canonical name. The copied layout
                // may refer to a different PC3 with a different media list.
                trace.Step="加载打印设备";
                v.SetPlotConfigurationName(ps,trace.Device,null);
                trace.Step="刷新设备纸张";
                v.RefreshLists(ps);
                trace.Medium=trace.MatchMedium(v.GetCanonicalMediaNameList(ps).Cast<string>());
                trace.Step="设置打印纸张";
                try {v.SetCanonicalMediaName(ps,trace.Medium);}
                catch(Autodesk.AutoCAD.Runtime.Exception ex) when(ex.ErrorStatus==ErrorStatus.InvalidInput)
                {
                    trace.Step="重新绑定设备和纸张";
                    v.SetPlotConfigurationName(ps,trace.Device,trace.Medium);
                    v.RefreshLists(ps);
                }
                trace.Step="设置纸张单位";
                if(ps.PlotPaperUnits!=PlotPaperUnit.Millimeters)
                    v.SetPlotPaperUnits(ps,PlotPaperUnit.Millimeters);
                trace.Step="设置纸张方向";
                if(ps.PlotRotation!=PlotRotation.Degrees000)v.SetPlotRotation(ps,PlotRotation.Degrees000);
                var paper=ps.PlotPaperSize;
                if(!(paper.X>0&&paper.Y>0))throw new InvalidOperationException("设备返回的纸张尺寸无效");
                if((paper.X>paper.Y)!=(s.Width>s.Height))v.SetPlotRotation(ps,PlotRotation.Degrees090);
                trace.Step="转换图框坐标";
                var ext=new Extents3d(new Point3d(s.Left,s.Bottom,0),new Point3d(s.Right,s.Top,0));
                ext.TransformBy(dcs);
                trace.SetWindow(ext.MinPoint.X,ext.MinPoint.Y,ext.MaxPoint.X,ext.MaxPoint.Y,
                    ()=>v.SetPlotType(ps,Autodesk.AutoCAD.DatabaseServices.PlotType.Window),
                    ()=>v.SetPlotWindowArea(ps,new Extents2d(ext.MinPoint.X,ext.MinPoint.Y,ext.MaxPoint.X,ext.MaxPoint.Y)),
                    ex=>ex is Autodesk.AutoCAD.Runtime.Exception cad&&cad.ErrorStatus==ErrorStatus.InvalidInput);
                trace.Step="设置布满图纸";
                v.SetUseStandardScale(ps,true);v.SetStdScaleType(ps,StdScaleType.ScaleToFit);
                trace.Step="设置居中打印";
                v.SetPlotCentered(ps,true);
                trace.Step="应用打印样式";
                if(options?.WithStyles==false)trace.Style="不使用样式表";
                else if(trace.Style.Length>0){v.SetCurrentStyleSheet(ps,trace.Style);ps.PlotPlotStyles=true;}
                if(options!=null){
                    trace.Step="应用线宽和透明度";
                    ps.PlotPlotStyles=options.WithStyles;
                    ps.PrintLineweights=options.PrintWeights;
                    ps.PlotTransparency=options.Transparency;
                }
                trace.Step="校验打印设置";
                using var info=new PlotInfo{Layout=layout.ObjectId,OverrideSettings=ps};
                using var validator=new PlotInfoValidator{MediaMatchingPolicy=MatchingPolicy.MatchEnabled};
                validator.Validate(info);
                if(preview!=null){Publish(info,doc.Name,null,trace,true);return;}
                string? path=form.Mode==2?null:form.Mode==1?parts[i]:files[i];
                doc.Editor.WriteMessage($"\n正在输出第 {i+1} 张，共 {pages.Length} 张，图幅 {s.Paper}。");
                if(path!=null && form.NeedsResize(s))
                {
                    string render=Path.Combine(Path.GetTempPath(),"TYPC-"+Guid.NewGuid().ToString("N")+".pdf");
                    try
                    {
                        Publish(info,doc.Name,render,trace);
                        trace.Step="调整 PDF 图幅";
                        var format=s.Format!;
                        bool horizontal=s.Width>=s.Height;
                        PdfBatch.FitSheet(render,path,horizontal?format.Long:format.Short,horizontal?format.Short:format.Long);
                    }
                    finally {if(File.Exists(render))File.Delete(render);}
                }
                else Publish(info,doc.Name,path,trace);
                if(form.Mode!=1)done++;
                progress?.Done(i);
            }
            if(form.Mode==1)
            {
                trace=new PlotPageTrace{Step="合并 PDF"};
                PdfBatch.Merge(parts,files[0],count=>progress?.Merge(count));
                done=pages.Length;
            }
            progress?.Printed();
        }
        catch(System.Exception ex) when(!(ex is OperationCanceledException))
        {
            throw new InvalidOperationException(trace.Describe(ex),ex);
        }
        finally
        {
            try{
                if(transparencyOverride!=null)AcApp.SetSystemVariable("PLOTTRANSPARENCYOVERRIDE",transparencyOverride);
            }
            finally{AcApp.SetSystemVariable("BACKGROUNDPLOT",old);}
            foreach(string part in parts)
            {
                try {File.Delete(part);}
                catch(IOException){doc.Editor.WriteMessage("\n临时页未清除："+part);}
                catch(UnauthorizedAccessException){doc.Editor.WriteMessage("\n临时页未清除："+part);}
            }
            if(preview==null)doc.Editor.WriteMessage($"\n已提交 {done}/{pages.Length} 张。");
        }
    }

    private static void Publish(PlotInfo info,string name,string? path,PlotPageTrace trace,bool preview=false)
    {
        string? tmp=path==null?null:Path.Combine(Path.GetDirectoryName(path)!,"TYPC-"+Guid.NewGuid().ToString("N")+".pdf");
        try
        {
            trace.Step=preview?"创建预览引擎":"创建打印引擎";
            using(var engine=preview?PlotFactory.CreatePreviewEngine(0):PlotFactory.CreatePublishEngine())
            {
                trace.Step="启动打印任务";
                engine.BeginPlot(null,null);
                try
                {
                    trace.Step="启动打印文档";
                    engine.BeginDocument(info,name,null,1,tmp!=null,tmp);
                    try
                    {
                        trace.Step="启动页面";
                        using var page=new PlotPageInfo();
                        engine.BeginPage(page,info,true,null);
                        try
                        {
                            trace.Step="生成页面图形";
                            engine.BeginGenerateGraphics(null);
                            trace.Step="渲染页面";
                            engine.EndGenerateGraphics(null);
                            trace.Step="结束页面";
                        }
                        finally {engine.EndPage(null);}
                        trace.Step="结束打印文档";
                    }
                    finally {engine.EndDocument(null);}
                    trace.Step="结束打印任务";
                }
                finally
                {
                    if(preview){using var end=new PreviewEndPlotInfo();engine.EndPlot(end);}
                    else engine.EndPlot(null);
                }
            }
            if(tmp!=null)
            {
                trace.Step="保存 PDF 单页";
                if(!File.Exists(tmp)||new FileInfo(tmp).Length==0)throw new IOException("PDF 未生成。");
                File.Move(tmp,path!);
            }
        }
        finally {if(tmp!=null&&File.Exists(tmp))File.Delete(tmp);}
    }
}
