using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CadDrawingNumber.UI;

internal sealed class ModelSettingsForm:Form
{
    internal int Selected {get;private set;}
    internal static void OpenPortal(Form owner,int index)
    {
        string url=ModelProfile.Portal(index);
        try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});}
        catch(Exception){MessageBox.Show(owner,"无法打开默认浏览器，请访问 "+url,"官网登录");}
    }
    internal ModelSettingsForm(PlotMemory settings,int? initial=null)
    {
        Text="TYPC  ·  模型设置";Font=new Font("Microsoft YaHei UI",9);
        ClientSize=new Size(548,370);BackColor=Color.White;StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;
        void Add(Control c,int x,int y,int w,int h){c.SetBounds(x,y,w,h);Controls.Add(c);}
        Add(new Label{Text="AI 对话    /    Chat Completions 兼容接口",ForeColor=TypcBlue.Accent},20,17,500,24);
        var providers=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        var model=new TextBox();var url=new TextBox();
        var key=new TextBox{UseSystemPasswordChar=true,MaxLength=4096};
        var remove=new CheckBox{Text="删除已保存密钥"};
        var hint=new Label{ForeColor=TypcBlue.Muted};
        var restore=new Button{Text="恢复默认地址和模型"};
        void Field(string name,Control c,int y)
        {Add(new Label{Text=name},20,y+3,104,24);Add(c,130,y,396,26);}
        Field("服务商",providers,49);Field("模型 ID",model,88);Field("基础地址",url,127);
        Field("API Key",key,166);Add(remove,130,197,180,28);Add(restore,358,197,168,28);
        Add(hint,20,233,506,40);
        Add(new Label{Text="密钥由 Windows 当前用户加密保存。测试会发送“你好”，可能计费。"},20,278,520,30);
        var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel};
        var save=new Button{Text="保存并选用"};
        var test=new Button{Text="测试连接"};
        Add(test,20,320,110,32);Add(cancel,320,320,90,32);Add(save,420,320,106,32);
        CancelButton=cancel;AcceptButton=save;
        var profiles=ModelProfile.Providers.Select((_,i)=>new ModelProfile(settings,i)).ToArray();
        foreach(var p in profiles)p.ApplyDefaults();
        var keys=profiles.Select(p=>"").ToArray();
        var deleted=new bool[profiles.Length];
        int current=-1;
        void Capture()
        {
            if(current<0)return;
            profiles[current].Model=model.Text.Trim();profiles[current].Endpoint=url.Text.Trim();
            keys[current]=key.Text.Trim();deleted[current]=remove.Checked;
        }
        string Saved(int i)=>settings.Get("protected."+profiles[i].Slot);
        string Secret(int i)=>deleted[i]?"":keys[i]!=""?keys[i]:ApiKey.Read(profiles[i],Saved(i));
        var portal=new Button{Text="官网登录 / 获取密钥"};
        Add(portal,140,320,164,32);
        portal.Click+=(s,e)=>OpenPortal(this,current);
        providers.Items.AddRange(ModelProfile.Providers);
        providers.SelectedIndexChanged+=(_,__)=>{
            Capture();current=providers.SelectedIndex;
            model.Text=profiles[current].Model;url.Text=profiles[current].Endpoint;
            remove.Enabled=Saved(current)!="";remove.Checked=deleted[current];key.Text=keys[current];
            hint.Text=(remove.Enabled?"密钥已保存，留空沿用。更换地址需重新填写。":"请核对地址后填写密钥，本机服务可留空。")+"\n"+
                (profiles[current].Slot==4?"火山方舟请填写模型 ID 或 ep- 开头的接入点 ID。":"请按服务商控制台填写可用模型 ID。保存后在 TYAI 对话。");
        };
        remove.CheckedChanged+=(_,__)=>key.Enabled=!remove.Checked;
        restore.Click+=(_,__)=>{model.Text=profiles[current].DefaultModel;url.Text=profiles[current].DefaultUrl;};
        providers.SelectedIndex=initial??ModelProfile.Selected(settings);
        test.Click+=async (_,__)=>{
            Capture();
            using var cancelTest=new System.Threading.CancellationTokenSource();
            FormClosedEventHandler stop=(sender,e)=>cancelTest.Cancel();
            FormClosed+=stop;
            var active=Controls.Cast<Control>().Where(c=>c.Enabled&&c!=cancel).ToArray();
            foreach(var c in active)c.Enabled=false;
            test.Text="测试中…";
            string result;
            try{
                var api=new ApiChat(profiles[current],Secret(current));
                result=api.Problem();
                if(result==""){
                    api.Begin("你好");
                    api.Accept(await api.Send(false,cancelTest.Token),null);
                    result="已收到模型回复。";
                }
            }catch(Exception ex){result=ex is System.Security.Cryptography.CryptographicException?"请重新填写密钥。":ApiChat.Error(ex);}
            finally{FormClosed-=stop;}
            if(IsDisposed||cancelTest.IsCancellationRequested)return;
            foreach(var c in active)c.Enabled=true;
            test.Text="测试连接";MessageBox.Show(this,result,Text);
        };
        save.Click+=(_,__)=>{
            Capture();
            var sealedKeys=new string[profiles.Length];
            foreach(var p in profiles){
                int i=p.Index;
                string problem=p.Validate();
                try{
                    if(problem==""){
                        var secret=Secret(i);
                        if(secret!=""&&problem=="")problem=new ApiChat(p,secret).Problem();
                        sealedKeys[i]=ApiKey.Seal(p,secret);
                    }
                }catch(Exception){problem="无法沿用原密钥，请重新填写或勾选删除。";}
                if(problem=="")continue;
                providers.SelectedIndex=i;MessageBox.Show(this,problem,Text);return;
            }
            foreach(var p in profiles){p.Store(settings);settings.Set("protected."+p.Slot,sealedKeys[p.Index]);}
            settings.Set("selected",profiles[current].Slot);
            if(!settings.Save()){MessageBox.Show(this,"无法保存本机设置。",Text);return;}
            Selected=current;DialogResult=DialogResult.OK;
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
