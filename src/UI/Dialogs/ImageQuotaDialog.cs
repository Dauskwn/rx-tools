using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

internal static class ImageQuotaDialog
{
    sealed class QuotaRow
    {
        internal string Url;
        internal long SizeBytes;
        internal string Timestamp;
        internal string DeleteToken;
        internal bool InCloudRecent;
        internal readonly List<string> CardTitles = new List<string>();
    }

    static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "-";
        if (bytes >= 1024L * 1024L) return string.Format(CultureInfo.InvariantCulture, "{0:0.00} MB", bytes / 1048576.0);
        return Math.Max(1L, bytes / 1024L) + " KB";
    }

    static string FormatBeijingTime(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "-";
        DateTime dt;
        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
        {
            return dt.AddHours(8).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
        return raw;
    }

    static string BuildRowStatus(QuotaRow row)
    {
        string cardPart = row.CardTitles.Count > 0
            ? ("卡片：" + string.Join("、", row.CardTitles.ToArray()))
            : (row.InCloudRecent ? "云端记录（未关联卡片）" : "本机历史凭证");
        string delPart = !string.IsNullOrEmpty(row.DeleteToken) ? "可销毁" : "无本机凭证";
        return delPart + " · " + cardPart;
    }

    internal static void Show(
        IWin32Window owner,
        AppPaths paths,
        ImageStore imageStore,
        CustomStore cardStore,
        Func<string, float, FontStyle, Font> font,
        Action<Form> applyTheme,
        Action onCardsChanged)
    {
        if (paths == null || imageStore == null) return;

        using (var form = new Form())
        {
            form.AutoScaleMode = AutoScaleMode.None;
            form.Text = "RX 图床配额管理 · 查看用量与删除原图";
            form.StartPosition = FormStartPosition.CenterParent;
            form.FormBorderStyle = FormBorderStyle.Sizable;
            form.MinimizeBox = false;
            form.ShowInTaskbar = false;
            form.BackColor = Color.White;
            form.ClientSize = new Size(760, 480);
            form.MinimumSize = new Size(760, 420);

            Font fBold = font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            Font fBody = font("Microsoft YaHei UI", 9f, FontStyle.Regular);
            Font fSmall = font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);

            var lbSummary = new Label();
            lbSummary.Text = "正在查询当前 IP 配额…";
            lbSummary.Font = fBold;
            lbSummary.SetBounds(16, 14, 620, 24);
            lbSummary.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            form.Controls.Add(lbSummary);

            var btnRefresh = new Button();
            btnRefresh.Text = "刷新";
            btnRefresh.Font = fBody;
            btnRefresh.SetBounds(656, 10, 88, 30);
            btnRefresh.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            form.Controls.Add(btnRefresh);

            var bar = new ProgressBar();
            bar.Minimum = 0;
            bar.Maximum = 1000;
            bar.SetBounds(16, 44, 728, 16);
            bar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            form.Controls.Add(bar);

            var lbHint = new Label();
            lbHint.Text = "配额按公网 IP 统计，列表仅显示本机已知的图片。删除云端原图后，所有引用该图的链接都将失效。";
            lbHint.Font = fSmall;
            lbHint.ForeColor = Color.FromArgb(95, 108, 126);
            lbHint.SetBounds(16, 66, 728, 22);
            lbHint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            form.Controls.Add(lbHint);

            var lv = new BufferedListView();
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.MultiSelect = false;
            lv.HideSelection = false;
            lv.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lv.SetBounds(16, 94, 728, 326);
            lv.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            lv.Columns.Add("状态 / 关联卡片", 220);
            lv.Columns.Add("大小", 78);
            lv.Columns.Add("上传时间 (北京时间)", 142);
            lv.Columns.Add("直链地址", 268);
            form.Controls.Add(lv);

            var lbStatus = new Label();
            lbStatus.Text = "";
            lbStatus.Font = fSmall;
            lbStatus.ForeColor = Color.FromArgb(90, 102, 118);
            lbStatus.SetBounds(16, 434, 240, 26);
            lbStatus.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            form.Controls.Add(lbStatus);

            var btnCopy = new Button();
            btnCopy.Text = "复制直链";
            btnCopy.Font = fBody;
            btnCopy.SetBounds(264, 430, 92, 32);
            btnCopy.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            btnCopy.Enabled = false;
            form.Controls.Add(btnCopy);

            var btnOpen = new Button();
            btnOpen.Text = "浏览器打开";
            btnOpen.Font = fBody;
            btnOpen.SetBounds(362, 430, 102, 32);
            btnOpen.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            btnOpen.Enabled = false;
            form.Controls.Add(btnOpen);

            var btnDelete = new Button();
            btnDelete.Text = "删除云端原图…";
            btnDelete.Font = fBody;
            btnDelete.ForeColor = Color.FromArgb(180, 40, 40);
            btnDelete.SetBounds(470, 430, 174, 32);
            btnDelete.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            btnDelete.Enabled = false;
            form.Controls.Add(btnDelete);

            var btnClose = new Button();
            btnClose.Text = "关闭";
            btnClose.Font = fBody;
            btnClose.SetBounds(652, 430, 92, 32);
            btnClose.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            btnClose.DialogResult = DialogResult.Cancel;
            form.Controls.Add(btnClose);
            form.CancelButton = btnClose;

            var rows = new List<QuotaRow>();
            bool busy = false;
            bool deleting = false;
            form.FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (deleting && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            };
            bool closed = false;
            form.FormClosed += delegate { closed = true; };

            Func<QuotaRow> selectedRow = delegate
            {
                if (lv.SelectedItems.Count == 0) return null;
                return lv.SelectedItems[0].Tag as QuotaRow;
            };

            Action syncButtons = delegate
            {
                QuotaRow r = selectedRow();
                btnCopy.Enabled = !busy && r != null;
                btnOpen.Enabled = !busy && r != null;
                btnDelete.Enabled = !busy && r != null && !string.IsNullOrEmpty(r.DeleteToken);
                btnRefresh.Enabled = !busy;
                btnClose.Enabled = !deleting;
            };

            lv.SelectedIndexChanged += delegate { syncButtons(); };

            Action<ImageHostingService.CfImageQuotaInfo, string> render = delegate(ImageHostingService.CfImageQuotaInfo info, string err)
            {
                rows.Clear();
                var map = new Dictionary<string, QuotaRow>(StringComparer.OrdinalIgnoreCase);

                var recent = new Dictionary<string, ImageHostingService.CfImageQuotaItem>();
                if (info != null)
                    foreach (var item in info.Recent) recent[item.Fingerprint] = item;

                Action<string, string, string> addOrMerge = delegate(string url, string tok, string cardTitle)
                {
                    if (!ImageStore.IsValidRxImageUrl(url)) return;
                    QuotaRow row;
                    if (!map.TryGetValue(url, out row))
                    {
                        row = new QuotaRow { Url = url };
                        ImageHostingService.CfImageQuotaItem item;
                        if (recent.TryGetValue(ImageHostingService.ImageQuotaFingerprint(url), out item))
                        {
                            row.InCloudRecent = true;
                            row.SizeBytes = item.SizeBytes;
                            row.Timestamp = item.Timestamp;
                        }
                        map.Add(url, row);
                        rows.Add(row);
                    }
                    if (!string.IsNullOrEmpty(tok) && string.IsNullOrEmpty(row.DeleteToken)) row.DeleteToken = tok;
                    if (cardTitle != null) row.CardTitles.Add(cardTitle.Length == 0 ? "未命名" : cardTitle);
                };

                if (cardStore != null)
                {
                    for (int i = 0; i < cardStore.Count; i++)
                    {
                        CustomEntry entry = cardStore[i];
                        int k; string u;
                        if (!CustomBody.ParseCustomBody(entry.Body, out k, out u) || k != 2) continue;
                        if (!ImageStore.IsValidRxImageUrl(u)) continue;
                        string tok = CustomBody.ExtractCustomDeleteToken(entry.Body);
                        if (string.IsNullOrEmpty(tok)) tok = imageStore.FindDeleteToken(u);
                        addOrMerge(u, tok, entry.Title ?? "");
                    }
                }

                List<string> savedUrls = imageStore.ListSavedTokenUrls();
                for (int i = 0; i < savedUrls.Count; i++)
                {
                    string u = savedUrls[i];
                    addOrMerge(u, imageStore.FindDeleteToken(u), null);
                }

                lv.BeginUpdate();
                try
                {
                    lv.Items.Clear();
                    for (int i = 0; i < rows.Count; i++)
                    {
                        QuotaRow r = rows[i];
                        var item = new ListViewItem(BuildRowStatus(r));
                        item.SubItems.Add(FormatBytes(r.SizeBytes));
                        item.SubItems.Add(FormatBeijingTime(r.Timestamp));
                        item.SubItems.Add(r.Url);
                        item.Tag = r;
                        lv.Items.Add(item);
                    }
                }
                finally { lv.EndUpdate(); }

                if (info != null)
                {
                    double usedMb = info.IpUsedBytes / 1048576.0;
                    double quotaMb = Math.Max(1.0, info.IpQuotaBytes / 1048576.0);
                    int permille = (int)Math.Max(0, Math.Min(1000, Math.Round(usedMb * 1000.0 / quotaMb)));
                    bar.Value = permille;
                    lbSummary.Text = string.Format(
                        CultureInfo.InvariantCulture,
                        "当前 IP 已用：{0:0.00} MB / {1:0} MB（{2:0.0}%） · 云端共 {3} 张 · 最近上传 {4}",
                        usedMb, quotaMb, permille / 10.0, info.Count, FormatBeijingTime(info.LastTimestamp));
                    lbStatus.Text = rows.Count == 0
                        ? "本机暂无 RX 图床记录。"
                        : ("本机共 " + rows.Count + " 条图片记录。");
                }
                else
                {
                    bar.Value = 0;
                    lbSummary.Text = "配额查询失败：" + (string.IsNullOrEmpty(err) ? "未知错误" : err);
                    lbStatus.Text = rows.Count > 0
                        ? ("仅显示本机记录（" + rows.Count + " 条）。")
                        : "未能连接 RX 图床，请稍后点击刷新重试。";
                }
                if (lv.Items.Count > 0) lv.Items[0].Selected = true;
                syncButtons();
            };

            Action loadQuota = delegate
            {
                if (busy || closed) return;
                busy = true;
                syncButtons();
                lbStatus.Text = "正在查询云端配额…";
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string err;
                    ImageHostingService.CfImageQuotaInfo info = ImageHostingService.FetchCfImageQuota(out err);
                    try
                    {
                        if (!closed && form.IsHandleCreated)
                            form.BeginInvoke(new MethodInvoker(delegate
                            {
                                if (closed || form.IsDisposed) return;
                                busy = false;
                                render(info, err);
                            }));
                    }
                    catch (InvalidOperationException) { }
                });
            };

            btnRefresh.Click += delegate { loadQuota(); };
            btnCopy.Click += delegate
            {
                QuotaRow r = selectedRow();
                if (r == null) return;
                try { Clipboard.SetText(r.Url); lbStatus.Text = "已复制直链。"; }
                catch (Exception ex) { lbStatus.Text = "复制失败：" + ex.Message; }
            };
            btnOpen.Click += delegate
            {
                QuotaRow r = selectedRow();
                if (r == null) return;
                try { using (Process.Start(r.Url)) { } }
                catch (Exception ex) { MessageBox.Show(form, ex.Message, "打开失败"); }
            };
            btnDelete.Click += delegate
            {
                QuotaRow r = selectedRow();
                if (r == null || string.IsNullOrEmpty(r.DeleteToken) || busy) return;

                bool removeLinkedCards = false;
                string warning = "永久删除云端原图后，分享出去的直链也会失效。此操作无法撤销。\r\n" + r.Url;
                using (var confirm = new Form())
                {
                    confirm.Text = "确认删除云端原图";
                    confirm.ClientSize = new Size(500, 210);
                    confirm.Font = fBody;
                    confirm.AutoScaleMode = AutoScaleMode.None;
                    confirm.FormBorderStyle = FormBorderStyle.FixedDialog;
                    confirm.StartPosition = FormStartPosition.CenterParent;
                    confirm.MaximizeBox = confirm.MinimizeBox = false;
                    var notice = new Label { Text = warning, Left = 16, Top = 16, Width = 468, Height = 66 };
                    var linked = new CheckBox { Text = "同时删除本机的 " + r.CardTitles.Count + " 张关联卡片（保留卡片也将无法加载该图）",
                        Left = 16, Top = 84, Width = 468, Height = 48, Visible = r.CardTitles.Count > 0 };
                    var accept = new Button { Text = "永久删除原图", Left = 232, Top = 158, Width = 136, Height = 34, DialogResult = DialogResult.OK };
                    var cancel = new Button { Text = "取消", Left = 380, Top = 158, Width = 104, Height = 34, DialogResult = DialogResult.Cancel };
                    confirm.Controls.AddRange(new Control[] { notice, linked, accept, cancel });
                    confirm.CancelButton = cancel;
                    confirm.ActiveControl = cancel;
                    applyTheme(confirm);
                    if (confirm.ShowDialog(form) != DialogResult.OK) return;
                    removeLinkedCards = linked.Checked;
                }

                deleting = true;
                busy = true;
                syncButtons();
                lbStatus.Text = "正在删除云端原图…";
                string targetUrl = r.Url;
                string delToken = r.DeleteToken;

                ThreadPool.QueueUserWorkItem(delegate
                {
                    long refunded, used, quota;
                    bool absent, pending;
                    string err;
                    bool ok;
                    try
                    {
                        ok = ImageHostingService.DeleteCfImageRemote(
                            targetUrl, delToken, out refunded, out used, out quota, out absent, out pending, out err);
                    }
                    catch (Exception ex) { ok = false; pending = false; err = ex.Message; }
                    try
                    {
                        if (!closed && form.IsHandleCreated)
                            form.BeginInvoke(new MethodInvoker(delegate
                            {
                                if (closed || form.IsDisposed) return;
                                busy = deleting = false;
                                if (!ok)
                                {
                                    syncButtons();
                                    MessageBox.Show(form, "云端删除失败：" + err, "销毁失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                    return;
                                }

                                imageStore.ForgetDeleteToken(targetUrl);
                                try { File.Delete(paths.GetRemoteCachePath(targetUrl)); }
                                catch (IOException) { }
                                catch (UnauthorizedAccessException) { }

                                if (removeLinkedCards && cardStore != null)
                                {
                                    if (!cardStore.RemoveRxImageCards(targetUrl))
                                        MessageBox.Show(form, "云端原图已删除，本地卡片保存失败，关联卡片仍保留。", "请检查卡片目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                    else if (onCardsChanged != null) onCardsChanged();
                                }
                                if (pending)
                                    MessageBox.Show(form, "原图已删除，配额仍待核对，请稍后刷新。", "RX 图床");
                                loadQuota();
                            }));
                    }
                    catch (InvalidOperationException) { }
                });
            };

            applyTheme(form);
            form.Shown += delegate { loadQuota(); };
            form.ShowDialog(owner);
        }
    }
}
