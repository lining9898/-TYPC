using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CadDrawingNumber;

internal sealed class StairInspection : Form
{
    readonly DataGridView grid=new(){Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
        ReadOnly=true,RowHeadersVisible=false,BackgroundColor=Color.White,MultiSelect=false,
        SelectionMode=DataGridViewSelectionMode.FullRowSelect,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill};
    internal StairClashes.Hit? Selected=>grid.CurrentRow?.Tag as StairClashes.Hit;
    internal StairInspection(StairScene scene,StairClashes.Hit[] hits){
        Text="预制楼梯    /    空间校核";Font=new Font("Microsoft YaHei UI",9);
        ClientSize=new Size(826,508);MinimumSize=new Size(780,410);StartPosition=FormStartPosition.CenterParent;
        var info=new Label{Dock=DockStyle.Top,Height=78,Padding=new Padding(10,6,0,0),
            Text=$"已检查 {scene.BarCount} 根钢筋、{scene.PartCount-scene.External} 处内置埋件及已启用的销键孔。共 {hits.Length} 组可能相交，显示每组重叠最大的位置。\r\n"+
            "按中心线及半径近似筛查，节点连接也可能被列出。未检查保护层、净距和承载力。\r\n"+
            "未定位钢筋    "+(scene.Unplaced.Count==0?"无":string.Join("、",scene.Unplaced))+"      未检查外部埋件    "+scene.External+" 处"};
        foreach(var name in new[]{"对象一","对象二","相交对数","重叠 mm","X","Y","Z"})
            grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=name,FillWeight=name.StartsWith("对象")?140:80});
        foreach(var h in hits){
            int i=grid.Rows.Add(h.First,h.Second,h.Pairs,Math.Round(h.Depth,2),Math.Round(h.At.X),Math.Round(h.At.Y),Math.Round(h.At.Z));
            grid.Rows[i].Tag=h;
        }
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=46,Padding=new Padding(4),FlowDirection=FlowDirection.RightToLeft};
        var close=new Button{Text="关闭",Height=28,DialogResult=DialogResult.Cancel};
        var show=new Button{Text="三维定位",Height=28,Width=100,Enabled=hits.Length>0,DialogResult=DialogResult.OK};
        footer.Controls.AddRange(new Control[]{close,show,new Label{Text="双击定位，三维窗口双击复位。坐标原点在顶端左侧，Z 按底端踏面计。",AutoSize=true,Margin=new Padding(3,8,12,3)}});
        grid.CellDoubleClick+=(_,e)=>{if(e.RowIndex>=0)DialogResult=DialogResult.OK;};
        Controls.AddRange(new Control[]{grid,footer,info});CancelButton=close;AcceptButton=show;
    }
}
