
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ObjectId = Autodesk.AutoCAD.DatabaseServices.ObjectId;

namespace CadDrawingNumber;

internal sealed class WidthPreviewItem
{
    internal readonly ObjectId[] Path;
    internal readonly string Key;
    internal readonly int ReadableRoles;
    internal readonly bool NativeLeader;

    internal WidthPreviewItem(ObjectId[] path, int readableRoles, bool nativeLeader)
    {
        Path=path;
        Key=BeamLayerPreview.PathKey(path);
        ReadableRoles=readableRoles;
        NativeLeader=nativeLeader;
    }
}

internal sealed class WidthLayerChoice
{
    internal ObjectId Id;
    internal string Name = "";
    internal int[] Counts = new int[5];
    internal int NativeLeaders;
    internal readonly List<WidthPreviewItem> PreviewItems = new List<WidthPreviewItem>();
    internal bool Suggested(int role) => BeamWidthDeskRules.Suggest(Name,role,Counts[role],NativeLeaders);
}

internal sealed class WidthWorkbenchSettings
{
    internal readonly HashSet<ObjectId>[] Layers = Enumerable.Range(0,5).Select(_=>new HashSet<ObjectId>()).ToArray();
    internal double Units, MaxWidth, Tolerance;
    internal bool ShowMatches, PreviewOnly;
}

internal sealed class WidthSetupForm : Form
{
    private readonly List<WidthLayerChoice>[] _candidates;
    private readonly CheckedListBox[] _boxes = new CheckedListBox[5];
    private readonly TabControl _tabs = new TabControl{Dock=DockStyle.Fill};
    internal int PickRole { get; private set; }
    private readonly NumericUpDown _units, _maximum, _tolerance;
    private readonly CheckBox _gray = new CheckBox { Text = "结果表保留一致项（不落图）", AutoSize = true };
    internal WidthWorkbenchSettings Value { get; private set; } = new WidthWorkbenchSettings();

    internal WidthSetupForm(List<WidthLayerChoice> choices, double units, double max, double tol, WidthWorkbenchSettings? previous, int activeRole, Func<WidthWorkbenchSettings,int> showPreview)
    {
        Text="梁宽校审 · 选层和参数";
        StartPosition=FormStartPosition.CenterScreen; ClientSize=new Size(770,570);
        MinimumSize=new Size(680,570); Font=new Font("Microsoft YaHei UI",9);
        var shell=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=5};
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute,49)); shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute,42)); shell.RowStyles.Add(new RowStyle(SizeType.Absolute,35)); shell.RowStyles.Add(new RowStyle(SizeType.Absolute,43));
        Controls.Add(shell);
        shell.Controls.Add(new Label{Dock=DockStyle.Fill, Text="仅校图面梁宽，不读取计算书。选层建议按框内对象类型和图层名生成，确认后才使用。\r\n勾选实时高亮框内对象。可拖开窗口看图，也可「在图上点选图层」。"},0,0);
        shell.Controls.Add(_tabs,0,1);
        string[] names={"梁边线","集中标注","原位截面","独立引线","支座轮廓"};
        _candidates=new List<WidthLayerChoice>[5];
        for(int i=0;i<5;i++){
            int role=i;
            var tab=new TabPage(names[i]);_tabs.TabPages.Add(tab);
            _boxes[i]=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,HorizontalScrollbar=true};
            tab.Controls.Add(_boxes[i]);
            _candidates[i]=choices.Where(x=>x.Counts[role]>0 || previous?.Layers[role].Contains(x.Id)==true)
                .OrderByDescending(x=>x.Suggested(role)).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach(var row in _candidates[i]){
                bool saved=previous?.Layers[i].Contains(row.Id)==true;
                _boxes[i].Items.Add(row.Name+"   ["+row.Counts[i]+" 个可读]"+(row.Suggested(i)?"  建议":""),saved);
            }
        }
        var numeric=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};
        _units=Param(numeric,"图纸单位 / mm",units,0.000001m,1000000,6);
        _maximum=Param(numeric,"找边最大宽 mm",max,1,100000,2);
        _tolerance=Param(numeric,"判差容差 mm",tol,0,10000,2);
        shell.Controls.Add(numeric,0,2);
        _gray.Checked=previous?.ShowMatches??false;
        var indicators=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};
        var previewStatus=new Label{AutoSize=true,Margin=new Padding(16,4,0,0),Text="图面高亮：0"};
        indicators.Controls.Add(_gray);
        indicators.Controls.Add(previewStatus);
        shell.Controls.Add(indicators,0,3);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
        var run=new Button{Text="开始校审",AutoSize=true};run.Click+=(_,__)=>Run(false);
        var pre=new Button{Text="只识别，不落图",AutoSize=true};pre.Click+=(_,__)=>Run(true);
        var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel,AutoSize=true};
        var auto=new Button{Text="套用选层建议",AutoSize=true};auto.Click+=(_,__)=>Suggest(true);
        var empty=new Button{Text="清空所选",AutoSize=true};empty.Click+=(_,__)=>Suggest(false);
        var pick=new Button{Text="在图上点选图层",AutoSize=true};
        pick.Click+=(_,__)=>{Value=ReadSetup(false);PickRole=_tabs.SelectedIndex;DialogResult=DialogResult.Retry;Close();};
        buttons.Controls.AddRange(new Control[]{run,cancel,pre,auto,pick,empty});
        shell.Controls.Add(buttons,0,4);
        AcceptButton=run;CancelButton=cancel;
        _tabs.SelectedIndex=activeRole;
        if(previous==null)Suggest(true);
        var timer = new Timer{Interval=90};
        void QueuePreview()
        {
            timer.Stop();
            timer.Start();
        }
        timer.Tick+=(_,__) =>
        {
            timer.Stop();
            if(IsDisposed||!Visible)return;
            try { previewStatus.Text=$"图面高亮：{showPreview(ReadSetup(false))}"; }
            catch (Exception) { previewStatus.Text="高亮预览不可用，不影响校审"; }
        };
        foreach(var box in _boxes)
            box.ItemCheck+=(_,__)=>QueuePreview();
        Shown+=(_,__)=>QueuePreview();
        FormClosed+=(_,__)=>{timer.Stop();timer.Dispose();};
    }
    private static NumericUpDown Param(FlowLayoutPanel p,string label,double x,decimal low,decimal high,int decimals)
    {
        p.Controls.Add(new Label{Text=label,AutoSize=true,Margin=new Padding(3,8,1,0)});
        var n=new NumericUpDown{Width=88,DecimalPlaces=decimals,Minimum=low,Maximum=high,Increment=decimals==6?0.001m:0.1m};
        n.Value=(decimal)Math.Max((double)low,Math.Min((double)high,x));p.Controls.Add(n);
        return n;
    }
    private void Suggest(bool on)
    {
        for(int r=0;r<5;r++)for(int i=0;i<_boxes[r].Items.Count;i++)
            _boxes[r].SetItemChecked(i,on && _candidates[r][i].Suggested(r));
    }
    private WidthWorkbenchSettings ReadSetup(bool previewOnly)
    {
        var result=new WidthWorkbenchSettings{Units=(double)_units.Value,MaxWidth=(double)_maximum.Value,Tolerance=(double)_tolerance.Value,ShowMatches=_gray.Checked,PreviewOnly=previewOnly};
        for(int r=0;r<5;r++)foreach(int i in _boxes[r].CheckedIndices) result.Layers[r].Add(_candidates[r][i].Id);
        return result;
    }
    private void Run(bool previewOnly)
    {
        var result=ReadSetup(previewOnly);
        if(result.Layers[0].Count==0||result.Layers[1].Count+result.Layers[2].Count==0)
        {MessageBox.Show(this,"先选梁边线和至少一组截面标注。","缺少图层",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;}
        if(_candidates[2].Any(x=>x.Counts[2]>0&&!result.Layers[2].Contains(x.Id)) &&
            MessageBox.Show(this,"框内有可读的原位尺寸所在图层没有选中。漏选原位尺寸可能造成集中值误判。仍继续？","核对原位标注层",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
        bool NoReadableSelection(int role)=>!_candidates[role].Any(x=>x.Counts[role]>0&&result.Layers[role].Contains(x.Id));
        if (NoReadableSelection(0) || (NoReadableSelection(1) && NoReadableSelection(2)))
        {
            if(MessageBox.Show(this, "所选层框内可读梁边或截面标注数量为 0。要继续尝试校审吗？",
                "核对框选范围和标注",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
        }
        Value=result; DialogResult=DialogResult.OK; Close();
    }
}

internal sealed class WidthPanelRow
{
    internal string Status="", Code="", Detail="", Measured="", Expected="", Delta="";
}

internal sealed class WidthResultForm : Form
{
    private readonly DataGridView _grid;
    private readonly List<WidthPanelRow> _rows;
    private readonly Action<int> _locate;
    private readonly ComboBox _filter;
    private readonly Label _count;
    internal WidthResultForm(List<WidthPanelRow> rows,Action<int> locate)
    {
        _rows=rows;_locate=locate;
        Text="梁宽校审 · 查看与定位";
        StartPosition=FormStartPosition.CenterScreen; ClientSize=new Size(745,380);MinimumSize=new Size(600,300);
        Font=new Font("Microsoft YaHei UI",9);
        var shell=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(9),ColumnCount=1,RowCount=3};
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute,38));shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));shell.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
        Controls.Add(shell);
        var top=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};shell.Controls.Add(top,0,0);
        _filter=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=108};
        _filter.Items.AddRange(new object[]{"不一致（默认）","未测到","范围待核","一致","全部"});_filter.SelectedIndex=0;
        _count=new Label{AutoSize=true,Margin=new Padding(9,7,0,0)};
        top.Controls.Add(_filter);top.Controls.Add(_count);
        _grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
          SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,RowHeadersVisible=false,
          AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells};
        _grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        foreach(var c in new[]{ "状态","编号","梁号/测点说明","实测","标注","偏差" }) _grid.Columns.Add(c,c);
        for(int i=0;i<_grid.Columns.Count;i++){_grid.Columns[i].SortMode=DataGridViewColumnSortMode.NotSortable;_grid.Columns[i].Width=i==1?100:61;}
        _grid.Columns[2].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
        _grid.CellDoubleClick+=(_,e)=>{if(e.RowIndex>=0)Jump(e.RowIndex);};
        shell.Controls.Add(_grid,0,1);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};
        Button Add(string name,Action action){var b=new Button{Text=name,AutoSize=true};b.Click+=(_,__)=>action();buttons.Controls.Add(b);return b;}
        Add("定位所选",()=>Jump(Selected));Add("上一处",()=>SelectNeighbor(-1));Add("下一处",()=>SelectNeighbor(1));
        Add("导出当前列表 CSV",Export);
        Add("关闭查看",Close);
        shell.Controls.Add(buttons,0,2);
        _filter.SelectedIndexChanged+=(_,__)=>Reload();Reload();
    }
    private bool VisibleRow(WidthPanelRow r) => BeamWidthDeskRules.ShowRow(_filter.SelectedIndex,r.Status);
    private void Reload()
    {
        _grid.Rows.Clear();
        for(int i=0;i<_rows.Count;i++){
            var r=_rows[i];if(!VisibleRow(r))continue;
            var row=_grid.Rows[_grid.Rows.Add(r.Status,r.Code,r.Detail,r.Measured,r.Expected,r.Delta)];row.Tag=i;
            row.DefaultCellStyle.ForeColor=r.Status=="不一致"?Color.DarkRed:(r.Status=="待核"||r.Status=="未测到"||r.Status=="范围待核")?Color.SaddleBrown:Color.DimGray;
        }
        _count.Text=$"不一致 {_rows.Count(r=>r.Status=="不一致")} 条 | 未测到 {_rows.Count(r=>r.Status=="未测到"||r.Status=="待核")} 条 | 当前 {_grid.Rows.Count} 条（双击定位，mm）";
    }
    private int Selected=>_grid.CurrentCell?.RowIndex??-1;
    private void SelectNeighbor(int step){if(_grid.Rows.Count==0)return;Jump(Selected<0?0:Math.Max(0,Math.Min(_grid.Rows.Count-1,Selected+step)));}
    private void Jump(int index)
    {
        if(index<0||index>=_grid.Rows.Count)return;
        var row=_grid.Rows[index];_grid.CurrentCell=row.Cells[0];
        if(row.Tag is int j)try{_locate(j);}catch(Exception ex){MessageBox.Show(this,ex.Message,"无法定位");}
    }
    private static string Csv(string raw)
    {
        // Text cells are neutralized for spreadsheet applications. Numeric result cells are controlled strings.
        return "\""+raw.Replace("\"","\"\"")+"\"";
    }
    private void Export()
    {
        using var dialog=new SaveFileDialog{Title="保存梁宽校审结果",Filter="CSV 文件|*.csv",FileName="TYPC-梁宽校审结果.csv",OverwritePrompt=true};
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        try{
            using var w=new StreamWriter(dialog.FileName,false,new UTF8Encoding(true));
            w.WriteLine("状态,编号,梁号及说明,实测宽mm,标注宽mm,偏差mm");
            foreach(var r in _rows.Where(VisibleRow)) w.WriteLine(string.Join(",",Csv(r.Status),Csv(r.Code),
                Csv(r.Detail.Length>0&&"=+-@".IndexOf(r.Detail[0])>=0?"'"+r.Detail:r.Detail), Csv(r.Measured),Csv(r.Expected),Csv(r.Delta)));
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"保存失败");}
    }
}

