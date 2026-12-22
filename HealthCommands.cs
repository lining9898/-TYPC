using System;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using App=Autodesk.AutoCAD.ApplicationServices.Application;
using Forms=System.Windows.Forms;

namespace CadDrawingNumber;

public sealed partial class BeamSectionCommands
{
    static bool HealthConfirm(string message)=>Forms.MessageBox.Show(message,"TYPC · 图纸体检",
        Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Warning,Forms.MessageBoxDefaultButton.Button2)==Forms.DialogResult.Yes;

    static bool RepairFont(Database db,ObjectId id,DrawingHealth scan)
    {
        using var tr=db.TransactionManager.StartTransaction();
        var target=(TextStyleTableRecord)tr.GetObject(id,OpenMode.ForRead);
        if(target.IsDependent||target.IsShapeFile)throw new InvalidOperationException("不能修改外部依赖或形文件样式。");
        var choices=((TextStyleTable)tr.GetObject(db.TextStyleTableId,OpenMode.ForRead)).Cast<ObjectId>()
            .Select(i=>(TextStyleTableRecord)tr.GetObject(i,OpenMode.ForRead))
            .Where(s=>!s.IsDependent&&!s.IsShapeFile&&scan.CanUse(s.ObjectId)&&s.ObjectId!=id&&!string.IsNullOrWhiteSpace(s.FileName))
            .OrderBy(s=>s.Name).ToArray();
        if(choices.Length==0)throw new InvalidOperationException("未找到可用的替代样式。请先安装缺失字体或新建文字样式。");
        using var box=new Forms.Form{Text="从其他样式复制字体",Width=610,Height=214,StartPosition=Forms.FormStartPosition.CenterParent,
            FormBorderStyle=Forms.FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false};
        var prompt=new Forms.Label{Left=15,Top=12,Width=560,Height=50,Text=$"目标样式  {target.Name}\r\n当前字体  {target.FileName} / {target.BigFontFileName}"};
        var list=new Forms.ComboBox{Left=15,Top=68,Width=555,DropDownStyle=Forms.ComboBoxStyle.DropDownList};
        foreach(var s in choices)list.Items.Add($"{s.Name}   ·   {s.FileName} / {s.BigFontFileName}");
        var ok=new Forms.Button{Left=360,Top=119,Width=100,Text="下一步",DialogResult=Forms.DialogResult.OK};
        var cancel=new Forms.Button{Left=470,Top=119,Width=100,Text="取消",DialogResult=Forms.DialogResult.Cancel};
        box.Controls.AddRange(new Forms.Control[]{prompt,list,ok,cancel});box.CancelButton=cancel;
        if(App.ShowModalDialog(box)!=Forms.DialogResult.OK||list.SelectedIndex<0)return false;
        var source=choices[list.SelectedIndex];
        if(!HealthConfirm($"将样式 {target.Name} 的字体替换为 {source.FileName} / {source.BigFontFileName}。所有引用该样式的文字都会改变，钢筋符号可能变化。继续吗？"))return false;
        tr.GetObject(id,OpenMode.ForWrite);
        if(!string.IsNullOrEmpty(target.BigFontFileName))target.BigFontFileName="";
        target.FileName=source.FileName;
        if(source.FileName.EndsWith(".ttf",StringComparison.OrdinalIgnoreCase))target.Font=source.Font;
        if(!string.IsNullOrEmpty(source.BigFontFileName))target.BigFontFileName=source.BigFontFileName;
        tr.Commit();return true;
    }

    [CommandMethod("TZTJ",CommandFlags.Modal|CommandFlags.NoBlockEditor)]
    public void InspectDrawing()
    {
        var doc=App.DocumentManager.MdiActiveDocument;
        if(doc==null)return;
        var db=doc.Database;var ed=doc.Editor;
        try
        {
            while(true)
            {
                ed.WriteMessage("\n正在检查图纸，请稍候…");
                var scan=new DrawingHealth(db);
                ed.WriteMessage("\n"+scan.Summary);
                using var form=new HealthForm(scan.Summary,scan.Rows,System.IO.Path.GetFileName(doc.Name));
                while(true)
                {
                    var action=App.ShowModalDialog(form);
                    form.DialogResult=Forms.DialogResult.None;
                    if(action==Forms.DialogResult.Cancel||action==Forms.DialogResult.None)return;
                    if(action==Forms.DialogResult.Abort)break;
                    try
                    {
                        if(action==Forms.DialogResult.OK)
                        {
                            if(form.Selected==null||!scan.Places.TryGetValue(form.Selected,out var obj)||
                                !scan.Instances.TryGetValue(obj.Owner,out var place))
                            {Forms.MessageBox.Show("该行不对应当前空间的可定位对象。可搜索文字或样式名后双击文字行。");continue;}
                            using var tr=db.TransactionManager.StartOpenCloseTransaction();
                            var ent=(Entity)tr.GetObject(obj.Id,OpenMode.ForRead);
                            var bounds=ent.GeometricExtents;bounds.TransformBy(place.Matrix);
                            var center=bounds.MinPoint+(bounds.MaxPoint-bounds.MinPoint)*0.5;
                            FocusWidthIssue(ed,new WidthIssueLocation(ObjectId.Null,center,bounds));
                            using var view=ed.GetCurrentView();
                            var marker=new Circle(center,Vector3d.ZAxis,Math.Min(view.Width,view.Height)*0.32){ColorIndex=1};
                            using(marker)
                            {
                                var ports=new IntegerCollection();
                                var tm=Autodesk.AutoCAD.GraphicsInterface.TransientManager.CurrentTransientManager;
                                bool added=tm.AddTransient(marker,Autodesk.AutoCAD.GraphicsInterface.TransientDrawingMode.DirectTopmost,128,ports);
                                try{ed.UpdateScreen();ed.GetString("\n回车或 Esc 返回体检结果：");}
                                finally{if(added)tm.EraseTransient(marker,ports);}
                            }
                            continue;
                        }
                        if(action==Forms.DialogResult.Yes)
                        {
                            if(form.Selected==null||!scan.Styles.TryGetValue(form.Selected,out var style))
                            {Forms.MessageBox.Show("请选择文字样式或文字行。");continue;}
                            if(!RepairFont(db,style,scan))continue;
                        }
                        else
                        {
                            bool apps=action==Forms.DialogResult.Retry;
                            if(!apps&&action!=Forms.DialogResult.Ignore)return;
                            var candidates=apps?scan.Apps:scan.Unused;
                            if(candidates.Count==0){Forms.MessageBox.Show("没有可清理的项目。");continue;}
                            string group=apps?"未引用注册应用":"闲置普通块定义、图层及文字样式";
                            if(!HealthConfirm($"清理全部 {candidates.Count} 项{group}？包括未显示的行。不会清除重合图元。建议先另存副本。"))continue;
                            using var tx=db.TransactionManager.StartTransaction();
                            using var ids=new ObjectIdCollection(candidates.ToArray());
                            db.Purge(ids);
                            foreach(ObjectId id in ids)tx.GetObject(id,OpenMode.ForWrite).Erase();
                            tx.Commit();ed.WriteMessage($"\n清理 {ids.Count} 项。保存副本后再比较文件大小。");
                        }
                        ed.Regen();break;
                    }
                    catch(System.Exception ex){Forms.MessageBox.Show(ex.Message,"图纸体检");}
                }
            }
        }
        catch(System.Exception ex){ed.WriteMessage("\n图纸体检中止："+ex.Message);}
    }
}
