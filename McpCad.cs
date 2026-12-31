using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using CadDrawingNumber.UI;
using App=Autodesk.AutoCAD.ApplicationServices.Application;
using Forms=System.Windows.Forms;

namespace CadDrawingNumber;

public sealed partial class BeamSectionCommands
{
    [CommandMethod("TYMCP",CommandFlags.Modal)]
    public void ConnectCodex()=>McpCad.Toggle();

    [CommandMethod("TYMCPASK",CommandFlags.Modal|CommandFlags.NoHistory)]
    public void ApproveCodex()=>McpCad.Confirm();

    internal static ReviewBatch[] McpReviews(Database db)=>History(db).Read();
}

// Session and DWG objects stay on the CAD thread. The pipe worker hands it one
// bounded request at a time and receives only serialized values.
internal sealed class McpCad
{
    static McpCad? current;
    readonly Document doc;
    readonly McpListener? listener;
    readonly Forms.Timer? poll;
    readonly object gate=new object();
    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=950000};
    McpQuery? pending;
    TaskCompletionSource<string>? reply;
    bool stopped,processing;
    string? approval;
    DateTime expires;
    string last="尚无操作";
    string FileName=>Path.GetFileName(doc.Name);

    McpCad(Document document,bool external=true)
    {
        doc=document;
        if(!external)return;
        poll=new Forms.Timer{Interval=150};
        listener=new McpListener(Dispatch);
        // An idle drawing may receive no mouse or keyboard input for minutes.
        // Poll via the CAD UI message loop, never from the pipe worker.
        poll.Tick+=OnIdle;
        poll.Start();
        App.DocumentManager.DocumentToBeDestroyed+=Closing;
    }

    static bool Ask(string text)=>Forms.MessageBox.Show(new WindowOwner(),text,"TYPC · 本机 MCP",
        Forms.MessageBoxButtons.YesNo,Forms.MessageBoxIcon.Question,Forms.MessageBoxDefaultButton.Button2)==Forms.DialogResult.Yes;
    sealed class WindowOwner:Forms.IWin32Window {public IntPtr Handle=>App.MainWindow.Handle;}
    internal static string ConnectionStatus(Document doc)=>current==null?"本机 MCP 未连接":
        current.doc==doc?"MCP 已授权  ·  "+current.FileName:"MCP 已授权其他图纸";
    internal static void Toggle()
    {
        var doc=App.DocumentManager.MdiActiveDocument;
        if(doc==null)return;
        if(current!=null){
            if(!Ask($"已授权 {current.FileName}。\n断开该图纸的本机 MCP 连接？"))return;
            Stop();
            doc.Editor.WriteMessage("\nTYPC MCP 已断开。");
            return;
        }
        if(!Ask($"允许当前 Windows 用户的本机 MCP 客户端访问 {Path.GetFileName(doc.Name)}？\n\n"+
            "可读取文件名、图层、图块统计、预选对象范围和校审记录。返回的数据可能随对话发给模型服务。\n"+
            "启动 TYPC 工具还需逐次确认。再次输入 TYMCP 或关闭图纸可断开。"))return;
        try{
            current=new McpCad(doc);
            doc.Editor.WriteMessage("\nTYPC MCP 已开启，请在 WorkBuddy 或 Codex 中查询连接状态。再次输入 TYMCP 断开。");
        }
        catch(System.Exception ex){doc.Editor.WriteMessage("\n无法开启 MCP，请检查其他 CAD 实例是否已连接。"+ex.Message);}
    }
    void Closing(object sender,DocumentCollectionEventArgs e){if(e.Document==doc)Stop();}
    internal static void Stop()
    {
        var session=current;
        if(session==null)return;
        current=null;
        session.poll?.Stop();
        session.poll?.Dispose();
        App.DocumentManager.DocumentToBeDestroyed-=session.Closing;
        lock(session.gate){
            session.stopped=true;
            session.reply?.TrySetResult("!连接已关闭");
            session.pending=null;
        }
        session.approval=null;
        session.listener?.Dispose();
    }

    string Dispatch(McpQuery query)
    {
        var request=new TaskCompletionSource<string>();
        lock(gate){
            if(stopped)return "!连接已关闭";
            if(processing||pending!=null)return "!"+McpWire.Busy;
            pending=query;reply=request;
        }
        if(request.Task.Wait(7000))return request.Task.Result;
        lock(gate){
            if(reply==request){pending=null;reply=null;}
        }
        return "!"+McpWire.Busy;
    }

    void OnIdle(object sender,EventArgs e)
    {
        McpQuery query;
        TaskCompletionSource<string> result;
        lock(gate){
            if(stopped||processing||pending==null||reply==null)return;
            processing=true;
            query=pending;result=reply;pending=null;
        }
        try{
            if(App.DocumentManager.MdiActiveDocument!=doc)
                result.TrySetResult("!当前不是已授权的图纸，请切回原图纸。");
            else if(!doc.Editor.IsQuiescent||!string.IsNullOrEmpty(doc.CommandInProgress))
                result.TrySetResult("!"+McpWire.Busy);
            else{
                if(approval!=null&&expires<DateTime.UtcNow){approval=null;last="请求已过期";}
                string payload=json.Serialize(Execute(query));
                if(System.Text.Encoding.UTF8.GetByteCount(payload)>1000000)
                    result.TrySetResult("!返回内容过长，请减少 limit");
                else result.TrySetResult(payload);
            }
        }
        catch(System.Exception ex){result.TrySetResult("!TYPC 读取失败，请检查 CAD 当前状态。"+ex.Message);}
        finally{lock(gate){processing=false;reply=null;}}
    }

    object Execute(McpQuery q)
    {
        if(q.Name==McpQuery.Run){
            if(approval!=null)throw new InvalidOperationException("已有待确认请求");
            approval=q.Command;expires=DateTime.UtcNow.AddSeconds(90);
            try{doc.SendStringToExecute(listener==null?"TYAIASK ":"TYMCPASK ",false,false,false);}
            catch{approval=null;throw;}
            last=q.Command+" 待 CAD 用户确认";
            return new{drawing=FileName,state="awaiting_user",message=last};
        }
        var db=doc.Database;
        using var tr=db.TransactionManager.StartOpenCloseTransaction();
        var space=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForRead);
        string spaceName=((Layout)tr.GetObject(space.LayoutId,OpenMode.ForRead)).LayoutName;
        object Page<T>(IEnumerable<T> data,object? summary=null){
            var rows=data.ToArray();
            var items=rows.Skip(q.Offset).Take(q.Limit).ToArray();
            int end=q.Offset+items.Length;
            return new{drawing=FileName,space=spaceName,summary,total=rows.Length,offset=q.Offset,
                nextOffset=end<rows.Length?(int?)end:null,items};
        }
        switch(q.Name){
            case McpQuery.Status:
                return new{connected=true,version=Plugin.VersionString,drawing=FileName,space=spaceName,
                    unit=db.Insunits.ToString(),layer=((LayerTableRecord)tr.GetObject(db.Clayer,OpenMode.ForRead)).Name,last};
            case "typc_layers":
                var layers=(LayerTable)tr.GetObject(db.LayerTableId,OpenMode.ForRead);
                return Page(layers.Cast<ObjectId>().Select(id=>{
                    var r=(LayerTableRecord)tr.GetObject(id,OpenMode.ForRead);
                    return new{name=r.Name,off=r.IsOff,frozen=r.IsFrozen,locked=r.IsLocked,plottable=r.IsPlottable};
                }).OrderBy(r=>r.name,StringComparer.OrdinalIgnoreCase));
            case "typc_blocks":
                var counts=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
                var names=new Dictionary<ObjectId,string>();
                foreach(ObjectId id in space){
                    if(id.ObjectClass.DxfName!="INSERT"||!(tr.GetObject(id,OpenMode.ForRead) is BlockReference block))continue;
                    ObjectId def=block.IsDynamicBlock?block.DynamicBlockTableRecord:block.BlockTableRecord;
                    if(!names.TryGetValue(def,out var name))
                        names[def]=name=((BlockTableRecord)tr.GetObject(def,OpenMode.ForRead)).Name;
                    counts.TryGetValue(name,out int n);
                    counts[name]=n+1;
                }
                return Page(counts.OrderByDescending(b=>b.Value).ThenBy(b=>b.Key,StringComparer.OrdinalIgnoreCase)
                    .Select(b=>new{name=b.Key,count=b.Value}),new{references=counts.Values.Sum(),scope="当前空间顶层 INSERT 引用数，含外参，不展开嵌套或阵列"});
            case "typc_selection":
                var pick=doc.Editor.SelectImplied();
                var ids=pick.Status==PromptStatus.OK?pick.Value.GetObjectIds():Array.Empty<ObjectId>();
                var selected=ids.Skip(q.Offset).Take(q.Limit).Select(id=>{
                    var entity=(Entity)tr.GetObject(id,OpenMode.ForRead);
                    double[]? bounds=null;
                    try{
                        var box=entity.GeometricExtents;
                        var a=box.MinPoint;var b=box.MaxPoint;
                        bounds=new[]{a.X,a.Y,a.Z,b.X,b.Y,b.Z};
                    }catch(Autodesk.AutoCAD.Runtime.Exception){}
                    return new{handle=id.Handle.ToString(),layer=entity.Layer,type=id.ObjectClass.DxfName,bounds};
                }).ToArray();
                int next=q.Offset+selected.Length;
                return new{drawing=FileName,space=spaceName,total=ids.Length,offset=q.Offset,
                    nextOffset=next<ids.Length?(int?)next:null,items=selected};
            case "typc_reviews":
                var batches=BeamSectionCommands.McpReviews(db);
                return Page(batches.SelectMany(b=>b.Items.Select(i=>new{module=b.Module,component=i.Component,
                    status=i.Status,basis=i.Basis,x=i.X,y=i.Y,measuredMm=i.Measured,referenceMm=i.Reference,
                    referenceKind=i.ReferenceKind,toleranceMm=i.Tolerance,layer=i.Source?.Layer,handlePath=i.Source?.HandlePath})),
                    batches.Select(b=>new{module=b.Module,time=b.Time.ToString("o"),note=b.Summary,count=b.Items.Length}));
            default:throw new ArgumentException("未知工具");
        }
    }

    // A chat grant never creates a pipe or enables external clients.
    static McpCad? chat;
    internal static void SetChatDocument(Document? doc)=>chat=doc==null?null:new McpCad(doc,false);

    internal static string ChatCall(Document expected,McpQuery query)
    {
        var s=chat;
        if(s==null||s.doc!=expected||App.DocumentManager.MdiActiveDocument!=expected)
            throw new InvalidOperationException("请在 AI 对话窗口授权当前图纸。");
        if(!expected.Editor.IsQuiescent||!string.IsNullOrEmpty(expected.CommandInProgress))
            throw new InvalidOperationException(McpWire.Busy);
        if(s.approval!=null&&DateTime.UtcNow>s.expires)s.approval=null;
        var text=s.json.Serialize(s.Execute(query));
        if(text.Length>48000)throw new InvalidOperationException("返回内容过长，请减少 limit。");
        return text;
    }

    internal static void Confirm(bool embedded=false)
    {
        var s=embedded?chat:current;
        if(s==null||s.approval==null)return;
        string command=s.approval;
        s.approval=null;
        if(App.DocumentManager.MdiActiveDocument!=s.doc||DateTime.UtcNow>s.expires){s.last="请求已失效";return;}
        var tool=TypcToolCatalog.All.Single(t=>t.Code==command);
        string source=embedded?"AI 对话":"本机 MCP";
        if(!Ask($"{source}请求打开「{tool.Label}」({tool.Code})。\n图纸 {s.FileName}\n\n{tool.Hint}\n确认后请在 CAD 中继续操作。")){
            s.last=command+" 已拒绝";return;
        }
        if(s!=(embedded?chat:current)||App.DocumentManager.MdiActiveDocument!=s.doc||DateTime.UtcNow>s.expires){
            s.last="请求已失效";s.doc.Editor.WriteMessage("\n请求已失效，未启动工具。");return;
        }
        s.doc.SendStringToExecute(tool.Code+" ",false,false,false);
        s.last=command+" 已确认并发送，完成状态以 CAD 为准";
    }
}
