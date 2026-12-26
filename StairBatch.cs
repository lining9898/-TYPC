using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Serialization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using App=Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace CadDrawingNumber;

internal static class StairBatch
{
    internal sealed class Group{
        internal StairSpec Spec=null!;
        internal int Count;
        internal bool Conflict;
    }
    internal static Group[] Collect(Database db,ObjectId[] ids,out int skipped){
        var serializer=new XmlSerializer(typeof(StairSpec));
        var map=new Dictionary<string,Group>();skipped=0;
        using var tr=db.TransactionManager.StartOpenCloseTransaction();
        foreach(var id in ids.Distinct()){
            StairSpec spec;
            try{spec=StairPlacement.Read(tr,id);}
            catch(InvalidDataException){skipped++;continue;}
            // Identical numbers alone cannot establish equivalence. Include layout,
            // local bars, notes, fittings and all saved parameters in the grouping.
            using var xml=new StringWriter();
            serializer.Serialize(xml,spec);
            string key=xml.ToString();
            if(!map.TryGetValue(key,out var group))map.Add(key,group=new Group{Spec=spec});
            group.Count++;
        }
        var result=map.Values.OrderBy(g=>g.Spec.编号,StringComparer.OrdinalIgnoreCase).ToArray();
        foreach(var same in result.GroupBy(g=>g.Spec.编号.Trim(),StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1))
            foreach(var group in same)group.Conflict=true;
        return result;
    }
    internal static ObjectId[] Draw(Database db,Group[] groups,Point3d at,int columns,double gap){
        if(columns<=0||gap<0)throw new ArgumentOutOfRangeException();
        var created=new List<ObjectId>();
        double left=0,top=0,bottom=0;
        using var tr=db.TransactionManager.StartTransaction();
        foreach(var group in groups){
            var s=group.Spec;StairDetails.RequireSymbols(s);
            var sheet=new StairSheet(s);
            double h=s.字高*s.比例;
            sheet.Marks.Add(new StairMark{Layer="楼梯_批量统计",Height=h,Color=2,
                Text=$"本批  {group.Count} 件"+(group.Conflict?"    同编号参数不同，请核对":""),
                Points=new[]{new PointF((float)(sheet.SheetWidth-38*h),(float)(3*h))}});
            // An uncommitted anonymous block has no reliable GeometricExtents in CAD 2016.
            // Include out-of-frame details, inserts, dimensions and hanging labels.
            double xMin=0,xMax=sheet.SheetWidth,yMin=sheet.SheetBottom,yMax=sheet.SheetHeight;
            foreach(var mark in sheet.Marks){
                double pad=mark.Layer=="PUB_DIM"?mark.Height*2:mark.Radius;
                double width=mark.MaxWidth>0?mark.MaxWidth:mark.Height*mark.Text.Length;
                foreach(var p in mark.Points){
                    xMin=Math.Min(xMin,p.X-pad-(mark.Centered?width/2:0));
                    xMax=Math.Max(xMax,p.X+pad+(mark.Centered?width/2:width));
                    yMin=Math.Min(yMin,p.Y-pad-mark.Height);
                    yMax=Math.Max(yMax,p.Y+pad+mark.Height*1.3);
                }
            }
            var detail=StairDetails.Insert(db,tr,StairDetails.Definition(db,tr,sheet),at);
            if(created.Count==0)top=yMax;
            if(created.Count%columns==0){left=0;if(created.Count!=0)top=bottom-gap;}
            detail.Position=at+new Vector3d(left-xMin,top-yMax,0);
            left+=xMax-xMin+gap;
            bottom=Math.Min(bottom,top-yMax+yMin);
            created.Add(detail.ObjectId);
        }
        tr.Commit();return created.ToArray();
    }
    internal static void Run(){
        var doc=App.DocumentManager.MdiActiveDocument;var ed=doc.Editor;
        var pick=ed.GetSelection(new PromptSelectionOptions{MessageForAdding="\n选择已保存的 TYPC 梯段块，回车汇总："},
            new SelectionFilter(new[]{new TypedValue((int)DxfCode.Start,"INSERT")}));
        if(pick.Status!=PromptStatus.OK)return;
        var rows=Collect(doc.Database,pick.Value.GetObjectIds(),out int skipped);
        if(rows.Length==0){ed.WriteMessage("\n没有可读取的 TYPC 梯段块。");return;}
        using var f=new Form{Text="预制楼梯  /  批量出图",StartPosition=FormStartPosition.CenterParent,
            ClientSize=new Size(780,445),MinimumSize=new Size(796,484),Font=new System.Drawing.Font("Microsoft YaHei UI",9)};
        var grid=new DataGridView{Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
            RowHeadersVisible=false,BackgroundColor=Color.White,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill};
        grid.Columns.Add(new DataGridViewCheckBoxColumn{HeaderText="出图",FillWeight=50});
        foreach(var name in new[]{"构件编号","图号","长 × 宽 × 高","数量","复核"})
            grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=name,ReadOnly=true,SortMode=DataGridViewColumnSortMode.NotSortable,
                FillWeight=name=="数量"?50:name=="长 × 宽 × 高"?160:105});
        foreach(var row in rows){
            var s=row.Spec;
            int index=grid.Rows.Add(true,s.编号,s.图号,$"{s.L:0} × {s.B:0} × {s.H:0}",row.Count,
                row.Conflict?"同号异参":s.Review().Count()+" 项");
            grid.Rows[index].Tag=row;
            if(row.Conflict)grid.Rows[index].DefaultCellStyle.ForeColor=Color.Firebrick;
        }
        var info=new Label{Dock=DockStyle.Top,Height=57,Padding=new Padding(8,6,0,0),
            Text=$"共 {rows.Sum(r=>r.Count)} 件，合并为 {rows.Length} 组，跳过 {skipped} 个非梯段或无效块。相同编号但参数不同的梯段分开出图。\r\n按已保存参数生成独立详图块，采用 CAD 原生标注，不随梯段更新。"};
        var foot=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=48,Padding=new Padding(6)};
        NumericUpDown Field(string caption,int value,int min,int max){
            foot.Controls.Add(new Label{Text=caption,AutoSize=true,Margin=new Padding(8,6,0,0)});
            var field=new NumericUpDown{Minimum=min,Maximum=max,Width=85,Value=value};
            foot.Controls.Add(field);return field;
        }
        var cols=Field("每行图数",3,1,100);var gap=Field("图间距 mm",500,0,100000);
        var ok=new Button{Text="指定插入点",Width=120,Height=28,DialogResult=DialogResult.OK};
        var cancel=new Button{Text="取消",Height=28,DialogResult=DialogResult.Cancel};
        foot.Controls.AddRange(new Control[]{ok,cancel});f.CancelButton=cancel;
        f.Controls.AddRange(new Control[]{grid,info,foot});
        if(Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(f)!=DialogResult.OK)return;
        grid.EndEdit();
        var chosen=grid.Rows.Cast<DataGridViewRow>().Where(r=>Equals(r.Cells[0].Value,true)).Select(r=>(Group)r.Tag).ToArray();
        if(chosen.Length==0)return;
        var pt=ed.GetPoint("\n指定首张图框左下角，按行向下排布：");
        if(pt.Status!=PromptStatus.OK)return;
        var placed=Draw(doc.Database,chosen,pt.Value.TransformBy(ed.CurrentUserCoordinateSystem),(int)cols.Value,(double)gap.Value);
        ed.WriteMessage($"\n批量出图完成，{chosen.Sum(g=>g.Count)} 件，{placed.Length} 组。");
    }
}
