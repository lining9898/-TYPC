using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace CadDrawingNumber.UI;

internal sealed class TypcHomePanel : UserControl
{
    private readonly FlowLayoutPanel _nav = new FlowLayoutPanel();
    private readonly TableLayoutPanel _content = new TableLayoutPanel();
    private readonly TextBox _search = new TextBox();
    private readonly ComboBox _groups = new ComboBox();
    private readonly Label _title = new Label();
    private readonly Label _status = new Label();
    private readonly LinkLabel _manage = new LinkLabel();
    private readonly FlowLayoutPanel _cards = new FlowLayoutPanel();
    private readonly ToolTip _tip = new ToolTip();
    private string _area = "";
    private bool _allFavorites, _resetting, _prompt;
    private string _reviewMenu="";
    private bool InReview=>_reviewMenu.Length>0;

    internal Label Header { get; }
    internal int ContentHeight { get; private set; }
    internal event EventHandler? ContentHeightChanged;

    internal TypcHomePanel()
    {
        BackColor=Color.White; ForeColor=TypcBlue.Ink; Font=new Font("Microsoft YaHei UI",9f);
        Dock=DockStyle.Fill;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=3,Margin=Padding.Empty};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,105));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,31));
        Controls.Add(layout);
        var header=Header=new Label{Dock=DockStyle.Fill,BackColor=TypcBlue.Tint,ForeColor=TypcBlue.Ink,
            Text=ModernToolPanel.TitleText,Padding=new Padding(44,0,0,0),Margin=Padding.Empty,
            TextAlign=ContentAlignment.MiddleLeft,Font=new Font(Font,FontStyle.Bold)};
        // The first 60 x 59 pixels of the TYDI lockup are the red symbol.
        using (var stream=typeof(TypcHomePanel).Assembly.GetManifestResourceStream("TYPC.TYDI.png"))
        using (var source=new Bitmap(stream))
        {
            var logo=source.Clone(new Rectangle(0,0,60,59),source.PixelFormat);
            header.Disposed+=(_,__)=>logo.Dispose();
            header.Paint+=(_,e)=>{
                e.Graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;
                e.Graphics.PixelOffsetMode=PixelOffsetMode.HighQuality;
                e.Graphics.DrawImage(logo,new Rectangle(12,(header.Height-25)/2,25,25));
            };
        }
        layout.Controls.Add(header,0,0);layout.SetColumnSpan(header,2);
        _nav.Dock=DockStyle.Fill;_nav.BackColor=TypcBlue.Tint;_nav.Margin=Padding.Empty;
        _nav.FlowDirection=FlowDirection.TopDown;_nav.WrapContents=false;_nav.Padding=new Padding(7,9,7,0);
        AddNav("常用","", "home");
        foreach(var area in TypcToolCatalog.SidebarAreas())
            AddNav(area,area,area switch {
                "图纸校审"=>"review","计算工具"=>"calculator","构件深化"=>"block","AI 助手"=>"assistant",_=>"draft"
            });
        layout.Controls.Add(_nav,0,1);
        _content.Dock=DockStyle.Fill;_content.Padding=new Padding(12,11,12,0);_content.Margin=Padding.Empty;
        _content.ColumnCount=1;_content.RowCount=4;
        _content.RowStyles.Add(new RowStyle(SizeType.Absolute,33));
        _content.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
        _content.RowStyles.Add(new RowStyle(SizeType.Absolute,0));
        _content.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.Controls.Add(_content,1,1);
        _search.Dock=DockStyle.Fill;_search.BorderStyle=BorderStyle.None;
        _search.Margin=new Padding(0,2,0,5);_search.BackColor=TypcBlue.Tint;
        _search.AccessibleName="搜索工具或命令";
        _search.Enter+=(_,__)=>{if(_search.ForeColor==TypcBlue.Muted){_resetting=true;_search.Clear();_search.ForeColor=TypcBlue.Ink;_resetting=false;}};
        _search.Leave+=(_,__)=>{if(_search.TextLength==0)SetSearchHint();};
        _search.TextChanged+=(_,__)=>{if(!_resetting){_reviewMenu="";Reload();}};
        _search.KeyDown+=(_,e)=>{
            var matches=TypcToolCatalog.Search(Query());
            if(e.KeyCode==Keys.Enter && matches.Length==1){e.SuppressKeyPress=true;OpenTool(matches[0]);}
            if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;_reviewMenu="";SetSearchHint();Reload();}
        };
        var searchShell=new Panel{Dock=DockStyle.Fill,Margin=new Padding(0,0,0,4),
            Padding=new Padding(25,6,7,3),BackColor=TypcBlue.Tint};
        searchShell.Paint+=(_,e)=>{
            using var border=new Pen(TypcBlue.Border);
            e.Graphics.DrawRectangle(border,0,0,Math.Max(0,searchShell.Width-1),Math.Max(0,searchShell.Height-1));
            using var glyph=new Pen(TypcBlue.Muted,1f);
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            e.Graphics.DrawEllipse(glyph,8,8,8,8);e.Graphics.DrawLine(glyph,15,15,19,19);
        };
        searchShell.Controls.Add(_search);_content.Controls.Add(searchShell,0,0);
        var titleRow=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};
        _title.Dock=DockStyle.Left;_title.AutoSize=false;_title.Width=115;_title.Font=new Font(Font,FontStyle.Bold);_title.TextAlign=ContentAlignment.MiddleLeft;
        _manage.Dock=DockStyle.Right;_manage.Width=75;_manage.LinkColor=TypcBlue.Accent;_manage.TextAlign=ContentAlignment.MiddleRight;_manage.Text="管理常用";
        _manage.LinkClicked+=(_,__)=>{
            if(InReview)_reviewMenu="";
            else if(_groups.SelectedIndex>0){_groups.SelectedIndex=0;return;}
            else _allFavorites=!_allFavorites;
            Reload();
        };
        titleRow.Controls.Add(_title);titleRow.Controls.Add(_manage);_content.Controls.Add(titleRow,0,1);
        _groups.Dock=DockStyle.Top;_groups.Margin=new Padding(0,1,0,5);_groups.DropDownStyle=ComboBoxStyle.DropDownList;
        _groups.AccessibleName="二级工具分组";
        _groups.SelectedIndexChanged+=(_,__)=>{if(!_resetting){_reviewMenu="";Reload();}};
        _content.Controls.Add(_groups,0,2);
        _cards.Dock=DockStyle.Fill;_cards.AutoScroll=true;_cards.WrapContents=true;
        _cards.Padding=Padding.Empty;_cards.Margin=Padding.Empty;_cards.SizeChanged+=(_,__)=>ResizeCards();
        _content.Controls.Add(_cards,0,3);
        _status.Dock=DockStyle.Fill;_status.TextAlign=ContentAlignment.MiddleLeft;_status.Padding=new Padding(14,0,0,0);
        _status.Text="点击运行命令　·　右键设置常用";_status.ForeColor=TypcBlue.Muted;
        _status.BackColor=TypcBlue.Tint;_status.Margin=Padding.Empty;
        layout.Controls.Add(_status,0,2);layout.SetColumnSpan(_status,2);
        ShowArea("");
    }

    private string Query()=>_search.ForeColor==TypcBlue.Muted?"":_search.Text;
    private void SetSearchHint()
    {
        _resetting=true;_search.ForeColor=TypcBlue.Muted;_search.Text="搜索工具或命令";_resetting=false;
    }
    private void AddNav(string text,string area,string glyph)
    {
        var item=new TypcGlyphButton(text,glyph,true){Tag=area,Width=91,Height=31,Margin=new Padding(3,1,3,1)};
        item.Click+=(_,__)=>ShowArea(area);_nav.Controls.Add(item);
    }
    private void ShowArea(string area)
    {
        _area=area;_reviewMenu="";_allFavorites=false;SetSearchHint();
        _resetting=true;_groups.Items.Clear();
        if(area.Length>0)_groups.Items.Add("全部分组");
        foreach(string group in TypcToolCatalog.Groups(area))_groups.Items.Add(group);
        if(_groups.Items.Count>0)_groups.SelectedIndex=0;
        _resetting=false;
        foreach(TypcGlyphButton entry in _nav.Controls){entry.Active=(entry.Tag as string)==_area;entry.Invalidate();}
        Reload();
    }

    internal void OpenWidthMenu()
    {
        if(_prompt)return;
        if(_allFavorites)ShowArea("图纸校审");
        _reviewMenu="LJJSDB";
        Reload();
    }

    private void OpenTool(TypcTool tool)
    {
        if(tool.Code=="LJJSDB"&&!InReview)OpenWidthMenu();
        else if(tool.Code=="DHBLK"&&!InReview)
        {
            if(_prompt)return;
            if(_allFavorites)ShowArea("图纸校审");
            _reviewMenu="DHBLK";Reload();
        }
        else ModernToolPanel.RunCad(tool);
    }

    internal bool ShowOptions(string step,string[] labels,Func<int,bool> choose)
    {
        if(_prompt || IsDisposed)return false;
        _prompt=true;
        _nav.Enabled=false;
        _search.Enabled=false;
        _groups.Visible=_manage.Visible=false;
        _content.RowStyles[2].Height=0;
        _title.Width=270;
        _title.Text=step;
        _title.AutoEllipsis=true;
        _tip.SetToolTip(_title,step);
        _status.Text="点击选择或在 CAD 命令行输入   ·   Esc 取消";
        _cards.SuspendLayout();
        try
        {
            while(_cards.Controls.Count>0)_cards.Controls[0].Dispose();
            for(int i=0;i<labels.Length;i++)
            {
                int index=i;
                var option=new TypcGlyphButton(labels[i],"command",false)
                    {Height=43,Margin=new Padding(0,0,6,6)};
                _tip.SetToolTip(option,labels[i]);
                option.Click+=(_,__)=>{
                    if(!_prompt || option.IsDisposed || !_cards.Enabled)return;
                    _cards.Enabled=false;
                    if(!choose(index) && !IsDisposed)_cards.Enabled=true;
                };
                _cards.Controls.Add(option);
            }
            ResizeCards();
        }
        finally {_cards.ResumeLayout();}
        ContentHeight=45+31+33+36+Math.Min(6,(labels.Length+1)/2)*49+17;
        ContentHeightChanged?.Invoke(this,EventArgs.Empty);
        return true;
    }

    internal void UpdateLayerPick(int count)
    {
        if(!_prompt||IsDisposed)return;
        _cards.Enabled=true;
        _status.Text=$"已选 {count} 层　·　回车确认　·　Esc 取消";
        Update();
    }

    internal void EndOptions()
    {
        if(!_prompt || IsDisposed)return;
        _prompt=false;
        _nav.Enabled=_search.Enabled=_cards.Enabled=true;
        _title.Width=115;
        _tip.SetToolTip(_title,null);
        _status.Text="点击运行命令　·　右键设置常用";
        Reload();
    }

    private void Reload()
    {
        if(_prompt)return;
        string q=Query().Trim();
        bool hasGroup=_area!="图纸校审"&&!InReview&&q.Length==0&&_groups.Items.Count>2;
        bool groupList=hasGroup&&_groups.SelectedIndex==0;
        bool back=InReview||(hasGroup&&!groupList);
        _content.RowStyles[2].Height=hasGroup?33:0;
        _groups.Visible=hasGroup;
        _manage.Visible=back||(q.Length==0&&_area.Length==0);
        _manage.Text=back?"返回上级":_allFavorites?"完成":"管理常用";
        _title.Text=_reviewMenu=="DHBLK"?"叠合板轮廓检查":InReview?"梁宽校审":q.Length>0?"搜索结果":_area.Length>0?_area:"常用工具";
        _status.Text=groupList?"点击分组查看功能":_reviewMenu=="DHBLK"?"选择检查或清除标记":InReview?"选择梁宽校审操作":_area=="图纸校审"&&q.Length==0?"选择要运行的校审工具":"点击运行命令　·　右键设置常用";
        if(_area=="AI 助手"&&q.Length==0)_status.Text="AI 对话在 CAD 内使用，外部助手请连接 MCP";
        TypcTool[] chosen=groupList?new TypcTool[0]:_reviewMenu=="DHBLK"?TypcToolCatalog.SlabActions:InReview?TypcToolCatalog.WidthActions:q.Length>0?TypcToolCatalog.Search(q):_area.Length==0
            ?( _allFavorites?TypcToolCatalog.All:TypcToolCatalog.All.Where(x=>ModernToolPanel.IsFavorite(x.Code)).OrderBy(x=>TypcToolCatalog.FavoriteOrder(x.Code)).ToArray() )
            :TypcToolCatalog.Roots.Where(x=>x.Area==_area && (_groups.SelectedIndex==0 || x.Group==(_groups.SelectedItem as string))).ToArray();
        _cards.SuspendLayout();
        try
        {
            while(_cards.Controls.Count>0)_cards.Controls[0].Dispose();
            if(groupList)
            {
                for(int i=1;i<_groups.Items.Count;i++)
                {
                    int index=i;
                    string name=(string)_groups.Items[i];
                    var first=TypcToolCatalog.Roots.First(t=>t.Area==_area&&t.Group==name);
                    var entry=new TypcGlyphButton(name,TypcToolCatalog.Glyph(first.Code),false)
                        {Height=43,Margin=new Padding(0,0,6,6)};
                    entry.Click+=(_,__)=>_groups.SelectedIndex=index;
                    _cards.Controls.Add(entry);
                }
            }
            foreach(var tool in chosen)
            {
                var card=new TypcGlyphButton(InReview?TypcToolCatalog.ActionLabel(tool):tool.Label,TypcToolCatalog.Glyph(tool.Code),false)
                    {Active=tool.Code=="LJJSDB",Height=43,Margin=new Padding(0,0,6,6),Tag=tool.Code};
                card.Click+=(_,__)=>{
                    if(!_allFavorites){OpenTool(tool);return;}
                    ModernToolPanel.ToggleFavorite(tool.Code);
                    _status.Text=ModernToolPanel.IsFavorite(tool.Code)?"已加入常用　·　"+tool.Label:"已移出常用　·　"+tool.Label;
                    card.Active=ModernToolPanel.IsFavorite(tool.Code);card.Invalidate();
                };
                if(_allFavorites)card.Active=ModernToolPanel.IsFavorite(tool.Code);
                var menu=new ContextMenuStrip();
                menu.Opening+=(_,__)=>menu.Items[0].Text=ModernToolPanel.IsFavorite(tool.Code)?"移出常用":"加入常用";
                menu.Items.Add("加入常用",null,(_,__)=>{
                    ModernToolPanel.ToggleFavorite(tool.Code);
                    _status.Text=ModernToolPanel.IsFavorite(tool.Code)?"已加入常用":"已移出常用";
                    BeginInvoke((Action)Reload);
                });
                card.ContextMenuStrip=menu;card.Disposed+=(_,__)=>menu.Dispose();
                _tip.SetToolTip(card,tool.Hint+"  "+tool.Code);
                _cards.Controls.Add(card);
            }
            if(_cards.Controls.Count==0)
            {
                bool emptyArea=q.Length==0&&_area.Length>0;
                if(emptyArea)_status.Text="";
                _cards.Controls.Add(new Label{AutoSize=true,Text=q.Length>0?"没有匹配的命令":
                    emptyArea?"暂无工具":"暂无常用工具",ForeColor=TypcBlue.Muted});
            }
            ResizeCards();
        } finally {_cards.ResumeLayout();}
        int rows=Math.Min(6,Math.Max(1,(_cards.Controls.Count+1)/2));
        ContentHeight=45+31+33+36+(hasGroup?33:0)+rows*49+17;
        ContentHeightChanged?.Invoke(this,EventArgs.Empty);
    }
    private void ResizeCards()
    {
        int columns=_cards.Controls.Count==1 && _cards.Controls[0].Tag as string=="YZLT"?1:2;
        int rows=(_cards.Controls.Count+columns-1)/columns;
        int width=_cards.Width;
        if(rows*49>_cards.ClientSize.Height)
            width-=SystemInformation.VerticalScrollBarWidth;
        width=Math.Min(width,_cards.ClientSize.Width);
        _cards.SuspendLayout();
        try
        {
            foreach(Control card in _cards.Controls)
                if(card is TypcGlyphButton)
                    card.Width=Math.Max(1,width/columns-card.Margin.Horizontal);
        }
        finally {_cards.ResumeLayout();}
    }
    protected override void Dispose(bool disposing)
    {if(disposing)_tip.Dispose();base.Dispose(disposing);}
}

internal static class TypcBlue
{
    internal static readonly Color Tint=Color.FromArgb(245,249,255);
    internal static readonly Color Ink=Color.FromArgb(30,56,86);
    internal static readonly Color Accent=Color.FromArgb(41,102,175);
    internal static readonly Color Active=Color.FromArgb(231,241,255);
    internal static readonly Color Border=Color.FromArgb(220,233,247);
    internal static readonly Color Muted=Color.FromArgb(86,115,145);
}

internal sealed class TypcGlyphButton : Button
{
    private readonly string _glyph;
    private readonly bool _nav;
    private bool _hover;
    internal bool Active;
    internal TypcGlyphButton(string caption,string glyph,bool nav)
    {
        _glyph=glyph;_nav=nav;Text=caption;AccessibleName=caption;
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;Cursor=Cursors.Hand;
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
        MouseEnter+=(_,__)=>{_hover=true;Invalidate();};
        MouseLeave+=(_,__)=>{_hover=false;Invalidate();};
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var gp=e.Graphics;gp.SmoothingMode=SmoothingMode.AntiAlias;
        gp.Clear(_nav?TypcBlue.Tint:Color.White);
        using(var shape=Rounded(new Rectangle(0,0,Math.Max(1,Width-1),Math.Max(1,Height-1)),6))
        using(var fill=new SolidBrush(Active||_hover?TypcBlue.Active:_nav?TypcBlue.Tint:Color.White))
        using(var border=new Pen(Active?Color.FromArgb(173,204,244):TypcBlue.Border))
        {
            gp.FillPath(fill,shape);
            if(!_nav)gp.DrawPath(border,shape);
        }
        if(_nav&&Active)using(var indicator=new Pen(TypcBlue.Accent,2))gp.DrawLine(indicator,2,9,2,Height-9);
        DrawGlyph(gp,_glyph,_glyph=="slab"&&Width<130?5:10,(Height-19)/2);
        int labelX=_glyph=="slab"&&Width<130?28:34;
        TextRenderer.DrawText(gp,Text,Font,new Rectangle(labelX,0,Math.Max(0,Width-labelX-4),Height),
            Active?TypcBlue.Accent:TypcBlue.Ink,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(gp,new Rectangle(4,4,Math.Max(1,Width-8),Math.Max(1,Height-8)));
    }
    private static GraphicsPath Rounded(Rectangle r,int radius)
    {
        var p=new GraphicsPath();int d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
        if(d<=0){p.AddRectangle(r);return p;}
        p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
    }
    private static void DrawGlyph(Graphics g,string kind,int x,int y)
    {
        var state=g.Save();g.TranslateTransform(x,y);
        try{
            using var p=new Pen(TypcBlue.Accent,1.35f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
            void L(params int[] xy)
            {
                var points=new Point[xy.Length/2];
                for(int i=0;i<points.Length;i++)points[i]=new Point(xy[2*i],xy[2*i+1]);
                g.DrawLines(p,points);
            }
            switch(kind)
            {
                case "ruler":L(2,4,17,4);L(2,15,17,15);L(9,5,9,14);L(7,7,9,5,11,7);L(7,12,9,14,11,12);break;
                case "target":g.DrawEllipse(p,4,4,11,11);L(9,1,9,6);L(9,13,9,18);L(1,9,6,9);L(13,9,18,9);break;
                case "pages":g.DrawRectangle(p,3,4,11,13);L(6,2,17,2,17,14);L(6,8,11,8);L(6,11,11,11);break;
                case "layers":L(9,2,17,6,9,10,1,6,9,2);L(1,10,9,14,17,10);L(1,14,9,18,17,14);break;
                case "block":L(9,1,17,5,17,13,9,18,1,13,1,5,9,1,17,5,9,9,1,5);L(9,9,9,18);break;
                case "text":L(2,16,9,3,16,16);L(5,11,13,11);break;
                case "line":L(5,11,9,3,13,11);L(7,8,11,8);L(1,16,6,16);L(8,16,10,16);L(12,16,18,16);break;
                case "home":L(2,8,9,2,17,8,17,17,12,17,12,11,7,11,7,17,2,17,2,8);break;
                case "draft":L(2,16,4,12,14,2,17,5,7,15,2,16);L(12,4,15,7);break;
                case "assistant":
                    L(2,3,16,3,16,14,9,14,5,17,5,14,2,14,2,3);
                    L(6,8,6,9);L(9,8,9,9);L(12,8,12,9);break;
                case "settings":
                    L(2,5,6,5);L(10,5,17,5);g.DrawEllipse(p,6,3,4,4);
                    L(2,13,11,13);L(15,13,17,13);g.DrawEllipse(p,11,11,4,4);break;
                case "slab":
                    L(1,6,10,2,18,6,9,10,1,6,1,10,9,14,18,10,18,6);
                    L(9,10,9,14);L(1,13,9,17,18,13);break;
                case "calculator":
                    g.DrawRectangle(p,3,1,13,17);g.DrawRectangle(p,5,3,9,4);
                    for(int row=10;row<=16;row+=3)for(int col=6;col<=12;col+=3)L(col,row,col+1,row);
                    break;
                case "cloud":
                    g.DrawArc(p,1,6,7,8,90,180);g.DrawArc(p,4,3,8,6,180,180);
                    g.DrawArc(p,11,6,7,8,270,180);L(4,14,8,14,6,17,12,14,15,14);break;
                case "review":L(4,2,13,2,16,5,16,17,4,17,4,2);L(7,10,9,12,13,8);break;
                default:g.DrawRectangle(p,3,3,13,13);L(6,7,13,7);L(6,11,13,11);break;
            }
        }finally{g.Restore(state);}
    }
}
