using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Forms=System.Windows.Forms;
using App=Autodesk.AutoCAD.ApplicationServices.Application;

namespace CadDrawingNumber;

public sealed partial class BlockLayerRemoval
{
    static bool Editable(Transaction tr,Entity e)
    {
        var layer=(LayerTableRecord)tr.GetObject(e.LayerId,OpenMode.ForRead);
        return e.Visible&&!layer.IsLocked&&!layer.IsOff&&!layer.IsFrozen;
    }

    static IEnumerable<LayerPick> Inside(Transaction tr,ObjectId[] path)
    {
        var id=path.Last();
        BlockTableRecord def;
        try{def=Definition(tr,id);}
        catch(InvalidOperationException){yield break;}
        if(!Editable(tr,(Entity)tr.GetObject(id,OpenMode.ForRead)))yield break;
        foreach(ObjectId member in def)
        {
            if(tr.GetObject(member,OpenMode.ForRead) is not Entity e||e is AttributeDefinition||
                e is AttributeReference||!Editable(tr,e))continue;
            if(e is BlockReference)
            {
                if(path.Contains(member))throw new InvalidOperationException("检测到循环引用，已停止。");
                foreach(var p in Inside(tr,path.Concat(new[]{member}).ToArray()))yield return p;
            }
            else yield return new LayerPick{Path=path,Layer=e.LayerId,Ids=new[]{member}};
        }
    }

    static string MemberKey(LayerPick p)=>BeamLayerPreview.PathKey(p.Path.Concat(p.Ids).ToArray());

    // Match the same nested occurrence, never every use of its child definition.
    static List<LayerPick> ExpandMembers(Transaction tr,Database db,IEnumerable<LayerPick> selected,bool sync)
    {
        if(!sync)return selected.ToList();
        var seen=new HashSet<string>();
        var result=new List<LayerPick>();
        var cache=new Dictionary<ObjectId,ObjectId[]>();
        foreach(var p in selected)
        {
            var def=Definition(tr,p.Path[0]);
            if(!cache.TryGetValue(def.ObjectId,out var roots))
            {
                roots=def.GetBlockReferenceIds(true,true).Cast<ObjectId>().Where(id=>
                    tr.GetObject(id,OpenMode.ForRead) is BlockReference b&&b.OwnerId==db.CurrentSpaceId&&
                    !(b is MInsertBlock)&&Editable(tr,b)).ToArray();
                cache.Add(def.ObjectId,roots);
            }
            foreach(var root in roots)
            {
                var path=(ObjectId[])p.Path.Clone();
                path[0]=root;
                var copy=new LayerPick{Path=path,Ids=p.Ids,Layer=p.Layer};
                if(seen.Add(MemberKey(copy)))result.Add(copy);
            }
        }
        return result;
    }

    [CommandMethod("DELBLK",CommandFlags.Modal|CommandFlags.NoBlockEditor|CommandFlags.Redraw)]
    public void DeleteMembers()
    {
        var doc=App.DocumentManager.MdiActiveDocument;
        if(doc==null)return;
        var db=doc.Database;
        var ed=doc.Editor;
        try
        {
            var parents=ed.GetSelection(new PromptSelectionOptions{AllowDuplicates=false,
                MessageForAdding="\n选择要编辑的普通父块，回车确认："},
                new SelectionFilter(new[]{new TypedValue((int)DxfCode.Start,"INSERT")}));
            if(parents.Status!=PromptStatus.OK)return;
            var targets=new HashSet<ObjectId>(parents.Value.GetObjectIds());
            var groups=new List<List<LayerPick>>();
            var pending=new List<LayerPick>();
            bool sync=false;
            using(var preview=new BeamLayerPreview(db,ed))
            {
                while(true)
                {
                    var prompt=new JigPromptPointOptions($"\n块内删图元 · {(sync?"同步当前空间同名父块":"仅选中实例")} · {pending.Count} 个图元，点选增加，点空白处框选，Shift 框选取消 [框选(W)/撤回(U)/切换同名同步(S)] <回车删除>：")
                    {
                        Cursor=CursorType.EntitySelect,AppendKeywordsToMessage=false,
                        UserInputControls=UserInputControls.NullResponseAccepted|UserInputControls.Accept3dCoordinates|UserInputControls.DoNotUpdateLastPoint
                    };
                    prompt.Keywords.Add("W","W","框选(W)");
                    prompt.Keywords.Add("U","U","撤回(U)");
                    prompt.Keywords.Add("S","S","切换同名同步(S)");
                    var jig=new PickBoxJig(prompt);
                    var snap=App.GetSystemVariable("OSMODE");
                    PromptPointResult input;
                    bool shift;
                    try
                    {
                        App.SetSystemVariable("OSMODE",Convert.ToInt32(snap)|16384);
                        var drag=ed.Drag(jig);
                        if(jig.Input==null)return;
                        input=jig.Input;
                        if(input.Status==PromptStatus.OK&&drag.Status!=PromptStatus.OK)return;
                        shift=(Forms.Control.ModifierKeys&Forms.Keys.Shift)!=0;
                    }
                    finally{App.SetSystemVariable("OSMODE",snap);}
                    if(input.Status==PromptStatus.None)break;
                    if(input.Status!=PromptStatus.Keyword&&input.Status!=PromptStatus.OK)return;
                    string key=input.Status==PromptStatus.Keyword?input.StringResult:"";
                    if(key=="S")sync=!sync;
                    else if(key=="U"){if(groups.Count>0)groups.RemoveAt(groups.Count-1);}
                    else
                    {
                        var added=new List<LayerPick>();
                        bool subtract=shift&&key!="W";
                        var hit=key=="W"||subtract?null:ed.GetNestedEntity(new PromptNestedEntityOptions("\n点选块内图元："){
                            UseNonInteractivePickPoint=true,NonInteractivePickPoint=input.Value});
                        if(hit?.Status==PromptStatus.Cancel)return;
                        if(hit==null||hit.Status!=PromptStatus.OK)
                        {
                            var a=key=="W"?ed.GetPoint("\n框选块内图元，第一角点："):input;
                            if(a.Status!=PromptStatus.OK)return;
                            var b=ed.GetCorner(subtract?"\n框选取消，指定另一角点：":"\n框选增加，指定另一角点（向右全包，向左交叉）：",a.Value);
                            if(b.Status!=PromptStatus.OK)return;
                            using var view=ed.GetCurrentView();
                            var eye=Matrix3d.Rotation(-view.ViewTwist,view.ViewDirection,view.Target)
                                *Matrix3d.Displacement(view.Target-Point3d.Origin)*Matrix3d.PlaneToWorld(view.ViewDirection);
                            var toView=eye.Inverse();
                            var ucs=toView*ed.CurrentUserCoordinateSystem;
                            var first=a.Value.TransformBy(ucs);var last=b.Value.TransformBy(ucs);
                            if(Math.Abs(first.X-last.X)<1e-9||Math.Abs(first.Y-last.Y)<1e-9)continue;
                            using var tr=db.TransactionManager.StartOpenCloseTransaction();
                            bool Hit(LayerPick p)=>TouchesWindow(tr,p,toView,first,last,true);
                            if(!subtract)
                                added.AddRange(targets.SelectMany(root=>Inside(tr,new[]{root})).Where(Hit));
                            else
                            {
                                foreach(var group in groups)
                                    group.RemoveAll(p=>ExpandMembers(tr,db,new[]{p},sync).Any(Hit));
                                groups.RemoveAll(g=>g.Count==0);
                            }
                        }
                        else
                        {
                            var containers=hit.GetContainers()??Array.Empty<ObjectId>();
                            if(!containers.Any(targets.Contains)){ed.WriteMessage("\n请在已选父块中点选。");continue;}
                            using var tr=db.TransactionManager.StartOpenCloseTransaction();
                            try
                            {
                                var path=ResolvePath(tr,db.CurrentSpaceId,containers);
                                if(!targets.Contains(path[0]))continue;
                                foreach(var id in path)Definition(tr,id);
                                var entity=BeamPolylineGeometry.ResolvePickedEntity(tr,(Entity)tr.GetObject(hit.ObjectId,OpenMode.ForRead));
                                var layer=PickLayer(tr,path.Last(),entity.ObjectId);
                                if(layer.IsNull||!Editable(tr,entity))throw new InvalidOperationException("请点选可编辑的普通图元，保留属性和块参照。");
                                added.Add(new LayerPick{Path=path,Layer=layer,Ids=new[]{entity.ObjectId}});
                            }
                            catch(InvalidOperationException ex){ed.WriteMessage("\n"+ex.Message);continue;}
                        }
                        var seen=new HashSet<string>(pending.Select(MemberKey));
                        added.RemoveAll(p=>!seen.Add(MemberKey(p)));
                        if(added.Count>0)groups.Add(added);
                        else if(!subtract)ed.WriteMessage("\n未新增可删除的图元。");
                    }
                    using(var tr=db.TransactionManager.StartOpenCloseTransaction())
                        pending=ExpandMembers(tr,db,groups.SelectMany(g=>g),sync);
                    var desired=pending.ToDictionary(MemberKey,p=>p.Path.Concat(p.Ids).ToArray());
                    if(preview.SyncPaths(desired)!=desired.Count)
                        throw new InvalidOperationException("未能高亮全部目标，已取消。");
                }
            }
            if(pending.Count==0)return;
            int count=pending.Select(p=>p.Path[0]).Distinct().Count();
            if(sync&&Forms.MessageBox.Show($"将同步删除当前空间 {count} 个父块中的 {pending.Count} 个图元，是否继续？",
                "块内删图元",Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Warning,Forms.MessageBoxDefaultButton.Button2)!=Forms.DialogResult.Yes)return;
            EditMembers(db,pending,true);
            ed.Regen();
            ed.WriteMessage($"\n已从 {count} 个父块删除 {pending.Count} 个图元。U 可撤销整批。");
        }
        catch(System.Exception ex){ed.WriteMessage("\n块内删图元："+ex.Message);}
    }
}
