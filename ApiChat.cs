using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace CadDrawingNumber;

internal static class ApiKey
{
    static byte[] Binding(ModelProfile p)=>Encoding.UTF8.GetBytes(p.Provider+"\n"+p.Endpoint.TrimEnd('/'));
    internal static string Seal(ModelProfile p,string key)=>key==""?"":Convert.ToBase64String(
        ProtectedData.Protect(Encoding.UTF8.GetBytes(key),Binding(p),DataProtectionScope.CurrentUser));
    internal static string Read(ModelProfile p,string value)=>value==""?"":Encoding.UTF8.GetString(
        ProtectedData.Unprotect(Convert.FromBase64String(value),Binding(p),DataProtectionScope.CurrentUser));
}

internal sealed class ApiChat
{
    static readonly HttpClient Client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
        Timeout=TimeSpan.FromMinutes(3),MaxResponseContentBufferSize=2097152};
    readonly JavaScriptSerializer json=new JavaScriptSerializer{RecursionLimit=48};
    readonly List<object> previous=new List<object>(),turn=new List<object>();
    readonly ModelProfile profile;
    readonly string key;
    bool requested;
    internal ApiChat(ModelProfile profile,string key){this.profile=profile;this.key=key;}
    internal string Problem()
    {
        string problem=profile.Validate();
        if(problem!="")return problem;
        if(profile.Model==""||profile.Endpoint=="")return "请填写模型 ID 和接口地址。";
        if(key==""&&!new Uri(profile.Endpoint).IsLoopback)return "请填写 API Key。";
        if(key.Any(c=>c<33||c>126))return "密钥中含有无效字符。";
        return "";
    }
    internal void Begin(string question)
    {
        turn.Clear();requested=false;
        turn.Add(new{role="user",content=question});
    }
    internal HttpRequestMessage Request(bool granted)
    {
        if(Problem()!="")throw new InvalidOperationException(Problem());
        var body=new Map{{"model",profile.Model},{"messages",previous.Concat(turn).ToArray()},{"stream",false}};
        if(granted)body["tools"]=McpTools.ChatFunctions();
        var url=profile.Endpoint.TrimEnd('/');
        if(!url.EndsWith("/chat/completions",StringComparison.OrdinalIgnoreCase))url+="/chat/completions";
        var req=new HttpRequestMessage(HttpMethod.Post,url);
        if(key!="")req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
        req.Content=new StringContent(json.Serialize(body),Encoding.UTF8,"application/json");
        return req;
    }
    internal async Task<string> Send(bool granted,CancellationToken cancel)
    {
        using var req=Request(granted);
        using var response=await Client.SendAsync(req,cancel).ConfigureAwait(false);
        if(!response.IsSuccessStatusCode){
            int code=(int)response.StatusCode;
            string reason=code==401||code==403?"检查密钥和模型权限":code==429||code==402?"检查余额、额度和请求频率":
                code==404?"检查接口地址和模型 ID":granted&&code==400?"检查模型是否支持工具调用，可断开图纸重试":"检查接口地址和模型配置";
            throw new ApiFailure($"服务返回 HTTP {code}，请{reason}。");
        }
        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
    }
    // Called on the CAD thread. Keep tool exchanges within a single turn.
    internal string? Accept(string raw,Func<McpQuery,string>? call)
    {
        var root=(Map)json.DeserializeObject(raw);
        if(!root.TryGetValue("choices",out var choices)||!(choices is object[] list)||list.Length==0)
            throw new ApiFailure("未收到有效回复，请核对模型和接口格式。");
        var msg=McpTools.Object((Map)list[0],"message");
        var answer=McpTools.Text(msg,"content");
        if(msg.TryGetValue("tool_calls",out var tools)&&tools is object[] batch&&batch.Length>0){
            if(call==null||batch.Length>6||turn.Count+batch.Length>16)
                throw new ApiFailure("未授权或查询次数超限，已停止。");
            var queries=batch.Cast<Map>().Select(item=>{
                var fn=McpTools.Object(item,"function");
                var id=McpTools.Text(item,"id");
                if(id==""||McpTools.Text(item,"type")!="function")throw new ArgumentException();
                var args=(Map)json.DeserializeObject(McpTools.Text(fn,"arguments"));
                return (id,query:McpTools.Query(new Map{{"name",McpTools.Text(fn,"name")},{"arguments",args}}));
            }).ToArray();
            if(queries.Count(q=>q.query.Name==McpQuery.Run)>(requested?0:1))
                throw new ApiFailure("已阻止重复启动 CAD 工具。");
            msg["role"]="assistant";turn.Add(msg);
            foreach(var q in queries){
                requested|=q.query.Name==McpQuery.Run;
                turn.Add(new{role="tool",tool_call_id=q.id,content=call(q.query)});
            }
            return null;
        }
        if(string.IsNullOrWhiteSpace(answer))throw new ApiFailure("模型未返回文字，请检查服务设置。");
        previous.Add(turn[0]);previous.Add(new{role="assistant",content=answer});
        if(previous.Count>16)previous.RemoveRange(0,2);
        turn.Clear();
        return answer;
    }
    internal static string Error(Exception e)=>e is ApiFailure?e.Message:e is OperationCanceledException?
        "请求超时。":e is HttpRequestException?"无法连接模型，请检查网络及地址。":"请检查服务返回格式及工具参数。";
    sealed class ApiFailure:Exception{internal ApiFailure(string message):base(message){}}
}
