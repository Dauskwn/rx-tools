using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

public partial class MainForm
{
    sealed partial class AddonPage
    {
        string PackState(AddonLibrary.Pack p)
        {
            if (!p.Managed) return "未托管";
            return draft.Includes(p) ? "已勾选" : "未勾选";
        }

        void CompareFiles(Form parent,List<AddonLibrary.Comparison> pairs,List<string> lost)
        {
            if (pairs.Count==0) return;
            using (var dialog=owner.AddonWindow("冲突与共享文件",744,468))
            {
                var pair=Combo("对比的美化包"); pair.SetBounds(16,14,712,28);
                foreach (var entry in pairs)
                {
                    int count; entry.First.Clashes.TryGetValue(entry.Second.Id,out count);
                    pair.Items.Add((count>0 ? "冲突 "+count : "共享")+"    A："+entry.First.Name+"    B："+entry.Second.Name);
                }
                var a=LabelFor(""); a.SetBounds(16,46,712,24);
                var b=LabelFor(""); b.SetBounds(16,70,712,24);
                var kind=Combo("文件关系"); kind.SetBounds(16,104,228,28);
                var label=LabelFor("搜索路径"); label.SetBounds(260,102,74,28);
                var search=new TextBox { Left=336,Top=104,Width=392,AccessibleName=label.Text };
                var report=new TextBox { Left=16,Top=144,Width=712,Height=256,Multiline=true,ReadOnly=true,
                    WordWrap=false,ScrollBars=ScrollBars.Both,AccessibleName="资源路径" };
                var summary=LabelFor(""); summary.SetBounds(16,416,458,34);
                var combine=new Button { Text="局部覆盖…",Left=482,Top=416,Width=132,Height=34,Visible=parent==owner };
                AddonLibrary.Mix mix=null;
                combine.Click+=delegate {
                    mix=ChooseMix(dialog,pairs[pair.SelectedIndex]);
                    if (mix!=null) dialog.DialogResult=DialogResult.OK;
                };
                var close=new Button { Text="关闭",Left=624,Top=416,Width=104,Height=34,DialogResult=DialogResult.Cancel };
                dialog.Controls.AddRange(new Control[]{pair,a,b,kind,label,search,report,summary,combine,close});
                dialog.CancelButton=close;
                List<string>[] paths=null;
                Action refresh=delegate {
                    int k=kind.SelectedIndex;
                    if (k<0) return;
                    var source=k==4 ? lost : paths[k];
                    string term=search.Text.Trim().Replace('/','\\');
                    var hits=source.Where(x=>x.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
                    report.Text=String.Join("\r\n",hits);
                    summary.Text=(hits.Length==0 ? "无匹配文件" : "显示 "+hits.Length+" / "+source.Count+" 个文件")+
                        (k==4 ? "    整个搭配切换后不再提供的路径" : "");
                };
                kind.SelectedIndexChanged+=delegate { refresh(); };
                search.TextChanged+=delegate { refresh(); };
                pair.SelectedIndexChanged+=delegate {
                    var current=pairs[pair.SelectedIndex];
                    combine.Enabled=current.First.Managed && current.Second.Managed;
                    a.Text="A   ["+PackState(current.First)+"]   "+current.First.Name;
                    b.Text="B   ["+PackState(current.Second)+"]   "+current.Second.Name;
                    paths=current.Paths();
                    kind.Items.Clear();
                    string[] labels={"内容冲突","相同可共享","仅 A 提供","仅 B 提供"};
                    for (int i=0;i<paths.Length;i++) kind.Items.Add(labels[i]+"（"+paths[i].Count+"）");
                    if (lost!=null && lost.Count>0) kind.Items.Add("切换后缺少（"+lost.Count+"）");
                    kind.SelectedIndex=paths[0].Count>0 ? 0 : 1;
                };
                pair.SelectedIndex=0;
                owner.ThemeDialog(dialog);
                if (dialog.ShowDialog(parent)==DialogResult.OK && mix!=null) Reload(null,null,mix);
            }
        }
    }
}
