using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CadDrawingNumber;

internal sealed class StairViewer:Control
{
    readonly StairRaster camera=new();
    readonly Timer settle=new(){Interval=130};
    Point? drag;
    bool orbit;
    StairScene? scene;
    StairBar? focus;
    internal readonly FlowLayoutPanel Toolbar=new(){Dock=DockStyle.Top,AutoSize=true,BackColor=Color.FromArgb(231,240,245),Padding=new Padding(3,2,3,2)};
    internal readonly FlowLayoutPanel Layers=new(){Dock=DockStyle.Bottom,AutoSize=true,BackColor=Color.FromArgb(20,39,56),Padding=new Padding(7,5,5,5),Visible=false};
    internal bool Enabled3D {get;private set;}
    readonly Button mode;
    StairClashes.Hit? hit;
    internal void Locate(StairClashes.Hit issue){
        if(!Enabled3D)mode.PerformClick();
        hit=issue;camera.Issue=issue;
        camera.Zoom=4;camera.PanX=camera.PanY=0;
        Highlight(issue.Bar);
    }
    internal void ShowFlat(){if(Enabled3D)mode.PerformClick();}
    internal StairViewer(TabControl tabs,Control flat,Action refresh){
        Dock=DockStyle.Fill;Visible=false;BackColor=Layers.BackColor;
        SetStyle(ControlStyles.ResizeRedraw|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint,true);
        Button Tool(string text,int width,Action run){
            var b=new Button{Text=text,Width=width,Height=28,FlatStyle=FlatStyle.Flat,
                Margin=new Padding(2),BackColor=Color.White,ForeColor=Color.FromArgb(23,75,98),Visible=false};
            b.FlatAppearance.BorderSize=0;b.Click+=(_,_)=>run();Toolbar.Controls.Add(b);return b;
        }
        mode=Tool("三维预览",86,()=>{});
        mode.BackColor=Color.Teal;mode.ForeColor=Color.White;mode.Visible=true;
        Tool("轴测",52,()=>View(.55,.47));Tool("正视",52,()=>View(0,0));
        Tool("俯视",52,()=>View(0,Math.PI/2));Tool("端视",52,()=>View(Math.PI/2,0));
        var expand=Tool("收起参数",82,()=>tabs.Visible=!tabs.Visible);
        var tip=new Label{Text="切换查看梯段、钢筋和预埋件",AutoSize=true,ForeColor=Color.FromArgb(65,96,111),Margin=new Padding(9,8,2,2)};
        Toolbar.Controls.Add(tip);
        tabs.VisibleChanged+=(_,_)=>expand.Text=tabs.Visible?"收起参数":"展开参数";
        mode.Click+=(_,_)=>{
            Enabled3D=!Enabled3D;
            if(!Enabled3D)tabs.Visible=true;
            foreach(Control c in Toolbar.Controls)if(c!=mode&&c.Tag as string!="review")c.Visible=c==tip?!Enabled3D:Enabled3D;
            mode.Text=Enabled3D?"二维预览":"三维预览";
            flat.Visible=!Enabled3D;Layers.Visible=Visible=Enabled3D;
            refresh();
        };
        string[] names={"混凝土","纵筋","分布筋","端部筋","埋件","局部筋"};
        for(int i=0;i<names.Length;i++){
            int index=i;
            var check=new CheckBox{Checked=true,Text=names[i],AutoSize=true,Margin=new Padding(4,5,6,3),
                ForeColor=Color.FromArgb(StairRaster.Colors[i]|unchecked((int)0xff000000))};
            check.CheckedChanged+=(_,_)=>{camera.Visible[index]=check.Checked;Invalidate();};
            Layers.Controls.Add(check);
        }
        var caption=new Label{Text="混凝土透明度",AutoSize=true,Margin=new Padding(6,6,0,0),ForeColor=Color.WhiteSmoke};
        var alpha=new TrackBar{Maximum=100,Value=100-camera.Opacity,SmallChange=5,LargeChange=10,Width=112,AutoSize=false,Height=27,TickStyle=TickStyle.None};
        alpha.ValueChanged+=(_,_)=>{camera.Opacity=100-alpha.Value;Moving();};
        Layers.Controls.AddRange(new Control[]{caption,alpha});
        settle.Tick+=(_,_)=>{settle.Stop();Invalidate();};
        MouseDown+=(_,e)=>{if(e.Button==MouseButtons.None)return;Focus();drag=e.Location;orbit=e.Button==MouseButtons.Left;Capture=true;Cursor=Cursors.SizeAll;};
        MouseCaptureChanged+=(_,_)=>{if(!Capture){drag=null;Cursor=Cursors.Default;Invalidate();}};
        MouseUp+=(_,_)=>{Capture=false;};
        MouseMove+=(_,e)=>{
            if(!drag.HasValue)return;
            int dx=e.X-drag.Value.X,dy=e.Y-drag.Value.Y;drag=e.Location;
            if(orbit){
                camera.Yaw+=dx*.009;
                camera.Pitch=Math.Max(-Math.PI/2,Math.Min(Math.PI/2,camera.Pitch+dy*.009));
            }else{camera.PanX+=dx;camera.PanY+=dy;}
            Moving();
        };
        MouseWheel+=(_,e)=>{
            double next=Math.Min(16,Math.Max(.25,camera.Zoom*(e.Delta>0?1.2:1/1.2)));
            double ratio=next/camera.Zoom;
            camera.PanX=camera.PanX*ratio+(e.X-Width*.5)*(1-ratio);
            camera.PanY=camera.PanY*ratio+(e.Y-Height*.5)*(1-ratio);
            camera.Zoom=next;Moving();
        };
        DoubleClick+=(_,_)=>View(.55,.47);
    }
    void Moving(){settle.Stop();settle.Start();Invalidate();}
    void View(double yaw,double pitch){
        hit=null;camera.Issue=null;
        camera.Yaw=yaw;camera.Pitch=pitch;camera.Zoom=1;camera.PanX=camera.PanY=0;Invalidate();
    }
    internal void SetModel(StairSpec? s,StairBar? bar){
        if(hit!=null)View(.55,.47);
        scene=s==null?null:new StairScene(s);Highlight(bar);
    }
    internal void Highlight(StairBar? bar){focus=bar!=null&&scene?.Unplaced.Contains(bar.编号)!=true?bar:null;unplaced=bar!=null&&focus==null?bar.编号:null;Invalidate();}
    string? unplaced;
    protected override void Dispose(bool disposing){
        if(disposing){settle.Dispose();camera.Dispose();}
        base.Dispose(disposing);
    }
    protected override void OnPaint(PaintEventArgs e){
        if(Width<30||Height<30)return;
        var g=e.Graphics;
        void Note(string text,int y,Color color){
            TextRenderer.DrawText(g,text,Font,new Rectangle(13,y,Width-24,22),color,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
        if(scene==null){Note("请先修正下方提示的参数",12,Color.Salmon);return;}
        int margin=Height>260?48:0;
        int height=Height-2*margin;
        var bmp=camera.Render(scene,Width,height,drag.HasValue||settle.Enabled,focus);
        g.Clear(Color.FromArgb(9,22,34));
        using(var top=new SolidBrush(Color.FromArgb(20,39,56)))g.FillRectangle(top,0,0,Width,margin);
        g.InterpolationMode=InterpolationMode.Bilinear;g.PixelOffsetMode=PixelOffsetMode.Half;
        g.DrawImage(bmp,new Rectangle(0,margin,Width,height),0,0,bmp.Width,bmp.Height,GraphicsUnit.Pixel);
        if(hit!=null){
            float x=(float)(Width*.5+camera.PanX),y=(float)(Height*.5+camera.PanY);
            using var pen=new Pen(Color.FromArgb(255,88,65),2);
            g.DrawEllipse(pen,x-15,y-15,30,30);
            g.DrawLine(pen,x-22,y,x+22,y);g.DrawLine(pen,x,y-22,x,y+22);
        }
        if(margin==0)return;
        Note(scene.Title,4,Color.WhiteSmoke);
        string selected=hit!=null?"    空间校核 · 黄色高亮相交位置的构件":unplaced!=null?$"    {unplaced} 号未定位":focus==null?"":$"    选中 {focus.编号} 号 · {focus.部位}";
        Note($"三维已建模    钢筋 {scene.BarCount} 根    埋件 {scene.PartCount} 处"+selected,26,Color.FromArgb(114,221,217));
        string missing=scene.Unplaced.Count==0?"":"    未定位钢筋 "+string.Join("、",scene.Unplaced)+" 号";
        if(scene.External>0)missing+="    外部埋件仅标中心";
        Note(hit==null?"孔槽及埋件示意"+missing:hit.ToString(),Height-47,Color.FromArgb(243,198,123));
        Note("左键旋转    右键平移    滚轮缩放    双击复位",Height-24,Color.LightSteelBlue);
        if(Width<390)return;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        void Axis(string label,int x,int y,int z,Color color){
            var d=camera.Direction(x,y,z);
            float ax=Width-52,ay=Height-94,bx=ax+29*(float)d.X,by=ay+29*(float)d.Y;
            using var pen=new Pen(color,2);
            g.DrawLine(pen,ax,ay,bx,by);
            using var brush=new SolidBrush(color);g.DrawString(label,Font,brush,bx-5+(float)d.X*9,by-8+(float)d.Y*9);
        }
        Axis("X",1,0,0,Color.Salmon);Axis("Y",0,1,0,Color.LightGreen);Axis("Z",0,0,1,Color.LightSkyBlue);
    }
}
