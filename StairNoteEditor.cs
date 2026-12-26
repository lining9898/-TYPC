using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CadDrawingNumber;

internal sealed class StairNoteEditor:Form
{
    readonly TextBox source=new(){Multiline=true,AcceptsReturn=true,ScrollBars=ScrollBars.Vertical,MaxLength=0};
    readonly CheckBox steel=new(){Text="转换钢筋牌号简写",AutoSize=true};
    internal string Template=>source.Text;
    internal bool Steel=>steel.Checked;
    internal StairNoteEditor(StairSpec spec){
        Text="文本编辑  ·  楼梯详图说明";StartPosition=FormStartPosition.CenterParent;
        Font=new Font("Microsoft YaHei UI",9);BackColor=Color.White;
        ClientSize=new Size(736,536);MinimumSize=Size;MinimizeBox=false;
        var style=Color.FromArgb(20,86,98);
        var wide=AnchorStyles.Left|AnchorStyles.Right;
        void Caption(string text,int y,Color color){
            Controls.Add(new Label{Text=text,Left=16,Top=y,Width=704,Height=23,ForeColor=color,Anchor=wide|AnchorStyles.Top});
        }
        Button Add(string text,int x,int y,int width,AnchorStyles anchor,Action action){
            var b=new Button{Text=text,Left=x,Top=y,Width=width,Height=30,Anchor=anchor,UseVisualStyleBackColor=true};
            b.Click+=(_,_)=>action();Controls.Add(b);return b;
        }
        Caption("说明模板     Q 代表混凝土等级，C 代表保护层厚度。换行另起一条，保留自定编号。",14,style);
        source.SetBounds(16,41,704,158);source.Anchor=wide|AnchorStyles.Top;
        source.Text=StairNotes.WindowsLines(spec.说明);Controls.Add(source);
        int left=16;
        foreach(var key in new[]{"编号","混凝土","保护层","板厚","踏步数","梯宽","梯高","踏宽"}){
            Add("＋"+key,left,207,83,AnchorStyles.Left|AnchorStyles.Top,()=>{
                source.SelectedText="{"+key+"}";source.Focus();
            });
            left+=88;
        }
        steel.Location=new Point(16,247);steel.Checked=spec.说明钢筋简写;Controls.Add(steel);
        Caption("d = HPB300    D = HRB335    f = HRB400    F = HRB500    a = CRB550    s = CRB600H    t = HTRB600    v = HTRB630",273,Color.DimGray);
        Caption("出图文字预览     "+spec.编号,302,style);
        var result=new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,ReadOnly=true,TabStop=false,
            BackColor=Color.FromArgb(240,247,249),BorderStyle=BorderStyle.FixedSingle,Anchor=wide|AnchorStyles.Top|AnchorStyles.Bottom};
        result.SetBounds(16,327,704,146);Controls.Add(result);
        void Preview()=>result.Text=StairNotes.Resolve(spec,Template,Steel);
        source.TextChanged+=(_,_)=>Preview();steel.CheckedChanged+=(_,_)=>Preview();Preview();
        var bl=AnchorStyles.Bottom|AnchorStyles.Left;var br=AnchorStyles.Bottom|AnchorStyles.Right;
        Add("导入 TXT",16,490,90,bl,()=>FileOp(true));
        Add("导出 TXT",114,490,90,bl,()=>FileOp(false));
        Add("恢复默认",212,490,90,bl,()=>{source.SelectAll();source.SelectedText=StairNotes.Default;steel.Checked=false;});
        var ok=Add("确定",532,490,90,br,()=>DialogResult=DialogResult.OK);
        ok.BackColor=style;ok.ForeColor=Color.White;ok.FlatStyle=FlatStyle.Flat;
        CancelButton=Add("取消",630,490,90,br,()=>DialogResult=DialogResult.Cancel);
        ActiveControl=source;
    }
    internal static string ReadTemplate(string path){
        try{return File.ReadAllText(path,new UTF8Encoding(false,true));}
        catch(DecoderFallbackException){return File.ReadAllText(path,Encoding.GetEncoding(936));}
    }
    void FileOp(bool read){
        using FileDialog file=read?new OpenFileDialog():new SaveFileDialog{FileName="楼梯详图说明.txt"};
        file.Filter="说明模板 (*.txt)|*.txt";file.DefaultExt="txt";file.RestoreDirectory=true;
        if(file.ShowDialog(this)!=DialogResult.OK)return;
        try{
            if(read){
                string body=ReadTemplate(file.FileName);
                System.Xml.XmlConvert.VerifyXmlChars(body);
                source.SelectAll();source.SelectedText=StairNotes.WindowsLines(body);
            }else File.WriteAllText(file.FileName,Template,new UTF8Encoding(true));
        }catch(Exception ex){MessageBox.Show(this,ex.Message,"说明模板",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }
}
