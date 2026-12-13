using System;
using System.Collections.Generic;
using System.Linq;
using Application=Autodesk.AutoCAD.ApplicationServices.Application;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;

namespace CadDrawingNumber;

public sealed partial class BeamSectionCommands
{
    private sealed class SlabLine
    {
        internal readonly BeamEdge Edge;
        internal readonly int Inside;
        internal readonly string Layer;
        internal SlabLine(BeamEdge edge,int inside,string layer){Edge=edge;Inside=inside;Layer=layer;}
    }

    private static HashSet<string>? PickColumns(Editor ed,BeamReviewWindow window,List<ColumnOutline> outlines)
    {
        var selected=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(outlines.Count==0){ed.WriteMessage("\n框内没有闭合直边多段线，请检查轮廓和图层可见性。");return null;}
        while(true)
        {
            var pick=ed.GetPoint(new PromptPointOptions(
                $"\n点柱内或柱边（已选 {selected.Count} 个柱图层，回车确认，Esc 放弃本轮）："){AllowNone=true});
            if(pick.Status==PromptStatus.None)return selected;
            if(pick.Status!=PromptStatus.OK)return null;
            var p=pick.Value.TransformBy(ed.CurrentUserCoordinateSystem);
            if(!window.Contains(p)){ed.WriteMessage("\n请在原框选范围内点选。");continue;}
            using var view=ed.GetCurrentView();
            var names=ColumnOutline.Candidates(outlines,p.X,p.Y,Math.Min(10,view.Height/400));
            if(names.Length==0){ed.WriteMessage("\n此处没有闭合直边多段线，请重新点选。");continue;}
            string name=names[0];
            if(names.Length>1)
            {
                using var choice=new ColumnLayerChoice(names);
                if(Application.ShowModalDialog(choice)!=System.Windows.Forms.DialogResult.OK)continue;
                name=choice.Choice;
            }
            ed.WriteMessage(selected.Add(name)?"\n已选柱图层："+name:"\n已选过该图层："+name);
        }
    }

    [CommandMethod("DHBLK",CommandFlags.Modal)]
    public void CheckSlab()
    {
        var doc=Application.DocumentManager.MdiActiveDocument;
        if(doc==null)return;
        var ed=doc.Editor;var db=doc.Database;
        try
        {
            var a=ed.GetPoint("\n框选叠合板、后浇带及梁墙支座，第一个角点：");
            if(a.Status!=PromptStatus.OK)return;
            var b=ed.GetCorner("\n另一个角点（请包含支座两侧边线）：",a.Value);
            if(b.Status!=PromptStatus.OK)return;
            var window=new BeamReviewWindow(a.Value,b.Value,ed.CurrentUserCoordinateSystem);
            var lines=new List<SlabLine>();
            var outlines=new List<ColumnOutline>();
            var clipped=new List<BeamEdge>();
            int arcs=0;
            var ids=SelectWindowIds(db,window,out var stats);
            using(var tx=db.TransactionManager.StartOpenCloseTransaction())
            {
                var walker=new BeamEntityWalker(tx,(entity,layer,matrix,path)=>{
                    List<Point3d> points;List<double> bulges;bool closed;
                    if(entity is Line line)
                    {
                        points=new List<Point3d>{line.StartPoint,line.EndPoint};
                        bulges=new List<double>{0,0};closed=false;
                    }
                    else if(!BeamPolylineGeometry.Read(entity,tx,out points,out bulges,out closed))return;
                    var name=((LayerTableRecord)tx.GetObject(layer,OpenMode.ForRead)).Name;
                    if(name==ResultLayer)return;
                    for(int i=0;i<points.Count;i++)points[i]=points[i].TransformBy(matrix);
                    if(!closed&&points.Count>=4&&points[0].DistanceTo(points.Last())<1e-6)closed=true;
                    double area=0;
                    if(closed&&BeamPolylineGeometry.IsStraight(bulges))
                        for(int i=1;i<points.Count-1;i++)
                            area+=(points[i]-points[0]).CrossProduct(points[i+1]-points[0]).Z;
                    var outline=Math.Abs(area)>1e-6?new List<BeamEdge>():null;
                    int before=lines.Count;
                    for(int i=0;i<points.Count-(closed?0:1);i++)
                    {
                        var p=points[i];var q=points[(i+1)%points.Count];
                        if(Math.Abs(bulges[i])>1e-10){if(window.Intersects(p,q))arcs++;continue;}
                        if(outline!=null&&p.DistanceTo(q)>1e-6)outline.Add(new BeamEdge(p.X,p.Y,q.X,q.Y));
                        clipped.Clear();window.AddEdge(p,q,clipped);
                        if(clipped.Count!=0)lines.Add(new SlabLine(clipped[0],Math.Sign(area),name));
                    }
                    if(outline!=null&&outline.Count>=3&&lines.Count>before)
                        outlines.Add(new ColumnOutline(name,outline.ToArray()));
                });
                foreach(var id in ids)walker.Visit(id);
            }
            if(arcs>0||stats.ExtentsFailed>0)ed.WriteMessage($"\n跳过弧段 {arcs}，无法读取范围的对象 {stats.ExtentsFailed}。");
            if(lines.Count==0){ed.WriteMessage("\n框内没有可检查的直线段。");return;}
            var groups=lines.GroupBy(l=>l.Layer).OrderBy(g=>g.Key).ToArray();
            var prefs=new PlotMemory(name:"slab");
            using var setup=new SlabSetup(groups.Select(g=>g.Key).ToArray(),groups.Select(g=>g.Count()).ToArray(),prefs);
            while(true)
            {
                var response=Application.ShowModalDialog(setup);
                if(response==System.Windows.Forms.DialogResult.OK)break;
                if(response!=System.Windows.Forms.DialogResult.Retry)return;
                setup.DialogResult=System.Windows.Forms.DialogResult.None;
                int role=setup.PickRole;
                if(role==4)
                {
                    var names=PickColumns(ed,window,outlines);
                    if(names!=null)
                        foreach(string name in names)
                        {
                            int index=Array.FindIndex(groups,g=>g.Key==name);
                            if(index<0)continue;
                            if(setup.Role(index)>0&&setup.Role(index)!=4&&
                                System.Windows.Forms.MessageBox.Show($"图层 {name} 已用于{SlabSetup.Roles[setup.Role(index)]}，改为柱图层？",
                                "柱图层",System.Windows.Forms.MessageBoxButtons.YesNo)!=System.Windows.Forms.DialogResult.Yes)continue;
                            setup.Assign(index,4);
                        }
                    continue;
                }
                using var preview=new BeamLayerPreview(db,ed);
                var selected=BeamReviewSelection.PickLayers(ed,db,preview,BeamReviewRole.Edge,
                    allowEmpty:true,edgeDescription:SlabSetup.Roles[role]+"边线");
                if(selected==null)continue;
                using var read=db.TransactionManager.StartOpenCloseTransaction();
                var skipped=new List<string>();
                foreach(var id in selected)
                {
                    string name=((LayerTableRecord)read.GetObject(id,OpenMode.ForRead)).Name;
                    int index=Array.FindIndex(groups,g=>g.Key==name);
                    if(index<0)skipped.Add(name+"（框内无可用线段）");
                    else if(setup.Role(index)>0&&setup.Role(index)!=role)
                        skipped.Add(name+"（已有其他用途）");
                    else setup.Assign(index,role);
                }
                if(skipped.Count>0)System.Windows.Forms.MessageBox.Show(
                    "以下图层未添加，可在用途列调整：\n"+string.Join("\n",skipped),"叠合板轮廓检查");
            }
            if(!prefs.Save())ed.WriteMessage("\n未能保存本次设置。");
            var roles=groups.Select((g,i)=>setup.Role(i)).ToArray();
            var supports=groups.Where((g,i)=>roles[i]==3).SelectMany(g=>g).Select(l=>l.Edge).ToArray();
            var columnLayers=new HashSet<string>(groups.Where((g,i)=>roles[i]==4).Select(g=>g.Key));
            var columns=outlines.Where(c=>columnLayers.Contains(c.Layer)).ToArray();
            var missing=columnLayers.Except(columns.Select(c=>c.Layer)).ToArray();
            if(missing.Length>0)System.Windows.Forms.MessageBox.Show("以下柱图层没有可检查的闭合直边多段线："+string.Join("、",missing));
            var hits=new List<SlabDepth>();
            var rows=new List<string[]>();
            int checkedCount=0,unmatched=0;
            for(int i=0;i<groups.Length;i++)
            {
                int role=roles[i];if(role!=1&&role!=2)continue;
                foreach(var line in groups[i])
                {
                    var hit=SlabDepth.Measure(line.Edge,line.Inside,supports,setup.WidthLimit);
                    bool columnHit=false;
                    foreach(var column in columns)
                    {
                        var candidate=SlabDepth.Measure(line.Edge,line.Inside,column.Edges,setup.WidthLimit);
                        if(candidate!=null&&(hit==null||candidate.Depth>hit.Depth)){hit=candidate;columnHit=true;}
                    }
                    if(hit==null){unmatched++;continue;}
                    checkedCount++;
                    if(!hit.Exceeds(setup.Limit))continue;
                    hits.Add(hit);
                    rows.Add(new[]{SlabSetup.Roles[role],line.Layer,hit.Depth.ToString("0.######"),
                        (hit.Depth-setup.Limit).ToString("0.######"),(columnHit?"柱·":"")+(line.Inside==0?"近边估算":"板内侧"),
                        $"{hit.X:0.##}, {hit.Y:0.##}"});
                }
            }
            string summary=$"限值 {setup.Limit} mm    柱轮廓 {columns.Length} 个    已量取 {checkedCount} 条    超限 {hits.Count} 条    未匹配 {unmatched} 条\r\n"+
                (checkedCount==0?"未量取到支座，请核对图层、支座宽度和框选范围。":
                "仅列超限边。未匹配边不参与判断，双击结果可定位。");
            ed.WriteMessage("\n"+summary);
            using var result=new SlabResults(summary,rows.ToArray());
            while(Application.ShowModalDialog(result)==System.Windows.Forms.DialogResult.OK)
            {
                var hit=hits[result.Selected];var center=new Point3d(hit.X,hit.Y,0);
                double radius=Math.Max(100,2*hit.Depth);
                var delta=new Vector3d(radius,radius,0);
                FocusWidthIssue(ed,new WidthIssueLocation(ObjectId.Null,center,new Extents3d(center-delta,center+delta)));
                ed.UpdateScreen();
                var next=ed.GetString($"\n伸入 {hit.Depth:0.######} mm，超出 {hit.Depth-setup.Limit:0.######} mm。回车返回列表，Esc 结束：");
                if(next.Status==PromptStatus.Cancel)break;
                result.DialogResult=System.Windows.Forms.DialogResult.None;
            }
        }
        catch(System.Exception ex){ed.WriteMessage("\n叠合板轮廓检查停止："+ex.Message);}
    }
}
