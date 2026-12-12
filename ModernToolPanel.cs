using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using AcApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace CadDrawingNumber.UI;

public sealed class ModernToolPanel : UserControl
{
    public static readonly string TitleText="TYPC 工具箱 v"+CadDrawingNumber.Plugin.VersionString;
    private static readonly Color Rail=Color.White, RailHover=TypcBlue.Active;
    private static readonly Color White=Color.White, Soft=TypcBlue.Tint;
    private static readonly Color Ink=TypcBlue.Ink, Dim=TypcBlue.Muted;
    private static readonly Color Active=TypcBlue.Active, Line=TypcBlue.Border;
    private static readonly string PrefPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TYPC","favorite-commands.txt");
    private static readonly HashSet<string> _favorites=LoadFavorites();
    private readonly ToolTip _tip=new ToolTip{InitialDelay=300,AutoPopDelay=5000};
    private readonly WindowsFormsSynchronizationContext _dispatcher = new WindowsFormsSynchronizationContext();
    private ToolStripDropDown? _popup;
    private Button? _activeRail;

    internal Label Brand { get; }
    internal int RailWidth { get; }

    public ModernToolPanel()
    {
        BackColor=Rail; Dock=DockStyle.Fill;
        Font=new Font("Microsoft YaHei UI",9f);
        MinimumSize=new Size(330,39);
        var rail=new FlowLayoutPanel{Dock=DockStyle.Fill,BackColor=Rail,Padding=new Padding(8,3,5,1),
            WrapContents=false,AutoScroll=true};
        var brand=Brand=new Label{Text="TYPC",TextAlign=ContentAlignment.MiddleCenter,Width=58,Height=31,
            ForeColor=TypcBlue.Ink,Font=new Font(Font.FontFamily,11,FontStyle.Bold),Margin=new Padding(0,0,5,0)};
        rail.Controls.Add(brand);_tip.SetToolTip(brand,TitleText);
        foreach(var area in TypcToolCatalog.Areas())
        {
            var nav=RailButton(area,77);
            nav.Click+=(_,__)=>OpenSection(nav,area);
            rail.Controls.Add(nav);
        }
        var beam=RailButton("梁宽校审",83);
        beam.BackColor=TypcBlue.Active;
        beam.Click+=(_,__)=>Run(TypcToolCatalog.All.First(x=>x.Code=="LJJSDB"));
        rail.Controls.Add(beam);
        var search=RailButton("搜索",52); search.Click+=(_,__)=>OpenSearch(search);
        var favorites=RailButton("常用",52); favorites.Click+=(_,__)=>{Dismiss();DrawingNumberPaletteCommands.ShowHome();};
        rail.Controls.Add(search);rail.Controls.Add(favorites);
        RailWidth=rail.Padding.Horizontal+rail.Controls.Cast<Control>().Sum(c=>c.Width+c.Margin.Horizontal);
        Controls.Add(rail);
    }

    private Button RailButton(string text,int width)
    {
        var b=ButtonOf(text, Rail, TypcBlue.Ink, RailHover);
        b.Size=new Size(width,31);b.Margin=new Padding(0,0,2,0);
        return b;
    }

    private static Button ButtonOf(string text,Color bg,Color fg,Color hover, ContentAlignment align=ContentAlignment.MiddleCenter)
    {
        var b=new Button{Text=text,TextAlign=align,BackColor=bg,ForeColor=fg,FlatStyle=FlatStyle.Flat,
            Cursor=Cursors.Hand,UseVisualStyleBackColor=false,AccessibleName=text};
        b.FlatAppearance.BorderSize=0;b.FlatAppearance.MouseOverBackColor=hover;b.FlatAppearance.MouseDownBackColor=hover;
        return b;
    }

    private void ShowPopup(Button anchor,Control body)
    {
        Dismiss();
        var dropdown=new ToolStripDropDown{AutoClose=true,Padding=Padding.Empty,DropShadowEnabled=true,BackColor=White};
        var host=new ToolStripControlHost(body){AutoSize=false,Size=body.Size,Margin=Padding.Empty,Padding=Padding.Empty};
        dropdown.Items.Add(host);
        _popup=dropdown;_activeRail=anchor;anchor.BackColor=RailHover;
        // Close() still uses the native handle after Closed. Queue disposal on
        // the UI thread even when the toolbar itself is being destroyed.

        dropdown.Closed+=(_,__)=>{
            if(ReferenceEquals(_popup,dropdown))_popup=null;
            if(!anchor.IsDisposed)anchor.BackColor=Rail;
            if(ReferenceEquals(_activeRail,anchor))_activeRail=null;
            _dispatcher.Post(_=>dropdown.Dispose(),null);
        };
        dropdown.Show(anchor,new Point(0,anchor.Height+3),ToolStripDropDownDirection.BelowRight);
    }

    private void Dismiss()
    {
        var popup=_popup;_popup=null;
        if(popup!=null&&!popup.IsDisposed)popup.Close();
    }

    private void OpenSection(Button anchor,string area)
    {
        var groups=TypcToolCatalog.Groups(area);
        if(groups.Length==0)return;
        var layout=new TableLayoutPanel{Size=new Size(540,326),BackColor=White,ColumnCount=2,RowCount=1,
            Padding=new Padding(10),Margin=Padding.Empty};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,144));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var nav=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,
            BackColor=Soft,Padding=new Padding(8),AutoScroll=true,Margin=new Padding(0,0,10,0)};
        var items=ContentPanel();
        var controls=new List<Button>();
        layout.Controls.Add(nav,0,0);layout.Controls.Add(items,1,0);
        nav.Controls.Add(Heading("功能分组",118));
        void Select(string group)
        {
            foreach(var b in controls)b.BackColor=(string)b.Tag==group?Active:Soft;
            Fill(items,TypcToolCatalog.Roots.Where(x=>x.Area==area&&x.Group==group),area+" / "+group,358);
        }
        foreach(var group in groups)
        {
            var b=ButtonOf(group,Soft,Ink,Active,ContentAlignment.MiddleLeft);
            b.Tag=group; b.Width=112; b.Height=32;b.Padding=new Padding(8,0,0,0);
            b.Margin=new Padding(0,3,0,0);
            b.Click+=(_,__)=>Select(group);nav.Controls.Add(b);controls.Add(b);
        }
        Select(groups[0]);
        ShowPopup(anchor,layout);
    }

    private static FlowLayoutPanel ContentPanel() =>
        new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,
            BackColor=White,AutoScroll=true,Margin=Padding.Empty,Padding=Padding.Empty};
    private Label Heading(string text,int width) =>
        new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,Height=28,Width=width,
            ForeColor=Dim,Margin=new Padding(3,0,0,2)};

    private void OpenFavorites(Button anchor)
    {
        var holder=new Panel{Size=new Size(426,310),BackColor=White,Padding=new Padding(10)};
        var items=ContentPanel();holder.Controls.Add(items);
        Fill(items,TypcToolCatalog.All.Where(x=>_favorites.Contains(x.Code)),"常用命令",382);
        ShowPopup(anchor,holder);
    }

    private void OpenSearch(Button anchor)
    {
        var holder=new TableLayoutPanel{Size=new Size(454,326),BackColor=White,Padding=new Padding(10),
            ColumnCount=1,RowCount=2};
        holder.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
        holder.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var input=new TextBox{Dock=DockStyle.Fill,AccessibleName="搜索工具名或命令",Margin=new Padding(3,5,3,5)};
        var results=ContentPanel();
        holder.Controls.Add(input,0,0);holder.Controls.Add(results,0,1);
        void UpdateResults()=>Fill(results,TypcToolCatalog.Search(input.Text),"按工具名或命令查找",410);
        input.TextChanged+=(_,__)=>UpdateResults();
        input.KeyDown+=(_,e)=>{
            if(e.KeyCode!=Keys.Enter)return;
            var found=TypcToolCatalog.Search(input.Text);
            if(found.Length==1){e.SuppressKeyPress=true;Run(found[0]);}
        };
        UpdateResults();ShowPopup(anchor,holder);input.Focus();
    }

    private void Fill(FlowLayoutPanel body,IEnumerable<TypcTool> tools,string title,int width)
    {
        body.SuspendLayout();
        try{
            while(body.Controls.Count>0)body.Controls[0].Dispose();
            body.Controls.Add(Heading(title,width));
            int n=0;
            foreach(var tool in tools)
            {
                n++;
                var line=new TableLayoutPanel{Height=37,Width=width,ColumnCount=3,RowCount=1,BackColor=White,
                    Margin=new Padding(1,0,0,2),Padding=new Padding(0,0,0,1)};
                line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                line.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,81));
                line.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,34));
                var action=ButtonOf(tool.Label,White,Ink,Active,ContentAlignment.MiddleLeft);
                action.Dock=DockStyle.Fill;action.Margin=Padding.Empty;action.Padding=new Padding(7,0,0,0);
                action.Click+=(_,__)=>Run(tool);
                var code=ButtonOf(tool.Code,White,Dim,Active,ContentAlignment.MiddleRight);
                code.Dock=DockStyle.Fill;code.Margin=Padding.Empty;code.Click+=(_,__)=>Run(tool);
                code.TabStop=false;_tip.SetToolTip(action,tool.Hint+"  "+tool.Code);
                var star=ButtonOf(_favorites.Contains(tool.Code)?"★":"☆",White,Dim,Active);
                star.AccessibleName="切换常用："+tool.Label;star.Dock=DockStyle.Fill;star.Margin=Padding.Empty;
                star.Click+=(_,__)=>{
                    ToggleFavorite(tool.Code); star.Text=_favorites.Contains(tool.Code)?"★":"☆";
                };
                _tip.SetToolTip(star,"固定或移出常用");
                line.Controls.Add(action,0,0);line.Controls.Add(code,1,0);line.Controls.Add(star,2,0);
                line.Paint+=(_,e)=>{using var pen=new Pen(Line);e.Graphics.DrawLine(pen,8,line.Height-1,line.Width-2,line.Height-1);};
                body.Controls.Add(line);
            }
            if(n==0)body.Controls.Add(Heading("无匹配项；可从菜单点击星标加入常用。",width));
        }finally{body.ResumeLayout();}
    }

    private void Run(TypcTool tool)
    {
        Dismiss();
        if(tool.Code=="LJJSDB") DrawingNumberPaletteCommands.ShowWidthMenu();
        else
        {
            if(DrawingNumberPaletteCommands.Home==null)DrawingNumberPaletteCommands.ShowHome();
            RunCad(tool);
        }
    }

    internal static void RunCad(TypcTool tool)
    {
        var doc=AcApplication.DocumentManager.MdiActiveDocument;
        if(doc==null)return;
        doc.SendStringToExecute(tool.Code+" ",true,false,false);
        AcApplication.MainWindow.Focus();
    }

    private static HashSet<string> LoadFavorites()
    {
        try{
            if(File.Exists(PrefPath))return new HashSet<string>(File.ReadAllLines(PrefPath)
                .Where(code=>TypcToolCatalog.All.Any(tool=>tool.Code==code)),StringComparer.Ordinal);
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return new HashSet<string>(TypcToolCatalog.DefaultFavorites,StringComparer.Ordinal);
    }

    internal static bool IsFavorite(string code)=>_favorites.Contains(code);

    internal static void ToggleFavorite(string code)
    {
        if(!TypcToolCatalog.All.Any(t=>t.Code==code))return;
        if(!_favorites.Remove(code))_favorites.Add(code);
        SaveFavorites();
    }

    private static void SaveFavorites()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(PrefPath)!); File.WriteAllLines(PrefPath,_favorites); }
        catch(IOException){}catch(UnauthorizedAccessException){}
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing){Dismiss();_tip.Dispose();}
        base.Dispose(disposing);
    }
}
