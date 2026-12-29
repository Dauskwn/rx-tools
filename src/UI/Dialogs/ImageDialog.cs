using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal sealed class ImageDialog
{
    readonly IWin32Window parent;
    readonly AppPaths paths;
    readonly ImageStore imageStore;
    readonly Func<string, float, FontStyle, Font> font;
    readonly Action<Form> applyTheme;

    // 仅回收这次对话框新建且未提交的文件，不能删除编辑前已有的图片。
    string uncommittedBody;
    void DiscardNewImage(string rel)
    {
        try { File.Delete(paths.ResolveLocalImagePath(rel)); }
        catch (Exception ex) { Native.LogWarn("discard new card image", ex); }
    }

    internal string SaveFailureMessage(string body)
    {
        int kind; string url;
        if (body != null && object.ReferenceEquals(body, uncommittedBody)
            && CustomBody.ParseCustomBody(body, out kind, out url) && kind == 1)
        {
            uncommittedBody = null;
            DiscardNewImage(url);
        }
        string token = CustomBody.ExtractCustomDeleteToken(body);
        if (token.Length > 0 && CustomBody.ParseCustomBody(body, out kind, out url) && imageStore.RecoverUpload(url) == token)
            return "卡片未保存，删除凭证已暂存。检查目录权限后可重新上传同一张图片。";
        return "保存失败，请检查目录权限和磁盘空间。";
    }

    internal ImageDialog(IWin32Window parent, AppPaths paths, ImageStore imageStore,
        Func<string, float, FontStyle, Font> font, Action<Form> applyTheme)
    {
        this.parent = parent;
        this.paths = paths;
        this.imageStore = imageStore;
        this.font = font;
        this.applyTheme = applyTheme;
    }

    void ShowCustomImageHelpDialog(IWin32Window owner)
    {
        using (var hf = new Form())
        {
            hf.Text = "图片发送原理与说明";
            hf.StartPosition = FormStartPosition.CenterParent;
            hf.FormBorderStyle = FormBorderStyle.FixedDialog;
            hf.MinimizeBox = false;
            hf.MaximizeBox = false;
            hf.ShowInTaskbar = false;
            hf.BackColor = Color.White;

            Font fSec = font("Microsoft YaHei UI", 9.8f, FontStyle.Bold);
            Font fBody = font("Microsoft YaHei UI", 9.1f, FontStyle.Regular);
            Font fBtn = font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);

            const int marginX = 18;
            const int maxW = 496;
            int y = 18;

            Action<string, string> addSection = delegate(string heading, string body)
            {
                var lbHead = new Label();
                lbHead.AutoSize = true;
                lbHead.MaximumSize = new Size(maxW, 0);
                lbHead.Font = fSec;
                lbHead.ForeColor = Color.FromArgb(20, 66, 136);
                lbHead.Text = heading;
                lbHead.Location = new Point(marginX, y);
                hf.Controls.Add(lbHead);
                Size hp = lbHead.GetPreferredSize(new Size(maxW, 0));
                y += hp.Height + 6;

                var lbBody = new Label();
                lbBody.AutoSize = true;
                lbBody.MaximumSize = new Size(maxW, 0);
                lbBody.Font = fBody;
                lbBody.ForeColor = Color.FromArgb(70, 82, 100);
                lbBody.Text = body;
                lbBody.Location = new Point(marginX, y);
                hf.Controls.Add(lbBody);
                Size bp = lbBody.GetPreferredSize(new Size(maxW, 0));
                y += bp.Height + 16;
            };

            addSection(
                "为什么分\u201C本地图片\u201D和\u201C图床直链\u201D？",
                "静态图（PNG / JPG）存本地就行：点卡片会把图片写进剪贴板，去游戏聊天框按 Ctrl+V 就能发，不占云端额度、无网速依赖且永久有效。\r\n"
                + "GIF 动图直接走剪贴板只剩静态第一帧，因此需要上传生成直链，在聊天框粘贴链接由游戏渲染出动画。");

            addSection(
                "免费上传怎么分流？",
                "2 MB 以内走免登录公共图床 PICUI，不占个人额度。\r\n"
                + "2~10 MB 自动走 RX 自建图床（Cloudflare R2），单张上限 10 MB，每个 IP 免费配额 100 MB；相同文件会自动秒传，不重复扣额度。");

            addSection(
                "删除卡片后会怎样？",
                "本地图片：删除卡片时会自动清理本地文件。\r\n"
                + "RX 图床（2~10 MB）：上传时会保存本地删除凭证，右键卡片或编辑页删除时可选\u201C删除并销毁云端图片\u201D，同时退还对应 IP 配额。\r\n"
                + "PICUI（2 MB 以内）或手贴外部链接：图床不支持匿名删图，删除仅移除本地卡片。");

            int clientW = marginX * 2 + maxW;
            var btnOk = new Button();
            btnOk.Text = "知道了";
            btnOk.Font = fBtn;
            btnOk.BackColor = Color.FromArgb(232, 242, 255);
            btnOk.ForeColor = Color.FromArgb(20, 66, 136);
            btnOk.SetBounds(clientW - marginX - 96, y, 96, 32);
            btnOk.DialogResult = DialogResult.OK;
            hf.Controls.Add(btnOk);

            hf.ClientSize = new Size(clientW, y + 48);
            hf.AcceptButton = btnOk;
            hf.CancelButton = btnOk;
            applyTheme(hf);
            hf.ShowDialog(owner);
        }
    }

    internal bool ShowCustomImageDialog(string initTitle, string initBody, out string outTitle, out string outBody)
    {
        return ShowCustomImageDialog(initTitle, initBody, "", false, out outTitle, out outBody);
    }

    internal bool ShowCustomImageDialog(
        string initTitle,
        string initBody,
        string prefillFilePath,
        bool preferUrlMode,
        out string outTitle,
        out string outBody)
    {
        outTitle = "";
        outBody = "";
        int initKind;
        string initSrc;
        CustomBody.ParseCustomBody(initBody ?? "", out initKind, out initSrc);

        bool ok = false;
        string resTitle = "";
        string resBody = "";

        string initDelToken = CustomBody.ExtractCustomDeleteToken(initBody ?? "");
        uncommittedBody = null;
        string stagedLocalRel = (initKind == 1) ? initSrc : "";
        byte[] importedBytes = null;
        string importedFileName = "";
        bool hasFreshImport = false;
        bool currentIsGif = false;
        string uploadedUrlForCurrent = "";
        string uploadedDelToken = "";
        int previewGeneration = 0;
        MemoryStream dlgPreviewMs = null;

        using (var f = new Form())
        {
            f.Text = string.IsNullOrEmpty(initTitle) ? "添加图片" : ("编辑图片 - " + initTitle);
            f.StartPosition = FormStartPosition.CenterParent;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ShowInTaskbar = false;
            f.AllowDrop = true;
            f.BackColor = Color.White;
            f.ClientSize = new Size(560, 488);

            Font fLbl = font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            Font fBold = font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            Font fSmall = font("Microsoft YaHei UI", 8.6f, FontStyle.Regular);

            // 第 1 行：卡片名称
            var lbName = new Label();
            lbName.Text = "名称：";
            lbName.Font = fLbl;
            lbName.SetBounds(16, 18, 78, 22);
            f.Controls.Add(lbName);

            var txtName = new TextBox();
            txtName.Font = fLbl;
            txtName.Text = initTitle ?? "";
            txtName.SetBounds(96, 15, 448, 26);
            f.Controls.Add(txtName);

            // 第 2 行：统一一步导入栏
            var lbImport = new Label();
            lbImport.Text = "来源：";
            lbImport.Font = fLbl;
            lbImport.SetBounds(16, 54, 78, 22);
            f.Controls.Add(lbImport);

            var btnPickAny = new Button();
            btnPickAny.Text = "选择图片 / GIF…";
            btnPickAny.Font = fLbl;
            btnPickAny.BackColor = Color.FromArgb(232, 242, 255);
            btnPickAny.ForeColor = Color.FromArgb(20, 66, 136);
            btnPickAny.SetBounds(96, 49, 164, 30);
            f.Controls.Add(btnPickAny);

            var btnPasteAny = new Button();
            btnPasteAny.Text = "从剪贴板导入";
            btnPasteAny.Font = fLbl;
            btnPasteAny.SetBounds(268, 49, 136, 30);
            f.Controls.Add(btnPasteAny);

            var lbDropHint = new Label();
            lbDropHint.Text = "支持拖入图片";
            lbDropHint.Font = fSmall;
            lbDropHint.ForeColor = Color.FromArgb(110, 122, 138);
            lbDropHint.SetBounds(412, 55, 94, 22);
            f.Controls.Add(lbDropHint);

            var btnImgHelp = new Button();
            btnImgHelp.Text = "?";
            btnImgHelp.Font = font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            btnImgHelp.SetBounds(514, 49, 30, 30);
            btnImgHelp.Click += delegate { ShowCustomImageHelpDialog(f); };
            f.Controls.Add(btnImgHelp);

            var dlgTip = new ToolTip();
            dlgTip.InitialDelay = 300;
            dlgTip.SetToolTip(btnPasteAny, "快捷键：窗口内直接按 Ctrl+V 导入图片或直链");
            dlgTip.SetToolTip(btnImgHelp, "工作原理与使用说明");
            f.Disposed += delegate { dlgTip.Dispose(); };

            // 第 3 行：智能存储推荐横幅
            var banner = new ImageGuideBanner(fSmall);
            banner.SetBounds(16, 88, 528, 48);
            f.Controls.Add(banner);

            // 第 4 行：存储方式分段切换
            var segMode = new RxSegmentedControl();
            segMode.Items = new string[]
            {
                "本地图片（静图推荐）",
                "图床直链（GIF 动图推荐）"
            };
            segMode.SetBounds(16, 144, 528, 34);
            int startSeg = (initKind == 2 || preferUrlMode) ? 1 : 0;
            segMode.SetSelectedSilent(startSeg);
            f.Controls.Add(segMode);

            // 第 5 行 A：本地直发面板
            var pLocal = new Panel();
            pLocal.SetBounds(16, 186, 528, 86);
            f.Controls.Add(pLocal);

            var lbPath = new Label();
            lbPath.Text = "当前文件：";
            lbPath.Font = fLbl;
            lbPath.SetBounds(0, 7, 78, 22);
            pLocal.Controls.Add(lbPath);

            var txtPath = new TextBox();
            txtPath.Font = fLbl;
            txtPath.ReadOnly = true;
            txtPath.Text = (initKind == 1 && !string.IsNullOrEmpty(initSrc)) ? initSrc : "尚未选择图片";
            txtPath.SetBounds(80, 4, 448, 26);
            pLocal.Controls.Add(txtPath);

            var lbLocalGuide = new Label();
            lbLocalGuide.Text = "图片保存在本地目录，点卡片后在游戏聊天框按 Ctrl+V 发送。\r\n"
                              + "适合截图和静态表情，GIF 动图请切到右侧“图床直链”。";
            lbLocalGuide.Font = fSmall;
            lbLocalGuide.ForeColor = Color.FromArgb(95, 108, 126);
            lbLocalGuide.SetBounds(80, 35, 448, 48);
            pLocal.Controls.Add(lbLocalGuide);

            // 第 5 行 B：图床直链面板
            var pUrl = new Panel();
            pUrl.SetBounds(16, 186, 528, 86);
            f.Controls.Add(pUrl);

            var lbUrl = new Label();
            lbUrl.Text = "图片直链：";
            lbUrl.Font = fLbl;
            lbUrl.SetBounds(0, 7, 78, 22);
            pUrl.Controls.Add(lbUrl);

            var txtUrl = new TextBox();
            txtUrl.Font = fLbl;
            txtUrl.Text = (initKind == 2) ? initSrc : "";
            txtUrl.SetBounds(80, 4, 240, 26);
            pUrl.Controls.Add(txtUrl);

            var btnUploadNow = new Button();
            btnUploadNow.Text = "上传生成直链";
            btnUploadNow.Font = fLbl;
            btnUploadNow.BackColor = Color.FromArgb(232, 242, 255);
            btnUploadNow.ForeColor = Color.FromArgb(20, 66, 136);
            btnUploadNow.SetBounds(326, 3, 122, 28);
            pUrl.Controls.Add(btnUploadNow);

            var btnTestUrl = new Button();
            btnTestUrl.Text = "预览";
            btnTestUrl.Font = fLbl;
            btnTestUrl.SetBounds(454, 3, 74, 28);
            pUrl.Controls.Add(btnTestUrl);

            var lbUrlGuide = new Label();
            lbUrlGuide.Text = "自动免费上传：2 MB 以内走 PICUI，2~10 MB 走 RX 图床（单 IP 限 100 MB）。\r\n"
                            + "也可直接粘贴已有链接；已选图时直接点“保存”会自动上传。";
            lbUrlGuide.Font = fSmall;
            lbUrlGuide.ForeColor = Color.FromArgb(95, 108, 126);
            lbUrlGuide.SetBounds(80, 38, 448, 44);
            pUrl.Controls.Add(lbUrlGuide);

            // 第 6 行：实时动态预览区
            var grpPrev = new GroupBox();
            grpPrev.Text = "预览";
            grpPrev.Font = fLbl;
            grpPrev.SetBounds(16, 278, 528, 156);
            f.Controls.Add(grpPrev);

            var picBox = new PictureBox();
            picBox.SizeMode = PictureBoxSizeMode.Zoom;
            picBox.BorderStyle = BorderStyle.FixedSingle;
            picBox.BackColor = Color.FromArgb(248, 250, 253);
            picBox.SetBounds(12, 22, 216, 122);
            grpPrev.Controls.Add(picBox);

            var lbPrevInfo = new Label();
            lbPrevInfo.Text = "暂无预览";
            lbPrevInfo.Font = fSmall;
            lbPrevInfo.ForeColor = Color.FromArgb(95, 108, 126);
            lbPrevInfo.SetBounds(240, 24, 276, 120);
            grpPrev.Controls.Add(lbPrevInfo);

            // 第 7 行：底部保存确认栏
            var btnQuota = new Button();
            btnQuota.Text = "图床配额…";
            btnQuota.Font = fSmall;
            btnQuota.SetBounds(16, 442, 98, 32);
            btnQuota.Click += delegate
            {
                ImageQuotaDialog.Show(f, paths, imageStore, null, font, applyTheme, null);
            };
            f.Controls.Add(btnQuota);

            var lbSaveHint = new Label();
            lbSaveHint.Text = "";
            lbSaveHint.Font = fSmall;
            lbSaveHint.ForeColor = Color.FromArgb(95, 108, 126);
            lbSaveHint.SetBounds(122, 448, 206, 22);
            f.Controls.Add(lbSaveHint);

            var btnSave = new Button();
            btnSave.Text = "保存";
            btnSave.Font = fBold;
            btnSave.BackColor = Color.FromArgb(232, 242, 255);
            btnSave.ForeColor = Color.FromArgb(20, 66, 136);
            btnSave.SetBounds(334, 442, 106, 32);

            var btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Font = fLbl;
            btnCancel.SetBounds(448, 442, 96, 32);
            btnCancel.DialogResult = DialogResult.Cancel;

            bool isBusyUploading = false;

            Action clearDlgPrev = delegate
            {
                var old = picBox.Image;
                picBox.Image = null;
                if (old != null) old.Dispose();
                if (dlgPreviewMs != null) { dlgPreviewMs.Dispose(); dlgPreviewMs = null; }
            };

            Func<int, string> formatByteSize = delegate(int len)
            {
                if (len >= 1024 * 1024)
                    return string.Format("{0:0.00} MB", len / (1024.0 * 1024.0));
                return Math.Max(1, len / 1024) + " KB";
            };

            Action<byte[], string> loadBytesPreview = delegate(byte[] raw, string info)
            {
                clearDlgPrev();
                try
                {
                    if (raw == null || raw.Length == 0) { lbPrevInfo.Text = "暂无预览"; return; }
                    var ms = new MemoryStream(raw);
                    var im = ImageService.OpenCardImage(ms);
                    dlgPreviewMs = ms;
                    picBox.Image = im;
                    lbPrevInfo.Text = info
                        + "\r\n尺寸：" + im.Width + " × " + im.Height
                        + "\r\n大小：" + formatByteSize(raw.Length);
                }
                catch (Exception ex)
                {
                    clearDlgPrev();
                    lbPrevInfo.Text = "图片解析失败：" + ex.Message;
                }
            };

            Action refreshSmartUi = delegate
            {
                bool isUrlTab = (segMode.SelectedIndex == 1);
                pLocal.Visible = !isUrlTab;
                pUrl.Visible = isUrlTab;

                string uTrim = (txtUrl.Text ?? "").Trim();
                bool hasValidUrl = ImageService.IsSafeRemoteImageUrl(uTrim);
                bool hasLocalBytes = (importedBytes != null && importedBytes.Length > 0);
                bool hasLocalSource = hasLocalBytes || !string.IsNullOrEmpty(stagedLocalRel);
                bool hasAny = hasLocalSource || hasValidUrl;
                bool effectiveGif = hasLocalBytes
                    ? currentIsGif
                    : (!string.IsNullOrEmpty(stagedLocalRel) ? ImageService.IsGifSource(stagedLocalRel) : (hasValidUrl && ImageService.IsGifSource(uTrim)));

                if (!hasAny)
                {
                    banner.SetState(0, "选择、Ctrl+V 粘贴或拖入图片即可。静图默认存本地，GIF 动图走图床直链。");
                }
                else if (effectiveGif)
                {
                    if (isUrlTab)
                        banner.SetState(2, "GIF 动图需走图床直链，粘贴到游戏聊天框才能保留动画。");
                    else
                        banner.SetState(3, "注意：GIF 存本地只能发静态第一帧，保留动画请切到“图床直链”。");
                }
                else
                {
                    if (!isUrlTab)
                        banner.SetState(1, "静态图片，直接存本地即可，免上传且不会失效。");
                    else
                        banner.SetState(3, "这是静态图，存本地就能直接 Ctrl+V 发送，没必要传图床。");
                }

                if (!isBusyUploading)
                {
                    bool alreadyUploadedSame = hasLocalBytes
                        && !string.IsNullOrEmpty(uploadedUrlForCurrent)
                        && string.Equals(uTrim, uploadedUrlForCurrent, StringComparison.Ordinal);
                    if (alreadyUploadedSame)
                    {
                        btnUploadNow.Text = "已生成直链";
                        btnUploadNow.Enabled = false;
                    }
                    else if (hasLocalBytes)
                    {
                        btnUploadNow.Text = "上传生成直链";
                        btnUploadNow.Enabled = true;
                    }
                    else
                    {
                        btnUploadNow.Text = "选图并上传…";
                        btnUploadNow.Enabled = true;
                    }
                }

                if (!isUrlTab)
                {
                    if (hasLocalSource)
                        lbSaveHint.Text = effectiveGif ? "保存完整 GIF，复制首帧" : "存入本地目录";
                    else if (hasValidUrl)
                        lbSaveHint.Text = "下载并存入本地目录";
                    else
                        lbSaveHint.Text = "请先选择图片";
                }
                else
                {
                    bool needUpload = hasLocalBytes && (!hasValidUrl || (hasFreshImport && string.IsNullOrEmpty(uploadedUrlForCurrent)));
                    if (needUpload)
                    {
                        lbSaveHint.Text = (importedBytes.Length > ImageHostingService.PICUI_GUEST_MAX_BYTES)
                            ? "保存时自动上传至 RX 图床"
                            : "保存时自动上传至 PICUI";
                    }
                    else if (hasValidUrl)
                    {
                        lbSaveHint.Text = "保存直链卡片";
                    }
                    else
                    {
                        lbSaveHint.Text = "请先选择图片或粘贴直链";
                    }
                }
            };

            segMode.SelectedIndexChanged += delegate { refreshSmartUi(); };
            txtUrl.TextChanged += delegate {
                previewGeneration++;
                btnTestUrl.Text = "预览";
                btnTestUrl.Enabled = !isBusyUploading;
                // 手动填入另一条直链后，不再把之前选中的本地文件当作待上传图片。
                string editedUrl = txtUrl.Text.Trim();
                if (editedUrl.Length > 0 && editedUrl != uploadedUrlForCurrent)
                {
                    hasFreshImport = false;
                    stagedLocalRel = "";
                    txtPath.Text = "尚未选择图片";
                }
                if (!hasFreshImport && uploadedUrlForCurrent != txtUrl.Text.Trim())
                {
                    importedBytes = null;
                    uploadedUrlForCurrent = uploadedDelToken = "";
                    if (string.IsNullOrEmpty(stagedLocalRel)) clearDlgPrev();
                }
                refreshSmartUi();
            };
            f.FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (isBusyUploading && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            };
            Action<Action> onDialog = delegate(Action action) {
                try { f.BeginInvoke(new MethodInvoker(delegate { if (!f.IsDisposed && f.Visible) action(); })); }
                catch (InvalidOperationException) { } // 预览返回时窗口可能已释放
            };

            Action<bool> setUploadUi = delegate(bool uploading)
            {
                isBusyUploading = uploading;
                if (uploading) previewGeneration++;
                bool en = !uploading;
                txtUrl.ReadOnly = uploading;
                txtName.ReadOnly = uploading;
                btnCancel.Enabled = en;
                btnTestUrl.Text = "预览";
                btnPickAny.Enabled = en;
                btnPasteAny.Enabled = en;
                btnUploadNow.Enabled = en;
                btnTestUrl.Enabled = en;
                btnSave.Enabled = en;
                segMode.Enabled = en;
                if (uploading)
                {
                    btnUploadNow.Text = "上传中…";
                    btnSave.Text = "上传中…";
                }
                else
                {
                    btnSave.Text = "保存";
                    refreshSmartUi();
                }
            };

            Func<byte[], string, string, string, bool> tryAcceptImportedBytes = delegate(byte[] raw, string fileName, string sourceDisplay, string autoTitle)
            {
                if (raw == null || raw.Length == 0)
                {
                    MessageBox.Show(f, "图片文件为空。", "导入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                try
                {
                    using (var vms = new MemoryStream(raw))
                    using (var test = ImageService.OpenCardImage(vms))
                    {
                        if (test.Width <= 0 || test.Height <= 0)
                            throw new Exception("无效的图片尺寸");
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(f, "无法识别图片格式（支持 PNG / JPG / BMP / GIF）：\r\n" + ex.Message, "导入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }

                previewGeneration++;
                btnTestUrl.Text = "预览";
                btnTestUrl.Enabled = true;
                importedBytes = raw;
                importedFileName = fileName ?? "image.png";
                hasFreshImport = true;
                stagedLocalRel = "";
                uploadedUrlForCurrent = "";
                uploadedDelToken = "";
                currentIsGif = ImageService.IsGifBytes(raw) || ImageService.IsGifSource(importedFileName);

                txtPath.Text = sourceDisplay;
                txtUrl.Text = "";
                if (txtName.Text.Trim().Length == 0 && !string.IsNullOrEmpty(autoTitle))
                    txtName.Text = autoTitle;

                int recKind = preferUrlMode ? 2 : ImageService.RecommendImageStorageKind(currentIsGif);
                preferUrlMode = false;
                segMode.SetSelectedSilent(recKind == 2 ? 1 : 0);

                string routeHint = currentIsGif
                    ? ((raw.Length > ImageHostingService.PICUI_GUEST_MAX_BYTES)
                        ? "GIF 动图（保存将走 RX 图床）"
                        : "GIF 动图（保存将走 PICUI）")
                    : "静态图片";
                loadBytesPreview(raw, routeHint);
                refreshSmartUi();
                return true;
            };

            Action<string> pullUrlPreviewAsync = delegate(string u)
            {
                int generation = ++previewGeneration;
                btnTestUrl.Enabled = false;
                btnTestUrl.Text = "加载中…";
                lbPrevInfo.Text = "正在加载预览…";
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        byte[] raw = ImageService.DownloadRemoteImageBytes(u);
                        if (raw == null || raw.Length == 0) throw new Exception("未获取到有效图片数据");
                        bool cached = imageStore.CacheImage(u, raw);
                            onDialog(delegate
                            {
                                if (generation != previewGeneration || txtUrl.Text.Trim() != u) return;
                                btnTestUrl.Enabled = true;
                                btnTestUrl.Text = "预览";
                                bool gif = ImageService.IsGifBytes(raw) || ImageService.IsGifSource(u);
                                if (!hasFreshImport)
                                {
                                    importedBytes = raw;
                                    importedFileName = gif ? "remote.gif" : "remote.png";
                                    currentIsGif = gif;
                                    uploadedUrlForCurrent = u;
                                }
                                loadBytesPreview(raw, (gif ? "直链 GIF 动图" : "直链静态图") + (cached ? "（已缓存）" : "（仅预览，缓存失败）"));
                                refreshSmartUi();
                            });
                    }
                    catch (Exception ex)
                    {
                            onDialog(delegate
                            {
                                if (generation != previewGeneration) return;
                                btnTestUrl.Enabled = true;
                                btnTestUrl.Text = "预览";
                                lbPrevInfo.Text = "预览失败：" + ex.Message;
                            });
                    }
                });
            };

            Action<bool> startUploadCurrentAsync = delegate(bool autoCloseOnSuccess)
            {
                if (importedBytes == null || importedBytes.Length == 0) return;
                byte[] raw = importedBytes;
                string fn = string.IsNullOrEmpty(importedFileName) ? (currentIsGif ? "upload.gif" : "upload.png") : importedFileName;
                bool useCf = raw.Length > ImageHostingService.PICUI_GUEST_MAX_BYTES;
                loadBytesPreview(raw, useCf ? "正在上传至 RX 图床…" : "正在上传至 PICUI…");
                setUploadUi(true);

                ThreadPool.QueueUserWorkItem(delegate
                {
                    string hostLabel, quotaNote, newDelToken, err;
                    string uploadedUrl;
                    try { uploadedUrl = ImageHostingService.UploadImageBytesAuto(raw, fn, out hostLabel, out quotaNote, out newDelToken, out err); }
                    catch (Exception ex) { uploadedUrl = hostLabel = quotaNote = newDelToken = ""; err = ex.GetType().Name; }
                    bool protectedToken = true;
                    if (!string.IsNullOrEmpty(uploadedUrl))
                    {
                        if (useCf && !string.IsNullOrEmpty(newDelToken))
                        {
                            try { protectedToken = imageStore.RememberUpload(uploadedUrl, newDelToken); }
                            catch (Exception) { protectedToken = false; }
                        }
                        else if (useCf) newDelToken = imageStore.FindDeleteToken(uploadedUrl);
                        imageStore.CacheImage(uploadedUrl, raw);
                    }
                        onDialog(delegate
                        {
                            setUploadUi(false);
                            if (!string.IsNullOrEmpty(uploadedUrl))
                            {
                                uploadedUrlForCurrent = uploadedUrl;
                                uploadedDelToken = newDelToken ?? "";
                                segMode.SetSelectedSilent(1);
                                txtUrl.Text = uploadedUrl;
                                loadBytesPreview(raw, "已上传至 " + hostLabel + quotaNote);
                                if (!protectedToken)
                                    MessageBox.Show(f, "图片已上传，但未能暂存删除凭证。请立即保存直链卡片，取消或换图将失去删除权限。", "请保存卡片", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                else if (!autoCloseOnSuccess && uploadedDelToken.Length > 0)
                                    banner.SetState(2, "直链已生成。取消后可重新上传同一张图片找回删除凭证。");
                                if (autoCloseOnSuccess)
                                {
                                    string nm = (txtName.Text ?? "").Trim();
                                    if (nm.Length == 0) nm = currentIsGif ? "GIF动图" : "图片";
                                    resTitle = nm;
                                    resBody = CustomBody.BuildUrlImageBody(uploadedUrl, uploadedDelToken);
                                    ok = true;
                                    f.DialogResult = DialogResult.OK;
                                    f.Close();
                                }
                            }
                            else
                            {
                                lbPrevInfo.Text = "上传失败：" + err;
                                MessageBox.Show(f, "上传图床失败：" + err, "上传失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }
                        });
                });
            };

            Func<bool> tryFinishLocalSave = delegate
            {
                string nm = (txtName.Text ?? "").Trim();
                if (nm.Length == 0)
                {
                    MessageBox.Show(f, "请输入卡片名称。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    txtName.Focus();
                    return false;
                }
                string rel = stagedLocalRel;
                try
                {
                    if (hasFreshImport && importedBytes != null && importedBytes.Length > 0)
                    {
                        rel = imageStore.SaveImageBytesToStore(importedBytes, importedFileName);
                    }
                    else if (string.IsNullOrEmpty(rel))
                    {
                        if (importedBytes != null && importedBytes.Length > 0)
                        {
                            rel = imageStore.SaveImageBytesToStore(importedBytes, importedFileName);
                        }
                        else
                        {
                            string u = (txtUrl.Text ?? "").Trim();
                            if (ImageService.IsSafeRemoteImageUrl(u))
                            {
                                setUploadUi(true);
                                btnSave.Text = "下载中…";
                                btnUploadNow.Text = "下载中…";
                                lbPrevInfo.Text = "正在下载并保存到本地…";
                                ThreadPool.QueueUserWorkItem(delegate {
                                    try
                                    {
                                        byte[] dl = ImageService.DownloadRemoteImageBytes(u);
                                        string saved = imageStore.SaveImageBytesToStore(dl, ImageService.IsGifBytes(dl) ? "remote.gif" : "remote.png");
                                        bool claimed = false;
                                        try
                                        {
                                            f.Invoke(new MethodInvoker(delegate {
                                                if (f.IsDisposed || !f.Visible) return;
                                                setUploadUi(false);
                                                resTitle = nm;
                                                uncommittedBody = resBody = CustomBody.BuildLocalImageBody(saved);
                                                claimed = ok = true;
                                                f.DialogResult = DialogResult.OK;
                                                f.Close();
                                            }));
                                        }
                                        finally { if (!claimed) DiscardNewImage(saved); }
                                    }
                                    catch (Exception ex)
                                    {
                                        string message = ex.Message;
                                        onDialog(delegate {
                                            setUploadUi(false);
                                            lbPrevInfo.Text = "下载失败，可检查直链后重试";
                                            MessageBox.Show(f, message, "保存图片失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                        });
                                    }
                                });
                                return false;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(f, "保存图片到本地目录失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }
                if (string.IsNullOrEmpty(rel))
                {
                    MessageBox.Show(f, "请先在上方导入一张图片（选择文件、剪贴板导入或拖入窗口）。", "尚未选择图片", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                resTitle = nm;
                resBody = CustomBody.BuildLocalImageBody(rel);
                if (rel != stagedLocalRel) uncommittedBody = resBody;
                ok = true;
                f.DialogResult = DialogResult.OK;
                f.Close();
                return true;
            };

            Action openPickDialog = delegate
            {
                using (var ofd = new OpenFileDialog())
                {
                    ofd.Title = "选择图片或 GIF 动图（自动匹配最佳存储方式）";
                    ofd.Filter = "图片与 GIF (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*";
                    if (ofd.ShowDialog(f) == DialogResult.OK && !string.IsNullOrEmpty(ofd.FileName))
                    {
                        try
                        {
                            byte[] raw = ImageService.ReadLocalImage(ofd.FileName);
                            tryAcceptImportedBytes(raw, Path.GetFileName(ofd.FileName), ofd.FileName, Path.GetFileNameWithoutExtension(ofd.FileName));
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(f, "读取文件失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }
                }
            };

            btnPickAny.Click += delegate { openPickDialog(); };

            Func<bool, bool> doImportFromClipboard = delegate(bool silentIfNotImage)
            {
                try
                {
                    if (Clipboard.ContainsFileDropList())
                    {
                        var files = Clipboard.GetFileDropList();
                        if (files != null && files.Count > 0)
                        {
                            for (int fi = 0; fi < files.Count; fi++)
                            {
                                string fp = files[fi];
                                string ext = (Path.GetExtension(fp) ?? "").ToLowerInvariant();
                                if (File.Exists(fp) && (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif"))
                                {
                                    byte[] raw = ImageService.ReadLocalImage(fp);
                                    tryAcceptImportedBytes(raw, Path.GetFileName(fp), fp, Path.GetFileNameWithoutExtension(fp));
                                    return true;
                                }
                            }
                        }
                    }
                    if (Clipboard.ContainsImage())
                    {
                        using (Image cim = Clipboard.GetImage())
                        if (cim != null)
                        {
                            ImageService.CheckImageDimensions(cim.Width, cim.Height);
                            byte[] pngBytes;
                            using (var bmp = new Bitmap(cim))
                            using (var ms = new MemoryStream())
                            {
                                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                                pngBytes = ms.ToArray();
                            }
                            tryAcceptImportedBytes(pngBytes, "clipboard.png", "（剪贴板图片，将存为本地 PNG）", "截图 " + DateTime.Now.ToString("HH-mm-ss"));
                            return true;
                        }
                    }
                    if (Clipboard.ContainsText())
                    {
                        string ct = (Clipboard.GetText() ?? "").Trim();
                        if (ImageService.IsSafeRemoteImageUrl(ct))
                        {
                            hasFreshImport = false;
                            stagedLocalRel = "";
                            importedBytes = null;
                            uploadedDelToken = "";
                            uploadedUrlForCurrent = ct;
                            segMode.SetSelectedSilent(1);
                            txtUrl.Text = ct;
                            if (txtName.Text.Trim().Length == 0)
                                txtName.Text = ImageService.IsGifSource(ct) ? ("动图 " + DateTime.Now.ToString("HH-mm-ss")) : ("网络图 " + DateTime.Now.ToString("HH-mm-ss"));
                            refreshSmartUi();
                            pullUrlPreviewAsync(ct);
                            return true;
                        }
                    }
                    if (!silentIfNotImage)
                        MessageBox.Show(f, "剪贴板中未检测到图片、图片文件或 https:// 图片直链。", "剪贴板为空", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return false;
                }
                catch (Exception ex)
                {
                    if (!silentIfNotImage)
                        MessageBox.Show(f, "读取剪贴板失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            };

            btnPasteAny.Click += delegate
            {
                if (!isBusyUploading) doImportFromClipboard(false);
            };

            f.KeyPreview = true;
            f.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.V)
                {
                    if (isBusyUploading)
                    {
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                        return;
                    }
                    if (txtName.Focused) return;
                    bool inTextBox = (f.ActiveControl is TextBoxBase);
                    bool imported = doImportFromClipboard(inTextBox);
                    if (imported || !inTextBox)
                    {
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                    }
                }
            };

            f.DragEnter += delegate(object s, DragEventArgs e)
            {
                if (isBusyUploading) { e.Effect = DragDropEffects.None; return; }
                if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                    e.Effect = DragDropEffects.Copy;
                else
                    e.Effect = DragDropEffects.None;
            };
            f.DragDrop += delegate(object s, DragEventArgs e)
            {
                if (isBusyUploading || e.Data == null) return;
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length == 0) return;
                for (int fi = 0; fi < files.Length; fi++)
                {
                    string fp = files[fi];
                    string ext = (Path.GetExtension(fp) ?? "").ToLowerInvariant();
                    if (File.Exists(fp) && (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif"))
                    {
                        try
                        {
                            byte[] raw = ImageService.ReadLocalImage(fp);
                            tryAcceptImportedBytes(raw, Path.GetFileName(fp), fp, Path.GetFileNameWithoutExtension(fp));
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(f, "读取拖入文件失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        return;
                    }
                }
                MessageBox.Show(f, "请拖入 PNG / JPG / BMP / GIF 格式的图片文件。", "不支持的文件", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            btnUploadNow.Click += delegate
            {
                if (isBusyUploading) return;
                if (importedBytes == null || importedBytes.Length == 0)
                {
                    using (var ofd = new OpenFileDialog())
                    {
                        ofd.Title = "选择要上传到图床的图片或 GIF";
                        ofd.Filter = "图片与 GIF (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*";
                        if (ofd.ShowDialog(f) != DialogResult.OK || string.IsNullOrEmpty(ofd.FileName))
                            return;
                        try
                        {
                            byte[] raw = ImageService.ReadLocalImage(ofd.FileName);
                            if (!tryAcceptImportedBytes(raw, Path.GetFileName(ofd.FileName), ofd.FileName, Path.GetFileNameWithoutExtension(ofd.FileName)))
                                return;
                            segMode.SetSelectedSilent(1);
                            refreshSmartUi();
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(f, "读取文件失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                    }
                }

                // 引导：普通静态图片提示改存本地，省图床配额且不失效
                if (!currentIsGif)
                {
                    DialogResult dr = MessageBox.Show(
                        f,
                        "这是静态图，存本地就能在游戏里直接 Ctrl+V 发送，免上传也不会失效。\r\n\r\n"
                        + "改存本地吗？（“是”存本地，“否”继续传图床）",
                        "存储建议",
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Information,
                        MessageBoxDefaultButton.Button1);
                    if (dr == DialogResult.Cancel) return;
                    if (dr == DialogResult.Yes)
                    {
                        segMode.SelectedIndex = 0;
                        return;
                    }
                }

                startUploadCurrentAsync(false);
            };

            btnTestUrl.Click += delegate
            {
                string u = (txtUrl.Text ?? "").Trim();
                if (!ImageService.IsSafeRemoteImageUrl(u))
                {
                    MessageBox.Show(f, "请输入以 https:// 开头的完整图片直链。", "地址无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                pullUrlPreviewAsync(u);
            };

            // 初始加载（拖入预填 / 编辑本地图 / 编辑直链图）
            if (!string.IsNullOrEmpty(prefillFilePath) && File.Exists(prefillFilePath))
            {
                try
                {
                    byte[] raw = ImageService.ReadLocalImage(prefillFilePath);
                    tryAcceptImportedBytes(raw, Path.GetFileName(prefillFilePath), prefillFilePath, Path.GetFileNameWithoutExtension(prefillFilePath));
                }
                catch { }
            }
            else if (initKind == 1 && !string.IsNullOrEmpty(initSrc))
            {
                string fp = paths.ResolveLocalImagePath(initSrc);
                if (File.Exists(fp))
                {
                    try
                    {
                        byte[] raw = ImageService.ReadLocalImage(fp);
                        importedBytes = raw;
                        importedFileName = Path.GetFileName(fp);
                        currentIsGif = ImageService.IsGifBytes(raw) || ImageService.IsGifSource(fp);
                        loadBytesPreview(raw, currentIsGif
                            ? "本地 GIF（仅发静态首帧）"
                            : "本地静态图片");
                    }
                    catch { }
                }
            }
            else if (initKind == 2 && !string.IsNullOrEmpty(initSrc))
            {
                uploadedUrlForCurrent = initSrc;
                currentIsGif = ImageService.IsGifSource(initSrc);
                byte[] cachedImage = imageStore.ReadCached(initSrc);
                if (cachedImage != null)
                {
                    importedBytes = cachedImage;
                    currentIsGif = ImageService.IsGifBytes(cachedImage) || currentIsGif;
                    importedFileName = currentIsGif ? "cached.gif" : "cached.png";
                    loadBytesPreview(cachedImage, currentIsGif ? "直链 GIF 动图（已缓存）" : "直链静态图（已缓存）");
                }
                else
                {
                    f.Shown += delegate { pullUrlPreviewAsync(initSrc); };
                }
            }

            btnSave.Click += delegate
            {
                if (isBusyUploading) return;
                string nm = (txtName.Text ?? "").Trim();
                if (nm.Length == 0)
                {
                    MessageBox.Show(f, "请输入卡片名称。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    txtName.Focus();
                    return;
                }

                if (initDelToken.Length > 0 && (segMode.SelectedIndex == 0 || txtUrl.Text.Trim() != initSrc)
                    && MessageBox.Show(f, "替换后原图仍在云端，原直链将从卡片移除。\r\n如需保留直链卡片，请取消并右键选择“另存为离线卡片”。\r\n\r\n继续替换？",
                        "替换图片", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;

                if (segMode.SelectedIndex == 0)
                {
                    // 本地模式：如果导入的是 GIF 动图，确认是否转为图床直链保留动画
                    bool isGif = (importedBytes != null && importedBytes.Length > 0)
                        ? currentIsGif
                        : (!string.IsNullOrEmpty(stagedLocalRel) && ImageService.IsGifSource(stagedLocalRel));
                    if (isGif && hasFreshImport && importedBytes != null && importedBytes.Length > 0 && uploadedUrlForCurrent.Length == 0)
                    {
                        DialogResult dr = MessageBox.Show(
                            f,
                            "这是 GIF 动图，存本地在游戏里只会发出静态第一帧。\r\n\r\n"
                            + "是否上传图床？“是”生成直链，“否”保存完整 GIF，复制时只取首帧。",
                            "保留动图建议",
                            MessageBoxButtons.YesNoCancel,
                            MessageBoxIcon.Question,
                            MessageBoxDefaultButton.Button1);
                        if (dr == DialogResult.Cancel) return;
                        if (dr == DialogResult.Yes)
                        {
                            segMode.SetSelectedSilent(1);
                            refreshSmartUi();
                            startUploadCurrentAsync(true);
                            return;
                        }
                    }
                    tryFinishLocalSave();
                }
                else
                {
                    string u = (txtUrl.Text ?? "").Trim();
                    bool validUrl = ImageService.IsSafeRemoteImageUrl(u);
                    bool needAutoUpload = (importedBytes != null && importedBytes.Length > 0)
                        && (!validUrl || (hasFreshImport && string.IsNullOrEmpty(uploadedUrlForCurrent)));

                    if (needAutoUpload)
                    {
                        if (!currentIsGif)
                        {
                            DialogResult dr = MessageBox.Show(
                                f,
                                "这是静态图，存本地就能在游戏里直接 Ctrl+V 发送，免上传也不会失效。\r\n\r\n"
                                + "改存本地吗？（“是”存本地，“否”继续传图床）",
                                "存储建议",
                                MessageBoxButtons.YesNoCancel,
                                MessageBoxIcon.Information,
                                MessageBoxDefaultButton.Button1);
                            if (dr == DialogResult.Cancel) return;
                            if (dr == DialogResult.Yes)
                            {
                                segMode.SetSelectedSilent(0);
                                refreshSmartUi();
                                tryFinishLocalSave();
                                return;
                            }
                        }
                        startUploadCurrentAsync(true);
                        return;
                    }

                    if (!validUrl)
                    {
                        MessageBox.Show(f, "请先选择图片或输入以 https:// 开头的直链。", "未设置图片", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        txtUrl.Focus();
                        return;
                    }
                    string tokToSave = "";
                    if (string.Equals(u, uploadedUrlForCurrent, StringComparison.Ordinal) && !string.IsNullOrEmpty(uploadedDelToken))
                        tokToSave = uploadedDelToken;
                    else if (initKind == 2 && string.Equals(u, initSrc, StringComparison.Ordinal) && !string.IsNullOrEmpty(initDelToken))
                        tokToSave = initDelToken;
                    string pendingToken = imageStore.FindDeleteToken(u);
                    if (pendingToken.Length > 0) tokToSave = pendingToken;
                    resTitle = nm;
                    resBody = CustomBody.BuildUrlImageBody(u, tokToSave);
                    ok = true;
                    f.DialogResult = DialogResult.OK;
                    f.Close();
                }
            };
            f.Controls.Add(btnSave);
            f.Controls.Add(btnCancel);

            f.AcceptButton = btnSave;
            f.CancelButton = btnCancel;
            refreshSmartUi();
            applyTheme(f);
            f.ShowDialog(parent);

            clearDlgPrev();
        }

        if (ok)
        {
            outTitle = resTitle;
            outBody = resBody;
        }
        return ok;
    }
}
