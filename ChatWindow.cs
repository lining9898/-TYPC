using System;
using System.Threading.Tasks;
using System.Drawing;
using System.Windows.Forms;

namespace CadDrawingNumber;

internal sealed partial class ChatWindow : Form
{
    static readonly Color Accent=Color.FromArgb(32,96,177),Ink=Color.FromArgb(29,52,79),
        Hint=Color.FromArgb(82,107,137),Pale=Color.FromArgb(238,245,255);
    readonly Label drawing=new Label(),state=new Label();
    readonly Button login=ButtonFor("登录"),grant=ButtonFor("授权图纸"),clear=ButtonFor("新对话"),send=ButtonFor("发送");
    readonly ComboBox models=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
    readonly RichTextBox history=new RichTextBox{ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=Color.White,DetectUrls=false};
    readonly TextBox input=new TextBox{Multiline=true,AcceptsReturn=true,BorderStyle=BorderStyle.FixedSingle,MaxLength=10000,ScrollBars=ScrollBars.Vertical};
    readonly Timer timer=new Timer{Interval=50};
    readonly Func<McpQuery,string> execute;
    readonly Action<bool> authorize;
    readonly string name;
    readonly ComboBox provider=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,ForeColor=Accent};
    Task<string>? work;
    System.Threading.CancellationTokenSource? waiting;
    void StopRequest()
    {
        waiting?.Cancel();waiting?.Dispose();waiting=null;work=null;
    }
    bool granted,ticking;
    readonly Button[] shortcuts={ButtonFor(""),ButtonFor(""),ButtonFor("")};
    void UpdateShortcuts()
    {
        void Set(int i,string title,string question){
            shortcuts[i].Text=title;shortcuts[i].Tag=question;
        }
        if(granted){
            Set(0,"图块统计","按数量列出当前空间使用最多的 10 个图块。");
            Set(1,"校审汇总","按问题类型汇总最近的梁宽和叠合板校审记录，列出需要复核的位置。");
            Set(2,"批量打印","请打开 TYPC 批量打印，由我在 CAD 中选择图框和输出设置。");
        }else{
            Set(0,"随便聊聊","随便聊聊吧，你先挑个有趣的话题开个头。");
            Set(1,"讲个笑话","给我讲个短笑话，越出乎意料越好。");
            Set(2,"今晚吃啥","帮我想想今晚吃什么，先问问我喜欢什么口味。");
        }
    }
    static Button ButtonFor(string text)
    {
        var b=new Button{FlatStyle=FlatStyle.Flat,ForeColor=Accent,BackColor=Pale,Text=text,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0;
        return b;
    }
    internal ChatWindow(Rectangle area,string file,Func<McpQuery,string> call,Action<bool> consent)
    {
        name=file;execute=call;authorize=consent;
        Text="TYPC   ·   AI 对话";
        StartPosition=FormStartPosition.Manual;
        ShowIcon=ShowInTaskbar=MinimizeBox=false;
        Font=new Font("Microsoft YaHei UI",9.5f);
        AutoScaleMode=AutoScaleMode.Dpi;
        AutoScaleDimensions=new SizeF(96,96);
        ForeColor=Ink;BackColor=Color.White;
        ClientSize=new Size(402,Math.Max(500,Math.Min(690,area.Height-110)));
        MinimumSize=new Size(402,520);
        Location=new Point(area.Right-Width-18,area.Top+44);

        void Put(Control c,int x,int y,int w,int h,AnchorStyles anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right)
        {
            c.SetBounds(x,y+40,w,h);c.Anchor=anchor;Controls.Add(c);
            if(c is Label l){l.TextAlign=ContentAlignment.MiddleLeft;l.AutoEllipsis=true;l.UseMnemonic=false;}
        }
        const AnchorStyles right=AnchorStyles.Top|AnchorStyles.Right,bottom=AnchorStyles.Bottom|AnchorStyles.Left;
        provider.Items.AddRange(ModelProfile.Providers);
        provider.DropDownWidth=200;
        var prefs=new PlotMemory(name:"models");
        provider.SelectedIndex=ModelProfile.Selected(prefs);
        provider.SelectedIndexChanged+=(s,e)=>{if(web)LoadPage();else Guard(()=>{Disconnect();Connect();});};
        Put(provider,16,14,132,28,AnchorStyles.Top|AnchorStyles.Left);
        Put(signIn,156,11,136,31);Put(login,300,11,86,31,right);
        Put(models,16,54,272,28);Put(clear,300,52,86,31,right);
        Put(drawing,16,93,276,31);Put(grant,300,93,86,31,right);
        Put(new Panel{BackColor=Pale},0,136,402,2);
        int h=ClientSize.Height-40;
        Put(history,17,151,370,h-348,bottom|AnchorStyles.Right|AnchorStyles.Top);
        for(int i=0;i<shortcuts.Length;i++){
            var button=shortcuts[i];
            Put(button,16+i*128,h-182,114,29,bottom);
            button.Click+=(s,e)=>{
                if(input.TextLength==0||Array.Exists(shortcuts,b=>input.Text==(string)b.Tag))
                    input.Text=(string)button.Tag;
                input.Focus();input.SelectionStart=input.TextLength;
            };
        }
        UpdateShortcuts();
        Put(input,16,h-142,370,82,bottom|AnchorStyles.Right);
        Put(state,16,h-50,276,42,bottom|AnchorStyles.Right);
        Put(send,300,h-48,86,35,AnchorStyles.Bottom|AnchorStyles.Right);
        drawing.ForeColor=state.ForeColor=Hint;
        send.ForeColor=Color.White;send.BackColor=Accent;
        send.EnabledChanged+=(s,e)=>send.BackColor=send.Enabled?Accent:Pale;
        send.Enabled=false;
        signIn.Click+=(s,e)=>{
            if(OpenAI)Guard(ToggleAccount);
            else UI.ModelSettingsForm.OpenPortal(this,provider.SelectedIndex);
        };
        models.SelectedIndexChanged+=(s,e)=>{
            if(models.SelectedIndex>=0&&Session?.Ready==true&&!ChatBusy)Guard(Welcome);
        };
        login.Click+=(s,e)=>Guard(ConfigureApi);
        clear.Click+=(s,e)=>Guard(Welcome);
        grant.Click+=(s,e)=>{
            if(!granted&&MessageBox.Show(this,"允许本次对话读取 "+name+" 的文件名、图层、图块统计、预选对象范围及校审记录？\n\n查询结果将发给模型服务。启动工具仍需你在 CAD 中确认。改变授权会新建对话。",
                "授权图纸",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            if(IsDisposed||!CanChat||ChatBusy)return;
            granted=!granted;authorize(granted);Guard(Welcome);
        };
        input.KeyDown+=(s,e)=>{
            if(e.KeyCode!=Keys.Enter||e.Shift||e.Control||e.Alt)return;
            e.SuppressKeyPress=true;
            if(!ChatBusy)Guard(Submit);
        };
        send.Click+=(s,e)=>Guard(Submit);
        timer.Tick+=(s,e)=>{
            if(ticking)return;
            ticking=true;
            try{Guard(ChatTick);}finally{ticking=false;}
        };
        SetupModes();
        Shown+=(s,e)=>{if(!web)Guard(Connect);};
        RefreshChat();
    }
    void Connect()
    {
        ApiWelcome();timer.Start();
    }
    void Disconnect()
    {
        timer.Stop();api=null;login.Enabled=true;
        StopRequest();startLogin=false;
        process?.Dispose();process=null;
        if(granted){authorize(false);granted=false;}
        models.Items.Clear();
        history.Clear();history.ClearUndo();input.Clear();input.ClearUndo();
    }
    void Guard(Action action)
    {
        try{action();}
        catch(Exception ex){
            bool accountMode=OpenAI&&(process!=null||api==null);
            Disconnect();
            UpdateShortcuts();
            apiProblem=accountMode?(ex is InvalidOperationException?ex.Message:"登录连接失败，请确认本机 Codex 和默认浏览器可用。"):"连接失败，请检查接口设置。";
            Append(apiProblem,Color.Firebrick);
        }
        if(!IsDisposed)RefreshChat();
    }
    void Append(string text,Color color)
    {
        history.Select(history.TextLength,0);
        history.SelectionColor=color;
        history.AppendText(text);history.ScrollToCaret();
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing&&!IsDisposed){ClosePage();Disconnect();timer.Dispose();}
        base.Dispose(disposing);
    }
}
