using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    Form AddonWindow(string title, int width, int height)
    {
        return new Form { Text = title, Font = Font, ClientSize = new Size(width,height),
            AutoScaleMode = AutoScaleMode.None, FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MaximizeBox = false, MinimizeBox = false };
    }

    bool ShowAddonNotice(IWin32Window owner, bool first)
    {
        using (var form = AddonWindow("美化管理 · 使用须知与免责声明", 560, 340))
        using (var timer = new System.Windows.Forms.Timer { Interval = 100 })
        {
            var cancel = new Button { Text = first ? "取消" : "关闭", Left = 436, Top = 288, Width = 104, Height = 34, DialogResult = DialogResult.Cancel };
            var confirm = new Button { Text = "我已知晓（5 秒）", Left = 270, Top = 288, Width = 156, Height = 34,
                ForeColor = ThemePalette.Danger, Enabled = false, Visible = first };
            var text = new Label { Left = 20, Top = 18, Width = 520, Height = 260, Text =
                "Mio 服禁止通过美化包获得不正当优势，包括但不限于：\r\n\r\n" +
                "• 用纯色角色区分阵营\r\n• 高亮物品，方便辨认高价值物品\r\n• 消除脚步声\r\n" +
                "• 替换服规禁止美化的角色，例如人事主管\r\n• 使用非单纯改色的瞄具美化包\r\n\r\n" +
                "工具箱只管理本地文件，无法判断美化效果是否符合服规。\r\n请以服务器最新规定为准，使用前自行核实，违规后果由使用者承担。" };
            form.Controls.AddRange(new Control[] { text, cancel, confirm });
            form.CancelButton = cancel;
            form.ActiveControl = cancel;
            ThemeDialog(form);
            if (first)
            {
                // 只累计须知显示在前台的时间。禁用期间也保留警示色和可读的秒数。
                var reading = new System.Diagnostics.Stopwatch();
                confirm.Paint += delegate(object sender, PaintEventArgs e) {
                    if (confirm.Enabled) return;
                    e.Graphics.Clear(confirm.BackColor);
                    using (var border = new Pen(confirm.FlatAppearance.BorderColor))
                        e.Graphics.DrawRectangle(border, 0, 0, confirm.Width - 1, confirm.Height - 1);
                    TextRenderer.DrawText(e.Graphics, confirm.Text, confirm.Font, confirm.ClientRectangle, confirm.ForeColor,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                };
                timer.Tick += delegate {
                    int left = 5 - (int)(reading.ElapsedMilliseconds / 1000);
                    if (left > 0) { confirm.Text = "我已知晓（" + left + " 秒）"; return; }
                    timer.Stop(); reading.Stop();
                    confirm.Text = "我已知晓";
                    confirm.DialogResult = DialogResult.OK;
                    confirm.Enabled = true;
                };
                form.Shown += delegate {
                    Action resume = delegate { if (!confirm.Enabled) { reading.Start(); timer.Start(); } };
                    form.Activated += delegate { resume(); };
                    form.Deactivate += delegate { reading.Stop(); timer.Stop(); };
                    if (Form.ActiveForm == form) resume();
                };
            }
            return form.ShowDialog(owner) == DialogResult.OK;
        }
    }

    readonly Panel addonHost = new Panel();
    bool PrepareAddonPage()
    {
        if (addonHost.Controls.Count != 0) return true;
        string ack = Path.Combine(paths.Root,"addon-notice.txt");
        if (!AddonLibrary.Accepted(ack))
        {
            if (!Visible)
            {
                Shown += delegate { BeginInvoke((MethodInvoker)delegate { SwitchNavPage("addons"); }); };
                return false;
            }
            if (!ShowAddonNotice(this,true)) return false;
            if (!TextFile.AtomicWriteText(ack,AddonLibrary.Notice)) toast.ShowText("无法保存确认记录，下次打开会再次提示");
        }
        new AddonPage(this,addonHost);
        CaptureOrigColorsTree(addonHost);
        ThemeControlTree(addonHost);
        return true;
    }

    void ShowAddonDetails(AddonLibrary library,AddonLibrary.Pack p)
    {
        try
        {
            string notes = library.Notes(p);
            using (var info = AddonWindow("美化包详情",572,382))
            {
                var report = new TextBox { Left = 16, Top = 16, Width = 540, Height = 306, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };
                report.Text = p.Summary + "\r\n" + p.Dir + "\r\n共 " + p.Files.Count + " 个文件，共享相同资源 " + p.Shared + " 项\r\n\r\n" +
                    (p.Overlap.Count == 0 ? "" : "与以下已启用包存在内容不同的同名文件：\r\n" + String.Join("\r\n",p.Overlap) + "\r\n\r\n") +
                    "作者说明\r\n" + (notes.Length > 0 ? notes : "暂无文字说明");
                var ok = new Button { Text = "关闭", Left = 458, Top = 334, Width = 98, Height = 32, DialogResult = DialogResult.Cancel };
                info.Controls.AddRange(new Control[] { report,ok }); info.CancelButton = ok;
                var models = new AddonModel(p,CancellationToken.None).Models;
                if (models.Count > 0)
                {
                    var view = new Button { Text = "模型预览（" + models.Count + "）", Left = 16, Top = 334, Width = 154, Height = 32 };
                    view.Click += delegate { ShowAddonModel(info,p,models); };
                    info.Controls.Add(view);
                }
                var tracks = AddonAudio.Tracks(p);
                if (tracks.Count > 0)
                {
                    var preview = new Button { Text = "试听音频（" + tracks.Count + "）", Left = models.Count > 0 ? 178 : 16, Top = 334, Width = 162, Height = 32 };
                    preview.Click += delegate { ShowAddonAudio(info,p,tracks); };
                    info.Controls.Add(preview);
                }
                if (AddonTextures.HasImages(p))
                {
                    int left=16+(models.Count>0 ? 162 : 0)+(tracks.Count>0 ? 170 : 0);
                    var texture=new Button { Text="贴图预览", Left=left, Top=334, Width=102, Height=32 };
                    texture.Click+=delegate { ShowAddonTextures(info,p); };
                    info.Controls.Add(texture);
                }
                ThemeDialog(info); info.ShowDialog(this);
            }
        }
        catch (Exception ex) { MessageBox.Show(this,ex.Message,"读取详情失败"); }
    }
}
