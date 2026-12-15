using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

public partial class MainForm
{
    sealed partial class AddonPage
    {
        void BrowsePlans(bool history)
        {
            if (busy || draft==null || inBin) return;
            var candidates=new List<AddonPlan>();
            using (var dialog=owner.AddonWindow(history?"应用历史":"对比方案",740,490))
            {
                var source=Combo(history?"切换前的搭配":"已保存方案"); source.SetBounds(16,14,708,28);
                if (history)
                {
                    try
                    {
                        foreach (var entry in store.History())
                        {
                            candidates.Add(entry.Plan);
                            source.Items.Add(entry.Utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")+"  切换前    "+entry.Plan.Name+"    启用 "+entry.Plan.Enabled.Count);
                        }
                    }
                    catch (Exception ex) { Warn("读取应用历史失败："+ex.Message); return; }
                }
                else foreach (var plan in book.All)
                {
                    candidates.Add(plan);
                    source.Items.Add(plan.Name+"    启用 "+plan.Enabled.Count);
                }
                var summary=LabelFor("暂无记录。每次应用更改时，会保存切换前的搭配，最多保留 20 条。"); summary.SetBounds(16,50,708,26);
                var label=LabelFor("搜索"); label.SetBounds(16,82,44,28);
                var search=new TextBox { Left=62,Top=84,Width=336,AccessibleName="搜索美化包" };
                var only=new ThemedCheckBox { Left=420,Top=84,Width=134,Height=26,Text="只看差异",Checked=true };
                var count=LabelFor(""); count.SetBounds(570,82,154,28);
                var list=new BufferedListView { Left=16,Top=122,Width=708,Height=236,View=View.Details,FullRowSelect=true,
                    HideSelection=false,HeaderStyle=ColumnHeaderStyle.Nonclickable,AccessibleName="方案差异" };
                list.Columns.Add("美化包",310); list.Columns.Add("当前草稿",116); list.Columns.Add(history?"历史搭配":"对比方案",116); list.Columns.Add("变更",138);
                var note=LabelFor(""); note.SetBounds(16,364,708,30);
                var hint=LabelFor(history?"仅恢复搭配，使用库中现有的资源版本。点击「应用更改」后生效。":"载入会替换当前草稿的内容，保留当前方案名称。点击「应用更改」后生效。");
                hint.SetBounds(16,394,708,30);
                var restore=new Button { Left=436,Top=438,Width=182,Height=34,Text=history?"恢复到当前草稿":"载入到当前草稿",Enabled=false,DialogResult=DialogResult.OK };
                var close=new Button { Left=628,Top=438,Width=96,Height=34,Text="关闭",DialogResult=DialogResult.Cancel };
                dialog.Controls.AddRange(new Control[]{source,summary,label,search,only,count,list,note,hint,restore,close});
                dialog.CancelButton=close;
                var before=new Dictionary<string,int>();
                for (int i=0;i<draft.Items.Count;i++) before.Add(draft.Items[i],i+1);
                var differences=new List<ListViewItem>();
                Action filterRows=delegate {
                    string term=search.Text.Trim();
                    list.BeginUpdate();
                    try
                    {
                        list.Items.Clear();
                        foreach (var item in differences)
                        {
                            if (only.Checked && item.SubItems[3].Text.Length==0) continue;
                            if (item.Text.IndexOf(term,StringComparison.OrdinalIgnoreCase)<0 && item.Name.IndexOf(term,StringComparison.OrdinalIgnoreCase)<0) continue;
                            list.Items.Add(item);
                        }
                    }
                    finally { list.EndUpdate(); }
                    count.Text="显示 "+list.Items.Count+" / "+differences.Count+" 项";
                };
                source.SelectedIndexChanged+=delegate {
                    if (source.SelectedIndex<0) return;
                    var target=candidates[source.SelectedIndex];
                    var after=new Dictionary<string,int>();
                    for (int i=0;i<target.Items.Count;i++) after.Add(target.Items[i],i+1);
                    int on=0,off=0,added=0,removed=0,missing=0;
                    bool sameMembers=before.Count==after.Count && before.Keys.All(after.ContainsKey);
                    differences.Clear();
                    foreach (string id in target.Items.Union(draft.Items))
                    {
                        AddonLibrary.Pack p;
                        bool exists=managed.TryGetValue(id,out p);
                        string name=exists?p.Name:"缺失 · "+id.Substring(3,8);
                        bool was=draft.Enabled.Contains(id),will=target.Enabled.Contains(id);
                        int oldPos,newPos;
                        string left=before.TryGetValue(id,out oldPos)?oldPos+(was?"  启用":"  禁用"):"未加入";
                        string right=after.TryGetValue(id,out newPos)?newPos+(will?"  启用":"  禁用"):"未加入";
                        string change="";
                        if (oldPos==0) { added++; change="加入"; }
                        if (newPos==0) { removed++; change="移出"; }
                        if (was!=will)
                        {
                            if (will) on++; else off++;
                            change+=(change.Length==0?"":"并")+(will?"启用":"禁用");
                        }
                        else if (sameMembers && oldPos!=newPos) change="顺序改变";
                        if (!exists && newPos!=0) { missing++; change="资源缺失"; }
                        differences.Add(new ListViewItem(new[]{name,left,right,change}) { Name=id });
                    }
                    bool orderOnly=on+off+added+removed==0 && !draft.Items.SequenceEqual(target.Items);
                    summary.Text=orderOnly?"仅排列顺序不同":on+off+added+removed==0?"搭配相同":
                        "加入 "+added+"    移出 "+removed+"    启用 "+on+"    禁用 "+off;
                    var issues=target.Problems(rows);
                    note.Text=issues.Count>0 ? "应用前需处理："+issues[0] : missing>0 ? "缺少 "+missing+" 个未启用的美化包。" : "载入目标：当前方案「"+draft.Name+"」";
                    restore.Enabled=orderOnly || on+off+added+removed>0;
                    filterRows();
                };
                search.TextChanged+=delegate { filterRows(); };
                only.CheckedChanged+=delegate { filterRows(); };
                source.Enabled=only.Enabled=search.Enabled=candidates.Count>0;
                if (candidates.Count>0)
                    source.SelectedIndex=history?0:Math.Max(0,candidates.FindIndex(x=>x.Name!=draft.Name));
                owner.ThemeDialog(dialog);
                if (dialog.ShowDialog(owner)!=DialogResult.OK || source.SelectedIndex<0 || !Discard()) return;
                draft=candidates[source.SelectedIndex].Copy(draft.Name);
                rendering=true; filter.Clear(); query.Clear(); category.SelectedIndex=0; rendering=false;
                if (compact) { tabs.SetSelectedSilent(1); Layout(); }
                Render();
            }
        }
    }
}
