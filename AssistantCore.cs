using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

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

// Future adapters receive only explicitly prepared text, never a drawing or history.
internal interface IAssistantProvider
{
    Task<string> AskAsync(ModelProfile profile,string preparedText,CancellationToken cancellation);
}

internal sealed class ModelProfile
{
    internal static readonly string[] Providers={"OpenAI","DeepSeek","通义千问","自定义 / 内网"};
    internal readonly int Index;
    internal string Model,Endpoint;
    internal string Provider=>Providers[Index];
    internal ModelProfile(PlotMemory settings,int index)
    {
        Index=index;Model=settings.Get("model."+index);Endpoint=settings.Get("endpoint."+index);
    }
    internal string Validate()
    {
        if(Model.Length>120||Model.Any(char.IsControl)||Model.StartsWith("sk-",StringComparison.OrdinalIgnoreCase))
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
        settings.Set("model."+Index,Model);settings.Set("endpoint."+Index,Endpoint);
    }
}
