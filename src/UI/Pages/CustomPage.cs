using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal sealed class CustomPage
{
    sealed class CardPanel : Panel
    {
        internal TextBox Search;
        internal Button NewText;
        internal Button Undo;
        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (keys == (Keys.Control | Keys.F)) { Search.Focus(); Search.SelectAll(); return true; }
            if (keys == (Keys.Control | Keys.N)) { NewText.PerformClick(); return true; }
            if (keys == (Keys.Control | Keys.Z) && Undo.Visible && !Search.Focused) { Undo.PerformClick(); return true; }
            return base.ProcessCmdKey(ref msg, keys);
        }
    }
    readonly MainForm hostForm;
    readonly AppPaths paths;
    readonly CustomStore cardStore;
    readonly ImageStore imageStore;
    readonly ImageDialog imageDialog;
    readonly Toast toast;

    internal CustomPage(MainForm hostForm, AppPaths paths, CustomStore cardStore, ImageStore imageStore,
        ImageDialog imageDialog, Toast toast)
    {
        this.hostForm = hostForm;
        this.paths = paths;
        this.cardStore = cardStore;
        this.imageStore = imageStore;
        this.imageDialog = imageDialog;
        this.toast = toast;
    }

    bool RemoveCustomEntryAt(int index)
    {
        if (cardStore.RemoveAt(index)) return true;
        toast.ShowText("未能保存删除操作，卡片已保留");
        return false;
    }

    MemoryStream customPreviewStream;
    PictureBox customPreviewPic;

    internal static string ExtractUrlHostShort(string url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        string u = url.Trim();
        Uri parsed;
        if (Uri.TryCreate(u, UriKind.Absolute, out parsed) && !string.IsNullOrEmpty(parsed.Host))
            return parsed.Host;
        return TextFile.Shorten(u);
    }

    void LoadRemoteThumbAsync(string url, CustomPhraseCard targetCard)
    {
        string cachePath = paths.GetRemoteCachePath(url);
        if (File.Exists(cachePath))
        {
            Bitmap cached = ImageService.CreateThumbBitmapFromFile(cachePath, 128);
            if (cached != null)
            {
                if (targetCard.ThumbImage != null) targetCard.ThumbImage.Dispose();
                targetCard.ThumbImage = cached;
                targetCard.Invalidate();
                return;
            }
        }

        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                byte[] bytes = ImageService.DownloadRemoteImageBytes(url);
                if (bytes == null || bytes.Length == 0) return;
                try
                {
                    Directory.CreateDirectory(paths.ImageCache);
                    File.WriteAllBytes(cachePath, bytes);
                }
                catch { }
                Bitmap bmp = ImageService.CreateThumbBitmapFromBytes(bytes, 128);
                if (bmp == null) return;
                hostForm.SafeBeginInvoke(delegate
                {
                    if (hostForm.IsDisposed || targetCard.IsDisposed)
                    {
                        bmp.Dispose();
                        return;
                    }
                    if (targetCard.ThumbImage != null) targetCard.ThumbImage.Dispose();
                    targetCard.ThumbImage = bmp;
                    targetCard.Invalidate();
                });
            }
            catch (Exception ex) { Native.LogWarn("custom-img-dl", ex); }
        });
    }

    void DisposeCustomPreviewImage()
    {
        try
        {
            if (customPreviewPic != null && !customPreviewPic.IsDisposed)
            {
                var old = customPreviewPic.Image;
                customPreviewPic.Image = null;
                if (old != null) old.Dispose();
            }
        }
        catch { }
        try
        {
            if (customPreviewStream != null)
            {
                customPreviewStream.Dispose();
                customPreviewStream = null;
            }
        }
        catch { }
    }

    // 请求期间只冻结卡片编辑区，保留原卡片及删除凭证，超时可重试。
    void DeleteCloudImageInBackground(Control page, int index, string url, string delToken, Action refresh)
    {
        if (!page.Enabled || index < 0 || index >= cardStore.Count || string.IsNullOrEmpty(url)
            || string.IsNullOrEmpty(delToken) || CustomBody.ExtractCustomDeleteToken(cardStore[index].Body) != delToken) return;
        CustomEntry original = cardStore[index];
        page.Enabled = false;
        toast.ShowText("正在销毁云端原图…");
        ThreadPool.QueueUserWorkItem(delegate
        {
            long refunded = 0, used = 0, quota = 0;
            string err = "";
            bool ok = false;
            try { ok = ImageHostingService.DeleteCfImageRemote(url, delToken, out refunded, out used, out quota, out err); }
            catch (Exception ex) { err = ex.GetType().Name; }
            hostForm.SafeBeginInvoke(delegate
            {
                if (page.IsDisposed) return;
                page.Enabled = true;
                if (!ok)
                {
                    toast.ShowText("云端删除失败，卡片已保留，可重试：" + err);
                    return;
                }
                if (index >= cardStore.Count || cardStore[index] != original)
                {
                    toast.ShowText("云端原图已删除，本地条目已变化，请手动核对");
                    return;
                }
                if (!RemoveCustomEntryAt(index)) return;
                try { File.Delete(paths.GetRemoteCachePath(url)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                refresh();
                hostForm.UpdateNavBadges();
                toast.ShowText(refunded > 0 && quota > 0
                    ? string.Format("云端原图已删除（释放 {0:0.0} MB，IP 已用 {1:0.0}/{2:0} MB）", refunded / 1048576.0, used / 1048576.0, quota / 1048576.0)
                    : "已确认云端原图不存在，卡片已删除");
            });
        });
    }

    bool EditTextCard(int index, string group, string body)
    {
        CustomEntry original = index < 0 ? null : cardStore[index];
        using (var f = new Form { Text = index < 0 ? "新建文本卡片" : "编辑文本卡片", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(470, 338), FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false })
        {
            var title = new TextBox { Text = original == null ? "" : original.Title };
            var content = new TextBox { Multiline = true, Text = body, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true };
            var save = new Button { Text = "保存 (Ctrl+S)" };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel };
            title.SetBounds(16, 38, 438, 26); content.SetBounds(16, 96, 438, 176);
            save.SetBounds(332, 290, 122, 32); cancel.SetBounds(236, 290, 88, 32);
            f.Controls.AddRange(new Control[] { title, content, save, cancel,
                new Label { Text = "卡片标题", Left = 16, Top = 12 }, new Label { Text = "复制内容", Left = 16, Top = 72 },
                new Label { Text = group == "" ? "未分组" : group, UseMnemonic = false, Left = 16, Top = 297, Width = 210, AutoEllipsis = true } });
            f.CancelButton = cancel;
            f.KeyPreview = true;
            f.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyData == (Keys.Control | Keys.S)) { e.SuppressKeyPress = true; save.PerformClick(); } };
            save.Click += delegate
            {
                string name = title.Text.Trim();
                if (name.Length == 0 || content.TextLength == 0) { toast.ShowText("请填写标题和复制内容"); return; }
                if (original != null && (index >= cardStore.Count || cardStore[index] != original)) { toast.ShowText("卡片已更改，请重新打开"); return; }
                if (!(original == null ? cardStore.Append(name, content.Text, group) : cardStore.Update(index, name, content.Text)))
                { toast.ShowText("保存失败，请检查目录权限"); return; }
                hostForm.UpdateNavBadges(); f.DialogResult = DialogResult.OK;
            };
            hostForm.ThemeDialog(f);
            return f.ShowDialog(hostForm) == DialogResult.OK;
        }
    }

    internal Panel Build()
    {
        Font ui = hostForm.TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
        Font mono = hostForm.TrackFont("Consolas", 10f, FontStyle.Regular);
        Font btnBold = hostForm.TrackFont("Microsoft YaHei UI", 10f, FontStyle.Bold);

        var page = new Panel();
        page.Text = "自定义";
        page.Padding = new Padding(0);
        page.BackColor = Color.White;
        page.Disposed += delegate { DisposeCustomPreviewImage(); };

        var pCards = new CardPanel();
        pCards.SetBounds(0, 0, page.ClientSize.Width, page.ClientSize.Height);
        pCards.Dock = DockStyle.Fill;
        pCards.AllowDrop = true;
        page.Controls.Add(pCards);

        var pEdit = new Panel();
        pEdit.SetBounds(0, 0, page.ClientSize.Width, page.ClientSize.Height);
        pEdit.Dock = DockStyle.Fill;
        pEdit.Visible = false;
        page.Controls.Add(pEdit);

        var bEdit = new Button();
        bEdit.Text = "编辑条目";
        bEdit.Font = btnBold;
        bEdit.SetBounds(10, 6, 122, 34);
        pCards.Controls.Add(bEdit);

        var bAddImg = new Button();
        bAddImg.Text = "添加图片…";
        bAddImg.Font = btnBold;
        bAddImg.BackColor = Color.FromArgb(232, 242, 255);
        bAddImg.ForeColor = Color.FromArgb(20, 66, 136);
        bAddImg.SetBounds(140, 6, 126, 34);
        pCards.Controls.Add(bAddImg);

        var addText = new Button { Text = "＋ 新建文本", Font = btnBold };
        addText.SetBounds(274, 6, 120, 34);
        var groups = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        var groupMenu = new Button { Text = "分组管理 ▾" };
        var listMode = new Button { Text = "列表视图" };
        pCards.Controls.AddRange(new Control[] { addText, groups, groupMenu, listMode });

        var segCardKind = new RxSegmentedControl();
        segCardKind.Items = new string[] { "全部", "文本", "图片", "收藏", "最近" };
        segCardKind.SetBounds(500, 8, 132, 30);
        pCards.Controls.Add(segCardKind);

        var lblCardFilter = new Label();
        lblCardFilter.Text = "筛选：";
        lblCardFilter.ForeColor = Color.Gray;
        lblCardFilter.SetBounds(640, 12, 44, 22);
        pCards.Controls.Add(lblCardFilter);

        var txtCardFilter = new TextBox();
        txtCardFilter.Font = ui;
        pCards.Search = txtCardFilter;
        pCards.NewText = addText;
        txtCardFilter.HandleCreated += delegate { Native.SetCueBanner(txtCardFilter.Handle, "搜索标题或正文  Ctrl+F"); };
        txtCardFilter.SetBounds(686, 8, 144, 26);
        pCards.Controls.Add(txtCardFilter);

        var preview = new TextBox();
        preview.Font = mono;
        preview.Multiline = true;
        preview.ReadOnly = true;
        preview.ScrollBars = ScrollBars.Vertical;
        preview.BorderStyle = BorderStyle.FixedSingle;
        preview.BackColor = Color.FromArgb(250, 252, 255);
        preview.SetBounds(10, 46, Math.Max(200, pCards.ClientSize.Width - 20), 84);
        pCards.Controls.Add(preview);

        customPreviewPic = new PictureBox();
        customPreviewPic.SizeMode = PictureBoxSizeMode.Zoom;
        customPreviewPic.BorderStyle = BorderStyle.FixedSingle;
        customPreviewPic.BackColor = Color.FromArgb(248, 250, 253);
        customPreviewPic.Visible = false;
        customPreviewPic.SetBounds(Math.Max(10, pCards.ClientSize.Width - 126), 46, 116, 84);
        pCards.Controls.Add(customPreviewPic);

        var flow = new CardViewport(cardStore) { AllowDrop = true };
        var undoBar = new Panel { Visible = false };
        var undo = new Button { Text = "撤销删除  Ctrl+Z" };
        var deleted = new Label { AutoEllipsis = true, UseMnemonic = false };
        undoBar.Controls.AddRange(new Control[] { deleted, undo });
        pCards.Undo = undo;
        pCards.Controls.Add(undoBar);
        var expiry = new System.Windows.Forms.Timer { Interval = 10000 };
        pCards.Controls.Add(flow);
        Action layoutCardsTop = delegate
        {
            int w = pCards.ClientSize.Width;
            if (w < 200) return;
            int right = w - 10;
            txtCardFilter.SetBounds(460, 10, Math.Max(100, right - 460), 26);
            lblCardFilter.Left = txtCardFilter.Left - 44;

            segCardKind.SetBounds(10, 48, 284, 31);
            groups.SetBounds(306, 51, Math.Max(100, w - 542), 26);
            groupMenu.SetBounds(w - 226, 48, 108, 30);
            listMode.SetBounds(w - 110, 48, 100, 30);
            bool hasPreview = preview.TextLength > 0;
            preview.Visible = hasPreview;
            // 预览从底部展开，连续复制时不要把指针下的卡片推到下一行。
            int bottom = pCards.ClientSize.Height - 8;
            undoBar.SetBounds(10, bottom - 36, w - 20, 36);
            undo.SetBounds(w - 178, 1, 154, 33);
            deleted.SetBounds(6, 8, w - 200, 24);
            if (undoBar.Visible) bottom -= 40;
            int previewTop = bottom - 84;
            flow.SetBounds(10, 89, w - 20, Math.Max(1, (hasPreview ? previewTop - 8 : bottom) - 89));

            if (customPreviewPic != null && customPreviewPic.Visible)
            {
                customPreviewPic.SetBounds(w - 10 - 116, previewTop, 116, 84);
                preview.SetBounds(10, previewTop, Math.Max(120, customPreviewPic.Left - 18), 84);
            }
            else
            {
                preview.SetBounds(10, previewTop, Math.Max(120, w - 20), 84);
            }
        };
        pCards.Resize += delegate { layoutCardsTop(); };

        Action<string> showPreviewForBody = delegate(string rawBody)
        {
            int k;
            string src;
            if (!CustomBody.ParseCustomBody(rawBody, out k, out src))
            {
                DisposeCustomPreviewImage();
                if (customPreviewPic != null) customPreviewPic.Visible = false;
                preview.Text = rawBody;
                preview.Select(0, 0);
                layoutCardsTop();
                return;
            }

            byte[] imgBytes = null;
            if (k == 1)
            {
                string fp = paths.ResolveLocalImagePath(src);
                if (File.Exists(fp))
                {
                    try { imgBytes = ImageService.ReadLocalImage(fp); } catch { }
                }
                preview.Text = ImageService.IsGifSource(fp)
                    ? ("[本地 GIF] " + fp + "\r\n点击卡片只复制第一帧。要发送动图，请右键将图片转为图床直链。")
                    : ("[本地图片] " + fp + "\r\n复制后，在聊天框按 Ctrl+V 粘贴图片。");
            }
            else
            {
                string cp = paths.GetRemoteCachePath(src);
                if (File.Exists(cp))
                {
                    try { imgBytes = ImageService.ReadLocalImage(cp); } catch { }
                }
                preview.Text = "[图片链接] " + src + "\r\n复制后，在聊天框按 Ctrl+V 粘贴链接，再按回车发送。";
            }
            preview.Select(0, 0);

            DisposeCustomPreviewImage();
            if (imgBytes != null && customPreviewPic != null)
            {
                try
                {
                    var ms = new MemoryStream(imgBytes);
                    var im = ImageService.OpenCardImage(ms);
                    customPreviewStream = ms;
                    customPreviewPic.Image = im;
                    customPreviewPic.Visible = true;
                }
                catch
                {
                    DisposeCustomPreviewImage();
                    if (customPreviewPic != null) customPreviewPic.Visible = false;
                }
            }
            else if (customPreviewPic != null)
            {
                customPreviewPic.Visible = false;
            }
            layoutCardsTop();
        };

        var hover = new ToolTip();
        page.Disposed += delegate { hover.Dispose(); };
        hover.AutoPopDelay = 20000;
        hover.InitialDelay = 250;
        hover.ReshowDelay = 80;
        hover.ShowAlways = true;

        var debounce = new System.Windows.Forms.Timer { Interval = 120 };
        page.Disposed += delegate { debounce.Dispose(); };
        Action<bool> applyFilter = delegate(bool reset)
        {
            debounce.Stop();
            preview.Clear();
            DisposeCustomPreviewImage();
            customPreviewPic.Visible = false;
            flow.Filter(txtCardFilter.Text.Trim(), segCardKind.SelectedIndex, reset);
            layoutCardsTop();
        };
        bool fillingGroups = false, rememberRecent = true;
        Action rebuildCards = delegate
        {
            fillingGroups = true;
            try
            {
                var names = new SortedSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < cardStore.Count; i++) if (cardStore[i].Group.Length > 0) names.Add(cardStore[i].Group);
                groups.Items.Clear(); groups.Items.Add("全部分组"); groups.Items.Add("未分组");
                foreach (string name in names) groups.Items.Add(name);
                if (flow.Group != null && flow.Group.Length > 0 && !names.Contains(flow.Group)) flow.Group = null;
                groups.SelectedIndex = flow.Group == null ? 0 : flow.Group.Length == 0 ? 1 : groups.Items.IndexOf(flow.Group);
            }
            finally { fillingGroups = false; }
            applyFilter(false);
        };
        groups.SelectedIndexChanged += delegate
        {
            if (fillingGroups) return;
            flow.Group = groups.SelectedIndex <= 0 ? null : groups.SelectedIndex == 1 ? "" : groups.Text;
            applyFilter(true);
        };
        Action syncView = delegate
        {
            flow.ListMode = hostForm.CardListMode;
            listMode.Text = flow.ListMode ? "卡片视图" : "列表视图";
            applyFilter(true);
        };
        hostForm.RefreshCardView = syncView;
        listMode.Click += delegate { hostForm.SetCardView(!flow.ListMode); syncView(); };
        Action endUndo = delegate { expiry.Stop(); cardStore.FinishRemoval(); undoBar.Visible = false; layoutCardsTop(); };
        expiry.Tick += delegate { endUndo(); };
        page.Disposed += delegate
        {
            expiry.Dispose(); cardStore.FinishRemoval();
            if (hostForm.RefreshCardView == syncView) hostForm.RefreshCardView = null;
        };
        Action<int, CustomEntry> remove = delegate(int index, CustomEntry entry)
        {
            if (index >= cardStore.Count || cardStore[index] != entry) return;
            if (!cardStore.RemoveAt(index, true)) { toast.ShowText("删除失败，卡片已保留"); return; }
            deleted.Text = "已删除「" + entry.Title + "」，10 秒内可撤销";
            undoBar.Visible = true; expiry.Stop(); expiry.Start();
            rebuildCards(); hostForm.UpdateNavBadges();
        };
        undo.Click += delegate
        {
            if (!cardStore.UndoRemoval()) { toast.ShowText("恢复失败，请检查目录权限"); return; }
            endUndo(); rebuildCards(); hostForm.UpdateNavBadges(); toast.ShowText("已恢复卡片");
        };
        hover.SetToolTip(addText, "新建文本卡片 (Ctrl+N)");
        hover.SetToolTip(listMode, "切换显示方式，重启后保留");
        Func<string, string> askGroup = delegate(string old)
        {
            string name = hostForm.PromptText("卡片分组", "分组名称（最多 32 个字符）", old);
            if (name == null) return null;
            if (name.Length == 0 || name.Length > 32 || groups.Items.Contains(name)) { toast.ShowText("请填写不重复的分组名称，最多 32 个字符"); return null; }
            return name;
        };
        groupMenu.Click += delegate
        {
            var menu = new ContextMenuStrip();
            menu.Closed += delegate { hostForm.SafeBeginInvoke(delegate { menu.Dispose(); }); };
            menu.Items.Add("新建分组并添加文本…", null, delegate
            {
                string group = askGroup("");
                if (group != null && EditTextCard(-1, group, "")) { flow.Group = group; segCardKind.SetSelectedSilent(0); txtCardFilter.Clear(); rebuildCards(); }
            });
            if (!string.IsNullOrEmpty(flow.Group))
            {
                Action<string> change = delegate(string name)
                {
                    if (name == null) return;
                    for (int i = 0; i < cardStore.Count; i++) if (cardStore[i].Group == flow.Group)
                    {
                        if (!cardStore.Organize(i, name, false, true)) toast.ShowText("分组保存失败");
                        else { flow.Group = name == "" ? null : name; rebuildCards(); }
                        break;
                    }
                };
                menu.Items.Add("重命名当前分组…", null, delegate { change(askGroup(flow.Group)); });
                int count = 0;
                for (int i = 0; i < cardStore.Count; i++) if (cardStore[i].Group == flow.Group) count++;
                menu.Items.Add("移除分组，保留 " + count + " 张卡片…", null, delegate
                {
                    if (MessageBox.Show(hostForm, "移除「" + flow.Group + "」？其中 " + count + " 张卡片将移到「未分组」。",
                        "移除分组", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK) change("");
                });
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("清空最近使用", null, delegate { flow.Recent.Clear(); applyFilter(true); });
            menu.Items.Add(rememberRecent ? "本次运行暂停记录" : "恢复最近使用记录", null, delegate { rememberRecent = !rememberRecent; });
            menu.Show(groupMenu, new Point(0, groupMenu.Height));
        };
        addText.Click += delegate
        {
            if (!EditTextCard(-1, flow.Group ?? "", "")) return;
            segCardKind.SetSelectedSilent(0); txtCardFilter.Clear(); rebuildCards();
        };
        var editor = new CustomEditor(hostForm, cardStore, imageDialog, toast, DeleteCloudImageInBackground);
        Action<int> openEditor = editor.Bind(page, pEdit, ui, mono, btnBold, delegate
        {
            pEdit.Visible = false;
            rebuildCards();
            pCards.Visible = true;
            hostForm.UpdateNavBadges();
        });
        bEdit.Click += delegate { endUndo(); pCards.Visible = false; openEditor(-1); };

        Color[] stripePalette = new Color[]
        {
            Color.FromArgb(37, 99, 235), Color.FromArgb(16, 185, 129),
            Color.FromArgb(139, 92, 246), Color.FromArgb(245, 158, 11),
            Color.FromArgb(236, 72, 153), Color.FromArgb(14, 165, 233)
        };
        DragEventHandler onCardsDragEnter = null, onCardsDragDrop = null;
        flow.CreateCard = delegate(int idx)
        {
            CustomEntry entry = cardStore[idx];
            string rawBody = entry.Body;
            int kind;
            string imgSrc;
            bool isImg = CustomBody.ParseCustomBody(rawBody, out kind, out imgSrc);

            var card = new CustomPhraseCard();
            card.Starred = entry.Starred;
            card.ToggleStar += delegate
            {
                if (idx >= cardStore.Count || cardStore[idx] != entry) return;
                if (cardStore.Organize(idx, entry.Group, !entry.Starred, false)) rebuildCards();
                else toast.ShowText("收藏保存失败");
            };
            card.AllowDrop = true;
            card.StoreIndex = idx;
            card.DragEnter += onCardsDragEnter;
            card.DragDrop += onCardsDragDrop;
            card.MoveHere += delegate(CustomEntry source)
            {
                if (segCardKind.SelectedIndex == 4) { toast.ShowText("最近使用按复制时间排序"); return; }
                if (idx >= cardStore.Count || cardStore[idx] != entry) return;
                for (int i = 0; i < cardStore.Count; i++) if (cardStore[i] == source)
                {
                    if (cardStore.Move(i, idx)) rebuildCards(); else toast.ShowText("排序保存失败");
                    break;
                }
            };
            card.Disposed += delegate { hostForm.ForgetOrigColors(card); };
            card.TitleText = cardStore[idx].Title;
            card.StripeColor = stripePalette[idx % stripePalette.Length];

            if (!isImg)
            {
                bool hasDyn = rawBody.IndexOf("{target}", StringComparison.Ordinal) >= 0 || rawBody.IndexOf('^') >= 0;
                bool multiLn = rawBody.IndexOf('\n') >= 0;
                card.BodyText = rawBody;
                card.HasTargetPlaceholder = hasDyn;
                card.IsMultiLine = multiLn;
                string tipText = rawBody;
                if (tipText.Length > 600) tipText = tipText.Substring(0, 600) + " …";
                hover.SetToolTip(card, string.IsNullOrEmpty(tipText) ? "（空）左键复制 / 右键管理" : tipText + Environment.NewLine + "（左键单击复制，右键编辑/串联复制/删除）");
            }
            else if (kind == 1)
            {
                string full = paths.ResolveLocalImagePath(imgSrc);
                bool gif = ImageService.IsGifSource(full);
                bool exists = File.Exists(full);
                string sizeText = "";
                if (exists)
                {
                    try
                    {
                        long fbytes = new FileInfo(full).Length;
                        sizeText = (fbytes >= 1024 * 1024)
                            ? string.Format("{0:0.0} MB", fbytes / (1024.0 * 1024.0))
                            : (Math.Max(1L, fbytes / 1024L) + " KB");
                    }
                    catch { sizeText = ""; }
                }
                card.CustomBadgeText = gif ? "本地 GIF" : "本地图片";
                card.CustomBadgeTone = gif ? 2 : 0;
                card.ThumbPlaceholder = exists ? "图" : "缺失";
                if (!exists)
                    card.BodyText = "本地文件已丢失";
                else if (gif)
                    card.BodyText = "仅复制第一帧\n右键可转为图片链接";
                else
                    card.BodyText = string.IsNullOrEmpty(sizeText) ? "本地图片" : ("本地图片，" + sizeText);
                if (exists)
                    card.ThumbImage = ImageService.CreateThumbBitmapFromFile(full, 128);
                hover.SetToolTip(card, full + Environment.NewLine + (gif ? "左键复制首帧，右键可转为动图直链" : "左键复制图片，右键管理"));
            }
            else
            {
                bool gif = ImageService.IsGifSource(imgSrc);
                string hostShort = ExtractUrlHostShort(imgSrc);
                string hostLabel = string.Equals(hostShort, "rx-tools.pages.dev", StringComparison.OrdinalIgnoreCase) ? "RX 图床" : hostShort;
                string delTok = CustomBody.ExtractCustomDeleteToken(rawBody);
                card.CustomBadgeText = gif ? "直链GIF" : "直链图";
                card.CustomBadgeTone = gif ? 2 : 1;
                card.ThumbPlaceholder = "加载中";
                card.BodyText = (gif ? "动图直链\n" : "图片直链\n") + hostLabel;
                LoadRemoteThumbAsync(imgSrc, card);
                hover.SetToolTip(card, imgSrc + Environment.NewLine + (!string.IsNullOrEmpty(delTok) ? "左键复制直链，右键可销毁云端原图" : "左键复制直链，右键管理"));
            }

            Action<bool> copy = delegate(bool bitmap)
            {
                if (idx >= cardStore.Count || cardStore[idx] != entry || !hostForm.CopyCustomEntry(entry.Title, entry.Body, bitmap)) return;
                if (rememberRecent)
                {
                    flow.Recent.Remove(entry.Id); flow.Recent.Insert(0, entry.Id);
                    if (flow.Recent.Count > 50) flow.Recent.RemoveAt(50);
                    if (segCardKind.SelectedIndex == 4) applyFilter(false);
                }
                showPreviewForBody(entry.Body);
            };
            card.Click += delegate { copy(false); };
            card.CardRightClick += delegate(object s, MouseEventArgs e)
            {
                var menu = new ContextMenuStrip();
                menu.Closed += delegate { hostForm.SafeBeginInvoke(delegate { menu.Dispose(); }); };
                var moveTo = new ToolStripMenuItem("移至分组");
                Action<string> assign = delegate(string name)
                {
                    if (name == null || idx >= cardStore.Count || cardStore[idx] != entry) return;
                    if (cardStore.Organize(idx, name, entry.Starred, false)) rebuildCards();
                    else toast.ShowText("分组保存失败");
                };
                for (int n = 1; n < groups.Items.Count; n++)
                {
                    string name = n == 1 ? "" : groups.Items[n].ToString();
                    moveTo.DropDownItems.Add(groups.Items[n].ToString().Replace("&", "&&"), null, delegate { assign(name); }).Enabled = name != entry.Group;
                }
                moveTo.DropDownItems.Add("新建分组…", null, delegate { assign(askGroup("")); });
                menu.Items.Add(moveTo);

                if (!isImg)
                {
                    string resolved = cardStore[idx].Body;
                    var mCopy = new ToolStripMenuItem("复制内容：" + TextFile.Shorten(cardStore[idx].Title));
                    mCopy.Click += delegate { copy(false); };
                    menu.Items.Add(mCopy);

                    if (resolved.IndexOf('\n') >= 0)
                    {
                        var mChain = new ToolStripMenuItem("用分号合并多行并复制");
                        mChain.Click += delegate
                        {
                            string[] lns = resolved.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
                            var nonEmpty = new List<string>();
                            for (int li = 0; li < lns.Length; li++)
                            {
                                string tr = lns[li].Trim();
                                if (tr.Length > 0) nonEmpty.Add(tr);
                            }
                            string joined = string.Join("; ", nonEmpty.ToArray());
                            hostForm.CopyToClipboard(cardStore[idx].Title + " (串联)", joined);
                        };
                        menu.Items.Add(mChain);
                    }

                    var mEdit = new ToolStripMenuItem("编辑此条目");
                    mEdit.Click += delegate
                    {
                        if (EditTextCard(idx, entry.Group, entry.Body)) rebuildCards();
                    };
                    menu.Items.Add(mEdit);
                    menu.Items.Add("创建副本…", null, delegate { if (EditTextCard(-1, entry.Group, entry.Body)) rebuildCards(); });
                }
                else if (kind == 1)
                {
                    string full = paths.ResolveLocalImagePath(imgSrc);
                    bool gif = ImageService.IsGifSource(full);
                    var mMain = new ToolStripMenuItem("复制图片");
                    mMain.Click += delegate { copy(false); };
                    menu.Items.Add(mMain);

                    if (gif)
                    {
                        var mToUrl = new ToolStripMenuItem("转为图床直链（保留动图）…");
                        mToUrl.Click += delegate
                        {
                            string nt, nb;
                            if (imageDialog.ShowCustomImageDialog(cardStore[idx].Title, cardStore[idx].Body, "", true, out nt, out nb))
                            {
                                if (!cardStore.Update(idx, nt, nb)) { toast.ShowText("保存失败，请检查目录权限"); return; }
                                rebuildCards();
                                hostForm.UpdateNavBadges();
                                showPreviewForBody(nb);
                                if (toast != null) toast.ShowText("已转为动图直链卡片：" + nt);
                            }
                        };
                        menu.Items.Add(mToUrl);
                    }

                    var mOpenDir = new ToolStripMenuItem("打开所在文件夹");
                    mOpenDir.Click += delegate
                    {
                        try
                        {
                            if (File.Exists(full))
                                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + full + "\"");
                            else if (Directory.Exists(paths.Images))
                                System.Diagnostics.Process.Start("explorer.exe", paths.Images);
                        }
                        catch { }
                    };
                    menu.Items.Add(mOpenDir);

                    var mEditImg = new ToolStripMenuItem("编辑…");
                    mEditImg.Click += delegate
                    {
                        string nt, nb;
                        if (imageDialog.ShowCustomImageDialog(cardStore[idx].Title, cardStore[idx].Body, out nt, out nb))
                        {
                            if (!cardStore.Update(idx, nt, nb)) { toast.ShowText("保存失败，请检查目录权限"); return; }
                            rebuildCards();
                            hostForm.UpdateNavBadges();
                            if (toast != null) toast.ShowText("已保存：" + nt);
                        }
                    };
                    menu.Items.Add(mEditImg);
                }
                else
                {
                    bool gif = ImageService.IsGifSource(imgSrc);
                    var mMain = new ToolStripMenuItem("复制直链");
                    mMain.Click += delegate { copy(false); };
                    menu.Items.Add(mMain);

                    var mStatic = new ToolStripMenuItem("复制静态图");
                    mStatic.Click += delegate { copy(true); };
                    menu.Items.Add(mStatic);

                    if (!gif)
                    {
                        var mToLocal = new ToolStripMenuItem("转为本地保存");
                        mToLocal.Click += delegate
                        {
                            string cp = paths.GetRemoteCachePath(imgSrc);
                            ThreadPool.QueueUserWorkItem(delegate
                            {
                                try
                                {
                                    byte[] raw = File.Exists(cp) ? ImageService.ReadLocalImage(cp) : ImageService.DownloadRemoteImageBytes(imgSrc);
                                    if (raw == null || raw.Length == 0) throw new Exception("无法获取图片数据");
                                    string rel = imageStore.SaveImageBytesToStore(raw, "converted.png");
                                    hostForm.SafeBeginInvoke(delegate
                                    {
                                        if (!page.IsDisposed && idx < cardStore.Count && cardStore[idx] == entry)
                                        {
                                            if (!cardStore.Update(idx, entry.Title, CustomBody.BuildLocalImageBody(rel))) { toast.ShowText("保存失败，请检查目录权限"); return; }
                                            rebuildCards();
                                            showPreviewForBody(cardStore[idx].Body);
                                            if (toast != null) toast.ShowText("已转为本地保存：" + cardStore[idx].Title);
                                        }
                                    });
                                }
                                catch (Exception ex)
                                {
                                    hostForm.SafeBeginInvoke(delegate
                                    {
                                        if (toast != null) toast.ShowText("转存本地失败：" + ex.Message);
                                    });
                                }
                            });
                        };
                        menu.Items.Add(mToLocal);
                    }

                    var mEditImg = new ToolStripMenuItem("编辑…");
                    mEditImg.Click += delegate
                    {
                        string nt, nb;
                        if (imageDialog.ShowCustomImageDialog(cardStore[idx].Title, cardStore[idx].Body, out nt, out nb))
                        {
                            if (!cardStore.Update(idx, nt, nb)) { toast.ShowText("保存失败，请检查目录权限"); return; }
                            rebuildCards();
                            hostForm.UpdateNavBadges();
                            if (toast != null) toast.ShowText("已保存：" + nt);
                        }
                    };
                    menu.Items.Add(mEditImg);
                }

                string cardDelTok = (isImg && kind == 2) ? CustomBody.ExtractCustomDeleteToken(cardStore[idx].Body) : "";
                menu.Items.Add(new ToolStripSeparator());
                if (isImg && kind == 2 && !string.IsNullOrEmpty(cardDelTok))
                {
                    string delTitleSnap = cardStore[idx].Title;
                    string delUrlSnap = imgSrc;
                    var mDelCloud = new ToolStripMenuItem("删除并销毁云端图片");
                    mDelCloud.Click += delegate
                    {
                        DialogResult dr = MessageBox.Show(
                            hostForm,
                            "确定删除卡片“" + delTitleSnap + "”并销毁云端原图吗？\r\n\r\n"
                            + "将退还占用的 IP 配额，原直链会失效。",
                            "销毁云端图片",
                            MessageBoxButtons.OKCancel,
                            MessageBoxIcon.Warning,
                            MessageBoxDefaultButton.Button2);
                        if (dr != DialogResult.OK) return;
                        DeleteCloudImageInBackground(page, idx, delUrlSnap, cardDelTok, delegate
                        {
                            rebuildCards();
                        });
                    };
                    menu.Items.Add(mDelCloud);

                    var mDelLocalOnly = new ToolStripMenuItem("仅删除本地卡片");
                    mDelLocalOnly.Click += delegate
                    {
                        remove(idx, entry);
                    };
                    menu.Items.Add(mDelLocalOnly);
                }
                else
                {
                    var mDel = new ToolStripMenuItem((isImg && kind == 2) ? "删除（仅本地）" : "删除");
                    mDel.Click += delegate
                    {
                        remove(idx, entry);
                    };
                    menu.Items.Add(mDel);
                }
                menu.Show(card, e.Location);
            };
            return card;
        };

        Action<string> appendImageCardFromDialog = delegate(string prefillFile)
        {
            string nt, nb;
            if (imageDialog.ShowCustomImageDialog("", "", prefillFile ?? "", false, out nt, out nb))
            {
                if (!cardStore.Append(nt, nb, flow.Group ?? "")) { toast.ShowText("保存失败，请检查目录权限"); return; }
                segCardKind.SetSelectedSilent(0); txtCardFilter.Clear();
                rebuildCards();
                hostForm.UpdateNavBadges();
                showPreviewForBody(nb);
                if (toast != null) toast.ShowText("已添加图片卡片：" + nt);
            }
        };

        bAddImg.Click += delegate { appendImageCardFromDialog(""); };

        onCardsDragEnter = delegate(object s, DragEventArgs e)
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.Copy;
            else
                e.Effect = DragDropEffects.None;
        };
        onCardsDragDrop = delegate(object s, DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            for (int fi = 0; fi < files.Length; fi++)
            {
                string fp = files[fi];
                string ext = (Path.GetExtension(fp) ?? "").ToLowerInvariant();
                if (File.Exists(fp) && (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif"))
                {
                    hostForm.SafeBeginInvoke(delegate { appendImageCardFromDialog(fp); });
                    return;
                }
            }
            if (toast != null) toast.ShowText("请拖入 PNG / JPG / BMP / GIF 图片文件");
        };
        pCards.DragEnter += onCardsDragEnter;
        pCards.DragDrop += onCardsDragDrop;
        flow.DragEnter += onCardsDragEnter;
        flow.DragDrop += onCardsDragDrop;

        segCardKind.SelectedIndexChanged += delegate { applyFilter(true); };
        debounce.Tick += delegate { applyFilter(true); };
        txtCardFilter.TextChanged += delegate
        {
            debounce.Stop();
            if (txtCardFilter.TextLength == 0) applyFilter(true);
            else debounce.Start();
        };
        txtCardFilter.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                txtCardFilter.Text = "";
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };

        if (cardStore.ReadFailed)
        {
            pCards.Enabled = false;
            page.Controls.Add(new Label { Text = "卡片文件读取失败，已暂停编辑。请检查文件占用和目录权限后重启。",
                Dock = DockStyle.Top, Height = 40, TextAlign = ContentAlignment.MiddleCenter, ForeColor = ThemePalette.Warning });
            page.Controls[page.Controls.Count - 1].BringToFront();
        }
        else if (cardStore.Count == 0 && !File.Exists(paths.Custom))
        {
            cardStore.Append("示例快捷文本", "点击左上角「⚙ 编辑条目」即可修改或新增你常用的快捷发言、公告或备忘（单击卡片自动复制到剪贴板）");
        }
        flow.ListMode = hostForm.CardListMode;
        listMode.Text = flow.ListMode ? "卡片视图" : "列表视图";
        rebuildCards();
        layoutCardsTop();

        return page;
    }
}
