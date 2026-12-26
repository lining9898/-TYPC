using System;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace CadDrawingNumber;

// Reciprocal pointers are required. A copied flight must never rewrite the donor's sheet.
internal static class StairDetails
{
    const string Sheet="TYPC_STAIR_SHEET_1",Flight="TYPC_STAIR_SOURCE_1";
    static ObjectId Pointer(Transaction tr,BlockReference block,string key){
        if(block.ExtensionDictionary.IsNull)return ObjectId.Null;
        var dict=(DBDictionary)tr.GetObject(block.ExtensionDictionary,OpenMode.ForRead);
        if(!dict.Contains(key))return ObjectId.Null;
        var record=(Xrecord)tr.GetObject(dict.GetAt(key),OpenMode.ForRead);
        using var data=record.Data;
        if(data==null)return ObjectId.Null;
        var value=data.AsArray().FirstOrDefault();
        return value.TypeCode==(int)DxfCode.SoftPointerId&&value.Value is ObjectId id&&
            !id.IsNull&&id.IsValid&&!id.IsErased?id:ObjectId.Null;
    }
    static void Set(Transaction tr,BlockReference block,string key,ObjectId target){
        if(block.ExtensionDictionary.IsNull)block.CreateExtensionDictionary();
        var dict=(DBDictionary)tr.GetObject(block.ExtensionDictionary,OpenMode.ForWrite);
        Xrecord record;
        if(dict.Contains(key))record=(Xrecord)tr.GetObject(dict.GetAt(key),OpenMode.ForWrite);
        else{
            record=new Xrecord();dict.SetAt(key,record);tr.AddNewlyCreatedDBObject(record,true);
        }
        using var data=new ResultBuffer(new TypedValue((int)DxfCode.SoftPointerId,target));
        record.XlateReferences=true;record.Data=data;
    }
    internal static ObjectId Linked(Transaction tr,ObjectId source){
        if(source.IsNull||tr.GetObject(source,OpenMode.ForRead) is not BlockReference flight)return ObjectId.Null;
        var id=Pointer(tr,flight,Sheet);
        if(id.IsNull||id==source||tr.GetObject(id,OpenMode.ForRead) is not BlockReference detail)return ObjectId.Null;
        return Pointer(tr,detail,Flight)==source?id:ObjectId.Null;
    }
    internal static ObjectId Definition(Database db,Transaction tr,StairSheet sheet){
        var table=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
        var def=new BlockTableRecord{Name="*U",Origin=Point3d.Origin};
        table.Add(def);tr.AddNewlyCreatedDBObject(def,true);
        StairCommands.DrawNative(db,tr,sheet,Point3d.Origin,def);
        return def.ObjectId;
    }
    internal static BlockReference Insert(Database db,Transaction tr,ObjectId definition,Point3d at){
        var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
        var detail=new BlockReference(at,definition);
        space.AppendEntity(detail);tr.AddNewlyCreatedDBObject(detail,true);
        return detail;
    }
    internal static void RequireSymbols(StairSpec s){
        var missing=s.Parts.Where(p=>p.Model==null).SelectMany(p=>new[]{p.代号+"-PM",p.代号+"-LM"})
            .Distinct().Where(k=>!StairSymbols.Items.ContainsKey(k)).ToArray();
        if(missing.Length>0)throw new InvalidDataException(s.编号+" 需先载入外部埋件图块 "+string.Join("、",missing));
    }
    internal static ObjectId Create(Database db,ObjectId source,StairSpec s,Point3d at){
        if(source.IsNull)throw new InvalidDataException("请先选择已布置梯段");
        RequireSymbols(s);
        using var tr=db.TransactionManager.StartTransaction();
        if(!Linked(tr,source).IsNull)throw new InvalidDataException("该梯段已有对应详图，请使用更新梯段。");
        StairPlacement.Save(db,s,Point3d.Origin,0,source);
        var flight=(BlockReference)tr.GetObject(source,OpenMode.ForWrite);
        var detail=Insert(db,tr,Definition(db,tr,new StairSheet(s)),at);
        Set(tr,flight,Sheet,detail.ObjectId);Set(tr,detail,Flight,source);
        var id=detail.ObjectId;tr.Commit();return id;
    }
    internal static void Sync(Database db,Transaction tr,ObjectId source,StairSpec s){
        ObjectId id=Linked(tr,source);
        if(id.IsNull)return;
        RequireSymbols(s);
        var detail=(BlockReference)tr.GetObject(id,OpenMode.ForWrite);
        detail.BlockTableRecord=Definition(db,tr,new StairSheet(s));
        detail.RecordGraphicsModified(true);
    }
    internal static void Detach(Database db,ObjectId source){
        using var tr=db.TransactionManager.StartTransaction();
        var id=Linked(tr,source);
        if(id.IsNull)throw new InvalidDataException("所选梯段没有关联详图。");
        void Remove(ObjectId obj,string key){
            var block=(BlockReference)tr.GetObject(obj,OpenMode.ForRead);
            var dict=(DBDictionary)tr.GetObject(block.ExtensionDictionary,OpenMode.ForWrite);
            var record=tr.GetObject(dict.GetAt(key),OpenMode.ForWrite);
            dict.Remove(key);record.Erase();
        }
        Remove(source,Sheet);Remove(id,Flight);tr.Commit();
    }
}
