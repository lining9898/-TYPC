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
            grid.Rows.Add(layers[i],counts[i],Roles[prefs.Num("layer."+layers[i],0,0,4)]);
        Add(new Label{Text="跨越支座单独提示，不受伸入限值影响。独立线和开放轮廓按较近支座边估算。"},16,368,580,24);
        var run=new Button{Text="开始检查"};Add(run,382,402,104,32);
        var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel};Add(cancel,498,402,96,32);
        CancelButton=cancel;
        run.Click+=(_,__)=>{
            grid.EndEdit();
            var roles=Enumerable.Range(0,layers.Length).Select(Role).ToArray();
            if(!roles.Any(r=>r==3||r==4)||!roles.Any(r=>r==1||r==2))
            {MessageBox.Show(this,"请选择梁墙或柱图层，以及叠合板或后浇带图层。");return;}
            if(WidthLimit<=Limit){MessageBox.Show(this,"支座最大宽度须大于允许伸入深度。");return;}
            prefs.Set("limit",Limit);prefs.Set("width",WidthLimit);
            for(int i=0;i<layers.Length;i++)prefs.Set("layer."+layers[i],roles[i]);
            DialogResult=DialogResult.OK;
        };
    }
}

internal sealed class SlabResults:Form
{
    readonly ListView list=new ListView();
    internal int Selected{get;private set;}=-1;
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
    internal SlabResults(string summary,string[][] rows)
    {
        Text="TYPC  ·  叠合板轮廓检查结果";Font=new Font("Microsoft YaHei UI",9);
        ClientSize=new Size(930,385);StartPosition=FormStartPosition.CenterParent;
        MinimumSize=new Size(710,340);
        var title=new Label{Text=summary,Dock=DockStyle.Top,Height=56,Padding=new Padding(12,8,5,0)};
        list.Dock=DockStyle.Fill;list.View=View.Details;list.FullRowSelect=true;list.MultiSelect=false;list.HideSelection=false;
        list.HeaderStyle=ColumnHeaderStyle.Nonclickable;
        foreach(var c in new[]{"问题","类别","轮廓图层","距离 (mm)","超出 (mm)","量取方式","位置 X, Y"})
            list.Columns.Add(c,c=="轮廓图层"?145:c=="位置 X, Y"?188:c=="量取方式"?170:94);
        foreach(var row in rows)list.Items.Add(new ListViewItem(row));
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
        var probe=new Button{Text="点查板边",Size=new Size(108,29),DialogResult=DialogResult.Retry};
        footer.Controls.Add(close);footer.Controls.Add(locate);footer.Controls.Add(probe);CancelButton=close;
        Controls.Add(list);Controls.Add(title);Controls.Add(footer);
    }
}

internal sealed class SlabProbeForm:Form
{
    internal SlabProbeForm(string report)
    {
        Text="TYPC  ·  点查板边";Font=new Font("Microsoft YaHei UI",9);
        ClientSize=new Size(780,408);StartPosition=FormStartPosition.CenterParent;
        var content=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
            BackColor=Color.White,Text=report};
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=46,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(5)};
        var back=new Button{Text="返回列表",Size=new Size(105,29),DialogResult=DialogResult.Cancel};
        var copy=new Button{Text="复制明细",Size=new Size(104,29)};
        copy.Click+=(_,__)=>{
            try{Clipboard.SetText(report);copy.Text="已复制";}
            catch(System.Runtime.InteropServices.ExternalException){MessageBox.Show(this,"剪贴板暂不可用，请稍后重试。");}
        };
        footer.Controls.Add(back);footer.Controls.Add(copy);CancelButton=back;
        Controls.Add(content);Controls.Add(footer);
        Shown+=(_,__)=>content.Select(0,0);
    }
}
