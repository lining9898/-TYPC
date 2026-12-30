using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;

namespace CadDrawingNumber;

public sealed partial class BeamSectionCommands
{
    private const string OutlineLayer="TYPC_叠合板问题轮廓";
    private const string OutlineApp="TYPC_SLAB_OUTLINE";

    private static int WriteSlabOutlines(Database db,Dictionary<string,BeamEdge[]>? targets,string? selected=null,BeamReviewWindow? window=null)
    {
        using var tx=db.TransactionManager.StartTransaction();
        var layers=(LayerTable)tx.GetObject(db.LayerTableId,OpenMode.ForRead);
        if(!layers.Has(OutlineLayer))
        {
            if(targets==null)return 0;
            layers.UpgradeOpen();
            var created=new LayerTableRecord{Name=OutlineLayer,IsPlottable=false};
            layers.Add(created);tx.AddNewlyCreatedDBObject(created,true);
        }
        var layer=(LayerTableRecord)tx.GetObject(layers[OutlineLayer],OpenMode.ForRead);
        if(layer.IsLocked||targets!=null&&(layer.IsOff||layer.IsFrozen||layer.IsPlottable))
            throw new InvalidOperationException("请将 "+OutlineLayer+" 设为解锁、可见且不打印。");
        var space=(BlockTableRecord)tx.GetObject(db.CurrentSpaceId,OpenMode.ForRead);
        var old=new List<ObjectId>();
        foreach(ObjectId id in space)
        {
            if(id.ObjectClass.DxfName!="LWPOLYLINE")continue;
            if(!(tx.GetObject(id,OpenMode.ForRead) is Polyline p)||p.LayerId!=layer.ObjectId)continue;
            using var data=p.GetXDataForApplication(OutlineApp);
            if(data==null)continue;
            var values=data.AsArray();
            if(values.Length!=2||!(values[1].Value is string key))continue;
            if(targets!=null&&!targets.ContainsKey(key)||selected!=null&&key!=selected)continue;
            if(window!=null)
            {
                bool inside=true;
                for(int i=0;i<p.NumberOfVertices;i++)
                    if(!window.Contains(p.GetPoint3dAt(i))){inside=false;break;}
                if(!inside)continue;
            }
            old.Add(id);
        }
        foreach(var id in old)tx.GetObject(id,OpenMode.ForWrite).Erase();
        if(targets!=null)
        {
            var apps=(RegAppTable)tx.GetObject(db.RegAppTableId,OpenMode.ForRead);
            if(!apps.Has(OutlineApp))
            {
                apps.UpgradeOpen();
                var app=new RegAppTableRecord{Name=OutlineApp};
                apps.Add(app);tx.AddNewlyCreatedDBObject(app,true);
            }
            space.UpgradeOpen();
            foreach(var pair in targets)
            {
                using var shape=new Polyline(pair.Value.Length);
                shape.SetDatabaseDefaults(db);
                shape.LayerId=layer.ObjectId;shape.ColorIndex=6;shape.Linetype="Continuous";
                int i=0;
                foreach(var e in pair.Value)shape.AddVertexAt(i++,new Point2d(e.X,e.Y),0,50,50);
                shape.Closed=true;
                space.AppendEntity(shape);tx.AddNewlyCreatedDBObject(shape,true);
                using var tag=new ResultBuffer(new TypedValue(1001,OutlineApp),new TypedValue(1000,pair.Key));
                shape.XData=tag;
            }
        }
        tx.Commit();
        return targets?.Count??old.Count;
    }

    [CommandMethod("DHBLKCLEAR",CommandFlags.Modal)]
    public void ClearSlabOutlines()
    {
        var doc=Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
        if(doc!=null)ChooseSlabClear(doc.Editor,doc.Database,null);
    }

    private static int ChooseSlabClear(Editor ed,Database db,string? key)
    {
        try
        {
            using var choice=new SlabClearForm(key!=null);
            var mode=Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(choice);
            BeamReviewWindow? window=null;
            string? selected=null;
            if(mode==System.Windows.Forms.DialogResult.OK&&key!=null)selected=key;
            else if(mode==System.Windows.Forms.DialogResult.Retry)
            {
                var a=ed.GetPoint("\n框选完整包含的粗轮廓，第一角点：");
                if(a.Status!=PromptStatus.OK)return 0;
                var b=WindowPreview.Pick(ed, "\n另一角点：",a.Value);
                if(b.Status!=PromptStatus.OK)return 0;
                window=new BeamReviewWindow(a.Value,b.Value,ed.CurrentUserCoordinateSystem);
            }
            else if(mode!=System.Windows.Forms.DialogResult.Yes)return 0;
            int count=WriteSlabOutlines(db,null,selected,window);
            ed.WriteMessage($"\n清除问题粗轮廓 {count} 个。");
            if(count==0)System.Windows.Forms.MessageBox.Show("所选范围内没有可清除的粗轮廓。","清除标记");
            return count;
        }
        catch(System.Exception ex){System.Windows.Forms.MessageBox.Show("清除失败："+ex.Message);return 0;}
    }
}
