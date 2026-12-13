using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CadDrawingNumber;

internal sealed class SlabSetup:Form
{
    internal static readonly string[] Roles={"忽略","叠合板","后浇带","梁 / 墙支座","柱"};
    readonly DataGridView grid=new DataGridView();
    readonly NumericUpDown limit=new NumericUpDown(),width=new NumericUpDown();
    readonly CheckBox scan=new CheckBox{Text="自动复查忽略层的成对贯穿线，仅列为待核"};
    internal bool ScanOther=>scan.Checked;
    internal double Limit=>(double)limit.Value;
    internal double WidthLimit=>(double)width.Value;
    internal int Role(int row)=>Array.IndexOf(Roles,grid.Rows[row].Cells[2].Value);
    internal int PickRole{get;private set;}
    internal void Assign(int index,int role)
    {
        grid.Rows[index].Cells[2].Value=Roles[role];
        grid.CurrentCell=grid.Rows[index].Cells[0];
    }
    internal SlabSetup(string[] layers,int[] counts,PlotMemory prefs)
    {
        Text="TYPC  ·  叠合板轮廓检查";Font=new Font("Microsoft YaHei UI",9);
        ClientSize=new Size(610,450);FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;
        void Add(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
        void Field(string title,NumericUpDown box,int x,string key,decimal value)
        {
            Add(new Label{Text=title},x,19,158,25);
            box.DecimalPlaces=2;box.Minimum=0;box.Maximum=100000;
            if(decimal.TryParse(prefs.Get(key),System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,out decimal saved)&&saved>=0&&saved<=box.Maximum)value=saved;
            box.Value=value;Add(box,x+161,15,99,26);
        }
        Field("允许伸入深度 (mm)",limit,16,"limit",10);
        Field("支座最大宽度 (mm)",width,310,"width",1500);
        Add(new Label{Text="1 图形单位 = 1 mm。用拾取框点选轮廓边线，可选多层。回车确认，Esc 放弃本轮。"},16,57,580,26);
        for(int n=1;n<=4;n++)
        {
            int roleIndex=n;
            var pick=new Button{Text="点选"+(n==3?"梁墙支座":Roles[n])+"图层"};
            Add(pick,16+(n-1)*146,82,140,31);
            pick.Click+=(_,__)=>{grid.EndEdit();PickRole=roleIndex;DialogResult=DialogResult.Retry;};
        }
        Add(grid,16,120,578,234);
        grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;grid.RowHeadersVisible=false;
        grid.BackgroundColor=Color.White;grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
        grid.EditMode=DataGridViewEditMode.EditOnEnter;
        grid.Columns.Add("layer","图层");grid.Columns.Add("count","直线段数");
        var role=new DataGridViewComboBoxColumn{HeaderText="用途",DataSource=Roles};
        grid.Columns.Add(role);
        grid.Columns[0].FillWeight=205;grid.Columns[1].FillWeight=75;role.FillWeight=120;
        foreach(DataGridViewColumn c in grid.Columns){c.SortMode=DataGridViewColumnSortMode.NotSortable;c.ReadOnly=c!=role;}
        for(int i=0;i<layers.Length;i++)
        {
            int initial=SlabLayerPolicy.Initial(layers[i],prefs.Num("layer."+layers[i],0,0,4),prefs.Get("ignoreBeam."+layers[i])=="1");
            grid.Rows.Add(layers[i],counts[i],Roles[initial]);
            if(initial==3&&SlabLayerPolicy.Beam(layers[i]))
            {
                var cell=grid.Rows[i].Cells[0];
                cell.Style.BackColor=Color.AliceBlue;
                cell.ToolTipText=layers[i]+"（已识别梁层，可修改用途）";
            }
        }
        Add(new Label{Text="浅蓝色图层名表示识别到主梁或次梁，可改用途。跨越支座单独提示。"},16,368,580,24);
        scan.Checked=prefs.Num("scanOther",1,0,1)==1;
        Add(scan,16,402,360,32);
        var run=new Button{Text="开始检查"};Add(run,382,402,104,32);
        var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel};Add(cancel,498,402,96,32);
        CancelButton=cancel;
        run.Click+=(_,__)=>{
            grid.EndEdit();
            var roles=Enumerable.Range(0,layers.Length).Select(Role).ToArray();
            if(!roles.Any(r=>r==3||r==4)||!roles.Any(r=>r==1||r==2))
            {MessageBox.Show(this,"请选择梁墙或柱图层，以及叠合板或后浇带图层。");return;}
            if(WidthLimit<=Limit){MessageBox.Show(this,"支座最大宽度须大于允许伸入深度。");return;}
            prefs.Set("scanOther",ScanOther?1:0);prefs.Set("limit",Limit);prefs.Set("width",WidthLimit);
            for(int i=0;i<layers.Length;i++)
            {
                prefs.Set("layer."+layers[i],roles[i]);
                if(SlabLayerPolicy.Beam(layers[i]))prefs.Set("ignoreBeam."+layers[i],roles[i]==0?1:0);
            }
            DialogResult=DialogResult.OK;
        };
    }
}

internal sealed class SlabResults:Form
{
    readonly ListView list=new ListView();
    internal int Selected{get;private set;}=-1;
    internal bool MoveNext()
    {
        if(Selected<0||Selected+1>=list.Items.Count)return false;
        Selected++;
        return true;
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if(!Visible||Selected<0)return;
        var row=list.Items[Selected];
        row.Selected=true;
        row.Focused=true;
        row.EnsureVisible();
        list.Focus();
    }
    private readonly Button generate=new Button{Size=new Size(190,29)};
    private readonly int total;
    internal void ResetMarks()
    {
        generate.Text=$"生成问题粗轮廓（{total} 个）";
        generate.Enabled=true;
    }
    internal void Marked(int count)
    {
        generate.Text=$"已生成 {count} 个粗轮廓";
        generate.Width=190;generate.Enabled=false;
    }
    internal SlabResults(string summary,string[][] rows,int markCount=0)
    {
        Text="TYPC  ·  叠合板轮廓检查结果";Font=new Font("Microsoft YaHei UI",9);
        ClientSize=new Size(930,385);StartPosition=FormStartPosition.CenterParent;
        MinimumSize=new Size(710,340);
        var title=new Label{Text=summary,Dock=DockStyle.Top,Height=56,Padding=new Padding(12,8,5,0)};
        list.ShowItemToolTips=true;list.Dock=DockStyle.Fill;list.View=View.Details;list.FullRowSelect=true;list.MultiSelect=false;list.HideSelection=false;
        list.HeaderStyle=ColumnHeaderStyle.Nonclickable;
        foreach(var c in new[]{"问题","类别","轮廓图层","距离 (mm)","超出 (mm)","量取方式","位置 X, Y"})
            list.Columns.Add(c,c=="轮廓图层"?145:c=="位置 X, Y"?188:c=="量取方式"?230:94);
        foreach(var row in rows)list.Items.Add(new ListViewItem(row){ToolTipText=row[5]});
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=46,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(5)};
        var close=new Button{Text="关闭",DialogResult=DialogResult.Cancel,Size=new Size(86,29)};
        var locate=new Button{Text="定位并高亮",Enabled=rows.Length>0,Size=new Size(120,29)};
        void Locate()
        {
            if(list.SelectedIndices.Count==0)return;
            Selected=list.SelectedIndices[0];
            DialogResult=DialogResult.OK;
        }
        locate.Click+=(_,__)=>Locate();list.DoubleClick+=(_,__)=>Locate();
        if(rows.Length>0)Selected=0;
        footer.Controls.Add(close);footer.Controls.Add(locate);CancelButton=close;
        total=markCount;
        var clear=new Button{Text="清除标记…",Size=new Size(110,29)};
        clear.Click+=(_,__)=>{
            Selected=list.SelectedIndices.Count>0?list.SelectedIndices[0]:-1;
            DialogResult=DialogResult.Retry;
        };
        footer.Controls.Add(clear);
        if(markCount>0)
        {
            generate.Text=$"生成问题粗轮廓（{markCount} 个）";
            generate.Click+=(_,__)=>{
                if(list.SelectedIndices.Count>0)Selected=list.SelectedIndices[0];
                DialogResult=DialogResult.Yes;
            };
            footer.Controls.Add(generate);
        }
        Controls.Add(list);Controls.Add(title);Controls.Add(footer);
    }
}

internal sealed class SlabClearForm:Form
{
    internal SlabClearForm(bool hasSelection)
    {
        Text="TYPC  ·  清除叠合板标记";
        Font=new Font("Microsoft YaHei UI",9);
        ClientSize=new Size(386,224);
        FormBorderStyle=FormBorderStyle.FixedDialog;
        StartPosition=FormStartPosition.CenterParent;
        MaximizeBox=MinimizeBox=false;
        var current=new RadioButton{Text="当前选中结果对应的整块板",Checked=hasSelection,Enabled=hasSelection};
        var window=new RadioButton{Text="框选范围内完整包含的标记",Checked=!hasSelection};
        var all=new RadioButton{Text="当前空间的全部叠合板标记"};
        var run=new Button();
        var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel};
        void Add(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
        Add(new Label{Text="只清除 TYPC 生成的粗轮廓，保留原图。"},18,15,355,26);
        Add(current,20,46,340,28);Add(window,20,81,340,28);Add(all,20,116,340,28);
        Add(run,143,173,130,32);Add(cancel,282,173,86,32);
        CancelButton=cancel;
        void UpdateAction()=>run.Text=all.Checked?"确认清除全部":window.Checked?"去框选…":"清除当前板";
        foreach(var radio in new[]{current,window,all})radio.CheckedChanged+=(_,__)=>UpdateAction();
        UpdateAction();
        run.Click+=(_,__)=>DialogResult=all.Checked?DialogResult.Yes:window.Checked?DialogResult.Retry:DialogResult.OK;
    }
}
