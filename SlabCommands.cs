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
        internal readonly DrawingSource Source;
        internal string Layer=>Source.Layer;
        internal readonly bool OriginalStart,OriginalEnd;
        internal SlabLine(BeamEdge edge,int inside,DrawingSource source,bool start,bool end)
        {Edge=edge;Inside=inside;Source=source;OriginalStart=start;OriginalEnd=end;}
    }

    // Merge only adjacent straight runs of the same polyline, never separate objects.
    private static void JoinSlabRuns(List<Point3d> points,bool closed)
    {
        if(closed&&points.Count>3&&points[0].DistanceTo(points.Last())<1e-6)
            points.RemoveAt(points.Count-1);
        BeamEdge Segment(Point3d a,Point3d b)=>new BeamEdge(a.X,a.Y,b.X,b.Y);
        for(int i=points.Count-1;i>=0&&points.Count>(closed?3:2);i--)
        {
            int n=points.Count;
            if(!closed&&(i==0||i==n-1))continue;
            var a=points[(i+n-1)%n];var b=points[i];var c=points[(i+1)%n];
            if(a.DistanceTo(b)<1e-6||SlabCrossings.Continues(Segment(a,b),Segment(b,c)))
                points.RemoveAt(i);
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
            var b=WindowPreview.Pick(ed, "\n另一个角点（请包含支座两侧边线）：",a.Value);
            if(b.Status!=PromptStatus.OK)return;
            var window=new BeamReviewWindow(a.Value,b.Value,ed.CurrentUserCoordinateSystem);
            var lines=new List<SlabLine>();
            var previews=new LayerPreviewIndex<ObjectId>();
            var columnPreviews=new LayerPreviewIndex<ObjectId>();
            BeamEdge[] PreviewEdges(int start)
            {
                var edges=new BeamEdge[lines.Count-start];
                for(int i=start;i<lines.Count;i++)edges[i-start]=lines[i].Edge;
                return edges;
            }
            var outlines=new List<ColumnOutline>();
            var clipped=new List<BeamEdge>();
            int arcs=0,mlineFailed=0,mlineSegments=0;
            var ids=SelectWindowIds(db,window,out var stats,slab:true);
            using(var tx=db.TransactionManager.StartOpenCloseTransaction())
            {
                var walker=new BeamEntityWalker(tx,(entity,layer,matrix,path)=>{
                    List<Point3d> points;List<double> bulges;bool closed;
                    if(entity is Mline multi)
                    {
                        // Explode into temporary geometry only. Keep the original handle and layer.
                        using var parts=new DBObjectCollection();
                        int start=lines.Count;
                        try
                        {
                            try{multi.Explode(parts);}
                            catch(Autodesk.AutoCAD.Runtime.Exception){mlineFailed++;return;}
                            var origin=DrawingReader.Capture(tx,entity,layer,path);
                            if(origin.Layer==ResultLayer)return;
                            foreach(DBObject part in parts)
                            {
                                if(!(part is Line face))continue;
                                var p=face.StartPoint.TransformBy(matrix);
                                var q=face.EndPoint.TransformBy(matrix);
                                clipped.Clear();window.AddEdge(p,q,clipped);
                                if(clipped.Count!=0)lines.Add(new SlabLine(clipped[0],0,origin,window.Contains(p),window.Contains(q)));
                            }
                            mlineSegments+=lines.Count-start;
                            if(lines.Count>start)previews.Add(layer,path,entity.ObjectId,PreviewEdges(start));
                        }
                        finally{foreach(DBObject part in parts)part.Dispose();}
                        return;
                    }
                    if(entity is Line line)
                    {
                        points=new List<Point3d>{line.StartPoint,line.EndPoint};
                        bulges=new List<double>{0,0};closed=false;
                    }
                    else if(!BeamPolylineGeometry.Read(entity,tx,out points,out bulges,out closed))return;
                    var source=DrawingReader.Capture(tx,entity,layer,path);
                    var name=source.Layer;
                    if(name==ResultLayer||string.Equals(name,OutlineLayer,StringComparison.OrdinalIgnoreCase))return;
                    for(int i=0;i<points.Count;i++)points[i]=points[i].TransformBy(matrix);
                    if(!closed&&points.Count>=4&&points[0].DistanceTo(points.Last())<1e-6)closed=true;
                    if(points.Count>=3&&BeamPolylineGeometry.IsStraight(bulges))JoinSlabRuns(points,closed);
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
                        if(clipped.Count!=0)lines.Add(new SlabLine(clipped[0],Math.Sign(area),source,window.Contains(p),window.Contains(q)));
                    }
                    if(lines.Count==before)return;
                    var visible=PreviewEdges(before);
                    previews.Add(layer,path,entity.ObjectId,visible);
                    if(outline!=null&&outline.Count>=3)
                    {
                        columnPreviews.Add(layer,path,entity.ObjectId,visible);
                        outlines.Add(new ColumnOutline(name,outline.ToArray()));
                    }
                });
                foreach(var id in ids)walker.Visit(id);
            }
            if(mlineFailed+mlineSegments>0)ed.WriteMessage($"\n多线 MLINE 读取 {mlineSegments} 段，展开失败 {mlineFailed} 个。");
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
                using var preview=new BeamLayerPreview(db,ed);
                var selected=BeamReviewSelection.PickLayers(ed,db,preview,BeamReviewRole.Edge,
                    allowEmpty:true,previews:role==4?columnPreviews:previews,edgeDescription:role==4?"柱轮廓线（请点边线）":SlabSetup.Roles[role]+"边线");
                if(selected==null)continue;
                using var read=db.TransactionManager.StartOpenCloseTransaction();
                var skipped=new List<string>();
                foreach(var id in selected)
                {
                    string name=((LayerTableRecord)read.GetObject(id,OpenMode.ForRead)).Name;
                    int index=Array.FindIndex(groups,g=>g.Key==name);
                    if(index<0)skipped.Add(name+"（框内无可用线段）");
                    else if(role==4&&!outlines.Any(c=>c.Layer==name))
                        skipped.Add(name+"（框内没有闭合直边多段线）");
                    else if(setup.Role(index)>0&&setup.Role(index)!=role)
                    {
                        if(role!=4)skipped.Add(name+"（已有其他用途）");
                        else if(System.Windows.Forms.MessageBox.Show($"图层 {name} 已用于{SlabSetup.Roles[setup.Role(index)]}，改为柱图层？",
                            "柱图层",System.Windows.Forms.MessageBoxButtons.YesNo)==System.Windows.Forms.DialogResult.Yes)
                            setup.Assign(index,role);
                    }
                    else setup.Assign(index,role);
                }
                if(skipped.Count>0)System.Windows.Forms.MessageBox.Show(
                    "以下图层未添加，可在用途列调整：\n"+string.Join("\n",skipped),"叠合板轮廓检查");
            }
            if(!prefs.Save())ed.WriteMessage("\n未能保存本次设置。");
            var roles=groups.Select((g,i)=>setup.Role(i)).ToArray();
            var supports=groups.Where((g,i)=>roles[i]==3).SelectMany(g=>g).Select(l=>l.Edge).ToArray();
            var supportLayers=groups.Where((g,i)=>roles[i]==3)
                .ToDictionary(g=>g.Key,g=>g.Select(l=>l.Edge).ToArray());
            var otherLayers=groups.Where((g,i)=>setup.ScanOther&&roles[i]==0&&g.Count()>=2)
                .ToDictionary(g=>g.Key,g=>g.Select(l=>l.Edge).ToArray());
            var columnLayers=new HashSet<string>(groups.Where((g,i)=>roles[i]==4).Select(g=>g.Key));
            var rawColumns=outlines.Where(c=>columnLayers.Contains(c.Layer)).ToArray();
            var columns=rawColumns.GroupBy(c=>new{c.Layer,Key=c.GeometryKey()}).Select(g=>g.First()).ToArray();
            if(rawColumns.Length>columns.Length)
                ed.WriteMessage($"\n柱轮廓 {rawColumns.Length} 个，同层重合 {rawColumns.Length-columns.Length} 个，按 {columns.Length} 个检查。");
            var missing=columnLayers.Except(columns.Select(c=>c.Layer)).ToArray();
            if(missing.Length>0)System.Windows.Forms.MessageBox.Show("以下柱图层没有可检查的闭合直边多段线："+string.Join("、",missing));
            var evidence=new List<ReviewEvidence>();
            var hits=new List<SlabDepth>();
            var contours=new Dictionary<DrawingSource,BeamEdge[]>();
            var marks=new Dictionary<string,BeamEdge[]>();
            var rows=new List<string[]>();
            int checkedCount=0,unmatched=0,crossings=0,pending=0,panels=0;
            for(int i=0;i<groups.Length;i++)
            {
                int role=roles[i];if(role!=1&&role!=2)continue;
                var interior=new Dictionary<BeamEdge,List<SlabDepth>>();
                var hitLayers=new Dictionary<SlabDepth,string>();
                foreach(var shape in groups[i].GroupBy(l=>l.Source))
                {
                    if(shape.Any(l=>l.Inside==0||!l.OriginalStart||!l.OriginalEnd))continue;
                    var perimeter=shape.Select(l=>l.Edge).ToArray();
                    if(perimeter.Length>=3)contours[shape.Key]=perimeter;
                    if(perimeter.Length>=4)panels++;
                    var confirmed=supportLayers.SelectMany(layer=>SlabPanelCheck.Support(perimeter,layer.Key,layer.Value,setup.WidthLimit)
                        .Select(hit=>{hitLayers[hit]=layer.Key;return hit;}));
                    foreach(var check in confirmed.Concat(SlabPanelCheck.Candidates(perimeter,otherLayers,setup.WidthLimit)))
                    {
                        if(!interior.TryGetValue(check.Contour,out var found))
                            interior.Add(check.Contour,found=new List<SlabDepth>());
                        if(!found.Any(x=>Math.Abs(x.X-check.X)<0.01&&Math.Abs(x.Y-check.Y)<0.01&&Math.Abs(x.Depth-check.Depth)<0.01))
                            found.Add(check);
                    }
                }
                foreach(var line in groups[i])
                {
                    var beam=SlabDepth.Measure(line.Edge,line.Inside,supports,setup.WidthLimit);
                    int before=crossings+pending;
                    interior.TryGetValue(line.Edge,out var panelHits);
                    if(panelHits!=null)
                        foreach(var h in panelHits)Report(h,"整板");
                    foreach(var cross in SlabCrossings.Beams(line.Edge,supports,setup.WidthLimit,true))
                    {
                        if(panelHits!=null&&panelHits.Any(h=>Math.Abs(cross.X-h.X)<0.01&&
                            Math.Abs(cross.Y-h.Y)<0.01&&Math.Abs(cross.Depth-h.Depth)<0.01))continue;
                        Report(cross,"梁墙");
                    }
                    SlabDepth? pillar=null;
                    foreach(var column in columns)
                    {
                        bool through=false;
                        foreach(var cross in SlabCrossings.Column(line.Edge,column))
                        {
                            through=true;
                            Report(cross,"柱");
                        }
                        if(through)continue;
                        var candidate=column.Measure(line.Edge,line.Inside,setup.WidthLimit,line.OriginalStart,line.OriginalEnd);
                        if(candidate!=null&&(pillar==null||candidate.Depth>pillar.Depth))pillar=candidate;
                    }
                    if(beam==null&&pillar==null&&before==crossings+pending){unmatched++;continue;}
                    checkedCount++;
                    void Report(SlabDepth? hit,string support)
                    {
                        if(hit==null||(!hit.Crossing&&!hit.Exceeds(setup.Limit)))return;
                        bool uncertain=hit.ReviewReason.Length!=0;
                        if(uncertain)pending++;
                        else if(hit.Crossing)crossings++;
                        hits.Add(hit);
                        if(!uncertain&&contours.TryGetValue(line.Source,out var full))
                            marks[line.Source.HandlePath]=full;
                        string status=uncertain?"跨越待核":hit.Crossing?"跨越支座":"伸入超限";
                        string method=uncertain?hit.ReviewReason:hit.Crossing?"贯穿":hit.AtEnd?"端部":line.Inside==0?"近边估算":"板内侧";
                        var edge=hit.Segment;
                        string label=support=="整板"&&uncertain?method:support+"·"+method;
                        if(hitLayers.TryGetValue(hit,out var supportLayer))label+=" · "+SlabLayerPolicy.Leaf(supportLayer);
                        string basis=$"{label}，命中段 ({edge.X:0.###}, {edge.Y:0.###}) 至 ({edge.X+edge.U*edge.Length:0.###}, {edge.Y+edge.V*edge.Length:0.###})";
                        evidence.Add(new ReviewEvidence(line.Source,SlabSetup.Roles[role],status,
                            basis,hit.X,hit.Y,hit.Depth,"限值",hit.Crossing?(double?)null:setup.Limit));
                        rows.Add(new[]{status,SlabSetup.Roles[role],line.Layer,hit.Depth.ToString("0.######"),
                            hit.Crossing?"—":(hit.Depth-setup.Limit).ToString("0.######"),label,
                            $"{hit.X:0.##}, {hit.Y:0.##}"});
                    }
                    Report(beam,"梁墙");
                    Report(pillar,"柱");
                }
            }
            string summary=$"限值 {setup.Limit} mm    柱轮廓 {columns.Length} 个    已量取 {checkedCount} 条    超限 {hits.Count-crossings-pending} 项    跨越 {crossings} 项    待核 {pending} 项    未匹配 {unmatched} 条\r\n"+
                $"完整闭合轮廓 {panels} 个    梁墙支座 {supportLayers.Count} 层 / {supports.Length} 段    "+
                (hits.Count==0&&unmatched>0?$"有 {unmatched} 条未匹配，请核对梁层及线型。":panels==0?"未读取到完整板轮廓，仅逐边检查。":checkedCount==0?"未量取到支座，请核对图层和范围。":"双击结果定位并高亮。");
            foreach(var g in groups.Where((g,i)=>roles[i]==3))
                ed.WriteMessage($"\n梁墙支座图层 {g.Key}：{g.Count()} 段。");
            History(db).Store(new ReviewBatch("叠合板轮廓检查",summary.Split('\r')[0],evidence));
            ed.WriteMessage("\n"+summary);
            using var result=new SlabResults(summary,rows.ToArray(),marks.Count);
            while(true)
            {
                var action=Application.ShowModalDialog(result);
                if(action==System.Windows.Forms.DialogResult.Retry)
                {
                    result.DialogResult=System.Windows.Forms.DialogResult.None;
                    var key=result.Selected>=0?evidence[result.Selected].Source?.HandlePath:null;
                    if(ChooseSlabClear(ed,db,key)>0)result.ResetMarks();
                    continue;
                }
                if(action==System.Windows.Forms.DialogResult.Yes)
                {
                    result.DialogResult=System.Windows.Forms.DialogResult.None;
                    try
                    {
                        int count=WriteSlabOutlines(db,marks);
                        ed.UpdateScreen();
                        result.Marked(count);
                        ed.WriteMessage($"\n已生成或更新 {count} 个问题粗轮廓，图层 {OutlineLayer} 不打印。点击“清除标记”可选择清除范围。");
                    }
                    catch(System.Exception ex){System.Windows.Forms.MessageBox.Show("生成粗轮廓失败："+ex.Message);}
                    continue;
                }
                if(action!=System.Windows.Forms.DialogResult.OK)break;
                do
                {
                    var hit=hits[result.Selected];var center=new Point3d(hit.X,hit.Y,0);
                    double radius=Math.Max(100,2*hit.Depth);
                    var delta=new Vector3d(radius,radius,0);
                    var bounds=new Extents3d(center-delta,center+delta);
                    if(contours.TryGetValue(evidence[result.Selected].Source!,out var perimeter))
                    {
                        bounds=new Extents3d(center,center);
                        foreach(var side in perimeter)bounds.AddPoint(new Point3d(side.X,side.Y,0));
                        center=bounds.MinPoint+(bounds.MaxPoint-bounds.MinPoint)*0.5;
                    }
                    FocusWidthIssue(ed,new WidthIssueLocation(ObjectId.Null,center,bounds));
                    using var highlight=new SlabHighlight(ed,hit,perimeter);
                    ed.UpdateScreen();
                    string detail=hit.ReviewReason.Length>0?$"跨越待核，{hit.ReviewReason}，交点间距 {hit.Depth:0.######} mm":
                        hit.Crossing?$"跨越支座，穿越长度 {hit.Depth:0.######} mm":
                        $"伸入 {hit.Depth:0.######} mm，超出 {hit.Depth-setup.Limit:0.######} mm";
                    string hint=result.Selected+1<hits.Count?"回车查看下一条，Esc 返回检查结果":"已是最后一条，回车或 Esc 返回检查结果";
                    var input=ed.GetString($"\n【{result.Selected+1}/{hits.Count}】{detail}。{highlight.Legend}{hint}：");
                    if(input.Status!=PromptStatus.None&&
                        (input.Status!=PromptStatus.OK||!string.IsNullOrEmpty(input.StringResult)))break;
                }while(result.MoveNext());
                result.DialogResult=System.Windows.Forms.DialogResult.None;
            }
        }
        catch(System.Exception ex){ed.WriteMessage("\n叠合板轮廓检查停止："+ex.Message);}
    }
}
