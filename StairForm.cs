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
    readonly TabControl tabs=new(){Dock=DockStyle.Left,Width=510};
    readonly PictureBox preview=new(){Dock=DockStyle.Fill,BackColor=Color.FromArgb(13,22,30)};
    readonly Label status=new(){Dock=DockStyle.Bottom,Height=50,Padding=new Padding(10,5,0,0)};
    readonly Button ok=new(){Text="生成详图",Width=100,Height=32,BackColor=Color.Teal,ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
    StairSheet? sheet;
    bool loading;
    string error="";
    readonly System.Collections.Generic.HashSet<string> invalid=new();
    internal StairForm(StairSpec spec){
        Spec=spec;Text="TYPC    /    测试中     ·     直梯段    mm";Font=new Font("Microsoft YaHei UI",9);
        Size=new Size(1190,780);MinimumSize=new Size(900,550);StartPosition=FormStartPosition.CenterScreen;
        var foot=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=47,Padding=new Padding(4),FlowDirection=FlowDirection.RightToLeft};
        void Btn(string name,Action act){
            var b=new Button{Text=name,AutoSize=true,Height=32};b.Click+=(_,_)=>act();foot.Controls.Add(b);
        }
        Btn("取消",()=>DialogResult=DialogResult.Cancel);foot.Controls.Add(ok);
        ok.Click+=(_,_)=>{if(ValidateChildren()&&ok.Enabled)DialogResult=DialogResult.OK;};
        Btn("识别侧面轮廓",()=>DialogResult=DialogResult.Retry);
        Btn("导出模板",()=>FileOp(false));Btn("导入模板",()=>FileOp(true));
        Btn("恢复样图",()=>{Spec=StairSpec.Sample();Build();});
        Controls.Add(preview);Controls.Add(tabs);Controls.Add(status);Controls.Add(foot);
        tabs.SelectedIndexChanged+=(_,_)=>RefreshSheet();preview.Paint+=(_,e)=>PaintSheet(e.Graphics);
        preview.Resize+=(_,_)=>preview.Invalidate();
        Build();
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
        loading=true;invalid.Clear();
        while(tabs.TabCount>0)tabs.TabPages[0].Dispose();
        Panel page=null!;int pos=0;
        void Page(string title){
            var tab=new TabPage(title);tabs.TabPages.Add(tab);
            page=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Color.White};tab.Controls.Add(page);pos=5;
        }
        void Heading(string text){
            page.Controls.Add(new Label{Text=text,Left=6,Top=pos,Width=460,Height=28,TextAlign=ContentAlignment.MiddleLeft,BackColor=Color.FromArgb(229,240,243),ForeColor=Color.FromArgb(20,86,98)});
            pos+=33;
        }
        void Fields(string names){
            int col=0;
            foreach(var item in names.Split(' ')){
                var pair=item.Split('/');string key=pair[0];var field=typeof(StairSpec).GetField(key);
                int left=10+230*col;
                page.Controls.Add(new Label{Left=left,Top=pos+3,Width=115,Text=pair.Length>1?pair[1]:key});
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
        void Grid(object data){
            var g=new DataGridView{Left=6,Top=pos,Width=462,Height=345,AllowUserToAddRows=true,AllowUserToDeleteRows=true,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.AllCells,RowHeadersWidth=25,BackgroundColor=Color.White,DataSource=data};
            g.DataError+=(_,e)=>{e.ThrowException=false;e.Cancel=true;status.Text="请输入有效数字";};
            g.CellEndEdit+=(_,_)=>RefreshSheet();g.RowsRemoved+=(_,_)=>RefreshSheet();
            g.CurrentCellDirtyStateChanged+=(_,_)=>{if(g.IsCurrentCellDirty&&g.CurrentCell is DataGridViewCheckBoxCell)g.CommitEdit(DataGridViewDataErrorContexts.Commit);};
            g.CellValueChanged+=(_,_)=>RefreshSheet();page.Controls.Add(g);pos+=352;
        }
        Page("楼梯布置");Heading("  01    梯段与踏步    /    下端 → 上端");Fields("编号 H/梯段高度H N/踏步个数N b/踏步宽b hs/首步高hs hw/尾步高hw B/梯段宽B t/斜板厚t b1/顶端宽b1 t1/顶端厚t1 b2/底端宽b2 t2/底端厚t2 挑出方向 tc/挑出宽tc 标高/底端标高");
        Heading("  02    销键孔    /    上口、下口、深度、端距、两侧边距");Fields("销键孔 D1/顶端上口D1 D2/顶端下口D2 S1/上口深S1 J1/端距J1 E1/左距E1 E2/右距E2 D3/底端上口D3 D4/底端下口D4 S2/上口深S2 J2/端距J2 E3/左距E3 E4/右距E4");
        Heading("  03    踏面与底面");Fields("防滑槽 槽数 槽宽 槽深 槽边距 槽距 滴水线 滴水边距 滴水宽 滴水深");
        Page("埋件设置");Heading("  踏步从下向上编号   ·   位置填 踏面 / 左侧 / 右侧");Grid(Spec.Parts);
        Heading("  L1 从踏步高端量起，居中取半步。H1 为横距或侧面下距。");
        Heading("  镜像按梯宽中心复制。末行新增，选整行按 Delete 删除。");
        Page("配筋设置");Fields("混凝土 保护层 砼密度/砼密度kg/m³ 钢密度/钢密度kg/m³");Heading("  加工表    /    直径、单长、间距均为 mm，单长填 0 表示待核");Grid(Spec.Bars);
        Heading("  排布按根数和边距均分。间距为设计标注，需核对。");
        Heading("  改尺寸后须重填加工长度。图中加强筋为位置示意。");
        Page("出图设置");Heading("  图纸与布局    /    模型空间 1:1，标注沿用天正当前设置");
        Fields("图名 图号 比例/详图比例1∶ 字高/纸面字高 行距/纸面行距 列距/纸面列距 图框 分图/模板配筋分图 钢筋表 附件表 信息表 显示编号 说明");
        Heading("  天正逐点标注    /    自由标注，关闭自动总尺寸");
        Heading("  导出模板保存全部参数、钢筋和埋件，可用于下一梯段。");
        loading=false;RefreshSheet();
    }
    void RefreshSheet(){
        if(loading||IsDisposed||Disposing)return;
        error=invalid.Count>0?"检查数字输入":Spec.Check();
        sheet=null;
        if(error==""){
            sheet=new StairSheet(Spec,tabs.SelectedIndex);
            status.Text=$"{Spec.编号}    总长 {Spec.L:0.##}    中间步高 {Spec.Rise:0.###}    坡角 {Math.Atan(Spec.Slope)*180/Math.PI:0.0}°    毛体积 {Spec.Volume():0.000} m³    |    样图参数仅供复核，非加工依据。";
        }else status.Text=error;
        ok.Enabled=error=="";status.ForeColor=ok.Enabled?Color.Teal:Color.Firebrick;preview.Invalidate();
    }
    void PaintSheet(Graphics g){
        if(sheet==null)return;
        var points=sheet.Marks.SelectMany(m=>m.Points).ToArray();
        float minX=points.Min(p=>p.X),maxY=points.Max(p=>p.Y);
        float w=points.Max(p=>p.X)-minX+10*(float)(Spec.字高*Spec.比例),d=maxY-points.Min(p=>p.Y);
        float k=Math.Min((preview.Width-44)/w,(preview.Height-48)/d);
        if(k<=0)return;
        PointF Map(PointF p)=>new((p.X-minX)*k+22,(maxY-p.Y)*k+(preview.Height-d*k)/2);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        foreach(var m in sheet.Marks){
            var p=m.Points.Select(Map).ToArray();var a=p[0];
            using var pen=new Pen(m.Color switch{1=>Color.Salmon,2=>Color.Gold,3=>Color.LightGreen,4=>Color.Cyan,6=>Color.Violet,8=>Color.SlateGray,_=>Color.WhiteSmoke});
            if(m.Text!=""){
                using var font=new Font(Font.FontFamily,Math.Max(1,(float)m.Height*k*1.2f),GraphicsUnit.Pixel);
                g.DrawString(m.Text,font,pen.Brush,a.X,a.Y-font.Height);
            }else if(m.Radius>0){float r=Math.Max(1,(float)m.Radius*k);g.DrawEllipse(pen,a.X-r,a.Y-r,2*r,2*r);}
            else if(m.Layer=="PUB_DIM"){
                bool v=a.X==p[1].X;var q=v?new PointF(p[2].X,a.Y):new PointF(a.X,p[2].Y);
                g.DrawLines(pen,new[]{a,q,p[2],p[1]});
                if(tabs.SelectedIndex!=3 && (Math.Abs(p[2].X-q.X)>30 || Math.Abs(p[2].Y-q.Y)>16))g.DrawString((Math.Abs(p[2].X-q.X+p[2].Y-q.Y)/k).ToString("0.##"),Font,pen.Brush,(q.X+p[2].X)/2-10,(q.Y+p[2].Y)/2-15);
            }else if(m.Closed)g.DrawPolygon(pen,p);else g.DrawLines(pen,p);
        }
    }
}
