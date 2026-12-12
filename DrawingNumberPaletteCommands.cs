using System;
using System.Drawing;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using CadDrawingNumber.UI;

namespace CadDrawingNumber;

public sealed class DrawingNumberPaletteCommands
{
    private static readonly Guid PaletteId =
        new("E93A82E0-11B7-43D7-A79A-C57A4A96C260");

    private static PaletteSet? _palette, _home;
    private static readonly Guid HomeId=new("8B3D3553-25BC-421B-B2A4-F13EEC690580");

    [CommandMethod("TYPC", CommandFlags.Modal)]
    [CommandMethod("TYY", CommandFlags.Modal)]
    [CommandMethod("THUI", CommandFlags.Modal)]
    public void ShowPalette()
    {
        if (_palette is null)
        {
            _palette = new PaletteSet(ModernToolPanel.TitleText, PaletteId)
            {
                Style = PaletteSetStyles.ShowAutoHideButton |
                    PaletteSetStyles.ShowCloseButton |
                    PaletteSetStyles.Snappable,
                DockEnabled = DockSides.Top | DockSides.Bottom,
                MinimumSize = new Size(440, 43),
                Size = new Size(750, 46),
                KeepFocus = false
            };
            _palette.Add("工具", new ModernToolPanel());
            _palette.Dock = DockSides.Top;
        }

        _palette.Visible = true;
        ShowHome();
    }

    [CommandMethod("TYPCHOME", CommandFlags.Modal)]
    public void OpenHome() => ShowHome();

    internal static void ShowHome()
    {
        if(_home==null)
        {
            _home=new PaletteSet("TYPC 工具箱",HomeId)
            {
                Style=PaletteSetStyles.ShowAutoHideButton|PaletteSetStyles.ShowCloseButton|PaletteSetStyles.Snappable,
                DockEnabled=DockSides.Left|DockSides.Right,
                MinimumSize=new Size(395,350),Size=new Size(425,434),KeepFocus=false
            };
            _home.Add("常用与分类",new TypcHomePanel());
            _home.Dock=DockSides.Right;
        }
        _home.Visible=true;
    }

    internal static void DisposePalette()
    {
        _palette?.Dispose();
        _palette = null;
        _home?.Dispose();
        _home=null;
    }
}
