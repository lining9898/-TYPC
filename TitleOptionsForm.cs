using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CadDrawingNumber.UI;

namespace CadDrawingNumber;

internal sealed class TitleOptionsForm : Form
{
    internal TitleOptionsForm(TitleRules rules,string[] layerNames)
    {
        Text="打印设置  ·  图签识别";
        Font=new Font("Microsoft YaHei UI",9);
        BackColor=Color.White;ForeColor=TypcBlue.Ink;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;
        StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(668,375);
        void Put(Control c,int x,int y,int w,int h=28){c.SetBounds(x,y,w,h);Controls.Add(c);}
        void TextAt(string s,int x,int y,int w)=>Put(new Label{Text=s,TextAlign=ContentAlignment.MiddleLeft},x,y,w);
        TextAt("识别方式",20,15,84);
        var modes=new[]{"框选文字区域","文字属性","文字图层","混合识别"}.Select((s,i)=>{
            var b=new RadioButton{Text=s,Checked=i==rules.Mode};
            Put(b,110+i*135,15,132);return b;
        }).ToArray();
        var depth=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        depth.Items.AddRange(new[]{"当前空间文字","含一层图块","含多层图块"});depth.SelectedIndex=rules.Depth;
        TextAt("文字位置",20,58,84);Put(depth,110,59,185);
        TextAt("混合优先级    属性 → 图层 → 框选区域",319,57,330);
        TextAt("字段",20,104,80);TextAt("属性标记",110,104,262);TextAt("文字图层",398,104,240);
        var tags=new TextBox[3];var layers=new ComboBox[3];
        for(int i=0;i<3;i++)
        {
            TextAt(TitleRules.Fields[i],20,140+i*41,85);
            tags[i]=new TextBox{Text=rules.Tags[i]};
            layers[i]=new ComboBox{DropDownStyle=ComboBoxStyle.DropDown};
            layers[i].Items.AddRange(layerNames);layers[i].Text=rules.Layers[i];
            Put(tags[i],110,141+i*41,273);Put(layers[i],398,141+i*41,248);
        }
        void RefreshInputs()
        {
            for(int i=0;i<3;i++)
            {
                tags[i].Enabled=modes[1].Checked||modes[3].Checked;
                layers[i].Enabled=!modes[1].Checked;
            }
        }
        foreach(var b in modes)b.CheckedChanged+=(_,__)=>RefreshInputs();
        RefreshInputs();
        TextAt("多个标记或图层用 | 分隔。框选时图层可留空。只处理当前已勾选图纸。",20,265,625);
        var accept=new Button{Text="开始识别",BackColor=TypcBlue.Accent,FlatStyle=FlatStyle.Flat,ForeColor=Color.White};
        accept.Click+=(_,__)=>{
            int mode=Array.FindIndex(modes,b=>b.Checked);
            if(mode==2&&layers.All(l=>string.IsNullOrWhiteSpace(l.Text)))
            {MessageBox.Show(this,"请至少选择一个字段的文字图层。");return;}
            rules.Mode=mode;rules.Depth=depth.SelectedIndex;
            for(int i=0;i<3;i++){rules.Tags[i]=tags[i].Text;rules.Layers[i]=layers[i].Text;}
            DialogResult=DialogResult.OK;
        };
        var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel};
        Put(cancel,418,319,104,34);Put(accept,534,319,112,34);
        AcceptButton=accept;CancelButton=cancel;
    }
}
