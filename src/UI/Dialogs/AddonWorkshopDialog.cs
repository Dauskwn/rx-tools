using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using WorkshopItem = AddonLibrary.WorkshopItem;

public partial class MainForm
{
    sealed partial class AddonPage
    {
        void BrowseWorkshop()
        {
            if (busy || store==null || inBin) return;
            var source=store;
            using (var dialog=owner.AddonWindow("创意工坊 · 本地文件",776,480))
            {
                var label=LabelFor("名称、ID 或链接"); label.SetBounds(16,12,124,28);
                var search=new TextBox { Left=142,Top=14,Width=332,AccessibleName=label.Text };
                var origin=Combo("文件来源"); origin.SetBounds(484,14,130,28);
                origin.Items.AddRange(new[]{"全部来源","工坊目录","旧版工坊","游戏缓存","本地插件"}); origin.SelectedIndex=0;
                var kind=Combo("资源类型"); kind.SetBounds(624,14,136,28);
                kind.Items.AddRange(new[]{"全部资源","可导入","模型","材质","音频"}); kind.SelectedIndex=0;
                var list=new BufferedListView { Left=16,Top=52,Width=744,Height=292,View=View.Details,FullRowSelect=true,
                    MultiSelect=false,HideSelection=false,HeaderStyle=ColumnHeaderStyle.Nonclickable,AccessibleName="本地工坊文件" };
                list.Columns.Add("文件标题",265); list.Columns.Add("工坊 ID",115); list.Columns.Add("来源",84);
                list.Columns.Add("静态资源",161); list.Columns.Add("资源大小",91,HorizontalAlignment.Right);
                var summary=LabelFor("正在读取 GMA 清单…"); summary.SetBounds(16,349,744,30);
                const string normal="副本默认禁用，不跟随工坊更新；原件仍可能由游戏加载。旧版工坊需要 7-Zip。";
                var note=LabelFor(normal);
                note.SetBounds(16,379,744,32);
                var copy=new Button { Text="导入静态副本",Enabled=false,Left=514,Top=430,Width=138,Height=34,DialogResult=DialogResult.OK };
                var cancel=new Button { Text="取消",Left=662,Top=430,Width=98,Height=34,DialogResult=DialogResult.Cancel };
                dialog.Controls.AddRange(new Control[]{label,search,origin,kind,list,summary,note,copy,cancel});
                dialog.CancelButton=cancel; dialog.ActiveControl=search;
                var items=new List<WorkshopItem>();
                WorkshopItem selected=null;
                bool loaded=false;
                Action sync=delegate {
                    selected=list.SelectedItems.Count==1 ? (WorkshopItem)list.SelectedItems[0].Tag : null;
                    copy.Enabled=selected!=null && selected.Problem==null;
                    note.Text=selected!=null && selected.Excluded.Scripts+selected.Excluded.Dependencies>0 ?
                        "将跳过脚本或程序 "+selected.Excluded.Scripts+" 项、配套资源 "+selected.Excluded.Dependencies+" 项。部分效果可能不完整，原件仍可能加载。" : normal;
                    if (selected==null)
                        summary.Text=items.Count==0 ? "未找到本地 GMA，可直接导入已下载的 .gma 文件。" :
                            list.Items.Count==0 ? "本地没有匹配项" : "显示 "+list.Items.Count+" / "+items.Count+" 个文件";
                    else summary.Text=selected.Problem ?? ("模型 "+selected.Models+"    材质 "+selected.Materials+"    音频 "+selected.Sounds+
                        "    跳过其他文件 "+selected.Other+"    预计占用 "+SizeOf(selected.Bytes));
                    tips.SetToolTip(summary,selected==null ? summary.Text : selected.Title+"\r\n"+summary.Text);
                };
                Action render=delegate {
                    if (!loaded) return;
                    string term=search.Text.Trim();
                    list.BeginUpdate();
                    try
                    {
                        list.Items.Clear();
                        foreach (var item in items)
                        {
                            if (!item.Matches(term) || (origin.SelectedIndex!=0 && item.Origin!=origin.Text)) continue;
                            if ((kind.SelectedIndex==1 && item.Problem!=null) || (kind.SelectedIndex==2 && item.Models==0) ||
                                (kind.SelectedIndex==3 && item.Materials==0) || (kind.SelectedIndex==4 && item.Sounds==0)) continue;
                            list.Items.Add(new ListViewItem(new[]{item.Title,item.Id,item.Origin,item.Problem ?? item.Types,
                                item.Bytes==0 ? "-" : SizeOf(item.Bytes)}) { Tag=item });
                        }
                    }
                    finally { list.EndUpdate(); }
                    sync();
                };
                search.TextChanged+=delegate { render(); };
                origin.SelectedIndexChanged+=delegate { render(); };
                kind.SelectedIndexChanged+=delegate { render(); };
                list.SelectedIndexChanged+=delegate { sync(); };
                var cancelScan=new CancellationTokenSource();
                var token=cancelScan.Token;
                dialog.Shown+=delegate {
                    ThreadPool.QueueUserWorkItem(delegate {
                        List<WorkshopItem> result=null;
                        string error=null;
                        try { result=source.Workshop(()=>token.IsCancellationRequested); }
                        catch (Exception ex) { error=ex.Message; }
                        owner.SafeBeginInvoke(delegate {
                            if (token.IsCancellationRequested || dialog.IsDisposed) return;
                            if (error!=null) { summary.Text="无法读取本地工坊："+error; return; }
                            items=result; loaded=true; render();
                        });
                    });
                };
                owner.ThemeDialog(dialog);
                try
                {
                    if (dialog.ShowDialog(owner)==DialogResult.OK && selected!=null && selected.Problem==null)
                        Reload(new[]{selected.FileName},null);
                }
                finally { cancelScan.Cancel(); cancelScan.Dispose(); tips.SetToolTip(summary,null); }
            }
        }
    }
}
