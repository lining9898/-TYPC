using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace CadDrawingNumber;

// CAD stays on the command thread. Only immutable labels and progress events cross threads.
internal sealed class PlotProgress
{
    internal readonly ConcurrentQueue<Action<PlotStatusWindow>> Events=new ConcurrentQueue<Action<PlotStatusWindow>>();
    internal readonly Stopwatch Elapsed=Stopwatch.StartNew();
    internal volatile bool CancelRequested;
    internal void Check()
    {
        if(CancelRequested)throw new OperationCanceledException("已取消批量打印。");
    }
    internal void Start(IntPtr owner,string[][] labels,int mode,string folder)
    {
        // Do not attach the print UI to CAD's input queue. Drivers can hold the
        // command thread throughout a plot, including while the form is first shown.
        var area=Screen.FromHandle(owner).WorkingArea;
        var ready=new System.Threading.Tasks.TaskCompletionSource<bool>();
        Elapsed.Restart();
        var thread=new System.Threading.Thread(()=>{
            try
            {
                using var window=new PlotStatusWindow(this,labels,mode,folder);
                window.StartPosition=FormStartPosition.Manual;
                window.Location=new Point(area.Left+(area.Width-window.Width)/2,area.Top+(area.Height-window.Height)/2);
                window.Shown+=(_,__)=>{window.Update();ready.TrySetResult(true);};
                Application.Run(window);
            }
            catch(Exception ex){Trace.WriteLine(ex);CancelRequested=true;ready.TrySetResult(false);}
        }){IsBackground=true,Name="TYPC print status"};
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        ready.Task.Wait(1500);
    }
    internal void Begin(int i){Check();Events.Enqueue(w=>w.Begin(i));}
    internal void Done(int i)=>Events.Enqueue(w=>w.Done(i));
    internal void Merge(int count){Check();Events.Enqueue(w=>w.Merge(count));}
    internal void Printed()=>Events.Enqueue(w=>w.Printed());
    internal void Finish(string error="")
    {
        Elapsed.Stop();
        Events.Enqueue(w=>w.Finish(error));
    }
}

internal sealed class PlotStatusWindow:Form
{
    readonly PlotProgress job;
    readonly Label stage=new Label(),summary=new Label(),detail=new Label(),percent=new Label();
    readonly ProgressBar bar=new ProgressBar();
    readonly ListView list=new ListView();
    readonly Button stop=new Button(),open=new Button();
    readonly TextBox report=new TextBox();
    readonly Timer timer=new Timer{Interval=80};
    readonly int mode,total;
    int active=-1,completed,merged;
    bool finished,printed,merging,success,closing;
    readonly Color blue=Color.FromArgb(25,96,194),green=Color.FromArgb(17,122,78);
    protected override bool ShowWithoutActivation=>true;

    internal PlotStatusWindow(PlotProgress progress,string[][] labels,int outputMode,string folder)
    {
        job=progress;mode=outputMode;total=labels.Length;
        Text="TYPC  ·  批量打印";Font=new Font("Microsoft YaHei UI",9);
        BackColor=Color.White;ForeColor=Color.FromArgb(28,49,76);
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        ClientSize=new Size(480,136);FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
        void Add(Control c,int x,int y,int width,int height)
        {c.SetBounds(x,y,width,height);Controls.Add(c);}
        Add(stage,18,12,367,28);stage.Font=new Font(Font.FontFamily,11,FontStyle.Bold);
        stage.ForeColor=blue;stage.AutoEllipsis=true;stage.Text="正在准备打印";
        Add(percent,387,10,75,30);percent.TextAlign=ContentAlignment.MiddleRight;
        percent.Font=new Font(Font.FontFamily,13,FontStyle.Bold);percent.ForeColor=blue;
        Add(bar,18,46,444,12);
        Add(detail,18,67,444,22);detail.AutoEllipsis=true;
        Add(summary,18,99,350,23);summary.ForeColor=Color.FromArgb(78,98,121);
        Add(open,18,451,140,31);open.Text="打开输出文件夹";open.Visible=false;
        open.Click+=(_,__)=>{
            try{Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});}
            catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}
        };
        hasFolder=System.IO.Directory.Exists(folder);
        Add(stop,370,93,92,31);stop.Text="取消打印";
        stop.Click+=(_,__)=>{if(finished)Close();else CancelJob();};
        Add(list,18,136,444,198);list.View=View.Details;list.FullRowSelect=true;
        list.HeaderStyle=ColumnHeaderStyle.Nonclickable;
        list.Columns.Add("序号",42);list.Columns.Add("图号",107);list.Columns.Add("图名",148);
        list.Columns.Add("图幅",51);list.Columns.Add("状态",74);
        foreach(var row in labels)list.Items.Add(new ListViewItem(row));
        list.Visible=false;
        report.Multiline=true;report.ReadOnly=true;report.ScrollBars=ScrollBars.Vertical;
        report.BackColor=Color.White;report.ForeColor=Color.Firebrick;
        Add(report,18,345,444,94);report.Visible=false;
        FormClosing+=(_,e)=>{if(!finished&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;CancelJob();}};
        timer.Tick+=(_,__)=>{if(closing)Close();else RefreshProgress();};
        Disposed+=(_,__)=>timer.Dispose();
        Shown+=(_,__)=>{TopMost=!finished;RefreshProgress();if(!finished)timer.Start();};
    }
    readonly bool hasFolder;
    void ShowFailure()
    {
        list.Visible=report.Visible=true;
        open.Visible=hasFolder;
        ClientSize=new Size(ClientSize.Width,(hasFolder?open.Bottom:report.Bottom)+stop.Height/2);
        var area=Screen.FromControl(this).WorkingArea;
        if(Bottom>area.Bottom)Top=Math.Max(area.Top,area.Bottom-Height);
        if(total>0)list.EnsureVisible(active>=0?active:Math.Max(0,completed-1));
    }
    void CancelJob()
    {
        if(printed)return;
        job.CancelRequested=true;stop.Enabled=false;stop.Text="正在取消";
        stage.Text="等待当前操作结束";
    }
    internal void RefreshProgress()
    {
        while(job.Events.TryDequeue(out var update))update(this);
        int value=PlotCompletion.Percent(mode,total,completed,merged,success);
        if(bar.Value!=value)bar.Value=value;
        percent.Text=value+"%";
        string counts=merging?$"已渲染 {completed} 张     已合并 {merged} / {total} 页":
            $"{(mode==1?"已渲染":mode==2?"已提交":"已完成")} {completed} / {total} 张     剩余 {total-completed} 张";
        summary.Text=$@"{counts}      已用时间  {job.Elapsed.Elapsed:hh\:mm\:ss}";
        string title=$"TYPC  ·  批量打印  {value}%";
        if(Text!=title)Text=title;
    }
    void Status(int i,string status,Color color)
    {
        var item=list.Items[i];item.SubItems[4].Text=status;item.ForeColor=color;
    }
    internal void Begin(int i)
    {
        active=i;Status(i,"正在打印",blue);
        var row=list.Items[i].SubItems;
        stage.Text=$"正在打印   第 {i+1} / {total} 张";
        detail.Text=$"{row[1].Text}    {row[3].Text}    {row[2].Text}".Trim();
    }
    internal void Done(int i)
    {
        active=-1;completed=i+1;
        Status(i,mode==1?"待合并":mode==2?"已提交":"打印成功",mode==1?blue:green);
    }
    internal void Merge(int count)
    {
        merging=true;merged=count;
        if(!job.CancelRequested)stage.Text=count==total?"正在保存合并 PDF":$"正在合并 PDF   {count} / {total} 页";
        detail.Text="正在按打印顺序合并图纸";
        if(count>0)Status(count-1,"待保存",blue);
    }
    internal void Printed()
    {
        printed=true;stop.Enabled=false;stage.Text="正在完成输出";
        if(mode==1)for(int i=0;i<total;i++)Status(i,"合并成功",green);
    }
    internal void Finish(string error)
    {
        finished=true;timer.Stop();TopMost=false;
        bool cancelled=error.Length==0&&!printed;
        success=error.Length==0&&printed;
        if(active>=0)Status(active,cancelled?"已取消":"打印失败",Color.Firebrick);
        for(int i=completed;i<total;i++)if(i!=active)Status(i,"未打印",Color.Gray);
        if(mode==1&&!printed)for(int i=0;i<completed;i++)Status(i,"未合并",Color.Gray);
        stage.Text=error.Length>0?(printed?"打印完成，后续操作失败":"打印失败"):cancelled?"打印已取消":mode==2?"已提交打印机":"打印完成";
        percent.ForeColor=stage.ForeColor=error.Length>0?Color.Firebrick:cancelled?blue:green;
        int output=mode==1&&!printed?0:completed,failed=error.Length>0&&active>=0?1:0;
        detail.Text=$"{(mode==2?"已提交":"成功")} {output} 张    失败 {failed} 张    未输出 {total-output-failed} 张";
        if(mode==2)detail.Text+="    实际出纸请查看打印机队列";
        if(error.Length>0){
            report.Text=error;report.Select(0,0);ShowFailure();
        }
        stop.Enabled=true;stop.Text="关闭";
        if(success){
            closing=true;timer.Interval=2000;timer.Start();
        }
    }
}
