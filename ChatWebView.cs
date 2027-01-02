using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CadDrawingNumber;

// Keep SDK types out of the chat form so API mode works even without WebView2.
internal static class ChatWebView
{
    static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TYPC","WebChat");
    static readonly Assembly Plugin=typeof(ChatWebView).Assembly;
    static byte[] Resource(string name)
    {
        using var input=Plugin.GetManifestResourceStream("TYPC."+name);
        using var buffer=new MemoryStream();
        input.CopyTo(buffer);
        return buffer.ToArray();
    }
    static readonly Lazy<Assembly> Core=new Lazy<Assembly>(()=>Assembly.Load(Resource("Microsoft.Web.WebView2.Core.dll")));
    static readonly Lazy<Assembly> Forms=new Lazy<Assembly>(()=>Assembly.Load(Resource("Microsoft.Web.WebView2.WinForms.dll")));
    static Assembly? Resolve(object sender,ResolveEventArgs args)
    {
        if(args.RequestingAssembly!=null&&args.RequestingAssembly!=Plugin&&(!Forms.IsValueCreated||args.RequestingAssembly!=Forms.Value))return null;
        var name=new AssemblyName(args.Name);
        Assembly? lib=name.Name=="Microsoft.Web.WebView2.Core"?Core.Value:
            name.Name=="Microsoft.Web.WebView2.WinForms"?Forms.Value:null;
        return string.Equals(lib?.FullName,args.Name,StringComparison.OrdinalIgnoreCase)?lib:null;
    }
    static bool installed;
    internal static Task Load(Panel parent,Uri site,Action<string> status)
    {
        EnsureInstalled();
        return Open(parent,site,status);
    }
    internal static void EnsureInstalled()
    {
        if(!installed){
            const string file="WebView2Loader.dll";
            string folder=Path.Combine(Root,"1.0.3537.50","x64");
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,file);
            byte[] loader=Resource(file);
            if(!File.Exists(path)){
                using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                stream.Write(loader,0,loader.Length);
            }
            if(!loader.SequenceEqual(File.ReadAllBytes(path)))throw new InvalidDataException();
            AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
            try{SetLoader(folder);installed=true;}
            catch{AppDomain.CurrentDomain.AssemblyResolve-=Resolve;throw;}
        }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void SetLoader(string folder)=>CoreWebView2Environment.SetLoaderDllFolderPath(folder);

    // Only allow top-level navigation to the selected service and known sign-in domains.
    internal static bool Allowed(Uri site,string url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var target)||target.Scheme!="https"||
            !target.IsDefaultPort||target.UserInfo!="")return false;
        string host=target.IdnHost;
        string root=site.IdnHost.Substring(site.IdnHost.IndexOf('.')+1);
        if(site.IdnHost.Split('.').Length==2||site.IdnHost=="gemini.google.com"||site.IdnHost=="yuanbao.tencent.com")
            root=site.IdnHost;
        if(host==root||host.EndsWith("."+root,StringComparison.Ordinal))return true;
        return new[]{"accounts.google.com","login.microsoftonline.com","appleid.apple.com","open.weixin.qq.com",
            "passport.aliyun.com","login.taobao.com","accounts.x.ai","x.com","auth.openai.com","auth.chatgpt.com",
            "accounts.x.com","login.live.com","passport.doubao.com","login.anthropic.com","auth.claude.com"}.Contains(host);
    }
    static async Task Open(Panel parent,Uri site,Action<string> status)
    {
        var browser=new WebView2{Dock=DockStyle.Fill,Visible=false};
        parent.Controls.Add(browser);
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Root,"Profiles",site.Host));
        if(browser.IsDisposed)return;
        await browser.EnsureCoreWebView2Async(env);
        if(browser.IsDisposed)return;
        var core=browser.CoreWebView2;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsWebMessageEnabled=false;
        core.Settings.IsPasswordAutosaveEnabled=false;
        core.Settings.IsGeneralAutofillEnabled=false;
        core.Settings.AreDevToolsEnabled=false;
        core.Settings.IsStatusBarEnabled=true;
        core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.DownloadStarting+=(s,e)=>{e.Cancel=true;status("下载请使用「浏览器打开」");};
        core.NewWindowRequested+=(s,e)=>{e.Handled=true;status("该操作需要新窗口，请用「浏览器打开」");};
        core.NavigationStarting+=(s,e)=>{
            if(!Allowed(site,e.Uri)){e.Cancel=true;status("跨站跳转已阻止，请用「浏览器打开」");return;}
            status("正在打开 "+new Uri(e.Uri).IdnHost);
        };
        core.SourceChanged+=(s,e)=>{if(Uri.TryCreate(core.Source,UriKind.Absolute,out var u))status(u.IdnHost);};
        core.NavigationCompleted+=(s,e)=>{
            if(browser.IsDisposed)return;
            if(e.IsSuccess)status(new Uri(core.Source).IdnHost+"   ·   网页不读取图纸");
            else if(e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)
                status("网页加载失败，请重试或用「浏览器打开」");
        };
        core.ProcessFailed+=(s,e)=>status("网页进程已中断，请点「重新加载」");
        browser.Visible=true;browser.BringToFront();
        core.Navigate(site.AbsoluteUri);
    }
}
