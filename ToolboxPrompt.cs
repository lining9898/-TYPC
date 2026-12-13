using System;
using System.Linq;
using Autodesk.AutoCAD.EditorInput;
using CadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace CadDrawingNumber;

// The same prompt owns both input paths. Keep CAD responsible for defaults,
// validation, drawing picks and cancellation.
internal static class ToolboxPrompt
{
    internal static PromptResult Keywords(Editor editor,PromptKeywordOptions options) =>
        Ask(editor,options,()=>editor.GetKeywords(options));

    internal static PromptEntityResult Entity(Editor editor,PromptEntityOptions options) =>
        Ask(editor,options,()=>editor.GetEntity(options));

    // Keep a single set of option buttons alive throughout multi-layer picking.
    internal sealed class LayerSession:IDisposable
    {
        readonly Editor editor;
        readonly UI.TypcHomePanel? panel;
        bool waiting;
        internal LayerSession(Editor editor,string description)
        {
            this.editor=editor;
            var home=DrawingNumberPaletteCommands.Home;
            if(home!=null&&home.ShowOptions("点选"+description.Split('（')[0],new[]{"图层列表(L)"},_=>Submit()))
                panel=home;
        }
        bool Submit()
        {
            if(!waiting||editor.Document!=CadApp.DocumentManager.MdiActiveDocument)return false;
            try
            {
                CadApp.MainWindow.Focus();
                editor.Document.SendStringToExecute("L\n",false,false,true);
                return true;
            }
            catch(Autodesk.AutoCAD.Runtime.Exception){return false;}
        }
        internal PromptNestedEntityResult Pick(PromptNestedEntityOptions options,int count)
        {
            panel?.UpdateLayerPick(count);
            waiting=true;
            try{return editor.GetNestedEntity(options);}
            finally{waiting=false;}
        }
        public void Dispose()=>panel?.EndOptions();
    }

    private static T Ask<T>(Editor editor,PromptOptions options,Func<T> read)
    {
        var panel=DrawingNumberPaletteCommands.Home;
        if(panel==null || options.Keywords.Count==0)return read();
        var doc=editor.Document;
        var keys=options.Keywords.Cast<Keyword>().Where(k=>k.Visible && k.Enabled).ToArray();
        if(keys.Length==0)return read();
        var labels=keys.Select(k=>k.DisplayName).ToArray();
        string step=options.Message.Trim().Split('[')[0].TrimEnd(' ',':','：');
        bool active=true;
        bool shown=panel.ShowOptions(step,labels,index=>{
            if(!active || doc!=CadApp.DocumentManager.MdiActiveDocument)return false;
            var key=keys[index].LocalName;
            // Dynamic attribute tags must never inject extra command tokens.
            if(string.IsNullOrEmpty(key) || key.Any(c=>char.IsWhiteSpace(c)||char.IsControl(c)))return false;
            try
            {
                CadApp.MainWindow.Focus();
                doc.SendStringToExecute(key+"\n",false,false,true);
                return true;
            }
            catch(Autodesk.AutoCAD.Runtime.Exception)
            {
                editor.WriteMessage("\n无法发送选项，请在命令行输入。");
                return false;
            }
        });
        try {return read();}
        finally
        {
            active=false;
            if(shown)panel.EndOptions();
        }
    }
}
