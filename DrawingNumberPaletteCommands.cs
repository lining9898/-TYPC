using System;
using System.Drawing;
using System.IO;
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

    internal static TypcHomePanel? Home => _home?.Visible == true ? _home.HomePanel : null;

    internal static void ShowWidthMenu()
    {
        ShowHome();
        Home?.OpenWidthMenu();
    }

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
    internal TypcHomePanel? HomePanel { get; }
    private readonly string _settings;
    private bool _manualSize;

    internal FloatingToolWindow(bool home, Rectangle area, string? settingsFolder = null)
    {
        _settings = Path.Combine(settingsFolder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TYPC"),
            home ? "toolbox.bounds" : "toolbar.bounds");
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
            Padding = new Padding(5);
            BackColor = TypcBlue.Tint;
            MinimumSize = new Size(408, 300);
            EnableResize();
            var panel = HomePanel = new TypcHomePanel();
            panel.Header.Controls.Add(close);
            EnableDrag(panel.Header);
            ClientSize = new Size(430, panel.ContentHeight + Padding.Vertical);
            Controls.Add(panel);
            panel.ContentHeightChanged += (_,__) => {
                if (_manualSize) return;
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
        RestoreBoundsFromFile(home);
    }

    private void RestoreBoundsFromFile(bool home)
    {
        try
        {
            if (!File.Exists(_settings)) return;
            var parts = File.ReadAllText(_settings).Split(',');
            if (parts.Length != 5 || !int.TryParse(parts[0], out int x) ||
                !int.TryParse(parts[1], out int y) || !int.TryParse(parts[2], out int w) ||
                !int.TryParse(parts[3], out int h)) return;
            var screen = Screen.FromPoint(new Point(x,y)).WorkingArea;
            if (!screen.Contains(x,y)) return;
            _manualSize = home && parts[4] == "1";
            if (_manualSize)
                Size = new Size(Math.Min(screen.Width, Math.Max(MinimumSize.Width,w)),
                                Math.Min(screen.Height, Math.Max(MinimumSize.Height,h)));
            Location = new Point(Math.Min(x,screen.Right-Width), Math.Min(y,screen.Bottom-Height));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void SavePlacement()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settings)!);
            File.WriteAllText(_settings, $"{Left},{Top},{Width},{Height},{(_manualSize ? 1 : 0)}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Keep the title and card controls outside the five-pixel resize margin.
    private void EnableResize()
    {
        int dx = 0, dy = 0;
        Point start = Point.Empty;
        Rectangle initial = Rectangle.Empty;
        void HitTest(Point p)
        {
            dx = p.X < 12 ? -1 : p.X >= Width-12 ? 1 : 0;
            dy = p.Y < 12 ? -1 : p.Y >= Height-12 ? 1 : 0;
        }
        MouseDown += (_,e) => {
            if (e.Button != MouseButtons.Left) return;
            HitTest(e.Location);
            start = PointToScreen(e.Location);
            initial = Bounds;
            Capture = true;
        };
        MouseMove += (_,e) => {
            if (!Capture || e.Button != MouseButtons.Left)
            {
                HitTest(e.Location);
                Cursor = dx == 0 ? Cursors.SizeNS : dy == 0 ? Cursors.SizeWE :
                    dx == dy ? Cursors.SizeNWSE : Cursors.SizeNESW;
                return;
            }
            Point now = PointToScreen(e.Location);
            var area = Screen.FromRectangle(initial).WorkingArea;
            int x = Math.Max(area.Left,Math.Min(area.Right,now.X)) - start.X;
            int y = Math.Max(area.Top,Math.Min(area.Bottom,now.Y)) - start.Y;
            int w = Math.Max(MinimumSize.Width, initial.Width + dx*x);
            int h = Math.Max(MinimumSize.Height, initial.Height + dy*y);
            _manualSize = true;
            Bounds = new Rectangle(dx < 0 ? initial.Right-w : initial.Left,
                                   dy < 0 ? initial.Bottom-h : initial.Top,w,h);
        };
        MouseUp += (_,__) => { Capture = false; SavePlacement(); };
        MouseLeave += (_,__) => { if (!Capture) Cursor = Cursors.Default; };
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
        grip.MouseUp += (_,__) => { grip.Capture = false; SavePlacement(); };
    }

    private static int Snap(int value, int min, int max) =>
        value <= min + 12 ? min : value >= max - 12 ? max : value;
}
