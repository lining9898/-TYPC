using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CadDrawingNumber;

// The CAD endpoint never accepts JSON, arbitrary command text or file paths.
internal sealed class McpQuery
{
    internal static readonly string[] Commands={"DHBLK","LJJSDB","LJJSJG","PLDY","TZML","YZLT","TYAIREV"};
    internal static readonly string[] Lists={"typc_layers","typc_blocks","typc_selection","typc_reviews"};
    internal const string Status="typc_status",Run="typc_request_tool";
    internal readonly string Name,Command;
    internal readonly int Offset,Limit;

    internal McpQuery(string name,int offset=0,int limit=30,string command="")
    {
        if(!Lists.Contains(name)&&name!=Status&&name!=Run)throw new ArgumentException("未知工具");
        if(offset<0||offset>10000000||limit<1||limit>100)throw new ArgumentException("offset 或 limit 超出范围");
        if(name==Run?!Commands.Contains(command):command!="")throw new ArgumentException("不支持该命令");
        Name=name;Offset=offset;Limit=limit;Command=command;
    }
    internal string Pack()=>string.Join("|",Name,Offset.ToString(),Limit.ToString(),Command);
    internal static McpQuery Parse(string value)
    {
        var args=value.Split('|');
        if(args.Length!=4||!int.TryParse(args[1],out int offset)||!int.TryParse(args[2],out int limit))
            throw new ArgumentException("无效请求");
        return new McpQuery(args[0],offset,limit,args[3]);
    }
}

internal static class McpWire
{
    internal static string Name=>"TYPC.v1."+WindowsIdentity.GetCurrent().User!.Value;
    internal const string Offline="未连接 TYPC。请在同一台电脑打开 AutoCAD，NETLOAD 加载 v1.31.0 或更高版本，打开图纸并执行 TYMCP。";
    internal const string Busy="CAD 正忙或未响应。请结束当前命令，返回已授权的图纸后重试。";
    internal static void Write(Stream stream,string text)
    {
        byte[] bytes=Encoding.UTF8.GetBytes(text);
        if(bytes.Length>1024*1024)throw new IOException("数据量过大，请减小 limit");
        stream.Write(BitConverter.GetBytes(bytes.Length),0,4);
        stream.Write(bytes,0,bytes.Length);
        stream.Flush();
    }
    internal static string Read(Stream stream,int max)
    {
        byte[] Take(int count){
            var data=new byte[count];
            for(int pos=0;pos<count;){
                int n=stream.Read(data,pos,count-pos);
                if(n==0)throw new EndOfStreamException();
                pos+=n;
            }
            return data;
        }
        int length=BitConverter.ToInt32(Take(4),0);
        if(length<=0||length>max)throw new InvalidDataException("消息长度异常");
        return Encoding.UTF8.GetString(Take(length));
    }
    internal static string Call(McpQuery query,string? endpoint=null)
    {
        using var client=new NamedPipeClientStream(".",endpoint??Name,PipeDirection.InOut,
            PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
        try{client.Connect(800);}
        catch(TimeoutException){throw new IOException(Offline);}
        using var deadline=new Timer(_=>client.Dispose(),null,12000,Timeout.Infinite);
        Write(client,query.Pack());
        string result=Read(client,1024*1024);
        if(result.StartsWith("!"))throw new InvalidOperationException(result.Substring(1));
        return result;
    }
}

internal sealed class McpListener:IDisposable
{
    readonly Func<McpQuery,string> dispatch;
    readonly NamedPipeServerStream pipe;
    volatile bool closed;
    internal McpListener(Func<McpQuery,string> handler,string? endpoint=null)
    {
        dispatch=handler;
        var acl=new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
            PipeAccessRights.FullControl,AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!,
            PipeAccessRights.FullControl,AccessControlType.Allow));
        pipe=new NamedPipeServerStream(endpoint??McpWire.Name,PipeDirection.InOut,1,
            PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,65536,acl);
        Task.Run(Listen);
    }
    void Listen()
    {
        while(!closed)
        {
            try{
                pipe.WaitForConnection();
                if(closed)return;
                using var timeout=new Timer(_=>{try{pipe.Disconnect();}catch(IOException){}catch(InvalidOperationException){}},
                    null,10000,Timeout.Infinite);
                string result;
                try{result=dispatch(McpQuery.Parse(McpWire.Read(pipe,256)));}
                catch(Exception ex){result="!"+ex.Message;}
                McpWire.Write(pipe,result);
                pipe.WaitForPipeDrain();
            }
            catch(Exception ex) when(ex is IOException||ex is InvalidOperationException){if(closed)return;}
            finally{
                try{if(!closed&&pipe.IsConnected)pipe.Disconnect();}
                catch(IOException){}catch(InvalidOperationException){}
            }
        }
    }
    public void Dispose(){closed=true;pipe.Dispose();}
}
