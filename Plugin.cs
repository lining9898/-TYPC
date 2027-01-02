using System.Reflection;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;

[assembly: CommandClass(typeof(CadDrawingNumber.StairCommands))]
[assembly: ExtensionApplication(typeof(CadDrawingNumber.Plugin))]
[assembly: CommandClass(typeof(CadDrawingNumber.Plugin))]
[assembly: CommandClass(typeof(CadDrawingNumber.BatchPlotCommands))]
[assembly: CommandClass(typeof(CadDrawingNumber.DrawingNumberCommands))]
[assembly: CommandClass(typeof(CadDrawingNumber.DrawingNumberPaletteCommands))]
[assembly: CommandClass(typeof(CadDrawingNumber.BatchBlockCommands))]
[assembly: CommandClass(typeof(CadDrawingNumber.BlockLayerRemoval))]
[assembly: CommandClass(typeof(CadDrawingNumber.LinetypeCommands))]
[assembly: CommandClass(typeof(CadDrawingNumber.TextPrefixSuffixCommands))]
[assembly: CommandClass(typeof(CadDrawingNumber.BeamSectionCommands))]

namespace CadDrawingNumber;

public sealed class Plugin : IExtensionApplication
{
    /// <summary>
    /// 当前版本号（主.次.修订），取自程序集版本，与 csproj 的 AssemblyVersion 同步。
    /// </summary>
    public static string VersionString
    {
        get
        {
            System.Version? version = typeof(Plugin).Assembly.GetName().Version;
            if (version is null)
                return "未知";
            return $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    [CommandMethod("XJTC", CommandFlags.Modal)]
    public static void CreateCurrentLayer()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var db = doc.Database;
        var ed = doc.Editor;
        try
        {
            using var form = new UI.NewLayerForm(db);
            if (Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(form) != System.Windows.Forms.DialogResult.OK)
                return;
            using var tr = db.TransactionManager.StartTransaction();
            var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (layers.Has(form.LayerName))
            {
                ed.WriteMessage("\n图层已存在，未更改原图层。");
                return;
            }
            var types = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead);
            layers.UpgradeOpen();
            using var layer = new LayerTableRecord { Name = form.LayerName };
            var id = layers.Add(layer);
            tr.AddNewlyCreatedDBObject(layer, true);
            form.Apply(layer, types);
            if (form.MakeCurrent) db.Clayer = id;
            tr.Commit();
            ed.WriteMessage($"\n已新建图层「{form.LayerName}」。");
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            ed.WriteMessage($"\n新建图层失败：{ex.Message}");
        }
    }

    [CommandMethod("TQ0", CommandFlags.Modal)]
    public static void SwitchToDefaultLayer()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var db = doc.Database;
        var ed = doc.Editor;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var zero = (LayerTableRecord)tr.GetObject(db.LayerZero, OpenMode.ForRead);
            if (zero.IsFrozen || zero.IsOff || zero.IsLocked)
            {
                string state = zero.IsFrozen ? "冻结" : zero.IsOff ? "关闭" : "锁定";
                ed.WriteMessage($"\n0 层已{state}，当前图层保持不变。");
                return;
            }
            if (db.Clayer == zero.ObjectId)
            {
                ed.WriteMessage("\n当前已是默认图层 0。");
                return;
            }
            db.Clayer = zero.ObjectId;
            tr.Commit();
            ed.WriteMessage("\n已切换到默认图层 0。");
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            ed.WriteMessage($"\n无法切换到默认图层 0，原因：{ex.Message}");
        }
    }

    public void Initialize()
    {
        CloudTextEdit.Listen(true);
        Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(
            $"\nTYPC v{VersionString} 已加载。输入 TYPC 打开窗口；THBH 批量图号；" +
            "BBLK 分堆成块；LJJS 梁截面校审；LJKZ 只校审梁宽；WZXX/TAXX 快速线型；TYPCV 查看版本。");
    }

    public void Terminate()
    {
        CloudTextEdit.Listen(false);
        BeamSectionCommands.CloseChat();
        McpCad.Stop();
        DrawingNumberPaletteCommands.DisposePalette();
    }

    /// <summary>
    /// 在命令行输出当前插件版本号。
    /// </summary>
    [CommandMethod("TYPCV", CommandFlags.Modal)]
    public void ShowVersion()
    {
        Editor? editor = Application.DocumentManager.MdiActiveDocument?.Editor;
        if (editor is null)
            return;

        editor.WriteMessage($"\nTYPC 版本：v{VersionString}");
    }
}
