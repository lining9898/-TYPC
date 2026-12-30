using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using CadColor = Autodesk.AutoCAD.Colors.Color;
using CadException = Autodesk.AutoCAD.Runtime.Exception;

namespace CadDrawingNumber.UI;

internal sealed class NewLayerForm : Form
{
    private readonly TextBox nameBox = new TextBox { MaxLength = 255 };
    private readonly ComboBox types = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox weights = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox plot = new CheckBox { Text = "允许打印", Checked = true };
    private readonly CheckBox current = new CheckBox { Text = "设为当前层", Checked = true };
    private readonly Label error = new Label { ForeColor = Color.Firebrick };
    private readonly Button color = new Button { FlatStyle = FlatStyle.Flat, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Panel sample = new Panel { BorderStyle = BorderStyle.FixedSingle };
    private readonly LineWeight[] values = Enum.GetValues(typeof(LineWeight)).Cast<LineWeight>()
        .Where(w => (int)w >= 0).Concat(new[]{LineWeight.ByLineWeightDefault}).OrderBy(w=>(int)w).ToArray();
    private CadColor selected = CadColor.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci,7);
    internal string LayerName => nameBox.Text.Trim();
    internal bool MakeCurrent => current.Checked;
    internal NewLayerForm(Database db)
    {
        Text = "TYPC  ·  新建图层";
        Font = new System.Drawing.Font("Microsoft YaHei UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        BackColor = Color.White;
        ForeColor = TypcBlue.Ink;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        ClientSize = new Size(400, 316);
        void Add(Control c,int x,int y,int w,int h) { c.SetBounds(x,y,w,h); Controls.Add(c); }
        void Row(string label, Control field,int y)
        {
            Add(new Label { Text=label, TextAlign=ContentAlignment.MiddleLeft },22,y,76,28);
            Add(field,100,y,276,28);
        }
        Row("图层名称",nameBox,22);
        Row("颜色",color,64);
        color.FlatAppearance.BorderColor = TypcBlue.Border;
        color.Controls.Add(sample);
        sample.SetBounds(240,5,24,16);
        sample.Click += (_,__) => color.PerformClick();
        RefreshColor();
        color.Click += (_,__) => {
            var picker = new Autodesk.AutoCAD.Windows.ColorDialog { Color=selected, IncludeByBlockByLayer=false };
            if (picker.ShowDialog()!=DialogResult.OK) return;
            selected = picker.Color;
            RefreshColor();
        };
        Row("线型",types,106);
        Row("线宽",weights,148);
        using (var tr=db.TransactionManager.StartOpenCloseTransaction())
        {
            var table=(LinetypeTable)tr.GetObject(db.LinetypeTableId,OpenMode.ForRead);
            foreach (ObjectId id in table)
            {
                if(id==db.ByBlockLinetype || id==db.ByLayerLinetype) continue;
                var record=(LinetypeTableRecord)tr.GetObject(id,OpenMode.ForRead);
                if(!record.IsDependent) types.Items.Add(record.Name);
            }
            tr.Commit();
        }
        types.Sorted=true;
        types.SelectedIndex=types.FindStringExact("Continuous");
        if(types.SelectedIndex<0 && types.Items.Count>0) types.SelectedIndex=0;
        foreach(var w in values) weights.Items.Add((int)w<0?"默认":((int)w/100.0).ToString("0.00")+" mm");
        weights.SelectedIndex=0;
        Add(plot,100,186,120,28);
        Add(current,240,186,136,28);
        Add(error,22,221,354,34);
        var cancel=new Button { Text="取消",DialogResult=DialogResult.Cancel };
        var ok=new Button { Text="新建",BackColor=TypcBlue.Accent,ForeColor=Color.White,FlatStyle=FlatStyle.Flat };
        Add(cancel,184,260,90,34);
        Add(ok,286,260,90,34);
        AcceptButton=ok;
        CancelButton=cancel;
        ok.Click+=(_,__)=>{
            if(LayerName.Length==0){Fail("请输入图层名称。");return;}
            if(types.SelectedIndex<0){Fail("请选择已加载的线型。");return;}
            try { SymbolUtilityServices.ValidateSymbolName(LayerName,false); }
            catch(CadException){ Fail("图层名无效，请修改。");return; }
            using var tr=db.TransactionManager.StartOpenCloseTransaction();
            var table=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
            if(table.Has(LayerName)){Fail("图层已存在，请换个名称。");return;}
            tr.Commit();
            DialogResult=DialogResult.OK;
        };
    }
    private void Fail(string message) { error.Text=message; nameBox.Focus(); nameBox.SelectAll(); }
    private void RefreshColor()
    {
        color.Text=selected.IsByAci ? "索引色  "+selected.ColorIndex : selected.ToString();
        sample.BackColor=selected.ColorValue;
    }
    internal void Apply(LayerTableRecord layer, LinetypeTable table)
    {
        layer.Color=selected;
        layer.LinetypeObjectId=table[types.Text];
        layer.LineWeight=values[weights.SelectedIndex];
        layer.IsPlottable=plot.Checked;
    }
}