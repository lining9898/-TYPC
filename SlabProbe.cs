using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using App=Autodesk.AutoCAD.ApplicationServices.Application;

namespace CadDrawingNumber;

public sealed partial class BeamSectionCommands
{
    // Inspect the same clipped, transformed geometry used by the batch command.
    private static void ProbeSlabEdge(Editor ed,Database db,List<SlabLine> lines,
        Dictionary<string,int> roles,double maximum)
    {
        var pick=ed.GetNestedEntity(new PromptNestedEntityOptions("\n点选要核对的板边直线段（尽量避开角点，Esc 返回）："));
        if(pick.Status!=PromptStatus.OK)return;
        string handle;
        using(var tx=db.TransactionManager.StartOpenCloseTransaction())
        {
            if(tx.GetObject(pick.ObjectId,OpenMode.ForRead) is not Entity picked)return;
            var leaf=BeamPolylineGeometry.ResolvePickedEntity(tx,picked);
            handle=string.Join("/",(pick.GetContainers()??new ObjectId[0]).Reverse()
                .Select(id=>id.Handle.ToString()).Concat(new[]{leaf.Handle.ToString()}));
        }
        var p=pick.PickedPoint;
        double Distance(BeamEdge e)
        {
            double x=p.X-e.X,y=p.Y-e.Y;
            double t=Math.Min(e.Length,Math.Max(0,x*e.U+y*e.V));
            x-=t*e.U;y-=t*e.V;
            return Math.Sqrt(x*x+y*y);
        }
        var selected=lines.Where(l=>l.Source.HandlePath==handle).OrderBy(l=>Distance(l.Edge)).FirstOrDefault();
        if(selected==null)
        {
            System.Windows.Forms.MessageBox.Show("框选范围中没有该对象的可用直线段。请检查范围、图层可见性、外部参照或代理对象。","点查板边");
            return;
        }
        var edge=selected.Edge;
        using var view=ed.GetCurrentView();
        if(Distance(edge)>Math.Max(1,view.Height/50))
        {
            System.Windows.Forms.MessageBox.Show("点选位置不在已读取的直线段上，请在原检查范围内点选。","点查板边");
            return;
        }
        var support=lines.Where(l=>roles[l.Layer]==3).ToArray();
        var cuts=new List<SlabCrossings.Cut>();
        var hits=SlabCrossings.Beams(edge,support.Select(l=>l.Edge).ToArray(),maximum,true,cuts).ToArray();
        var byEdge=support.ToDictionary(l=>l.Edge);
        var report=new StringBuilder();
        int role=roles[selected.Layer];
        report.AppendLine($"板边图层  {selected.Layer}    用途  {SlabSetup.Roles[role]}    句柄  {handle}");
        report.AppendLine($"起点 ({edge.X:0.###}, {edge.Y:0.###})    终点 ({edge.X+edge.Length*edge.U:0.###}, {edge.Y+edge.Length*edge.V:0.###})");
        if(role!=1&&role!=2)report.AppendLine("该图层未指定为叠合板或后浇带，批量检查不会检查这条板边。");
        if(!selected.OriginalStart||!selected.OriginalEnd)report.AppendLine("板边被检查范围裁切，建议扩大框选范围。");
        var points=new List<double>();
        foreach(var cut in cuts.OrderBy(c=>c.T))
            if(cut.T>1e-6&&cut.T<edge.Length-1e-6&&(points.Count==0||cut.T-points.Last()>0.01))points.Add(cut.T);
        report.AppendLine($"梁墙支座线段 {support.Length} 条    板边内部交点 {points.Count} 个（去重）    支座最大宽度 {maximum:0.##} mm");
        if(points.Count<2)report.AppendLine("板边内部不足两个交点，请检查下方图层用途、断线和端点。");
        else if(hits.Length==0)report.AppendLine("交点未配成支座，请核对交点间距、方向与支座最大宽度。");
        foreach(var h in hits)
            report.AppendLine($"{(h.ReviewReason.Length==0?"跨越支座":"跨越待核 · "+h.ReviewReason)}    间距 {h.Depth:0.###} mm    中点 ({h.X:0.###}, {h.Y:0.###})");
        report.AppendLine("\r\n梁墙交点明细（同一位置的不同图元分别列出）");
        string Position(SlabCrossings.Cut c)=>$"({edge.X+c.T*edge.U:0.###}, {edge.Y+c.T*edge.V:0.###})";
        foreach(var c in cuts.OrderBy(c=>c.T))
        {
            var src=byEdge[c.Face];
            string kind=c.T<=1e-6||c.T>=edge.Length-1e-6?"板边端点":c.Sides==3?"相交":"支座端点";
            report.AppendLine($"{Position(c)}    {kind}    {src.Layer}    {src.Source.HandlePath}");
        }
        if(points.Count<2)
        {
            report.AppendLine("\r\n距板边不足 20 mm 的梁墙断头（仅供排查，不计作交点）");
            int gaps=0;
            foreach(var line in support)
            {
                var face=line.Edge;
                if(Math.Abs(edge.U*face.V-edge.V*face.U)<0.1||SlabCrossings.Intersect(edge,face,false)!=null)continue;
                double dx=face.X-edge.X,dy=face.Y-edge.Y;
                double a=edge.U*dy-edge.V*dx;
                double b=a+face.Length*(edge.U*face.V-edge.V*face.U);
                if(Math.Abs(b)<Math.Abs(a)){dx+=face.Length*face.U;dy+=face.Length*face.V;a=b;}
                double t=dx*edge.U+dy*edge.V;
                if(t<=0||t>=edge.Length||Math.Abs(a)>=20)continue;
                report.AppendLine($"{line.Layer}    句柄 {line.Source.HandlePath}    断头 ({edge.X+dx:0.###}, {edge.Y+dy:0.###})    间隔 {Math.Abs(a):0.###} mm");
                gaps++;
            }
            if(gaps==0)report.AppendLine("未发现。");
        }
        report.AppendLine("\r\n其他相交图层（不参与梁墙配对，柱另行检查）");
        foreach(var group in lines.Where(l=>roles[l.Layer]!=3&&l.Source.HandlePath!=handle).GroupBy(l=>l.Layer))
        {
            var other=group.Select(l=>SlabCrossings.Intersect(edge,l.Edge,false)).Where(c=>c!=null).ToArray();
            if(other.Length>0)report.AppendLine($"{group.Key}    {SlabSetup.Roles[roles[group.Key]]}    {other.Length} 条    "+string.Join("  ",other.Take(5).Select(c=>Position(c!))));
        }
        using var form=new SlabProbeForm(report.ToString());
        App.ShowModalDialog(form);
    }
}
