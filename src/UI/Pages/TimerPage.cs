using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    RxSegmentedControl timerMode;
    Button resetTimer, chainToggle, previewTimer, editNickname, defaultOffset;
    FlowLayoutPanel quickMinutes;
    bool chainOpen;

    bool ConfirmTimerChange()
    {
        return !countdown.Running || MessageBox.Show(this, "切换方案将重置当前计时，是否继续？", "切换倒计时",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK;
    }

    void BuildTimerWorkspace(Panel p)
    {
        timerMode = new RxSegmentedControl { Items = new string[] { "自动倒计时", "手动倒计时" } };
        timerMode.SelectedIndexChanged += delegate
        {
            if (!ConfirmTimerChange()) { timerMode.SetSelectedSilent(timerAutoSync ? 0 : 1); return; }
            if (timerMode.SelectedIndex == 0) SelectAutoTimerPreset(false);
            else ApplyTimerPresetIndex(activePresetIdx, false);
        };
        resetTimer = new Button { Text = "重置" };
        resetTimer.Click += delegate
        {
            countdown.Reset(false, DateTime.Now);
            timerPulseAlpha = 1; timerFlashDim = false;
            EvaluateCurrentTimeline(); SyncTimerOverlay(true); UpdateTimerButtonsStyle(); UpdateTimerUi();
        };
        defaultOffset = new Button { Text = "恢复默认校准" };
        defaultOffset.Click += delegate { nTimerAutoOffset.Value = -10; };
        editNickname = new Button { AutoEllipsis = true, UseMnemonic = false };
        editNickname.Click += delegate
        {
            string name = PromptText("修改游戏昵称", "用于自动查找你所在的服务器。", mySteamName);
            if (name == null) return;
            SetGameNickname(name); SyncSettingsPageUi(); SaveSettings();
            RefreshTimerAutoFollowServerAsync(true); LayoutTimer();
        };
        quickMinutes = new FlowLayoutPanel { WrapContents = false };
        foreach (int minutes in new int[] { 5, 10, 17, 18 })
        {
            var b = new Button { Text = minutes + " 分钟", Width = 76, Height = 30 };
            b.Click += delegate
            {
                suppressTimerCtrl = true;
                try { nTimerMin.Value = minutes; nTimerSec.Value = 0; }
                finally { suppressTimerCtrl = false; }
                OnTimerDurationEdited();
            };
            quickMinutes.Controls.Add(b);
        }
        chainToggle = new Button();
        chainToggle.Click += delegate { chainOpen = !chainOpen; LayoutTimer(); };
        previewTimer = new Button { Text = "模拟播放…" };
        previewTimer.Click += delegate { ShowTimerSimulation(); };
        p.Controls.AddRange(new Control[] { timerMode, resetTimer, defaultOffset, editNickname, quickMinutes, chainToggle, previewTimer });
    }

    Panel CreateTimerPanel(Control page, int topY)
    {
        // ================= 倒计时（时间链）面板 =================
        var pTimer = new Panel();
        pTimer.SetBounds(8, topY, page.ClientSize.Width - 16, page.ClientSize.Height - topY - 8);
        pTimer.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        page.Controls.Add(pTimer);
        pTimerPanel = pTimer;

        btnTimerStart = new Button();
        btnTimerStart.Text = "▶ 开始 / 重置 (" + KeyName(6) + ")";
        btnTimerStart.Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Bold);
        btnTimerStart.FlatStyle = FlatStyle.Flat;
        btnTimerStart.Cursor = Cursors.Hand;
        btnTimerStart.SetBounds(8, 6, 180, 38);
        btnTimerStart.Click += delegate
        {
            if (!NeedsTimerNickname()) { StartOrResetCountdown(); return; }
            string name = PromptText("自动倒计时", "输入 GMod 游戏昵称，确认后将在收藏的服务器中查找你。", "");
            if (string.IsNullOrWhiteSpace(name)) return;
            SetGameNickname(name);
            SyncSettingsPageUi();
            SaveSettings();
            RefreshTimerAutoFollowServerAsync(true);
            LayoutTimer();
        };
        pTimer.Controls.Add(btnTimerStart);

        btnTimerPause = new ToolActionButton();
        btnTimerPause.Text = "⏸ 暂停 (" + KeyName(8) + ")";
        btnTimerPause.Enabled = false;
        btnTimerPause.SetBounds(196, 6, 152, 38);
        btnTimerPause.Click += delegate { PauseOrResumeCountdown(); };
        pTimer.Controls.Add(btnTimerPause);

        btnTimerVis = new Button();
        btnTimerVis.Text = "显示悬浮窗 (" + KeyName(7) + ")";
        btnTimerVis.FlatStyle = FlatStyle.Flat;
        btnTimerVis.Cursor = Cursors.Hand;
        btnTimerVis.SetBounds(356, 6, 162, 38);
        btnTimerVis.Click += delegate { ToggleCountdownOverlay(); };
        pTimer.Controls.Add(btnTimerVis);

        lblTimerBig = new Label();
        lblTimerBig.Text = "18:00";
        lblTimerBig.Font = TrackFont("Consolas", 21f, FontStyle.Bold);
        lblTimerBig.TextAlign = ContentAlignment.MiddleCenter;
        lblTimerBig.ForeColor = Color.FromArgb(24, 64, 128);
        lblTimerBig.SetBounds(524, 2, 130, 46);
        pTimer.Controls.Add(lblTimerBig);

        lblTimerState = new Label();
        lblTimerState.Text = "待命中";
        lblTimerState.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        lblTimerState.ForeColor = Color.FromArgb(90, 100, 114);
        lblTimerState.TextAlign = ContentAlignment.MiddleLeft;
        lblTimerState.AutoEllipsis = true;
        lblTimerState.SetBounds(660, 6, 140, 38);
        pTimer.Controls.Add(lblTimerState);

        timerPresetTip = new ToolTip(uiComponents);
        timerPresetTip.InitialDelay = 300;

        var lblPresetTitle = new Label();
        lblPresetTitle.Name = "presetLabel";
        lblPresetTitle.Text = "手动方案";
        lblPresetTitle.SetBounds(8, 57, 74, 22);
        pTimer.Controls.Add(lblPresetTitle);

        flpTimerPresets = new FlowLayoutPanel();
        flpTimerPresets.SetBounds(84, 51, 360, 36);
        flpTimerPresets.AutoScroll = true;
        flpTimerPresets.WrapContents = true;
        flpTimerPresets.Padding = new Padding(0, 2, 0, 0);
        pTimer.Controls.Add(flpTimerPresets);

        var lblDurTitle = new Label();
        lblDurTitle.Name = "lblDurTitle";
        lblDurTitle.Text = "总时长：";
        lblDurTitle.SetBounds(468, 57, 58, 22);
        pTimer.Controls.Add(lblDurTitle);

        nTimerMin = new NumericUpDown();
        nTimerMin.Minimum = 0; nTimerMin.Maximum = 180;
        nTimerMin.Value = 18;
        nTimerMin.SetBounds(528, 55, 54, 26);
        nTimerMin.ValueChanged += delegate { OnTimerDurationEdited(); };
        pTimer.Controls.Add(nTimerMin);

        var lblDurMin = new Label();
        lblDurMin.Name = "lblDurMin";
        lblDurMin.Text = "分";
        lblDurMin.SetBounds(584, 57, 20, 22);
        pTimer.Controls.Add(lblDurMin);

        nTimerSec = new NumericUpDown();
        nTimerSec.Minimum = 0; nTimerSec.Maximum = 59;
        nTimerSec.Value = 0;
        nTimerSec.SetBounds(606, 55, 50, 26);
        nTimerSec.ValueChanged += delegate { OnTimerDurationEdited(); };
        pTimer.Controls.Add(nTimerSec);

        var lblDurSec = new Label();
        lblDurSec.Name = "lblDurSec";
        lblDurSec.Text = "秒";
        lblDurSec.SetBounds(658, 57, 20, 22);
        pTimer.Controls.Add(lblDurSec);

        btnTimerAddPreset = new Button();
        btnTimerAddPreset.Text = "＋ 新建方案";
        btnTimerAddPreset.BackColor = Color.FromArgb(236, 244, 255);
        btnTimerAddPreset.ForeColor = Color.FromArgb(24, 64, 128);
        btnTimerAddPreset.FlatStyle = FlatStyle.Flat;
        btnTimerAddPreset.FlatAppearance.BorderColor = Color.FromArgb(170, 200, 238);
        btnTimerAddPreset.SetBounds(686, 53, 102, 30);
        btnTimerAddPreset.Click += delegate { if (ConfirmTimerChange()) CreateCleanTimerPreset(); };
        pTimer.Controls.Add(btnTimerAddPreset);

        pTimerDiv1 = new Panel();
        pTimerDiv1.SetBounds(8, 91, pTimer.ClientSize.Width - 16, 1);
        pTimerDiv1.BackColor = Color.FromArgb(226, 232, 240);
        pTimer.Controls.Add(pTimerDiv1);

        lblTimerAutoSrv = new Label();
        lblTimerAutoSrv.Text = "服务器";
        lblTimerAutoSrv.SetBounds(8, 102, 52, 22);
        pTimer.Controls.Add(lblTimerAutoSrv);

        cmbTimerAutoSrv = new ThemedComboBox();
        cmbTimerAutoSrv.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbTimerAutoSrv.SetBounds(62, 99, 240, 26);
        cmbTimerAutoSrv.SelectedIndexChanged += delegate
        {
            if (suppressTimerCtrl) return;
            int idx = cmbTimerAutoSrv.SelectedIndex;
            if (idx >= 0 && idx < timerAutoServerAddrs.Count)
            {
                timerAutoServerAddr = timerAutoServerAddrs[idx];
                ResetTimerFollow("");
                LayoutTimer();
            }
            if (timerAutoSync)
            {
                if (IsTimerAutoFollowMode() && !string.IsNullOrWhiteSpace(mySteamName))
                    RefreshTimerAutoFollowServerAsync(true);
                SyncTimerFromServerStatus(true);
                RefreshServerStatusAsync(false);
            }
            SaveSettings();
        };
        pTimer.Controls.Add(cmbTimerAutoSrv);

        lblTimerAutoOffset = new Label();
        lblTimerAutoOffset.Text = "校准:";
        lblTimerAutoOffset.SetBounds(312, 102, 38, 22);
        pTimer.Controls.Add(lblTimerAutoOffset);

        nTimerAutoOffset = new NumericUpDown();
        nTimerAutoOffset.Minimum = -120;
        nTimerAutoOffset.Maximum = 120;
        nTimerAutoOffset.Value = timerAutoOffsetSec;
        nTimerAutoOffset.SetBounds(352, 99, 56, 26);
        timerPresetTip.SetToolTip(nTimerAutoOffset, "自动倒计时微调（秒）：状态站通常比游戏慢约 10 秒，默认 -10 秒对齐游戏内显示");
        nTimerAutoOffset.ValueChanged += delegate
        {
            if (suppressTimerCtrl) return;
            timerAutoOffsetSec = (int)nTimerAutoOffset.Value;
            if (timerAutoSync) SyncTimerFromServerStatus(true);
            SaveSettings();
        };
        pTimer.Controls.Add(nTimerAutoOffset);

        lblTimerAutoOffsetUnit = new Label();
        lblTimerAutoOffsetUnit.Text = "秒";
        lblTimerAutoOffsetUnit.SetBounds(410, 102, 22, 22);
        pTimer.Controls.Add(lblTimerAutoOffsetUnit);

        chkTimerEventPreview = new CheckBox();
        chkTimerEventPreview.Text = "显示事件预告";
        chkTimerEventPreview.Checked = timerShowEventPreview;
        chkTimerEventPreview.SetBounds(440, 100, 118, 24);
        timerPresetTip.SetToolTip(chkTimerEventPreview, "开启后显示后续事件预告文字");
        chkTimerEventPreview.CheckedChanged += delegate { OnTimerEventPreviewToggled(); };
        pTimer.Controls.Add(chkTimerEventPreview);

        btnTimerAppearance = new Button();
        btnTimerAppearance.Text = "⚙ 悬浮窗设置…";
        btnTimerAppearance.FlatStyle = FlatStyle.Flat;
        btnTimerAppearance.Cursor = Cursors.Hand;
        btnTimerAppearance.SetBounds(pTimer.ClientSize.Width - 130, 98, 122, 28);
        timerPresetTip.SetToolTip(btnTimerAppearance, "设置悬浮窗字号、默认颜色、屏幕位置、偏移与胶囊背板");
        btnTimerAppearance.Click += delegate { ShowTimerAppearanceDialog(); };
        pTimer.Controls.Add(btnTimerAppearance);

        pTimerDiv2 = new Panel();
        pTimerDiv2.SetBounds(8, 132, pTimer.ClientSize.Width - 16, 1);
        pTimerDiv2.BackColor = Color.FromArgb(226, 232, 240);
        pTimer.Controls.Add(pTimerDiv2);

        timerTimeline = new TimelineCanvas();
        timerTimeline.SetBounds(8, 140, Math.Max(400, pTimer.ClientSize.Width - 16), 64);
        timerTimeline.NodeClicked += delegate(int nodeIdx)
        {
            if (lvTimerChain != null && nodeIdx >= 0 && nodeIdx < lvTimerChain.Items.Count)
            {
                lvTimerChain.SelectedItems.Clear();
                lvTimerChain.Items[nodeIdx].Selected = true;
                lvTimerChain.Items[nodeIdx].Focused = true;
                lvTimerChain.EnsureVisible(nodeIdx);
            }
        };
        timerTimeline.SeekRequested += SeekCountdownTo;
        pTimer.Controls.Add(timerTimeline);

        lblTimerChainTitle = new Label();
        lblTimerChainTitle.Text = "时间链事件 · 双击编辑，同一时间的效果依次叠加";
        lblTimerChainTitle.ForeColor = Color.FromArgb(70, 90, 110);
        lblTimerChainTitle.AutoEllipsis = true;
        lblTimerChainTitle.SetBounds(8, 216, 420, 22);
        pTimer.Controls.Add(lblTimerChainTitle);

        btnChainAdd = new Button();
        btnChainAdd.Text = "＋ 添加事件…";
        btnChainAdd.BackColor = Color.FromArgb(236, 244, 255);
        btnChainAdd.ForeColor = Color.FromArgb(24, 64, 128);
        btnChainAdd.FlatStyle = FlatStyle.Flat;
        btnChainAdd.FlatAppearance.BorderColor = Color.FromArgb(170, 200, 238);
        btnChainAdd.SetBounds(440, 212, 112, 28);
        btnChainAdd.Click += delegate { chainOpen = true; LayoutTimer(); AddTimerChainNode(); };
        pTimer.Controls.Add(btnChainAdd);

        btnChainEdit = new Button();
        btnChainEdit.Text = "编辑…";
        btnChainEdit.SetBounds(558, 212, 74, 28);
        btnChainEdit.Click += delegate { EditSelectedTimerChainNode(); };
        pTimer.Controls.Add(btnChainEdit);

        btnChainDel = new Button();
        btnChainDel.Text = "删除";
        btnChainDel.SetBounds(638, 212, 64, 28);
        btnChainDel.Click += delegate { DeleteSelectedTimerChainNode(); };
        pTimer.Controls.Add(btnChainDel);

        btnChainClear = new Button();
        btnChainClear.Text = "清空";
        btnChainClear.SetBounds(708, 212, 64, 28);
        btnChainClear.Click += delegate { ClearTimerChainNodes(); };
        pTimer.Controls.Add(btnChainClear);

        lvTimerChain = new BufferedListView();
        lvTimerChain.View = View.Details;
        lvTimerChain.FullRowSelect = true;
        lvTimerChain.MultiSelect = false;
        lvTimerChain.HideSelection = false;
        lvTimerChain.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        lvTimerChain.Columns.Add("#", 44);
        lvTimerChain.Columns.Add("触发时间", 196);
        lvTimerChain.Columns.Add("事件效果（变色 / 闪烁 / 文字标注）", 380);
        lvTimerChain.Columns.Add("状态", 104);
        lvTimerChain.SetBounds(8, 246, Math.Max(400, pTimer.ClientSize.Width - 16), 160);
        lvTimerChain.SelectedIndexChanged += delegate
        {
            if (timerTimeline != null)
            {
                timerTimeline.SelectedNodeIndex = lvTimerChain.SelectedIndices.Count > 0 ? lvTimerChain.SelectedIndices[0] : -1;
                timerTimeline.Invalidate();
            }
        };
        lvTimerChain.DoubleClick += delegate { EditSelectedTimerChainNode(); };
        lvTimerChain.KeyDown += delegate(object snd, KeyEventArgs ke)
        {
            if (ke.KeyCode == Keys.Delete) { ke.Handled = true; DeleteSelectedTimerChainNode(); }
            else if (ke.KeyCode == Keys.F2) { ke.Handled = true; EditSelectedTimerChainNode(); }
        };
        var cmsChain = new ContextMenuStrip(uiComponents);
        cmsChain.Items.Add("＋ 添加事件…", null, delegate { AddTimerChainNode(); });
        cmsChain.Items.Add("编辑选中事件… (F2)", null, delegate { EditSelectedTimerChainNode(); });
        cmsChain.Items.Add("删除选中事件 (Delete)", null, delegate { DeleteSelectedTimerChainNode(); });
        cmsChain.Items.Add(new ToolStripSeparator());
        cmsChain.Items.Add("清空全部事件", null, delegate { ClearTimerChainNodes(); });
        lvTimerChain.ContextMenuStrip = cmsChain;
        pTimer.Controls.Add(lvTimerChain);

        lblTimerHint = new Label();
        lblTimerHint.ForeColor = Color.FromArgb(95, 105, 118);
        lblTimerHint.AutoEllipsis = true;
        lblTimerHint.SetBounds(8, 382, Math.Max(300, pTimer.ClientSize.Width - 16), 22);
        pTimer.Controls.Add(lblTimerHint);

        BuildTimerWorkspace(pTimer);
        pTimer.Resize += delegate { LayoutTimer(); };

        // 默认装入第 1 个方案（标准对局 18分）
        ApplyTimerPresetIndex(0, true);
        LayoutTimer();
        return pTimer;
    }

    void LayoutTimer()
    {
        if (pTimerPanel == null) return;
        int W = pTimerPanel.ClientSize.Width;
        int H = pTimerPanel.ClientSize.Height;
        if (W < 600) W = 600;
        if (H < 300) H = 300;

        if (timerMode == null) return;
        timerMode.SetSelectedSilent(timerAutoSync ? 0 : 1);
        timerMode.SetBounds(8, 6, 244, 34);
        btnTimerAppearance.SetBounds(W - 144, 6, 136, 34);
        chkTimerEventPreview.SetBounds(W - 274, 11, 122, 24);
        bool compact = H < 510 || chainOpen;
        int hero = compact ? 72 : 123;
        pTimerDiv1.SetBounds(8, 46, W - 16, 1);
        lblTimerBig.Font = TrackFont("Consolas", compact ? 29f : 38f, FontStyle.Bold);
        lblTimerBig.SetBounds(8, 51, 216, hero - 12);
        lblTimerState.SetBounds(230, 53, W - 246, hero - 16);
        int y = 48 + hero;
        btnTimerStart.SetBounds(8, y, 178, 36);
        btnTimerPause.SetBounds(194, y, 158, 36);
        btnTimerVis.SetBounds(W - 178, y, 170, 36);
        resetTimer.SetBounds(360, y, 90, 36);
        btnTimerPause.Visible = resetTimer.Visible = !timerAutoSync;
        int row = y + 50;
        foreach (Control c in new Control[] { lblTimerAutoSrv, cmbTimerAutoSrv, lblTimerAutoOffset, nTimerAutoOffset,
            lblTimerAutoOffsetUnit, editNickname, defaultOffset }) c.Visible = timerAutoSync;
        foreach (Control c in new Control[] { flpTimerPresets, btnTimerAddPreset, nTimerMin, nTimerSec, quickMinutes,
            pTimerPanel.Controls["presetLabel"], pTimerPanel.Controls["lblDurTitle"], pTimerPanel.Controls["lblDurSec"], pTimerPanel.Controls["lblDurMin"] }) c.Visible = !timerAutoSync;
        if (timerAutoSync)
        {
            editNickname.SetBounds(194, y, Math.Min(320, W - 386), 36);
            editNickname.Visible = !NeedsTimerNickname();
            editNickname.Text = "昵称：" + (string.IsNullOrEmpty(mySteamName) ? "未填写" : mySteamName) + "  ·  修改";
            lblTimerAutoSrv.SetBounds(8, row + 4, 65, 24);
            cmbTimerAutoSrv.SetBounds(74, row, W - 349, 28);
            lblTimerAutoOffset.SetBounds(W - 260, row + 4, 48, 24);
            nTimerAutoOffset.SetBounds(W - 212, row, 62, 28);
            lblTimerAutoOffsetUnit.SetBounds(W - 145, row + 4, 22, 24);
            defaultOffset.SetBounds(W - 118, row - 2, 110, 30);
        }
        else
        {
            pTimerPanel.Controls["presetLabel"].SetBounds(8, row + 5, 72, 22);
            flpTimerPresets.SetBounds(82, row - 3, W - 208, 38);
            btnTimerAddPreset.SetBounds(W - 118, row, 110, 30);
            row += 42;
            pTimerPanel.Controls["lblDurTitle"].SetBounds(8, row + 5, 72, 24);
            nTimerMin.SetBounds(82, row, 60, 26);
            pTimerPanel.Controls["lblDurMin"].SetBounds(146, row + 4, 22, 22);
            nTimerSec.SetBounds(170, row, 52, 26);
            pTimerPanel.Controls["lblDurSec"].SetBounds(226, row + 4, 22, 22);
            quickMinutes.SetBounds(256, row - 3, W - 264, 36);
        }
        pTimerDiv2.SetBounds(8, row + 39, W - 16, 1);
        timerTimeline.SetBounds(8, row + 48, W - 16, 62);
        int chainBarY = row + 118;
        chainToggle.SetBounds(8, chainBarY, 154, 30);
        chainToggle.Text = (chainOpen ? "收起事件" : "时间链事件") + " (" + timerNodes.Count + ") " + (chainOpen ? "▲" : "▼");
        previewTimer.SetBounds(170, chainBarY, 106, 30);
        lblTimerChainTitle.Visible = false;
        btnChainEdit.Visible = btnChainDel.Visible = btnChainClear.Visible = lvTimerChain.Visible = chainOpen;
        lblTimerHint.Visible = !chainOpen;
        UpdateTimerHint();
        if (btnChainClear != null) btnChainClear.SetBounds(W - 72, chainBarY, 64, 28);
        if (btnChainDel != null) btnChainDel.SetBounds(W - 142, chainBarY, 64, 28);
        if (btnChainEdit != null) btnChainEdit.SetBounds(W - 222, chainBarY, 74, 28);
        if (btnChainAdd != null) btnChainAdd.SetBounds(W - (chainOpen ? 340 : 120), chainBarY, 112, 30);
        if (lblTimerChainTitle != null) lblTimerChainTitle.SetBounds(8, chainBarY + 4, Math.Max(180, W - 356), 22);

        int lvTop = chainBarY + 34;
        int hintH = 22;
        int hintY = chainOpen ? H : chainBarY + 44;
        int lvH = Math.Max(36, hintY - 6 - lvTop);
        if (lvTimerChain != null)
        {
            lvTimerChain.SetBounds(8, lvTop, W - 16, lvH);
            if (lvTimerChain.Columns.Count == 4)
            {
                int cw0 = 44, cw1 = 196, cw3 = 104;
                int cw2 = Math.Max(180, W - 16 - cw0 - cw1 - cw3 - 24);
                lvTimerChain.Columns[0].Width = cw0;
                lvTimerChain.Columns[1].Width = cw1;
                lvTimerChain.Columns[2].Width = cw2;
                lvTimerChain.Columns[3].Width = cw3;
            }
        }
        if (lblTimerHint != null) lblTimerHint.SetBounds(8, hintY, W - 16, hintH);
    }

    void UpdateTimerHint()
    {
        if (lblTimerHint == null) return;
        string hint = "在游戏或本页按 " + KeyName(HK_OFFSET_UP) + " 加 1 秒，按 " + KeyName(HK_OFFSET_DOWN) + " 减 1 秒。校准值自动保存。";
        lblTimerHint.Text = timerAutoSync ? hint : "右键管理手动方案。快捷时长会保存到当前方案；模拟播放不会改变实际计时。";
        if (timerPresetTip != null) timerPresetTip.SetToolTip(nTimerAutoOffset, hint);
    }

    void ApplyTimerPresetIndex(int idx, bool initQuiet)
    {
        if (!initQuiet && timerAutoSync)
        {
            timerAutoSync = false;
            ResetTimerFollow("");
        }
        if (timerPresets.Count == 0) timerPresets.Add(new TimerChainPreset());
        if (idx < 0 || idx >= timerPresets.Count) idx = 0;
        activePresetIdx = idx;
        TimerChainPreset p = timerPresets[idx];
        countdown.TotalSeconds = Math.Max(1, p.TotalSec);

        suppressTimerCtrl = true;
        if (nTimerMin != null) nTimerMin.Value = Math.Max(nTimerMin.Minimum, Math.Min(nTimerMin.Maximum, countdown.TotalSeconds / 60));
        if (nTimerSec != null) nTimerSec.Value = Math.Max(nTimerSec.Minimum, Math.Min(nTimerSec.Maximum, countdown.TotalSeconds % 60));
        suppressTimerCtrl = false;

        timerNodes.Clear();
        for (int i = 0; i < p.Nodes.Count; i++) timerNodes.Add(p.Nodes[i].Clone());
        timerNodes.Sort(TimerChainNode.CompareNodes);

        countdown.Reset(countdown.Running && !initQuiet, DateTime.Now);
        timerFlashDim = false;

        EvaluateCurrentTimeline();
        RebuildTimerPresetButtons();
        RefillTimerChainList();
        SyncTimerOverlay(true);
        UpdateTimerButtonsStyle();
        UpdateTimerUi();
        if (!initQuiet) SaveSettings();
    }

    void CreateCleanTimerPreset()
    {
        string nm = PromptText("新建方案", "输入新时间链方案名称：", "新方案");
        if (nm == null) return;
        nm = nm.Trim();
        if (nm.Length == 0) nm = "新方案";

        var p = new TimerChainPreset();
        p.Name = nm;
        p.TotalSec = 1080;
        timerPresets.Add(p);
        ApplyTimerPresetIndex(timerPresets.Count - 1, false);
        toast.ShowText("已新建空方案：" + nm);
    }

    void DuplicateTimerPreset(int idx)
    {
        if (idx < 0 || idx >= timerPresets.Count) return;
        if (!ConfirmTimerChange()) return;
        TimerChainPreset copy = timerPresets[idx].Clone();
        copy.Name = timerPresets[idx].Name + "（复制）";
        timerPresets.Add(copy);
        ApplyTimerPresetIndex(timerPresets.Count - 1, false);
        toast.ShowText("已复制方案：" + copy.Name);
    }

    void RenameTimerPreset(int idx)
    {
        if (idx < 0 || idx >= timerPresets.Count) return;
        string nm = PromptText("重命名方案", "输入新的方案名称：", timerPresets[idx].Name);
        if (nm == null) return;
        nm = nm.Trim();
        if (nm.Length == 0) return;
        timerPresets[idx].Name = nm;
        RebuildTimerPresetButtons();
        UpdateTimerUi();
        SaveSettings();
    }

    void DeleteTimerPreset(int idx)
    {
        if (idx < 0 || idx >= timerPresets.Count) return;
        string nm = timerPresets[idx].Name;
        if (timerPresets.Count == 1) { toast.ShowText("请至少保留一个手动方案"); return; }
        if (MessageBox.Show(this, "删除方案「" + nm + "」及其全部事件？", "删除方案", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        timerPresets.RemoveAt(idx);
        if (timerPresets.Count == 0)
        {
            activePresetIdx = -1;
            RebuildTimerPresetButtons();
            UpdateTimerUi();
        }
        else if (activePresetIdx == idx)
        {
            ApplyTimerPresetIndex(Math.Min(idx, timerPresets.Count - 1), true);
        }
        else
        {
            if (activePresetIdx > idx) activePresetIdx--;
            RebuildTimerPresetButtons();
            UpdateTimerUi();
        }
        SaveSettings();
        toast.ShowText("已删除方案：" + nm);
    }

    void RebuildTimerPresetButtons()
    {
        if (flpTimerPresets == null) return;
        ClearAndDisposeControls(flpTimerPresets);

        for (int i = 0; i < timerPresets.Count; i++)
        {
            int idx = i;
            TimerChainPreset p = timerPresets[i];
            var b = new Button();
            b.Text = p.Name;
            b.Tag = idx;
            b.AutoSize = true;
            b.MinimumSize = new Size(68, 30);
            b.MaximumSize = new Size(200, 30);
            b.Margin = new Padding(0, 0, 6, 4);
            b.Padding = new Padding(3, 0, 3, 0);
            b.FlatStyle = FlatStyle.Flat;
            b.Cursor = Cursors.Hand;
            b.Click += delegate { if (ConfirmTimerChange()) ApplyTimerPresetIndex(idx, false); };
            if (timerPresetTip != null) timerPresetTip.SetToolTip(b, "左键切换方案 · 右键可复制、重命名或删除");
            var cms = new ContextMenuStrip();
            b.Disposed += delegate { cms.Dispose(); };
            cms.Items.Add("复制预设", null, delegate { DuplicateTimerPreset(idx); });
            cms.Items.Add("重命名方案…", null, delegate { RenameTimerPreset(idx); });
            cms.Items.Add("删除此方案", null, delegate { DeleteTimerPreset(idx); });
            b.ContextMenuStrip = cms;
            flpTimerPresets.Controls.Add(b);
        }
        UpdateTimerButtonsStyle();
    }

    void AddTimerChainNode()
    {
        TimerChainNode created = PromptTimerChainNode(null);
        if (created == null) return;
        lastAddedTriggerMode = created.TriggerMode;
        timerNodes.Add(created);
        timerNodes.Sort(TimerChainNode.CompareNodes);
        SyncCurrentNodesToActivePreset();
        EvaluateCurrentTimeline();
        RefillTimerChainList();
        SyncTimerOverlay(true);
        UpdateTimerUi();
        SaveSettings();
    }

    void EditSelectedTimerChainNode()
    {
        if (lvTimerChain == null || lvTimerChain.SelectedIndices.Count == 0)
        {
            toast.ShowText("请先在下方列表选中一条事件");
            return;
        }
        int idx = lvTimerChain.SelectedIndices[0];
        if (idx < 0 || idx >= timerNodes.Count) return;
        TimerChainNode edited = PromptTimerChainNode(timerNodes[idx]);
        if (edited == null) return;
        timerNodes[idx] = edited;
        timerNodes.Sort(TimerChainNode.CompareNodes);
        SyncCurrentNodesToActivePreset();
        EvaluateCurrentTimeline();
        RefillTimerChainList();
        SyncTimerOverlay(true);
        UpdateTimerUi();
        SaveSettings();
    }

    void DeleteSelectedTimerChainNode()
    {
        if (lvTimerChain == null || lvTimerChain.SelectedIndices.Count == 0)
        {
            toast.ShowText("请先选中要删除的事件");
            return;
        }
        int idx = lvTimerChain.SelectedIndices[0];
        if (idx < 0 || idx >= timerNodes.Count) return;
        timerNodes.RemoveAt(idx);
        SyncCurrentNodesToActivePreset();
        EvaluateCurrentTimeline();
        RefillTimerChainList();
        SyncTimerOverlay(true);
        UpdateTimerUi();
        SaveSettings();
    }

    void ClearTimerChainNodes()
    {
        if (timerNodes.Count == 0) return;
        if (MessageBox.Show(this, "确定清空当前时间链中的所有事件？",
                "RX 工具箱", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;
        timerNodes.Clear();
        SyncCurrentNodesToActivePreset();
        EvaluateCurrentTimeline();
        RefillTimerChainList();
        SyncTimerOverlay(true);
        UpdateTimerUi();
        SaveSettings();
    }

    void RefillTimerChainList()
    {
        LayoutTimer();
        if (lvTimerChain == null) return;
        int selIdx = (lvTimerChain.SelectedIndices.Count > 0) ? lvTimerChain.SelectedIndices[0] : -1;
        lvTimerChain.BeginUpdate();
        lvTimerChain.Items.Clear();
        for (int i = 0; i < timerNodes.Count; i++)
        {
            TimerChainNode n = timerNodes[i];
            var it = new ListViewItem((i + 1).ToString());
            it.UseItemStyleForSubItems = false;
            it.SubItems.Add(n.FormatTimeRange());
            it.SubItems.Add(n.FormatEffects());
            it.SubItems.Add("待触发");
            lvTimerChain.Items.Add(it);
        }
        if (selIdx >= 0 && selIdx < lvTimerChain.Items.Count)
            lvTimerChain.Items[selIdx].Selected = true;
        lvTimerChain.EndUpdate();
        UpdateTimerChainRowsState();
        if (timerTimeline != null)
        {
            int effTot = Math.Max(1, countdown.TotalSeconds);
            if (timerAutoSync && countdown.RemainingSeconds > effTot) effTot = countdown.RemainingSeconds;
            timerTimeline.TotalSeconds = effTot;
            timerTimeline.RemainingSeconds = countdown.RemainingSeconds;
            timerTimeline.IsRunning = timerAutoSync ? HasLiveTime() : countdown.Running && !countdown.Paused;
            timerTimeline.Nodes = timerNodes;
            timerTimeline.Invalidate();
        }
    }

    void UpdateTimerChainRowsState()
    {
        if (lvTimerChain == null) return;
        bool activeClock = timerAutoSync ? HasLiveTime() : countdown.Running || countdown.RemainingSeconds != countdown.TotalSeconds;
        Color rowBg = IsDark ? Color.FromArgb(13, 17, 23) : Color.White;
        Color txtNormal = IsDark ? Color.FromArgb(230, 237, 243) : Color.FromArgb(30, 41, 59);
        Color txtMuted = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(110, 120, 134);

        for (int i = 0; i < lvTimerChain.Items.Count && i < timerNodes.Count; i++)
        {
            ListViewItem it = lvTimerChain.Items[i];
            TimerChainNode n = timerNodes[i];
            it.BackColor = rowBg;
            for (int c = 0; c < 3; c++)
            {
                it.SubItems[c].BackColor = rowBg;
                it.SubItems[c].ForeColor = txtNormal;
            }
            string stTxt = "待触发";
            Color stFg = txtMuted;
            Color stBg = rowBg;
            bool boldSt = false;

            if (activeClock)
            {
                if (n.IsActiveAt(countdown.RemainingSeconds))
                {
                    stTxt = "● 生效中";
                    boldSt = true;
                    bool isRed = (n.ColorIdx == 5);
                    if (IsDark)
                    {
                        stFg = isRed ? Color.FromArgb(255, 161, 152) : Color.FromArgb(126, 231, 135);
                        stBg = isRed ? Color.FromArgb(68, 28, 34) : Color.FromArgb(22, 58, 38);
                    }
                    else
                    {
                        stFg = isRed ? Color.FromArgb(185, 28, 28) : Color.FromArgb(21, 128, 61);
                        stBg = isRed ? Color.FromArgb(254, 226, 226) : Color.FromArgb(220, 252, 231);
                    }
                }
                else if (countdown.RemainingSeconds < n.EffectiveEndSec())
                {
                    stTxt = "已过";
                }
            }

            if (it.SubItems[3].Text != stTxt) it.SubItems[3].Text = stTxt;
            it.SubItems[3].ForeColor = stFg;
            it.SubItems[3].BackColor = stBg;
            it.SubItems[3].Font = TrackFont("Microsoft YaHei UI", 8.5f, boldSt ? FontStyle.Bold : FontStyle.Regular);
        }
        if (lvTimerChain.IsHandleCreated) lvTimerChain.Invalidate();
    }

    void UpdateTimerButtonsStyle()
    {
        LayoutTimer();
        if (btnTimerStart != null)
        {
            UpdateTimerActionLabel();
            StyleMainAction(btnTimerStart, false);
        }
        if (btnTimerPause != null)
        {
            btnTimerPause.Enabled = !timerAutoSync && countdown.Running;
            btnTimerPause.Text = (countdown.Paused ? "▶ 继续 (" : "⏸ 暂停 (") + KeyName(8) + ")";
        }
        if (nTimerMin != null) nTimerMin.Enabled = !timerAutoSync;
        if (nTimerSec != null) nTimerSec.Enabled = !timerAutoSync;
        if (quickMinutes != null) quickMinutes.Enabled = !countdown.Running;
        if (btnTimerVis != null)
        {
            bool shown = (timerOverlay != null && timerOverlay.Visible);
            btnTimerVis.Text = (shown ? "隐藏悬浮窗 (" : "显示悬浮窗 (") + KeyName(7) + ")";
            btnTimerVis.FlatStyle = FlatStyle.Flat;
            if (IsDark)
            {
                btnTimerVis.BackColor = shown ? Color.FromArgb(22, 58, 38) : Color.FromArgb(33, 38, 45);
                btnTimerVis.ForeColor = shown ? Color.FromArgb(126, 231, 135) : Color.FromArgb(230, 237, 243);
                btnTimerVis.FlatAppearance.BorderColor = shown ? Color.FromArgb(46, 160, 67) : Color.FromArgb(54, 59, 66);
                btnTimerVis.FlatAppearance.MouseOverBackColor = shown ? Color.FromArgb(28, 74, 48) : Color.FromArgb(44, 52, 63);
            }
            else
            {
                btnTimerVis.BackColor = shown ? Color.FromArgb(220, 252, 231) : Color.FromArgb(248, 250, 252);
                btnTimerVis.ForeColor = shown ? Color.FromArgb(21, 128, 61) : Color.FromArgb(30, 41, 59);
                btnTimerVis.FlatAppearance.BorderColor = shown ? Color.FromArgb(134, 239, 172) : Color.FromArgb(203, 213, 225);
                btnTimerVis.FlatAppearance.MouseOverBackColor = shown ? Color.FromArgb(187, 247, 208) : Color.FromArgb(238, 242, 248);
            }
        }
        if (flpTimerPresets != null)
        {
            for (int i = 0; i < flpTimerPresets.Controls.Count; i++)
            {
                var b = flpTimerPresets.Controls[i] as Button;
                if (b == null) continue;
                int pidx = (b.Tag is int) ? (int)b.Tag : -99;
                bool active = timerAutoSync ? (pidx == -1) : (pidx == activePresetIdx);
                b.FlatStyle = FlatStyle.Flat;
                if (IsDark)
                {
                    b.BackColor = active ? Color.FromArgb(27, 47, 74) : Color.FromArgb(33, 38, 45);
                    b.ForeColor = active ? Color.FromArgb(121, 192, 255) : Color.FromArgb(230, 237, 243);
                    b.FlatAppearance.BorderColor = active ? Color.FromArgb(56, 139, 253) : Color.FromArgb(54, 59, 66);
                    b.FlatAppearance.MouseOverBackColor = active ? Color.FromArgb(35, 60, 94) : Color.FromArgb(44, 52, 63);
                }
                else
                {
                    b.BackColor = active ? Color.FromArgb(219, 234, 254) : Color.FromArgb(248, 250, 252);
                    b.ForeColor = active ? Color.FromArgb(24, 64, 128) : Color.FromArgb(30, 41, 59);
                    b.FlatAppearance.BorderColor = active ? Color.FromArgb(147, 197, 253) : Color.FromArgb(203, 213, 225);
                    b.FlatAppearance.MouseOverBackColor = active ? Color.FromArgb(191, 219, 254) : Color.FromArgb(238, 242, 248);
                }
            }
        }
    }

    void UpdateTimerFlashPreview()
    {
        if (lblTimerBig == null) return;
        int cidx = ((timerActiveColorIdx % CountdownOverlay.TimerPalette.Length) + CountdownOverlay.TimerPalette.Length) % CountdownOverlay.TimerPalette.Length;
        Color c = CountdownOverlay.TimerPalette[cidx];
        // 白天背景白底下的浅亮色稍微压暗一档保证界面里也看清
        if (!IsDark)
        {
            if (cidx == 0) c = Color.FromArgb(21, 128, 61);
            else if (cidx == 1) c = Color.FromArgb(8, 145, 178);
            else if (cidx == 2) c = Color.FromArgb(37, 99, 235);
            else if (cidx == 3) c = Color.FromArgb(180, 110, 0);
            else if (cidx == 4) c = Color.FromArgb(217, 119, 6);
            else if (cidx == 5) c = Color.FromArgb(220, 38, 38);
            else if (cidx == 6) c = Color.FromArgb(30, 41, 59);
        }
        if (timerFlashDim)
            c = IsDark ? Color.FromArgb(72, 82, 96) : Color.FromArgb(185, 195, 208);
        if (lblTimerBig.ForeColor != c) lblTimerBig.ForeColor = c;
    }

    void UpdateTimerActionLabel()
    {
        if (btnTimerStart == null) return;
        btnTimerStart.Text = NeedsTimerNickname() ? "填写游戏昵称…" : (timerAutoSync ? "立即同步" : countdown.Running ? "重新计时" : "开始计时") + " (" + KeyName(6) + ")";
    }

    void UpdateTimerUi()
    {
        UpdateTimerActionLabel();
        if (lblTimerBig != null)
        {
            bool waiting = timerAutoSync && !HasLiveTime();
            string txt = waiting ? "--:--" : CountdownOverlay.FormatMmSs(countdown.RemainingSeconds);
            if (lblTimerBig.Text != txt) lblTimerBig.Text = txt;
            if (waiting) lblTimerBig.ForeColor = ThemePalette.TextMuted;
            else UpdateTimerFlashPreview();
        }
        if (lblTimerState != null)
        {
            string st;
            Color sc;
            if (timerAutoSync)
            {
                string followAddr = GetTimerAutoTargetAddr();
                ServerRoundState stRound = GetTimerAutoRoundState();
                long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                int liveSec = (stRound != null) ? stRound.GetLiveRemainSec(nowTicks) : -1;
                if (liveSec >= 0)
                {
                    st = "";
                    if (timerActiveColorIdx == 5)
                        sc = Color.FromArgb(239, 68, 68);
                    else if (timerActiveColorIdx == 4)
                        sc = IsDark ? Color.FromArgb(251, 191, 36) : Color.FromArgb(217, 119, 6);
                    else
                        sc = IsDark ? Color.FromArgb(126, 231, 135) : Color.FromArgb(21, 128, 61);
                }
                else
                {
                    string phase;
                    if (IsTimerAutoFollowMode() && followAddr.Length == 0)
                    {
                        if (string.IsNullOrWhiteSpace(mySteamName))
                            phase = "请填写昵称\r\n或手动选服";
                        else if (favList.Length == 0) phase = "请先在挤服助手中添加服务器";
                        else if (!string.IsNullOrEmpty(timerAutoScanNote))
                            phase = timerAutoScanNote;
                        else
                            phase = "正在查找所在服务器…";
                    }
                    else
                    {
                        phase = stRound != null && stRound.RoundTimeLeft >= 0 ? "数据过期，等待同步" :
                            (stRound != null && !string.IsNullOrEmpty(stRound.RoundPhase)) ? stRound.RoundPhase : "等待状态站数据...";
                    }
                    st = phase;
                    sc = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(90, 100, 114);
                }
            }
            else if (countdown.Running && !countdown.Paused)
            {
                st = string.IsNullOrEmpty(timerActiveLabel) ? "倒计时中" : ("倒计时中 · " + timerActiveLabel);
                if (timerActiveColorIdx == 5)
                    sc = Color.FromArgb(239, 68, 68);
                else if (timerActiveColorIdx == 4)
                    sc = IsDark ? Color.FromArgb(251, 191, 36) : Color.FromArgb(217, 119, 6);
                else
                    sc = IsDark ? Color.FromArgb(126, 231, 135) : Color.FromArgb(21, 128, 61);
            }
            else if (countdown.Running && countdown.Paused)
            {
                st = string.IsNullOrEmpty(timerActiveLabel) ? "已暂停" : ("已暂停 · " + timerActiveLabel);
                sc = IsDark ? Color.FromArgb(227, 179, 65) : Color.FromArgb(180, 83, 9);
            }
            else if (countdown.RemainingSeconds == 0)
            {
                st = string.IsNullOrEmpty(timerActiveLabel) ? "已到点 00:00" : ("已到点 · " + timerActiveLabel);
                sc = Color.FromArgb(239, 68, 68);
            }
            else
            {
                string pn = (activePresetIdx >= 0 && activePresetIdx < timerPresets.Count) ? timerPresets[activePresetIdx].Name : "";
                st = pn.Length > 0 ? ("未启动 · " + pn) : "未启动";
                sc = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(90, 100, 114);
            }
            if (timerAutoSync && st.Length == 0 && HasLiveTime())
            {
                var liveRound = GetTimerAutoRoundState();
                st = (liveRound.IsCachedFallback ? "缓存估算" : "已同步") + " · " + GetTimerServerShortLabel(GetTimerAutoTargetAddr())
                    + " · " + (liveRound.Is5KMode ? "5K" : "常规") + (liveRound.RoundsLeft >= 0 ? " · 剩余 " + liveRound.RoundsLeft + " 局" : "")
                    + "\r\n" + (string.IsNullOrEmpty(timerActiveLabel) ? "" : timerActiveLabel + " · ")
                    + (timerShowEventPreview ? TimerAutoSync.GetTimerEventPreviewText(countdown.RemainingSeconds, liveRound) : "");
            }
            if (lblTimerState.Text != st) lblTimerState.Text = st;
            if (lblTimerState.ForeColor != sc) lblTimerState.ForeColor = sc;
        }
        UpdateTimerChainRowsState();
        if (timerTimeline != null)
        {
            int effTot = Math.Max(1, countdown.TotalSeconds);
            if (timerAutoSync && countdown.RemainingSeconds > effTot) effTot = countdown.RemainingSeconds;
            timerTimeline.AutoSync = timerAutoSync;
            timerTimeline.TotalSeconds = timerAutoSync && !HasLiveTime() ? countdown.TotalSeconds : effTot;
            timerTimeline.RemainingSeconds = countdown.RemainingSeconds;
            timerTimeline.IsRunning = timerAutoSync ? HasLiveTime() : countdown.Running && !countdown.Paused;
            timerTimeline.Nodes = timerNodes;
            timerTimeline.Invalidate();
        }
    }
}
