using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CadDrawingNumber;

internal sealed class CloudSettingsForm:Form
{
    readonly CloudOptions options;
    readonly string[] styles;
    readonly Dictionary<string,bool> layers;
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly Label message=new Label{Text="正在加载批注设置…",TextAlign=ContentAlignment.MiddleCenter,Dock=DockStyle.Fill};
    internal CloudSettingsForm(CloudOptions current,string[] styleNames,Dictionary<string,bool> layerNames)
    {
        options=current;styles=styleNames;layers=layerNames;
        Text="TYPC  ·  云线批注设置";
        ShowIcon=ShowInTaskbar=MaximizeBox=MinimizeBox=false;
        StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
        AutoScaleMode=AutoScaleMode.None;BackColor=Color.White;
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        using var g=CreateGraphics();
        double scale=Math.Min(g.DpiX/96d,Math.Min((area.Width-32)/1000d,(area.Height-64)/658d));
        ClientSize=new Size((int)(1000*scale),(int)(658*scale));
        Controls.Add(message);
        Shown+=(s,e)=>{
            try{ChatWebView.EnsureInstalled();StartBrowser();}
            catch(Exception){Failed();}
        };
    }

    void Failed()
    {
        if(IsDisposed)return;
        message.Text="无法加载批注设置，请检查 Microsoft Edge WebView2 运行时。";
        message.BringToFront();
    }

    // This view only displays the packaged settings page. No drawing or user data is injected as HTML.
    [MethodImpl(MethodImplOptions.NoInlining)]
    void StartBrowser()
    {
        var browser=new WebView2{Dock=DockStyle.Fill,CreationProperties=new CoreWebView2CreationProperties{
            UserDataFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TYPC","LocalSettings")}};
        Controls.Add(browser);
        browser.CoreWebView2InitializationCompleted+=(sender,args)=>{
            if(IsDisposed||browser.IsDisposed)return;
            if(!args.IsSuccess){Failed();return;}
            try{
                var core=browser.CoreWebView2;
                core.Settings.AreHostObjectsAllowed=false;
                core.Settings.AreDefaultContextMenusEnabled=false;
                core.Settings.AreDevToolsEnabled=false;
                core.Settings.IsZoomControlEnabled=false;
                core.Settings.IsGeneralAutofillEnabled=false;
                core.Settings.IsPasswordAutosaveEnabled=false;
                core.NewWindowRequested+=(s,e)=>e.Handled=true;
                bool first=true;
                core.NavigationStarting+=(s,e)=>{
                    e.Cancel=!first||!(e.Uri=="about:blank"||e.Uri.StartsWith("data:text/html;",StringComparison.OrdinalIgnoreCase));
                    first=false;
                };
                core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
                core.WebMessageReceived+=(s,e)=>{
                    if(IsDisposed||e.Source!="about:blank")return;
                    string data=e.WebMessageAsJson;
                    if(data=="\"ready\""){
                        core.PostWebMessageAsJson(json.Serialize(new{current=Values(options),defaults=Values(new CloudOptions()),
                            styles,layers=layers.OrderBy(p=>p.Key).Select(p=>new[]{p.Key,p.Value?"1":"0"}).ToArray()}));
                        browser.BringToFront();browser.Focus();return;
                    }
                    if(data=="\"cancel\""){BeginInvoke((Action)(()=>DialogResult=DialogResult.Cancel));return;}
                    if(data.Length>8192)return;
                    try{
                        var v=json.Deserialize<Dictionary<string,object>>(data);
                        if(!Apply(v))throw new FormatException();
                        BeginInvoke((Action)(()=>DialogResult=DialogResult.OK));
                    }catch(Exception){core.PostWebMessageAsJson(json.Serialize(new{error="请检查图层名和数值设置。"}));}
                };
                using var reader=new StreamReader(typeof(CloudSettingsForm).Assembly.GetManifestResourceStream("TYPC.CloudSettings.html"));
                core.NavigateToString(reader.ReadToEnd());
            }catch(Exception){Failed();}
        };
        _=browser.EnsureCoreWebView2Async();
    }
    static object Values(CloudOptions p)=>new{p.Shape,p.Radius,p.Jitter,p.Width,p.Style,p.Height,p.Author,p.Layer,
        p.Stroke,p.Leader,p.Text,p.Body,p.Date,p.By,p.Frame,p.Print};

    bool Apply(Dictionary<string,object> v)
    {
        double Number(string k)=>Convert.ToDouble(v[k],System.Globalization.CultureInfo.InvariantCulture);
        short ColorIndex(string k){
            var index=(int)v[k];
            if(index<1||index>7)throw new FormatException();
            return (short)index;
        }
        var p=new CloudOptions{
            Shape=(int)v["Shape"],Jitter=(int)v["Jitter"],Radius=Number("Radius"),Width=Number("Width"),Height=Number("Height"),
            Author=((string)v["Author"]).Trim(),Layer=((string)v["Layer"]).Trim(),Style=(string)v["Style"],
            Stroke=ColorIndex("Stroke"),Leader=ColorIndex("Leader"),Text=ColorIndex("Text"),
            Print=(bool)v["Print"],Body=(bool)v["Body"],Date=(bool)v["Date"],By=(bool)v["By"],Frame=(bool)v["Frame"]
        };
        bool Valid(double n)=>n>=1e-7&&n<=1e9;
        if(p.Shape<0||p.Shape>=CloudOptions.Shapes.Length||p.Jitter<0||p.Jitter>100||!Valid(p.Height)||!Valid(p.Radius)||
            !(p.Width>=0&&p.Width<=1e9)||p.Author.Length>60||p.By&&p.Author==""||p.Style!=""&&!styles.Contains(p.Style)||
            p.Layer.Length==0||p.Layer.Length>240||p.Layer.Any(char.IsControl)||p.Layer.IndexOfAny("<>/\\\":;?*|,=".ToCharArray())>=0)return false;
        if(layers.TryGetValue(p.Layer,out bool plot)&&plot!=p.Print&&
            layers.TryGetValue(CloudOptions.Variant(p.Layer,p.Print),out var other)&&other!=p.Print)return false;
        options.Shape=p.Shape;options.Radius=p.Radius;options.Width=p.Width;options.Jitter=p.Jitter;
        options.Height=p.Height;options.Author=p.Author;options.Style=p.Style;options.Layer=p.Layer;
        options.Stroke=p.Stroke;options.Leader=p.Leader;options.Text=p.Text;
        options.Body=p.Body;options.Date=p.Date;options.By=p.By;options.Frame=p.Frame;options.Print=p.Print;
        return true;
    }
}
