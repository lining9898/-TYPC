using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace CadDrawingNumber;

internal sealed partial class ChatWindow
{
    ApiChat? api;
    string apiProblem="";
    internal void ChooseApi(int index)
    {
        if(IsDisposed)return;
        if(provider.SelectedIndex!=index)provider.SelectedIndex=index;
        else Guard(()=>{Disconnect();Connect();});
    }
    void ConfigureApi()
    {
        using var form=new UI.ModelSettingsForm(new PlotMemory(name:"models"),provider.SelectedIndex);
        if(form.ShowDialog(this)==DialogResult.OK)ChooseApi(form.Selected);
    }
    void ApiWelcome()
    {
        var prefs=new PlotMemory(name:"models");
        var p=new ModelProfile(prefs,provider.SelectedIndex);
        p.ApplyDefaults();
        models.Items.Clear();models.Items.Add(p.Model==""?"请设置模型 ID":p.Model);models.SelectedIndex=0;
        history.Clear();history.ClearUndo();
        api=null;
        try{
            var client=new ApiChat(p,ApiKey.Read(p,prefs.Get("protected."+p.Slot)));
            apiProblem=client.Problem();
            if(apiProblem=="")api=client;
        }catch(Exception){apiProblem="请重新填写 API Key。";}
        Append(p.Provider+"  ·  "+p.Model+"\n\n",Accent);
        if(api==null){Append(apiProblem+" 点击「接口设置」配置并测试。",Ink);return;}
        Append("服务地址  "+p.Endpoint+"\n\n",Hint);
        Append(granted?"查询结果会发送给此服务。启动工具仍需在 CAD 中确认。":
            "仅发送对话文字。需要查询当前图纸时，请先点「授权图纸」。",Ink);
        Append("\n\n保留最近 8 轮对话。回车发送，Shift + 回车换行。",Hint);
    }
    void ApiRefresh()
    {
        bool busy=work!=null;
        account.Text=busy?"正在处理…":api==null?"待配置":"已配置";
        login.Text="接口设置";login.Enabled=!busy;
        clear.Text="新对话";clear.Enabled=!busy;models.Enabled=false;
        grant.Text=granted?"断开图纸":"授权图纸";grant.Enabled=!busy&&api!=null;
        drawing.Text=granted?"已授权  ·  "+name:"未授权图纸  ·  仅文字对话";
        state.Text=busy?"等待模型回复…":api==null?apiProblem:"按所选平台的账户和额度计费";
        send.Enabled=api!=null;send.Text=busy?"停止":"发送";
    }
    void ApiSend()
    {
        if(work!=null){StopRequest();Append("已停止等待。",Hint);return;}
        string question=input.Text.Trim();
        if(api==null||question=="")return;
        input.Clear();
        Append("\n\n你\n",Accent);Append(question,Ink);Append("\n\n"+provider.Text+"\n",Accent);
        api.Begin(question);
        waiting=new CancellationTokenSource();
        work=api.Send(granted,waiting.Token);
    }
    void ApiTick()
    {
        var task=work;
        if(task?.IsCompleted!=true||api==null)return;
        try{
            string Run(McpQuery query)=>granted&&work==task?execute(query):throw new OperationCanceledException();
            var answer=api.Accept(task.GetAwaiter().GetResult(),granted?Run:null);
            if(work!=task)return;
            if(answer==null){work=api.Send(granted,waiting!.Token);return;}
            Append(answer,Ink);
        }catch(Exception e){
            if(work==task)Append(ApiChat.Error(e),Color.Firebrick);
        }finally{
            if(work==task)StopRequest();
        }
    }
}
