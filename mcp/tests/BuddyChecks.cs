using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using CadDrawingNumber;

internal sealed class BuddyChecks:HttpMessageHandler
{
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    readonly Action<bool,string> check;
    bool online=true,other;
    int posts;
    BuddyChecks(Action<bool,string> assert)=>check=assert;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel)
    {
        var url=req.RequestUri!;
        HttpResponseMessage Reply(object value)=>new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json.Serialize(value))};
        if(url.Host=="test.invalid"){
            check(req.Headers.Authorization==null&&url.AbsolutePath=="/exchange","no bearer to broker");
            return Reply(new{access_token="mock"});
        }
        check(url.Host=="www.workbuddy.cn"&&req.Headers.Authorization?.ToString()=="Bearer mock","only Tencent gets bearer");
        if(url.AbsolutePath=="/openapi/v2/localassistant")return Reply(new{code=0,data=new{online}});
        check(url.AbsolutePath=="/openapi/v2/localassistant/message","assistant endpoint");
        if(req.Method==HttpMethod.Post){
            var text=await req.Content!.ReadAsStringAsync();
            check(text.Contains("统计图块")&&text.Contains("\"msg_type\":\"text\""),"send text");
            posts++;
            return Reply(new{code=0,data=new{message_id="msg-1"}});
        }
        check(url.Query=="?message_id=msg-1","incremental only");
        return Reply(new{code=0,data=new{messages=new[]{new{message_id="msg-2",role=other?"user":"assistant",
            content=new[]{"图块统计结果"},msg_type="text"}}}});
    }
    internal static void Run(Action<bool,string> check)
    {
        var handler=new BuddyChecks(check);
        using var client=new WorkBuddyClient(handler);
        client.Login(new Uri("https://test.invalid/"),new string('a',32),CancellationToken.None).GetAwaiter().GetResult();
        string Ask()=>client.Ask("统计图块",CancellationToken.None).GetAwaiter().GetResult();
        check(client.Connected&&Ask()=="图块统计结果","receive reply");
        handler.other=true;
        check(Ask().Contains("其他消息"),"mixed conversation");
        handler.online=false;
        bool stopped=false;
        try{Ask();}catch(InvalidOperationException){stopped=true;}
        check(stopped&&handler.posts==2,"offline prevents post");
    }
}
