using System;
using System.Drawing;
using System.Windows.Forms;
using CadDrawingNumber.UI;
using App=Autodesk.AutoCAD.ApplicationServices.Application;

namespace CadDrawingNumber;

public sealed partial class BeamSectionCommands
{
    static CalculatorWindow? calculator;
    [Autodesk.AutoCAD.Runtime.CommandMethod("TYJSQ",Autodesk.AutoCAD.Runtime.CommandFlags.Session)]
    public void OpenCalculator()
    {
        if(calculator==null||calculator.IsDisposed){
            calculator=new CalculatorWindow();
            App.ShowModelessDialog(App.MainWindow.Handle,calculator,false);
        }else{
            calculator.WindowState=FormWindowState.Normal;
            calculator.Activate();
            calculator.FocusInput();
        }
    }
}

internal sealed class CalculatorWindow:Form
{
    readonly TextBox field=new TextBox{MaxLength=256,TextAlign=HorizontalAlignment.Right};
    readonly TextBox result=new TextBox{ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=TypcBlue.Tint,
        ForeColor=TypcBlue.Ink,TextAlign=HorizontalAlignment.Right,TabStop=false};
    readonly ListBox history=new ListBox{IntegralHeight=false,HorizontalScrollbar=true,BorderStyle=BorderStyle.None};
    readonly Label hint=new Label{ForeColor=TypcBlue.Muted,TextAlign=ContentAlignment.MiddleLeft};
    bool finished;
    const string Help="回车计算   ·   双击历史记录恢复算式";
    internal CalculatorWindow()
    {
        Text="TYPC  ·  计算器";ShowIcon=ShowInTaskbar=MaximizeBox=false;
        FormBorderStyle=FormBorderStyle.FixedSingle;StartPosition=FormStartPosition.CenterParent;
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        Font=new Font("Microsoft YaHei UI",9.5f);BackColor=Color.White;ForeColor=TypcBlue.Ink;
        ClientSize=new Size(350,510);
        void Put(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
        Button Key(string title,int x,int y,int w,int h,Color bg,Action action){
            var button=new Button{Text=title,TabStop=false,FlatStyle=FlatStyle.Flat,BackColor=bg,
                ForeColor=bg==TypcBlue.Accent?Color.White:TypcBlue.Accent,Cursor=Cursors.Hand};
            button.FlatAppearance.BorderSize=0;
            button.Click+=(s,e)=>{action();FocusInput();};
            Put(button,x,y,w,h);return button;
        }
        field.Font=new Font(Font.FontFamily,13);
        Put(field,13,13,324,34);
        Put(new Panel{BackColor=TypcBlue.Tint},13,53,324,48);
        result.Font=new Font(Font.FontFamily,14,FontStyle.Bold);
        Put(result,19,63,239,31);result.BringToFront();
        Key("复制",267,59,64,36,TypcBlue.Active,CopyResult).BringToFront();
        Put(hint,14,103,324,27);
        string[] keys={"C","(",")","%","退格","7","8","9","÷","√","4","5","6","×","x²","1","2","3","−","π","0",".","±","+","="};
        for(int i=0;i<keys.Length;i++){
            string key=keys[i];
            var b=Key(key,13+i%5*66,134+i/5*48,60,42,key=="="?TypcBlue.Accent:
                "0123456789.".Contains(key)?TypcBlue.Tint:TypcBlue.Active,()=>Press(key));
            b.Font=new Font(Font.FontFamily,key=="退格"?10:13);
        }
        Put(new Label{Text="计算历史",TextAlign=ContentAlignment.MiddleLeft},14,379,110,28);
        Key("清空历史",249,379,88,28,TypcBlue.Tint,()=>history.Items.Clear());
        Put(history,15,414,320,84);
        history.DoubleClick+=(s,e)=>{
            if(history.SelectedItem is Entry item){Replace(item.Formula);FocusInput();}
        };
        field.TextChanged+=(s,e)=>{finished=false;Preview(false);};
        field.KeyDown+=(s,e)=>{
            if(e.KeyCode==Keys.Enter||e.KeyCode==Keys.Escape){
                e.SuppressKeyPress=true;Press(e.KeyCode==Keys.Enter?"=":"C");
            }
        };
        field.KeyPress+=(s,e)=>{
            if(e.KeyChar=='='){e.Handled=true;Press("=");}
            else if(!char.IsControl(e.KeyChar))Prepare(e.KeyChar.ToString());
        };
        Shown+=(s,e)=>FocusInput();
        Preview(false);
    }
    internal void FocusInput()=>field.Focus();
    void Replace(string text)
    {
        if(text.Length>field.MaxLength){hint.Text="算式过长";return;}
        field.Text=text;field.SelectionStart=text.Length;field.SelectionLength=0;
    }
    void Prepare(string key)
    {
        if(finished&&"0123456789.(π".Contains(key))field.Clear();
        finished=false;
    }
    void Press(string key)
    {
        if(key=="C"){field.Clear();return;}
        if(key=="退格"){
            if(field.SelectionLength==0&&field.SelectionStart>0)field.Select(field.SelectionStart-1,1);
            field.SelectedText="";return;
        }
        if(key=="="){
            if(!Preview(true)||finished)return;
            history.Items.Insert(0,new Entry(field.Text,result.Text));
            if(history.Items.Count>50)history.Items.RemoveAt(50);
            Replace(result.Text);finished=true;return;
        }
        Prepare(key);
        if(key=="±"||key=="√"||key=="x²"){
            string source=field.Text;
            if(source.Length==0){if(key!="x²")Replace(key=="±"?"-":"√");return;}
            if(Preview(false)){
                Replace(key=="±"?"-("+source+")":key=="√"?"√("+source+")":"("+source+")²");
                return;
            }
            if(key=="x²")return;
            if(key=="±")key="-";
        }
        if(field.TextLength-field.SelectionLength+key.Length>field.MaxLength){hint.Text="算式过长";return;}
        field.SelectedText=key;
    }
    bool Preview(bool explicitResult)
    {
        hint.Text=Help;hint.ForeColor=TypcBlue.Muted;
        if(string.IsNullOrWhiteSpace(field.Text)){result.Text="0";return false;}
        try{result.Text=CalculatorExpression.Evaluate(field.Text);return true;}
        catch(Exception e) when(e is FormatException||e is ArithmeticException){
            result.Text="";
            if(explicitResult||e is ArithmeticException){
                hint.ForeColor=Color.Firebrick;
                hint.Text=e is DivideByZeroException?"除数不能为零":e is OverflowException?"数值超出范围":e.Message;
            }
            return false;
        }
    }
    void CopyResult()
    {
        if(!Preview(true))return;
        try{Clipboard.SetText(result.Text);hint.Text="结果已复制";}
        catch(System.Runtime.InteropServices.ExternalException){hint.Text="剪贴板忙，请重试";}
    }
    sealed class Entry
    {
        internal readonly string Formula;
        readonly string value;
        internal Entry(string formula,string answer){Formula=formula;value=answer;}
        public override string ToString()=>Formula+" = "+value;
    }
}
