using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Pack = AddonLibrary.Pack;

public partial class MainForm
{
    sealed partial class AddonPage
    {
        string offeredLibrary;

        void OfferAdoption()
        {
            if (host.IsDisposed || !host.Visible || busy || inBin || book==null || Dirty ||
                offeredLibrary==store.AdoptionNotice || File.Exists(store.AdoptionNotice)) return;
            if (!rows.Any(p=>!p.Managed && AddonLibrary.AdoptionIssue(p)==null)) return;
            ChooseAdoption(true,null);
        }

        void ChooseAdoption(bool first,Pack single)
        {
            if (busy || inBin || book==null) return;
            var local=rows.Where(p=>!p.Managed && (single==null || p==single)).OrderBy(p=>p.Name).ToArray();
            if (local.Length==0) { Warn("未发现未托管的本地文件夹。工坊资源请从「导入」中选择。"); return; }
            string marker=store.AdoptionNotice;
            offeredLibrary=marker;
            string plan=AddonLibrary.AdoptionPlanName(book);
            using (var dialog=owner.AddonWindow("托管已有美化包",686,450))
            {
                var summary=LabelFor(""); summary.SetBounds(16,10,654,30);
                var list=new BufferedListView { Left=16,Top=48,Width=654,Height=238,View=View.Details,
                    CheckBoxes=true,FullRowSelect=true,HideSelection=false,HeaderStyle=ColumnHeaderStyle.Nonclickable,
                    AccessibleName="选择要托管的本地文件夹" };
                list.Columns.Add("本地文件夹",264); list.Columns.Add("类型",110); list.Columns.Add("托管条件",250);
                int eligible=0;
                foreach (var p in local)
                {
                    string issue=AddonLibrary.AdoptionIssue(p);
                    if (issue==null) eligible++;
                    list.Items.Add(new ListViewItem(new[]{p.Name,p.Category,issue??"可托管"}) { Tag=issue==null?p:null,Checked=single!=null && issue==null });
                }
                summary.Text="发现 "+local.Length+" 个本地文件夹，"+eligible+" 个可托管，"+(local.Length-eligible)+" 个保留手动管理。";
                var all=ButtonFor("全选可托管项"); all.SetBounds(16,294,122,30); all.Enabled=eligible>0;
                var hint=LabelFor("托管会重命名勾选的文件夹，保留文件和启用状态。解除托管可恢复原名。\r\n"+
                    "当前启用的托管包将保存为「"+plan+"」。未勾选的文件夹仍由你手动管理。");
                hint.SetBounds(16,332,654,50);
                var ok=ButtonFor(""); ok.SetBounds(392,396,152,34);
                var cancel=ButtonFor(first?"暂不处理":"取消"); cancel.SetBounds(554,396,116,34); cancel.DialogResult=DialogResult.Cancel;
                dialog.Controls.AddRange(new Control[]{summary,list,all,hint,ok,cancel});
                dialog.CancelButton=cancel; dialog.ActiveControl=cancel;
                bool filling=false;
                Action sync=delegate {
                    int count=list.CheckedItems.Count;
                    ok.Enabled=count>0; ok.Text="确认托管（"+count+"）";
                    all.Text=count==eligible && count>0?"取消全选":"全选可托管项";
                };
                list.ItemCheck+=delegate(object sender,ItemCheckEventArgs e) {
                    if (list.Items[e.Index].Tag==null) e.NewValue=CheckState.Unchecked;
                };
                list.ItemChecked+=delegate { if (!filling) sync(); };
                all.Click+=delegate {
                    bool check=list.CheckedItems.Count!=eligible;
                    filling=true; list.BeginUpdate();
                    try { foreach (ListViewItem item in list.Items) if (item.Tag!=null) item.Checked=check; }
                    finally { list.EndUpdate(); filling=false; sync(); }
                };
                ok.Click+=delegate { if (Discard()) dialog.DialogResult=DialogResult.OK; };
                sync(); owner.ThemeDialog(dialog);
                var result=dialog.ShowDialog(owner);
                if (first && !TextFile.AtomicWriteText(marker,"1")) owner.toast.ShowText("未保存引导记录，下次打开时会再次提示");
                if (result!=DialogResult.OK) return;
                var chosen=list.CheckedItems.Cast<ListViewItem>().Select(item=>item.Tag).OfType<Pack>().ToArray();
                if (chosen.Length>0) LoadView(false,null,null,null,chosen);
            }
        }
    }
}
