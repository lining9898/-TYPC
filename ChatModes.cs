using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CadDrawingNumber;

internal sealed partial class ChatWindow
{
    readonly Button assistantMode=ButtonFor("智能助手"),webMode=ButtonFor("网页对话"),
        external=ButtonFor("浏览器打开"),reload=ButtonFor("重新加载");
    readonly Label address=new Label{ForeColor=Hint,UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
    Control[] assistantControls=Array.Empty<Control>();
    Panel? page;
    bool web;
    Uri Site=>new Uri(ModelProfile.ChatSite(provider.SelectedIndex));
    void SetupModes()
    {
        assistantControls=Controls.Cast<Control>().Where(c=>c!=provider).ToArray();
        void Place(Control control,int x,int y,int width,int height,AnchorStyles anchor=AnchorStyles.Left|AnchorStyles.Top){
            control.SetBounds(x,y,width,height);control.Anchor=anchor;Controls.Add(control);
        }
        Place(assistantMode,16,8,180,30);Place(webMode,204,8,182,30);
        Place(external,156,51,136,31,AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right);
        Place(reload,300,51,86,31,AnchorStyles.Top|AnchorStyles.Right);
        Place(address,16,84,370,26,AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right);
        assistantMode.Click+=(s,e)=>SwitchMode(false);
        webMode.Click+=(s,e)=>SwitchMode(true);
        external.Click+=(s,e)=>{
            try{Process.Start(new ProcessStartInfo(Site.AbsoluteUri){UseShellExecute=true});}
            catch(Exception){address.Text="请手动访问 "+Site.AbsoluteUri;}
        };
        reload.Click+=(s,e)=>LoadPage();
        StyleModes();
    }
    void StyleModes()
    {
        foreach(var b in new[]{assistantMode,webMode}){
            bool selected=(b==webMode)==web;
            b.BackColor=selected?Accent:Pale;b.ForeColor=selected?Color.White:Accent;
        }
        foreach(var c in assistantControls)c.Visible=!web;
        address.Visible=external.Visible=reload.Visible=web;
    }
    void SwitchMode(bool showWeb)
    {
        if(showWeb==web)return;
        if(showWeb&&(granted||ChatBusy||process!=null||input.TextLength>0||send.Enabled&&history.Text.Contains("\n你\n"))&&
            MessageBox.Show(this,"切换到网页会清空本次助手对话、退出助手账号并断开图纸授权。继续吗？",
            "网页对话",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        Disconnect();
        web=showWeb;StyleModes();
        if(web)LoadPage();else Guard(Connect);
    }
    void ClosePage()
    {
        var old=page;page=null;old?.Dispose();
    }
    async void LoadPage()
    {
        ClosePage();
        var site=Site;
        var pane=page=new Panel{BackColor=Color.White,Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right|AnchorStyles.Bottom};
        pane.SetBounds(0,address.Bottom+2,ClientSize.Width,ClientSize.Height-address.Bottom-2);
        Controls.Add(pane);
        void Status(string text){if(page==pane&&!IsDisposed)address.Text=text;}
        Status("正在打开 "+site.Host);
        try{await ChatWebView.Load(pane,site,Status);}
        catch(Exception){
            if(page!=pane||IsDisposed)return;
            Status("无法加载网页，请用「浏览器打开」");
            pane.Controls.Add(new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,ForeColor=Hint,
                Text="请检查 Microsoft Edge WebView2 运行时。\n\n也可以在默认浏览器里打开 "+site.Host});
        }
    }
}
