using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    static string ReadMioWorkshopList()
    {
        string url = MioWorkshop.ManifestUrl;
        Func<string,string,bool> same = (initial,target)=>initial==url && target==url;
        for (int attempt=0; ; attempt++)
        {
            try
            {
                byte[] bytes = StreamHttpBytesCore(url,8000,"RXToolbox/"+AppInfo.APP_VERSION_NUM,attempt==0,128*1024,same);
                return new UTF8Encoding(false,true).GetString(bytes);
            }
            catch (System.Net.WebException ex)
            {
                if (attempt!=0 || ex.Status==System.Net.WebExceptionStatus.ProtocolError) throw;
            }
        }
    }

    void ShowMioResources(string game)
    {
        using (var dialog=AddonWindow("MIO 工坊资源检查",770,478))
        using (var cancel=new CancellationTokenSource())
        using (var tip=new ToolTip())
        {
            var token=cancel.Token;
            var heading=new Label { Left=18,Top=14,Width=510,Height=28,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false };
            var issues=new CheckBox { Text="仅看需检查项",Left=532,Top=14,Width=122,Height=28 };
            var refresh=new Button { Text="重新检查",Left=656,Top=12,Width=96,Height=32 };
            var list=new BufferedListView { Left=18,Top=56,Width=734,Height=298,View=View.Details,FullRowSelect=true,
                MultiSelect=false,HideSelection=false,ShowItemToolTips=true,HeaderStyle=ColumnHeaderStyle.Nonclickable,AccessibleName="MIO 资源清单" };
            list.Columns.Add("检查结果",180);
            list.Columns.Add("资源名称",386);
            list.Columns.Add("工坊 ID",136);
            var note=new Label { Left=18,Top=364,Width=734,Height=48,AutoEllipsis=true,UseMnemonic=false };
            var copy=new Button { Text="复制需检查清单",Left=18,Top=422,Width=150,Height=36,Enabled=false };
            var open=new Button { Text="打开 Steam 工坊页",Left=448,Top=422,Width=178,Height=36,Enabled=false };
            var close=new Button { Text="关闭",Left=638,Top=422,Width=114,Height=36,DialogResult=DialogResult.Cancel };
            dialog.Controls.AddRange(new Control[]{ heading,issues,refresh,list,note,copy,open,close });
            dialog.CancelButton=close;
            tip.SetToolTip(heading,MioWorkshop.ManifestUrl);
            var entries=new List<MioWorkshop.Entry>();
            Action render=delegate {
                open.Enabled=false;
                list.BeginUpdate();
                try
                {
                    list.Items.Clear();
                    foreach (var entry in entries)
                    {
                        if (issues.Checked && entry.Found) continue;
                        var row=new ListViewItem(new[]{ entry.Detail,entry.Title,entry.Id }) {
                            Tag=entry,ToolTipText=entry.Title+"\r\n"+entry.Detail };
                        if (!entry.Found) row.ForeColor=ThemePalette.Warning;
                        list.Items.Add(row);
                    }
                }
                finally { list.EndUpdate(); }
            };
            issues.CheckedChanged+=delegate { render(); };
            list.SelectedIndexChanged+=delegate { open.Enabled=list.SelectedItems.Count==1; };
            open.Click+=delegate {
                if (list.SelectedItems.Count!=1) return;
                var current=(MioWorkshop.Entry)list.SelectedItems[0].Tag;
                if (!TryOpenHttpUrl(current.Link)) toast.ShowText("无法打开浏览器，请检查默认浏览器设置");
            };
            list.DoubleClick+=delegate { if (open.Enabled) open.PerformClick(); };
            copy.Click+=delegate {
                string report=MioWorkshop.IssueReport(entries);
                if (report.Length>0) CopyToClipboard("需检查的工坊资源",report);
            };
            Action scan=delegate {
                refresh.Enabled=issues.Enabled=copy.Enabled=false;
                entries.Clear(); render();
                heading.Text="正在读取 MIO 资源清单并核对本地文件…";
                note.Text="仅在打开或重新检查时访问服务器的公开工坊清单，不上传文件信息，不自动订阅或更改插件。";
                ThreadPool.QueueUserWorkItem(delegate {
                    string failure=null, directory=game;
                    List<MioWorkshop.Entry> result=null;
                    try
                    {
                        if (string.IsNullOrEmpty(directory))
                        {
                            var games=AddonLibrary.FindGames();
                            if (games.Count!=1) throw new IOException("请在美化管理中选择游戏目录，然后从「更多」打开资源检查。");
                            directory=games[0];
                        }
                        var library=new AddonLibrary(directory);
                        result=MioWorkshop.Parse(ReadMioWorkshopList());
                        if (token.IsCancellationRequested) return;
                        MioWorkshop.Check(result,library,()=>token.IsCancellationRequested);
                    }
                    catch (Exception ex) { failure=ex.Message; }
                    if (token.IsCancellationRequested) return;
                    SafeBeginInvoke(delegate {
                        if (token.IsCancellationRequested || dialog.IsDisposed) return;
                        refresh.Enabled=true;
                        if (failure!=null)
                        {
                            heading.Text="检查未完成";
                            note.Text=failure;
                            tip.SetToolTip(note,failure);
                            return;
                        }
                        entries=result;
                        int missing=entries.FindAll(x=>!x.Found).Count;
                        if (missing==0) issues.Checked=false;
                        copy.Enabled=issues.Enabled=missing>0;
                        heading.Text="共 "+entries.Count+" 项    ·    未见异常 "+(entries.Count-missing)+" 项    ·    需检查 "+missing+" 项";
                        note.Text="游戏目录  "+directory+"\r\n核对 ID、GMA 目录、长度及 Steam 本地更新记录。未验证游戏挂载状态或文件内容。";
                        tip.SetToolTip(note,note.Text);
                        render();
                    });
                });
            };
            refresh.Click+=delegate { scan(); };
            dialog.Shown+=delegate { scan(); };
            ThemeDialog(dialog);
            try { dialog.ShowDialog(this); }
            finally { cancel.Cancel(); }
        }
    }
}
