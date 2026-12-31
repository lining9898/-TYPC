using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CadDrawingNumber;

internal sealed partial class ChatWindow
{
    readonly ComboBox provider=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,ForeColor=Accent};
    bool IsBuddy=>provider.SelectedIndex==1;
    readonly Func<string>? readMcp;
    WorkBuddyClient? buddy;
    Task<string>? work;
    CancellationTokenSource? waiting;
    void BuddyDisconnect()
    {
        waiting?.Cancel();waiting?.Dispose();waiting=null;
        work=null;buddy?.Dispose();buddy=null;
    }
    void BuddyRefresh()
    {
        bool online=buddy?.Connected==true,busy=work!=null;
        account.Text=busy?"正在处理…":online?"助理在线":"未登录";
        state.Text=busy?"正在等待 WorkBuddy…":online?"回车发送，Shift + 回车换行":
            WorkBuddyClient.Authority()==null?"待配置授权服务":"请登录 WorkBuddy";
        login.Text=busy?"断开":online?"退出登录":WorkBuddyClient.Authority()==null?"配置说明":"登录";
        drawing.Text=readMcp?.Invoke()??"本机 MCP 未连接";
        grant.Text=drawing.Text=="本机 MCP 未连接"?"连接 MCP":"断开 MCP";
        clear.Text="清空窗口";
        models.Enabled=false;clear.Enabled=!busy;grant.Enabled=true;
        send.Enabled=online||busy;
        send.Text=busy?"停止等待":"发送";
    }
    void BuddyWelcome()
    {
        history.Clear();history.ClearUndo();
        Append("WorkBuddy 本地助理\n\n",Accent);
        if(WorkBuddyClient.Authority()==null)Append("暂未配置授权服务。请按 WORKBUDDY.md 配置后重启 CAD。\n\n",Ink);
        Append("登录后在这里收发消息。查图或启动工具前，用 TYWB 配置服务，再点「连接 MCP」。\n\n",Ink);
        Append("使用账号的同一个本地助理，消息可能在其他设备可见。清空窗口不会清除助理历史。关闭窗口不会断开外部 MCP，需用 TYMCP 断开。",Hint);
    }
    void BuddyLogin()
    {
        if(buddy!=null||work!=null){BuddyDisconnect();input.Clear();BuddyWelcome();return;}
        var service=WorkBuddyClient.Authority();
        if(service==null){
            MessageBox.Show(this,"请由管理员部署授权服务，并设置用户环境变量 TYPC_WORKBUDDY_AUTH 为该服务的 HTTPS 根地址。详见随包 WORKBUDDY.md。\n\n仅从 WorkBuddy 操作 CAD 时，用 TYWB 和 TYMCP 即可。","WorkBuddy 接入");
            return;
        }
        using var dialog=new Form{Text="登录 WorkBuddy",StartPosition=FormStartPosition.CenterParent,Font=Font,
            FormBorderStyle=FormBorderStyle.FixedDialog,ClientSize=new Size(408,192),MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false};
        var link=ButtonFor("打开授权页");link.SetBounds(280,20,110,33);
        var label=new Label{Text="确认这是你信任的授权服务\n"+service.Host,AutoEllipsis=true};
        label.SetBounds(16,14,254,51);
        var hint=new Label{Text="粘贴网页上的一次性登录码，请勿输入账号密码。"};
        hint.SetBounds(16,75,375,23);
        var code=new TextBox{UseSystemPasswordChar=true,MaxLength=64};code.SetBounds(16,100,374,30);
        var ok=ButtonFor("登录");ok.SetBounds(280,143,110,33);ok.DialogResult=DialogResult.OK;
        dialog.Controls.AddRange(new Control[]{label,link,hint,code,ok});dialog.AcceptButton=ok;
        link.Click+=(s,e)=>{
            try{Process.Start(new ProcessStartInfo(new Uri(service,"login").AbsoluteUri){UseShellExecute=true});}
            catch(Exception){hint.Text="无法打开浏览器，请检查系统默认浏览器。";}
        };
        if(dialog.ShowDialog(this)!=DialogResult.OK||IsDisposed)return;
        string ticket=code.Text.Trim();code.Clear();
        var client=buddy=new WorkBuddyClient();
        waiting=new CancellationTokenSource();
        work=Authenticate(client,service,ticket,waiting.Token);
    }
    static async Task<string> Authenticate(WorkBuddyClient client,Uri service,string ticket,CancellationToken cancel)
    {
        await client.Login(service,ticket,cancel).ConfigureAwait(false);
        return "\n\n已连接 WorkBuddy 本地助理。";
    }
    void BuddySend()
    {
        if(work!=null){
            BuddyDisconnect();Append("已停止等待并断开登录。已提交的任务可能仍在运行。",Hint);return;
        }
        var text=input.Text.Trim();
        if(buddy?.Connected!=true||text=="")return;
        input.Clear();
        Append("\n\n你\n",Accent);Append(text,Ink);Append("\n\nWorkBuddy\n",Accent);
        waiting=new CancellationTokenSource();
        work=buddy.Ask(text,waiting.Token);
    }
    void BuddyTick()
    {
        if(work?.IsCompleted!=true)return;
        try{Append(work.GetAwaiter().GetResult(),Ink);}
        catch(Exception ex){
            Append("\n"+(ex is InvalidOperationException?ex.Message:"请求未完成，请到 WorkBuddy 核对状态，避免重复发送。"),Color.Firebrick);
            if(buddy?.Connected!=true){buddy?.Dispose();buddy=null;}
        }
        finally{work=null;waiting?.Dispose();waiting=null;}
    }
}
