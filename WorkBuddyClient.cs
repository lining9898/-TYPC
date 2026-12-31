using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using static CadDrawingNumber.McpTools;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace CadDrawingNumber;

// Short-lived user token, never the application's client_secret.
// Only send bearer credentials to Tencent. Reject redirects on both hosts.
internal sealed class WorkBuddyClient : IDisposable
{
    const string Api="https://www.workbuddy.cn/openapi/v2/localassistant";
    readonly HttpClient http;
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    string token="";
    internal static Uri? Authority()
    {
        var url=Environment.GetEnvironmentVariable("TYPC_WORKBUDDY_AUTH");
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.UserInfo!=""
           ||uri.Query!=""||uri.Fragment!=""||uri.AbsolutePath!="/")return null;
        return uri;
    }
    internal WorkBuddyClient(HttpMessageHandler? transport=null)
    {
        http=new HttpClient(transport??new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
            MaxResponseContentBufferSize=2000000,Timeout=TimeSpan.FromSeconds(20)};
    }
    internal bool Connected=>token!="";
    async Task<Map> Request(string url,object? body,CancellationToken cancel,bool exchange=false)
    {
        using var req=new HttpRequestMessage(body==null?HttpMethod.Get:HttpMethod.Post,url);
        if(!exchange)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if(body!=null)req.Content=new StringContent(json.Serialize(body),Encoding.UTF8,"application/json");
        using var response=await http.SendAsync(req,cancel).ConfigureAwait(false);
        if((int)response.StatusCode==401||(int)response.StatusCode==403){
            token="";throw new InvalidOperationException("授权已失效或权限不足，请重新登录。");
        }
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException("WorkBuddy 请求失败，HTTP "+(int)response.StatusCode);
        var data=(Map)json.DeserializeObject(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        if(exchange)return data;
        if(!Equals(data["code"],0))throw new InvalidOperationException("WorkBuddy 拒绝请求，请检查助理状态及授权。");
        return Object(data,"data");
    }
    internal async Task Login(Uri authority,string ticket,CancellationToken cancel)
    {
        if(authority.Scheme!="https"||ticket.Length!=32||!ticket.All(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'))
            throw new InvalidOperationException("请填写浏览器显示的 32 位一次性登录码。");
        var reply=await Request(new Uri(authority,"exchange").AbsoluteUri,new{ticket},cancel,true).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        token=Text(reply,"access_token");
        if(token=="")throw new InvalidOperationException("登录码无效，请重试。");
        try{await CheckOnline(cancel).ConfigureAwait(false);}
        catch{token="";throw;}
    }
    async Task CheckOnline(CancellationToken cancel)
    {
        if(!Connected)throw new InvalidOperationException("请先登录。");
        var status=await Request(Api,null,cancel).ConfigureAwait(false);
        if(!Equals(status["online"],true))throw new InvalidOperationException("请先在 WorkBuddy 中启用本地助理并保持在线。");
    }
    internal async Task<string> Ask(string text,CancellationToken cancel)
    {
        await CheckOnline(cancel).ConfigureAwait(false);
        var sent=await Request(Api+"/message",new{content=text,msg_type="text"},cancel).ConfigureAwait(false);
        var cursor=Text(sent,"message_id");
        if(cursor=="")throw new InvalidOperationException("未收到消息编号，请在 WorkBuddy 核实，避免重复发送。");
        // Tencent exposes an account-wide assistant feed, not a per-DWG thread.
        for(int i=0;i<100;i++){
            await Task.Delay(1500,cancel).ConfigureAwait(false);
            var page=await Request(Api+"/message?message_id="+Uri.EscapeDataString(cursor),null,cancel).ConfigureAwait(false);
            var messages=((object[])page["messages"]).OfType<Map>().ToArray();
            if(messages.Any(m=>Text(m,"role")=="user"&&Text(m,"message_id")!=cursor))
                return "本地助理收到其他消息。为避免串话，请在 WorkBuddy 查看结果。";
            var parts=new System.Collections.Generic.List<string>();
            foreach(var row in messages){
                string id=Text(row,"message_id");
                if(id==""||id==cursor)continue;
                cursor=id;
                if(Text(row,"role")!="assistant")continue;
                string kind=Text(row,"msg_type");
                if(kind.Contains("permission"))return "助理需要确认，请到 WorkBuddy 处理。";
                if(kind=="text"&&row["content"] is object[] items)
                    parts.AddRange(items.OfType<string>().Where(x=>!string.IsNullOrWhiteSpace(x)));
            }
            if(parts.Count>0)return string.Join("\n",parts);
        }
        return "仍在等待回复，请到 WorkBuddy 查看进度。";
    }
    public void Dispose(){token="";http.Dispose();}
}
