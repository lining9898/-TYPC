using System;
using System.Drawing;
using System.Windows.Forms;
using Autodesk.AutoCAD.Runtime;
using CadDrawingNumber.UI;
using CadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace CadDrawingNumber;

public sealed class DrawingNumberPaletteCommands
{
    private static FloatingToolWindow? _bar, _home;

    [CommandMethod("TYPC", CommandFlags.Modal)]
    [CommandMethod("TYY", CommandFlags.Modal)]
    [CommandMethod("THUI", CommandFlags.Modal)]
    public void ShowPalette()
    {
        Show(ref _bar, false);
        ShowHome();
    }

    [CommandMethod("TYPCHOME", CommandFlags.Modal)]
    public void OpenHome() => ShowHome();

    internal static void ShowHome() => Show(ref _home, true);

    private static void Show(ref FloatingToolWindow? window, bool home)
    {
        if (window != null && !window.IsDisposed)
        {
            window.Activate();
            return;
        }
        var owner = CadApp.MainWindow.Handle;
        window = new FloatingToolWindow(home, Screen.FromHandle(owner).WorkingArea);
        CadApp.ShowModelessDialog(owner, window, false);
    }

    internal static void DisposePalette()
    {
        _bar?.Dispose();
        _home?.Dispose();
        _bar = _home = null;
    }
}

internal sealed class FloatingToolWindow : Form
{
    internal FloatingToolWindow(bool home, Rectangle area)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Text = ModernToolPanel.TitleText;
        BackColor = TypcBlue.Border;
        Padding = new Padding(1);
        var close = new Button {
            Text = "×", AccessibleName = "关闭", Width = 32, Dock = DockStyle.Right,
            FlatStyle = FlatStyle.Flat, ForeColor = TypcBlue.Ink, TabStop = false,
            Font = new Font("Segoe UI", 13), BackColor = home ? TypcBlue.Tint : Color.White
        };
        close.FlatAppearance.BorderSize = 0;
        close.FlatAppearance.MouseOverBackColor = Color.FromArgb(255,226,226);
        close.Click += (_,__) => Close();
        if (home)
        {
            var panel = new TypcHomePanel();
            panel.Header.Controls.Add(close);
            EnableDrag(panel.Header);
            ClientSize = new Size(408, panel.ContentHeight + Padding.Vertical);
            Controls.Add(panel);
            panel.ContentHeightChanged += (_,__) => {
                var screen = Screen.FromControl(this).WorkingArea;
                bool bottom = Bottom == screen.Bottom;
                Height = Math.Min(screen.Height, panel.ContentHeight + Padding.Vertical);
                Top = bottom ? screen.Bottom - Height : Math.Min(Top, screen.Bottom - Height);
            };
            Location = new Point(area.Right - Width - 16, area.Top + Math.Max(0,(area.Height - Height)/2));
        }
        else
        {
            var panel = new ModernToolPanel();
            EnableDrag(panel.Brand);
            ClientSize = new Size(panel.RailWidth + close.Width + Padding.Horizontal, 39 + Padding.Vertical);
            Controls.Add(panel);
            Controls.Add(close);
            Location = new Point(area.Left + (area.Width - Width)/2, area.Top + 12);
        }
    }

    private void EnableDrag(Control grip)
    {
        grip.Cursor = Cursors.SizeAll;
        Point offset = Point.Empty;
        grip.MouseDown += (_,e) => {
            if (e.Button != MouseButtons.Left) return;
            offset = PointToClient(Cursor.Position);
            grip.Capture = true;
        };
        grip.MouseMove += (_,e) => {
            if (!grip.Capture || e.Button != MouseButtons.Left) return;
            Point mouse = Cursor.Position;
            var area = Screen.FromPoint(mouse).WorkingArea;
            Location = new Point(Snap(mouse.X - offset.X, area.Left, area.Right - Width),
                                 Snap(mouse.Y - offset.Y, area.Top, area.Bottom - Height));
        };
        grip.MouseUp += (_,__) => grip.Capture = false;
    }

    private static int Snap(int value, int min, int max) =>
        value <= min + 12 ? min : value >= max - 12 ? max : value;
}
