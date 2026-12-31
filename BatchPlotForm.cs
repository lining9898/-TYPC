using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CadDrawingNumber.UI;

namespace CadDrawingNumber;

internal sealed class BatchPlotForm : Form
{
    private readonly PlotMemory memory;
    private readonly string defaultPrefix;
    internal readonly TitleRules Rules=new TitleRules();
    internal string[] LayerNames=new string[0];
    private readonly ComboBox mode=new ComboBox(), device=new ComboBox(), media=new ComboBox(),
        style=new ComboBox(), order=new ComboBox(), filter=new ComboBox();
    private readonly TextBox prefix=new TextBox(), folder=new TextBox();
    private readonly ListView list=new ListView();
    private readonly Label summary=new Label();
    private readonly Button start;
    private readonly List<PrintSheet> source;
    private readonly Func<string,string[]> getMedia;
    private bool filling,editingIndex,changingOrder;
    private int printDirection,indexDirection;
    private List<PrintSheet> printOrder;
    private List<PrintSheet>? indexOrder;
    private readonly Label orderStatus=new Label();
    private readonly Button printTab,indexTab;
    private IEnumerable<PrintSheet> VisibleRows(List<PrintSheet> rows)=>
        rows.Where(s=>filter.SelectedIndex==0||s.Name==filter.Text);
    internal PrintSheet[] IndexPages=>VisibleRows(indexOrder??printOrder).Where(s=>s.Selected).ToArray();
    private readonly CheckBox index=new CheckBox{Text="同时生成 CAD 表格和 Excel 目录"};
    internal bool MakeIndex=>index.Checked||Mode==3;
    internal int Mode=>mode.SelectedIndex;
    internal string Device=>device.Text;
    internal string Media=>media.Text;
    internal string Style=>style.SelectedIndex>0?style.Text:"";
    internal string ModelStyle="";
    internal PlotStyleOptions ModelOptions=new PlotStyleOptions(false,true,false);
    internal PlotStyleOptions? Options {get;private set;}
    internal Func<string>? StyleFolders;
    internal Func<string[]>? ReloadStyles;
    internal string Folder=>folder.Text.Trim();
    internal string Prefix=>prefix.Text.Trim();
    internal PrintSheet[] Pages=>VisibleRows(printOrder).Where(s=>s.Selected).ToArray();
    private readonly ComboBox template=new ComboBox();
    private readonly NumericUpDown firstNumber=new NumericUpDown{Minimum=1,Maximum=99999,Value=1};
    internal int StartNumber=>(int)firstNumber.Value;
    internal string FileFor(PrintSheet page,int offset)=>page.NamedPdf(template.Text,Prefix,StartNumber+offset);
    internal bool NeedsResize(PrintSheet page)=>Media==Auto && Mode<2 && page.Format!=null &&
        page.Format.Match(media.Items.Cast<string>()).Length==0;
    internal PrintSheet? SamplePage {get;private set;}
    internal PrintSheet? PreviewPage {get;private set;}
    internal const string Auto="按图框自动匹配（国标）";
    internal string PaperFor(PrintSheet page)
    {
        if(Media!=Auto)return Media;
        if(page.Format==null)return "";
        var names=media.Items.Cast<string>();
        string match=page.Format.Match(names);
        if(match.Length>0 || Mode>=2)return match;
        // Vector PDF fallback. A borderless virtual medium is required.
        return names.FirstOrDefault(n=>n.IndexOf("full_bleed_A0_",StringComparison.OrdinalIgnoreCase)>=0)??"";
    }
    internal BatchPlotForm(List<PrintSheet> sheets,string[] devices,string[] styles,
        Func<string,string[]> papers,string directory,string name,bool onlyIndex=false,PlotMemory? preferences=null)
    {
        memory=preferences??new PlotMemory();
        defaultPrefix=name;
        memory.ReadRules(Rules);
        foreach(var sheet in sheets)sheet.RestoreFormat(memory);
        source=sheets;getMedia=papers;printOrder=PrintSheet.Sort(source,0);
        Text=ModernToolPanel.TitleText+"   |   批量打印";
        ClientSize=new Size(788,598);FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;
        Font=new Font("Microsoft YaHei UI",9);ForeColor=TypcBlue.Ink;BackColor=Color.White;
        void Put(Control c,int x,int y,int w,int h=28){c.SetBounds(x,y,w,h);Controls.Add(c);}
        void Field(string label,Control c,int x,int y,int w)
        {
            Put(new Label{Text=label,TextAlign=ContentAlignment.MiddleLeft},x,y,68);
            if(c is ComboBox box){box.DropDownStyle=ComboBoxStyle.DropDownList;box.DropDownWidth=Math.Max(w,320);}
            Put(c,x+70,y+2,w);
        }
        Button Btn(string text,int x,int y,int w,Action click)
        {
            var b=new Button{Text=text,FlatStyle=FlatStyle.Flat,BackColor=TypcBlue.Tint,ForeColor=TypcBlue.Accent};
            b.FlatAppearance.BorderSize=0;b.Click+=(_,__)=>click();Put(b,x,y,w,31);return b;
        }
        printTab=Btn("打印顺序",20,14,105,()=>SwitchList(false));
        indexTab=Btn("目录顺序",129,14,105,()=>SwitchList(true));
        Btn("跟随打印",246,14,90,()=>{indexOrder=null;SwitchList(editingIndex);});
        orderStatus.ForeColor=TypcBlue.Muted;orderStatus.TextAlign=ContentAlignment.MiddleRight;
        Put(orderStatus,343,14,425,31);
        Field("图框来源",filter,20,58,320);Field("排序方式",order,430,58,268);
        filter.Items.Add("框选范围内的国标图框");
        filter.Items.AddRange(sheets.Select(s=>s.Name).Distinct().ToArray());
        order.Items.AddRange(new[]{"从左到右，逐行向下","从右到左，逐行向下","从上到下，逐列向右","从下到上，逐列向右","手动排序","按图号排序"});
        filter.SelectedIndex=order.SelectedIndex=0;
        filter.SelectedIndexChanged+=(_,__)=>RefreshList();        order.SelectedIndexChanged+=(_,__)=>{
            if(changingOrder)return;
            int direction=order.SelectedIndex;
            var rows=direction==4?new List<PrintSheet>(editingIndex?indexOrder??printOrder:printOrder):PrintSheet.Sort(source,direction);
            if(editingIndex){indexOrder=rows;indexDirection=direction;}
            else {printOrder=rows;printDirection=direction;}
            SwitchList(editingIndex);
        };
        list.View=View.Details;list.CheckBoxes=true;list.FullRowSelect=true;list.GridLines=false;
        list.LabelEdit=false;list.MultiSelect=false;list.HideSelection=false;
        list.Columns.Add("顺序",57);list.Columns.Add("图号",76);list.Columns.Add("图名",116);
        list.Columns.Add("图纸比例",72);list.Columns.Add("图幅",72);list.Columns.Add("纸张 (mm)",92);
        list.Columns.Add("名义出图比例",94);list.Columns.Add("输出文件名",148);list.Columns.Add("子项",102);list.Columns.Add("图签图幅",90);list.Columns.Add("来源",128);list.Columns.Add("图框宽 × 高",128);list.Columns.Add("左下角坐标",140);
        Put(list,20,96,748,195);
        Shown+=(_,__)=>UpdateCount();
        list.ItemChecked+=(_,e)=>{
            if(filling || !Visible || !(e.Item.Tag is PrintSheet row))return;
            row.Selected=e.Item.Checked;
            BeginInvoke((Action)(()=>{if(!IsDisposed)UpdateCount();}));
        };
        var formats=new ContextMenuStrip();
        list.Disposed+=(_,__)=>formats.Dispose();
        list.MouseClick+=(_,e)=>{
            if(e.Button!=MouseButtons.Left)return;
            var hit=list.HitTest(e.Location);
            if(hit.Item==null||hit.SubItem!=hit.Item.SubItems[4])return;
            var page=(PrintSheet)hit.Item.Tag;
            if(page.Candidates.Length<2)return;
            while(formats.Items.Count>0)formats.Items[0].Dispose();
            var batch=new ToolStripMenuItem($"应用到已勾选的同尺寸图框（{Pages.Count(page.SameSize)} 张）");
            foreach(var candidate in page.Candidates)
            {
                string text=$"{candidate.Label}    {candidate.Long} × {candidate.Short} mm    1:{page.Denominator(candidate)}";
                var one=new ToolStripMenuItem(text){Checked=page.Format==candidate&&!page.NeedsChoice};
                one.Click+=(_,__)=>ApplyFormat(page,candidate,false);
                formats.Items.Add(one);
                batch.DropDownItems.Add(text,null,(_,__)=>ApplyFormat(page,candidate,true));
            }
            formats.Items.Add(new ToolStripSeparator());
            batch.Enabled=page.Selected&&Pages.Count(page.SameSize)>1;
            formats.Items.Add(batch);
            formats.Items.Add("恢复自动识别并清除此尺寸记忆",null,(_,__)=>ApplyFormat(page,null,false));
            formats.Show(list,e.Location);
        };
        list.MouseDoubleClick+=(_,e)=>{
            var hit=list.HitTest(e.Location);
            if(hit.Item!=null && hit.Location!=ListViewHitTestLocations.StateImage)EditTitle();
        };
        list.AllowDrop=true;
        list.ItemDrag+=(_,e)=>{if(e.Item is ListViewItem row)list.DoDragDrop(row.Index,DragDropEffects.Move);};
        list.DragOver+=(_,e)=>e.Effect=e.Data.GetDataPresent(typeof(int))?DragDropEffects.Move:DragDropEffects.None;
        list.DragDrop+=(_,e)=>{
            if(!(e.Data.GetData(typeof(int)) is int from))return;
            var p=list.PointToClient(new Point(e.X,e.Y));
            MoveRow(from,list.GetItemAt(p.X,p.Y)?.Index??list.Items.Count-1);
        };
        Btn("全选",20,299,62,()=>SetAll(true));Btn("全不选",88,299,72,()=>SetAll(false));
        Btn("编辑图签",166,299,86,EditTitle);
        Btn("打印设置",258,299,86,()=>{
            if(Pages.Length==0){MessageBox.Show(this,"请先勾选同版式的图框。");return;}
            using var settings=new TitleOptionsForm(Rules,LayerNames);
            if(settings.ShowDialog(this)==DialogResult.OK){
                memory.StoreRules(Rules);memory.Save();
                DialogResult=DialogResult.Retry;
            }
        });
        Btn("置顶",360,299,55,()=>Shift(int.MinValue));
        Btn("上移",419,299,55,()=>Shift(-1));
        Btn("下移",478,299,55,()=>Shift(1));
        Btn("置底",537,299,55,()=>Shift(int.MaxValue));
        summary.TextAlign=ContentAlignment.MiddleRight;Put(summary,596,299,172,32);
        Field("输出方式",mode,20,344,250);Field("打印设备",device,360,344,338);
        Field("纸张",media,20,384,250);media.DropDownWidth=520;
        Field("打印样式",style,360,384,276);
        var configure=Btn("设置",713,383,55,EditPlotStyle);
        Field("文件前缀",prefix,20,424,250);prefix.Text=name;
        Field("输出目录",folder,360,424,276);folder.Text=directory;
        Btn("浏览",713,423,55,()=>{
            using var picker=new FolderBrowserDialog{SelectedPath=Folder};
            if(picker.ShowDialog(this)==DialogResult.OK)folder.Text=picker.SelectedPath;
        });
        Field("文件命名",template,20,464,370);
        template.DropDownStyle=ComboBoxStyle.DropDown;
        template.Items.AddRange(new[]{"[图号]_[图名]","[子项]_[图号]_[图名]","[序号]_[图号]_[图名]","[前缀]_[序号]","[图号]","[图名]","[序号]"});
        template.SelectedIndex=0;
        Field("起始序号",firstNumber,515,464,183);
        firstNumber.ValueChanged+=(_,__)=>UpdateCount();
        prefix.TextChanged+=(_,__)=>UpdateCount();
        template.TextChanged+=(_,__)=>UpdateCount();
        Btn("选样框同步",20,501,116,()=>{
            SamplePage=null;
            if(Pages.Length==0){MessageBox.Show(this,"请先勾选需要处理的图框。");return;}
            DialogResult=DialogResult.Ignore;
        });
        Put(new Label{Text="黄色 * 图幅待确认，单击图幅可修改或批量应用。红色文件名表示重名。",ForeColor=TypcBlue.Muted},145,508,620,26);
        Put(index,20,544,320,31);
        Btn("生成目录",316,544,101,()=>{mode.SelectedIndex=3;Confirm();});
        var preview=Btn("打印预览",425,544,105,()=>{
            var selected=list.SelectedItems.Count>0?(PrintSheet)list.SelectedItems[0].Tag:Pages.FirstOrDefault();
            if(selected==null||Device.Length==0||PaperFor(selected).Length==0)
            {MessageBox.Show(this,"请选中一张可匹配纸张的图纸。");return;}
            PreviewPage=selected;
            DialogResult=DialogResult.Yes;
        });
        var menu=new ContextMenuStrip();
        list.ContextMenuStrip=menu;
        list.Disposed+=(_,__)=>menu.Dispose();
        list.MouseDown+=(_,e)=>{
            if(e.Button!=MouseButtons.Right)return;
            var clicked=list.GetItemAt(e.X,e.Y);
            list.SelectedItems.Clear();
            if(clicked!=null)clicked.Selected=true;
        };
        var show=menu.Items.Add("打印预览",null,(_,__)=>preview.PerformClick());
        var sample=menu.Items.Add("设置图名图号",null,(_,__)=>{
            if(list.SelectedItems.Count!=1||!list.SelectedItems[0].Checked)return;
            SamplePage=(PrintSheet)list.SelectedItems[0].Tag;
            DialogResult=DialogResult.Ignore;
        });
        menu.Items.Add("编辑图签与图幅",null,(_,__)=>EditTitle());
        menu.Items.Add("刷新清单",null,(_,__)=>RefreshList());
        menu.Opening+=(_,e)=>{
            e.Cancel=list.SelectedItems.Count!=1;
            if(e.Cancel)return;
            show.Enabled=preview.Enabled;
            sample.Enabled=list.SelectedItems[0].Checked;
        };
        var cancel=Btn("取消",544,544,92,()=>DialogResult=DialogResult.Cancel);
        CancelButton=cancel;
        start=Btn("开始输出",648,544,120,Confirm);start.BackColor=TypcBlue.Accent;start.ForeColor=Color.White;
        style.Items.Add("沿用模型设置");style.Items.AddRange(styles);style.SelectedIndex=0;
        mode.Items.AddRange(new[]{"单张 PDF","合并 PDF","打印机","仅生成目录"});
        device.SelectedIndexChanged+=(_,__)=>LoadPaper();
        mode.SelectedIndexChanged+=(_,__)=>{
            configure.Enabled=preview.Enabled=Mode!=3;
            bool file=Mode!=2;
            template.Enabled=Mode==0;
            index.Enabled=device.Enabled=media.Enabled=style.Enabled=Mode!=3;
            index.Checked=Mode==3;
            start.Text=Mode==3?"生成目录":"开始输出";
            device.Items.Clear();media.Items.Clear();
            if(Mode==3){SwitchList(true);return;}
            SwitchList(false);
            device.Items.AddRange(devices.Where(d=>file?d.IndexOf("PDF",StringComparison.OrdinalIgnoreCase)>=0 && d.EndsWith(".pc3",StringComparison.OrdinalIgnoreCase):
                !d.Equals("None",StringComparison.OrdinalIgnoreCase) && d.IndexOf("PDF",StringComparison.OrdinalIgnoreCase)<0)
                .OrderByDescending(d=>d.Equals("DWG To PDF.pc3",StringComparison.OrdinalIgnoreCase)).ToArray());
            if(device.Items.Count>0)device.SelectedIndex=0;
        };
        mode.SelectedIndex=onlyIndex?3:memory.Num("output",0,0,2);
        if(!onlyIndex)
        {
            int savedDevice=device.FindStringExact(memory.Get("device"));
            if(savedDevice>=0)
            {
                device.SelectedIndex=savedDevice;
                int savedPaper=media.FindStringExact(memory.Get("paper"));
                if(savedPaper>=0)media.SelectedIndex=savedPaper;
            }
            else if(Mode==2)device.SelectedIndex=-1;
            int savedStyle=style.FindStringExact(memory.Get("style"));
            if(savedStyle>=0)style.SelectedIndex=savedStyle;
            index.Checked=memory.Get("makeIndex")=="1";
        }
        Options=PlotStyleOptions.Read(memory);
        void IndicateOptions()=>configure.Text=Options?.WithStyles==false?"设置*":"设置";
        IndicateOptions();
        configure.Click+=(_,__)=>IndicateOptions();
        style.SelectionChangeCommitted+=(_,__)=>{
            if(Options!=null&&style.SelectedIndex>0)
                Options=new PlotStyleOptions(true,Options.Lineweights,Options.Transparency);
            IndicateOptions();
        };
        if(Directory.Exists(memory.Get("folder")))folder.Text=memory.Get("folder");
        if(memory.Get("prefix").Length>0)prefix.Text=memory.Get("prefix");
        string pattern=memory.Get("template",template.Text);
        int position=template.FindStringExact(pattern);
        template.SelectedIndex=position<0?template.Items.Add(pattern):position;
        firstNumber.Value=memory.Num("first",1,1,99999);
        printDirection=memory.Num("sort",0,0,5);
        printOrder=PrintSheet.Sort(source,printDirection);
        indexDirection=memory.Num("indexSort",-1,0,5);
        if(indexDirection>=0)indexOrder=PrintSheet.Sort(source,indexDirection);
        media.SelectedIndexChanged+=(_,__)=>{if(!filling&&media.SelectedIndex>=0)RefreshList();};
        SwitchList(onlyIndex);
    }

    internal void ApplyFormat(PrintSheet page,SheetFormat? choice,bool batch)
    {
        if(choice!=null&&Mode!=3&&Media!=Auto&&Media.Length>0)
        {
            if(MessageBox.Show(this,"当前使用固定纸张。是否切换为按图框自动匹配，让各张图幅决定输出纸张？","图幅设置",
                MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
            media.SelectedIndex=0;
        }
        foreach(var target in batch?Pages.Where(page.SameSize):new[]{page})
            target.ChooseFormat(choice,memory);
        if(!memory.Save())MessageBox.Show(this,"本次修改已应用，未能保存图幅记忆。");
        RefreshList();
        foreach(ListViewItem row in list.Items)
            if(row.Tag==page){row.Selected=true;row.EnsureVisible();break;}
    }

    private void EditPlotStyle()
    {
        var defaults=Options??new PlotStyleOptions(Style.Length>0||ModelOptions.WithStyles,
            ModelOptions.Lineweights,ModelOptions.Transparency);
        using var dlg=new PlotStyleDialog(style.Items.Cast<string>().ToArray(),style.SelectedIndex,
            ModelStyle,defaults,ModelOptions,StyleFolders,ReloadStyles);
        if(dlg.ShowDialog(this)!=DialogResult.OK)return;
        style.Items.Clear();style.Items.AddRange(dlg.Tables);
        style.SelectedIndex=dlg.Selection;
        Options=dlg.SelectionOptions;
    }

    private void EditTitle()
    {
        if(list.SelectedItems.Count==0){MessageBox.Show(this,"请先选中需要编辑的一行。");return;}
        var item=list.SelectedItems[0];
        var page=(PrintSheet)item.Tag;
        using var box=new Form{Text="编辑图签 · 仅用于本次出图及目录",Font=Font,ClientSize=new Size(432,240),
            FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,MaximizeBox=false,MinimizeBox=false};
        var number=new TextBox{Text=page.Number,Left=70,Top=18,Width=340};
        var title=new TextBox{Text=page.Title,Left=70,Top=58,Width=340};
        var scale=new TextBox{Text=page.DrawingScale,Left=70,Top=98,Width=340};
        if(scale.Text.Length==0)box.Text="图纸比例留空时自动换算  "+page.FrameScale;
        var size=new ComboBox{Left=70,Top=138,Width=340,DropDownStyle=ComboBoxStyle.DropDownList};
        size.Items.Add("自动识别");
        foreach(var candidate in page.Candidates)size.Items.Add($"{candidate.Label}   {candidate.Short} × {candidate.Long} mm");
        size.SelectedIndex=page.Format==null||page.NeedsChoice?0:Array.IndexOf(page.Candidates,page.Format)+1;
        int original=size.SelectedIndex;
        size.Enabled=page.Candidates.Length>1;
        box.Controls.Add(new Label{Text="图幅",Top=140,Left=16,Width=48});
        box.Controls.Add(size);
        var save=new Button{Text="确定",Left=310,Top=190,Width=100,Height=30,DialogResult=DialogResult.OK};
        box.Controls.AddRange(new Control[]{new Label{Text="图号",Top=20,Left=16,Width=48},number,
            new Label{Text="图名",Top=60,Left=16,Width=48},title,new Label{Text="比例",Top=100,Left=16,Width=48},scale,save});
        box.AcceptButton=save;
        if(box.ShowDialog(this)!=DialogResult.OK)return;

        item.SubItems[1].Text=page.Number=number.Text.Trim();
        item.SubItems[2].Text=page.Title=title.Text.Trim();
        item.SubItems[3].Text=page.DrawingScale=scale.Text.Trim();
        if(size.Enabled&&size.SelectedIndex!=original)ApplyFormat(page,size.SelectedIndex>0?page.Candidates[size.SelectedIndex-1]:null,false);
        else RefreshList();
    }

    private void LoadPaper()
    {
        media.Items.Clear();
        if(Device.Length==0)return;
        try
        {
            var names=getMedia(Device);
            if(names.Length==0)return;
            media.Items.Add(Auto);
            media.Items.AddRange(names);

            media.SelectedIndex=0;
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"读取纸张失败");}
    }

    private void SwitchList(bool directory)
    {
        editingIndex=directory;
        printTab.BackColor=directory?TypcBlue.Tint:TypcBlue.Accent;
        printTab.ForeColor=directory?TypcBlue.Accent:Color.White;
        indexTab.BackColor=directory?TypcBlue.Accent:TypcBlue.Tint;
        indexTab.ForeColor=directory?Color.White:TypcBlue.Accent;
        orderStatus.Text=(indexOrder==null?"目录跟随打印顺序":"目录独立排序")+"   ·   拖动行调整顺序";
        changingOrder=true;
        order.SelectedIndex=directory && indexOrder!=null?indexDirection:printDirection;
        changingOrder=false;
        RefreshList();
    }

    private void Shift(int delta)
    {
        if(list.SelectedIndices.Count==0)return;
        int i=list.SelectedIndices[0];
        MoveRow(i,delta==int.MaxValue?list.Items.Count-1:delta==int.MinValue?0:i+delta);
    }

    private void MoveRow(int from,int to)
    {
        if(from==to||from<0||to<0||from>=list.Items.Count||to>=list.Items.Count)return;
        var rows=editingIndex?(indexOrder??=new List<PrintSheet>(printOrder)):printOrder;
        var moved=(PrintSheet)list.Items[from].Tag;
        int target=rows.IndexOf((PrintSheet)list.Items[to].Tag);
        rows.Remove(moved);rows.Insert(target,moved);
        if(editingIndex)indexDirection=4;else printDirection=4;
        SwitchList(editingIndex);
        list.Items[to].Selected=true;list.Items[to].Focused=true;list.EnsureVisible(to);
    }

    internal void RefreshList()
    {
        if(printDirection==5)printOrder=PrintSheet.Sort(source,5);
        if(indexOrder!=null&&indexDirection==5)indexOrder=PrintSheet.Sort(source,5);
        PrintSheet.DetectFormats(source);
        list.BeginUpdate();filling=true;
        try
        {
            list.Items.Clear();
            foreach(var s in VisibleRows(editingIndex?indexOrder??printOrder:printOrder))
                list.Items.Add(new ListViewItem(new[]{"",s.Number,s.Title,s.EffectiveScale,s.Paper.Split(' ')[0]+(s.NeedsChoice?" *":""),s.Dimensions,s.OutputScale(Mode==3||Media==Auto?"":Media),"",s.Subproject,s.TitlePaper,s.Name,
                    $"{s.Width:0.#} × {s.Height:0.#}",$"{s.Left:0}, {s.Bottom:0}"})
                    {Tag=s,Checked=s.Selected});
        }
        finally {filling=false;list.EndUpdate();}
        UpdateCount();
    }
    private void SetAll(bool selected)
    {
        filling=true;
        foreach(ListViewItem item in list.Items){item.Checked=selected;((PrintSheet)item.Tag).Selected=selected;}
        filling=false;UpdateCount();
    }
    private void UpdateCount()
    {
        int n=0;
        filling=true;
        var positions=Pages.Select((sheet,i)=>new{sheet,i}).ToDictionary(p=>p.sheet,p=>p.i);
        var duplicates=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(Mode==0)foreach(var group in Pages.Select(FileFor).GroupBy(nm=>nm,StringComparer.OrdinalIgnoreCase))
            if(group.Count()>1)duplicates.Add(group.Key);
        foreach(ListViewItem item in list.Items)
        {
            var page=(PrintSheet)item.Tag;
            string value=page.Selected?(StartNumber+n++).ToString("00"):"—";
            item.SubItems[7].Text=positions.TryGetValue(page,out int pos)?
                (Mode==0?FileFor(page,pos):Mode==1?Prefix+".pdf":""):"";
            item.UseItemStyleForSubItems=false;
            item.SubItems[4].BackColor=page.NeedsChoice?Color.FromArgb(255,232,135):Color.White;
            item.SubItems[4].ForeColor=page.NeedsChoice?Color.FromArgb(112,67,0):TypcBlue.Ink;
            var filename=item.SubItems[7];
            bool clash=duplicates.Contains(filename.Text);
            filename.BackColor=clash?Color.FromArgb(255,221,221):Color.White;
            filename.ForeColor=clash?Color.DarkRed:TypcBlue.Ink;
            if(item.Text!=value)item.Text=value;
        }
        filling=false;
        summary.Text=$"已选 {n} / {list.Items.Count} 张";
    }
    private void Remember()
    {
        if(Mode!=3)
        {
            memory.Set("output",Mode);memory.Set("device",Device);
            memory.Set("paper",Media);memory.Set("style",Style);
            memory.Set("styleOptions",Options?.Encode()??"");
            memory.Set("makeIndex",MakeIndex?1:0);
        }
        memory.Set("folder",Folder);memory.Set("prefix",Prefix==defaultPrefix?"":Prefix);
        memory.Set("template",template.Text);memory.Set("first",StartNumber);
        memory.Set("sort",printDirection==4?0:printDirection);
        memory.Set("indexSort",indexOrder==null||indexDirection==4?-1:indexDirection);
        memory.StoreRules(Rules);
        if(!memory.Save())MessageBox.Show(this,"无法保存本机配置，本次输出仍可继续。");
    }

    private void Confirm()
    {
        string error=Pages.Length==0?"请勾选图纸。":
            Mode!=3&&(Device.Length==0||Media.Length==0)?"请选择可用设备和纸张。":
            Mode!=3&&Pages.Any(s=>PaperFor(s).Length==0)?"设备没有匹配纸张或图框未识别，请检查对应行、换设备或手选纸张。":
            (Mode!=2||MakeIndex)&&(!Directory.Exists(Folder)||!PrintSheet.ValidPrefix(Prefix))?"请检查输出目录和文件前缀。":"";
        if(Mode==0 && Pages.Select(FileFor).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Pages.Length)
            error="输出文件名重复，请在文件命名中加入 [序号]。";
        if(error.Length!=0){MessageBox.Show(this,error,"批量打印");return;}
        int pending=Pages.Count(s=>s.NeedsChoice);
        if(Mode!=3&&pending>0)
        {
            string output=Media==Auto?"按清单推定图幅输出":"按所选固定纸张输出";
            if(MessageBox.Show(this,$"有 {pending} 张图纸的黄色图幅尚未确认。继续将{output}。\n选择“否”返回清单核对。","图幅待确认",
                MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        }
        if(Mode==2 && MessageBox.Show(this,$"确认将 {Pages.Length} 张图纸发送到 {Device}？","确认打印",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        Remember();
        DialogResult=DialogResult.OK;
    }
}
