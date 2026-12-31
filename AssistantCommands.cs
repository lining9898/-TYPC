using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using CadDrawingNumber.UI;
using App=Autodesk.AutoCAD.ApplicationServices.Application;

namespace CadDrawingNumber;

internal static class DrawingReader
{
    internal static DrawingSource Capture(Transaction tx,Entity entity,ObjectId layer,List<ObjectId> blocks)
    {
        var name=((LayerTableRecord)tx.GetObject(layer,OpenMode.ForRead)).Name;
        string path=string.Join("/",blocks.Select(id=>id.Handle.ToString()).Concat(new[]{entity.Handle.ToString()}));
        return new DrawingSource(entity.GetType().Name,name,path);
    }
}

public sealed partial class BeamSectionCommands
{
    private static readonly ConditionalWeakTable<Database,Dictionary<ObjectId,ReviewHistory>> Histories=new();
    private static ReviewHistory History(Database db)
    {
        var spaces=Histories.GetOrCreateValue(db);
        if(!spaces.TryGetValue(db.CurrentSpaceId,out var history))
            spaces[db.CurrentSpaceId]=history=new ReviewHistory();
        return history;
    }

    [CommandMethod("TYAICFG",CommandFlags.Modal)]
    public void ModelSettings()
    {
        using var form=new ModelSettingsForm(new PlotMemory(name:"models"));
        if(App.ShowModalDialog(form)==System.Windows.Forms.DialogResult.OK)chatWindow?.ChooseApi(form.Selected);
    }

    [CommandMethod("TYAIREV",CommandFlags.Modal)]
    public void LocalHistory()
    {
        var doc=App.DocumentManager.MdiActiveDocument;
        if(doc==null)return;
        using var form=new ReviewHistoryForm(History(doc.Database).Read());
        App.ShowModalDialog(form);
    }

    private static void RecordWidths(Database db,List<Marker> markers)
    {
        var records=markers.Select(m=>{
            var diff=m.Difference;
            string status=diff!=null?"不一致":m.Color==ReviewColor||m.Partial||m.NoMeasurement?"待核":"一致";
            return new ReviewEvidence(m.Source,diff?.Target??m.Component,status,diff?.Line??m.Text,
                m.Point.X,m.Point.Y,diff?.Measured??m.MeasuredWidth,"标注",diff?.Expected??m.ExpectedWidth,_tolerance);
        });
        History(db).Store(new ReviewBatch("梁宽校审","记录本次校审生成的结果项。未生成记录的测点不在此列表中。",records));
    }
}
