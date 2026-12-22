using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.IO;
using System.Text;

namespace CadDrawingNumber;

internal sealed class HealthForm:Form
{
    internal HealthRow? Selected;
    readonly ListView list=new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,HideSelection=false,MultiSelect=false,VirtualMode=true};
    readonly ComboBox filter=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=140};
    readonly TextBox search=new TextBox{Width=240};
    HealthRow[] visible=new HealthRow[0];
    internal HealthForm(string summary,List<HealthRow> rows,string title)
    {
        Text="TYPC  ·  图纸体检    "+title;Font=new Font("Microsoft YaHei UI",9);
        ClientSize=new Size(1000,570);MinimumSize=new Size(870,420);StartPosition=FormStartPosition.CenterParent;
        var header=new Label{Text=summary,Dock=DockStyle.Top,Height=66,Padding=new Padding(12,9,6,0),BackColor=Color.AliceBlue,ForeColor=Color.MidnightBlue};
        var tools=new FlowLayoutPanel{Dock=DockStyle.Top,Height=44,Padding=new Padding(7,5,0,0)};
        var bottom=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=51,Padding=new Padding(7,5,0,0)};
        var count=new Label{AutoSize=true,Margin=new Padding(10,7,0,0)};
        tools.Controls.AddRange(new Control[]{filter,new Label{Text="搜索",AutoSize=true,Margin=new Padding(12,7,0,0)},search,count});
        list.Columns.Add("类别",112);list.Columns.Add("名称或内容",206);list.Columns.Add("检查结果",370);list.Columns.Add("位置 / 句柄",270);
        list.RetrieveVirtualItem+=(_,e)=>{
            var r=visible[e.ItemIndex];e.Item=new ListViewItem(r.Values);
            if(r.Kind.Contains("缺")||r.Kind.Contains("乱码"))e.Item.ForeColor=Color.Firebrick;
        };
        void RefreshRows()
        {
            list.SelectedIndices.Clear();
            visible=rows.Where(r=>(filter.SelectedIndex==0?r.Kind!="文字":filter.Text=="全部"||r.Kind==filter.Text)&&
                (search.Text.Length==0||r.Line.IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
            list.VirtualListSize=visible.Length;list.Invalidate();count.Text=$"{visible.Length} 条    双击定位当前空间对象";
        }
        filter.Items.AddRange(new object[]{"体检摘要","全部"});
        filter.Items.AddRange(rows.Select(r=>r.Kind).Distinct().Cast<object>().ToArray());
        filter.SelectedIndexChanged+=(_,__)=>RefreshRows();
        search.TextChanged+=(_,__)=>{if(search.TextLength>0&&filter.SelectedIndex==0)filter.SelectedIndex=1;else RefreshRows();};
        Button Add(string label,Action action)
        {
            var b=new Button{Text=label,Width=112,Height=32};bottom.Controls.Add(b);b.Click+=(_,__)=>action();return b;
        }
        void Choose(DialogResult action)
        {
            if(list.SelectedIndices.Count==0){MessageBox.Show(this,"请先选择一行。");return;}
            Selected=visible[list.SelectedIndices[0]];
            DialogResult=action;
        }
        Add("定位",()=>Choose(DialogResult.OK));list.DoubleClick+=(_,__)=>Choose(DialogResult.OK);
        Add("替换字体…",()=>Choose(DialogResult.Yes));
        Add("清理注册应用…",()=>DialogResult=DialogResult.Retry);
        Add("清理闲置定义…",()=>DialogResult=DialogResult.Ignore);
        Add("导出报告…",()=>{
            using var file=new SaveFileDialog{Filter="文本报告|*.txt",FileName="图纸体检-"+Path.GetFileNameWithoutExtension(title)+".txt"};
            if(file.ShowDialog(this)!=DialogResult.OK)return;
            try{File.WriteAllLines(file.FileName,new[]{title,summary,"类别\t名称或内容\t检查结果\t位置 / 句柄"}.Concat(rows.Where(r=>r.Kind!="文字").Select(r=>r.Line)),Encoding.UTF8);}
            catch(Exception ex){MessageBox.Show(this,ex.Message);}
        });
        Add("重新检查",()=>DialogResult=DialogResult.Abort);
        CancelButton=Add("关闭",()=>DialogResult=DialogResult.Cancel);
        Controls.Add(list);Controls.Add(tools);Controls.Add(header);Controls.Add(bottom);
        filter.SelectedIndex=0;
    }
}
