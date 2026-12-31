using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CadDrawingNumber.UI;

internal sealed class ModelSettingsForm:Form
{
    internal ModelSettingsForm(PlotMemory settings)
    {
        Text="TYPC  ·  模型设置";Font=new Font("Microsoft YaHei UI",9);
        ClientSize=new Size(510,296);BackColor=Color.White;StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;
        void Add(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
        Add(new Label{Text="本机模型预设    ·    AI 对话和 MCP 无需填写此页",ForeColor=TypcBlue.Accent},20,17,460,24);
        Add(new Label{Text="设置仅保存在本机。请勿填写密钥或含凭据的网址。"},20,44,470,23);
        var providers=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        var model=new TextBox();var url=new TextBox();
        void Field(string name,Control c,int y)
        {Add(new Label{Text=name},20,y+3,104,24);Add(c,130,y,356,26);}
        Field("服务商",providers,80);Field("模型名称",model,119);Field("基础地址（选填）",url,158);
        Add(new Label{Text="每个服务商可保存一组设置，切换后可继续编辑。",ForeColor=TypcBlue.Muted},20,201,470,23);
        var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel};
        var save=new Button{Text="保存到本机"};
        Add(cancel,282,244,90,32);Add(save,384,244,102,32);CancelButton=cancel;AcceptButton=save;
        var profiles=ModelProfile.Providers.Select((_,i)=>new ModelProfile(settings,i)).ToArray();
        int current=-1;
        void Capture()
        {
            if(current<0)return;
            profiles[current].Model=model.Text.Trim();profiles[current].Endpoint=url.Text.Trim();
        }
        providers.Items.AddRange(ModelProfile.Providers);
        providers.SelectedIndexChanged+=(_,__)=>{
            Capture();current=providers.SelectedIndex;
            model.Text=profiles[current].Model;url.Text=profiles[current].Endpoint;
        };
        providers.SelectedIndex=settings.Num("selected",0,0,profiles.Length-1);
        save.Click+=(_,__)=>{
            Capture();
            foreach(var p in profiles)
            {
                string problem=p.Validate();
                if(problem.Length==0)continue;
                providers.SelectedIndex=p.Index;
                MessageBox.Show(this,problem,Text);return;
            }
            foreach(var p in profiles)p.Store(settings);
            settings.Set("selected",current);
            if(!settings.Save()){MessageBox.Show(this,"无法保存本机设置。",Text);return;}
            DialogResult=DialogResult.OK;
        };
    }
}

internal sealed class ReviewHistoryForm:Form
{
    internal ReviewHistoryForm(ReviewBatch[] batches)
    {
        Text="TYPC  ·  本地校审记录";Font=new Font("Microsoft YaHei UI",9);
        ClientSize=new Size(804,435);MinimumSize=new Size(680,390);StartPosition=FormStartPosition.CenterParent;
        BackColor=Color.White;
        var header=new Panel{Dock=DockStyle.Top,Height=94};
        var picker=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        picker.SetBounds(12,12,320,26);
        var note=new Label{Text="仅当前图纸和空间，各保留最近一次结果。图纸改动后请重新检查。",ForeColor=TypcBlue.Muted};
        note.SetBounds(344,16,446,24);
        var summary=new Label{ForeColor=TypcBlue.Ink,Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top};
        header.Controls.AddRange(new Control[]{picker,note,summary});
        var detail=new TextBox{Dock=DockStyle.Bottom,ReadOnly=true,Multiline=true,Height=84,
            ScrollBars=ScrollBars.Vertical,BackColor=TypcBlue.Tint};
        var list=new ListView{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,
            MultiSelect=false,HideSelection=false,HeaderStyle=ColumnHeaderStyle.Nonclickable};
        foreach(var name in new[]{"构件","结果","量取 (mm)","参考 (mm)","图层","量取依据"})
            list.Columns.Add(name,name=="图层"?180:name=="量取依据"?218:95);
        Controls.Add(list);Controls.Add(header);Controls.Add(detail);
        summary.SetBounds(12,46,header.Width-24,44);
        void Describe()
        {
            detail.Text=list.SelectedItems.Count==0?"":((ReviewEvidence)list.SelectedItems[0].Tag).Description();
        }
        list.SelectedIndexChanged+=(_,__)=>Describe();
        picker.SelectedIndexChanged+=(_,__)=>{
            var batch=batches[picker.SelectedIndex];
            summary.Text=batch.Summary;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach(var item in batch.Items)
                    list.Items.Add(new ListViewItem(new[]{item.Component,item.Status,
                        item.Measured?.ToString("0.######")??"—",item.Reference?.ToString("0.######")??"—",
                        item.Source?.Layer??"—",item.Basis}){Tag=item});
                if(list.Items.Count>0)list.Items[0].Selected=true;
            }
            finally{list.EndUpdate();}
            Describe();
        };
        picker.Items.AddRange(batches);
        if(batches.Length>0)picker.SelectedIndex=0;
        else
        {
            picker.Enabled=false;
            summary.Text="当前空间还没有记录。请先运行梁宽校审或叠合板轮廓检查。";
        }
        Shown+=(_,__)=>Describe();
    }
}
