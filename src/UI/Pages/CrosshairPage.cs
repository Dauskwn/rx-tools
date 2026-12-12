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

        btnColor = new Button();
        btnColor.Text = "换颜色 (" + KeyName(3) + ")";
        btnColor.SetBounds(186, 4, 120, 36);
        btnColor.Click += delegate
        {
            overlay.CycleColor();
            suppressSettingsSave = true;
            if (cmbColor != null) cmbColor.SelectedIndex = overlay.ColorIndex;
            suppressSettingsSave = false;
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
            RefreshUi(true);
        };
        pCross.Controls.Add(btnColor);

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
            SyncCrossPresetUiState();
            SaveSettings();
            RefreshUi(true);
        };
        pCross.Controls.Add(cmbColor);

        var lblOutline = new Label();
        lblOutline.Text = "黑描边：";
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
            SyncCrossPresetUiState();
            SaveSettings();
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
            SyncCrossPresetUiState();
            SaveSettings();
        };
        pCross.Controls.Add(nCrossOpacity);

        var lblStyle = new Label();
        lblStyle.Text = "样式：";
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
            toast.ShowText("准星样式：" + cmbStyle.Text);
            SyncCrossPresetUiState();
            SaveSettings();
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
            SyncCrossPresetUiState();
            SaveSettings();
        };
        pCross.Controls.Add(nThick);

        var lblLen = new Label();
        lblLen.Text = "臂长：";
        lblLen.SetBounds(378, 56, 48, 22);
        pCross.Controls.Add(lblLen);

        nLen = new NumericUpDown();
        nLen.Minimum = 3; nLen.Maximum = 40;
        nLen.Value = overlay.Length;
        nLen.SetBounds(428, 54, 56, 26);
        nLen.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.Length = (int)nLen.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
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
            SyncCrossPresetUiState();
            SaveSettings();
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
            SyncCrossPresetUiState();
            SaveSettings();
        };
        pCross.Controls.Add(nDot);

        vectorFields = new Control[] { btnColor, lblColorPick, cmbColor, lblOutline, nCrossOutline,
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
            overlay.Invalidate(); crossPreview.Invalidate(); SyncCrossPresetUiState(); SaveSettings();
        };
        pCross.Controls.AddRange(new Control[] { imageSizeLabel, imageSize });

        crossPreview = new CrosshairPreview(overlay);
        crossPreview.SetBounds(8, 96, 210, 210);
        crossPreview.Cursor = Cursors.Hand;
        crossPreview.Click += delegate
        {
            if (overlay.CustomImage != null) return;
            overlay.CycleColor();
            suppressSettingsSave = true;
            if (cmbColor != null) cmbColor.SelectedIndex = overlay.ColorIndex;
            suppressSettingsSave = false;
            crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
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

        btnCrossPresetSave = new Button();
        btnCrossPresetSave.Text = "保存覆盖";
        btnCrossPresetSave.Font = TrackFont("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
        btnCrossPresetSave.SetBounds(354, 4, 78, 24);
        btnCrossPresetSave.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnCrossPresetSave.Click += delegate { SaveCurrentToActiveCrossPreset(); };
        cardPreset.Controls.Add(btnCrossPresetSave);

        btnCrossPresetAdd = new Button();
        btnCrossPresetAdd.Text = "＋ 新建";
        btnCrossPresetAdd.Font = TrackFont("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        btnCrossPresetAdd.BackColor = Color.FromArgb(228, 242, 255);
        btnCrossPresetAdd.ForeColor = Color.FromArgb(24, 64, 128);
        btnCrossPresetAdd.SetBounds(438, 4, 66, 24);
        btnCrossPresetAdd.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnCrossPresetAdd.Click += delegate { AddCrossPresetFromCurrent(); };
        cardPreset.Controls.Add(btnCrossPresetAdd);

        crossPresetStrip = new CrosshairPresetStrip();
        crossPresetStrip.Presets = crossPresets;
        crossPresetStrip.ActiveIndex = activeCrossPresetIdx;
        crossPresetStrip.SetBounds(8, 32, 498, 74);
        crossPresetStrip.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        crossPresetStrip.PresetClicked += delegate(int idx) { ApplyCrossPreset(idx, false); };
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
            SyncCrossPresetUiState();
            SaveSettings();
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
            SyncCrossPresetUiState();
            SaveSettings();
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

        btnCrossImg = new Button();
        btnCrossImg.Text = "导入准星图片…";
        btnCrossImg.SetBounds(8, 318, 132, 30);
        btnCrossImg.Click += delegate { ImportCrosshairImage(); };
        pCross.Controls.Add(btnCrossImg);

        btnCrossImgPaste = new Button();
        btnCrossImgPaste.Text = "粘贴图片";
        btnCrossImgPaste.SetBounds(148, 318, 96, 30);
        btnCrossImgPaste.Click += delegate { PasteCrosshairImage(); };
        pCross.Controls.Add(btnCrossImgPaste);

        btnCrossImgClear = new Button();
        btnCrossImgClear.Text = "切回内置";
        btnCrossImgClear.SetBounds(252, 318, 88, 30);
        btnCrossImgClear.Click += delegate { ClearCrosshairImage(); };
        pCross.Controls.Add(btnCrossImgClear);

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
        int height = Math.Max(276, Math.Min(440, pCrossPanel.ClientSize.Height - 144));
        crossPreview.SetBounds(8, 90, Math.Max(210, right - 20), height);
        cardCrossPreset.SetBounds(right, 90, cw, 112);
        cardCrossOffset.SetBounds(right, 210, cw, 90);
        btnCrossImg.SetBounds(right, 310, 132, 30);
        btnCrossImgPaste.SetBounds(right + 140, 310, 96, 30);
        btnCrossImgClear.SetBounds(right + 244, 310, 102, 30);
        lblCrossImg.SetBounds(right, 346, cw, 22);
        lblCrossHint.SetBounds(8, crossPreview.Bottom + 6, W - 16, 44);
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
        SyncCrossPresetUiState();
        SaveSettings();
    }

    string CrossSummary()
    {
        return overlay.CustomImage == null ? "当前样式：" + Overlay.Styles[overlay.StyleIndex] + " · " + Overlay.ColorNames[overlay.ColorIndex]
            : "图片准星 · " + Path.GetFileName(overlay.CustomImagePath);
    }

    void SyncCrossPresetUiState()
    {
        if (overlay == null) return;
        bool image = overlay.CustomImage != null;
        if (lblCrossImg != null)
        {
            foreach (Control field in vectorFields) field.Visible = !image;
            btnCrossImgClear.Enabled = image;
            btnCrossImgClear.Visible = image;
            imageSize.Visible = imageSizeLabel.Visible = image;
            syncingImageSize = true;
            try { imageSize.Value = Math.Max(8, Math.Min(140, (overlay.Length + overlay.Gap) * 2)); }
            finally { syncingImageSize = false; }
            lblCrossImg.Text = image ? "图片模式 · " + Path.GetFileName(overlay.CustomImagePath)
                : "内置样式 · 导入透明 PNG 可使用图片准星。";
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

        bool exactMatch = (activeCrossPresetIdx >= 0 && activeCrossPresetIdx < crossPresets.Count)
            && crossPresets[activeCrossPresetIdx].MatchesOverlay(overlay);
        if (crossPresetStrip != null)
        {
            crossPresetStrip.Presets = crossPresets;
            crossPresetStrip.ActiveIndex = activeCrossPresetIdx;
            crossPresetStrip.IsActiveModified = !exactMatch;
            crossPresetStrip.Invalidate();
        }
        if (btnCrossPresetSave != null)
        {
            btnCrossPresetSave.Text = exactMatch ? "已保存" : "覆盖保存";
            btnCrossPresetSave.Visible = !exactMatch;
            presetState.Text = exactMatch ? "已保存 · 右键管理" : "改动尚未保存到方案";
            SetDynamicLabelColor(presetState, exactMatch ? ThemePalette.TextMuted : ThemePalette.Warning);
        }
        if (btnCrossPresetAdd != null)
        {
            btnCrossPresetAdd.Enabled = (crossPresets.Count < 6);
        }
    }

    void ApplyCrossPreset(int idx, bool silent)
    {
        if (crossPresets == null || idx < 0 || idx >= crossPresets.Count) return;
        CrosshairPreset p = crossPresets[idx];
        activeCrossPresetIdx = idx;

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
            else if (!string.Equals(wantImg, overlay.CustomImagePath, StringComparison.OrdinalIgnoreCase)
                || overlay.CustomImage == null)
            {
                Bitmap loaded = File.Exists(wantImg) ? Overlay.PrepareCrosshairImage(wantImg) : null;
                if (overlay.CustomImage != null) { try { overlay.CustomImage.Dispose(); } catch { } }
                if (loaded != null)
                {
                    overlay.CustomImage = loaded;
                    overlay.CustomImagePath = wantImg;
                }
                else
                {
                    overlay.CustomImage = null;
                    overlay.CustomImagePath = "";
                    if (!silent) toast.ShowText("方案内图片不存在，已切回内置矢量样式");
                }
            }
        }
        finally { suppressSettingsSave = false; }

        overlay.CenterAndRedraw();
        if (crossPreview != null) crossPreview.Invalidate();
        SyncCrossPresetUiState();
        if (!silent)
        {
            SaveSettings();
            toast.ShowText("已切换准星方案：" + p.Name);
        }
        RefreshUi(true);
    }

    void SaveCurrentToActiveCrossPreset()
    {
        if (crossPresets == null || crossPresets.Count == 0) return;
        if (activeCrossPresetIdx < 0 || activeCrossPresetIdx >= crossPresets.Count) activeCrossPresetIdx = 0;
        string keepName = crossPresets[activeCrossPresetIdx].Name;
        crossPresets[activeCrossPresetIdx] = CrosshairPreset.FromOverlay(keepName, overlay);
        SyncCrossPresetUiState();
        SaveSettings();
        toast.ShowText("已更新准星方案：" + keepName);
    }

    void AddCrossPresetFromCurrent()
    {
        if (crossPresets == null) crossPresets = CrosshairPreset.CreateDefaultPresets();
        if (crossPresets.Count >= 6)
        {
            toast.ShowText("最多保存 6 套准星方案（可右键旧方案覆盖或删除）");
            return;
        }
        string defName = string.IsNullOrEmpty(overlay.CustomImagePath)
            ? Overlay.Styles[overlay.StyleIndex]
            : Path.GetFileNameWithoutExtension(overlay.CustomImagePath);
        string nm = PromptText("新建准星方案", "输入方案名称（将保存当前准星与微调偏移）：", defName);
        if (nm == null) return;
        nm = nm.Trim();
        if (nm.Length == 0) return;
        crossPresets.Add(CrosshairPreset.FromOverlay(nm, overlay));
        activeCrossPresetIdx = crossPresets.Count - 1;
        SyncCrossPresetUiState();
        SaveSettings();
        toast.ShowText("已新建准星方案：" + nm);
    }

    void ShowCrossPresetContextMenu(int idx, Point screenPt)
    {
        if (crossPresets == null || idx < 0 || idx >= crossPresets.Count) return;
        var cms = new ContextMenuStrip();
        cms.Items.Add("切换到该方案", null, delegate { ApplyCrossPreset(idx, false); });
        cms.Items.Add("用当前配置覆盖保存", null, delegate
        {
            string nm = crossPresets[idx].Name;
            crossPresets[idx] = CrosshairPreset.FromOverlay(nm, overlay);
            activeCrossPresetIdx = idx;
            SyncCrossPresetUiState();
            SaveSettings();
            toast.ShowText("已覆盖准星方案：" + nm);
        });
        cms.Items.Add("重命名…", null, delegate
        {
            string nm = PromptText("重命名准星方案", "输入新方案名称：", crossPresets[idx].Name);
            if (nm == null) return;
            nm = nm.Trim();
            if (nm.Length == 0) return;
            crossPresets[idx].Name = nm;
            SyncCrossPresetUiState();
            SaveSettings();
        });
        cms.Items.Add(new ToolStripSeparator());
        var miDel = new ToolStripMenuItem("删除该方案", null, delegate
        {
            if (crossPresets.Count <= 1)
            {
                toast.ShowText("至少保留 1 套准星方案");
                return;
            }
            string oldName = crossPresets[idx].Name;
            crossPresets.RemoveAt(idx);
            if (activeCrossPresetIdx == idx)
                ApplyCrossPreset(Math.Min(idx, crossPresets.Count - 1), true);
            else if (activeCrossPresetIdx > idx)
                activeCrossPresetIdx--;
            SyncCrossPresetUiState();
            SaveSettings();
            toast.ShowText("已删除准星方案：" + oldName);
        });
        miDel.Enabled = (crossPresets.Count > 1);
        cms.Items.Add(miDel);
        cms.Items.Add("恢复默认 4 套方案", null, delegate
        {
            if (MessageBox.Show("将重置准星方案列表为默认的 4 套样式，确定吗？", "恢复默认方案",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            crossPresets = CrosshairPreset.CreateDefaultPresets();
            ApplyCrossPreset(0, false);
        });
        cms.Closed += delegate
        {
            SafeBeginInvoke(delegate { try { cms.Dispose(); } catch { } });
        };
        cms.Show(screenPt);
    }
}
