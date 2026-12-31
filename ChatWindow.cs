using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace CadDrawingNumber;

internal sealed partial class ChatWindow : Form
{
    static readonly Color Accent=Color.FromArgb(32,96,177),Ink=Color.FromArgb(29,52,79),
        Hint=Color.FromArgb(82,107,137),Pale=Color.FromArgb(238,245,255);
    readonly Label account=new Label(),drawing=new Label(),state=new Label();
    readonly Button login=ButtonFor("登录"),grant=ButtonFor("授权图纸"),clear=ButtonFor("新对话"),send=ButtonFor("发送");
    readonly ComboBox models=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
    readonly RichTextBox history=new RichTextBox{ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=Color.White,DetectUrls=false};
    readonly TextBox input=new TextBox{Multiline=true,AcceptsReturn=true,BorderStyle=BorderStyle.FixedSingle,MaxLength=10000,ScrollBars=ScrollBars.Vertical};
    readonly Timer timer=new Timer{Interval=50};
    readonly Func<McpQuery,string> execute;
    readonly Action<bool> authorize;
    readonly string name;
    ChatProcess? process;
    ChatSession? Session=>process?.Session;
    bool granted,ticking;
    static Button ButtonFor(string text)
    {
        var b=new Button{FlatStyle=FlatStyle.Flat,ForeColor=Accent,BackColor=Pale,Text=text,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0;
        return b;
    }
    internal ChatWindow(Rectangle area,string file,Func<McpQuery,string> call,Action<bool> consent,Action? toggleMcp=null,Func<string>? mcpStatus=null)
    {
        name=file;execute=call;authorize=consent;
        Text="TYPC   ·   AI 对话";
        StartPosition=FormStartPosition.Manual;
        ShowIcon=ShowInTaskbar=MinimizeBox=false;
        Font=new Font("Microsoft YaHei UI",9.5f);
        AutoScaleMode=AutoScaleMode.Dpi;
        AutoScaleDimensions=new SizeF(96,96);
        ForeColor=Ink;BackColor=Color.White;
        ClientSize=new Size(402,Math.Max(460,Math.Min(650,area.Height-110)));
        MinimumSize=new Size(378,480);
        Location=new Point(area.Right-Width-18,area.Top+44);

        void Put(Control c,int x,int y,int w,int h,AnchorStyles anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right)
        {
            c.SetBounds(x,y,w,h);c.Anchor=anchor;Controls.Add(c);
            if(c is Label l){l.TextAlign=ContentAlignment.MiddleLeft;l.AutoEllipsis=true;l.UseMnemonic=false;}
        }
        const AnchorStyles right=AnchorStyles.Top|AnchorStyles.Right,bottom=AnchorStyles.Bottom|AnchorStyles.Left;
        provider.Items.AddRange(new object[]{"ChatGPT","WorkBuddy"});
        provider.SelectedIndex=0;
        provider.SelectedIndexChanged+=(s,e)=>Guard(()=>{Disconnect();Connect();});
        Put(provider,16,14,132,28,AnchorStyles.Top|AnchorStyles.Left);
        Put(account,158,11,136,31);Put(login,300,11,86,31,right);
        Put(models,16,54,272,28);Put(clear,300,52,86,31,right);
        Put(drawing,16,93,276,31);Put(grant,300,93,86,31,right);
        Put(new Panel{BackColor=Pale},0,136,402,2);
        int h=ClientSize.Height;
        Put(history,17,151,370,h-348,bottom|AnchorStyles.Right|AnchorStyles.Top);
        void Shortcut(string text,int x,string question){
            var b=ButtonFor(text);Put(b,x,h-182,102,29,bottom);
            b.Click+=(s,e)=>{input.Text=question;input.Focus();input.SelectionStart=input.TextLength;};
        }
        Shortcut("图块统计",16,"按数量列出当前空间使用最多的 10 个图块。");
        Shortcut("校审汇总",128,"按问题类型汇总最近的梁宽和叠合板校审记录，列出需要复核的位置。");
        Shortcut("批量打印",240,"请打开 TYPC 批量打印，由我在 CAD 中选择图框和输出设置。");
        Put(input,16,h-142,370,82,bottom|AnchorStyles.Right);
        Put(state,16,h-50,276,42,bottom|AnchorStyles.Right);
        Put(send,300,h-48,86,35,AnchorStyles.Bottom|AnchorStyles.Right);
        account.ForeColor=drawing.ForeColor=state.ForeColor=Hint;
        send.ForeColor=Color.White;send.BackColor=Accent;
        send.EnabledChanged+=(s,e)=>send.BackColor=send.Enabled?Accent:Pale;
        send.Enabled=false;
        login.Click+=(s,e)=>Guard(()=>{
            if(IsBuddy){BuddyLogin();return;}
            if(Session==null){Connect();return;}
            if(Session.CanLogin)Session.Login();
            else{Disconnect();Connect();}
        });
        models.SelectedIndexChanged+=(s,e)=>{if(models.SelectedIndex>=0&&Session?.Ready==true&&!Session.Busy)Welcome();};
        clear.Click+=(s,e)=>{if(IsBuddy)BuddyWelcome();else Welcome();};
        readMcp=mcpStatus;
        grant.Click+=(s,e)=>{
            if(IsBuddy){Guard(()=>toggleMcp?.Invoke());return;}
            if(!granted&&MessageBox.Show(this,"允许本次对话读取 "+name+" 的文件名、图层、图块统计、预选对象范围及校审记录？\n\n查询结果将发给模型服务。启动工具仍需你在 CAD 中确认。改变授权会新建对话。",
                "授权图纸",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            if(IsDisposed||Session?.Ready!=true||Session.Busy)return;
            granted=!granted;authorize(granted);Welcome();RefreshControls();
        };
        input.KeyDown+=(s,e)=>{
            if(e.KeyCode!=Keys.Enter||e.Shift||e.Control||e.Alt)return;
            e.SuppressKeyPress=true;
            if(Session?.Busy!=true&&work==null)Submit();
        };
        send.Click+=(s,e)=>Submit();
        timer.Tick+=(s,e)=>{
            if(ticking)return;
            ticking=true;
            try{Guard(()=>{if(IsBuddy)BuddyTick();else process?.Tick();});}finally{ticking=false;}
        };
        Shown+=(s,e)=>Guard(Connect);
        RefreshControls();
    }
    void Connect()
    {
        if(IsBuddy){
            models.Items.Add("本地助理 · 模型由 WorkBuddy 管理");models.SelectedIndex=0;
            BuddyWelcome();timer.Start();return;
        }
        Welcome();
        process=new ChatProcess(q=>granted?execute(q):throw new InvalidOperationException("请先点击授权图纸。"));
        process.Session.Browser+=uri=>Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});
        process.Session.Output+=text=>Append(text,Ink);
        timer.Start();
    }
    void Disconnect()
    {
        timer.Stop();
        BuddyDisconnect();
        if(granted){authorize(false);granted=false;}
        process?.Dispose();process=null;
        models.Items.Clear();
        history.Clear();history.ClearUndo();input.Clear();input.ClearUndo();
    }
    void Welcome()
    {
        Session?.Reset();
        history.Clear();history.ClearUndo();
        Append("在 CAD 里提问\n\n",Accent);
        Append(granted?"已授权当前图纸。试试下方快捷问题，确认后发送。":
            "可直接提问。需要查图层、统计图块或启动工具时，请先点「授权图纸」。",Ink);
        Append("\n\n只在此窗口登录。关闭窗口会结束本次登录，浏览器可能仍记住你的账号。\n\n回车发送，Shift + 回车换行。",Hint);
    }
    void Guard(Action action)
    {
        try{action();}
        catch(Exception ex){
            Disconnect();
            Append(IsBuddy?"WorkBuddy 连接失败，请检查授权配置。":ex is InvalidOperationException?ex.Message:"连接失败，请确认 Codex 已安装并可正常运行。",Color.Firebrick);
        }
        if(!IsDisposed)RefreshControls();
    }
    void RefreshControls()
    {
        if(IsBuddy){BuddyRefresh();return;}
        clear.Text="新对话";
        var s=Session;
        bool ready=s?.Ready==true,busy=s?.Busy==true;
        account.Text=s?.Account??"未连接";
        state.Text=s?.State??"请点重连";
        login.Text=s==null?"重连":ready?"退出登录":s.CanLogin?"登录":"重新连接";
        if(!ready&&models.Items.Count==0){models.Items.Add("登录后选择模型");models.SelectedIndex=0;}
        if(ready&&models.Items.Count==1&&models.Items[0].ToString()=="登录后选择模型"){
            models.Items.Clear();models.Items.AddRange(s!.Models);models.SelectedIndex=0;
        }
        models.Enabled=clear.Enabled=grant.Enabled=ready&&!busy;
        send.Enabled=ready;
        send.Text=busy?"停止":"发送";
        grant.Text=granted?"断开图纸":"授权图纸";
        drawing.Text=granted?"已授权  ·  "+name:"未授权图纸  ·  仅文字对话";
    }
    void Submit()=>Guard(()=>{
        if(IsBuddy){BuddySend();return;}
        var s=Session;
        if(s==null||!s.Ready)return;
        if(s.Busy){s.Stop();return;}
        var text=input.Text.Trim();
        if(text==""||!(models.SelectedItem is string model))return;
        input.Clear();
        Append("\n\n你\n",Accent);Append(text,Ink);Append("\n\nTYPC\n",Accent);
        s.Send(text,model);
    });
    void Append(string text,Color color)
    {
        history.Select(history.TextLength,0);
        history.SelectionColor=color;
        history.AppendText(text);history.ScrollToCaret();
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing&&!IsDisposed){Disconnect();timer.Dispose();}
        base.Dispose(disposing);
    }
}
