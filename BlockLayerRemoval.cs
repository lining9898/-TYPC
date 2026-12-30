using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Forms = System.Windows.Forms;
using App = Autodesk.AutoCAD.ApplicationServices.Application;

namespace CadDrawingNumber;

public sealed partial class BlockLayerRemoval
{
    sealed class LayerInfo
    {
        internal string Name = "";
        internal ObjectId Id;
        internal bool Locked;
        internal int Count, Nested, Attributes;
        public override string ToString() =>
            Name + "    ·    " + Count + " 个图元" + (Locked ? "    [锁定]" : "");
    }

    // In AutoCAD 2016 a converted non-default instance can keep a stale
    // IsDynamicBlock flag even after it references a named static record.
    static bool IsDynamic(Transaction tr,BlockReference br)
    {
        var record=(BlockTableRecord)tr.GetObject(br.BlockTableRecord,OpenMode.ForRead);
        return record.IsDynamicBlock || (record.IsAnonymous && br.IsDynamicBlock);
    }

    static BlockTableRecord Definition(Transaction tr, ObjectId id, bool allowDynamic=false, bool deleteMember=false)
    {
        var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
        if (br == null) throw new InvalidOperationException("点选路径含非图块对象，请重新选择。");
        if (br is MInsertBlock) throw new InvalidOperationException("这是多重插入块（MINSERT），暂不支持。");
        var def = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
        if (def.IsDependent || def.IsFromExternalReference || def.IsFromOverlayReference)
            throw new InvalidOperationException($"“{def.Name}”属于外部参照，已跳过。未修改参照源文件。");
        if (def.IsLayout)throw new InvalidOperationException("不处理布局块。");
        if (IsDynamic(tr,br) && !allowDynamic)
            throw new InvalidOperationException("动态块仅支持 BLDL 点选取层，确认后可转静态副本。");
        // Only ordinary INSERTs backed by static user or hatch-line definitions.
        // Table/dimension-generated graphics must stay under their owner's control.
        if (def.IsAnonymous && !(allowDynamic && br.IsDynamicBlock) &&
            !(deleteMember && br.GetType()==typeof(BlockReference) &&
              (def.Name.StartsWith("*U",StringComparison.OrdinalIgnoreCase)||
               def.Name.StartsWith("*X",StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException($"“{def.Name}”是未支持的匿名块，已跳过。");
        var layer = (LayerTableRecord)tr.GetObject(br.LayerId, OpenMode.ForRead);
        if (layer.IsLocked) throw new InvalidOperationException("所选块所在图层已锁定。");
        return def;
    }

    static LayerInfo[] Layers(Transaction tr, BlockTableRecord def)
    {
        var layers = new Dictionary<ObjectId, LayerInfo>();
        foreach (ObjectId id in def)
        {
            var e = (Entity)tr.GetObject(id, OpenMode.ForRead);
            if (!layers.TryGetValue(e.LayerId, out var item))
            {
                var layer = (LayerTableRecord)tr.GetObject(e.LayerId, OpenMode.ForRead);
                layers[e.LayerId] = item = new LayerInfo { Name = layer.Name, Id = e.LayerId, Locked = layer.IsLocked };
            }
            if (e is AttributeDefinition) item.Attributes++;
            else
            {
                item.Count++;
                if (e is BlockReference) item.Nested++;
            }
        }
        return layers.Values.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal static ObjectId PickLayer(Transaction tr, ObjectId block, ObjectId hit)
    {
        return MemberLayer(tr,Definition(tr,block,true),hit);
    }

    static (ObjectId[] Path,ObjectId Member) ResolveMemberHit(Transaction tr,ObjectId space,
        HashSet<ObjectId> targets,ObjectId[] containers,ObjectId hit,bool deleteMember)
    {
        bool Local(ObjectId id)=>!id.IsNull&&id.Database==space.Database&&id.IsValid&&!id.IsErased;
        if(!Local(hit)||containers.Any(id=>!Local(id)))
            throw new InvalidOperationException("点选对象来自外部参照或已失效，请重新点选。");
        DBObject Read(ObjectId id)=>tr.GetObject(id,OpenMode.ForRead);
        if(Read(hit) is AttributeReference or AttributeDefinition)
            throw new InvalidOperationException("保留块属性，请点选块内其他图元。");
        // A legacy polyline vertex can be returned without its polyline
        // in GetContainers. The parent entity carries the actual layer.
        if(Read(hit) is Vertex2d or PolylineVertex3d)
        {
            var owner=Read(hit).OwnerId;
            if(Local(owner)&&Read(owner) is Polyline2d or Polyline3d)hit=owner;
        }
        ObjectId? DefinitionOf(ObjectId id)=>Read(id) is BlockReference
            ?Definition(tr,id,allowDynamic:!deleteMember,deleteMember:deleteMember).ObjectId:null;
        return BlockLayerPath.Resolve(space,targets,containers,hit,id=>Read(id).OwnerId,DefinitionOf);
    }

    static ObjectId MemberLayer(Transaction tr,BlockTableRecord def,ObjectId hit)
    {
        var entity = tr.GetObject(hit, OpenMode.ForRead) as Entity;
        if (entity == null || entity.OwnerId != def.ObjectId || entity is AttributeReference ||
            entity is AttributeDefinition || entity is BlockReference) return ObjectId.Null;
        return entity.LayerId;
    }

    // Resolve by ownership, independent of the order returned by GetContainers.
    internal static ObjectId[] ResolvePath(Transaction tr, ObjectId space, ObjectId[] containers)
        =>ResolveSelectionPath(tr,space,containers,false);

    static ObjectId[] ResolveSelectionPath(Transaction tr,ObjectId space,ObjectId[] containers,bool deleteMember)
    {
        var remaining = containers.ToList();
        var path = new List<ObjectId>();
        var owner = space;
        while (remaining.Count > 0)
        {
            int index = remaining.FindIndex(id => id.Database == space.Database &&
                tr.GetObject(id, OpenMode.ForRead).OwnerId == owner);
            if (index < 0) throw new InvalidOperationException("无法确认嵌套路径，请选择当前空间中的普通静态块。");
            var id = remaining[index];
            remaining.RemoveAt(index);
            owner = Definition(tr,id,allowDynamic:!deleteMember,deleteMember:deleteMember).ObjectId;
            path.Add(id);
        }
        return path.ToArray();
    }

    [CommandMethod("BLDL", CommandFlags.Modal | CommandFlags.NoBlockEditor)]
    public void Run() => SelectInside(false);

    [CommandMethod("SUBBLK", CommandFlags.Modal | CommandFlags.NoBlockEditor | CommandFlags.Redraw)]
    public void Subtract() => SelectInside(true);

    [CommandMethod("SUBBLOCK", CommandFlags.Modal | CommandFlags.NoBlockEditor | CommandFlags.Redraw)]
    public void SubtractBlock() => SelectInside(true,true);

    static ObjectId ChildLayer(Transaction tr,ObjectId parent,ObjectId child)
    {
        var def=Definition(tr,parent);
        if(tr.GetObject(child,OpenMode.ForRead) is not BlockReference br||
            br.OwnerId!=def.ObjectId||!Editable(tr,br))return ObjectId.Null;
        Definition(tr,child);
        return br.LayerId;
    }

    // A native entity-selection cursor, while still allowing the first Shift
    // corner to fall in empty space. WindowPreview draws the rectangle after the first pick.
    sealed class PickBoxJig : DrawJig
    {
        readonly JigPromptPointOptions options;
        internal PromptPointResult? Input { get; private set; }

        internal PickBoxJig(JigPromptPointOptions options) => this.options=options;

        protected override SamplerStatus Sampler(JigPrompts prompts)
        {
            Input=prompts.AcquirePoint(options);
            return Input.Status==PromptStatus.OK ? SamplerStatus.OK : SamplerStatus.Cancel;
        }

        protected override bool WorldDraw(Autodesk.AutoCAD.GraphicsInterface.WorldDraw draw) => true;
    }

    // Only direct references in the current space can be added to the selection.
    // For dynamic blocks look up all representations of the same authoring definition.
    internal static HashSet<ObjectId> SameNameParents(Transaction tr,Database db,HashSet<ObjectId> selected)
    {
        var result=new HashSet<ObjectId>();
        var seen=new HashSet<ObjectId>();
        foreach(var id in selected)
        {
            var block=(BlockReference)tr.GetObject(id,OpenMode.ForRead);
            var key=IsDynamic(tr,block)?block.DynamicBlockTableRecord:block.BlockTableRecord;
            if(key.IsNull||!seen.Add(key))continue;
            var source=(BlockTableRecord)tr.GetObject(key,OpenMode.ForRead);
            var defs=new List<ObjectId>{key};
            if(source.IsDynamicBlock)defs.AddRange(source.GetAnonymousBlockIds().Cast<ObjectId>());
            foreach(var defId in defs)
            {
                var def=(BlockTableRecord)tr.GetObject(defId,OpenMode.ForRead);
                foreach(ObjectId candidate in def.GetBlockReferenceIds(true,true))
                {
                    if(candidate.IsErased||tr.GetObject(candidate,OpenMode.ForRead) is not BlockReference br||
                       br.OwnerId!=db.CurrentSpaceId||br.GetType()!=typeof(BlockReference)||!Editable(tr,br))continue;
                    if((IsDynamic(tr,br)?br.DynamicBlockTableRecord:br.BlockTableRecord)!=key)continue;
                    result.Add(candidate);
                }
            }
        }
        result.UnionWith(selected);
        return result;
    }

    static void SelectInside(bool extract,bool blocks=false)
    {
        var doc = App.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        Editor ed = doc.Editor;
        try
        {
            var db = doc.Database;
            PromptSelectionResult selection;
            var pickAdd=App.GetSystemVariable("PICKADD");
            bool adjust=Convert.ToInt32(pickAdd)==0;
            try
            {
                if(adjust)App.SetSystemVariable("PICKADD",1);
                selection = ed.GetSelection(new PromptSelectionOptions {
                MessageForAdding = "\n选择父块，Shift 框选取消，空格或回车确认：",
                AllowDuplicates = false
            }, new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start,"INSERT") }));
            }
            finally { if(adjust)App.SetSystemVariable("PICKADD",pickAdd); }
            if (selection.Status != PromptStatus.OK) return;
            var manual=new HashSet<ObjectId>(selection.Value.GetObjectIds());
            var expanded=manual;
            bool allParents=false;
            if(!extract)
            {
                using(var tr=db.TransactionManager.StartOpenCloseTransaction())
                {
                    foreach(var id in manual.ToArray())
                    {
                        try{
                            Definition(tr,id,allowDynamic:true);
                            var block=(BlockReference)tr.GetObject(id,OpenMode.ForRead);
                            if(block.OwnerId!=db.CurrentSpaceId||!Editable(tr,block))
                                throw new InvalidOperationException("已跳过不可见或不在当前空间的父块。");
                        }
                        catch(InvalidOperationException ex){manual.Remove(id);ed.WriteMessage("\n"+ex.Message);}
                    }
                    expanded=SameNameParents(tr,db,manual);
                }
                if(expanded.Count>manual.Count)
                {
                    var options=new PromptKeywordOptions(
                        $"\n手选 {manual.Count} 个，扩选后共 {expanded.Count} 个。是否选择当前空间内所有同名父块？[是(Y)/否(N)] <否>：")
                        {AllowNone=true,AppendKeywordsToMessage=false};
                    options.Keywords.Add("Y","Y","是(Y)");
                    options.Keywords.Add("N","N","否(N)");
                    var answer=ed.GetKeywords(options);
                    if(answer.Status!=PromptStatus.OK&&answer.Status!=PromptStatus.None)return;
                    allParents=answer.Status==PromptStatus.OK&&answer.StringResult=="Y";
                }
            }
            var targets=allParents?expanded:manual;
            if(targets.Count==0)return;
            var groups = new List<List<LayerPick>>();
            string member=blocks?"一级子块":"图元";
            if(blocks)ed.WriteMessage("\n点选子块内部图元，整体移出所选父块下的第一级子块，保留内部嵌套。");
            else if(extract)ed.WriteMessage($"\n已选 {targets.Count} 个父块。点选需要移到块外的图元，按原位置生成独立对象，仅修改点中的实例。");
            else ed.WriteMessage($"\n已选 {targets.Count} 个块。点选取层，范围包含已选父块及全部可编辑子块，不限块名。保留属性和子块参照。");
            bool canExpand=expanded.Count>manual.Count;
            using (var preview = new BeamLayerPreview(db,ed))
            {
                void RefreshPreview()
                {
                    var desired=new Dictionary<string,ObjectId[]>();
                    if(allParents&&groups.Count==0)
                        foreach(var id in targets)desired.Add(id.Handle.ToString(),new[]{id});
                    foreach(var group in groups.SelectMany(g=>g))
                        foreach(var id in group.Ids){
                            var full=group.Path.Concat(new[]{id}).ToArray();
                            desired.Add(BeamLayerPreview.PathKey(full),full);
                        }
                    if(preview.SyncPaths(desired)!=desired.Count)
                        throw new InvalidOperationException("部分图元无法高亮，已取消本次操作。");
                }
                if(allParents)RefreshPreview();
                while (true)
                {
                    string scope=allParents?"全部同名":"仅手选";
                    string toggle=canExpand?"/切换同名父块(S)":"";
                    var prompt = new JigPromptPointOptions(extract
                        ? $"\n已选 {groups.Count} 个{member}。点选增加，Shift 框选取消 [撤回(U)] <空格或回车移出>："
                        : $"\n{scope} {targets.Count} 个父块 · 已选 {groups.Count} 层，共 {groups.SelectMany(g=>g).Sum(x=>x.Ids.Length)} 个图元。点选取层，Shift 框选取消整层 [撤回(U)/图层列表(L){toggle}] <空格或回车确认删除>：")
                    {
                        Cursor=CursorType.EntitySelect,
                        AppendKeywordsToMessage=false,
                        UserInputControls=UserInputControls.NullResponseAccepted |
                            UserInputControls.Accept3dCoordinates | UserInputControls.DoNotUpdateLastPoint
                    };
                    prompt.Keywords.Add("U","U","撤回(U)");
                    if(!extract)prompt.Keywords.Add("L","L","图层列表(L)");
                    if(canExpand)prompt.Keywords.Add("S","S","切换同名父块(S)");
                    var jig=new PickBoxJig(prompt);
                    PromptPointResult input;
                    bool subtract;
                    var osmode=App.GetSystemVariable("OSMODE");
                    try
                    {
                        App.SetSystemVariable("OSMODE",Convert.ToInt32(osmode)|16384);
                        var drag=ed.Drag(jig);
                        if(jig.Input==null)return;
                        input=jig.Input;
                        // Esc may leave the last mouse-move sample in the jig.
                        if(input.Status==PromptStatus.OK && drag.Status!=PromptStatus.OK)return;
                        subtract=(Forms.Control.ModifierKeys & Forms.Keys.Shift)!=0;
                    }
                    finally { App.SetSystemVariable("OSMODE",osmode); }
                    if (input.Status==PromptStatus.None) break;
                    if (input.Status==PromptStatus.Keyword)
                    {
                        if(canExpand&&input.StringResult=="S")
                        {
                            allParents=!allParents;
                            targets=allParents?expanded:manual;
                            using(var read=db.TransactionManager.StartOpenCloseTransaction())
                                groups=groups.Select(g=>ScanLayer(read,targets,g[0].Layer)).Where(g=>g.Count>0).ToList();
                            ed.WriteMessage($"\n已切换为{(allParents?"全部同名":"仅手选")}，范围内有 {targets.Count} 个父块。");
                            RefreshPreview();
                            continue;
                        }
                        if (input.StringResult=="L")
                        {
                            if(groups.Count>0) { ed.WriteMessage("\n请先用 U 撤回已选图层，再使用列表模式。");continue; }
                            if(targets.Count!=1) { ed.WriteMessage("\n列表模式仅支持一个父块，请先切回手选并只选择一个块。");continue; }
                            ShowList(db,ed,new[]{targets.Single()});
                            return;
                        }
                        if (groups.Count>0) groups.RemoveAt(groups.Count-1);
                    }
                    else if(input.Status==PromptStatus.OK && subtract)
                    {
                        if(groups.Count==0){ed.WriteMessage("\n当前没有选中项。");continue;}
                        var startUcs=input.Value.TransformBy(ed.CurrentUserCoordinateSystem.Inverse());
                        var second=WindowPreview.Pick(ed, "\n指定取消范围的另一角点（向右全包，向左交叉）：",startUcs, screenAxes:true);
                        if(second.Status!=PromptStatus.OK)return;
                        using var view=ed.GetCurrentView();
                        var eye=Matrix3d.Rotation(-view.ViewTwist,view.ViewDirection,view.Target)
                            *Matrix3d.Displacement(view.Target-Point3d.Origin)
                            *Matrix3d.PlaneToWorld(view.ViewDirection);
                        var wcsToView=eye.Inverse();
                        var ucsToView=wcsToView*ed.CurrentUserCoordinateSystem;
                        var first=startUcs.TransformBy(ucsToView);
                        var last=second.Value.TransformBy(ucsToView);
                        if(Math.Abs(first.X-last.X)<1e-9||Math.Abs(first.Y-last.Y)<1e-9)continue;
                        using var read=db.TransactionManager.StartOpenCloseTransaction();
                        var removed=groups.RemoveAll(g=>g.Any(p=>TouchesWindow(read,p,wcsToView,first,last)));
                        string unit=extract?"个"+member:"个图层";
                        ed.WriteMessage($"\n已取消 {removed} {unit}，剩余 {groups.Count} {unit}。");
                    }
                    else if (input.Status==PromptStatus.OK)
                    {
                        var hit=ed.GetNestedEntity(new PromptNestedEntityOptions("\n点选块内图元："){
                            UseNonInteractivePickPoint=true,NonInteractivePickPoint=input.Value
                        });
                        if(hit.Status!=PromptStatus.OK){ed.WriteMessage("\n未点中图元，请重选。");continue;}
                        var containers=hit.GetContainers()??new ObjectId[0];
                        if (!containers.Any(targets.Contains)) {ed.WriteMessage("\n不属于已选图块，已忽略。");continue;}
                        try
                        {
                            using var read=db.TransactionManager.StartOpenCloseTransaction();
                            var (path,target)=extract
                                ?(ResolvePath(read,db.CurrentSpaceId,containers),hit.ObjectId)
                                :ResolveMemberHit(read,db.CurrentSpaceId,targets,containers,hit.ObjectId,deleteMember:false);
                            if(!targets.Contains(path[0]))continue;
                            if(blocks)
                            {
                                if(!BeamNestedLayer.FirstChild(path,out var child))
                                {
                                    if(read.GetObject(target,OpenMode.ForRead) is not BlockReference)
                                    {ed.WriteMessage("\n该图元直接属于父块，请点选子块内部。");continue;}
                                }
                                else target=child;
                                path=new[]{path[0]};
                            }
                            if(extract)foreach(var id in path)Definition(read,id);
                            var layer=blocks?ChildLayer(read,path[0],target):PickLayer(read,path.Last(),target);
                            if(blocks&&layer.IsNull){ed.WriteMessage("\n未找到可编辑的一级子块。");continue;}
                            if(layer.IsNull){ ed.WriteMessage("\n请点选块内普通图元，属性不参与处理。");continue; }
                            if(extract)
                            {
                                if(groups.Any(g=>g[0].Ids[0]==target&&g[0].Path.SequenceEqual(path))){
                                    ed.WriteMessage($"\n此{member}已选。");continue;
                                }
                                if(((LayerTableRecord)read.GetObject(layer,OpenMode.ForRead)).IsLocked){
                                    ed.WriteMessage("\n该图元所在图层已锁定。");continue;
                                }
                                groups.Add(new List<LayerPick>{new LayerPick{Path=path,Layer=layer,Ids=new[]{target}}});
                            }
                            else
                            {
                                if(groups.Any(g=>g[0].Layer==layer)){
                                    ed.WriteMessage("\n该图层已覆盖全部已选父块，无需重复点选。");continue;
                                }
                                var matches=CollectMatches(read,targets,path,layer,target);
                                if(target!=hit.ObjectId)
                                    ed.WriteMessage($"\n已按所属图元 {target.ObjectClass.DxfName} 取层。");
                                ed.WriteMessage($"\n{matches[0].Name}，匹配 {matches.Count} 个块，新增 {matches.Sum(m=>m.Ids.Length)} 个图元。");
                                groups.Add(matches);
                            }
                        }
                        catch(InvalidOperationException e){ed.WriteMessage("\n"+e.Message);continue;}
                        catch(Autodesk.AutoCAD.Runtime.Exception e) when(!extract&&e.ErrorStatus!=ErrorStatus.UserBreak)
                        {
                            ed.WriteMessage($"\n无法读取点选对象（{e.ErrorStatus}），请重新点选。");
                            continue;
                        }
                    }
                    else return;
                    RefreshPreview();
                }
            }
            if(groups.Count==0)return;
            if(extract)
            {
                var picks=groups.Select(g=>g[0]).ToList();
                var moved=blocks?EditMembers(db,picks,false,true):Extract(db,picks);
                ed.Regen();
                ed.SetImpliedSelection(moved);
                ed.WriteMessage($"\n已原位移出 {moved.Length} 个{member}，其他实例不变。U 可撤销整批。");
                return;
            }
            var pending=groups.SelectMany(g=>g).ToList();
            int dynamicCount;
            using(var inspect=db.TransactionManager.StartOpenCloseTransaction())
                dynamicCount=DynamicPaths(inspect,pending).Count;
            if(dynamicCount==0)RemoveScope(db,pending,allParents);
            else
            {
                var confirm=new PromptKeywordOptions(
                    $"\n涉及 {dynamicCount} 个动态块实例。按当前形态转为独立静态块后删层，失去动态夹点和参数。是否继续 [转静态(S)/取消(C)] <取消>：")
                    {AllowNone=true,AppendKeywordsToMessage=false};
                confirm.Keywords.Add("S","S","转静态(S)");
                confirm.Keywords.Add("C","C","取消(C)");
                var answer=ed.GetKeywords(confirm);
                if(answer.Status!=PromptStatus.OK||answer.StringResult!="S")return;
                RemoveWithConversion(db,pending);
            }
            ed.Regen();
            ed.WriteMessage($"\n已清理 {pending.Select(p=>p.Path[0]).Distinct().Count()} 个父块中的 {groups.Count} 层，共删除 {groups.SelectMany(g=>g).Sum(x=>x.Ids.Length)} 个图元。U 可撤销整批。");
        }
        catch(System.Exception ex){ed.WriteMessage((blocks?"\n图块减块：":extract?"\n图元减块：":"\n块内删图层：")+ex.Message);}
    }

    internal static ObjectId[] Extract(Database db,List<LayerPick> picks)=>EditMembers(db,picks,false);

    static ObjectId[] EditMembers(Database db,List<LayerPick> picks,bool deleteOnly,bool blocks=false)
    {
        using var tr=db.TransactionManager.StartTransaction();
        var result=new List<ObjectId>();
        var paths=new HashSet<string>();
        var validated=new HashSet<string>();
        var live=new List<LayerPick>(picks.Count);
        // Validate every path before changing any shared definition.
        foreach(var pick in picks)
        {
            if(pick.Path.Length==0||pick.Ids.Length!=1)
                throw new InvalidOperationException("目标路径无效，已取消。");
            if(validated.Add(BeamLayerPreview.PathKey(pick.Path))&&
                !ResolveSelectionPath(tr,db.CurrentSpaceId,pick.Path,deleteOnly).SequenceEqual(pick.Path))
                throw new InvalidOperationException("嵌套路径发生变化，已取消。");
            // A drawing reactor may already have removed a previewed leaf. Never
            // substitute another member or ignore a changed/locked parent.
            if(deleteOnly&&pick.Ids[0].IsErased)continue;
            if((blocks?(pick.Path.Length!=1||ChildLayer(tr,pick.Path[0],pick.Ids[0])!=pick.Layer):
                    MemberLayer(tr,Definition(tr,pick.Path.Last(),allowDynamic:!deleteOnly,deleteMember:deleteOnly),pick.Ids[0])!=pick.Layer)||
                ((LayerTableRecord)tr.GetObject(pick.Layer,OpenMode.ForRead)).IsLocked)
                throw new InvalidOperationException("图元已变化或所在层已锁定，已取消。");
            if(!paths.Add(BeamLayerPreview.PathKey(pick.Path.Concat(pick.Ids).ToArray())))
                throw new InvalidOperationException("检测到重复图元，已取消。");
            live.Add(pick);
        }

        // Each selected occurrence can have a different set of members to remove.
        var isolated=new Dictionary<ObjectId,IdMapping?>();
        var suffixes=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        var erasePlan=new List<(ObjectId Id,ObjectId Owner,ObjectId Layer)>();
        foreach(var group in live.GroupBy(p=>BeamLayerPreview.PathKey(p.Path)))
        {
            IdMapping? mapping=null;
            var transform=Matrix3d.Identity;
            var inheritedLayer=db.LayerZero;
            var color=Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByLayer,256);
            var lineType=db.ByLayerLinetype;
            var weight=LineWeight.ByLayer;
            ObjectId mappingParent=ObjectId.Null;
            foreach(var original in group.First().Path)
            {
                var id=mapping==null?original:mapping[original].Value;
                mappingParent=id;
                if(!isolated.TryGetValue(id,out mapping))
                {
                    var def=Definition(tr,id,deleteMember:deleteOnly);
                    // Isolate even a single anonymous occurrence. Never edit the system record.
                    if(def.IsAnonymous||def.GetBlockReferenceIds(true,true).Cast<ObjectId>().Any(other=>other!=id))
                        mapping=Isolate(db,tr,id,def,suffixes);
                    isolated.Add(id,mapping);
                }
                var br=(BlockReference)tr.GetObject(id,OpenMode.ForWrite);
                if(deleteOnly){br.RecordGraphicsModified(true);continue;}
                transform=transform*br.BlockTransform;
                if(br.LayerId!=db.LayerZero)inheritedLayer=br.LayerId;
                if(!br.Color.IsByBlock)color=br.Color;
                if(br.LinetypeId!=db.ByBlockLinetype)lineType=br.LinetypeId;
                if(br.LineWeight!=LineWeight.ByBlock)weight=br.LineWeight;
                br.RecordGraphicsModified(true);
            }
            if(deleteOnly)
            {
                var owner=Definition(tr,mappingParent).ObjectId;
                foreach(var pick in group)
                {
                    var source=pick.Ids[0];
                    if(mapping!=null&&(!mapping.Contains(source)||!mapping[source].IsCloned))
                        throw new InvalidOperationException("未能定位独立副本中的图元，已取消。");
                    var target=mapping==null?source:mapping[source].Value;
                    erasePlan.Add((target,owner,pick.Layer));
                }
                continue;
            }
            var sources=group.Select(p=>mapping==null?p.Ids[0]:mapping[p.Ids[0]].Value).ToArray();
            var clones=new IdMapping();
            db.DeepCloneObjects(new ObjectIdCollection(sources),db.CurrentSpaceId,clones,false);
            foreach(var id in sources)
            {
                if(!clones.Contains(id)||!clones[id].IsCloned||clones[id].Value==id)
                    throw new InvalidOperationException("无法安全移出图元，整批取消。");
                var entity=(Entity)tr.GetObject(clones[id].Value,OpenMode.ForWrite);
                if(entity.OwnerId!=db.CurrentSpaceId)throw new InvalidOperationException("图元复制失败，整批取消。");
                if(entity.LayerId==db.LayerZero)entity.LayerId=inheritedLayer;
                if(entity.Color.IsByBlock)entity.Color=color;
                if(entity.LinetypeId==db.ByBlockLinetype)entity.LinetypeId=lineType;
                if(entity.LineWeight==LineWeight.ByBlock)entity.LineWeight=weight;
                try { entity.TransformBy(transform); }
                catch(Autodesk.AutoCAD.Runtime.Exception ex){
                    throw new InvalidOperationException("该图元无法按当前块变换原位移出，整批取消。"+ex.Message);
                }
                if(blocks)
                {
                    var original=(BlockReference)tr.GetObject(id,OpenMode.ForRead);
                    if(entity is not BlockReference copy||copy.BlockTableRecord!=original.BlockTableRecord||
                        copy.AttributeCollection.Count!=original.AttributeCollection.Count||
                        copy.Position.DistanceTo(original.Position.TransformBy(transform))>1e-5)
                        throw new InvalidOperationException("子块位置或属性校验失败，整批取消。");
                }
                result.Add(entity.ObjectId);
            }
            foreach(var id in sources)tr.GetObject(id,OpenMode.ForWrite).Erase();
        }
        // Complete all DeepCloneObjects calls while the source definitions are
        // intact. A later nested occurrence must never clone a half-erased block.
        if(deleteOnly)ErasePlannedMembers(tr,erasePlan,result);
        tr.Commit();
        return result.ToArray();
    }

    internal static bool TouchesWindow(Transaction tr,LayerPick pick,Matrix3d worldToView,Point3d first,Point3d last,bool strict=false)
    {
        var transform=worldToView;
        foreach(var id in pick.Path)
            transform=transform*((BlockReference)tr.GetObject(id,OpenMode.ForRead)).BlockTransform;
        double left=Math.Min(first.X,last.X),right=Math.Max(first.X,last.X);
        double bottom=Math.Min(first.Y,last.Y),top=Math.Max(first.Y,last.Y);
        bool crossing=first.X>last.X;
        using var box=new Polyline(4);
        box.AddVertexAt(0,new Point2d(left,bottom),0,0,0);
        box.AddVertexAt(1,new Point2d(right,bottom),0,0,0);
        box.AddVertexAt(2,new Point2d(right,top),0,0,0);
        box.AddVertexAt(3,new Point2d(left,top),0,0,0);
        box.Closed=true;
        using var plane=new Plane(Point3d.Origin,Vector3d.ZAxis);
        foreach(var id in pick.Ids)
        {
            var source=(Entity)tr.GetObject(id,OpenMode.ForRead);
            if(!source.Bounds.HasValue)continue;
            var ext=source.GeometricExtents;
            ext.TransformBy(transform);
            bool Outside(Extents3d b)=>b.MaxPoint.X<left||b.MinPoint.X>right||b.MaxPoint.Y<bottom||b.MinPoint.Y>top;
            bool Inside(Extents3d b)=>b.MinPoint.X>=left&&b.MaxPoint.X<=right&&b.MinPoint.Y>=bottom&&b.MaxPoint.Y<=top;
            if(Outside(ext))continue;
            if(Inside(ext))return true;
            try
            {
                using var copy=source.GetTransformedCopy(transform);
                var bounds=copy.GeometricExtents;
                if(Outside(bounds))continue;
                if(Inside(bounds))return true;
                if(!crossing)continue;
                if(!(copy is Curve curve))return true;
                using var intersections=new Point3dCollection();
                curve.IntersectWith(box,Intersect.OnBothOperands,plane,intersections,IntPtr.Zero,IntPtr.Zero);
                if(intersections.Count>0)return true;
            }
            catch(Autodesk.AutoCAD.Runtime.Exception)
            {
                // Some proxy objects cannot be transformed or intersected.
                if(crossing&&!strict)return true;
            }
        }
        return false;
    }

    internal sealed class LayerPick
    {
        internal ObjectId[] Path=Array.Empty<ObjectId>(), Ids=Array.Empty<ObjectId>();
        internal ObjectId Layer;
        internal string Name="";
    }

    internal static LayerPick Collect(Transaction tr,ObjectId[] path,ObjectId layer)
    {
        var record=(LayerTableRecord)tr.GetObject(layer,OpenMode.ForRead);
        if(record.IsLocked)throw new InvalidOperationException("目标图层已锁定。");
        var def=Definition(tr,path.Last());
        var ids=def.Cast<ObjectId>().Where(id=>tr.GetObject(id,OpenMode.ForRead) is Entity e &&
            e.Visible && e.LayerId==layer && !(e is BlockReference) && !(e is AttributeDefinition) && !(e is AttributeReference)).ToArray();
        if(ids.Length==0)throw new InvalidOperationException("没有可删除的普通图元。");
        return new LayerPick{Path=path,Layer=layer,Ids=ids,Name=def.Name+" / "+record.Name};
    }

    // Cache geometry by definition, but retain every insertion path for highlighting
    // and copy-on-write. A missing layer in an ancestor must not stop traversal.
    internal static List<LayerPick> CollectMatches(Transaction tr, HashSet<ObjectId> roots,
        ObjectId[] path, ObjectId layer,ObjectId member)
    {
        if(path.Length==0 || !roots.Contains(path[0]))
            throw new InvalidOperationException("点选位置不在已选范围。");
        var result=ScanLayer(tr,roots,layer);
        if(!result.Any(m=>m.Path.SequenceEqual(path)&&m.Ids.Contains(member)))
            throw new InvalidOperationException("未能确认点选位置，已取消此次取层。");
        return result;
    }

    static List<LayerPick> ScanLayer(Transaction tr,HashSet<ObjectId> roots,ObjectId layer)
    {
        var record=(LayerTableRecord)tr.GetObject(layer,OpenMode.ForRead);
        if(record.IsLocked)throw new InvalidOperationException("目标图层已锁定。");
        var result=new List<LayerPick>();
        var cache=new Dictionary<ObjectId,(ObjectId[] Children,ObjectId[] Matches)>();
        var stack=new Stack<(ObjectId Id,bool Leaving)>();
        var active=new HashSet<ObjectId>();
        var chain=new List<ObjectId>();
        int skipped=0;
        foreach(var root in roots)stack.Push((root,false));
        while(stack.Count>0)
        {
            var (id,leaving)=stack.Pop();
            if(leaving){
                active.Remove(id);
                chain.RemoveAt(chain.Count-1);
                continue;
            }
            BlockTableRecord def;
            try { def=Definition(tr,id,true); }
            catch(InvalidOperationException) { skipped++;continue; }
            if(!active.Add(def.ObjectId))throw new InvalidOperationException("检测到循环引用，已停止选层。");
            chain.Add(id);
            stack.Push((def.ObjectId,true));
            if(!cache.TryGetValue(def.ObjectId,out var content))
            {
                var children=new List<ObjectId>();
                var matches=new List<ObjectId>();
                foreach(ObjectId child in def)
                {
                    var obj=tr.GetObject(child,OpenMode.ForRead);
                    if(obj is Entity hidden && !hidden.Visible)continue;
                    if(obj is BlockReference)children.Add(child);
                    else if(obj is Entity e && e.LayerId==layer && !(e is AttributeDefinition) &&
                        !(e is AttributeReference))matches.Add(child);
                }
                content=(children.ToArray(),matches.ToArray());
                cache.Add(def.ObjectId,content);
            }
            if(content.Matches.Length>0)
                result.Add(new LayerPick{Path=chain.ToArray(),Layer=layer,Ids=content.Matches,Name=record.Name});
            foreach(var child in content.Children)stack.Push((child,false));
        }
        if(skipped>0&&result.Count>0)result[0].Name+=$"（跳过 {skipped} 个锁定或不支持的块）";
        return result;
    }

    static List<ObjectId[]> DynamicPaths(Transaction tr,List<LayerPick> picks)
    {
        var found=new Dictionary<string,ObjectId[]>();
        foreach(var p in picks)
            for(int i=0;i<p.Path.Length;i++)
                if(IsDynamic(tr,(BlockReference)tr.GetObject(p.Path[i],OpenMode.ForRead)))
                {
                    var prefix=p.Path.Take(i+1).ToArray();
                    found[BeamLayerPreview.PathKey(prefix)]=prefix;
                }
        return found.Values.ToList();
    }

    // Conversion changes entity IDs. Re-scan only the approved roots and layers,
    // and abort the entire transaction if the preview no longer matches.
    static string[] Signature(Transaction tr,List<LayerPick> picks)
    {
        var rows=new List<string>();
        foreach(var p in picks)
        {
            var m=Matrix3d.Identity;
            foreach(var i in p.Path)m=m*((BlockReference)tr.GetObject(i,OpenMode.ForRead)).BlockTransform;
            foreach(var id in p.Ids)
            {
                var e=(Entity)tr.GetObject(id,OpenMode.ForRead);
                var ext=e.GeometricExtents;
                ext.TransformBy(m);
                var a=ext.MinPoint;var b=ext.MaxPoint;
                rows.Add($"{p.Path[0].Handle}/{p.Layer.Handle}/{id.ObjectClass.DxfName}/{a.X:F5}/{a.Y:F5}/{a.Z:F5}/{b.X:F5}/{b.Y:F5}/{b.Z:F5}");
            }
        }
        return rows.OrderBy(r=>r,StringComparer.Ordinal).ToArray();
    }

    internal static void RemoveWithConversion(Database db,List<LayerPick> picks)
    {
        using var tr=db.TransactionManager.StartTransaction();
        var before=Signature(tr,picks);
        var limits=picks.GroupBy(p=>p.Layer).ToDictionary(g=>g.Key,g=>new HashSet<ObjectId>(g.Select(p=>p.Path[0])));
        var paths=DynamicPaths(tr,picks);
        int remaining=paths.Count;
        while(paths.Count>0)
        {
            if(remaining--<=0)throw new InvalidOperationException("动态块范围已变化，已取消。");
            var path=paths.OrderBy(p=>p.Length).First();
            var id=path[0];
            for(int i=0;i<path.Length-1;i++)
            {
                var parent=Definition(tr,id);
                var child=path[i+1];
                if(parent.GetBlockReferenceIds(true,true).Cast<ObjectId>().Any(other=>other!=id))
                    child=Isolate(db,tr,id,parent)[child].Value;
                id=child;
            }
            Definition(tr,id,true);
            var br=(BlockReference)tr.GetObject(id,OpenMode.ForWrite);
            if(!IsDynamic(tr,br))throw new InvalidOperationException("动态块已变化，已取消。");
            var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
            var name="TYPC_STATIC_"+id.Handle;
            while(table.Has(name))name+="_";
            br.ConvertToStaticBlock(name);
            br.RecordGraphicsModified(true);
            picks=limits.SelectMany(kv=>ScanLayer(tr,kv.Value,kv.Key)).ToList();
            if(!before.SequenceEqual(Signature(tr,picks)))
                throw new InvalidOperationException("转换后图元与高亮预览不一致，已回滚。");
            paths=DynamicPaths(tr,picks);
        }
        RemoveBatch(db,picks);
        tr.Commit();
    }

    internal static void RemoveBatch(Database db,List<LayerPick> picks)=>RemoveScope(db,picks,false);

    static void RemoveScope(Database db,List<LayerPick> picks,bool allParents)
    {
        using var tr=db.TransactionManager.StartTransaction();
        foreach(var p in picks)
        {
            foreach(var id in p.Path)Definition(tr,id);
            if(!ResolvePath(tr,db.CurrentSpaceId,p.Path).SequenceEqual(p.Path)||
               !Collect(tr,p.Path,p.Layer).Ids.SequenceEqual(p.Ids))
                throw new InvalidOperationException("预览后图块发生变化，已取消。");
        }
        // Cache each isolated insertion, not its shared definition. Sibling selections
        // then follow the same cloned parent without invalidating the original paths.
        var maps=new Dictionary<ObjectId,IdMapping?>();
        // All selected occurrences of a nested definition share the edited copy.
        // Keeping them linked also lets subsequent BLDL runs match them again.
        var nested=new Dictionary<ObjectId,(ObjectId Definition,IdMapping? Mapping)>();
        // All-name mode applied the same layer set to every selected parent.
        // Keep these linked, but never include an unselected reference in the edit.
        var parents=new Dictionary<ObjectId,(ObjectId Definition,IdMapping? Mapping)>();
        var selectedRoots=new HashSet<ObjectId>(picks.Select(p=>p.Path[0]));
        var erased=new HashSet<ObjectId>();
        foreach(var p in picks)
        {
            IdMapping? map=null;
            for(int depth=0;depth<p.Path.Length;depth++)
            {
                var original=p.Path[depth];
                var id=map==null?original:map[original].Value;
                if(maps.TryGetValue(id,out map))continue;
                var def=Definition(tr,id);
                var cache=depth>0?nested:parents;
                if((depth>0||allParents)&&cache.TryGetValue(def.ObjectId,out var shared))
                {
                    var br=(BlockReference)tr.GetObject(id,OpenMode.ForWrite);
                    if(br.BlockTableRecord!=shared.Definition)br.BlockTableRecord=shared.Definition;
                    map=shared.Mapping;
                }
                else
                {
                    if(def.GetBlockReferenceIds(true,true).Cast<ObjectId>().Any(other=>
                        other!=id&&(depth>0||!allParents||!selectedRoots.Contains(other))))
                        map=Isolate(db,tr,id,def);
                    if(depth>0||allParents)cache.Add(def.ObjectId,(Definition(tr,id).ObjectId,map));
                }
                maps.Add(id,map);
                ((BlockReference)tr.GetObject(id,OpenMode.ForWrite)).RecordGraphicsModified(true);
            }
            foreach(var original in p.Ids)
            {
                var id=map==null?original:map[original].Value;
                if(erased.Add(id))tr.GetObject(id,OpenMode.ForWrite).Erase();
            }
        }
        tr.Commit();
    }

    static void ShowList(Database db,Editor ed,ObjectId[] path)
    {
        try
        {
            string name;
            int refs;
            LayerInfo[] layers;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var def = Definition(tr, path.Last());
                name = string.Join(" → ", path.Select(id => Definition(tr,id).Name));
                refs = def.GetBlockReferenceIds(true, true).Count;
                layers = Layers(tr, def);
            }
            if (layers.Length == 0) { ed.WriteMessage("\n该块没有图元。"); return; }
            using var dialog = new Forms.Form {
                Text = "块内删图层  ·  " + name, ClientSize = new System.Drawing.Size(490, 435),
                Font = new System.Drawing.Font("Microsoft YaHei UI", 9),
                FormBorderStyle = Forms.FormBorderStyle.FixedDialog,
                StartPosition = Forms.FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false
            };
            var title = new Forms.Label { Left=16, Top=14, Width=458, Text="选择一个图层。只删除块内直接图元，保留图层定义和块外对象。" };
            var list = new Forms.ListBox { Left=16, Top=44, Width=458, Height=202, HorizontalScrollbar=true };
            list.Items.AddRange(layers);
            var all = new Forms.CheckBox { Left=16, Top=251, Width=458, Text=$"同步修改最内层块的全部引用（直接参照 {refs} 个，含其他父块内的引用）" };
            var info = new Forms.Label { Left=16, Top=284, Width=458, Height=92 };
            var ok = new Forms.Button { Left=224, Top=385, Width=146, Height=34, Enabled=false, DialogResult=Forms.DialogResult.OK, Text="删除所选层图元" };
            var cancel = new Forms.Button { Left=380, Top=385, Width=94, Height=34, Text="取消", DialogResult=Forms.DialogResult.Cancel };
            dialog.Controls.AddRange(new Forms.Control[]{title,list,all,info,ok,cancel});
            dialog.CancelButton=cancel;
            void Preview()
            {
                var item = list.SelectedItem as LayerInfo;
                ok.Enabled = item != null && !item.Locked && item.Count > 0;
                if (item == null) { info.Text="请在上方选择图层。"; return; }
                var scope = all.Checked ? "将修改共享块定义，所有引用都会变化。" :
                    path.Length > 1 ? "仅修改点中的子块实例，必要时沿路径生成独立块名。" :
                    refs > 1 ? "仅所选块生效，将为它生成独立块名。" : "仅修改这个块定义。";
                info.Text = (item.Locked ? "图层已锁定，不能删除。" : scope) +
                    $"\n删除 {item.Count} 个图元，保留 {item.Attributes} 个属性定义。" +
                    (item.Nested > 0 ? $"\n其中 {item.Nested} 个子块参照将整块移除，不修改子块定义。" : "\n不深入子块内部。") +
                    (layers.Sum(l=>l.Count+l.Attributes)==item.Count ? "\n注意：删除后块将为空。" : "");
            }
            list.SelectedIndexChanged += (_,_) => Preview();
            all.CheckedChanged += (_,_) => Preview();
            Preview();
            if (App.ShowModalDialog(dialog) != Forms.DialogResult.OK || list.SelectedItem is not LayerInfo choice) return;
            var result = RemovePath(db,path,choice.Id,all.Checked,choice.Count);
            ed.Regen();
            ed.WriteMessage($"\n图块 [{result}] 已删除图层 [{choice.Name}] 上的 {choice.Count} 个图元。可用 U 撤销。");
        }
        catch (System.Exception ex) { ed.WriteMessage("\n块内删图层：" + ex.Message); }
    }

    static IdMapping Isolate(Database db, Transaction tr, ObjectId selected, BlockTableRecord source,Dictionary<string,int>? suffixes=null)
    {
            var ids = source.Cast<ObjectId>().ToArray();
            var table = (BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
            int suffix=0;
            string name;
            var prefix = source.IsAnonymous?"TYPC_"+source.Name.TrimStart('*'):
                source.Name.Substring(0,Math.Min(220,source.Name.Length));
            if(suffixes!=null)suffixes.TryGetValue(prefix,out suffix);
            do { name=prefix+"_BLDL_"+(++suffix); } while (table.Has(name));
            if(suffixes!=null)suffixes[prefix]=suffix;
            var target = new BlockTableRecord {Name=name,Origin=source.Origin,Units=source.Units,
                Explodable=source.Explodable,BlockScaling=source.BlockScaling,Comments=source.Comments};
            table.Add(target);
            tr.AddNewlyCreatedDBObject(target,true);
            var map=new IdMapping();
            db.DeepCloneObjects(new ObjectIdCollection(ids),target.ObjectId,map,false);
            foreach(var id in ids)
                if(!map.Contains(id)||!map[id].IsCloned||map[id].Value==id)
                    throw new InvalidOperationException("无法安全复制图元，已取消。");
            var br=(BlockReference)tr.GetObject(selected,OpenMode.ForWrite);
            br.BlockTableRecord=target.ObjectId;
            br.RecordGraphicsModified(true);
            return map;
    }

    internal static string RemovePath(Database db,ObjectId[] path,ObjectId layer,bool all,int expected)
    {
        using var tr = db.TransactionManager.StartTransaction();
        if (path.Length == 0 || !ResolvePath(tr,db.CurrentSpaceId,path).SequenceEqual(path))
            throw new InvalidOperationException("嵌套路径已变化，请重新点选。");
        var selected = path[0];
        // A single child reference can have many visible instances through a shared parent.
        // Isolate from the outside in and follow the mapped child after each clone.
        for (int i=0; i<path.Length; i++)
        {
            var def = Definition(tr, selected);
            var next = i+1<path.Length ? path[i+1] : ObjectId.Null;
            if (!all && def.GetBlockReferenceIds(true,true).Cast<ObjectId>().Any(id=>id!=selected))
            {
                var map = Isolate(db,tr,selected,def);
                if (!next.IsNull) next=map[next].Value;
            }
            if (!next.IsNull) selected=next;
        }
        var source = Definition(tr,selected);
        if (((LayerTableRecord)tr.GetObject(layer,OpenMode.ForRead)).IsLocked)
            throw new InvalidOperationException("目标图层已锁定。");
        var ids = source.Cast<ObjectId>().ToArray();
        var remove = ids.Where(id => tr.GetObject(id,OpenMode.ForRead) is Entity e &&
            e.LayerId == layer && !(e is AttributeDefinition)).ToArray();
        if (remove.Length == 0 || remove.Length != expected)
            throw new InvalidOperationException("图块内容已变化，请重新选择。");
        var refs = source.GetBlockReferenceIds(true,true).Cast<ObjectId>().ToArray();
        if (!all && refs.Any(id=>id!=selected))
            throw new InvalidOperationException("未能隔离所选子块，已取消。");
        foreach(var id in remove)tr.GetObject(id,OpenMode.ForWrite).Erase();
        {
            foreach(var id in refs){
                var br=(BlockReference)tr.GetObject(id,OpenMode.ForRead);
                if(((LayerTableRecord)tr.GetObject(br.LayerId,OpenMode.ForRead)).IsLocked)
                    throw new InvalidOperationException("存在锁定图层上的同名块，已取消。可改用仅所选块。");
                ((BlockReference)tr.GetObject(id,OpenMode.ForWrite)).RecordGraphicsModified(true);
            }
        }
        var result=source.Name;
        tr.Commit();
        return result;
    }
}
