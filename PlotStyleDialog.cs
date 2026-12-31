using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace CadDrawingNumber;

internal sealed class PlotStyleDialog:Form
{
    readonly ComboBox tables=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
    readonly CheckBox styles=new CheckBox{Text="按打印样式打印"};
    readonly CheckBox weights=new CheckBox{Text="打印对象线宽"};
    readonly CheckBox transparency=new CheckBox{Text="打印透明度"};
    readonly Label hint=new Label{AutoEllipsis=true};
    readonly Button edit=new Button{Text="编辑样式表"};
    readonly string modelStyle;
    readonly PlotStyleOptions model;
    bool savedWeights,loading,inherit;
    internal string[] Tables=>tables.Items.Cast<string>().ToArray();
    internal int Selection=>tables.SelectedIndex;
    internal PlotStyleOptions? SelectionOptions=>inherit?null:new PlotStyleOptions(
        styles.Checked,styles.Checked?savedWeights:weights.Checked,transparency.Checked);
    string Current=>Selection==0?modelStyle:tables.Text;

    internal PlotStyleDialog(string[] names,int index,string current,PlotStyleOptions selected,
        PlotStyleOptions modelSettings,Func<string>? folders,Func<string[]>? refresh)
    {
        modelStyle=current;model=modelSettings;
        Text="TYPC  ·  打印样式设置";Font=new Font("Microsoft YaHei UI",9);
        ClientSize=new Size(488,322);FormBorderStyle=FormBorderStyle.FixedDialog;
        StartPosition=FormStartPosition.CenterParent;MinimizeBox=MaximizeBox=false;
        BackColor=Color.White;ForeColor=Color.FromArgb(28,49,76);
        void Put(Control control,int x,int y,int w,int h=28){
            control.SetBounds(x,y,w,h);Controls.Add(control);
        }
        Put(new Label{Text="打印样式表",TextAlign=ContentAlignment.MiddleLeft},18,12,190);
        Put(tables,18,44,273);tables.DropDownWidth=400;
        Put(edit,298,42,101,30);
        var reload=new Button{Text="刷新",Enabled=refresh!=null};Put(reload,405,42,65,30);
        Put(hint,19,80,451,27);
        Put(styles,19,112,152);Put(weights,179,112,144);Put(transparency,333,112,137);
        var note=new Label{ForeColor=Color.FromArgb(49,89,131),BackColor=Color.FromArgb(241,247,253),
            Padding=new Padding(9,7,8,4)};
        Put(note,18,149,452,61);
        Put(new Label{Text="编辑并保存样式表会影响引用它的其他图纸。取消本窗口无法撤销文件修改。",
            ForeColor=Color.FromArgb(132,74,18)},19,223,448,46);
        var reset=new Button{Text="恢复默认"};Put(reset,18,272,104,32);
        var ok=new Button{Text="确定",DialogResult=DialogResult.OK,BackColor=Color.FromArgb(34,100,180),
            ForeColor=Color.White,FlatStyle=FlatStyle.Flat};Put(ok,286,272,88,32);
        var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel};Put(cancel,382,272,88,32);
        AcceptButton=ok;CancelButton=cancel;

        void ShowValues()
        {
            bool enabled=styles.Checked;
            weights.Enabled=!enabled;
            weights.Checked=enabled||savedWeights;
            edit.Enabled=folders!=null&&Current.Length>0&&tables.Items.Contains(Current);
            hint.Text=Selection==0?"模型当前样式表  "+(Current.Length>0?Current:"无"):"当前样式表  "+Current;
            note.Text=(enabled?"已启用样式表，线宽由样式表和对象共同决定。":"已关闭打印样式，可单独选择是否打印对象线宽。")+
                "\r\n"+(inherit?"将沿用模型打印选项。":"选项同时用于预览和批量打印，启用透明度可能增加用时。");
        }
        void SetOptions(PlotStyleOptions value,bool follow)
        {
            loading=true;inherit=follow;savedWeights=value.Lineweights;
            styles.Checked=value.WithStyles;transparency.Checked=value.Transparency;
            ShowValues();loading=false;
        }
        tables.Items.AddRange(names);tables.SelectedIndex=Math.Max(index,0);
        SetOptions(selected,false);
        styles.CheckedChanged+=(_,__)=>{if(!loading){inherit=false;ShowValues();}};
        weights.CheckedChanged+=(_,__)=>{if(!loading&&weights.Enabled){savedWeights=weights.Checked;inherit=false;ShowValues();}};
        transparency.CheckedChanged+=(_,__)=>{if(!loading){inherit=false;ShowValues();}};
        tables.SelectedIndexChanged+=(_,__)=>{
            if(loading)return;
            inherit=false;
            styles.Checked=Selection>0||model.WithStyles;
            ShowValues();
        };
        reset.Click+=(_,__)=>{tables.SelectedIndex=0;SetOptions(model,true);};
        reload.Click+=(_,__)=>{
            try{
                string name=tables.Text;
                var updated=refresh!();
                loading=true;
                tables.Items.Clear();tables.Items.Add(names[0]);tables.Items.AddRange(updated);
                tables.SelectedIndex=Math.Max(0,tables.FindStringExact(name));
                ShowValues();
                if(tables.Text!=name)MessageBox.Show(this,"原样式表已不可用，请重新选择。",Text);
            }
            catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}
            finally{loading=false;}
        };
        edit.Click+=(_,__)=>{
            try{
                string file=PlotStyleOptions.TablePath(folders!(),Current);
                if(file=="")throw new FileNotFoundException("在 CAD 打印样式目录中找不到 "+Current+"。");
                // Use the same Windows file association as AutoCAD's STYLESMANAGER.
                using var editor=Process.Start(new ProcessStartInfo(file){UseShellExecute=true});
            }
            catch(Exception ex){
                MessageBox.Show(this,ex.Message+"\r\n可在 CAD 输入 STYLESMANAGER，双击样式表进行编辑。",Text);
            }
        };
    }
}
