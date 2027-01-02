using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using App=Autodesk.AutoCAD.ApplicationServices.Core.Application;
using System.Windows.Forms;
using System.IO;

namespace CadDrawingNumber;
public sealed class StairCommands
{
    [CommandMethod("YZLTPL",CommandFlags.Modal)]
    public void Batch(){
        try{StairBatch.Run();}
        catch(System.Exception ex){App.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\n批量出图未完成："+ex.Message);}
    }
    [CommandMethod("YZLT",CommandFlags.Modal)]
    public void Run(){
        var doc=App.DocumentManager.MdiActiveDocument;
        var ed=doc.Editor;
        var s=StairSpec.NewFlight();
        var selected=ObjectId.Null;
        try{
            while(true){
                bool linked;
                using(var read=doc.Database.TransactionManager.StartOpenCloseTransaction())
                    linked=!StairDetails.Linked(read,selected).IsNull;
                using var f=new StairForm(s,!selected.IsNull,linked);
                var result=Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(f);
                s=f.Spec;
                if(result==DialogResult.Yes){
                    var pick=ed.GetEntity("\n选择已布置的 TYPC 梯段块：");
                    if(pick.Status==PromptStatus.OK){
                        using var read=doc.Database.TransactionManager.StartOpenCloseTransaction();
                        try{
                            s=StairPlacement.Read(read,pick.ObjectId);
                            selected=pick.ObjectId;
                        }catch(System.Exception e){App.ShowAlertDialog(e.Message);}
                    }
                    continue;
                }
                if(result==DialogResult.Abort){
                    Batch();
                    continue;
                }
                if(result==DialogResult.No&&!selected.IsNull){
                    if(linked){
                        StairDetails.Detach(doc.Database,selected);
                        ed.WriteMessage("\n已解除关联，梯段和原详图均已保留。");continue;
                    }
                    var at=ed.GetPoint("\n指定关联图框左下角，将保存当前梯段参数，后续同步更新重建详图块：");
                    if(at.Status!=PromptStatus.OK)continue;
                    StairDetails.Create(doc.Database,selected,s,at.Value.TransformBy(ed.CurrentUserCoordinateSystem));
                    ed.WriteMessage("\n已保存梯段并关联 CAD 原生详图。通过 YZLT 选取该梯段并同步更新。");
                    return;
                }
                if(result==DialogResult.Ignore){
                    StairPlacement.Place(s,selected);
                    return;
                }
                if(result==DialogResult.Retry){
                    var opt=new PromptEntityOptions("\n选择梯段侧面轮廓多段线（高端在左或右）：");
                    opt.SetRejectMessage("\n请选择轻量多段线");opt.AddAllowedClass(typeof(Polyline),true);
                    var p=ed.GetEntity(opt);
                    if(p.Status==PromptStatus.OK){
                        using var tr=doc.Database.TransactionManager.StartOpenCloseTransaction();
                        var pl=(Polyline)tr.GetObject(p.ObjectId,OpenMode.ForRead);
                        try{Recognize(s,pl);}
                        catch(System.Exception ex){App.ShowAlertDialog(ex.Message);}
                    }
                    continue;
                }
                if(result!=DialogResult.OK)return;
                var pt=ed.GetPoint("\n指定图框左下角（分图时配筋图在下方）：");
                if(pt.Status!=PromptStatus.OK)return;
                var origin=pt.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                Generate(s,origin);
                if(!selected.IsNull)ed.WriteMessage("\n详图按当前窗口参数生成。已布置的梯段仅在点击“更新梯段”时改变。");
                return;
            }
        }catch(System.Exception e){ed.WriteMessage("\nYZLT 未完成："+e.Message+"");}
    }
    internal static void Generate(StairSpec s,Point3d origin){
        var doc=App.DocumentManager.MdiActiveDocument;
        var ed=doc.Editor;
        var sheet=new StairSheet(s);
        var chains=sheet.Chains().ToList();
        var db=doc.Database;
        if(!s.UseTianzheng){
            if(s.优先天正)ed.WriteMessage("\n已指定独立标注比例，本次使用 CAD 原生标注。");
            NativeDimensions(db,sheet,origin);
            ed.WriteMessage("\n"+s.编号+" 已绘制，使用 CAD 原生尺寸 1∶"+s.DimensionScale+"。钢筋与埋件为待复核示意。");
            return;
        }
        int count=0;
        string fallback="";
        var created=new List<ObjectId>();
        var appended=new List<ObjectId>();
        void Added(object sender,ObjectEventArgs args){
            var obj=args.DBObject;
            if(obj is Entity&&obj.OwnerId==db.CurrentSpaceId)appended.Add(obj.ObjectId);
            if(obj.GetRXClass().DxfName.StartsWith("TCH_DIMENSION",StringComparison.OrdinalIgnoreCase))created.Add(obj.ObjectId);
        }
        object os=App.GetSystemVariable("OSMODE");
        db.ObjectAppended+=Added;
        try{
            App.SetSystemVariable("OSMODE",0);
            using var tr=db.TransactionManager.StartTransaction();
            foreach(var chain in chains){
                var cmd=new List<object>{"TDimMP"};
                foreach(var p in chain)cmd.Add((origin+new Vector3d(p.X,p.Y,0)).TransformBy(ed.CurrentUserCoordinateSystem.Inverse()));
                cmd.Add("");
                int start=created.Count;
                try{ed.Command(cmd.ToArray());}
                catch(Autodesk.AutoCAD.Runtime.Exception ex) when(ex.ErrorStatus!=ErrorStatus.UserBreak){
                    fallback="天正逐点标注未完成（"+ex.ErrorStatus+"）";break;
                }
                var live=created.Skip(start).Where(id=>id.IsValid&&!id.IsErased).Distinct().ToArray();
                if(live.Length!=1){fallback="天正尺寸返回数量异常";break;}
                // Inspect a transient copy only. Never change the user's dimension style.
                if(!IntegerLabels((Entity)tr.GetObject(live[0],OpenMode.ForRead),chain.Length-2)){
                    fallback="天正尺寸未能确认按整毫米显示";break;
                }
                count++;
            }
            if(fallback!="")tr.Abort();
            else{
                var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
                Draw(db,tr,sheet,origin,space);
                DrawDimensions(db,tr,sheet,origin,space,true);
                tr.Commit();
            }
        }finally{db.ObjectAppended-=Added;App.SetSystemVariable("OSMODE",os);}
        if(fallback!=""){
            if(appended.Concat(created).Any(id=>id.IsValid&&!id.IsErased))
                throw new InvalidOperationException("检测到天正尺寸残留，请检查图面后取消勾选优先天正标注再生成。");
            NativeDimensions(db,sheet,origin);
            ed.WriteMessage("\n"+fallback+"，已回退并使用 CAD 原生尺寸绘制 "+s.编号+"。");
            return;
        }
        ed.WriteMessage("\n"+s.编号+" 已绘制，天正尺寸链 "+count+" 排。钢筋与埋件为待复核示意。");
    }
    static bool IntegerLabels(Entity dimension,int segments){
        using var pieces=new DBObjectCollection();
        try{
            dimension.Explode(pieces);
            int count=0;
            foreach(DBObject item in pieces){
                string value=item is DBText text?text.TextString:item is MText mt?mt.Text:"";
                if(string.IsNullOrWhiteSpace(value))continue;
                if(!value.Trim().All(char.IsDigit))return false;
                count++;
            }
            return count==segments;
        }catch(Autodesk.AutoCAD.Runtime.Exception ex) when(ex.ErrorStatus!=ErrorStatus.UserBreak){
            return false;
        }finally{
            foreach(DBObject item in pieces)item.Dispose();
        }
    }
    static void NativeDimensions(Database db,StairSheet sheet,Point3d origin){
        using var tr=db.TransactionManager.StartTransaction();
        var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
        DrawNative(db,tr,sheet,origin,space);
        tr.Commit();
    }
    internal static void DrawNative(Database db,Transaction tr,StairSheet sheet,Point3d origin,BlockTableRecord space){
        Draw(db,tr,sheet,origin,space);
        DrawDimensions(db,tr,sheet,origin,space,false);
    }
    static void DrawDimensions(Database db,Transaction tr,StairSheet sheet,Point3d origin,BlockTableRecord space,bool rebarOnly){
        var layers=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
        const string name="PUB_DIM";
        if(!layers.Has(name)){
            if(!layers.IsWriteEnabled)layers.UpgradeOpen();
            var layer=new LayerTableRecord{Name=name};
            layers.Add(layer);tr.AddNewlyCreatedDBObject(layer,true);
        }
        ObjectId tick=StairDimensionTick(db,tr);
        var rows=new Dictionary<(int view,StairBar bar,float y),List<ObjectId>>();
        foreach(var m in sheet.Marks.Where(q=>q.Layer==name&&(!rebarOnly||q.Bar!=null))){
            Point3d Point(int i)=>origin+new Vector3d(m.Points[i].X,m.Points[i].Y,0);
            var a=Point(0);var b=Point(1);
            if(a.IsEqualTo(b))continue;
            var label=m.DimensionOverride;
            if(label.Contains("/"))
                label=System.Text.RegularExpressions.Regex.Replace(label,@" ?(\d+)/(\d+)",@"{\H0.70x;\S$1/$2;}");
            var dim=new RotatedDimension(a.X==b.X?Math.PI/2:0,a,b,Point(2),label,db.Dimstyle);
            dim.LayerId=layers[name];
            dim.Dimscale=sheet.DimensionScale;
            dim.Dimtxt=sheet.DimensionText;
            dim.Dimblk=tick;
            dim.Dimsah=false;
            dim.Dimasz=1;
            dim.Dimexo=2.5;
            dim.Dimexe=1;
            dim.Dimgap=1;
            dim.Dimtad=1;
            dim.Dimjust=0;
            dim.Dimtih=false;
            dim.Dimtoh=false;
            dim.Dimtofl=true;
            dim.Dimse1=false;
            dim.Dimse2=false;
            dim.Dimsd1=false;
            dim.Dimsd2=false;
            dim.Dimtix=m.EdgeDirection==0||a.DistanceTo(b)>=1.6*m.Height;
            dim.Dimtmove=2;
            dim.Dimlunit=2; // decimal millimetres, with no style-specific rounding increment
            dim.Dimlfac=1;
            dim.Dimalt=false;
            dim.Dimrnd=0;
            dim.Dimdec=0;
            if(m.Bar!=null){
                dim.Dimdle=0;
                dim.Dimsoxd=false;
            }
            space.AppendEntity(dim);tr.AddNewlyCreatedDBObject(dim,true);
            if(m.Bar!=null){
                var key=(m.View,m.Bar,m.Points[2].Y);
                if(!rows.TryGetValue(key,out var row))rows[key]=row=new List<ObjectId>();
                row.Add(dim.ObjectId);
            }
        }
        // One selectable row of adjacent native dimensions, including both margins.
        foreach(var row in rows.Values.Where(r=>r.Count>1)){
            var groups=(DBDictionary)tr.GetObject(db.GroupDictionaryId,OpenMode.ForWrite);
            using var group=new Group("预制楼梯配筋连续标注",true);
            groups.SetAt("TYPC_STAIR_DIM_"+Guid.NewGuid().ToString("N"),group);
            tr.AddNewlyCreatedDBObject(group,true);
            group.Append(new ObjectIdCollection(row.ToArray()));
        }
    }
    static ObjectId StairDimensionTick(Database db,Transaction tr){
        var blocks=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
        if(blocks.Has("_ArchTick"))return blocks["_ArchTick"];
        const string name="TYPC_楼梯标注斜划线";
        if(blocks.Has(name))return blocks[name];
        blocks.UpgradeOpen();
        var tick=new BlockTableRecord{Name=name};
        var id=blocks.Add(tick);tr.AddNewlyCreatedDBObject(tick,true);
        var line=new Line(new Point3d(-.5,-.5,0),new Point3d(.5,.5,0)){ColorIndex=0};
        tick.AppendEntity(line);tr.AddNewlyCreatedDBObject(line,true);
        return id;
    }
    static ObjectId StairRebarStyle(Database db,Transaction tr){
        var styles=(TextStyleTable)tr.GetObject(db.TextStyleTableId,OpenMode.ForRead);
        const string name="TYPC_楼梯钢筋符号";
        try{
            HostApplicationServices.Current.FindFile("P3Deng.shx",db,FindFileHint.FontFile);
        }catch(Autodesk.AutoCAD.Runtime.Exception){return ObjectId.Null;}
        if(styles.Has(name))return styles[name];
        styles.UpgradeOpen();
        var style=new TextStyleTableRecord{Name=name,FileName="P3Deng.shx"};
        var id=styles.Add(style);tr.AddNewlyCreatedDBObject(style,true);
        return id;
    }
    internal static void Draw(Database db,Transaction tr,StairSheet sheet,Point3d origin,BlockTableRecord? target=null){
        var space=target??(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
        var lt=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
        var rebarStyle=sheet.Marks.Any(m=>m.RebarCadText!="")?StairRebarStyle(db,tr):ObjectId.Null;
        foreach(var m in sheet.Marks.Where(q=>q.Layer!="PUB_DIM"&&!q.PreviewOnly)){
            if(!lt.Has(m.Layer)){
                if(!lt.IsWriteEnabled)lt.UpgradeOpen();
                var lr=new LayerTableRecord{Name=m.Layer};lt.Add(lr);tr.AddNewlyCreatedDBObject(lr,true);
            }
            var p=m.Points[0];var a=origin+new Vector3d(p.X,p.Y,0);
            Entity ent;
            if(m.Text!=""){
                bool useRebarStyle=m.RebarCadText!=""&&!rebarStyle.IsNull;
                ent=new DBText{Position=a,Height=m.Height,TextString=useRebarStyle?m.RebarCadText:m.Text,
                    TextStyleId=useRebarStyle?rebarStyle:db.Textstyle};
            }
            else if(m.Radius>0&&m.Closed){
                // Two semicircles form an exact, editable closed rebar section.
                var section=new Polyline(2){Elevation=a.Z};
                section.AddVertexAt(0,new Point2d(a.X-m.Radius,a.Y),1,0,0);
                section.AddVertexAt(1,new Point2d(a.X+m.Radius,a.Y),1,0,0);
                section.Closed=true;ent=section;
            }
            else if(m.Radius>0)ent=new Circle(a,Vector3d.ZAxis,m.Radius);
            else{
                var pl=new Polyline();pl.Elevation=origin.Z;
                foreach(var pt in m.Points){
                    var v=new Point2d(origin.X+pt.X,origin.Y+pt.Y);
                    if(pl.NumberOfVertices==0||pl.GetPoint2dAt(pl.NumberOfVertices-1)!=v)pl.AddVertexAt(pl.NumberOfVertices,v,0,0,0);
                }
                pl.Closed=m.Closed;ent=pl;
            }
            ent.LayerId=lt[m.Layer];ent.ColorIndex=m.Color;
            space.AppendEntity(ent);tr.AddNewlyCreatedDBObject(ent,true);
            if(m.MaxWidth>0&&ent is DBText text){
                if(m.Centered){
                    text.Justify=AttachmentPoint.MiddleCenter;
                    text.AlignmentPoint=a;
                    text.AdjustAlignment(db);
                }
                var ext=text.GeometricExtents;
                double width=ext.MaxPoint.X-ext.MinPoint.X;
                if(width>m.MaxWidth){
                    text.WidthFactor=Math.Max(.01,text.WidthFactor*m.MaxWidth/width);
                    text.AdjustAlignment(db);
                }
            }
        }
        if(sheet.Inserts.Count==0)return;
        const string layer="构件_预埋件";
        if(!lt.Has(layer)){
            if(!lt.IsWriteEnabled)lt.UpgradeOpen();
            var lr=new LayerTableRecord{Name=layer};lt.Add(lr);tr.AddNewlyCreatedDBObject(lr,true);
        }
        var blocks=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
        foreach(var item in sheet.Inserts){
            string name=InsertName(item.key,item.geometry);
            if(!blocks.Has(name)){
                var def=new BlockTableRecord{Name=name,Origin=Point3d.Origin};
                blocks.Add(def);tr.AddNewlyCreatedDBObject(def,true);
                foreach(var mark in item.geometry){
                    Entity entity;
                    if(mark.Radius>0){
                        var p=mark.Points[0];
                        entity=new Circle(new Point3d(p.X,p.Y,0),Vector3d.ZAxis,mark.Radius);
                    }else{
                        var line=new Polyline();
                        foreach(var p in mark.Points)line.AddVertexAt(line.NumberOfVertices,new Point2d(p.X,p.Y),0,0,0);
                        line.Closed=mark.Closed;entity=line;
                    }
                    entity.LayerId=lt["0"];entity.ColorIndex=0;
                    def.AppendEntity(entity);tr.AddNewlyCreatedDBObject(entity,true);
                }
            }
            var at=origin+new Vector3d(item.at.X,item.at.Y,0);
            var reference=new BlockReference(at,blocks[name]){LayerId=lt[layer],ColorIndex=4};
            if(item.flip)reference.ScaleFactors=new Scale3d(1,-1,1);
            space.AppendEntity(reference);tr.AddNewlyCreatedDBObject(reference,true);
        }
    }
    internal static string InsertName(string key,List<StairMark> geometry){
        using var data=new MemoryStream();
        using var writer=new BinaryWriter(data);
        writer.Write(key);
        foreach(var m in geometry){
            writer.Write(m.Closed);writer.Write(m.Radius);writer.Write(m.Points.Length);
            foreach(var p in m.Points){writer.Write(p.X);writer.Write(p.Y);}
        }
        writer.Flush();
        using var sha=System.Security.Cryptography.SHA256.Create();
        var id=BitConverter.ToString(sha.ComputeHash(data.ToArray()),0,10).Replace("-","");
        var safe=new string(key.Where(c=>char.IsLetterOrDigit(c)||c=='-').Take(60).ToArray());
        return "TYPC_YMJ_"+safe+"_"+id;
    }
    internal static void Recognize(StairSpec s,Polyline pl){
        var pts=Enumerable.Range(0,pl.NumberOfVertices).Select(pl.GetPoint2dAt).ToArray();
        double min=pts.Min(q=>q.X),max=pts.Max(q=>q.X),y=pts.Max(q=>q.Y),bottom=pts.Min(q=>q.Y);
        var lines=pts.Zip(pts.Skip(1).Concat(new[]{pts[0]}),(p,q)=>(p,q)).ToArray();
        var vertical=lines.Where(l=>Math.Abs(l.p.X-l.q.X)<.1&&Math.Abs(l.p.Y-l.q.Y)>60).OrderBy(l=>l.p.X).ToArray();
        var risers=vertical.Where(l=>l.p.X>min+1&&l.p.X<max-1).ToArray();
        if(risers.Length<3||vertical.Length!=risers.Length+2)throw new InvalidDataException("请选完整侧立面外轮廓，须包含两端板及至少三级踏步。");
        bool rev=vertical.First().p.Y+vertical.First().q.Y<vertical.Last().p.Y+vertical.Last().q.Y;
        if(rev){Array.Reverse(vertical);Array.Reverse(risers);}
        double Height(int i)=>Math.Abs(vertical[i].p.Y-vertical[i].q.Y);
        double step=Math.Abs(risers.Last().p.X-risers.First().p.X)/(risers.Length-1);
        if(risers.Select((v,i)=>Math.Abs(Math.Abs(v.p.X-risers[0].p.X)-step*i)).Any(err=>err>1))throw new InvalidDataException("踏步宽度不一致，无法识别。");
        double H=y-bottom-Height(vertical.Length-1);
        double X(Point2d p)=>rev?max-p.X:p.X-min;
        var slope=lines.OrderByDescending(l=>Math.Abs(l.p.X-l.q.X)*Math.Abs(l.p.Y-l.q.Y)).First();
        double run=Math.Abs(X(slope.p)-X(slope.q)),rise=Math.Abs(slope.p.Y-slope.q.Y);
        if(run<step||rise<60||H<=0)throw new InvalidDataException("未找到梯板底斜线。");
        double h=step*rise/run,a=X(risers[0].p);
        double t=(Math.Max(0,y-Math.Max(slope.p.Y,slope.q.Y))+(a-Math.Min(X(slope.p),X(slope.q)))*rise/run-h)/Math.Sqrt(1+rise*rise/run/run);
        if(t<=0||Math.Abs(H/risers.Length-h)>1)throw new InvalidDataException("请选等高直梯的完整侧面轮廓。");
        var before=s.GeometryKey();s.N=risers.Length;s.H=Math.Round(H,3);s.hw=s.hs=Math.Round(H/s.N,3);s.b=Math.Round(step,3);
        s.b1=Math.Round(a,3);s.b2=Math.Round(max-min-X(risers.Last().p),3);
        s.t1=Math.Round(Height(0),3);s.t2=Math.Round(Height(vertical.Length-1),3);s.t=Math.Round(t,1);if(s.GeometryKey()!=before)s.ResetLengths();
    }
}
