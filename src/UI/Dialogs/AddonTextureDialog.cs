using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

internal static class AddonTextures
{
    static readonly Regex Supported=new Regex(@"^materials\\.+\.(vtf|png|jpe?g)$",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Auxiliary=new Regex(@"(_n|_m|_normal|_bump|_mask|_spec|_phong|_ao|_warp|_envmap|normal|bump|lightwarp)\.",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static bool HasImages(AddonLibrary.Pack pack)
    {
        foreach (var path in pack.Files) if (Supported.IsMatch(path)) return true;
        return false;
    }

    internal static List<string> Files(AddonLibrary.Pack pack)
    {
        var primary=new List<string>(); var extra=new List<string>();
        foreach (var path in pack.Files)
            if (Supported.IsMatch(path)) (Auxiliary.IsMatch(path) ? extra : primary).Add(path);
        primary.Sort(StringComparer.OrdinalIgnoreCase); extra.Sort(StringComparer.OrdinalIgnoreCase);
        primary.AddRange(extra); return primary;
    }

    internal static Bitmap Read(AddonModel assets,string key,bool alpha)
    {
        if (!Supported.IsMatch(key)) throw new InvalidDataException("不支持的贴图类型。");
        if (key.EndsWith(".vtf",StringComparison.OrdinalIgnoreCase))
        {
            int budget=768*768;
            using (var stream=assets.Open(key,AddonLibrary.MaxFile))
                return SourceTexture.Read(stream,ref budget).Preview(alpha);
        }
        using (var stream=assets.Open(key,16*1024*1024))
        using (var source=Image.FromStream(stream,false,false))
        {
            if ((source.RawFormat.Guid!=ImageFormat.Png.Guid && source.RawFormat.Guid!=ImageFormat.Jpeg.Guid) ||
                (long)source.Width*source.Height>16777216 || Math.Max(source.Width,source.Height)>8192)
                throw new InvalidDataException("图片格式或尺寸超出预览范围。");
            double ratio=Math.Min(1,1024.0/Math.Max(source.Width,source.Height));
            return new Bitmap(source,Math.Max(1,(int)(ratio*source.Width)),Math.Max(1,(int)(ratio*source.Height)));
        }
    }
}

public partial class MainForm
{
    void ShowAddonTextures(Form owner,AddonLibrary.Pack pack)
    {
        var files=AddonTextures.Files(pack);
        if (files.Count==0) return;
        var assets=new AddonModel(pack,CancellationToken.None);
        using (var form=AddonWindow("贴图预览 · "+pack.Name,714,496))
        using (var tip=new ToolTip())
        using (var delay=new System.Windows.Forms.Timer { Interval=90 })
        {
            var search=new TextBox { Left=66, Top=16, Width=182, AccessibleName="搜索贴图" };
            var list=new BufferedListView { Left=16, Top=52, Width=232, Height=384, View=View.Details, MultiSelect=false,
                FullRowSelect=true, HideSelection=false, ShowItemToolTips=true, HeaderStyle=ColumnHeaderStyle.None };
            list.Columns.Add("文件名",208);
            var path=new Label { Left=262, Top=17, Width=436, Height=26, AutoEllipsis=true, UseMnemonic=false };
            var image=new PictureBox { Left=262, Top=52, Width=436, Height=384, SizeMode=PictureBoxSizeMode.Zoom, BackColor=Color.FromArgb(58,65,77) };
            var count=new Label { Left=16, Top=458, Width=232, Height=25 };
            var alpha=new ThemedCheckBox { Left=262, Top=453, Width=130, Height=28, Text="显示透明通道" };
            var close=new Button { Left=606, Top=450, Width=92, Height=32, Text="关闭", DialogResult=DialogResult.Cancel };
            form.Controls.AddRange(new Control[] { new Label { Text="搜索",Left=16,Top=18,Width=48 },search,list,path,image,count,alpha,close });
            form.CancelButton=close;
            int revision=0;
            bool working=false,queued=false;
            Action clear=delegate { var old=image.Image; image.Image=null; if (old!=null) old.Dispose(); };
            Action queue=delegate {
                revision++; delay.Stop(); clear();
                string key=list.SelectedItems.Count==0 ? null : (string)list.SelectedItems[0].Tag;
                alpha.Enabled=key!=null && key.EndsWith(".vtf",StringComparison.OrdinalIgnoreCase);
                path.Text=key==null ? "" : key.Substring(10);
                tip.SetToolTip(path,key ?? "");
                queued=key!=null;
                if (queued) delay.Start();
            };
            delay.Tick+=delegate {
                if (working) return;
                delay.Stop();
                if (!queued || list.SelectedItems.Count==0) return;
                working=true; queued=false;
                string key=(string)list.SelectedItems[0].Tag;
                int job=revision; bool transparency=alpha.Checked;
                ThreadPool.QueueUserWorkItem(delegate {
                    Bitmap result=null; string error=null;
                    try { lock (AddonModel.Gate) result=AddonTextures.Read(assets,key,transparency); }
                    catch (Exception ex) { error=ex.Message; }
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate {
                            working=false;
                            if (form.IsDisposed || revision!=job) { if (result!=null) result.Dispose(); return; }
                            if (result==null) { path.Text="无法预览："+error; return; }
                            image.Image=result;
                        });
                    }
                    catch (InvalidOperationException) { if (result!=null) result.Dispose(); }
                });
            };
            Action filter=delegate {
                string term=search.Text.Trim();
                list.BeginUpdate();
                try
                {
                    list.Items.Clear();
                    foreach (string key in files)
                        if (key.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0)
                            list.Items.Add(new ListViewItem(Path.GetFileName(key)) { Tag=key, ToolTipText=key });
                    count.Text=list.Items.Count==0 ? "没有匹配的贴图" : list.Items.Count+" / "+files.Count+" 张";
                    if (list.Items.Count>0) { list.Items[0].Selected=true; list.Items[0].Focused=true; }
                }
                finally { list.EndUpdate(); }
                queue();
            };
            search.TextChanged+=delegate { filter(); };
            list.SelectedIndexChanged+=delegate { queue(); };
            alpha.CheckedChanged+=delegate { queue(); };
            form.Shown+=delegate { filter(); };
            try { ThemeDialog(form); form.ShowDialog(owner); }
            finally { revision++; delay.Stop(); clear(); }
        }
    }
}
