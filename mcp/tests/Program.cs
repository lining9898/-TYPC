using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Web.Script.Serialization;
using CadDrawingNumber;

// Integration test: run with CAD disconnected. A real stdio host talks to a
// temporary same-user pipe; no Autodesk runtime or model call is needed.
static class Checks
{
    static int n;
    static void Check(bool ok,string label){
        if(!ok)throw new Exception("FAIL: "+label);
        n++;
    }
    static void Main(string[] args)
    {
        var json=new JavaScriptSerializer();
        int calls=0;
        string Dispatch(McpQuery q){
            Interlocked.Increment(ref calls);
            if(q.Name==McpQuery.Run)return json.Serialize(new{state="awaiting_user",command=q.Command});
            return json.Serialize(new{connected=true,drawing="测试梯段.dwg",tool=q.Name,offset=q.Offset,limit=q.Limit});
        }
        var info=new ProcessStartInfo(Path.GetFullPath(args[0])){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,StandardOutputEncoding=new UTF8Encoding(false)};
        using var child=Process.Start(info)!;
        using var input=new StreamWriter(child.StandardInput.BaseStream,new UTF8Encoding(false)){AutoFlush=true};
        string Send(string method,object p){
            input.WriteLine(json.Serialize(new{jsonrpc="2.0",method,@params=p,id=n+1}));
            var line=child.StandardOutput.ReadLineAsync();
            if(!line.Wait(16000)||line.Result==null)throw new Exception("stdio timeout");
            json.DeserializeObject(line.Result);
            return line.Result;
        }
        string Call(string name,object arguments)=>Send("tools/call",new{name,arguments});
        Check(Send("initialize",new{protocolVersion="2025-11-25"}).Contains("2025-11-25"),"init");
        input.WriteLine("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
        string tools=Send("tools/list",new{});
        Check(McpQuery.Lists.All(tools.Contains)&&tools.Contains(McpQuery.Run)&&tools.Contains(McpQuery.Status),"tools");
        using(var server=new McpListener(Dispatch)){
            Check(Call(McpQuery.Status,new{}).Contains("测试梯段.dwg"),"unicode");
            foreach(string tool in McpQuery.Lists){
                var r=Call(tool,new{offset=120,limit=9});
                Check(r.Contains(tool)&&r.Contains("120")&&r.Contains("测试梯段"),tool);
            }
            foreach(string command in McpQuery.Commands)
                Check(Call(McpQuery.Run,new{command}).Contains("awaiting_user"),command);
            int before=calls;
            Check(Call(McpQuery.Run,new{command="PLDY\nQUIT"}).Contains("-32602"),"no raw command");
            Check(Call(McpQuery.Run,new{command="DELBLK"}).Contains("-32602"),"no delete");
            Check(Call("typc_layers",new{limit=101}).Contains("-32602"),"limit");
            Check(Call("typc_layers",new{offset=-1}).Contains("-32602"),"offset");
            Check(Call("typc_selection",new{limit="20"}).Contains("-32602"),"typed args");
            Check(Call(McpQuery.Status,new{path="x.dwg"}).Contains("-32602"),"no path");
            Check(calls==before,"no dispatch");
            foreach(string packet in new[]{"typc_request_tool|0|30|SAVE","typc_layers|0|3000|","typc_reviews|1|30|PLDY","bad"}){
                bool invalid=false;
                try{McpQuery.Parse(packet);}catch(ArgumentException){invalid=true;}
                Check(invalid,"CAD validation");
            }
            Check(Call(McpQuery.Status,new{}).Contains("测试梯段"),"still connected");
        }
        Check(Call(McpQuery.Status,new{}).Contains("未连接"),"disconnected");
        using(var reopened=new McpListener(Dispatch)){
            Check(Call(McpQuery.Status,new{}).Contains("测试梯段"),"reconnect");
        }
        input.Close();
        Check(child.WaitForExit(3000)&&child.ExitCode==0,"shutdown");
        ChatChecks.Run(Check,info.FileName);
        Console.WriteLine("PASS "+n+" MCP checks");
    }
}
