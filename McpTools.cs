using System;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace CadDrawingNumber;

internal static class McpTools
{
    static object Tool(bool isolated,bool chat,string name,string description)
    {
        var props=new Map();
        bool run=name==McpQuery.Run;
        if(McpQuery.Lists.Contains(name)){
            props["offset"]=new{type="integer",minimum=0,maximum=10000000,description="从第几项开始，默认 0"};
            props["limit"]=new{type="integer",minimum=1,maximum=100,description="最多返回条数，默认 30"};
        }
        if(run)props["command"]=new{type="string",@enum=McpQuery.Commands};
        var inputSchema=new{type="object",properties=props,additionalProperties=false,
            required=run?new[]{"command"}:new string[0]};
        if(chat)return new{type="function",function=new{name,description,parameters=inputSchema}};
        if(isolated)return new{type="function",name,description,inputSchema,deferLoading=false};
        return new{name,description,inputSchema,
            annotations=new{readOnlyHint=!run,destructiveHint=run,idempotentHint=!run,openWorldHint=false}};
    }
    internal static object[] Describe(bool isolated=false) => Describe(isolated,false);
    internal static object[] ChatFunctions()=>Describe(false,true);
    static object[] Describe(bool isolated,bool chat) => new object[]{
        Tool(isolated,chat,"typc_status","查看本机 TYPC 与当前授权的 CAD 图纸连接状态、当前空间、单位、图层和最近操作。"),
        Tool(isolated,chat,"typc_layers","分页读取当前图纸图层以及冻结、锁定、关闭、可打印状态。"),
        Tool(isolated,chat,"typc_blocks","按有效块名统计当前空间直接插入的图块，动态块归到原定义名。仅统计顶层引用，不等于构件数量。"),
        Tool(isolated,chat,"typc_selection","读取用户在 CAD 中预选对象的类型、图层、句柄和世界坐标范围。"),
        Tool(isolated,chat,"typc_reviews","读取当前空间最近一次梁宽和叠合板校审的证据、坐标及限值。是历史快照，空记录不代表检查合格。"),
        Tool(isolated,chat,"typc_request_tool","请求在 CAD 里打开 TYPC 工具，需用户在 CAD 确认和交互。DHBLK 叠合板检查，LJJSDB 梁宽校审，LJJSJG 梁宽定位，PLDY 批量打印，TZML 目录，YZLT 预制楼梯，TYAIREV 校审记录。请求已提交不代表已执行，禁止自动重复提交。")
    };
    internal static string Text(Map map,string key)=>map.TryGetValue(key,out var value)&&value is string s?s:"";
    internal static Map Object(Map map,string key)=>map.TryGetValue(key,out var obj)?
        obj as Map??throw new ArgumentException(key+" 需要对象"):new Map();
    internal static McpQuery Query(Map args)
    {
        string name=Text(args,"name");
        var fields=Object(args,"arguments");
        foreach(var key in fields.Keys)
            if(!(McpQuery.Lists.Contains(name)&&(key=="limit"||key=="offset")||name==McpQuery.Run&&key=="command"))
                throw new ArgumentException("不接受此参数");
        int Number(string key,int fallback)=>!fields.TryGetValue(key,out var value)?fallback:
            value is int n?n:throw new ArgumentException(key+" 需要整数");
        return new McpQuery(name,Number("offset",0),Number("limit",30),Text(fields,"command"));
    }
}
