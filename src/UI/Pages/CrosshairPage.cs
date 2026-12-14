using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    Control[] vectorFields;
    Label presetState, imageSizeLabel;
    NumericUpDown imageSize;
    bool syncingImageSize;
    Button btnCrossCode, btnCrossLibrary;
    Panel crossParams;
    Button crossEditing;
    Button undoCross, redoCross;
    sealed class CrossHistory
    {
        internal readonly List<CrosshairPreset> Undo = new List<CrosshairPreset>(), Redo = new List<CrosshairPreset>();
        internal object Source;
        internal long At;
    }
    readonly Dictionary<CrosshairPreset, CrossHistory> crossHistories = new Dictionary<CrosshairPreset, CrossHistory>();
    CrosshairPreset deletedCross;
    int deletedCrossIndex;
    bool crossExpanded;
    int revealCross = -1;
    Panel crossScaleRow;
    NumericUpDown crossScale;
    CheckBox crossStroke;

    Panel MakeCrossScaleRow(out NumericUpDown scale, out CheckBox stroke)
    {
        var row = new Panel { Width = 472, Height = 34 };
        var value = new NumericUpDown { Minimum = 50, Maximum = 500, Value = 100, Increment = 5, Left = 64, Top = 5, Width = 56 };
        scale = value;
        stroke = new CheckBox { Text = "同步线宽、点和描边", Checked = true, Left = 128, Top = 4, Width = 136 };
        row.Controls.AddRange(new Control[] { new Label { Text = "缩放 %", Left = 2, Top = 8, Width = 60 }, value, stroke });
        int left = 278;
        foreach (int percent in new int[] { 100, 133, 150, 200, 300 })
        {
            var b = new Button { Text = percent == 100 ? "原始" : percent + "%", Left = left, Top = 2, Width = 51, Height = 29 };
            b.Click += delegate { value.Value = percent; };
            row.Controls.Add(b);
            left += 53;
        }
        row.Width = left;
        return row;
    }

    Panel CreateCrossPanel(Control page, int topY)
    {
        // ================= 准星面板 =================
        var pCross = new Panel();
        pCross.SetBounds(8, topY, page.ClientSize.Width - 16, page.ClientSize.Height - topY - 8);
        pCross.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        page.Controls.Add(pCross);
        pCrossPanel = pCross;
        pCross.Resize += delegate { LayoutCrossPanel(); };

        btnCross = new Button();
        btnCross.Text = "准星开关 (" + KeyName(4) + ")";
        btnCross.Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Bold);
        btnCross.BackColor = Color.FromArgb(228, 242, 255);
        btnCross.ForeColor = Color.FromArgb(24, 64, 128);
        btnCross.FlatStyle = FlatStyle.Flat;
        btnCross.FlatAppearance.BorderColor = Color.FromArgb(140, 185, 240);
        btnCross.SetBounds(8, 4, 170, 36);
        btnCross.Click += delegate { ToggleCross(); };
        pCross.Controls.Add(btnCross);

        var lblColorPick = new Label();
        lblColorPick.Text = "颜色：";
        lblColorPick.SetBounds(322, 12, 48, 22);
        pCross.Controls.Add(lblColorPick);

        cmbColor = new ThemedComboBox();
        cmbColor.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbColor.Items.AddRange(Overlay.ColorNames);
        cmbColor.SelectedIndex = 0;
        cmbColor.SetBounds(372, 9, 110, 26);
        cmbColor.SelectedIndexChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.ColorIndex = cmbColor.SelectedIndex;
            if (crossPreview != null) crossPreview.Invalidate();
            SaveCrossEdit();
            RefreshUi(true);
        };
        pCross.Controls.Add(cmbColor);

        var lblOutline = new Label();
        lblOutline.Text = "描边：";
        lblOutline.SetBounds(496, 12, 58, 22);
        pCross.Controls.Add(lblOutline);

        nCrossOutline = new NumericUpDown();
        nCrossOutline.Minimum = 0; nCrossOutline.Maximum = 2;
        nCrossOutline.Value = overlay.OutlineWidth;
        nCrossOutline.SetBounds(556, 9, 50, 26);
        nCrossOutline.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.OutlineWidth = (int)nCrossOutline.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SaveCrossEdit(nCrossOutline);
        };
        pCross.Controls.Add(nCrossOutline);

        var lblOpacity = new Label();
        lblOpacity.Text = "不透明度 %";
        lblOpacity.SetBounds(610, 12, 76, 22);
        pCross.Controls.Add(lblOpacity);

        nCrossOpacity = new NumericUpDown();
        nCrossOpacity.Minimum = 20; nCrossOpacity.Maximum = 100;
        nCrossOpacity.Increment = 5;
        nCrossOpacity.Value = overlay.OpacityPct;
        nCrossOpacity.SetBounds(686, 9, 52, 26);
        nCrossOpacity.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.OpacityPct = (int)nCrossOpacity.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SaveCrossEdit(nCrossOpacity);
        };
        pCross.Controls.Add(nCrossOpacity);

        var lblStyle = new Label();
        lblStyle.Text = "形状";
        lblStyle.SetBounds(8, 56, 48, 22);
        pCross.Controls.Add(lblStyle);

        cmbStyle = new ThemedComboBox();
        cmbStyle.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbStyle.Items.AddRange(Overlay.Styles);
        cmbStyle.SelectedIndex = 0;
        cmbStyle.SetBounds(58, 54, 180, 26);
        cmbStyle.SelectedIndexChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.StyleIndex = cmbStyle.SelectedIndex;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SaveCrossEdit();
            RefreshUi(true);
        };
        pCross.Controls.Add(cmbStyle);

        var lblThick = new Label();
        lblThick.Text = "线宽：";
        lblThick.SetBounds(256, 56, 48, 22);
        pCross.Controls.Add(lblThick);

        nThick = new NumericUpDown();
        nThick.Minimum = 1; nThick.Maximum = 6;
        nThick.Value = overlay.Thickness;
        nThick.SetBounds(306, 54, 56, 26);
        nThick.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.Thickness = (int)nThick.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SaveCrossEdit(nThick);
        };
        pCross.Controls.Add(nThick);

        var lblLen = new Label();
        lblLen.Text = "臂长：";
        lblLen.SetBounds(378, 56, 48, 22);
        pCross.Controls.Add(lblLen);

        nLen = new NumericUpDown();
        nLen.Minimum = 1; nLen.Maximum = 40;
        nLen.Value = overlay.Length;
        nLen.SetBounds(428, 54, 56, 26);
        nLen.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.Length = (int)nLen.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SaveCrossEdit(nLen);
        };
        pCross.Controls.Add(nLen);

        var lblGap = new Label();
        lblGap.Text = "间隙：";
        lblGap.SetBounds(500, 56, 48, 22);
        pCross.Controls.Add(lblGap);

        nGap = new NumericUpDown();
        nGap.Minimum = 0; nGap.Maximum = 30;
        nGap.Value = overlay.Gap;
        nGap.SetBounds(550, 54, 56, 26);
        nGap.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.Gap = (int)nGap.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SaveCrossEdit(nGap);
        };
        pCross.Controls.Add(nGap);

        var lblDot = new Label();
        lblDot.Text = "中心点：";
        lblDot.SetBounds(614, 56, 58, 22);
        pCross.Controls.Add(lblDot);

        nDot = new NumericUpDown();
        nDot.Minimum = 0; nDot.Maximum = 8;
        nDot.Value = overlay.DotSize;
        nDot.SetBounds(674, 54, 54, 26);
        nDot.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.DotSize = (int)nDot.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SaveCrossEdit(nDot);
        };
        pCross.Controls.Add(nDot);

        vectorFields = new Control[] { lblColorPick, cmbColor, lblOutline, nCrossOutline,
            lblStyle, cmbStyle, lblThick, nThick, lblLen, nLen, lblGap, nGap, lblDot, nDot };
        imageSizeLabel = new Label { Text = "图片长边 (px)" };
        imageSizeLabel.SetBounds(196, 12, 106, 24);
        imageSize = new NumericUpDown { Minimum = 8, Maximum = 140, Increment = 2 };
        imageSize.SetBounds(304, 9, 66, 26);
        imageSize.ValueChanged += delegate
        {
            if (syncingImageSize || suppressSettingsSave || overlay.CustomImage == null) return;
            // 旧版方案以臂长和间隙之和保存图片半径，继续使用原有字段。
            int radius = ((int)imageSize.Value + 1) / 2;
            overlay.Gap = Math.Max(radius - 40, Math.Min(overlay.Gap, radius - 3));
            overlay.Length = radius - overlay.Gap;
            suppressSettingsSave = true;
            try { nLen.Value = overlay.Length; nGap.Value = overlay.Gap; }
            finally { suppressSettingsSave = false; }
            overlay.Invalidate(); crossPreview.Invalidate(); SaveCrossEdit(imageSize);
        };
        pCross.Controls.AddRange(new Control[] { imageSizeLabel, imageSize });

        crossPreview = new CrosshairPreview(overlay);
        crossPreview.SetBounds(8, 96, 210, 210);
        crossPreview.Cursor = Cursors.Hand;
        crossPreview.MouseClick += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || overlay.CustomImage != null) return;
            overlay.CycleColor();
            suppressSettingsSave = true;
            if (cmbColor != null) cmbColor.SelectedIndex = overlay.ColorIndex;
            suppressSettingsSave = false;
            crossPreview.Invalidate();
            SaveCrossEdit();
            RefreshUi(true);
        };
        pCross.Controls.Add(crossPreview);

        PaintEventHandler drawCardBorder = delegate(object snd, PaintEventArgs pe)
        {
            var pnl = (Panel)snd;
            pe.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var pen = new Pen(ThemePalette.BorderSubtle, 1f))
                Native.DrawRoundedRect(pe.Graphics, pen, new Rectangle(0, 0, pnl.Width - 1, pnl.Height - 1), 8);
        };

        // 卡片 1：准星多方案预设卡片条
        var cardPreset = new Panel();
        cardPreset.Tag = "rx-surface-card";
        cardPreset.BackColor = ThemePalette.SurfaceAlt;
        cardPreset.SetBounds(230, 96, 514, 112);
        cardPreset.Paint += drawCardBorder;
        pCross.Controls.Add(cardPreset);
        cardCrossPreset = cardPreset;

        var lblPresetHead = new Label();
        lblPresetHead.Text = "准星方案";
        lblPresetHead.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        lblPresetHead.SetBounds(10, 6, 68, 20);
        cardPreset.Controls.Add(lblPresetHead);

        var lblPresetSub = new Label();
        presetState = lblPresetSub;
        lblPresetSub.Text = "单击切换 · 右键管理";
        lblPresetSub.Font = TrackFont("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
        lblPresetSub.ForeColor = Color.Gray;
        lblPresetSub.SetBounds(80, 8, 140, 18);
        cardPreset.Controls.Add(lblPresetSub);

        btnCrossPresetAdd = new Button();
        btnCrossPresetAdd.Text = "复制当前";
        btnCrossPresetAdd.Font = TrackFont("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        btnCrossPresetAdd.BackColor = Color.FromArgb(228, 242, 255);
        btnCrossPresetAdd.ForeColor = Color.FromArgb(24, 64, 128);
        btnCrossPresetAdd.SetBounds(428, 4, 76, 24);
        btnCrossPresetAdd.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnCrossPresetAdd.Click += delegate { AddCrossPresetFromCurrent(); };
        cardPreset.Controls.Add(btnCrossPresetAdd);
        btnCrossLibrary = new Button { Text = "精选库…", Left = 348, Top = 4, Width = 74, Height = 24,
            Anchor = AnchorStyles.Top | AnchorStyles.Right };
        btnCrossLibrary.Click += delegate { ShowCrossLibrary(); };
        cardPreset.Controls.Add(btnCrossLibrary);

        crossPresetStrip = new CrosshairPresetStrip();
        crossPresetStrip.AccessibleName = "我的准星方案";
        crossPresetStrip.Presets = crossPresets;
        crossPresetStrip.ActiveIndex = activeCrossPresetIdx;
        crossPresetStrip.SetBounds(8, 32, 498, 74);
        crossPresetStrip.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        crossPresetStrip.PresetClicked += delegate(int idx) { ApplyCrossPreset(idx, false); };
        crossPresetStrip.PresetMoved += MoveCrossPreset;
        crossPresetStrip.PresetContextRequested += delegate(int idx, Point pt) { ShowCrossPresetContextMenu(idx, pt); };
        cardPreset.Controls.Add(crossPresetStrip);

        // 卡片 2：中心位置微调
        var cardOffset = new Panel();
        cardOffset.Tag = "rx-surface-card";
        cardOffset.BackColor = ThemePalette.SurfaceAlt;
        cardOffset.SetBounds(230, 216, 514, 90);
        cardOffset.Paint += drawCardBorder;
        pCross.Controls.Add(cardOffset);
        cardCrossOffset = cardOffset;

        var lblOffHead = new Label();
        lblOffHead.Text = "中心位置微调";
        lblOffHead.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        lblOffHead.SetBounds(10, 6, 108, 20);
        cardOffset.Controls.Add(lblOffHead);

        lblCrossOffBadge = new Label();
        lblCrossOffBadge.Text = "已居中 (0, 0)";
        lblCrossOffBadge.Font = TrackFont("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
        lblCrossOffBadge.ForeColor = Color.Gray;
        lblCrossOffBadge.TextAlign = ContentAlignment.MiddleRight;
        lblCrossOffBadge.SetBounds(340, 7, 164, 18);
        lblCrossOffBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        cardOffset.Controls.Add(lblCrossOffBadge);

        var tipOff = new ToolTip(uiComponents);
        tipOff.InitialDelay = 300;
        string[] stepLbls = { "←", "↑", "•", "↓", "→" };
        int[] stepDx = { -1, 0, 0, 0, 1 };
        int[] stepDy = { 0, -1, 0, 1, 0 };
        string[] stepTips = { "向左微调 1px", "向上微调 1px", "水平/垂直偏移归零", "向下微调 1px", "向右微调 1px" };
        for (int si = 0; si < stepLbls.Length; si++)
        {
            int dx = stepDx[si], dy = stepDy[si];
            bool isCenterBtn = (dx == 0 && dy == 0);
            var sb = new Button();
            sb.Text = stepLbls[si];
            sb.Font = TrackFont("Microsoft YaHei UI", 9f, isCenterBtn ? FontStyle.Bold : FontStyle.Regular);
            sb.SetBounds(10 + si * 29, 32, 26, 26);
            sb.Click += delegate
            {
                if (isCenterBtn) ResetCrossOffset();
                else AdjustCrossOffset(dx, dy);
            };
            tipOff.SetToolTip(sb, stepTips[si]);
            cardOffset.Controls.Add(sb);
        }

        var lblOffX = new Label();
        lblOffX.Text = "X:";
        lblOffX.SetBounds(166, 35, 18, 20);
        cardOffset.Controls.Add(lblOffX);

        nCrossOffX = new NumericUpDown();
        nCrossOffX.Minimum = Overlay.OffsetMin; nCrossOffX.Maximum = Overlay.OffsetMax;
        nCrossOffX.Value = Overlay.ClampOffset(overlay.OffsetX);
        nCrossOffX.SetBounds(186, 33, 52, 26);
        nCrossOffX.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.OffsetX = Overlay.ClampOffset((int)nCrossOffX.Value);
            overlay.CenterAndRedraw();
            if (crossPreview != null) crossPreview.Invalidate();
            SaveCrossEdit(nCrossOffX);
        };
        cardOffset.Controls.Add(nCrossOffX);

        var lblOffY = new Label();
        lblOffY.Text = "Y:";
        lblOffY.SetBounds(248, 35, 18, 20);
        cardOffset.Controls.Add(lblOffY);

        nCrossOffY = new NumericUpDown();
        nCrossOffY.Minimum = Overlay.OffsetMin; nCrossOffY.Maximum = Overlay.OffsetMax;
        nCrossOffY.Value = Overlay.ClampOffset(overlay.OffsetY);
        nCrossOffY.SetBounds(268, 33, 52, 26);
        nCrossOffY.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.OffsetY = Overlay.ClampOffset((int)nCrossOffY.Value);
            overlay.CenterAndRedraw();
            if (crossPreview != null) crossPreview.Invalidate();
            SaveCrossEdit(nCrossOffY);
        };
        cardOffset.Controls.Add(nCrossOffY);

        var btnCrossOffReset = new Button();
        btnCrossOffReset.Text = "归零";
        btnCrossOffReset.SetBounds(330, 32, 58, 26);
        btnCrossOffReset.Click += delegate { ResetCrossOffset(); };
        cardOffset.Controls.Add(btnCrossOffReset);

        var lblOffHint = new Label();
        lblOffHint.Text = "X 正值向右，Y 正值向下。每次调整都会立即生效。";
        lblOffHint.Font = TrackFont("Microsoft YaHei UI", 8.2f, FontStyle.Regular);
        lblOffHint.ForeColor = Color.Gray;
        lblOffHint.AutoEllipsis = true;
        lblOffHint.SetBounds(10, 65, 494, 18);
        lblOffHint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        cardOffset.Controls.Add(lblOffHint);

        crossScaleRow = MakeCrossScaleRow(out crossScale, out crossStroke);
        EventHandler adjust = delegate {
            if (suppressSettingsSave || syncingImageSize) return;
            overlay.ScalePct = (int)crossScale.Value;
            overlay.ScaleStroke = crossStroke.Checked;
            overlay.CenterAndRedraw();
            crossPreview.Invalidate();
            SaveCrossEdit(crossScale.ContainsFocus ? crossScale : null);
        };
        crossScale.ValueChanged += adjust;
        crossStroke.CheckedChanged += adjust;
        crossParams = new Panel { Tag = "rx-surface-card", BackColor = ThemePalette.SurfaceAlt, Width = 514, Height = 168 };
        crossParams.Paint += drawCardBorder;
        pCross.Controls.Add(crossParams);
        crossEditing = new Button { AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft,
            Font = TrackFont("Microsoft YaHei UI", 9f, FontStyle.Bold) };
        crossEditing.Click += delegate {
            crossExpanded = !crossExpanded;
            LayoutCrossPanel();
            SyncCrossPresetUiState();
        };
        pCross.Controls.Add(crossEditing);
        undoCross = new ToolActionButton { Text = "撤销", Left = 396, Top = 3, Width = 53, Height = 25, Anchor = AnchorStyles.Right | AnchorStyles.Top };
        redoCross = new ToolActionButton { Text = "重做", Left = 452, Top = 3, Width = 53, Height = 25, Anchor = AnchorStyles.Right | AnchorStyles.Top };
        undoCross.Click += delegate { ReplayCrossEdit(false); };
        redoCross.Click += delegate { ReplayCrossEdit(true); };
        tipOff.SetToolTip(undoCross, "撤销当前方案的调整 (Ctrl+Z)");
        tipOff.SetToolTip(redoCross, "重做 (Ctrl+Y)");
        pCross.Controls.AddRange(new Control[] { undoCross, redoCross });
        var advanced = new Button { Text = "高级…", Left = 435, Top = 97, Width = 70, Height = 28, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        advanced.Click += delegate { EditCrossDetails(); };
        crossParams.Controls.Add(advanced);
        advancedCross = advanced;
        crossParams.Controls.AddRange(vectorFields);
        crossParams.Controls.AddRange(new Control[] { lblOpacity, nCrossOpacity, imageSizeLabel, imageSize, crossScaleRow });
        lblStyle.SetBounds(10, 36, 42, 21); cmbStyle.SetBounds(54, 32, 133, 26);
        lblColorPick.SetBounds(201, 36, 46, 21); cmbColor.SetBounds(250, 32, 132, 26);
        lblThick.SetBounds(10, 69, 44, 20); nThick.SetBounds(54, 65, 48, 26);
        lblLen.SetBounds(110, 69, 44, 20); nLen.SetBounds(153, 65, 48, 26);
        lblGap.SetBounds(208, 69, 44, 20); nGap.SetBounds(251, 65, 48, 26);
        lblDot.SetBounds(305, 69, 56, 20); nDot.SetBounds(360, 65, 46, 26);
        lblOutline.SetBounds(10, 102, 58, 21); nCrossOutline.SetBounds(70, 98, 48, 26);
        lblOpacity.SetBounds(170, 102, 80, 21); nCrossOpacity.SetBounds(251, 98, 58, 26);
        imageSizeLabel.SetBounds(10, 36, 100, 24); imageSize.SetBounds(110, 32, 66, 26);
        btnCrossCode = new Button { Text = "导入准星码…" };
        btnCrossCode.Click += delegate { ImportCrossCode(); };
        pCross.Controls.Add(btnCrossCode);
        btnCrossImg = new Button();
        btnCrossImg.Text = "导入图片…";
        btnCrossImg.SetBounds(8, 318, 132, 30);
        btnCrossImg.Click += delegate { ImportCrosshairImage(); };
        pCross.Controls.Add(btnCrossImg);

        btnCrossImgPaste = new Button();
        btnCrossImgPaste.Text = "粘贴图片";
        btnCrossImgPaste.SetBounds(148, 318, 96, 30);
        btnCrossImgPaste.Click += delegate { PasteCrosshairImage(); };
        pCross.Controls.Add(btnCrossImgPaste);

        lblCrossImg = new Label();
        lblCrossImg.UseMnemonic = false;
        lblCrossImg.Text = "当前使用内置样式。导入 PNG 可保留透明效果。";
        lblCrossImg.ForeColor = Color.FromArgb(90, 100, 114);
        lblCrossImg.AutoEllipsis = true;
        lblCrossImg.SetBounds(352, 324, 480, 22);
        pCross.Controls.Add(lblCrossImg);

        lblCrossHint = new Label();
        lblCrossHint.ForeColor = Color.FromArgb(80, 90, 102);
        lblCrossHint.SetBounds(8, 358, 736, 48);
        pCross.Controls.Add(lblCrossHint);
        crossParams.Visible = cardCrossOffset.Visible = false;
        LayoutCrossPanel();
        SyncCrossPresetUiState();
        return pCross;
    }

    void LayoutCrossPanel()
    {
        if (pCrossPanel == null || pCrossPanel.IsDisposed) return;
        int W = pCrossPanel.ClientSize.Width;
        if (W < 300) return;
        if (lblCrossHint == null) return;
        int cw = Math.Max(416, Math.Min(576, W * 55 / 100));
        int right = W - cw - 8;
        int height = Math.Max(318, Math.Min(440, pCrossPanel.ClientSize.Height - 103));
        crossPreview.SetBounds(8, 49, Math.Max(210, right - 20), height);
        int bottom = Math.Max(406, pCrossPanel.ClientSize.Height - 8);
        int editTop = bottom - (crossExpanded ? 266 : 32);
        cardCrossPreset.SetBounds(right, 49, cw, editTop - 57);
        crossPresetStrip.SetBounds(8, 32, cw - 16, cardCrossPreset.Height - 38);
        LayoutPresetCaption();
        crossParams.SetBounds(right, editTop, cw, 168);
        cardCrossOffset.SetBounds(right, editTop + 176, cw, 90);
        crossParams.Visible = cardCrossOffset.Visible = crossExpanded;
        crossEditing.SetBounds(right + 4, editTop + 2, cw - 124, 28);
        undoCross.Anchor = redoCross.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        undoCross.SetBounds(right + cw - 116, editTop + 3, 53, 26);
        redoCross.SetBounds(right + cw - 60, editTop + 3, 53, 26);
        crossEditing.BringToFront(); undoCross.BringToFront(); redoCross.BringToFront();
        btnCrossCode.SetBounds(right, 5, 128, 34);
        btnCrossImg.SetBounds(right + 136, 5, 104, 34);
        btnCrossImgPaste.SetBounds(right + 248, 5, 98, 34);
        crossScaleRow.SetBounds(6, 128, cw - 12, 34);
        int pos = 258;
        crossStroke.Left = 122;
        int shortcuts = cw < 270 + 3 * 53 ? 2 : cw < 270 + 5 * 53 ? 3 : 5;
        int width = (cw - 12 - pos) / shortcuts;
        for (int i = 3; i < 8; i++)
        {
            var b = crossScaleRow.Controls[i];
            bool show = shortcuts == 5 || i == 3 || i == 6 || (shortcuts == 3 && i == 4);
            b.Visible = show;
            if (!show) continue;
            b.SetBounds(pos, 2, width - 2, 29);
            pos += width;
        }
        lblCrossImg.SetBounds(186, 13, Math.Max(0, right - 194), 22);
        lblCrossHint.SetBounds(8, crossPreview.Bottom + 6, right - 16, 44);
    }

    void AdjustCrossOffset(int dx, int dy)
    {
        int nx = Overlay.ClampOffset(overlay.OffsetX + dx);
        int ny = Overlay.ClampOffset(overlay.OffsetY + dy);
        ApplyCrossOffsetValues(nx, ny);
    }

    void ResetCrossOffset()
    {
        if (overlay.OffsetX == 0 && overlay.OffsetY == 0)
        {
            toast.ShowText("准星已处于中心 (0, 0)");
            return;
        }
        ApplyCrossOffsetValues(0, 0);
        toast.ShowText("准星偏移已归零 (0, 0)");
    }

    void ApplyCrossOffsetValues(int ox, int oy)
    {
        suppressSettingsSave = true;
        try
        {
            overlay.OffsetX = Overlay.ClampOffset(ox);
            overlay.OffsetY = Overlay.ClampOffset(oy);
            if (nCrossOffX != null) nCrossOffX.Value = overlay.OffsetX;
            if (nCrossOffY != null) nCrossOffY.Value = overlay.OffsetY;
        }
        finally { suppressSettingsSave = false; }
        overlay.CenterAndRedraw();
        if (crossPreview != null) crossPreview.Invalidate();
        SaveCrossEdit();
    }

    string CrossSummary()
    {
        return crossPresets != null && activeCrossPresetIdx >= 0 && activeCrossPresetIdx < crossPresets.Count
            ? "当前方案：" + crossPresets[activeCrossPresetIdx].Name : "准星方案";
    }

    void LayoutPresetCaption()
    {
        if (btnCrossLibrary == null || crossPresets == null) return;
        presetState.Width = Math.Max(0, btnCrossLibrary.Left - 82);
        presetState.Text = crossPresets.Count + " 个 · 拖动排序 · 右键管理";
    }

    void SyncCrossPresetUiState()
    {
        if (overlay == null) return;
        bool image = overlay.CustomImage != null;
        if (lblCrossImg != null)
        {
            foreach (Control field in vectorFields) field.Visible = !image;
            if (advancedCross != null) advancedCross.Visible = !image;
            imageSize.Visible = imageSizeLabel.Visible = image;
            syncingImageSize = true;
            try {
                crossScaleRow.Visible = !image;
                crossScale.Value = overlay.ScalePct;
                crossStroke.Checked = overlay.ScaleStroke;
                imageSize.Value = Math.Max(8, Math.Min(140, (overlay.Length + overlay.Gap) * 2));
            }
            finally { syncingImageSize = false; }
            lblCrossImg.Text = "导入即新建方案";
            UpdateCrossHint();
        }
        int ox = Overlay.ClampOffset(overlay.OffsetX);
        int oy = Overlay.ClampOffset(overlay.OffsetY);
        if (lblCrossOffBadge != null)
        {
            bool zero = (ox == 0 && oy == 0);
            lblCrossOffBadge.Text = zero
                ? "已居中 (0, 0)"
                : ("偏移 " + (ox >= 0 ? "+" : "") + ox + ", " + (oy >= 0 ? "+" : "") + oy + " px");
            SetDynamicLabelColor(lblCrossOffBadge, zero
                ? Color.FromArgb(110, 122, 138)
                : Color.FromArgb(37, 99, 235));
        }

        if (crossPresets == null || crossPresets.Count == 0)
            crossPresets = CrosshairPreset.CreateDefaultPresets();
        if (activeCrossPresetIdx < 0 || activeCrossPresetIdx >= crossPresets.Count)
            activeCrossPresetIdx = 0;

        if (crossPresetStrip != null)
        {
            LayoutPresetCaption();
            CrossHistory history;
            crossHistories.TryGetValue(crossPresets[activeCrossPresetIdx], out history);
            undoCross.Enabled = history != null && history.Undo.Count > 0;
            redoCross.Enabled = history != null && history.Redo.Count > 0;
            crossEditing.Text = (crossExpanded ? "▾ 收起" : "▸ 展开") + "编辑与中心微调 · " + crossPresets[activeCrossPresetIdx].Name;
            crossPresetStrip.Presets = crossPresets;
            crossPresetStrip.ActiveIndex = activeCrossPresetIdx;
            crossPresetStrip.RefreshRange(revealCross);
            revealCross = -1;
        }
    }

    void ImportCrossCode()
    {
        if (!CanAddCrossPreset()) return;
        using (var dialog = new Form { Text = "导入准星码", ClientSize = new Size(586, 380),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.None, Font = Font })
        using (var draft = new Overlay())
        {
            var title = new Label { Text = "RX / CS / 无畏契约分享码、CS 准星指令或守望先锋中英文参数表", Left = 16, Top = 14, Width = 550 };
            var input = new TextBox { Left = 16, Top = 42, Width = 388, Height = 56, Multiline = true, MaxLength = 1025, ScrollBars = ScrollBars.Vertical };
            var paste = new Button { Text = "粘贴", Left = 412, Top = 42, Width = 96, Height = 32 };
            input.Width = 450; input.AcceptsReturn = true; paste.Left = 474; paste.Height = 27;
            var csExample = new Button { Text = "CS 示例", Left = 474, Top = 72, Width = 96, Height = 27 };
            csExample.Click += delegate { input.Text = CrosshairCode.CsExample; input.Focus(); };
            dialog.Controls.Add(csExample);
            var example = new Button { Text = "守望示例", Left = 474, Top = 102, Width = 96, Height = 27 };
            example.Click += delegate { input.Text = CrosshairCode.OwExample; input.Focus(); };
            dialog.Controls.Add(example);
            var preview = new CrosshairPreview(null) { Left = 16, Top = 112, Width = 150, Height = 166 };
            var zoom = new CrosshairPreview(null) { Left = 172, Top = 112, Width = 150, Height = 166, Magnification = 5 };
            NumericUpDown scale; CheckBox stroke;
            var row = MakeCrossScaleRow(out scale, out stroke);
            row.Location = new Point(16, 288);
            var status = new Label { Left = 334, Top = 114, Width = 240, Height = 82, UseMnemonic = false };
            var tip = new Label { Left = 334, Top = 198, Width = 238, Height = 84,
                Text = "静态近似，保留当前偏移。无畏契约优先取主准星内线，不叠加外线。" };
            var nameLabel = new Label { Text = "方案名", Left = 16, Top = 339, Width = 54 };
            var name = new TextBox { Left = 72, Top = 335, Width = 244, MaxLength = 32 };
            var apply = new Button { Text = "新建并使用", Left = 342, Top = 332, Width = 122, Height = 32, Enabled = false, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "取消", Left = 474, Top = 332, Width = 96, Height = 32, DialogResult = DialogResult.Cancel };
            dialog.Controls.AddRange(new Control[] { title, input, paste, preview, zoom, row, status, tip, nameLabel, name, apply, cancel });
            input.Height = 87;
            foreach (Control c in new Control[] { preview, zoom, row, status, tip, nameLabel, name, apply, cancel }) c.Top += 30;
            dialog.ClientSize = new Size(586, 410);
            dialog.CancelButton = cancel;
            dialog.AcceptButton = apply;
            CrosshairPreset parsed = null;
            string suggested = "";
            bool loading = false, wasRx = false;
            string previousInput = null;
            Action update = delegate {
                if (loading) return;
                string info;
                parsed = CrosshairCode.Parse(input.Text, out info);
                bool ow = parsed != null && parsed.Name == "守望先锋";
                bool rx = parsed != null && parsed.Name == "RX";
                if (input.Text != previousInput && (rx || wasRx))
                {
                    loading = true;
                    try { scale.Value = rx ? parsed.ScalePct : 100; stroke.Checked = !rx || parsed.ScaleStroke; }
                    finally { loading = false; }
                }
                previousInput = input.Text; wasRx = rx;
                tip.Text = rx ? "保留分享者的外观和缩放，沿用你当前的屏幕偏移。" : ow ? "静态近似，中央间隔按半径换算。点和描边的颜色、不透明度可在高级参数中调整。"
                    : input.Text.TrimStart().StartsWith("cl_crosshair", StringComparison.OrdinalIgnoreCase) ? "每行对应一个参数，合起来是一套准星。支持换行或分号分隔。"
                    : "静态近似，保留当前偏移。无畏契约优先取主准星内线，不叠加外线。";
                apply.Enabled = parsed != null;
                zoom.Source = preview.Source = parsed == null ? null : draft;
                if (parsed != null)
                {
                    if (name.Text == suggested)
                    {
                        suggested = CrosshairPreset.UniqueName(crossPresets, (rx ? "RX" : ow ? "守望" : parsed.Name.StartsWith("无畏") ? "瓦" : "CS") + " · " + (parsed.StyleIndex == 0 ? "十字" : Overlay.Styles[parsed.StyleIndex]));
                        name.Text = suggested;
                    }
                    parsed.ScalePct = (int)scale.Value;
                    parsed.ScaleStroke = stroke.Checked;
                    parsed.ApplyScalarToOverlay(draft);
                    info += "\r\n" + Overlay.Styles[parsed.StyleIndex] + (parsed.StyleIndex == 6 ? "" : " · 宽 " + (stroke.Checked ? draft.Scaled(parsed.Thickness) : parsed.Thickness) + " · 长 " + draft.Scaled(parsed.Length) + " · 距 " + draft.Scaled(parsed.Gap))
                        + "\r\n中心点 " + (stroke.Checked ? draft.Scaled(parsed.DotSize) : parsed.DotSize) + " px · 描边 " + (stroke.Checked ? draft.Scaled(parsed.OutlineWidth) : parsed.OutlineWidth) + " px";
                }
                status.Text = info;
                preview.Invalidate();
                zoom.Invalidate();
            };
            scale.ValueChanged += delegate { update(); };
            stroke.CheckedChanged += delegate { update(); };
            input.TextChanged += delegate { update(); };
            paste.Click += delegate {
                try { string text = Clipboard.GetText().Trim(); input.Text = text.Length > 1024 ? "" : text;
                    if (text.Length > 1024) status.Text = "剪贴板内容过长，请只复制准星码"; }
                catch (System.Runtime.InteropServices.ExternalException) { input.Clear(); status.Text = "剪贴板忙，请重试"; }
                input.Focus();
            };
            ThemeDialog(dialog);
            update();
            if (dialog.ShowDialog(this) != DialogResult.OK || parsed == null) return;
            parsed.OffsetX = overlay.OffsetX;
            parsed.OffsetY = overlay.OffsetY;
            parsed.Name = string.IsNullOrWhiteSpace(name.Text) ? suggested : name.Text.Trim();
            CreateCrossPreset(parsed);
        }
    }

    bool ApplyCrossPreset(int idx, bool silent)
    {
        if (crossPresets == null || idx < 0 || idx >= crossPresets.Count) return false;
        string path = crossPresets[idx].CustomImagePath;
        Bitmap loaded = null;
        if (!string.IsNullOrEmpty(path) && (overlay.CustomImage == null || !string.Equals(path, overlay.CustomImagePath, StringComparison.OrdinalIgnoreCase)))
        {
            loaded = Overlay.PrepareCrosshairImage(path);
            if (loaded == null) { if (!silent) toast.ShowText("无法读取图片，右键方案可重新选择图片"); return false; }
        }
        CrossHistory history;
        if (activeCrossPresetIdx >= 0 && activeCrossPresetIdx < crossPresets.Count && crossHistories.TryGetValue(crossPresets[activeCrossPresetIdx], out history)) history.Source = null;
        activeCrossPresetIdx = idx;
        revealCross = idx;
        ApplyCrossValues(crossPresets[idx], loaded);
        if (!silent) toast.ShowText(TrySaveSettings() ? "已切换准星方案：" + crossPresets[idx].Name : "已切换，但未能保存设置");
        return true;
    }

    void ApplyCrossValues(CrosshairPreset p, Bitmap loaded)
    {
        suppressSettingsSave = true;
        try
        {
            p.ApplyScalarToOverlay(overlay);
            if (cmbStyle != null) cmbStyle.SelectedIndex = overlay.StyleIndex;
            if (cmbColor != null) cmbColor.SelectedIndex = overlay.ColorIndex;
            if (nThick != null) nThick.Value = overlay.Thickness;
            if (nLen != null) nLen.Value = overlay.Length;
            if (nGap != null) nGap.Value = overlay.Gap;
            if (nDot != null) nDot.Value = overlay.DotSize;
            if (nCrossOutline != null) nCrossOutline.Value = overlay.OutlineWidth;
            if (nCrossOpacity != null) nCrossOpacity.Value = overlay.OpacityPct;
            if (nCrossOffX != null) nCrossOffX.Value = overlay.OffsetX;
            if (nCrossOffY != null) nCrossOffY.Value = overlay.OffsetY;

            string wantImg = p.CustomImagePath ?? "";
            if (string.IsNullOrEmpty(wantImg))
            {
                if (overlay.CustomImage != null) { try { overlay.CustomImage.Dispose(); } catch { } }
                overlay.CustomImage = null;
                overlay.CustomImagePath = "";
            }
            else if (loaded != null)
            {
                if (overlay.CustomImage != null) { try { overlay.CustomImage.Dispose(); } catch { } }
                overlay.CustomImage = loaded;
                overlay.CustomImagePath = wantImg;
            }
        }
        finally { suppressSettingsSave = false; }

        overlay.CenterAndRedraw();
        if (crossPreview != null) crossPreview.Invalidate();
        SyncCrossPresetUiState();
        RefreshUi(true);
    }

    bool SaveCrossEdit(object source = null)
    {
        if (suppressSettingsSave || crossPresets == null || crossPresets.Count == 0) return false;
        var current = crossPresets[activeCrossPresetIdx];
        if (current.MatchesOverlay(overlay)) return true;
        var previous = current.Clone();
        CrosshairPreset.FromOverlay(current.Name, overlay).CopyAppearanceTo(current);
        if (!TrySaveSettings())
        {
            previous.CopyAppearanceTo(current);
            ApplyCrossValues(previous, null);
            toast.ShowText("准星保存失败，已撤销本次调整");
            return false;
        }
        CrossHistory history;
        if (!crossHistories.TryGetValue(current, out history)) crossHistories[current] = history = new CrossHistory();
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (source == null || history.Source != source || now - history.At > System.Diagnostics.Stopwatch.Frequency * 3 / 4)
        {
            if (history.Undo.Count >= 40) history.Undo.RemoveAt(0);
            history.Undo.Add(previous);
        }
        history.Source = source;
        history.At = now;
        history.Redo.Clear();
        revealCross = activeCrossPresetIdx;
        SyncCrossPresetUiState();
        return true;
    }

    void ReplayCrossEdit(bool redo)
    {
        var current = crossPresets[activeCrossPresetIdx];
        CrossHistory history;
        if (!crossHistories.TryGetValue(current, out history)) return;
        var from = redo ? history.Redo : history.Undo;
        if (from.Count == 0) return;
        var previous = current.Clone();
        from[from.Count - 1].CopyAppearanceTo(current);
        current.ApplyScalarToOverlay(overlay);
        if (!TrySaveSettings())
        {
            previous.CopyAppearanceTo(current);
            ApplyCrossValues(current, null);
            toast.ShowText("未能保存，已保留原调整"); return;
        }
        from.RemoveAt(from.Count - 1);
        (redo ? history.Undo : history.Redo).Add(previous);
        history.Source = null;
        revealCross = activeCrossPresetIdx;
        ApplyCrossValues(current, null);
    }

    void MoveCrossPreset(int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= crossPresets.Count || to >= crossPresets.Count) return;
        var active = crossPresets[activeCrossPresetIdx];
        var moved = crossPresets[from];
        crossPresets.RemoveAt(from);
        crossPresets.Insert(to, moved);
        activeCrossPresetIdx = crossPresets.IndexOf(active);
        if (!TrySaveSettings())
        {
            crossPresets.RemoveAt(to);
            crossPresets.Insert(from, moved);
            activeCrossPresetIdx = crossPresets.IndexOf(active);
            to = from;
            toast.ShowText("排序未保存，已恢复原顺序");
        }
        revealCross = to;
        SyncCrossPresetUiState();
    }

    bool CanAddCrossPreset()
    {
        if (crossPresets.Count < CrosshairPreset.Limit) return true;
        toast.ShowText("已满 24 套，请右键删除不用的方案后再添加");
        return false;
    }

    void ReconcileCrossPreset()
    {
        crossHistories.Clear(); deletedCross = null;
        // 旧版的独立工作副本可能尚未覆盖保存，迁移为独立卡片。
        if (!crossPresets[activeCrossPresetIdx].MatchesOverlay(overlay) && crossPresets.Count < CrosshairPreset.Limit)
        {
            int match = crossPresets.FindIndex(delegate(CrosshairPreset p) { return p.MatchesOverlay(overlay); });
            if (match < 0)
            {
                match = crossPresets.Count;
                crossPresets.Add(CrosshairPreset.FromOverlay(CrosshairPreset.UniqueName(crossPresets, "上次调整"), overlay));
            }
            activeCrossPresetIdx = match;
        }
        revealCross = activeCrossPresetIdx;
        SyncCrossPresetUiState();
    }

    bool CreateCrossPreset(CrosshairPreset p)
    {
        if (!CanAddCrossPreset()) return false;
        int old = activeCrossPresetIdx;
        p.Name = CrosshairPreset.UniqueName(crossPresets, p.Name);
        crossPresets.Add(p);
        if (!ApplyCrossPreset(crossPresets.Count - 1, true) || !p.MatchesOverlay(overlay) || !TrySaveSettings())
        {
            crossPresets.RemoveAt(crossPresets.Count - 1);
            ApplyCrossPreset(old, true);
            toast.ShowText("未能新建方案，请检查图片和目录权限");
            return false;
        }
        toast.ShowText("已新建并使用：" + p.Name);
        return true;
    }

    void AddCrossPresetFromCurrent()
    {
        if (!CanAddCrossPreset()) return;
        string nm = PromptText("复制当前方案", "新方案名称：", crossPresets[activeCrossPresetIdx].Name + " 副本");
        if (nm == null) return;
        nm = nm.Trim();
        if (nm.Length == 0) return;
        CreateCrossPreset(CrosshairPreset.FromOverlay(nm, overlay));
    }

    void RelinkCrossImage(CrosshairPreset target)
    {
        using (var picker = new OpenFileDialog { Title = "为「" + target.Name + "」重新选择图片", Filter = "图片|*.png;*.bmp;*.jpg;*.jpeg;*.gif" })
        {
            if (picker.ShowDialog(this) != DialogResult.OK || !crossPresets.Contains(target)) return;
            string path;
            try { path = CrosshairImages.Store(paths.Root, CrosshairImages.Snapshot(picker.FileName)); }
            catch (Exception ex) { toast.ShowText("图片未更换：" + ex.Message); return; }
            bool active = target == crossPresets[activeCrossPresetIdx];
            Bitmap loaded = active ? Overlay.PrepareCrosshairImage(path) : null;
            if (active && loaded == null) { toast.ShowText("无法读取新图片"); return; }
            string previous = target.CustomImagePath, shown = overlay.CustomImagePath;
            target.CustomImagePath = path;
            if (active) overlay.CustomImagePath = path;
            if (!TrySaveSettings())
            {
                target.CustomImagePath = previous;
                overlay.CustomImagePath = shown;
                if (loaded != null) loaded.Dispose();
                toast.ShowText("图片未更换，请检查目录权限"); return;
            }
            crossHistories.Remove(target);
            if (active) ApplyCrossValues(target, loaded);
            else SyncCrossPresetUiState();
            toast.ShowText("已更新方案图片：" + target.Name);
        }
    }

    void ShowCrossPresetContextMenu(int idx, Point screenPt)
    {
        if (crossPresets == null || idx < 0 || idx >= crossPresets.Count) return;
        var cms = new ContextMenuStrip();
        var target = crossPresets[idx];
        cms.Items.Add(target.Starred ? "移出快捷切换" : "加入快捷切换", null, delegate {
            target.Starred = !target.Starred;
            if (!TrySaveSettings()) { target.Starred = !target.Starred; toast.ShowText("星标未保存"); }
            else toast.ShowText(KeyName(1) + (CrossSwitchGroup() == crossPresets ? " 循环全部方案" : " 循环星标方案"));
            SyncCrossPresetUiState();
        });
        cms.Items.Add("切换到该方案", null, delegate { ApplyCrossPreset(idx, false); });
        if (!string.IsNullOrEmpty(target.CustomImagePath)) cms.Items.Add("重新选择图片…", null, delegate { RelinkCrossImage(target); });
        else cms.Items.Add("复制 RX 准星码", null, delegate { CopyToClipboard("RX 准星码", CrosshairShare.Encode(target)); });
        cms.Items.Add("导出透明 PNG…", null, delegate { ExportCrossPng(target.Clone()); });
        cms.Items.Add("重命名…", null, delegate
        {
            string nm = PromptText("重命名准星方案", "输入新方案名称：", crossPresets[idx].Name);
            if (nm == null) return;
            nm = nm.Trim();
            if (nm.Length == 0) return;
            string prior = crossPresets[idx].Name;
            crossPresets[idx].Name = nm;
            if (!TrySaveSettings()) { crossPresets[idx].Name = prior; toast.ShowText("重命名未保存"); }
            SyncCrossPresetUiState();
            RefreshUi(true);
        });
        cms.Items.Add(new ToolStripSeparator());
        var miDel = new ToolStripMenuItem("删除该方案", null, delegate
        {
            if (crossPresets.Count <= 1)
            {
                toast.ShowText("至少保留 1 套准星方案");
                return;
            }
            var removed = crossPresets[idx];
            if (MessageBox.Show(this, "删除准星方案「" + removed.Name + "」？", "删除方案", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            int before = activeCrossPresetIdx;
            if (before == idx && !SelectNextCrossPreset()) { toast.ShowText("没有可用的其他方案"); return; }
            crossPresets.RemoveAt(idx);
            if (activeCrossPresetIdx > idx) activeCrossPresetIdx--;
            if (!TrySaveSettings())
            {
                crossPresets.Insert(idx, removed);
                ApplyCrossPreset(before, true);
                toast.ShowText("删除未保存，已保留方案"); return;
            }
            if (deletedCross != null) crossHistories.Remove(deletedCross);
            deletedCross = removed; deletedCrossIndex = idx;
            revealCross = activeCrossPresetIdx;
            SyncCrossPresetUiState();
            toast.ShowText("已删除「" + removed.Name + "」，右键可恢复");
        });
        miDel.Enabled = (crossPresets.Count > 1);
        cms.Items.Add(miDel);
        if (deletedCross != null) cms.Items.Add("恢复上次删除的方案", null, delegate {
            if (!CanAddCrossPreset()) return;
            int insert = Math.Min(deletedCrossIndex, crossPresets.Count);
            var active = crossPresets[activeCrossPresetIdx];
            crossPresets.Insert(insert, deletedCross);
            activeCrossPresetIdx = crossPresets.IndexOf(active);
            if (!TrySaveSettings())
            {
                crossPresets.RemoveAt(insert); activeCrossPresetIdx = crossPresets.IndexOf(active);
                toast.ShowText("恢复失败，请检查目录权限"); return;
            }
            deletedCross = null; revealCross = insert;
            SyncCrossPresetUiState();
        });
        cms.Items.Add("补回默认方案", null, delegate
        {
            int count = crossPresets.Count;
            using (var temp = new Overlay())
            foreach (var preset in CrosshairPreset.CreateDefaultPresets())
            {
                preset.ApplyScalarToOverlay(temp);
                if (crossPresets.Exists(delegate(CrosshairPreset current) { return current.MatchesOverlay(temp); })) continue;
                preset.Name = CrosshairPreset.UniqueName(crossPresets, preset.Name);
                crossPresets.Add(preset);
            }
            int added = crossPresets.Count - count;
            if (added == 0) { toast.ShowText("默认方案已齐全"); return; }
            bool full = crossPresets.Count > CrosshairPreset.Limit;
            if (full || !TrySaveSettings())
            {
                crossPresets.RemoveRange(count, added);
                toast.ShowText(full ? "剩余位置不足，请先删除不用的方案" : "补回方案失败，请检查目录权限"); return;
            }
            revealCross = count;
            SyncCrossPresetUiState();
            toast.ShowText("已补回 " + added + " 套默认方案");
        });
        cms.Closed += delegate
        {
            SafeBeginInvoke(delegate { try { cms.Dispose(); } catch { } });
        };
        cms.Show(screenPt);
    }
}
