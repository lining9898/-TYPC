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
    public void ReviewCloud()
    {
        var doc=App.DocumentManager.MdiActiveDocument;
        if(doc==null)return;
        try{CloudReview.Run(doc.Database,doc.Editor);}
        catch(System.Exception e){doc.Editor.WriteMessage("\n云线批注未完成："+e.Message);}
    }
}

internal static class CloudReview
{
    const string LayerName="TYPC-校审-云线批注",Prefix="TYPC_CLOUD_";
    internal static void Run(Database db,Editor ed)
    {
        var prefs=new PlotMemory(name:"reviewCloud");
        using var view=ed.GetCurrentView();
        double scale=db.Dimscale>1?db.Dimscale:1;
        double height=db.Dimtxt>0?db.Dimtxt*scale:3.5*scale;
        if(scale==1&&db.TileMode&&view.Height>height*200)height=Math.Max(1,Math.Round(view.Height/65));
        double Read(string name,double fallback)=>double.TryParse(prefs.Get(name),System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,out double v)&&v>0&&v<1e10?v:fallback;
        string suffix=db.TileMode?".model":".paper";
        height=Read("height"+suffix,height);
        double chord=Read("chord"+suffix,2*height);
        string last="";
        for(;;){
            var prompt=new PromptPointOptions("\n云线批注：指定矩形第一角点或 [多边形(P)/设置(S)/编辑(E)/删除(D)/清单(L)] <结束>："){
                AllowNone=true,AppendKeywordsToMessage=false};
            foreach(string k in new[]{"P","S","E","D","L"})prompt.Keywords.Add(k);
            var first=ed.GetPoint(prompt);
            if(first.Status==PromptStatus.Keyword){
                switch(first.StringResult){
                    case "S":
                        var h=ed.GetDouble(new PromptDoubleOptions("\n批注字高（图形单位）："){DefaultValue=height,UseDefaultValue=true,AllowNegative=false,AllowZero=false});
                        if(h.Status!=PromptStatus.OK)continue;
                        var c=ed.GetDouble(new PromptDoubleOptions("\n云弧目标弦长（图形单位）："){DefaultValue=chord,UseDefaultValue=true,AllowNegative=false,AllowZero=false});
                        if(c.Status!=PromptStatus.OK)continue;
                        height=h.Value;chord=c.Value;
                        prefs.Set("height"+suffix,height);prefs.Set("chord"+suffix,chord);
                        if(!prefs.Save())ed.WriteMessage("\n设置仅本次有效。");
                        continue;
                    case "E":case "D":Change(db,ed,first.StringResult=="D");return;
                    case "L":Locate(db,ed);return;
                }
            }else if(first.Status!=PromptStatus.OK)return;
            var points=new List<Point2d>();
            double z;
            if(first.Status==PromptStatus.Keyword){
                first=ed.GetPoint("\n多边形起点：");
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
            using var cloud=Outline(points,chord,z);
            if(cloud==null){ed.WriteMessage("\n范围无效，请圈选有面积且不交叉的区域。");continue;}
            using var overlay=new Preview(cloud,ed.CurrentUserCoordinateSystem);
            var anchor=cloud.GetClosestPointTo(new Point3d(points.Max(p=>p.X),points.Max(p=>p.Y),z),false);
            var pos=ed.GetPoint(new PromptPointOptions("\n点选批注文字位置 <回车仅画云线>："){AllowNone=true,UseBasePoint=true,BasePoint=anchor});
            Point3d? label=null;
            string text="";
            if(pos.Status==PromptStatus.OK){
                label=new Point3d(pos.Value.X,pos.Value.Y,z);
                var result=CloudDialogs.Note("",last);
                if(result==null)return;
                text=last=result;
            }else if(pos.Status!=PromptStatus.None)return;
            overlay.Clear();
            Add(db,cloud,ed.CurrentUserCoordinateSystem,label,height,text);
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
            shape.TransformBy(ucs);shape.ColorIndex=1;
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

    // Counterclockwise outlines put positive bulges on the outside, even for reverse picks.
    internal static Polyline? Outline(List<Point2d> pts,double chord,double z)
    {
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
        var cloud=new Polyline();
        for(int i=0;i<n;i++){
            var a=pts[i];var delta=pts[(i+1)%n]-a;
            int count=(int)Math.Min(1024,Math.Max(2,Math.Round(delta.Length/chord)));
            for(int j=0;j<count;j++)cloud.AddVertexAt(cloud.NumberOfVertices,a+delta*(j/(double)count),0.52,0,0);
        }
        cloud.Closed=true;cloud.Elevation=z;
        return cloud;
    }
    static ObjectId Layer(Database db,Transaction tr)
    {
        var layers=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
        if(layers.Has(LayerName)){
            var existing=(LayerTableRecord)tr.GetObject(layers[LayerName],OpenMode.ForRead);
            if(existing.IsLocked||existing.IsFrozen||existing.IsOff)
                throw new InvalidOperationException("请先打开、解冻并解锁 "+LayerName);
            return existing.ObjectId;
        }
        layers.UpgradeOpen();
        using var layer=new LayerTableRecord{Name=LayerName,IsPlottable=false,
            Color=Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci,1)};
        layers.Add(layer);tr.AddNewlyCreatedDBObject(layer,true);
        return layer.ObjectId;
    }
    static string Format(string text)=>text.Replace("\\","\\\\").Replace("{","\\{").Replace("}","\\}")
        .Replace("\r","").Replace("\n","\\P");
    internal static ObjectId Add(Database db,Polyline cloud,Matrix3d ucs,Point3d? label,double height,string text)
    {
        using var tr=db.TransactionManager.StartTransaction();
        var layer=Layer(db,tr);
        var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
        var dict=(DBDictionary)tr.GetObject(db.GroupDictionaryId,OpenMode.ForWrite);
        using var group=new Group("TYPC 云线批注",true);
        dict.SetAt(Prefix+Guid.NewGuid().ToString("N"),group);tr.AddNewlyCreatedDBObject(group,true);
        void Put(Entity e){
            e.LayerId=layer;e.ColorIndex=256;e.TransformBy(ucs);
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
            note.SetDatabaseDefaults(db);note.TextHeight=height;
            note.Attachment=sign>0?AttachmentPoint.MiddleLeft:AttachmentPoint.MiddleRight;
            note.Contents=Format(text);note.Location=shoulder+Vector3d.XAxis*(sign*height*.35);
            Put(note);
        }
        tr.Commit();return cloud.ObjectId;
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
