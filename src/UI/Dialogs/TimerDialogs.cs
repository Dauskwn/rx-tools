using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    void ShowTimerSimulation()
    {
        var nodes = EditorNodes.ConvertAll(n => n.Clone());
        int total = EditorDuration, defaultColor = timerColorIdx;
        string suffix = timerAutoSync ? (editingFiveK ? " · 5K" : " · 常规") : "";
        using (var f = new Form { Text = "时间链模拟播放" + suffix, ClientSize = new Size(604, 308), StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false })
        using (var pulse = new System.Windows.Forms.Timer { Interval = 35 })
        {
            var display = new Label { TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false, Font = TrackFont("Consolas", 25, FontStyle.Bold) };
            display.SetBounds(12, 12, 580, 96);
            var timeline = new TimelineCanvas { TotalSeconds = total, Nodes = nodes };
            timeline.SetBounds(12, 118, 580, 64);
            var rate = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            int[] rates = { 1, 5, 10, 30, 60 };
            foreach (int speed in rates) rate.Items.Add(speed + " 倍速");
            rate.SelectedIndex = 2; rate.SetBounds(480, 199, 110, 28);
            var play = new Button { Text = "播放" };
            var reset = new Button { Text = "重置" };
            var prev = new Button { Text = "上一事件" };
            var next = new Button { Text = "下一事件" };
            int x = 12;
            foreach (Button b in new Button[] { play, reset, prev, next }) { b.SetBounds(x, 194, 108, 34); x += 116; }
            var info = new Label { Text = "仅在此窗口预览。点击时间轴可跳转；跳转事件时会暂停播放。", AutoEllipsis = true };
            info.SetBounds(14, 252, 574, 38);
            f.Controls.AddRange(new Control[] { display, timeline, play, reset, prev, next, rate, info });
            ThemeDialog(f);
            display.BackColor = Color.FromArgb(19, 26, 36);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double remaining = total, last = 0;
            bool playing = false;
            Action draw = delegate
            {
                int sec = (int)Math.Ceiling(remaining), color, flash;
                string label;
                TimerChainPreset.EvaluateTimeline(nodes, sec, defaultColor, out color, out flash, out label);
                Color fg = CountdownOverlay.TimerPalette[Math.Max(0, Math.Min(6, color))];
                float alpha = flash == 0 || !playing ? 1f : TimerService.Pulse(flash, DateTime.Today, DateTime.Now);
                display.ForeColor = Color.FromArgb((int)(fg.R * alpha), (int)(fg.G * alpha), (int)(fg.B * alpha));
                display.Text = CountdownOverlay.FormatMmSs(sec) + (string.IsNullOrEmpty(label) ? "" : "\r\n" + label);
                timeline.RemainingSeconds = sec; timeline.IsRunning = playing; timeline.Invalidate();
                play.Text = playing ? "暂停" : sec == 0 ? "重新播放" : "播放";
                prev.Enabled = nodes.Exists(n => n.EffectiveStartSec() > sec && n.EffectiveStartSec() <= total);
                next.Enabled = nodes.Exists(n => n.EffectiveStartSec() < sec);
            };
            Action<int> seek = delegate(int sec) { playing = false; remaining = Math.Max(0, Math.Min(total, sec)); draw(); };
            timeline.SeekRequested += seek;
            timeline.NodeClicked += delegate(int index) { seek(nodes[index].EffectiveStartSec()); };
            reset.Click += delegate { seek(total); };
            prev.Click += delegate { for (int i = nodes.Count - 1; i >= 0; i--) if (nodes[i].EffectiveStartSec() > Math.Ceiling(remaining)) { seek(nodes[i].EffectiveStartSec()); break; } };
            next.Click += delegate { foreach (var n in nodes) if (n.EffectiveStartSec() < Math.Ceiling(remaining)) { seek(n.EffectiveStartSec()); break; } };
            play.Click += delegate { if (remaining <= 0) remaining = total; playing = !playing; last = clock.Elapsed.TotalSeconds; draw(); };
            pulse.Tick += delegate
            {
                if (!playing) return;
                double now = clock.Elapsed.TotalSeconds;
                remaining = Math.Max(0, remaining - (now - last) * rates[rate.SelectedIndex]); last = now;
                if (remaining == 0) playing = false;
                draw();
            };
            draw(); pulse.Start(); f.ShowDialog(this);
        }
    }

    void ShowTimerAppearanceDialog()
    {
        using (var dlg = new Form())
        {
            dlg.Text = "倒计时悬浮窗外观设置";
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.AutoScaleMode = AutoScaleMode.None;
            dlg.ClientSize = new Size(376, 268);
            dlg.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);

            var lbFont = new Label { Text = "字号：", AutoSize = false };
            lbFont.SetBounds(18, 20, 68, 22);
            dlg.Controls.Add(lbFont);

            var nFont = new NumericUpDown { Minimum = 12, Maximum = 72, Value = Math.Max(12, Math.Min(72, timerFontSize)) };
            nFont.SetBounds(90, 17, 74, 26);
            dlg.Controls.Add(nFont);

            var lbCol = new Label { Text = "默认色：", AutoSize = false };
            lbCol.SetBounds(182, 20, 62, 22);
            dlg.Controls.Add(lbCol);

            var cmbCol = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cmbCol.Items.AddRange(CountdownOverlay.TimerColorNames);
            cmbCol.SelectedIndex = Math.Max(0, Math.Min(CountdownOverlay.TimerColorNames.Length - 1, timerColorIdx));
            cmbCol.SetBounds(246, 17, 110, 26);
            dlg.Controls.Add(cmbCol);

            var lbAnc = new Label { Text = "位置：", AutoSize = false };
            lbAnc.SetBounds(18, 60, 72, 22);
            dlg.Controls.Add(lbAnc);

            var cmbAnc = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cmbAnc.Items.AddRange(CountdownOverlay.AnchorNames);
            cmbAnc.SelectedIndex = Math.Max(0, Math.Min(CountdownOverlay.AnchorNames.Length - 1, timerAnchorIdx));
            cmbAnc.SetBounds(90, 57, 266, 26);
            dlg.Controls.Add(cmbAnc);

            var lbX = new Label { Text = "X 偏移：", AutoSize = false };
            lbX.SetBounds(18, 100, 68, 22);
            dlg.Controls.Add(lbX);

            const int limit = CountdownOverlay.OffsetLimit;
            var nX = new NumericUpDown { Minimum = -limit, Maximum = limit, Value = timerOffX };
            nX.SetBounds(90, 97, 84, 26);
            dlg.Controls.Add(nX);

            var lbY = new Label { Text = "Y 偏移：", AutoSize = false };
            lbY.SetBounds(190, 100, 60, 22);
            dlg.Controls.Add(lbY);

            var nY = new NumericUpDown { Minimum = -limit, Maximum = limit, Value = timerOffY };
            nY.SetBounds(254, 97, 102, 26);
            dlg.Controls.Add(nY);

            var display = new ThemedComboBox { Left = 90, Top = 137, Width = 266 };
            var devices = new List<string> { "" };
            display.Items.Add("跟随游戏（未启动时用主屏）");
            foreach (var screen in Screen.AllScreens)
            {
                devices.Add(screen.DeviceName);
                display.Items.Add(screen.DeviceName.Replace(@"\\.\DISPLAY", "屏幕 ") + (screen.Primary ? " · 主屏" : "")
                    + " · " + screen.Bounds.Width + " × " + screen.Bounds.Height);
            }
            if (!devices.Contains(timerScreen))
            {
                devices.Add(timerScreen);
                display.Items.Add("原屏幕未连接 · 暂时跟随游戏");
            }
            display.SelectedIndex = devices.IndexOf(timerScreen);
            dlg.Controls.Add(new Label { Text = "显示器：", Left = 18, Top = 140, Width = 72 });
            dlg.Controls.Add(display);

            var hint = new Label { Text = "拖动蓝色预览框，松开固定。按 Esc 或右键取消。", AutoSize = false };
            hint.SetBounds(18, 180, 350, 25);
            var drag = new Button { Text = "拖动定位", FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            drag.SetBounds(18, 214, 106, 34);
            dlg.Controls.AddRange(new Control[] { hint, drag });

            var btnReset = new Button { Text = "重置位置", FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnReset.SetBounds(134, 214, 96, 34);
            dlg.Controls.Add(btnReset);

            var btnOk = new Button { Text = "完成", DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnOk.SetBounds(268, 214, 88, 34);
            dlg.Controls.Add(btnOk);
            dlg.AcceptButton = btnOk;

            bool init = true;
            Action<bool> applyLive = delegate(bool layoutChanged)
            {
                if (init) return;
                timerFontSize = (int)nFont.Value;
                if (cmbCol.SelectedIndex >= 0) timerColorIdx = cmbCol.SelectedIndex;
                if (cmbAnc.SelectedIndex >= 0) timerAnchorIdx = cmbAnc.SelectedIndex;
                if (display.SelectedIndex >= 0) timerScreen = devices[display.SelectedIndex];
                timerOffX = (int)nX.Value;
                timerOffY = (int)nY.Value;
                EvaluateCurrentTimeline();
                SyncTimerOverlay(layoutChanged);
                UpdateTimerUi();
                SaveSettings();
            };

            nFont.ValueChanged += delegate { applyLive(true); };
            cmbCol.SelectedIndexChanged += delegate { applyLive(false); };
            cmbAnc.SelectedIndexChanged += delegate { applyLive(true); };
            display.SelectedIndexChanged += delegate { applyLive(true); };
            nX.ValueChanged += delegate { applyLive(true); };
            nY.ValueChanged += delegate { applyLive(true); };
            drag.Click += delegate
            {
                SyncTimerOverlay(true);
                Point p;
                if (!timerOverlay.PickPosition(dlg, out p)) return;
                init = true;
                nX.Value = Math.Max(-limit, Math.Min(limit, p.X));
                nY.Value = Math.Max(-limit, Math.Min(limit, p.Y));
                init = false;
                applyLive(true);
            };
            btnReset.Click += delegate
            {
                init = true;
                cmbAnc.SelectedIndex = 1;
                display.SelectedIndex = 0;
                nX.Value = 0;
                nY.Value = 24;
                init = false;
                applyLive(true);
            };

            init = false;
            ThemeDialog(dlg);
            dlg.ShowDialog(this);
        }
    }

    TimerChainNode PromptTimerChainNode(TimerChainNode existing)
    {
        TimerChainNode src = existing != null ? existing.Clone() : new TimerChainNode();
        if (existing == null)
        {
            src.TriggerMode = Math.Max(0, Math.Min(2, lastAddedTriggerMode));
            src.StartSec = Math.Min(90, EditorDuration);
            src.EndSec = 0;
            src.DurationSec = 5;
            src.ColorIdx = (timerColorIdx >= 0 && timerColorIdx < CountdownOverlay.TimerPalette.Length) ? timerColorIdx : 0;
            src.FlashMode = 0;
            src.LabelText = "";
        }

        using (var f = new Form())
        {
            f.Text = (existing == null ? "添加时间链事件" : "编辑时间链事件")
                + (timerAutoSync ? (editingFiveK ? " · 5K" : " · 常规") + " " + CountdownOverlay.FormatMmSs(EditorDuration) : " · RX 工具箱");
            int limit = timerAutoSync ? EditorDuration : int.MaxValue;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterParent;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ShowInTaskbar = false;
            f.BackColor = Color.White;
            f.ClientSize = new Size(492, 356);

            var lbTrig = new Label();
            lbTrig.Text = "1. 触发时机（按倒计时剩余时间计算）";
            lbTrig.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            lbTrig.SetBounds(16, 12, 460, 22);
            f.Controls.Add(lbTrig);

            var rbM0 = new RadioButton();
            rbM0.Text = "持续数秒";
            rbM0.SetBounds(16, 40, 100, 24);
            rbM0.Checked = (src.TriggerMode == 0);
            f.Controls.Add(rbM0);

            var rbM1 = new RadioButton();
            rbM1.Text = "时间区间";
            rbM1.SetBounds(126, 40, 100, 24);
            rbM1.Checked = (src.TriggerMode == 1);
            f.Controls.Add(rbM1);

            var rbM2 = new RadioButton();
            rbM2.Text = "此后一直生效（至 00:00）";
            rbM2.SetBounds(236, 40, 230, 24);
            rbM2.Checked = (src.TriggerMode == 2);
            f.Controls.Add(rbM2);

            var lbSt = new Label();
            lbSt.Text = "起始时刻：";
            lbSt.SetBounds(16, 74, 78, 22);
            f.Controls.Add(lbSt);

            var nStM = new NumericUpDown();
            nStM.Minimum = 0; nStM.Maximum = 180;
            nStM.Value = Math.Max(0, Math.Min(180, src.StartSec / 60));
            nStM.SetBounds(98, 72, 58, 26);
            f.Controls.Add(nStM);

            var lbStM = new Label();
            lbStM.Text = "分";
            lbStM.SetBounds(160, 74, 20, 22);
            f.Controls.Add(lbStM);

            var nStS = new NumericUpDown();
            nStS.Minimum = 0; nStS.Maximum = 59;
            nStS.Value = Math.Max(0, Math.Min(59, src.StartSec % 60));
            nStS.SetBounds(184, 72, 54, 26);
            f.Controls.Add(nStS);

            var lbStS = new Label();
            lbStS.Text = "秒";
            lbStS.SetBounds(242, 74, 22, 22);
            f.Controls.Add(lbStS);

            var lbDur = new Label();
            lbDur.Text = "持续时长：";
            lbDur.SetBounds(16, 108, 78, 22);
            f.Controls.Add(lbDur);

            var nDur = new NumericUpDown();
            nDur.Minimum = 1; nDur.Maximum = 3600;
            nDur.Value = Math.Max(1, Math.Min(3600, src.DurationSec));
            nDur.SetBounds(98, 106, 66, 26);
            f.Controls.Add(nDur);

            var lbDurU = new Label();
            lbDurU.Text = "秒";
            lbDurU.SetBounds(168, 108, 28, 22);
            f.Controls.Add(lbDurU);

            var lbEn = new Label();
            lbEn.Text = "结束时刻：";
            lbEn.SetBounds(16, 108, 78, 22);
            f.Controls.Add(lbEn);

            var nEnM = new NumericUpDown();
            nEnM.Minimum = 0; nEnM.Maximum = 180;
            nEnM.Value = Math.Max(0, Math.Min(180, src.EndSec / 60));
            nEnM.SetBounds(98, 106, 58, 26);
            f.Controls.Add(nEnM);

            var lbEnM = new Label();
            lbEnM.Text = "分";
            lbEnM.SetBounds(160, 108, 20, 22);
            f.Controls.Add(lbEnM);

            var nEnS = new NumericUpDown();
            nEnS.Minimum = 0; nEnS.Maximum = 59;
            nEnS.Value = Math.Max(0, Math.Min(59, src.EndSec % 60));
            nEnS.SetBounds(184, 106, 54, 26);
            f.Controls.Add(nEnS);

            var lbEnS = new Label();
            lbEnS.Text = "秒";
            lbEnS.SetBounds(242, 108, 22, 22);
            f.Controls.Add(lbEnS);

            var divA = new Panel();
            divA.SetBounds(16, 144, 460, 1);
            divA.BackColor = Color.FromArgb(226, 232, 240);
            f.Controls.Add(divA);

            var lbEff = new Label();
            lbEff.Text = "2. 触发效果（可自由组合叠加）";
            lbEff.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            lbEff.SetBounds(16, 154, 460, 22);
            f.Controls.Add(lbEff);

            var lbCol = new Label();
            lbCol.Text = "数字变色：";
            lbCol.SetBounds(16, 184, 78, 22);
            f.Controls.Add(lbCol);

            var cmbCol = new ThemedComboBox();
            cmbCol.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbCol.Items.Add("保持不变");
            cmbCol.Items.AddRange(CountdownOverlay.TimerColorNames);
            cmbCol.SelectedIndex = (src.ColorIdx >= 0 && src.ColorIdx < CountdownOverlay.TimerColorNames.Length)
                ? (src.ColorIdx + 1) : 0;
            cmbCol.SetBounds(98, 182, 130, 26);
            f.Controls.Add(cmbCol);

            var lbFl = new Label();
            lbFl.Text = "闪烁频率：";
            lbFl.SetBounds(244, 184, 78, 22);
            f.Controls.Add(lbFl);

            var cmbFl = new ThemedComboBox();
            cmbFl.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbFl.Items.AddRange(new object[] { "不闪烁", "低频闪烁 (2秒/次)", "中频闪烁 (1秒/次)", "高频闪烁 (快闪)" });
            cmbFl.SelectedIndex = Math.Max(0, Math.Min(3, src.FlashMode));
            cmbFl.SetBounds(324, 182, 152, 26);
            f.Controls.Add(cmbFl);

            var lbTxt = new Label();
            lbTxt.Text = "文字标注：";
            lbTxt.SetBounds(16, 220, 78, 22);
            f.Controls.Add(lbTxt);

            var txtLbl = new TextBox();
            txtLbl.Text = src.LabelText ?? "";
            txtLbl.MaxLength = 32;
            txtLbl.SetBounds(98, 218, 210, 26);
            f.Controls.Add(txtLbl);

            var lbTxtTip = new Label();
            lbTxtTip.Text = "可留空；如填“刷支援”";
            lbTxtTip.ForeColor = Color.FromArgb(95, 105, 118);
            lbTxtTip.SetBounds(314, 220, 162, 22);
            f.Controls.Add(lbTxtTip);

            var lbPreview = new Label();
            lbPreview.ForeColor = Color.FromArgb(24, 64, 128);
            lbPreview.SetBounds(16, 258, 460, 40);
            f.Controls.Add(lbPreview);

            Func<TimerChainNode> collect = delegate
            {
                var n = new TimerChainNode();
                n.TriggerMode = rbM0.Checked ? 0 : (rbM1.Checked ? 1 : 2);
                n.StartSec = (int)nStM.Value * 60 + (int)nStS.Value;
                n.EndSec = (int)nEnM.Value * 60 + (int)nEnS.Value;
                n.DurationSec = (int)nDur.Value;
                n.ColorIdx = cmbCol.SelectedIndex > 0 ? (cmbCol.SelectedIndex - 1) : -1;
                n.FlashMode = cmbFl.SelectedIndex;
                n.LabelText = (txtLbl.Text ?? "").Trim();
                return n;
            };

            Action refreshDlg = delegate
            {
                bool m0 = rbM0.Checked, m1 = rbM1.Checked;
                lbDur.Visible = m0; nDur.Visible = m0; lbDurU.Visible = m0;
                lbEn.Visible = m1; nEnM.Visible = m1; lbEnM.Visible = m1; nEnS.Visible = m1; lbEnS.Visible = m1;
                TimerChainNode cur = collect();
                lbPreview.Text = "规则预览：" + cur.FormatTimeRange() + " → " + cur.FormatEffects();
            };

            rbM0.CheckedChanged += delegate { refreshDlg(); };
            rbM1.CheckedChanged += delegate { refreshDlg(); };
            rbM2.CheckedChanged += delegate { refreshDlg(); };
            nStM.ValueChanged += delegate { refreshDlg(); };
            nStS.ValueChanged += delegate { refreshDlg(); };
            nDur.ValueChanged += delegate { refreshDlg(); };
            nEnM.ValueChanged += delegate { refreshDlg(); };
            nEnS.ValueChanged += delegate { refreshDlg(); };
            cmbCol.SelectedIndexChanged += delegate { refreshDlg(); };
            cmbFl.SelectedIndexChanged += delegate { refreshDlg(); };
            txtLbl.TextChanged += delegate { refreshDlg(); };
            refreshDlg();

            var bOk = new Button();
            bOk.Text = "确定";
            bOk.SetBounds(304, 310, 82, 32);
            bOk.Click += delegate
            {
                TimerChainNode cur = collect();
                if (cur.EffectiveStartSec() > limit)
                {
                    MessageBox.Show(f, "触发时间不能超过整局时长 " + CountdownOverlay.FormatMmSs(limit) + "。", "时间链事件");
                    return;
                }
                if (cur.ColorIdx < 0 && cur.FlashMode == 0 && string.IsNullOrEmpty(cur.LabelText))
                {
                    toast.ShowText("请至少设置变色、闪烁或文字标注中的一项");
                    return;
                }
                f.DialogResult = DialogResult.OK;
                f.Close();
            };
            f.Controls.Add(bOk);

            var bNo = new Button();
            bNo.Text = "取消";
            bNo.SetBounds(394, 310, 82, 32);
            bNo.DialogResult = DialogResult.Cancel;
            f.Controls.Add(bNo);

            f.AcceptButton = bOk;
            f.CancelButton = bNo;
            ThemeDialog(f);
            if (f.ShowDialog(this) != DialogResult.OK) return null;
            return collect();
        }
    }
}
