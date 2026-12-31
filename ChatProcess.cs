using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CadDrawingNumber;

internal sealed class ChatProcess : IDisposable
{
    readonly Process child=new Process();
    readonly BlockingCollection<string> send=new BlockingCollection<string>(64);
    readonly ConcurrentQueue<string> receive=new ConcurrentQueue<string>();
    readonly string home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TYPC","sessions",Guid.NewGuid().ToString("N"));
    volatile bool closed,broken;
    internal ChatSession Session{get;}

    static string FindCodex()
    {
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OpenAI","Codex","bin");
        var candidates=(Directory.Exists(root)?Directory.GetDirectories(root).OrderByDescending(Directory.GetLastWriteTimeUtc).ToArray():Array.Empty<string>())
            .Concat((Environment.GetEnvironmentVariable("PATH")??"").Split(';').Select(p=>p.Trim().Trim('"')));
        foreach(var folder in candidates){
            if(folder.Length<3||folder[1]!=':'||folder[2]!='\\'||folder.IndexOfAny(Path.GetInvalidPathChars())>=0)continue;
            string path=Path.Combine(folder,"codex.exe");
            if(File.Exists(path))return path;
        }
        throw new InvalidOperationException("未找到 codex.exe，请安装或更新 Codex。");
    }
    internal ChatProcess(Func<McpQuery,string> call)
    {
        var info=new ProcessStartInfo(FindCodex(),"-c cli_auth_credentials_store=ephemeral app-server"){
            WorkingDirectory=home,CreateNoWindow=true,UseShellExecute=false,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)};
        foreach(string key in info.EnvironmentVariables.Keys.Cast<string>().ToArray())
            if(new[]{"CODEX_","OPENAI_","CHATGPT_","AZURE_OPENAI_"}.Any(x=>key.StartsWith(x,StringComparison.OrdinalIgnoreCase)))
                info.EnvironmentVariables.Remove(key);
        info.EnvironmentVariables["CODEX_HOME"]=home;
        Session=new ChatSession(line=>{
            if(!send.TryAdd(line))throw new InvalidOperationException("连接繁忙，请重新连接。");
        },call);
        child.StartInfo=info;
        Directory.CreateDirectory(home);
        try{
            child.OutputDataReceived+=(s,e)=>{if(e.Data!=null&&!closed)receive.Enqueue(e.Data);};
            child.ErrorDataReceived+=(s,e)=>{};
            child.Start();
            child.BeginOutputReadLine();
            child.BeginErrorReadLine();
            var stream=child.StandardInput.BaseStream;
            Task.Run(()=>{
                try{
                    using var writer=new StreamWriter(stream,new UTF8Encoding(false)){NewLine="\n",AutoFlush=true};
                    foreach(var line in send.GetConsumingEnumerable())writer.WriteLine(line);
                }catch(Exception){broken=true;}
            });
            Session.Start();
        }catch{Dispose();throw;}
    }
    internal void Tick()
    {
        for(int i=0;i<80&&!closed&&receive.TryDequeue(out var line);i++)Session.Receive(line);
        if(closed)return;
        if(broken||child.HasExited)throw new InvalidOperationException("Codex 连接中断，请更新或重连。");
        if(Session.TimedOut)throw new InvalidOperationException("Codex 请求超时，请重连。");
    }
    public void Dispose()
    {
        if(closed)return;
        closed=true;
        send.CompleteAdding();
        try{if(!child.HasExited){child.Kill();child.WaitForExit(250);}}catch(Exception){}
        child.Dispose();
        // Only remove the random session directory created by this instance.
        try{Directory.Delete(home,true);return;}
        catch(IOException){}
        catch(UnauthorizedAccessException){return;}
        Task.Run(()=>{
            for(int i=0;i<5;i++){
                try{Directory.Delete(home,true);return;}
                catch(IOException){System.Threading.Thread.Sleep(250);}
                catch(UnauthorizedAccessException){return;}
            }
        });
    }
}
