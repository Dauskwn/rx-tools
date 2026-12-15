using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    sealed partial class AddonPage
    {
        void ReadInBackground<T>(string progress,Func<T> read,Action<T> done)
        {
            if (busy) return;
            busy=true; Sync(); status.Text=progress;
            ThreadPool.QueueUserWorkItem(delegate {
                T value=default(T); string error=null;
                try { value=read(); } catch (Exception ex) { error=ex.Message; }
                owner.SafeBeginInvoke(delegate {
                    if (host.IsDisposed) return;
                    busy=false; RefreshStates();
                    if (error!=null) { Warn(error); return; }
                    try { done(value); } catch (Exception ex) { Warn(ex.Message); }
                });
            });
        }

        const string ManifestFilter="RX 方案清单（不含资源文件）|*.rxplan";
        void ExportPlan()
        {
            using (var dialog=new SaveFileDialog { Filter=ManifestFilter,FileName="美化方案.rxplan",Title="导出当前草稿 · 仅包含名称、顺序、勾选状态、工坊编号和摘要" })
            {
                if (dialog.ShowDialog(owner)!=DialogResult.OK) return;
                string path=dialog.FileName;
                if (!path.EndsWith(".rxplan",StringComparison.OrdinalIgnoreCase)) { Warn("扩展名应为 .rxplan。"); return; }
                ReadInBackground("正在计算资源摘要…",delegate {
                    string text;
                    using (store.LockLibrary()) text=store.ExportManifest(draft,rows);
                    if (!TextFile.AtomicWriteText(path,text)) throw new IOException("无法写入方案清单。");
                    return path;
                },saved=>status.Text="已导出清单（不含资源）："+Path.GetFileName(saved));
            }
        }

        void ImportPlan()
        {
            using (var dialog=new OpenFileDialog { Filter=ManifestFilter,Title="载入清单到当前草稿" })
            {
                if (dialog.ShowDialog(owner)!=DialogResult.OK) return;
                string path=dialog.FileName;
                ReadInBackground("正在匹配本地资源…",delegate {
                    using (store.LockLibrary()) return store.ImportManifest(path);
                },delegate(AddonLibrary.Manifest manifest) {
                    if (manifest.Missing.Count>0)
                    {
                        Warn("整份清单未载入，当前草稿已保留。清单不含资源，需先处理以下 "+manifest.Missing.Count+" 项：\r\n"+
                            String.Join("\r\n",manifest.Missing.Take(10).Select(x=>x.Substring(0,Math.Min(x.Length,100))))+
                            (manifest.Missing.Count>10?"\r\n仅显示前 10 项。":"")); return;
                    }
                    var plan=manifest.Plan;
                    if (!Confirm("用「"+plan.Name+"」的 "+plan.Items.Count+" 项（勾选 "+plan.Enabled.Count+" 项）替换「"+draft.Name+"」的草稿？\r\n未保存的编辑将被覆盖，点击应用后才生效。")) return;
                    draft=plan.Copy(draft.Name);
                    rendering=true; query.Clear(); filter.Clear(); category.SelectedIndex=0; rendering=false;
                    if (compact) { tabs.SetSelectedSilent(1); Layout(); }
                    Render();
                });
            }
        }

        void FillPlans()
        {
            plans.Items.Clear();
            foreach (var item in book.All.OrderByDescending(x=>book.Favorites.Contains(x.Name)))
            {
                int index=plans.Items.Add(new PlanChoice { Name=item.Name,Favorite=book.Favorites.Contains(item.Name) });
                if (item.Name==draft.Name) plans.SelectedIndex=index;
            }
        }

        sealed class PlanChoice
        {
            internal string Name;
            internal bool Favorite;
            public override string ToString() { return (Favorite?"★ ":"")+Name; }
        }
    }
}
