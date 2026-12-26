using System;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.EditorInput;
using App=Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace CadDrawingNumber;

internal static class StairPlacement
{
    const string Key="TYPC_STAIR_SPEC_1";
    static readonly XmlSerializer Serializer=new(typeof(StairSpec));

    internal static StairSpec Read(Transaction tr,ObjectId id)
    {
        var block=tr.GetObject(id,OpenMode.ForRead) as BlockReference;
        if(block!=null && !block.ExtensionDictionary.IsNull){
            var dict=(DBDictionary)tr.GetObject(block.ExtensionDictionary,OpenMode.ForRead);
            if(dict.Contains(Key)){
                var record=(Xrecord)tr.GetObject(dict.GetAt(Key),OpenMode.ForRead);
                using var data=record.Data;
                using var ms=new MemoryStream();
                foreach(TypedValue pair in data){
                    var chunk=(byte[])pair.Value;
                    if(ms.Length+chunk.Length>1000000)throw new InvalidDataException("楼梯记录过大");
                    ms.Write(chunk,0,chunk.Length);
                }
                ms.Position=0;
                using var xml=XmlReader.Create(ms,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1000000});
                var spec=(StairSpec)Serializer.Deserialize(xml);
                if(spec.Check()!="")throw new InvalidDataException(spec.Check());
                return spec;
            }
        }
        throw new InvalidDataException("请选择用 TYPC 布置的梯段块。普通侧面多段线请用识别功能。");
    }

    internal static ObjectId Save(Database db, StairSpec spec,Point3d origin,double rotation,ObjectId selected)
    {
        if(spec.Check()!="")throw new InvalidDataException(spec.Check());
        using var ms=new MemoryStream();
        Serializer.Serialize(ms,spec);
        if(ms.Length>1000000)throw new InvalidDataException("楼梯参数超过存储上限");
        using var tr=db.TransactionManager.StartTransaction();
        var bt=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForWrite);
        var def=new BlockTableRecord{Name="*U"};
        bt.Add(def);tr.AddNewlyCreatedDBObject(def,true);
        StairCommands.Draw(db,tr,new StairSheet(spec,-1),Point3d.Origin,def);
        BlockReference block;
        if(selected.IsNull){
            var owner=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
            block=new BlockReference(origin,def.ObjectId){Rotation=rotation};
            owner.AppendEntity(block);tr.AddNewlyCreatedDBObject(block,true);
            block.CreateExtensionDictionary();
        }else{
            Read(tr,selected);
            block=(BlockReference)tr.GetObject(selected,OpenMode.ForWrite);
            // Repoint only this instance so copied flights keep their own parameters.
            block.BlockTableRecord=def.ObjectId;
        }
        var dict=(DBDictionary)tr.GetObject(block.ExtensionDictionary,OpenMode.ForWrite);
        Xrecord record;
        if(dict.Contains(Key))record=(Xrecord)tr.GetObject(dict.GetAt(Key),OpenMode.ForWrite);
        else{
            record=new Xrecord();dict.SetAt(Key,record);tr.AddNewlyCreatedDBObject(record,true);
        }
        using var data=new ResultBuffer();
        ms.Position=0;
        while(ms.Position<ms.Length){
            var part=new byte[Math.Min(127,ms.Length-ms.Position)];
            ms.Read(part,0,part.Length);data.Add(new TypedValue((int)DxfCode.BinaryChunk,part));
        }
        record.Data=data;
        var id=block.ObjectId;
        if(!selected.IsNull)StairDetails.Sync(db,tr,id,spec);
        tr.Commit();
        return id;
    }
    internal static void Place(StairSpec spec,ObjectId selected){
        var doc=App.DocumentManager.MdiActiveDocument;
        var ed=doc.Editor;
        var origin=Point3d.Origin;
        double angle=0;
        if(selected.IsNull){
            var start=ed.GetPoint("\n点取顶端基点（不含挑出，梯段左边线）：");
            if(start.Status!=PromptStatus.OK)return;
            var end=ed.GetPoint(new PromptPointOptions("\n指定下行方向，回车沿当前 X 轴："){UseBasePoint=true,BasePoint=start.Value,AllowNone=true});
            if(end.Status!=PromptStatus.OK&&end.Status!=PromptStatus.None)return;
            var dir=(end.Status==PromptStatus.OK?end.Value-start.Value:Vector3d.XAxis).TransformBy(ed.CurrentUserCoordinateSystem);
            if(dir.X*dir.X+dir.Y*dir.Y<1e-8)throw new InvalidDataException("方向点不能与起点重合");
            angle=Math.Atan2(dir.Y,dir.X);
            origin=start.Value.TransformBy(ed.CurrentUserCoordinateSystem);
        }
        var id=Save(doc.Database,spec,origin,angle,selected);
        using var read=doc.Database.TransactionManager.StartOpenCloseTransaction();
        if(!StairDetails.Linked(read,id).IsNull)ed.WriteMessage("\n关联详图已在原位更新。");
        ed.WriteMessage("\n梯段 "+spec.编号+" 已保存。YZLT → 选取已布置梯段可修改或生成详图。");
    }
}

// Read only geometric primitives from a directory explicitly selected in this session.
internal static class StairSymbols
{
    internal static Dictionary<string,List<StairMark>> Items=new(StringComparer.OrdinalIgnoreCase);
    internal static void Load(string folder){
        var set=new Dictionary<string,List<StairMark>>(StringComparer.OrdinalIgnoreCase);
        foreach(var file in Directory.EnumerateFiles(folder,"*.dwg")){
            string name=Path.GetFileNameWithoutExtension(file);
            if(!name.EndsWith("-PM",StringComparison.OrdinalIgnoreCase)&&!name.EndsWith("-LM",StringComparison.OrdinalIgnoreCase))continue;
            using var db=new Database(false,true);
            db.ReadDwgFile(file,FileOpenMode.OpenForReadAndAllShare,true,null);
            using var tr=db.TransactionManager.StartOpenCloseTransaction();
            var bt=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
            var model=(BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace],OpenMode.ForRead);
            var marks=new List<StairMark>();
            System.Drawing.PointF Map(Point3d p)=>new((float)(p.X-db.Insbase.X),(float)(p.Y-db.Insbase.Y));
            foreach(ObjectId id in model){
                var obj=tr.GetObject(id,OpenMode.ForRead);
                if(obj is Circle c)marks.Add(new StairMark{Points=new[]{Map(c.Center)},Radius=c.Radius});
                else if(obj is Line l)marks.Add(new StairMark{Points=new[]{Map(l.StartPoint),Map(l.EndPoint)}});
                else if(obj is Arc arc)marks.Add(new StairMark{Points=Enumerable.Range(0,33).Select(i=>Map(arc.GetPointAtParameter(arc.StartParam+(arc.EndParam-arc.StartParam)*i/32))).ToArray()});
                else if(obj is Polyline pl&&pl.NumberOfVertices>=2){
                    var pts=new List<System.Drawing.PointF>();
                    for(int i=0;i<pl.NumberOfVertices;i++){
                        pts.Add(Map(pl.GetPoint3dAt(i)));
                        if((i+1<pl.NumberOfVertices||pl.Closed)&&pl.GetBulgeAt(i)!=0)
                            for(int j=1;j<16;j++)pts.Add(Map(pl.GetPointAtParameter(i+j/16.0)));
                    }
                    marks.Add(new StairMark{Points=pts.ToArray(),Closed=pl.Closed});
                }
            }
            if(marks.Count>0)set[name]=marks;
        }
        if(set.Count==0)throw new InvalidDataException("未找到可读取的 代号-PM.dwg 或 代号-LM.dwg");
        Items=set;
    }
}
