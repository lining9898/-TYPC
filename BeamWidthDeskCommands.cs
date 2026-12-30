
using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;

namespace CadDrawingNumber;

public sealed partial class BeamSectionCommands
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Database, WidthWorkbenchSettings> DeskSetup
        = new System.Runtime.CompilerServices.ConditionalWeakTable<Database, WidthWorkbenchSettings>();
    private static WidthResultForm? _widthPanel;
    // Non-errors live only in the review list; no orange/gray CAD entities.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Database, Dictionary<ObjectId,List<Marker>>> DeskDetails
        = new System.Runtime.CompilerServices.ConditionalWeakTable<Database, Dictionary<ObjectId,List<Marker>>>();
    private static void StoreWidthDetails(Database db, List<Marker> details)
    {
        DeskDetails.GetOrCreateValue(db)[db.CurrentSpaceId] = details.FindAll(m => m.Difference == null);
        RecordWidths(db,details);
    }
    private static void ClearWidthDetails(Database db, BeamReviewWindow? window)
    {
        if (!DeskDetails.TryGetValue(db, out var spaces) || !spaces.TryGetValue(db.CurrentSpaceId, out var rows)) return;
        if (window == null) spaces.Remove(db.CurrentSpaceId);
        else rows.RemoveAll(m => window.Contains(m.CleanupPoint ?? m.Point));
    }

    [CommandMethod("LJJSDB", CommandFlags.Modal)]
    public void OpenWidthDesk()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var db = doc.Database; var ed = doc.Editor;
        try
        {
            LoadSettings(db,ed);
            var a=ed.GetPoint("\n框选梁宽校审范围，第一个角点: ");
            if(a.Status!=PromptStatus.OK)return;
            var b=WindowPreview.Pick(ed, "\n另一个角点（须包含标注、引线、梁边及支座）: ",a.Value);
            if(b.Status!=PromptStatus.OK)return;
            var win=new BeamReviewWindow(a.Value,b.Value,ed.CurrentUserCoordinateSystem);
            if(win.Lower.X==win.Upper.X||win.Lower.Y==win.Upper.Y){ed.WriteMessage("\n校审窗口不得为零。");return;}
            var candidates=FindWidthLayers(db,win,SelectWindowIds(db,win,out _));
            if(candidates.Count==0)ed.WriteMessage("\n框内没有自动识别的校审图层，可从工作台到图上点选。");
            DeskSetup.TryGetValue(db,out var last);
            int activeRole=0;
            while(true)
            {
                // Include previously checked layers even when the current window
                // has no readable entity of that role, but never invent a count.
                if(last!=null)
                    foreach(var group in last.Layers)
                        IncludeSelectedWidthLayers(db,candidates,group);
                using var livePreview=new BeamLayerPreview(db,ed);
                using var form=new WidthSetupForm(candidates,_unitsPerMillimeter,_maxWidth,_tolerance,last,activeRole,
                    settings=>PreviewCheckedWidthLayers(livePreview,candidates,settings));
                var reply=Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(form);
                livePreview.Dispose();
                if(reply==System.Windows.Forms.DialogResult.Retry)
                {
                    last=form.Value;
                    activeRole=form.PickRole;
                    using var preview=new BeamLayerPreview(db,ed);
                    ed.WriteMessage("\n点对象取图层；可连续点选，回车回到工作台，Esc 取消本次点选。");
                    var selected=BeamReviewSelection.PickLayers(ed,db,preview,(BeamReviewRole)activeRole,
                        activeRole==(int)BeamReviewRole.Leader?last.Layers[0]:null,allowEmpty:true);
                    if(selected!=null)
                        last.Layers[activeRole].UnionWith(selected);
                    continue;
                }
                if(reply!=System.Windows.Forms.DialogResult.OK)return;
                DeskSetup.Remove(db);DeskSetup.Add(db,form.Value);
                CheckWidthCore(win,form.Value);
                break;
            }
        }
        catch(System.Exception ex){ed.WriteMessage($"\n梁宽工作台中止：{ex.Message}");}
    }

    private static void IncludeSelectedWidthLayers(Database db,List<WidthLayerChoice> choices,HashSet<ObjectId> ids)
    {
        ids.RemoveWhere(id=>id.IsNull||!id.IsValid||id.IsErased);
        using var tx=db.TransactionManager.StartOpenCloseTransaction();
        foreach(var id in ids)
        {
            if(choices.Exists(c=>c.Id==id))continue;
            if(tx.GetObject(id,OpenMode.ForRead) is LayerTableRecord layer && layer.Name!=ResultLayer)
                choices.Add(new WidthLayerChoice{Id=id,Name=layer.Name});
        }
    }

    private static List<WidthLayerChoice> FindWidthLayers(Database db, BeamReviewWindow window, ObjectId[] ids)
    {
        using var tx=db.TransactionManager.StartOpenCloseTransaction();
        var results=new Dictionary<ObjectId,WidthLayerChoice>();
        var roles=new[]{BeamReviewRole.Edge,BeamReviewRole.Central,BeamReviewRole.Local,BeamReviewRole.Leader,BeamReviewRole.Support};
        var walker=new BeamEntityWalker(tx,(en,layer,transform,containers)=>
        {
            if(en.Layer==ResultLayer)return;
            try
            {
                var bounds=en.GeometricExtents;
                bounds.TransformBy(transform);
                if(!window.Intersects(bounds))return;
            }
            catch(Autodesk.AutoCAD.Runtime.Exception) { return; }
            if(!results.TryGetValue(layer,out var row))
            {
                var rec=(LayerTableRecord)tx.GetObject(layer,OpenMode.ForRead);
                if(rec.Name==ResultLayer)return;
                results.Add(layer,row=new WidthLayerChoice{Id=layer,Name=rec.Name});
            }
            int mask=0;
            for(int i=0;i<roles.Length;i++)
                try
                {
                    if(BeamReviewSelection.IsSample(en,tx,roles[i])) { row.Counts[i]++; mask|=1<<i; }
                }
                catch(Autodesk.AutoCAD.Runtime.Exception) { }
            if(en is Leader)row.NativeLeaders++;
            if(mask==0)return;
            var path=new ObjectId[containers.Count+1];
            containers.CopyTo(path);
            path[containers.Count]=en.ObjectId;
            row.PreviewItems.Add(new WidthPreviewItem(path,mask,en is Leader));
        });
        foreach(var id in ids)walker.Visit(id);
        var output=new List<WidthLayerChoice>();
        foreach(var row in results.Values)if(Array.Exists(row.Counts,x=>x>0))output.Add(row);
        return output;
    }

    private static int PreviewCheckedWidthLayers(BeamLayerPreview preview,List<WidthLayerChoice> choices,WidthWorkbenchSettings settings)
    {
        var desired=new Dictionary<string,ObjectId[]>();
        foreach(var layer in choices)
        {
            int checkedRoles=0;
            for(int i=0;i<settings.Layers.Length;i++)
                if(settings.Layers[i].Contains(layer.Id))checkedRoles|=1<<i;
            if(checkedRoles==0)continue;
            foreach(var item in layer.PreviewItems)
                if(BeamWidthDeskRules.PreviewSelected(item.ReadableRoles,checkedRoles,item.NativeLeader))
                    desired[item.Key]=item.Path;
        }
        return preview.SyncPaths(desired);
    }

    [CommandMethod("LJJSJG", CommandFlags.Modal)]
    public void ShowWidthPanel()
    {
        var doc=Application.DocumentManager.MdiActiveDocument;
        if(doc!=null)OpenWidthPanel(doc,null);
    }

    private static void OpenWidthPanel(Autodesk.AutoCAD.ApplicationServices.Document doc,BeamReviewWindow? window)
    {
        try
        {
            var db=doc.Database;var rows=new List<WidthPanelRow>();var positions=new List<WidthIssueLocation>();
            var spaceId=db.CurrentSpaceId;
            using(var tx=db.TransactionManager.StartOpenCloseTransaction())
            {
                var space=(BlockTableRecord)tx.GetObject(spaceId,OpenMode.ForRead);
                foreach(ObjectId id in space)
                {
                    if(tx.GetObject(id,OpenMode.ForRead) is not Curve shape||shape.Layer!=ResultLayer)continue;
                    if(shape is Polyline poly && !poly.Closed || shape is not Polyline && shape is not Circle)continue;
                    using var data=shape.GetXDataForApplication(ResultApp);
                    if(data==null||window!=null&&!MarkerInWindow(shape,data,window))continue;
                    var v=data.AsArray();
                    if(v.Length<3||v[2].Value is not Point3d anchor)continue;
                    WidthPanelRow? row=null;string kind=v[1].Value as string??"";
                    if(kind=="WidthDiffV1"&&v.Length==9&&v[3].Value is string code&&v[4].Value is string target&&
                        v[5].Value is string basis&&v[6].Value is double measured&&v[7].Value is double expected&&v[8].Value is Point3d focus)
                    {
                        anchor=focus;
                        row=new WidthPanelRow{Status="不一致",Code=code,Detail=target+" | "+basis,Measured=$"{measured:0.##}",
                            Expected=$"{expected:0.##}",Delta=$"{measured-expected:+0.##;-0.##;0}"};
                    }
                    else if(kind=="WidthStateV1"&&v.Length==4&&v[3].Value is string comment)
                        row=new WidthPanelRow{Status=shape.ColorIndex==ReviewColor?"待核":"一致",Detail=comment};
                    else if(kind=="ManualWidth"&&v.Length>=6)
                        row=new WidthPanelRow{Status="待核",Detail=v.Length>=7?v[6].Value as string??"归属待核":"归属待核，可用 LJJSFH"};
                    if(row==null)continue;
                    rows.Add(row);positions.Add(new WidthIssueLocation(id,anchor,shape.GeometricExtents));
                }
            }
            if (DeskDetails.TryGetValue(db, out var spaces) && spaces.TryGetValue(spaceId, out var latest))
                foreach (var m in latest)
                {
                    if (window != null && !window.Contains(m.CleanupPoint ?? m.Point)) continue;
                    rows.Add(new WidthPanelRow{
                        Status=m.NoMeasurement?"未测到":m.Partial?"测点一致":m.Color==8?"一致":"范围待核",
                        Detail=m.Text, Measured=m.MeasuredWidth?.ToString("0.##")??"",
                        Expected=m.ExpectedWidth?.ToString("0.##")??""
                    });
                    double pad=Math.Max(m.Height * 2, _unitsPerMillimeter * 250);
                    var offset=new Vector3d(pad,pad,0);
                    positions.Add(new WidthIssueLocation(ObjectId.Null,m.Point,m.Bounds??new Extents3d(m.Point-offset,m.Point+offset)));
                }
            _widthPanel?.Close();
            var form=new WidthResultForm(rows,j=>
            {
                if(Application.DocumentManager.MdiActiveDocument!=doc||db.CurrentSpaceId!=spaceId)
                    throw new InvalidOperationException("请切回本次校审的图纸和空间。");
                if(!positions[j].Id.IsNull && (positions[j].Id.IsErased||!positions[j].Id.IsValid))
                    throw new InvalidOperationException("该标记已被重跑或清除，请重新打开结果。");
                using(var docLock=doc.LockDocument())FocusWidthIssue(doc.Editor,positions[j]);
            });
            form.FormClosed+=(_,__)=>{if(_widthPanel==form)_widthPanel=null;};
            _widthPanel=form;
            Autodesk.AutoCAD.ApplicationServices.Application.ShowModelessDialog(form);
        }
        catch(System.Exception ex){doc.Editor.WriteMessage($"\n无法打开梁宽结果：{ex.Message}");}
    }
}

