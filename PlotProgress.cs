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
        Elapsed.Restart();
        var thread=new System.Threading.Thread(()=>{
            try
            {
                using var window=new PlotStatusWindow(this,labels,mode,folder);
                using var context=new ApplicationContext(window);
                if(owner==IntPtr.Zero)window.Show();
                else window.Show(new Owner(owner));
                Application.Run(context);
            }
            catch(Exception ex){Trace.WriteLine(ex);CancelRequested=true;}
        }){IsBackground=true,Name="TYPC print status"};
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
    }
    private sealed class Owner:IWin32Window
    {
        public IntPtr Handle{get;}
        public Owner(IntPtr handle){Handle=handle;}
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
    readonly Label stage=new Label(),summary=new Label(),detail=new Label();
    readonly ProgressBar bar=new ProgressBar();
    readonly ListView list=new ListView();
    readonly Button stop=new Button(),open=new Button();
    readonly Timer timer=new Timer{Interval=100};
    readonly int mode,total;
    int active=-1,completed;
    string phase="已完成";
    bool finished,printed;
    readonly Color blue=Color.FromArgb(25,96,194),green=Color.FromArgb(17,122,78);
    internal PlotStatusWindow(PlotProgress progress,string[][] labels,int outputMode,string folder)
    {
        hasFolder=System.IO.Directory.Exists(folder);job=progress;mode=outputMode;
        if(mode==2)phase="已提交";
        if(mode==1)phase="已渲染";
        total=labels.Length;
        Text="TYPC  ·  批量打印";Font=new Font("Microsoft YaHei UI",9);
        BackColor=Color.White;ForeColor=Color.FromArgb(28,49,76);
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        ClientSize=new Size(604,416);FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
        void Add(Control c,int x,int y,int width,int height)
        {c.SetBounds(x,y,width,height);Controls.Add(c);}
        Add(stage,20,15,565,28);stage.Font=new Font(Font.FontFamily,11,FontStyle.Bold);
        stage.ForeColor=blue;stage.AutoEllipsis=true;stage.Text="正在准备打印";
        Add(bar,20,48,564,12);bar.Maximum=total;
        Add(summary,20,72,564,23);
        Add(list,20,100,564,212);list.View=View.Details;list.FullRowSelect=true;
        list.HeaderStyle=ColumnHeaderStyle.Nonclickable;
        list.Columns.Add("序号",54);list.Columns.Add("图号",110);list.Columns.Add("图名",196);
        list.Columns.Add("图幅",82);list.Columns.Add("打印状态",96);
        foreach(var row in labels)list.Items.Add(new ListViewItem(row));
        Add(detail,20,322,564,43);detail.AutoEllipsis=true;
        detail.Text="取消后将在当前页处理完毕时停止。";
        Add(open,321,370,144,32);open.Text="打开输出文件夹";open.Visible=false;
        open.Click+=(_,__)=>{
            try{Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});}
            catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}
        };
        Add(stop,477,370,107,32);stop.Text="取消打印";
        stop.Click+=(_,__)=>{if(finished)Close();else CancelJob();};
        FormClosing+=(_,e)=>{if(!finished&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;CancelJob();}};
        timer.Tick+=(_,__)=>RefreshProgress();
        Disposed+=(_,__)=>timer.Dispose();
        Shown+=(_,__)=>{RefreshProgress();if(!finished)timer.Start();};
    }
    void CancelJob()
    {
        if(printed)return;
        job.CancelRequested=true;stop.Enabled=false;stop.Text="正在取消";
        detail.Text="已请求取消，正在等待当前操作结束。";
    }
    internal void RefreshProgress()
    {
        while(job.Events.TryDequeue(out var update))update(this);
        summary.Text=$"{phase}  {bar.Value} / {total} 张    {bar.Value*100/bar.Maximum}%        已用时间  {job.Elapsed.Elapsed:hh\\:mm\\:ss}";
    }
    void Status(int i,string status,Color color)
    {
        var item=list.Items[i];item.SubItems[4].Text=status;item.ForeColor=color;
    }
    internal void Begin(int i)
    {
        active=i;Status(i,"正在打印",blue);list.EnsureVisible(i);
        var row=list.Items[i].SubItems;
        stage.Text=$"正在打印  {i+1}/{total}    {row[1].Text}  {row[2].Text}    {row[3].Text}";
    }
    internal void Done(int i)
    {
        active=-1;completed=i+1;bar.Value=completed;
        if(!job.CancelRequested)detail.Text=(mode==1?"待合并":mode==2?"已提交":"成功")+$" {completed} 张    失败 0 张    剩余 {total-completed} 张";
        Status(i,mode==1?"待合并":mode==2?"已提交":"打印成功",mode==1?blue:green);
    }
    internal void Merge(int count)
    {
        phase="已合并";
        stage.Text=count==total?"正在保存合并 PDF":$"正在合并 PDF    {count} / {total} 页";
        bar.Value=count;
    }
    internal void Printed()
    {
        printed=true;stop.Enabled=false;stage.Text="打印已完成，正在收尾";
        if(mode==1)for(int i=0;i<total;i++)Status(i,"合并成功",green);
    }
    internal void Finish(string error)
    {
        finished=true;timer.Stop();
        bool cancelled=error.Length==0&&!printed;
        if(active>=0)Status(active,cancelled?"已取消":"打印失败",Color.Firebrick);
        for(int i=completed;i<total;i++)if(i!=active)Status(i,"未打印",Color.Gray);
        if(mode==1&&!printed)for(int i=0;i<completed;i++)Status(i,"未合并",Color.Gray);
        stage.Text=error.Length>0?(printed?"打印完成，后续操作失败":"打印失败"):cancelled?"打印已取消":"打印完成";
        stage.ForeColor=error.Length>0?Color.Firebrick:cancelled?blue:green;
        int success=mode==1&&!printed?0:completed,failed=error.Length>0&&active>=0?1:0;
        detail.Text=$"{(mode==2?"已提交":"成功")} {success} 张    失败 {failed} 张    未输出 {total-success-failed} 张\r\n"+
            (error.Length>0?error:mode==2?"实际出纸情况请查看打印机队列。":cancelled?"已保留完成的文件。":"输出已完成。");
        open.Visible=hasFolder;stop.Enabled=true;stop.Text="关闭";
    }
    readonly bool hasFolder;
}
