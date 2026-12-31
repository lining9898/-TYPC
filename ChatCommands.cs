using System;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using App=Autodesk.AutoCAD.ApplicationServices.Application;
using Forms=System.Windows.Forms;

namespace CadDrawingNumber;

public sealed partial class BeamSectionCommands
{
    static ChatWindow? chatWindow;
    static Document? chatDocument;

    [CommandMethod("TYAI",CommandFlags.Modal|CommandFlags.UsePickSet)]
    public void Chat()
    {
        var doc=App.DocumentManager.MdiActiveDocument;
        if(doc==null)return;
        if(chatWindow!=null&&!chatWindow.IsDisposed&&doc==chatDocument){chatWindow.Activate();return;}
        CloseChat();
        var manager=App.DocumentManager;
        var owner=App.MainWindow.Handle;
        var form=new ChatWindow(Forms.Screen.FromHandle(owner).WorkingArea,Path.GetFileName(doc.Name),
            query=>McpCad.ChatCall(doc,query),allow=>McpCad.SetChatDocument(allow?doc:null),
            ()=>{if(manager.MdiActiveDocument==doc&&doc.Editor.IsQuiescent)doc.SendStringToExecute("TYMCP ",false,false,false);},
            ()=>McpCad.ConnectionStatus(doc));
        chatWindow=form;chatDocument=doc;
        void Activated(object sender,DocumentCollectionEventArgs e){if(e.Document!=doc)CloseChat();}
        void Destroying(object sender,DocumentCollectionEventArgs e){if(e.Document==doc)CloseChat();}
        manager.DocumentActivated+=Activated;
        manager.DocumentToBeDestroyed+=Destroying;
        form.Disposed+=(s,e)=>{
            manager.DocumentActivated-=Activated;
            manager.DocumentToBeDestroyed-=Destroying;
            if(chatWindow==form){chatWindow=null;chatDocument=null;}
        };
        try{App.ShowModelessDialog(owner,form,false);}
        catch{CloseChat();throw;}
    }
    internal static void CloseChat()=>chatWindow?.Dispose();

    [CommandMethod("TYAIASK",CommandFlags.Modal|CommandFlags.NoHistory)]
    public void ConfirmChatTool()=>McpCad.Confirm(true);

    [CommandMethod("TYWB",CommandFlags.Modal)]
    public void ConfigureWorkBuddy()
    {
        var server=Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!,"TYPC.Mcp.exe");
        string config=WorkBuddySetup.ConfigPath;
        if(Forms.MessageBox.Show("为当前 Windows 用户添加 WorkBuddy 的 typc 服务？\n\n"+server+
            "\n"+config+"\n\n只登记工具路径，不保存账号。需另行执行 TYMCP 才能访问图纸。",
            "TYPC · WorkBuddy",Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Question,
            Forms.MessageBoxDefaultButton.Button2)!=Forms.DialogResult.Yes)return;
        try{
            bool added=WorkBuddySetup.Register(config,server);
            App.ShowAlertDialog((added?"已添加":"已配置")+" WorkBuddy 服务。请在 WorkBuddy 的 MCP 设置中检查 typc，必要时重启客户端。\n输入 TYMCP 授权当前图纸，再在 WorkBuddy 中查询图层或启动工具。");
        }catch(System.Exception ex){App.ShowAlertDialog("未修改 WorkBuddy 配置。\n"+ex.Message);}
    }
}
