using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace CadDrawingNumber;

internal sealed class EmbedPicker:Form
{
    internal EmbedModel Model;
    readonly Panel preview=new(){BackColor=Color.FromArgb(15,32,48)};
    readonly Panel inputs=new();
    readonly Label source=new(),message=new(),title=new();
    readonly Button apply=new(){Text="确定",DialogResult=DialogResult.OK,BackColor=Color.Teal,ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
    readonly FlowLayoutPanel tiles=new(){WrapContents=true,AutoScroll=true};
    internal EmbedPicker(EmbedModel? current){
        Model=current?.Copy()??EmbedModel.Catalog().Single(m=>m.Kind=="DJ");
        Text="TYPC  ·  埋件图库    /    mm";Font=new Font("Microsoft YaHei UI",9);
        StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=MinimizeBox=false;ClientSize=new Size(870,552);BackColor=Color.White;
        void Add(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
        Add(new Label{Text="选择埋件    /    重新选择恢复示例尺寸",ForeColor=Color.Teal},16,18,420,26);
        Add(tiles,12,48,426,414);
        foreach(var option in EmbedModel.Catalog()){
            var tile=new Button{Width=130,Height=96,FlatStyle=FlatStyle.Flat,Tag=option,Text=option.Kind+"  "+option.Name,TextAlign=ContentAlignment.BottomCenter,Padding=new Padding(0,0,0,7)};
            tile.Paint+=(_,e)=>DrawShape(e.Graphics,option,false,new RectangleF(12,6,106,56),Color.Teal);
            tile.Click+=(_,_)=>{Model=option.Copy();RefreshModel();};
            tiles.Controls.Add(tile);
        }
        Add(title,452,16,400,26);Add(preview,452,48,400,202);
        preview.Paint+=(_,e)=>{
            if(Model.Check()!="")return;
            for(int i=0;i<2;i++){
                DrawShape(e.Graphics,Model,i==0,new RectangleF(i*200+14,14,172,148),Color.Turquoise);
                e.Graphics.DrawString(i==0?"平面":"剖面",Font,Brushes.White,82+i*200,172);
            }
        };
        Add(source,452,262,400,28);Add(inputs,452,295,400,130);Add(message,452,428,400,42);
        Add(new Label{Text="示意图仅供定位。吊装件型号与加工尺寸须按厂家资料复核。",ForeColor=Color.DimGray},16,486,580,42);
        var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel};
        Add(cancel,634,484,98,38);Add(apply,750,484,102,38);
        AcceptButton=apply;CancelButton=cancel;RefreshModel();
    }
    void RefreshModel(){
        foreach(Button tile in tiles.Controls){
            bool selected=((EmbedModel)tile.Tag).Kind==Model.Kind;
            tile.BackColor=selected?Color.FromArgb(225,247,244):Color.White;
            tile.FlatAppearance.BorderColor=selected?Color.Teal:Color.Gainsboro;
        }
        title.Text=Model.Kind+"    "+Model.Name;source.Text=Model.Source;
        while(inputs.Controls.Count>0)inputs.Controls[0].Dispose();
        int n=0;
        for(int i=0;i<Model.Fields.Length;i++){
            var label=Model.Fields[i];if(label=="")continue;
            int index=i,x=n%2*202,y=n/2*41;n++;
            inputs.Controls.Add(new Label{Left=x,Top=y+4,Width=84,Text=label});
            var box=new NumericUpDown{Left=x+86,Top=y,Width=106,Minimum=1,Maximum=3000,DecimalPlaces=2,Value=(decimal)Model.Values[i]};
            box.ValueChanged+=(_,_)=>{Model.Set(index,(double)box.Value);CheckValue();};
            inputs.Controls.Add(box);
        }
        CheckValue();
    }
    void CheckValue(){
        string issue=Model.Check();
        apply.Enabled=issue=="";
        message.Text=apply.Enabled?"规格   "+Model.Size:issue;
        message.ForeColor=apply.Enabled?Color.Teal:Color.Firebrick;
        preview.Invalidate();
    }
    static void DrawShape(Graphics g,EmbedModel m,bool plan,RectangleF area,Color color){
        var shapes=m.Shape(plan);
        double x0=shapes.Min(q=>q.Points.Min(p=>p.X)-q.Radius),x1=shapes.Max(q=>q.Points.Max(p=>p.X)+q.Radius);
        double y0=shapes.Min(q=>q.Points.Min(p=>p.Y)-q.Radius),y1=shapes.Max(q=>q.Points.Max(p=>p.Y)+q.Radius);
        double k=Math.Min(area.Width/(x1-x0),area.Height/(y1-y0));
        PointF Map(PointF p)=>new((float)(area.Left+area.Width/2+(p.X-(x0+x1)/2)*k),(float)(area.Top+area.Height/2-(p.Y-(y0+y1)/2)*k));
        using var pen=new Pen(color,1.5f);g.SmoothingMode=SmoothingMode.AntiAlias;
        foreach(var q in shapes){
            var a=Map(q.Points[0]);float r=(float)(k*q.Radius);
            if(r>0)g.DrawEllipse(pen,a.X-r,a.Y-r,2*r,2*r);
            else g.DrawLines(pen,q.Points.Select(Map).ToArray());
        }
    }
}
