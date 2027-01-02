using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Serialization;

namespace CadDrawingNumber;
internal sealed class StairForm:Form
{
    internal StairSpec Spec;
    readonly bool editing,linked;
    readonly TabControl tabs=new(){Dock=DockStyle.Left,Width=510};
    sealed class Canvas:PictureBox{
        internal Canvas(){SetStyle(ControlStyles.Selectable,true);TabStop=true;}
    }
    readonly Canvas preview=new(){Dock=DockStyle.Fill,BackColor=Color.FromArgb(13,22,30)};
    readonly Label status=new(){Dock=DockStyle.Bottom,Height=50,Padding=new Padding(10,5,0,0)};
    readonly Button ok=new(){Text="生成详图",Width=100,Height=32,BackColor=Color.Teal,ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
    readonly StairViewer viewer;
    StairSheet? sheet;
    DataGridView? barGrid;
    Label? spacingHint,dimensionHeading;
    void ShowSpacing(){
        if(loading||spacingHint==null)return;
        var bar=activeBar;
        spacingHint.Text="  "+(bar==null?"选中钢筋查看排布。灰色项自动计算，双层或双排填写总根数。":
            bar.AutoHook?$"{bar.编号} 号吊点弯筋    {bar.根数} 根    踏面、踢面净保护层 {Spec.保护层:0.##} mm":
            !bar.Regular?(bar.局部定位=="未定位"?"局部加强筋按件计数，直接填写根数。":$"{bar.编号} 号  {bar.局部定位}    {bar.根数} 根    边距 {bar.局部边距:0.##} mm    纵偏 {bar.局部纵偏:0.##} mm    按锚点校核根数。"):
            error!=""?"请先修正下方提示的参数。":
            bar.StandardHoop?$"{bar.编号} 号  {bar.排布范围}   {bar.Layout.Chain}   中心线 R{bar.折弯半径}   135° 直段 2×{bar.弯脚长} mm":
            $"{bar.编号} 号  {bar.排布范围}  {bar.Layout.Span:0.##} mm    "+
            (bar.LegacyBasis?$"旧模板{bar.根数方式}计数    ":"")+
            (bar.Layout.Layers==2?$"两层/排 {bar.Layout.PerLayer} + {bar.根数-bar.Layout.PerLayer} 根    ":"")+
            (bar.Layout.PerLayer==1?$"起距 {bar.Layout.Start:0.##}   末距 {bar.Layout.End:0.##}":bar.Layout.Chain)+
            (bar.布筋方式=="固定间距"?"    末端余量 "+bar.末端余量:""));
    }
    bool previewSchedule;
    StairBar? activeBar;
    bool loading;
    string error="";
    readonly Button review=new(){Tag="review",AutoSize=true,Height=28,Margin=new Padding(6,2,2,2),BackColor=Color.White,FlatStyle=FlatStyle.Flat};
    string[] reviewNotes=Array.Empty<string>();
    readonly System.Collections.Generic.HashSet<string> invalid=new();
    readonly Button place=new(){Width=100,Height=32};
    float zoom=1;
    PointF pan;
    Point? drag;
    internal StairForm(StairSpec spec,bool editing=false,bool linked=false){
        this.editing=editing;this.linked=linked;
        Spec=spec;Text="TYPC    /    预制楼梯（测试中）     ·     直梯段    mm";Font=new Font("Microsoft YaHei UI",9);
        Size=new Size(1240,800);MinimumSize=new Size(970,580);StartPosition=FormStartPosition.CenterScreen;
        var foot=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=47,Padding=new Padding(4),FlowDirection=FlowDirection.RightToLeft};
        void Btn(string name,Action act){
            var b=new Button{Text=name,AutoSize=true,Height=32};b.Click+=(_,_)=>act();foot.Controls.Add(b);
        }
        Btn("取消",()=>DialogResult=DialogResult.Cancel);foot.Controls.Add(ok);
        ok.Click+=(_,_)=>{if(ValidateChildren()&&ok.Enabled&&CheckSymbols())DialogResult=DialogResult.OK;};
        place.Text=linked?"同步更新":editing?"更新梯段":"布置梯段";
        place.Click+=(_,_)=>{if(ValidateChildren()&&place.Enabled&&CheckSymbols())DialogResult=DialogResult.Ignore;};
        foot.Controls.Add(place);
        Btn("选取已布置梯段",()=>DialogResult=DialogResult.Yes);
        Btn("识别侧面轮廓",()=>DialogResult=DialogResult.Retry);
        Btn("导出模板",()=>FileOp(false));Btn("导入模板",()=>FileOp(true));
        Btn("恢复样图",()=>{Spec=StairSpec.NewFlight();Build();});
        viewer=new StairViewer(tabs,preview,RefreshSheet);
        viewer.Toolbar.Controls.Add(review);
        var scan=new Button{Text="空间校核",Tag="review",AutoSize=true,Height=28,FlatStyle=FlatStyle.Flat,ForeColor=Color.Teal,BackColor=Color.White};
        viewer.Toolbar.Controls.Add(scan);
        scan.Click+=(_,_)=>{
            if(barGrid?.EndEdit()==false)return;
            RefreshSheet();
            if(error!=""){MessageBox.Show(this,error,"请先修正参数");return;}
            try{
                var scene=new StairScene(Spec);
                var hits=StairClashes.Check(Spec,scene);
                using var inspector=new StairInspection(scene,hits);
                if(inspector.ShowDialog(this)==DialogResult.OK&&inspector.Selected!=null)viewer.Locate(inspector.Selected);
            }catch(InvalidOperationException ex){MessageBox.Show(this,ex.Message,"空间校核");}
        };
        review.Click+=(_,_)=>{
            MessageBox.Show(this,error!=""?error:reviewNotes.Length==0?"当前未发现已检查的排布和对照问题。仍需人工复核。":
                string.Join("\n\n",reviewNotes),"配筋与对照复核",MessageBoxButtons.OK,MessageBoxIcon.Information);
        };
        Controls.Add(preview);Controls.Add(viewer);Controls.Add(viewer.Layers);Controls.Add(viewer.Toolbar);
        Controls.Add(tabs);Controls.Add(status);Controls.Add(foot);
        void Fit(){zoom=1;pan=PointF.Empty;preview.Invalidate();}
        preview.MouseWheel+=(_,e)=>{
            float next=Math.Max(1,Math.Min(16,zoom*(e.Delta>0?1.25f:.8f)));
            pan=new PointF(e.X-(e.X-pan.X)*next/zoom,e.Y-(e.Y-pan.Y)*next/zoom);
            zoom=next;if(zoom==1)Fit();preview.Invalidate();
        };
        preview.MouseEnter+=(_,_)=>{if(!ContainsFocus)preview.Focus();};
        preview.MouseDown+=(_,e)=>{preview.Focus();drag=e.Location;};
        preview.MouseUp+=(_,_)=>drag=null;
        preview.MouseMove+=(_,e)=>{if(drag.HasValue&&e.Button!=MouseButtons.None){
            pan=new PointF(pan.X+e.X-drag.Value.X,pan.Y+e.Y-drag.Value.Y);drag=e.Location;preview.Invalidate();
        }};
        preview.DoubleClick+=(_,_)=>Fit();
        tabs.SelectedIndexChanged+=(_,_)=>{tabs.Width=tabs.SelectedIndex==2?644:510;Fit();RefreshSheet();};preview.Paint+=(_,e)=>PaintSheet(e.Graphics);
        preview.Resize+=(_,_)=>preview.Invalidate();
        Build();
    }
    bool CheckSymbols(){
        var missing=Spec.Parts.Where(p=>p.Model==null).SelectMany(p=>new[]{p.代号+"-PM",p.代号+"-LM"}).Distinct()
            .Where(k=>!StairSymbols.Items.ContainsKey(k)).ToArray();
        if(missing.Length==0)return true;
        return MessageBox.Show(this,"外部图形缺失 "+string.Join("、",missing)+"。继续将使用示意符号。可取消后在埋件设置中选中相应行，点击“修改选中埋件”改用内置图块。","核对埋件",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)==DialogResult.OK;
    }
    void FileOp(bool read){
        try{
            using FileDialog d=read?new OpenFileDialog():new SaveFileDialog{FileName="楼梯参数.xml"};
            d.Filter="TYPC 楼梯模板|*.xml";if(d.ShowDialog(this)!=DialogResult.OK)return;
            var serializer=new XmlSerializer(typeof(StairSpec));
            if(read){
                using var input=XmlReader.Create(d.FileName,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1000000});
                var spec=(StairSpec)serializer.Deserialize(input);
                if(spec.Check()!="")throw new InvalidDataException(spec.Check());
                Spec=spec;Build();
            }else{
                if(!ok.Enabled)throw new InvalidDataException("请先检查参数");
                using var stream=File.Create(d.FileName);serializer.Serialize(stream,Spec);
            }
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"模板");}
    }
    void Build(){
        loading=true;barGrid=null;activeBar=null;invalid.Clear();
        while(tabs.TabCount>0)tabs.TabPages[0].Dispose();
        Panel page=null!;int pos=0;
        void Page(string title){
            var tab=new TabPage(title);tabs.TabPages.Add(tab);
            page=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Color.White};tab.Controls.Add(page);pos=5;
        }
        Label Heading(string text){
            var label=new Label{Text=text,Left=6,Top=pos,Width=460,Height=28,TextAlign=ContentAlignment.MiddleLeft,BackColor=Color.FromArgb(229,240,243),ForeColor=Color.FromArgb(20,86,98)};
            page.Controls.Add(label);pos+=33;return label;
        }
        void Fields(string names){
            int col=0;
            foreach(var item in names.Split(' ')){
                var pair=item.Split('/');string key=pair[0];var field=typeof(StairSpec).GetField(key);
                int left=10+230*col;
                page.Controls.Add(new Label{Left=left,Top=pos+3,Width=115,Text=pair.Length>1?string.Join("/",pair.Skip(1)):key});
                Control ctrl;
                if(field.GetValue(Spec) is bool v){
                    var check=new CheckBox{Checked=v};check.CheckedChanged+=(_,_)=>{field.SetValue(Spec,check.Checked);RefreshSheet();};ctrl=check;
                }else if(key=="挑出方向"){
                    var box=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};box.Items.AddRange(new[]{"无","左侧","右侧"});box.SelectedItem=Spec.挑出方向;
                    box.SelectedIndexChanged+=(_,_)=>{Spec.挑出方向=box.Text;Spec.ResetLengths();RefreshSheet();};ctrl=box;
                }else{
                    var txt=new TextBox{Text=field.GetValue(Spec).ToString()};
                    txt.TextChanged+=(_,_)=>{
                        try{var before=Spec.GeometryKey();field.SetValue(Spec,Convert.ChangeType(txt.Text,field.FieldType));if(before!=Spec.GeometryKey())Spec.ResetLengths();invalid.Remove(key);txt.BackColor=Color.White;}
                        catch{invalid.Add(key);txt.BackColor=Color.MistyRose;}
                        RefreshSheet();
                    };ctrl=txt;
                }
                ctrl.SetBounds(left+115,pos,105,25);page.Controls.Add(ctrl);
                col=1-col;if(col==0)pos+=31;
            }
            if(col==1)pos+=31;
        }
        bool Locked(StairBar r,string key)=>key switch{
            "根数"=>!r.ByCount,"间距"=>r.ByCount,"布筋方式"=>!r.Regular,
            "左距" or "右距"=>!r.Regular||r.AutoMargin,
            "纵筋端型" or "斜段内移" or "顶面距" or "底面距" or "端头净距"=>!r.IsRun,
            "上层错距"=>r.部位?.Contains("分布")!=true,
            "箍筋取值"=>r.长度方式!="双钩箍筋",
            "弯脚长" or "折弯半径"=>r.StandardHoop||(!r.AutoBend&&r.Shape!="U形"),
            "局部定位"=>r.Regular,
            "底下边距"=>r.局部定位!="销键回弯",
            "局部边距"=>r.局部定位=="未定位",
            "局部半径" or "局部端扣"=>r.局部定位!="吊点弯筋",
            "弯筋定位"=>r.局部定位!="吊点弯筋",
            "局部纵偏"=>r.AutoHook||r.局部定位!="吊点弯筋"&&r.局部定位!="吊点横筋",
            _=>false
        };
        DataGridView Grid(object data){
            var g=new DataGridView{Left=6,Top=pos,Width=462,Height=345,AllowUserToAddRows=true,AllowUserToDeleteRows=true,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.AllCells,RowHeadersWidth=25,BackgroundColor=Color.White,DataSource=data};
            if(data==Spec.Bars){
                barGrid=g;g.Width=598;
                g.DataSource=null;
                g.AutoGenerateColumns=false;
                void Column(string key,params string[] choices){
                    DataGridViewColumn col;
                    if(choices.Length==0)col=new DataGridViewTextBoxColumn();
                    else{
                        var box=new DataGridViewComboBoxColumn{FlatStyle=FlatStyle.Flat};
                        box.Items.AddRange(choices);col=box;
                    }
                    col.Name=col.DataPropertyName=col.HeaderText=key;
                    col.Frozen=key=="编号";
                    if(key is "料表单长" or "总长米" or "实际间距" or "末端余量" or "排布范围" or "单长差值" or "首跨" or "尾跨")col.ReadOnly=true;
                    g.Columns.Add(col);
                }
                Column("编号");Column("部位");Column("等级",StairBar.Models.Concat(Spec.Bars.Select(r=>r.等级)).Distinct().ToArray());Column("直径");
                Column("布筋方式","按间距均分","按根数均分","固定间距","两端调距","首跨调距","按件计数");
                Column("间距");Column("根数");Column("实际间距");Column("末端余量");Column("排布范围");
                g.Columns["间距"].HeaderText="给定间距";
                Column("长度方式","手填","固定单长","纵筋折线","梯宽直筋","顶宽直筋","顶部箍筋","底部箍筋","分段求和","弯折分布筋","双钩箍筋");
                Column("形状",StairBar.Shapes);
                Column("中心线公式",StairBar.CenterlineShapes);Column("公式参数");Column("料表单长");
                Column("分段");Column("调整");Column("单长");Column("总长米");Column("左距");Column("右距");
                Column("层位","自动","上层","下层");Column("顶段");Column("底段");Column("钩角");Column("销键端","两端","顶端","底端");g.Columns["钩角"].HeaderText="钩角 °";
                Column("纵筋端型","两端折弯","仅底折弯","仅顶折弯","斜直筋");
                Column("斜段内移");Column("顶面距");Column("底面距");Column("端头净距");
                Column("箍筋取值","规范","手填");Column("折弯半径");Column("弯脚长");Column("上层错距");
                g.Columns["折弯半径"].HeaderText="中心线R";
                g.Columns["箍筋取值"].ToolTipText="双钩箍筋按 GB 50666 第 5.3.4、5.3.6 条取值。并筋、搭接或特殊做法请按设计手填。";
                g.Columns["弯脚长"].ToolTipText="双钩箍筋每个 135° 弯钩末端的平直长度，单位 mm。";
                Column("局部定位","未定位","销键回弯","吊点弯筋","吊点横筋");
                Column("局部边距");Column("底下边距");Column("弯筋定位","按保护层","手填纵偏");Column("局部纵偏");Column("局部半径");Column("局部端扣");
                Column("对照单长");Column("单长差值");Column("首跨");Column("尾跨");
                g.Columns["顶段"].HeaderText="顶段 L1";g.Columns["底段"].HeaderText="底段 L3";
                g.Columns["部位"].Frozen=true;
                g.Columns["等级"].HeaderText="钢筋型号";
                g.Columns["等级"].MinimumWidth=91;
                g.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None;
                foreach(DataGridViewColumn col in g.Columns){
                    col.SortMode=DataGridViewColumnSortMode.NotSortable;
                    col.Width=col.Name switch{
                        "编号"=>42,"部位"=>70,"等级"=>91,"直径" or "根数"=>41,"间距" or "实际间距"=>68,"末端余量"=>68,
                        "长度方式"=>104,"布筋方式" or "局部定位" or "纵筋端型"=>99,"分段" or "公式参数"=>145,"中心线公式"=>126,"层位"=>72,_=>74
                    };
                }
                g.ColumnHeadersHeight=30;g.ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.False;
                g.Columns["分段"].MinimumWidth=110;
                g.Columns["形状"].MinimumWidth=108;
                g.EditingControlShowing+=(_,e)=>{
                    if(g.CurrentCell?.OwningColumn.Name=="布筋方式"&&e.Control is ComboBox box)
                        box.Items.Remove("按件计数");
                };
                g.CellFormatting+=(_,e)=>{
                    if(e.RowIndex<0||e.ColumnIndex<0||g.Rows[e.RowIndex].DataBoundItem is not StairBar bar)return;
                    var key=g.Columns[e.ColumnIndex].Name;
                    if(key=="形状"&&!bar.ChooseShape)e.Value=bar.Shape;
                    if(key=="箍筋取值"&&bar.长度方式!="双钩箍筋"||
                       (key is "折弯半径" or "弯脚长")&&!bar.AutoBend&&bar.Shape!="U形"){
                        e.Value="—";e.FormattingApplied=true;
                        e.CellStyle.BackColor=Color.FromArgb(234,240,243);return;
                    }
                    if(key=="单长差值"&&bar.对照单长>0&&Math.Abs(bar.料表单长-bar.对照单长)>=.5){
                        e.CellStyle.BackColor=Color.MistyRose;e.CellStyle.ForeColor=Color.Firebrick;return;
                    }
                    if(g.Columns[e.ColumnIndex].ReadOnly||Locked(bar,key)){
                        e.CellStyle.BackColor=Color.FromArgb(234,240,243);
                        e.CellStyle.ForeColor=Color.FromArgb(57,85,96);
                        if(key=="局部纵偏"&&bar.AutoHook||key=="间距"||key=="根数"&&bar.Layout.PerLayer==0){
                            e.Value="—";e.FormattingApplied=true;
                        }else if(key=="左距"||key=="右距"){
                            e.Value=bar.AutoMargin&&bar.Layout.PerLayer>0?bar.Layout.Start.ToString("0.##"):"—";
                            e.FormattingApplied=true;
                        }
                    }
                };
                g.Columns["总长米"].DefaultCellStyle.Format="0.####";
                g.DataSource=data;
                g.CurrentCellChanged+=(_,_)=>{
                    if(loading||g.IsDisposed||g!=barGrid)return;
                    activeBar=g.CurrentRow?.DataBoundItem as StairBar;
                    ShowSpacing();viewer.Highlight(activeBar);preview.Invalidate();
                };
                g.CellClick+=(_,e)=>{
                    if(e.RowIndex<0)return;
                    activeBar=g.Rows[e.RowIndex].DataBoundItem as StairBar;
                    ShowSpacing();viewer.Highlight(activeBar);preview.Invalidate();
                };
            }
            if(data==Spec.Parts){
                bool Unused(StairPart part,string field)=>part.SideHook?field=="H1":field=="距斜板底";
                g.CellFormatting+=(_,e)=>{
                    if(e.RowIndex<0||e.ColumnIndex<0||g.Rows[e.RowIndex].DataBoundItem is not StairPart part)return;
                    if(!Unused(part,g.Columns[e.ColumnIndex].Name))return;
                    e.CellStyle.BackColor=Color.FromArgb(234,240,243);
                    e.Value="—";e.FormattingApplied=true;
                };
                g.CellBeginEdit+=(_,e)=>{
                    if(g.Rows[e.RowIndex].DataBoundItem is StairPart part&&Unused(part,g.Columns[e.ColumnIndex].Name))
                        e.Cancel=true;
                };
            }
            g.EnableHeadersVisualStyles=false;
            g.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(229,240,243);
            g.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(246,249,251);
            g.RowTemplate.Height=26;
            if(data==Spec.Bars)g.DefaultCellStyle.SelectionBackColor=Color.Teal;
            g.DataBindingComplete+=(_,_)=>{
                if(data!=Spec.Parts||g.Columns["位置"]==null||g.Columns["位置"] is DataGridViewComboBoxColumn)return;
                int index=g.Columns["位置"].Index;
                var col=new DataGridViewComboBoxColumn{Name="位置",DataPropertyName="位置",HeaderText="位置",FlatStyle=FlatStyle.Flat};
                col.Items.AddRange("踏面","左侧","右侧");
                g.Columns.RemoveAt(index);g.Columns.Insert(index,col);
            };
            g.DataError+=(_,e)=>{e.ThrowException=false;e.Cancel=true;status.Text="请输入有效数字";};
            g.CellEndEdit+=(_,_)=>RefreshSheet();g.RowsRemoved+=(_,_)=>RefreshSheet();
            g.CurrentCellDirtyStateChanged+=(_,_)=>{if(g.IsCurrentCellDirty&&(g.CurrentCell is DataGridViewCheckBoxCell||g.CurrentCell is DataGridViewComboBoxCell))g.CommitEdit(DataGridViewDataErrorContexts.Commit);};
            g.CellValueChanged+=(_,e)=>{
                // Treat manual quantity edits as an explicit choice even on old templates.
                if(!loading&&data==Spec.Bars&&e.RowIndex>=0&&e.ColumnIndex>=0&&g.Columns[e.ColumnIndex].Name=="根数"&&
                   g.Rows[e.RowIndex].DataBoundItem is StairBar row&&row.Regular&&row.ByCount)
                    row.布筋方式="按根数均分";
                RefreshSheet();
            };
            g.CellBeginEdit+=(_,e)=>{
                if(data==Spec.Parts&&e.RowIndex<Spec.Parts.Count&&Spec.Parts[e.RowIndex].Model!=null&&
                    (g.Columns[e.ColumnIndex].Name=="规格"||g.Columns[e.ColumnIndex].Name=="名称")){
                    e.Cancel=true;status.Text="通过“修改选中埋件”切换型号或调整尺寸。";return;
                }
                if(data==Spec.Bars&&g.Rows[e.RowIndex].DataBoundItem is StairBar r){
                    var key=g.Columns[e.ColumnIndex].Name;
                    if((key is "纵筋端型" or "斜段内移" or "顶面距" or "底面距" or "端头净距")&&!r.IsRun){e.Cancel=true;status.Text="此参数仅用于纵筋及边缘加强筋。";return;}
                    if(key=="销键端"&&r.部位?.Contains("销键")!=true){e.Cancel=true;status.Text="只有销键加强筋可设置销键端。";return;}
                    if(key=="钩角"&&r.Shape!="双端斜钩"){e.Cancel=true;status.Text="钩角用于双端斜钩，按与水平线的夹角填写。";return;}
                    if((key=="顶段"||key=="底段")&&r.长度方式!="纵筋折线"||key=="层位"&&!r.IsRun&&r.局部定位!="销键回弯"){
                        e.Cancel=true;status.Text="端段用于纵筋折线，层位用于梯板纵筋和边缘加强筋。";return;
                    }
                    if(key=="形状"&&!r.ChooseShape){e.Cancel=true;status.Text="几何计算行由长度方式确定钢筋形状。";return;}
                    if(Locked(r,key)){e.Cancel=true;return;}
                    if(key=="单长"&&!r.EditableLength||
                       key=="调整"&&r.EditableLength||key=="分段"&&r.长度方式!="分段求和"&&r.长度方式!="固定单长"){
                        e.Cancel=true;status.Text="请先切换对应的长度方式或布筋方式。";return;
                    }
                }
                if(data==Spec.Parts&&e.RowIndex<Spec.Parts.Count&&g.Columns[e.ColumnIndex].DataPropertyName=="L1"&&Spec.Parts[e.RowIndex].居中){
                    e.Cancel=true;status.Text="取消居中后可调整 L1。";
                }
            };page.Controls.Add(g);pos+=352;return g;
        }
        Page("楼梯布置");
        var example=new Button{Text="载入 TB-1 对照样例",Left=6,Top=pos,Width=166,Height=29,FlatStyle=FlatStyle.Flat,ForeColor=Color.Teal};
        example.Click+=(_,_)=>{
            if(MessageBox.Show(this,"用 TB-1 替换窗口中的当前参数？未保存的改动将丢失。样例须复核，原 DWG 不会被修改。","载入对照样例",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK)return;
            Spec=StairSpec.Tb1();previewSchedule=false;Build();tabs.SelectedIndex=2;
        };
        page.Controls.Add(example);
        page.Controls.Add(new Label{Left=182,Top=pos+5,Width=290,Text="含弯折、局部筋定位及原图单长对照"});
        pos+=35;
        var batch=new Button{Left=6,Top=pos,Width=125,Height=29,Text="批量出图…"};
        var link=new Button{Left=140,Top=pos,Width=150,Height=29,Text=linked?"解除详图关联":"关联详图…",Enabled=editing};
        batch.Click+=(_,_)=>DialogResult=DialogResult.Abort;
        link.Click+=(_,_)=>{if(linked||ValidateChildren()&&ok.Enabled)DialogResult=DialogResult.No;};
        page.Controls.AddRange(new Control[]{batch,link,new Label{Left=298,Top=pos+5,Width=165,Text="两项均用 CAD 原生尺寸"}});
        pos+=34;
        Heading(linked?"  同步更新会重建关联详图块，请将人工补注放在块外。":"  先选取已布置梯段，再关联详图。批量出图读取已保存的梯段。");
        Heading("  01    梯段与踏步    /    下端 → 上端");Fields("编号 H/梯段高度H N/踏步个数N b/踏步宽b hs/首步高hs hw/尾步高hw B/梯段宽B t/斜板厚t b1/顶端宽b1 t1/顶端厚t1 b2/底端宽b2 t2/底端厚t2 挑出方向 tc/挑出宽tc 标高/底端标高");
        Heading("  02    销键孔    /    上口、下口、深度、端距、两侧边距");Fields("销键孔 D1/顶端上口D1 D2/顶端下口D2 S1/上口深S1 J1/端距J1 E1/左距E1 E2/右距E2 D3/底端上口D3 D4/底端下口D4 S2/上口深S2 J2/端距J2 E3/左距E3 E4/右距E4");
        Heading("  03    踏面与底面");Fields("防滑槽 槽数 槽宽 槽深 槽边距 槽距 滴水线 滴水边距 滴水宽 滴水深");
        Page("埋件设置");Heading("  踏步从下向上编号   ·   位置填 踏面 / 左侧 / 右侧");
        var add=new Button{Text="图库新增",Left=6,Top=pos,Width=120,Height=32,BackColor=Color.Teal,ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
        var edit=new Button{Text="修改选中埋件",Left=132,Top=pos,Width=134,Height=32};
        var details=new CheckBox{Text="生成内置埋件详图",Left=276,Top=pos+4,Width=190,Checked=Spec.埋件详图};
        details.CheckedChanged+=(_,_)=>{Spec.埋件详图=details.Checked;RefreshSheet();};
        page.Controls.AddRange(new Control[]{add,edit,details});pos+=38;
        var parts=Grid(Spec.Parts);
        void Pick(bool replace){
            if(!parts.EndEdit())return;
            var old=replace?parts.CurrentRow?.DataBoundItem as StairPart:null;
            if(replace&&old==null){status.Text="请先选中埋件行";return;}
            using var chooser=new EmbedPicker(old?.Model);
            if(chooser.ShowDialog(this)!=DialogResult.OK)return;
            var model=chooser.Model;
            var p=old??new StairPart{H1=Spec.B/2,位置=model.Kind=="DH"?"右侧":"踏面"};
            string code=old?.Model?.Kind==model.Kind?p.代号:model.Kind;
            int suffix=1;
            while(Spec.Parts.Any(q=>q!=p&&q.代号==code&&(q.Model?.Kind!=model.Kind||q.规格!=model.Size||!q.Model.Values.SequenceEqual(model.Values))))
                code=model.Kind+"-"+(++suffix);
            p.Model=model;p.代号=code;p.名称=model.Name;p.规格=model.Size;
            if(old==null)Spec.Parts.Add(p);
            int index=Spec.Parts.IndexOf(p);
            Spec.Parts.ResetItem(index);parts.CurrentCell=parts.Rows[index].Cells[0];RefreshSheet();
        }
        add.Click+=(_,_)=>Pick(false);edit.Click+=(_,_)=>Pick(true);
        Heading("  L1 从踏步高端量起，居中取半步。H1 为横距或侧面下距。");
        Heading("  侧面吊环长边平行斜板底。「距斜板底」沿法线量取，默认 75 mm。");
        Heading("  镜像按梯宽中心复制。外部/示意行可用「修改选中埋件」替换。");
        var library=new Button{Text="选择埋件 DWG 目录",Left=6,Top=pos,Width=170,Height=32};
        var clear=new Button{Text="卸载外部图库",Left=185,Top=pos,Width=140,Height=32};
        var info=new Label{Left=8,Top=pos+40,Width=450,Height=65};
        void UpdateLibrary(){
            info.Text=StairSymbols.Items.Count==0?"内置图库可用。外部 DWG 按代号-PM 和代号-LM 命名。":
                "外部图库已加载 "+string.Join("、",StairSymbols.Items.Keys)+"。缺图时使用示意符号，请核对立面偏移。";
            RefreshSheet();
        }
        library.Click+=(_,_)=>{
            using var d=new FolderBrowserDialog{Description="选择可信的本地埋件库（毫米）",ShowNewFolderButton=false};
            string path=@"D:\Program Files\TszCAD\TSYPC\Prg\楼梯埋件";
            if(Directory.Exists(path))d.SelectedPath=path;
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            try{StairSymbols.Load(d.SelectedPath);UpdateLibrary();}
            catch(Exception e){MessageBox.Show(this,e.Message,"埋件库");}
        };
        clear.Click+=(_,_)=>{StairSymbols.Items.Clear();UpdateLibrary();};
        page.Controls.AddRange(new Control[]{library,clear,info});UpdateLibrary();
        Page("配筋设置");Fields("混凝土 保护层 砼密度/砼密度kg/m³ 钢密度/钢密度kg/m³");var groups=new ComboBox{Left=6,Top=pos,Width=132,DropDownStyle=ComboBoxStyle.DropDownList};
        groups.Items.AddRange(new[]{"全部钢筋","梯板","端部","加强筋"});groups.SelectedIndex=0;
        var modes=new ComboBox{Left=145,Top=pos,Width=166,DropDownStyle=ComboBoxStyle.DropDownList};
        modes.Items.AddRange(new[]{"规格与数量","形状与长度","中心线料表","定位与端段","布筋与边距","纵筋端型","弯折与定位","局部加强筋","单长对照","全部参数"});modes.SelectedIndex=0;
        var clearBar=new Button{Text="取消高亮",Left=318,Top=pos-2,Width=146,Height=28};
        var standard=new Button{Text="端箍按规范",Left=470,Top=pos-2,Width=125,Height=28};
        page.Controls.AddRange(new Control[]{groups,modes,clearBar,standard});pos+=33;
        var bars=Grid(Spec.Bars);
        void Columns(){
            string[] fields={"等级 直径 布筋方式 间距 根数 实际间距","长度方式 形状 分段 单长 调整 总长米","直径 根数 中心线公式 公式参数 料表单长 总长米","层位 左距 右距 顶段 底段 钩角 销键端","布筋方式 间距 根数 实际间距 左距 右距 末端余量 首跨 尾跨",
                "层位 纵筋端型 斜段内移 顶面距 底面距 端头净距",
                "直径 长度方式 箍筋取值 折弯半径 弯脚长 上层错距 调整 单长",
                "局部定位 局部边距 底下边距 弯筋定位 局部纵偏 局部半径 局部端扣 钩角 销键端",
                "根数 单长 对照单长 单长差值 调整 总长米",""};
            foreach(string key in new[]{"左距","右距"})
                bars.Columns[key].Width=modes.SelectedIndex==4?48:65;
            foreach(string key in new[]{"调整","单长","折弯半径","弯脚长"})
                bars.Columns[key].Width=modes.SelectedIndex!=6?74:key is "调整" or "单长"?48:60;
            var keep=fields[modes.SelectedIndex].Split(' ');
            foreach(DataGridViewColumn col in bars.Columns)
                col.Visible=col.Frozen||modes.SelectedIndex==fields.Length-1||
                    (keep.Contains(col.Name)&&!(groups.Text=="端部"&&col.Name=="上层错距"));
        }
        modes.SelectedIndexChanged+=(_,_)=>{if(bars.EndEdit())Columns();};
        groups.SelectedIndexChanged+=(_,_)=>{
            if(!bars.EndEdit())return;
            bool all=groups.SelectedIndex==0;
            bars.AllowUserToAddRows=bars.AllowUserToDeleteRows=all;
            bars.DataSource=all?Spec.Bars:new System.ComponentModel.BindingList<StairBar>(Spec.Bars.Where(r=>r.Group==groups.Text).ToList());
            activeBar=bars.CurrentRow?.DataBoundItem as StairBar;
            Columns();RefreshSheet();
        };
        standard.Click+=(_,_)=>{
            if(!bars.EndEdit())return;
            if(Spec.ApplyHoopDefaults()==0){
                status.Text="未找到可切换的顶部或底部箍筋，手填单长、固定单长和独立公式保持原设置。";
                return;
            }
            groups.SelectedIndex=2;modes.SelectedIndex=6;
            RefreshSheet();bars.Refresh();
        };
        clearBar.Click+=(_,_)=>{activeBar=null;bars.ClearSelection();ShowSpacing();viewer.Highlight(activeBar);preview.Invalidate();};
        Columns();activeBar=null;
        spacingHint=new Label{Left=6,Top=pos,Width=598,Height=29,TextAlign=ContentAlignment.MiddleLeft,
            BackColor=Color.FromArgb(220,244,239),ForeColor=Color.FromArgb(9,84,76)};
        page.Controls.Add(spacingHint);pos+=33;
        Heading("  两端调距保持中间间距。首跨调距从右端起排，余量留在首跨。");
        Heading("  选行高亮。纵筋顶段、底段填 0 自动计算，取消折弯请改端型。");
        Heading("  双钩 135°，每钩直段取 10d 与 75 mm 较大值。特殊做法可手填。");
        Heading("  吊点弯筋按 TB-1 外包尺寸填写，端扣及半径须复核。");
        Heading("  中心线料表按样图 b1、b2 等外皮尺寸输入，D 为弯曲内径，d 取钢筋直径。");
        Heading("  分段求和示例 90+1140+90。手填单长含调整，0 表示待核。");
        Heading("  改尺寸后，固定单长保留，手填单长清零。固定规格可直接改单长。");
        var showTable=new CheckBox{Text="预览钢筋下料表及形状",Left=10,Top=pos,Width=300,Checked=previewSchedule};
        showTable.CheckedChanged+=(_,_)=>{previewSchedule=showTable.Checked;if(previewSchedule)viewer.ShowFlat();zoom=1;pan=PointF.Empty;RefreshSheet();};
        page.Controls.Add(showTable);
        var segments=new Button{Text="加强筋分段",Left=305,Top=pos,Width=150,Height=29};
        segments.Click+=(_,_)=>{
            if(!barGrid!.EndEdit())return;
            var rows=Spec.Bars.Where(r=>r.长度方式=="固定单长"&&(r.Shape=="回弯筋"||r.Shape=="双端斜钩")).ToArray();
            if(rows.Length==0){status.Text="请先将回弯筋或双端斜钩的长度方式设为固定单长。";return;}
            using var dlg=new Form{Text="加强筋分段    /    mm",Font=Font,ClientSize=new Size(600,Math.Min(530,145+rows.Length*73)),StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog};
            var panel=new Panel{Left=8,Top=42,Width=580,Height=dlg.ClientSize.Height-100,AutoScroll=true};
            dlg.Controls.Add(new Label{Left=16,Top=14,Width=570,Text="各段用 + 分隔。吊点弯筋填外包尺寸，其余填中心线展开长。"});
            dlg.Controls.Add(panel);
            var save=new Button{Text="确定",Left=380,Top=dlg.ClientSize.Height-44,Width=94,Height=32,DialogResult=DialogResult.OK};
            var cancel=new Button{Text="取消",Left=485,Top=save.Top,Width=92,Height=32,DialogResult=DialogResult.Cancel};
            dlg.Controls.AddRange(new Control[]{save,cancel});dlg.AcceptButton=save;dlg.CancelButton=cancel;
            var input=new TextBox[rows.Length];var notes=new Label[rows.Length];
            void UpdateTotals(){
                save.Enabled=true;
                for(int i=0;i<rows.Length;i++){
                    var r=rows[i];var value=input[i].Text;
                    var trial=r.LocalCopy();trial.分段=value;
                    var error=r.局部定位=="未定位"?Spec.CalculateLength(trial):Spec.LocalLengthCheck(trial);
                    if(error!="")save.Enabled=false;
                    notes[i].ForeColor=error==""?Color.Teal:Color.Firebrick;
                    notes[i].Text=error!=""?error:string.IsNullOrWhiteSpace(value)?"未填分段":"展开校核通过，单长 "+r.单长+" mm";
                }
            }
            for(int i=0;i<rows.Length;i++){
                var r=rows[i];int y=i*73;
                var order=r.Shape=="回弯筋"?"上直段 + 中心线弧长 + 下直段":r.局部定位=="吊点弯筋"?"外包标注 · 端段 + 水平 + 竖段 + 端段":"左斜钩 + 水平段 + 竖段 + 右斜钩";
                panel.Controls.Add(new Label{Left=8,Top=y+4,Width=550,Text=r.编号+" 号   "+r.部位+"    "+r.单长+" mm      "+order});
                input[i]=new TextBox{Left=8,Top=y+28,Width=190,Text=r.分段};
                notes[i]=new Label{Left=204,Top=y+30,Width=345,Height=40};
                panel.Controls.AddRange(new Control[]{input[i],notes[i]});
                input[i].TextChanged+=(_,_)=>UpdateTotals();
            }
            UpdateTotals();
            if(dlg.ShowDialog(this)!=DialogResult.OK)return;
            for(int i=0;i<rows.Length;i++)rows[i].分段=input[i].Text.Trim();
            viewer.ShowFlat();showTable.Checked=true;RefreshSheet();
        };
        page.Controls.Add(segments);
        var recount=new Button{Text="按锚点更新根数",Left=460,Top=pos,Width=145,Height=29};
        recount.Click+=(_,_)=>{
            if(!bars.EndEdit())return;
            var changes=Spec.Bars.Select(r=>(bar:r,n:Spec.AnchoredCount(r))).Where(p=>p.n>0&&p.n!=p.bar.根数).ToArray();
            if(changes.Length==0){status.Text="没有可更新的根数。无对应锚点时请检查销键孔、吊钉和局部定位。";return;}
            var summary=string.Join("\n",changes.Select(p=>$"{p.bar.编号} 号    {p.bar.根数} → {p.n} 根"));
            if(MessageBox.Show(this,summary,"按现有锚点修改局部筋根数",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            foreach(var change in changes)change.bar.根数=change.n;
            bars.Refresh();RefreshSheet();
        };
        page.Controls.Add(recount);
        Page("出图设置");dimensionHeading=Heading("");
        Fields("图名 图号 对照砼重/对照砼重(t) 比例/详图比例1∶ 标注比例/标注比例1∶ 字高/纸面字高 行距/纸面行距 列距/纸面列距 图框 分图/模板配筋分图 钢筋表 附件表 信息表 显示编号 优先天正/优先天正标注 加强筋详图 单长取整/计算单长取整 逐级标注/逐级标注踏步");
        var showNotes=new CheckBox{Text="布置说明",Left=12,Top=pos+4,AutoSize=true,Checked=Spec.布置说明};
        var editNotes=new Button{Text="文本编辑…",Left=125,Top=pos,Width=105,Height=28};
        page.Controls.Add(showNotes);page.Controls.Add(editNotes);
        page.Controls.Add(new Label{Left=240,Top=pos+5,Width=218,Text="支持参数替换和 TXT 导入导出"});
        pos+=35;
        showNotes.CheckedChanged+=(_,_)=>{Spec.布置说明=showNotes.Checked;RefreshSheet();};
        editNotes.Click+=(_,_)=>{
            using var editor=new StairNoteEditor(Spec);
            if(editor.ShowDialog(this)!=DialogResult.OK)return;
            Spec.说明=editor.Template;Spec.说明钢筋简写=editor.Steel;
            RefreshSheet();
        };
        Heading("  尺寸按整毫米显示，默认合并等间距踏步。");
        Heading("  独立标注比例填 1～200，使用 CAD 原生标注。取消勾选且填 0 跟随详图。");
        Heading("  默认使用 CAD 原生标注及样图斜划线。勾选优先天正且比例填 0 时使用天正当前样式。");
        Heading("  导出模板保存全部参数、钢筋和埋件，可用于下一梯段。");
        loading=false;RefreshSheet();
    }
    void RefreshSheet(){
        if(loading||IsDisposed||Disposing)return;
        error=invalid.Count>0?"检查数字输入":Spec.Check();
        if(dimensionHeading!=null)dimensionHeading.Text="  图纸与布局    /    模型空间 1:1    /    "+
            (invalid.Contains("标注比例")||!(Spec.DimensionScale>=1&&Spec.DimensionScale<=200)?"请检查标注比例":
            Spec.UseTianzheng?"优先天正标注（天正当前比例）":$"CAD 原生标注 1∶{Spec.DimensionScale:0.##}");
        ShowSpacing();barGrid?.Invalidate();
        sheet=null;
        if(error==""){
            if(!viewer.Enabled3D)sheet=new StairSheet(Spec,tabs.SelectedIndex==2&&previewSchedule?4:tabs.SelectedIndex);
            status.Text=$"{Spec.编号}    总长 {Spec.L:0.##}    中间步高 {Spec.Rise:0.###}    坡角 {Math.Atan(Spec.Slope)*180/Math.PI:0.0}°    毛体积 {Spec.Volume():0.000} m³    |    {(viewer.Enabled3D?"三维仅供查看，生成详图仍为二维":"滚轮缩放，拖动平移，双击复位")}。非加工依据。";
            if(tabs.SelectedIndex==2){
                int pending=Spec.Bars.Count(r=>r.料表单长<=0);
                status.Text=pending>0?$"{pending} 项单长待核，暂不合计。特殊筋可填固定单长或选择分段求和。":
                    $"单件钢筋  {Spec.Bars.Sum(r=>r.根数)} 根    总长 {Spec.Bars.Sum(r=>r.总长米):0.####} m    重量 {Spec.Bars.Sum(r=>r.Kg(Spec.钢密度)):0.000} kg    请复核弯钩及弯曲调整。";
            }
        }else status.Text=error;
        reviewNotes=error==""?Spec.Review().ToArray():Array.Empty<string>();
        review.Text=error!=""?"输入有误":reviewNotes.Length>0?$"待复核 {reviewNotes.Length} 项":"配筋复核";
        review.ForeColor=reviewNotes.Length>0||error!=""?Color.Firebrick:Color.Teal;
        viewer.SetModel(viewer.Enabled3D&&error==""?Spec:null,tabs.SelectedIndex==2?activeBar:null);
        place.Enabled=ok.Enabled=error=="";status.ForeColor=ok.Enabled?Color.Teal:Color.Firebrick;preview.Invalidate();
    }
    void PaintSheet(Graphics g){
        if(sheet==null)return;
        g.TranslateTransform(pan.X,pan.Y);g.ScaleTransform(zoom,zoom);
        var points=sheet.Marks.SelectMany(m=>m.Points).ToArray();
        float minX=points.Min(p=>p.X)-2*(float)sheet.DimensionText*(float)sheet.DimensionScale,maxY=points.Max(p=>p.Y);
        float w=points.Max(p=>p.X)-minX+10*(float)(Spec.字高*Spec.比例),d=maxY-points.Min(p=>p.Y);
        float k=Math.Min((preview.Width-44)/w,(preview.Height-48)/d);
        if(k<=0)return;
        PointF Map(PointF p)=>new((p.X-minX)*k+22,(maxY-p.Y)*k+(preview.Height-d*k)/2);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var focus=tabs.SelectedIndex==2?activeBar:null;
        foreach(var m in sheet.Marks.OrderBy(m=>focus!=null&&m.Bar==focus)){
            var p=m.Points.Select(Map).ToArray();var a=p[0];
            bool selected=focus!=null&&m.Bar==focus;
            using var pen=new Pen(selected?Color.FromArgb(255,192,62):focus!=null&&m.Bar!=null?Color.FromArgb(87,112,128):m.Color switch{1=>Color.Salmon,2=>Color.Gold,3=>Color.LightGreen,4=>Color.Cyan,6=>Color.Violet,8=>Color.SlateGray,_=>Color.WhiteSmoke},(selected&&m.Text==""?1.8f:1f)/zoom);
            if(m.Text!=""){
                using var font=new Font(Font.FontFamily,Math.Max(1,(float)m.Height*k*1.2f),GraphicsUnit.Pixel);
                if(m.Centered){
                    var saved=g.Save();
                    var size=g.MeasureString(m.Text,font);
                    g.TranslateTransform(a.X,a.Y);
                    g.ScaleTransform(Math.Min(1,k*(float)m.MaxWidth/size.Width),1);
                    g.DrawString(m.Text,font,pen.Brush,-size.Width/2,-size.Height/2);
                    g.Restore(saved);
                }else g.DrawString(m.Text,font,pen.Brush,a.X,a.Y-font.Height);
            }else if(m.Radius>0){float r=Math.Max(1/zoom,(float)m.Radius*k);g.DrawEllipse(pen,a.X-r,a.Y-r,2*r,2*r);}
            else if(m.Layer=="PUB_DIM"){
                bool v=a.X==p[1].X;var q=v?new PointF(p[2].X,a.Y):new PointF(a.X,p[2].Y);
                using var ext=new Pen(Color.FromArgb(125,pen.Color),1/zoom);
                g.DrawLine(ext,a,q);g.DrawLine(ext,p[1],p[2]);g.DrawLine(pen,q,p[2]);
                float tick=k*(float)Spec.DimensionScale*.8f;
                if(tick*zoom>=1)foreach(var pt in new[]{q,p[2]})
                    g.DrawLine(pen,pt.X-tick,pt.Y+tick,pt.X+tick,pt.Y-tick);

                float span=Math.Abs(p[2].X-q.X+p[2].Y-q.Y);
                string value=StairSheet.Millimetres(Math.Abs(v?m.Points[1].Y-m.Points[0].Y:m.Points[1].X-m.Points[0].X));
                if(m.DimensionOverride!="")value=m.DimensionOverride.Replace("<>",value);
                using var dimFont=new Font(Font.FontFamily,Math.Max(1,k*(float)m.Height),GraphicsUnit.Pixel);
                var sz=g.MeasureString(value,dimFont);
                float fit=Math.Min(1,(span-1/zoom)/sz.Width);
                float labelX=(q.X+p[2].X)/2;
                if(m.EdgeDirection!=0&&fit<.7f){
                    bool left=m.EdgeDirection<0;
                    labelX=left?q.X-sz.Width*.6f:p[2].X+sz.Width*.6f;
                    fit=1;
                }
                if(fit<.48f)continue;
                var saved=g.Save();
                g.TranslateTransform(labelX,(q.Y+p[2].Y)/2);
                if(v)g.RotateTransform(-90);
                g.ScaleTransform(fit,1);
                g.DrawString(value,dimFont,Brushes.WhiteSmoke,-sz.Width/2,-sz.Height-tick*.35f);
                g.Restore(saved);
            }else if(m.Closed)g.DrawPolygon(pen,p);else g.DrawLines(pen,p);
        }
    }
}
