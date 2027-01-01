using System;
using System.Diagnostics;

namespace CadDrawingNumber;

internal sealed partial class ChatWindow
{
    readonly System.Windows.Forms.Button signIn=ButtonFor("ChatGPT 登录");
    ChatProcess? process;
    ChatSession? Session=>process?.Session;
    bool startLogin;
    bool OpenAI=>provider.SelectedItem as string=="OpenAI";
    bool CanChat=>Session?.Ready??(api!=null);
    bool ChatBusy=>work!=null||Session?.Busy==true;

    void ToggleAccount()
    {
        if(!OpenAI||ChatBusy)return;
        if(Session?.CanLogin==true){Session.Login();return;}
        bool logout=process!=null;
        Disconnect();
        if(logout){Connect();return;}
        process=new ChatProcess(q=>granted?execute(q):throw new InvalidOperationException("请先授权图纸。"));
        process.Session.Browser+=uri=>Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});
        process.Session.Output+=text=>Append(text,Ink);
        startLogin=true;
        Welcome();
        timer.Start();
    }
    void Welcome()
    {
        if(Session==null){ApiWelcome();return;}
        Session.Reset();
        UpdateShortcuts();
        history.Clear();history.ClearUndo();
        Append("ChatGPT  ·  "+Session.Account+"\n\n",Accent);
        Append(!Session.Ready?"请在浏览器里核对账号并授权，无需填写 API Key。":
            granted?"已授权当前图纸，启动工具仍需在 CAD 中确认。":"想聊什么都可以。需要查图时再点「授权图纸」。",Ink);
        Append("\n\n退出登录或关闭窗口会结束本次会话，浏览器可能仍记住你的账号。",Hint);
    }
    void ChatTick()
    {
        if(process==null){ApiTick();return;}
        var s=process.Session;
        bool ready=s.Ready;
        process.Tick();
        if(startLogin&&s.CanLogin){startLogin=false;s.Login();}
        if(!ready&&s.Ready){
            models.Items.AddRange(s.Models);
            models.SelectedIndex=0;
        }
    }
    void RefreshChat()
    {
        signIn.Enabled=!ChatBusy;
        var s=Session;
        signIn.Text=!OpenAI?"官网登录":s==null||s.CanLogin?"ChatGPT 登录":s.Ready?"退出登录":"取消登录";
        if(s==null){ApiRefresh();return;}
        login.Text="接口设置";login.Enabled=!s.Busy;
        clear.Text="新对话";clear.Enabled=models.Enabled=grant.Enabled=s.Ready&&!s.Busy;
        state.Text=s.State;
        grant.Text=granted?"断开图纸":"授权图纸";
        drawing.Text=granted?"已授权  ·  "+name:"自由聊天  ·  不读取图纸";
        send.Text=s.Busy?"停止":"发送";send.Enabled=s.Ready;
    }
    void Submit()
    {
        var s=Session;
        if(s==null){ApiSend();return;}
        if(s.Busy){s.Stop();return;}
        string question=input.Text.Trim();
        if(!s.Ready||question==""||!(models.SelectedItem is string model))return;
        input.Clear();
        Append("\n\n你\n",Accent);Append(question,Ink);Append("\n\nChatGPT\n",Accent);
        s.Send(question,model,granted);
    }
}
