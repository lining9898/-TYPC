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
        try{def=Definition(tr,id,deleteMember:true);}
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

    static LayerPick PickDeletionMember(Transaction tr,ObjectId space,HashSet<ObjectId> targets,
        ObjectId[] containers,ObjectId hit)
    {
        var (path,member)=ResolveMemberHit(tr,space,targets,containers,hit,deleteMember:true);
        if(path.Length==0||path.Any(id=>!Editable(tr,(Entity)tr.GetObject(id,OpenMode.ForRead))))
            throw new InvalidOperationException("请选择可见且未锁定的父块及子块。");
        var layer=MemberLayer(tr,Definition(tr,path.Last(),deleteMember:true),member);
        if(layer.IsNull||!Editable(tr,(Entity)tr.GetObject(member,OpenMode.ForRead)))
            throw new InvalidOperationException("请点选可编辑的普通图元，保留属性和块参照。");
        return new LayerPick{Path=path,Layer=layer,Ids=new[]{member}};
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
            var def=Definition(tr,p.Path[0],deleteMember:true);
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

    static void ErasePlannedMembers(Transaction tr,
        List<(ObjectId Id,ObjectId Owner,ObjectId Layer)> plan,List<ObjectId> deleted)
    {
        var seen=new HashSet<ObjectId>();
        foreach(var item in plan)
        {
            var id=item.Id;
            if(!seen.Add(id))throw new InvalidOperationException("不同实例映射到同一图元，已取消。");
            if(id.IsErased)continue;
            try
            {
                var entity=(Entity)tr.GetObject(id,OpenMode.ForWrite);
                if(entity.OwnerId!=item.Owner||entity.LayerId!=item.Layer||!Editable(tr,entity)||
                   entity is BlockReference or AttributeDefinition or AttributeReference)
                    throw new InvalidOperationException("目标图元已变化，已取消整批。");
                entity.Erase();
                deleted.Add(id);
            }
            catch(Autodesk.AutoCAD.Runtime.Exception ex) when(ex.ErrorStatus==ErrorStatus.WasErased&&id.IsErased)
            {
                // An earlier erase can remove a dependent object in the same transaction.
            }
        }
        if(plan.Any(item=>!item.Id.IsErased))
            throw new InvalidOperationException("仍有目标图元未删除，已取消整批。");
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
            using(var read=db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach(var id in targets.ToArray())
                {
                    try{Definition(read,id,deleteMember:true);}
                    catch(InvalidOperationException ex){targets.Remove(id);ed.WriteMessage("\n"+ex.Message);}
                }
            }
            if(targets.Count==0)return;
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
                            var startUcs=key=="W"?a.Value:a.Value.TransformBy(ed.CurrentUserCoordinateSystem.Inverse());
                            var b=WindowPreview.Pick(ed, subtract?"\n框选取消，指定另一角点：":"\n框选增加，指定另一角点（向右全包，向左交叉）：",startUcs, screenAxes:true);
                            if(b.Status!=PromptStatus.OK)return;
                            using var view=ed.GetCurrentView();
                            var eye=Matrix3d.Rotation(-view.ViewTwist,view.ViewDirection,view.Target)
                                *Matrix3d.Displacement(view.Target-Point3d.Origin)*Matrix3d.PlaneToWorld(view.ViewDirection);
                            var toView=eye.Inverse();
                            var ucs=toView*ed.CurrentUserCoordinateSystem;
                            var first=startUcs.TransformBy(ucs);var last=b.Value.TransformBy(ucs);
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
                                var pick=PickDeletionMember(tr,db.CurrentSpaceId,targets,containers,hit.ObjectId);
                                if(pick.Ids[0]!=hit.ObjectId)
                                    ed.WriteMessage($"\n点中对象的一部分，将选中整个 {pick.Ids[0].ObjectClass.DxfName} 图元，请核对高亮。");
                                added.Add(pick);
                            }
                            catch(InvalidOperationException ex){ed.WriteMessage("\n"+ex.Message);continue;}
                            catch(Autodesk.AutoCAD.Runtime.Exception ex) when(ex.ErrorStatus!=ErrorStatus.UserBreak)
                            {
                                ed.WriteMessage($"\n无法读取点选对象（{ex.ErrorStatus}），请重新点选。");
                                continue;
                            }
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
            ed.WriteMessage($"\n正在处理 {count} 个父块中的 {pending.Count} 个图元…");
            var deleted=EditMembers(db,pending,true);
            int skipped=pending.Count-deleted.Length;
            ed.WriteMessage($"\n已删除 {deleted.Length} 个图元。"+(skipped>0?$"另有 {skipped} 个已删除，已跳过。":"")+
                (deleted.Length>0?"U 可撤销整批。":""));
            try{ed.Regen();}
            catch(Autodesk.AutoCAD.Runtime.Exception ex){ed.WriteMessage("\n删除已提交，显示刷新失败，请执行 REGEN。"+ex.Message);}
        }
        catch(System.Exception ex){ed.WriteMessage("\n块内删图元："+ex.Message);}
    }
}
