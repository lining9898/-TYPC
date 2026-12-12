using System;
using System.Drawing;
using System.Windows.Forms;
using CadDrawingNumber.UI;

namespace CadDrawingNumber;

internal sealed class FrameRegionForm : Form
{
    private readonly TextBox[] values=new TextBox[5];
    private readonly string[] original;
    private readonly Label hint=new Label{Text="只框选文字内容，未设置或未读到文字的字段保留原值。",ForeColor=TypcBlue.Muted};
    internal readonly string[] Boxes={"","","","",""};
    internal readonly Func<PrintSheet,TitleLabel,bool>?[] Regions=new Func<PrintSheet,TitleLabel,bool>?[5];
    internal int Field {get;private set;}

    internal FrameRegionForm(PrintSheet sample,int count)
    {
        original=new[]{sample.Subproject,sample.Title,sample.Number,sample.TitlePaper.Length==0?sample.Paper:sample.TitlePaper,sample.EffectiveScale};
        Text="设置图名、图号及比例";
        ClientSize=new Size(620,372);
        FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;
        MaximizeBox=MinimizeBox=false;BackColor=Color.White;ForeColor=TypcBlue.Ink;
        Font=new Font("Microsoft YaHei UI",9);
        void Put(Control c,int x,int y,int w,int h=30){c.SetBounds(x,y,w,h);Controls.Add(c);}
        Button Button(string text,int x,int y,int w)
        {
            var button=new Button{Text=text,BackColor=TypcBlue.Active,ForeColor=TypcBlue.Accent,FlatStyle=FlatStyle.Flat};
            button.FlatAppearance.BorderSize=0;Put(button,x,y,w);return button;
        }
        Put(new Label{Text=$"  样框  {sample.Name}   ·   {sample.Dimensions} mm   ·   同步 {count} 张",
            AutoEllipsis=true,BackColor=TypcBlue.Tint,TextAlign=ContentAlignment.MiddleLeft},18,12,584,36);
        var names=new[]{"子项","图名","图号","图签图幅","图纸比例"};
        for(int i=0;i<names.Length;i++)
        {
            int row=i,y=61+41*i;
            Put(new Label{Text=names[i],TextAlign=ContentAlignment.MiddleLeft},20,y,78);
            values[i]=new TextBox{Text=original[i],ReadOnly=true,BackColor=Color.White,ForeColor=TypcBlue.Ink};
            Put(values[i],99,y+3,315);
            Button("框选区域",426,y,100).Click+=(_,__)=>{Field=row;DialogResult=DialogResult.Retry;};
            Button("撤回",534,y,66).Click+=(_,__)=>{
                Boxes[row]="";Regions[row]=null;values[row].Text=original[row];values[row].BackColor=Color.White;
            };
        }
        Put(hint,20,275,580,38);
        var skip=Button("本次不设置",369,324,116);skip.DialogResult=DialogResult.Cancel;CancelButton=skip;
        var ok=Button("确认同步",494,324,106);ok.DialogResult=DialogResult.OK;
        ok.BackColor=TypcBlue.Accent;ok.ForeColor=Color.White;
    }

    internal void Restore(PlotMemory memory,PrintSheet sample,Func<Func<PrintSheet,TitleLabel,bool>,string> read)
    {
        for(int i=0;i<Boxes.Length;i++)
        {
            var region=memory.Region(sample,i,out string encoded);
            if(region==null)continue;
            Field=i;
            SetRegion(region,read(region),encoded);
            hint.Text="已恢复上次框选位置，显示的是当前样框读取结果。请核对后确认同步。";
        }
    }

    internal void SetRegion(Func<PrintSheet,TitleLabel,bool> region,string preview,string encoded="")
    {
        Boxes[Field]=encoded;
        Regions[Field]=region;
        values[Field].Text=preview.Length>0?preview:"未读到文字，请重新框选";
        values[Field].BackColor=preview.Length>0?TypcBlue.Tint:Color.LemonChiffon;
    }
}
