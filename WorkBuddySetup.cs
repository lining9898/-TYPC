using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace CadDrawingNumber;

internal static class WorkBuddySetup
{
    internal static string ConfigPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".workbuddy","mcp.json");
    internal static bool Register(string config,string server)
    {
        if(!File.Exists(server)||!File.Exists(server+".config"))throw new FileNotFoundException("请完整解压插件包，保留同目录的 TYPC.Mcp.exe 及配置文件。");
        var serializer=new JavaScriptSerializer();
        string? original=File.Exists(config)?File.ReadAllText(config):null;
        var root=original==null?new Map():serializer.DeserializeObject(original) as Map
            ??throw new InvalidDataException("现有配置不是 JSON 对象，未修改。");
        var servers=McpTools.Object(root,"mcpServers");
        if(servers.TryGetValue("typc",out var entry)){
            if(entry is Map settings){
                string existing=McpTools.Text(settings,"command");
                if(string.Equals(existing,server,StringComparison.OrdinalIgnoreCase))return false;
            }
            throw new InvalidOperationException("已有其他 typc 配置，请在 WorkBuddy 的 MCP 设置中核实路径。");
        }
        servers.Add("typc",new{command=server,args=Array.Empty<string>()});
        root["mcpServers"]=servers;
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        string temp=config+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(temp,serializer.Serialize(root),new UTF8Encoding(false));
            if(original==null)File.Move(temp,config);
            else{
                if(File.ReadAllText(config)!=original)throw new IOException("配置已变化，请重试。");
                File.Replace(temp,config,null);
            }
        }finally{if(File.Exists(temp))File.Delete(temp);}
        return true;
    }
}
