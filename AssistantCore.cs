using System;
using System.Collections.Generic;
using System.Linq;

namespace CadDrawingNumber;

// Plain values only. Never retain a live AutoCAD transaction or DBObject.
internal sealed class DrawingSource
{
    internal readonly string EntityType, Layer, HandlePath;
    internal DrawingSource(string type,string layer,string path)
    {EntityType=type;Layer=layer;HandlePath=path;}
}

internal sealed class ReviewEvidence
{
    internal readonly DrawingSource? Source;
    internal readonly string Component,Status,Basis;
    internal readonly double X,Y;
    internal readonly double? Measured,Reference,Tolerance;
    internal readonly string ReferenceKind;
    internal ReviewEvidence(DrawingSource? source,string component,string status,string basis,
        double x,double y,double? measured,string referenceKind,double? reference,double? tolerance=null)
    {
        Source=source;Component=component;Status=status;Basis=basis;
        X=x;Y=y;Measured=measured;ReferenceKind=referenceKind;Reference=reference;Tolerance=tolerance;
    }
    internal string Description()
    {
        var parts=new List<string>{Basis};
        if(Measured.HasValue)parts.Add($"量取 {Measured:0.######} mm");
        if(Reference.HasValue)parts.Add($"{ReferenceKind} {Reference:0.######} mm");
        if(Tolerance.HasValue)parts.Add($"允许差 {Tolerance:0.######} mm");
        parts.Add($"坐标 ({X:0.###}, {Y:0.###})");
        if(Source!=null)parts.Add($"{Source.Layer}  ·  {Source.EntityType}  ·  句柄 {Source.HandlePath}");
        return string.Join("    ",parts);
    }
}

internal sealed class ReviewBatch
{
    internal readonly string Module,Summary;
    internal readonly DateTime Time=DateTime.Now;
    internal readonly ReviewEvidence[] Items;
    internal ReviewBatch(string module,string summary,IEnumerable<ReviewEvidence> items)
    {Module=module;Summary=summary;Items=items.ToArray();}
    public override string ToString()=>$"{Module}    {Time:MM-dd HH:mm:ss}    {Items.Length} 条记录";
}

internal sealed class ReviewHistory
{
    readonly Dictionary<string,ReviewBatch> latest=new Dictionary<string,ReviewBatch>();
    internal void Store(ReviewBatch batch)=>latest[batch.Module]=batch;
    internal ReviewBatch[] Read()=>latest.Values.OrderByDescending(b=>b.Time).ToArray();
}

internal sealed class ModelProfile
{
    // Persist the original settings slot, independent of the visible list order.
    static readonly (int Slot,string Name,string Url,string Model)[] Catalog={
        (1,"DeepSeek","https://api.deepseek.com/v1","deepseek-v4-flash"),
        (2,"通义千问","https://dashscope.aliyuncs.com/compatible-mode/v1","qwen-plus"),
        (4,"豆包 · 火山方舟","https://ark.cn-beijing.volces.com/api/v3",""),
        (5,"Kimi · 月之暗面","https://api.moonshot.cn/v1","kimi-k2.5"),
        (6,"智谱 GLM","https://open.bigmodel.cn/api/paas/v4","glm-4-flash"),
        (7,"腾讯混元","https://api.hunyuan.cloud.tencent.com/v1","hunyuan-lite"),
        (0,"OpenAI","https://api.openai.com/v1","gpt-4.1-mini"),
        (20,"Claude","https://api.anthropic.com/v1","claude-sonnet-5-6"),
        (21,"Gemini","https://generativelanguage.googleapis.com/v1beta/openai","gemini-3.5-flash"),
        (22,"Grok","https://api.x.ai/v1","grok-4.6"),
    };
    internal int Slot=>Catalog[Index].Slot;
    internal static string ChatSite(int index)=>Catalog[index].Slot switch{
        1=>"https://chat.deepseek.com/",
        2=>"https://www.qianwen.com/",
        4=>"https://www.doubao.com/chat/",
        5=>"https://www.kimi.com/",
        6=>"https://chatglm.cn/",
        7=>"https://yuanbao.tencent.com/",
        0=>"https://chatgpt.com/",
        20=>"https://claude.ai/",
        21=>"https://gemini.google.com/app",
        22=>"https://grok.com/",
        _=>throw new ArgumentOutOfRangeException(nameof(index))
    };
    // Login destinations never come from user-editable API endpoints.
    internal static string Portal(int index)=>Catalog[index].Slot switch{
        1=>"https://platform.deepseek.com/api_keys",
        2=>"https://bailian.console.aliyun.com/?tab=model#/api-key",
        4=>"https://console.volcengine.com/ark/region:cn-beijing/apiKey",
        5=>"https://platform.kimi.com/console/projects/api-keys",
        6=>"https://open.bigmodel.cn/usercenter/proj-mgmt/apikeys",
        7=>"https://console.cloud.tencent.com/hunyuan/start",
        0=>"https://platform.openai.com/api-keys",
        20=>"https://platform.claude.com/settings/keys",
        21=>"https://aistudio.google.com/apikey",
        22=>"https://console.x.ai/",
        _=>throw new ArgumentOutOfRangeException(nameof(index))
    };
    internal static int Selected(PlotMemory settings)
    {
        int slot=settings.Num("selected",1,0,int.MaxValue);
        return Math.Max(0,Array.FindIndex(Catalog,c=>c.Slot==slot));
    }
    internal static readonly string[] Providers=Catalog.Select(c=>c.Name).ToArray();
    internal string DefaultModel=>Catalog[Index].Model;
    internal string DefaultUrl=>Catalog[Index].Url;
    internal void ApplyDefaults()
    {
        if(Model=="")Model=DefaultModel;
        if(Endpoint=="")Endpoint=DefaultUrl;
    }
    internal readonly int Index;
    internal string Model,Endpoint;
    internal string Provider=>Providers[Index];
    internal ModelProfile(PlotMemory settings,int index)
    {
        Index=index;Model=settings.Get("model."+Slot);Endpoint=settings.Get("endpoint."+Slot);
    }
    internal string Validate()
    {
        if(Model.Length>120||Model.Any(char.IsControl)||
            new[]{"sk-","AIza","gsk_","pplx-","xai-"}.Any(prefix=>Model.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)))
            return "请填写模型名称，请勿输入密钥。";
        if(Endpoint.Length>0&&(!Uri.TryCreate(Endpoint,UriKind.Absolute,out var uri)||
            (uri.Scheme!="https"&&!(uri.Scheme=="http"&&uri.IsLoopback))||
            uri.UserInfo.Length!=0||uri.Query.Length!=0||uri.Fragment.Length!=0||
            Endpoint.Any(char.IsWhiteSpace)))
            return "请使用 HTTPS 基础地址或本机 HTTP 地址，不含账号、参数或片段。";
        return "";
    }
    internal void Store(PlotMemory settings)
    {
        if(Validate().Length>0)throw new ArgumentException(Validate());
        settings.Set("model."+Slot,Model);settings.Set("endpoint."+Slot,Endpoint);
    }
}
