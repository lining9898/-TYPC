using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Graphics=Autodesk.AutoCAD.GraphicsInterface;
using App=Autodesk.AutoCAD.ApplicationServices.Application;
using Forms=System.Windows.Forms;

namespace CadDrawingNumber;

public sealed partial class BeamSectionCommands
{
    [CommandMethod("TYPZ",CommandFlags.Modal)]
    public void ReviewCloud()=>RunCloud(false);

    [CommandMethod("TYPZS",CommandFlags.Modal)]
    public void ReviewCloudSettings()=>RunCloud(true);

    static void RunCloud(bool settingsOnly)
    {
        var doc=App.DocumentManager.MdiActiveDocument;
        if(doc==null)return;
        try{CloudReview.Run(doc.Database,doc.Editor,settingsOnly);}
        catch(System.Exception e){doc.Editor.WriteMessage("\n云线批注未完成："+e.Message);}
    }
}

internal static class CloudReview
{
    const string Prefix="TYPC_CLOUD_";
    const double Bulge=.52;
    internal const double ChordFactor=4*Bulge/(1+Bulge*Bulge);
    internal static void Run(Database db,Editor ed,bool settingsOnly)
    {
        var prefs=new PlotMemory(name:"reviewCloud");
        using var view=ed.GetCurrentView();
        double scale=db.Dimscale>1?db.Dimscale:1;
        double height=db.Dimtxt>0?db.Dimtxt*scale:3*scale;
        if(scale==1&&db.TileMode&&view.Height>height*200)height=Math.Max(1,Math.Round(view.Height/65));
        string suffix=db.TileMode?".model":".paper";
        var options=CloudOptions.Read(prefs,suffix,height);
        void Settings()
        {
            if(options.Edit(db)&&!options.Save(prefs,suffix))ed.WriteMessage("\n无法保存批注设置。");
        }
        if(settingsOnly){Settings();return;}
        string last="";
        for(;;){
            var firstHint=options.Shape==3?"点选多边形起点":"指定"+CloudOptions.Shapes[options.Shape]+"外框第一角点";
            var prompt=new PromptPointOptions("\n云线批注："+firstHint+"或 [多边形(P)/设置(S)/编辑(E)/删除(D)/清单(L)] <结束>："){
                AllowNone=true,AppendKeywordsToMessage=false};
            foreach(string k in new[]{"P","S","E","D","L"})prompt.Keywords.Add(k);
            var first=ed.GetPoint(prompt);
            if(first.Status==PromptStatus.Keyword){
                switch(first.StringResult){
                    case "S":
                        Settings();
                        continue;
                    case "E":case "D":Change(db,ed,first.StringResult=="D");return;
                    case "L":Locate(db,ed);return;
                }
            }else if(first.Status!=PromptStatus.OK)return;
            bool promptPolygon=first.Status==PromptStatus.Keyword||options.Shape==3;
            var points=new List<Point2d>();
            double z;
            if(promptPolygon){
                if(first.Status==PromptStatus.Keyword)first=ed.GetPoint("\n多边形起点：");
                if(first.Status!=PromptStatus.OK)return;
                z=first.Value.Z;
                var prev=first.Value;
                points.Add(new Point2d(prev.X,prev.Y));
                while(true){
                    var next=ed.GetPoint(new PromptPointOptions("\n下一顶点，回车闭合："){BasePoint=prev,UseBasePoint=true,AllowNone=true});
                    if(next.Status==PromptStatus.None)break;
                    if(next.Status!=PromptStatus.OK)return;
                    var pt=new Point2d(next.Value.X,next.Value.Y);
                    if(pt.GetDistanceTo(points[0])<1e-7)break;
                    if(pt.GetDistanceTo(points.Last())<1e-7)continue;
                    points.Add(pt);prev=next.Value;
                }
            }else{
                var corner=ed.GetCorner(new PromptCornerOptions("\n指定云线对角点：",first.Value));
                if(corner.Status!=PromptStatus.OK)return;
                var a=first.Value;var b=corner.Value;z=a.Z;
                points.AddRange(new[]{new Point2d(a.X,a.Y),new Point2d(b.X,a.Y),new Point2d(b.X,b.Y),new Point2d(a.X,b.Y)});
            }
            using var cloud=BuildOutline(points,options,z,!promptPolygon);
            if(cloud==null){ed.WriteMessage("\n范围无效，请圈选有面积且不交叉的区域。");continue;}
            using var overlay=new Preview(cloud,ed.CurrentUserCoordinateSystem);
            Point3d? label=null;
            string text="";
            if(options.HasLabel){
                var anchor=cloud.GetClosestPointTo(new Point3d(points.Max(p=>p.X),points.Max(p=>p.Y),z),false);
                var pos=ed.GetPoint(new PromptPointOptions("\n点选批注文字位置 <回车仅画云线>："){AllowNone=true,UseBasePoint=true,BasePoint=anchor});
                if(pos.Status==PromptStatus.OK){
                    label=new Point3d(pos.Value.X,pos.Value.Y,z);
                    if(options.Body){
                        var result=CloudDialogs.Note("",last);
                        if(result==null)return;
                        last=result;
                    }
                    text=options.Caption(last,DateTime.Now);
                }else if(pos.Status!=PromptStatus.None)return;
            }
            overlay.Clear();
            Add(db,cloud,ed.CurrentUserCoordinateSystem,label,options,text);
            ed.WriteMessage("\n已添加云线批注。继续圈选或回车结束。");
        }
    }

    sealed class Preview:IDisposable
    {
        readonly IntegerCollection viewports=new IntegerCollection();
        readonly Polyline shape;
        bool visible;
        internal Preview(Polyline cloud,Matrix3d ucs)
        {
            shape=(Polyline)cloud.Clone();
            shape.TransformBy(ucs);
            using var host=System.Diagnostics.Process.GetCurrentProcess();
            if(!Environment.UserInteractive||!host.ProcessName.Equals("acad",StringComparison.OrdinalIgnoreCase))return;
            try{
                visible=Graphics.TransientManager.CurrentTransientManager.AddTransient(shape,
                    Graphics.TransientDrawingMode.DirectTopmost,128,viewports);
            }catch(Autodesk.AutoCAD.Runtime.Exception){visible=false;}
        }
        internal void Clear()
        {
            if(!visible)return;
            visible=false;
            Graphics.TransientManager.CurrentTransientManager.EraseTransient(shape,viewports);
        }
        public void Dispose(){try{Clear();}finally{shape.Dispose();}}
    }

    internal static Polyline? BuildOutline(List<Point2d> pts,CloudOptions options,double z,bool box)
    {
        var random=new Random();
        double chord=options.Radius*ChordFactor;
        double Offset()=>options.Jitter*.003*(2*random.NextDouble()-1);
        var vertices=new List<Point2d>();
        Polyline Create(){
            var result=new Polyline(vertices.Count);
            foreach(var vertex in vertices)
                result.AddVertexAt(result.NumberOfVertices,vertex,Bulge,options.Width,options.Width);
            result.Closed=true;result.Elevation=z;result.ColorIndex=options.Stroke;
            return result;
        }
        if(box&&options.Shape!=0){
            var a=pts[0];var b=pts[2];
            double x=(a.X+b.X)/2,y=(a.Y+b.Y)/2,rx=Math.Abs(b.X-a.X)/2,ry=Math.Abs(b.Y-a.Y)/2;
            if(Math.Min(rx,ry)<1e-7)return null;
            if(options.Shape==1)pts=new List<Point2d>{new Point2d(x+rx,y),new Point2d(x,y+ry),new Point2d(x-rx,y),new Point2d(x,y-ry)};
            else{
                // Sample by distance along the ellipse so the ends do not bunch up.
                Point2d At(double t)=>new Point2d(x+rx*Math.Cos(t),y+ry*Math.Sin(t));
                const int samples=1024;
                double angle=2*Math.PI/samples;
                var distances=new double[samples+1];
                for(int i=1;i<=samples;i++)distances[i]=distances[i-1]+At(i*angle).GetDistanceTo(At((i-1)*angle));
                double length=distances[samples];
                int count=4*(int)Math.Min(1024,Math.Max(3,Math.Round(length/chord/4)));
                int index=1;
                for(int i=0;i<count;i++){
                    double d=(i+(i%(count/4)==0?0:Offset()))*length/count;
                    while(index<samples&&distances[index]<d)index++;
                    double f=(d-distances[index-1])/(distances[index]-distances[index-1]);
                    vertices.Add(At((index-1+f)*angle));
                }
                return Create();
            }
        }
        // Positive bulges point outward when the outline is counterclockwise.
        int n=pts.Count;
        if(n<3||chord<=0)return null;
        double area=0;
        double Side(Point2d a,Point2d b,Point2d p)=>(b.X-a.X)*(p.Y-a.Y)-(b.Y-a.Y)*(p.X-a.X);
        for(int i=0;i<n;i++){
            var a=pts[i];var b=pts[(i+1)%n];
            if(a.GetDistanceTo(b)<1e-7)return null;
            area+=Side(pts[0],a,b);
            for(int j=i+2;j<n;j++){
                if(i==0&&j==n-1)continue;
                var c=pts[j];var d=pts[(j+1)%n];
                if(Math.Max(a.X,b.X)<Math.Min(c.X,d.X)||Math.Max(c.X,d.X)<Math.Min(a.X,b.X)||
                   Math.Max(a.Y,b.Y)<Math.Min(c.Y,d.Y)||Math.Max(c.Y,d.Y)<Math.Min(a.Y,b.Y))continue;
                if(Side(a,b,c)*Side(a,b,d)<=0&&Side(c,d,a)*Side(c,d,b)<=0)return null;
            }
        }
        if(Math.Abs(area)<1e-12)return null;
        if(area<0)pts.Reverse();
        for(int i=0;i<n;i++){
            var a=pts[i];var delta=pts[(i+1)%n]-a;
            int count=(int)Math.Min(1024,Math.Max(2,Math.Round(delta.Length/chord)));
            for(int j=0;j<count;j++)vertices.Add(a+delta*((j+(j==0?0:Offset()))/count));
        }
        return Create();
    }
    static ObjectId Layer(Database db,Transaction tr,CloudOptions options)
    {
        var layers=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
        string name=options.Layer;
        for(int i=0;layers.Has(name);i++){
            var existing=(LayerTableRecord)tr.GetObject(layers[name],OpenMode.ForRead);
            if(existing.IsPlottable==options.Print){
                if(existing.IsLocked||existing.IsFrozen||existing.IsOff)
                    throw new InvalidOperationException("请先打开、解冻并解锁 "+name);
                return existing.ObjectId;
            }
            if(i>0)throw new InvalidOperationException("图层打印属性冲突，请在设置中换一个图层名。");
            name=CloudOptions.Variant(name,options.Print);
        }
        layers.UpgradeOpen();
        using var layer=new LayerTableRecord{Name=name,IsPlottable=options.Print,
            Color=Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci,options.Stroke)};
        layers.Add(layer);tr.AddNewlyCreatedDBObject(layer,true);
        return layer.ObjectId;
    }
    static string Format(string text)=>text.Replace("\\","\\\\").Replace("{","\\{").Replace("}","\\}")
        .Replace("\r","").Replace("\n","\\P");
    internal static ObjectId Add(Database db,Polyline cloud,Matrix3d ucs,Point3d? label,CloudOptions options,string text)
    {
        using var tr=db.TransactionManager.StartTransaction();
        var layer=Layer(db,tr,options);
        double height=options.Height;
        var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
        var dict=(DBDictionary)tr.GetObject(db.GroupDictionaryId,OpenMode.ForWrite);
        using var group=new Group("TYPC 云线批注",true);
        dict.SetAt(Prefix+(label.HasValue&&options.Frame?"R_":"")+Guid.NewGuid().ToString("N"),group);tr.AddNewlyCreatedDBObject(group,true);
        void Put(Entity e){
            e.LayerId=layer;e.ColorIndex=e is MText?options.Text:e==cloud?options.Stroke:options.Leader;e.TransformBy(ucs);
            space.AppendEntity(e);tr.AddNewlyCreatedDBObject(e,true);group.Append(e.ObjectId);
        }
        Point3d tip=label.HasValue?cloud.GetClosestPointTo(label.Value,false):Point3d.Origin;
        Put(cloud);
        if(label.HasValue){
            var at=label.Value;
            double sign=at.X>=tip.X?1:-1;
            double length=at.DistanceTo(tip);
            if(length<1e-6)throw new InvalidOperationException("请将文字位置选在云线外。");
            var shoulder=at+Vector3d.XAxis*(sign*height*1.4);
            using var arrow=new Polyline();
            var neck=tip+(at-tip).GetNormal()*Math.Min(length*.55,height*.95);
            void Vertex(Point3d p,double endWidth=0)=>arrow.AddVertexAt(arrow.NumberOfVertices,new Point2d(p.X,p.Y),0,0,endWidth);
            Vertex(tip,Math.Min(height*.32,length*.2));Vertex(neck);Vertex(at);Vertex(shoulder);
            arrow.Elevation=at.Z;Put(arrow);
            using var note=new MText();
            note.SetDatabaseDefaults(db);
            var styles=(TextStyleTable)tr.GetObject(db.TextStyleTableId,OpenMode.ForRead);
            if(options.Style!=""&&styles.Has(options.Style))note.TextStyleId=styles[options.Style];
            note.TextHeight=height;
            note.ShowBorders=false;
            note.Attachment=sign>0?AttachmentPoint.MiddleLeft:AttachmentPoint.MiddleRight;
            note.Contents=Format(text);note.Location=shoulder+Vector3d.XAxis*(sign*height*.35);
            Put(note);
            if(options.Frame){
                using var frame=new Polyline(8);
                FitFrame(note,frame);
                frame.LayerId=layer;frame.ColorIndex=options.Text;
                space.AppendEntity(frame);tr.AddNewlyCreatedDBObject(frame,true);group.Append(frame.ObjectId);
            }
        }
        tr.Commit();return cloud.ObjectId;
    }


    // The middle of the near vertical edge stays on the leader landing.
    static void FitFrame(MText note,Polyline frame)
    {
        var normal=note.Normal;
        var plane=Matrix3d.WorldToPlane(normal);
        var origin=note.Location.TransformBy(plane);
        var x=note.Direction.GetNormal().TransformBy(plane);
        double h=note.TextHeight,pad=.35*h;
        double wide=note.ActualWidth+2*pad,half=note.ActualHeight/2+pad;
        double left=note.Attachment==AttachmentPoint.MiddleRight?pad-wide:-pad;
        double right=left+wide;
        double radius=Math.Min(.45*h,Math.Min(half*.8,wide*.4));
        double arc=Math.Tan(Math.PI/8);
        frame.Normal=normal;frame.Elevation=origin.Z;
        int i=0;
        void Vertex(double u,double v,double bulge=0){
            var p=new Point2d(origin.X+x.X*u-x.Y*v,origin.Y+x.Y*u+x.X*v);
            if(i==frame.NumberOfVertices)frame.AddVertexAt(i,p,bulge,0,0);
            else{frame.SetPointAt(i,p);frame.SetBulgeAt(i,bulge);}
            i++;
        }
        Vertex(left+radius,-half);Vertex(right-radius,-half,arc);
        Vertex(right,-half+radius);Vertex(right,half-radius,arc);
        Vertex(right-radius,half);Vertex(left+radius,half,arc);
        Vertex(left,half-radius);Vertex(left,-half+radius,arc);
        frame.Closed=true;
    }

    internal static void RefreshFrame(Transaction tr,MText note)
    {
        foreach(ObjectId id in note.GetPersistentReactorIds()){
            if(id.IsErased||!(tr.GetObject(id,OpenMode.ForRead) is Group g)||
                !g.Name.StartsWith(Prefix+"R_",StringComparison.Ordinal))continue;
            var members=g.GetAllEntityIds();
            if(members.Length!=4||members[2]!=note.ObjectId||members[3].IsErased)continue;
            if(tr.GetObject(members[3],OpenMode.ForRead) is Polyline frame&&frame.NumberOfVertices==8&&frame.Closed){
                if(!frame.IsWriteEnabled)frame.UpgradeOpen();
                FitFrame(note,frame);
            }
        }
    }

    static Entity[] Members(Transaction tr,Group g,ObjectId space)=>g.GetAllEntityIds()
        .Where(id=>!id.IsErased).Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Entity>()
        .Where(e=>e.OwnerId==space).ToArray();

    internal static void Change(Database db,Editor ed,bool remove)
    {
        var pick=ed.GetEntity(remove?"\n选择要整组删除的批注：":"\n选择要编辑的批注：");
        if(pick.Status!=PromptStatus.OK)return;
        using var tr=db.TransactionManager.StartTransaction();
        var obj=tr.GetObject(pick.ObjectId,OpenMode.ForRead);
        var group=obj.GetPersistentReactorIds().Cast<ObjectId>().Where(id=>!id.IsErased)
            .Select(id=>tr.GetObject(id,OpenMode.ForRead)).OfType<Group>()
            .FirstOrDefault(g=>g.Name.StartsWith(Prefix,StringComparison.Ordinal));
        if(group==null){ed.WriteMessage("\n请选择 TYPC 创建的云线批注。");return;}
        var members=Members(tr,group,db.CurrentSpaceId);
        if(remove){
            if(Forms.MessageBox.Show("删除所选批注组内全部 "+members.Length+" 个图元？","云线批注",Forms.MessageBoxButtons.YesNo,
                Forms.MessageBoxIcon.Question,Forms.MessageBoxDefaultButton.Button2)!=Forms.DialogResult.Yes)return;
            group.UpgradeOpen();group.Erase();
            foreach(var e in members){e.UpgradeOpen();e.Erase();}
        }else{
            var note=members.OfType<MText>().FirstOrDefault();
            if(note==null){ed.WriteMessage("\n这条云线没有文字。");return;}
            var result=CloudDialogs.Note(note.Text,"");
            if(result==null)return;
            note.UpgradeOpen();note.Contents=Format(result);
            RefreshFrame(tr,note);
        }
        tr.Commit();
    }

    static void Locate(Database db,Editor ed)
    {
        var rows=new List<(string Title,Extents3d Bounds,ObjectId[] Ids)>();
        using(var tr=db.TransactionManager.StartTransaction()){
            var dict=(DBDictionary)tr.GetObject(db.GroupDictionaryId,OpenMode.ForRead);
            foreach(DBDictionaryEntry pair in dict){
                if(!pair.Key.StartsWith(Prefix,StringComparison.Ordinal))continue;
                var group=(Group)tr.GetObject(pair.Value,OpenMode.ForRead);
                var items=Members(tr,group,db.CurrentSpaceId);
                if(items.Length==0)continue;
                var box=items[0].GeometricExtents;
                foreach(var item in items.Skip(1))box.AddExtents(item.GeometricExtents);
                string title=items.OfType<MText>().FirstOrDefault()?.Text??"（仅云线）";
                rows.Add(("#"+group.Handle+"    "+title.Replace("\r","").Replace("\n","  "),box,items.Select(i=>i.ObjectId).ToArray()));
            }
        }
        if(rows.Count==0){ed.WriteMessage("\n当前空间没有云线批注。");return;}
        int index=CloudDialogs.List(rows.Select(r=>r.Title).ToArray());
        if(index<0)return;
        var row=rows[index];
        using var view=ed.GetCurrentView();
        var transform=Matrix3d.Rotation(-view.ViewTwist,view.ViewDirection,view.Target)*
            Matrix3d.Displacement(view.Target-Point3d.Origin)*Matrix3d.PlaneToWorld(view.ViewDirection);
        var bounds=row.Bounds;bounds.TransformBy(transform.Inverse());
        var mid=bounds.MinPoint+(bounds.MaxPoint-bounds.MinPoint)*.5;
        var span=bounds.MaxPoint-bounds.MinPoint;
        double ratio=view.Width/view.Height;
        view.CenterPoint=new Point2d(mid.X,mid.Y);view.Height=1.5*Math.Max(span.Y,span.X/ratio);view.Width=view.Height*ratio;
        ed.SetCurrentView(view);ed.SetImpliedSelection(row.Ids);
    }
}

internal static class CloudDialogs
{
    static Forms.Form Panel(string title,int h)=>new Forms.Form{
        Text="TYPC  ·  "+title,Font=new System.Drawing.Font("Microsoft YaHei UI",9.5f),
        ClientSize=new System.Drawing.Size(480,h),StartPosition=Forms.FormStartPosition.CenterParent,
        BackColor=System.Drawing.Color.White,FormBorderStyle=Forms.FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false};
    static Forms.Button Button(Forms.Form panel,string text,int x,int width,Forms.DialogResult result)
    {
        var b=new Forms.Button{Text=text,DialogResult=result};
        b.SetBounds(x,panel.ClientSize.Height-49,width,32);panel.Controls.Add(b);return b;
    }
    internal static string? Note(string initial,string last)
    {
        using var panel=Panel("云线批注",248);
        var caption=new Forms.Label{Text="校审意见    ·    回车换行，Ctrl + 回车确认",AutoSize=true,Left=16,Top=15};
        var box=new Forms.TextBox{Multiline=true,AcceptsReturn=true,MaxLength=2000,ScrollBars=Forms.ScrollBars.Vertical,Text=initial};
        box.SetBounds(16,45,448,136);
        panel.Controls.Add(box);panel.Controls.Add(caption);
        var reuse=Button(panel,"沿用上一条",16,112,Forms.DialogResult.None);
        reuse.Enabled=last!="";
        reuse.Click+=(s,e)=>{box.Text=last;box.Focus();box.SelectAll();};
        var ok=Button(panel,"确定",270,94,Forms.DialogResult.OK);
        panel.CancelButton=Button(panel,"取消",374,90,Forms.DialogResult.Cancel);
        ok.Enabled=box.Text.Trim()!="";
        box.TextChanged+=(s,e)=>ok.Enabled=box.Text.Trim()!="";
        box.KeyDown+=(s,e)=>{if(e.Control&&e.KeyCode==Forms.Keys.Enter){e.SuppressKeyPress=true;ok.PerformClick();}};
        return App.ShowModalDialog(panel)==Forms.DialogResult.OK?box.Text.Trim():null;
    }
    internal static int List(string[] rows)
    {
        using var panel=Panel($"当前空间批注（{rows.Length}）",372);
        var search=new Forms.TextBox();
        var label=new Forms.Label{Left=16,Top=19,Text="查找",AutoSize=true};
        var list=new Forms.ListBox{HorizontalScrollbar=true,IntegralHeight=false};
        search.SetBounds(64,15,400,28);list.SetBounds(16,55,448,250);
        panel.Controls.AddRange(new Forms.Control[]{label,search,list});
        var ok=Button(panel,"定位",270,94,Forms.DialogResult.OK);
        panel.AcceptButton=ok;panel.CancelButton=Button(panel,"取消",374,90,Forms.DialogResult.Cancel);
        void Filter(){
            list.Items.Clear();
            list.Items.AddRange(rows.Where(r=>r.IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToArray());
            ok.Enabled=list.Items.Count>0;if(ok.Enabled)list.SelectedIndex=0;
        }
        search.TextChanged+=(s,e)=>Filter();Filter();
        list.DoubleClick+=(s,e)=>ok.PerformClick();
        return App.ShowModalDialog(panel)==Forms.DialogResult.OK?Array.IndexOf(rows,list.SelectedItem as string):-1;
    }
}
