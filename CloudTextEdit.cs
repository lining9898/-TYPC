using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using App=Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace CadDrawingNumber;

// Observe only native text editing commands. TYPZ updates its own frame in the edit transaction.
internal static class CloudTextEdit
{
    static readonly Dictionary<Database,HashSet<ObjectId>> changes=new Dictionary<Database,HashSet<ObjectId>>();
    internal static void Listen(bool enable)
    {
        var docs=App.DocumentManager;
        if(enable){
            docs.DocumentCreated+=Created;
            docs.DocumentToBeDestroyed+=Removing;
        }else{
            docs.DocumentCreated-=Created;
            docs.DocumentToBeDestroyed-=Removing;
        }
        foreach(Document doc in docs)Watch(doc,enable);
    }
    static void Created(object sender,DocumentCollectionEventArgs e)=>Watch(e.Document,true);
    static void Removing(object sender,DocumentCollectionEventArgs e)=>Watch(e.Document,false);
    static void Watch(Document doc,bool enable)
    {
        if(enable){
            doc.CommandWillStart+=Start;
            doc.CommandEnded+=Finish;
            doc.CommandCancelled+=Cancel;
            doc.CommandFailed+=Cancel;
        }else{
            doc.CommandWillStart-=Start;
            doc.CommandEnded-=Finish;
            doc.CommandCancelled-=Cancel;
            doc.CommandFailed-=Cancel;
            Stop(doc.Database);
        }
    }
    static bool Editing(CommandEventArgs e)=>e.GlobalCommandName is "MTEDIT" or "DDEDIT" or "TEXTEDIT" or "MTEXTEDIT";
    static void Start(object sender,CommandEventArgs e)
    {
        if(!Editing(e))return;
        Begin(((Document)sender).Database);
    }
    static void Begin(Database db)
    {
        if(changes.ContainsKey(db))return;
        changes[db]=new HashSet<ObjectId>();
        db.ObjectModified+=Modified;
    }
    static void Modified(object sender,ObjectEventArgs e)
    {
        if(e.DBObject is MText text&&text.Database is Database db&&changes.TryGetValue(db,out var ids))ids.Add(text.ObjectId);
    }
    static void Stop(Database db)
    {
        if(db!=null&&changes.Remove(db))db.ObjectModified-=Modified;
    }
    static void Cancel(object sender,CommandEventArgs e)
    {
        if(Editing(e))Stop(((Document)sender).Database);
    }
    static void Finish(object sender,CommandEventArgs e)
    {
        if(!Editing(e))return;
        End((Document)sender);
    }
    static void End(Document doc)
    {
        var db=doc.Database;
        if(!changes.TryGetValue(db,out var ids))return;
        Stop(db);
        if(ids.Count==0)return;
        try{
            using var tr=db.TransactionManager.StartTransaction();
            foreach(var id in ids)
                if(id.IsValid&&!id.IsErased&&tr.GetObject(id,OpenMode.ForRead) is MText note)
                    CloudReview.RefreshFrame(tr,note);
            tr.Commit();
        }catch(Exception ex){
            doc.Editor.WriteMessage("\n批注圆角框未同步，请使用 TYPZ 的编辑功能刷新。"+ex.Message);
        }
    }
}
