using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WSize = Windows.Foundation.Size;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

public partial class MainForm
{
    void HandleHotkey(int id)
    {
        if (id == 3 && overlay.CustomImage != null)
        {
            toast.ShowText("图片准星使用原图颜色");
            return;
        }
        switch (id)
        {
            case 1:
                if (!SelectNextCrossPreset(true)) toast.ShowText("没有可用的快捷方案，请检查图片");
                else toast.ShowText(TrySaveSettings() ? CrossSwitchSummary() : "已切换，但未能保存设置");
                break;
            case 2:
                ToggleStart();
                break;
            case 3:
                overlay.CycleColor();
                suppressSettingsSave = true;
                if (cmbColor != null) cmbColor.SelectedIndex = overlay.ColorIndex;
                suppressSettingsSave = false;
                if (crossPreview != null) crossPreview.Invalidate();
                if (SaveCrossEdit()) toast.ShowText("准星颜色：" + Overlay.ColorNames[overlay.ColorIndex]);
                RefreshUi(true);
                break;
            case 4:
                ToggleCross();
                break;
            case 5:
                Native.Log("quit via hotkey");
                ExitAppReal();
                break;
            case 6:
                StartOrResetCountdown();
                break;
            case 7:
                ToggleCountdownOverlay();
                break;
            case 8:
                PauseOrResumeCountdown();
                break;
            case HK_OFFSET_DOWN:
            case HK_OFFSET_UP:
                if (!timerAutoSync || suppressTimerCtrl || nTimerAutoOffset == null) return;
                long calibrationNow = System.Diagnostics.Stopwatch.GetTimestamp();
                if (!timerCalibration.Observe(GetTimerAutoTargetAddr(), GetTimerAutoRoundState(), calibrationNow)) return;
                timerCalibration.Adjust(timerAutoOffsetSec, id == HK_OFFSET_UP ? 1 : -1, calibrationNow);
                SyncTimerFromServerStatus(true);
                break;
        }
    }

    static string ForegroundTitle()
    {
        if (Environment.GetEnvironmentVariable("RX_LOG_WINDOW_TITLE") != "1") return "(hidden)";
        try
        {
            IntPtr h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero) return "(none)";
            var sb = new StringBuilder(256);
            Native.GetWindowTextW(h, sb, sb.Capacity);
            string t = sb.ToString();
            if (t.Length > 40) t = t.Substring(0, 40);
            return t.Length == 0 ? "(untitled)" : t;
        }
        catch { return "(?)"; }
    }

    // ================= 可自定义热键 =================

    static string VkName(int vk)
    {
        switch (vk)
        {
            case 4: return "鼠标中键";
            case 5: return "鼠标侧键1";
            case 6: return "鼠标侧键2";
            case 0x0D: return "Enter";
            case 0x2D: return "Insert";
            case 0x2E: return "Delete";
            case (int)Keys.PageUp: return "Page Up";
            case (int)Keys.PageDown: return "Page Down";
            case 0x30: return "0"; case 0x31: return "1"; case 0x32: return "2";
            case 0x33: return "3"; case 0x34: return "4"; case 0x35: return "5";
            case 0x36: return "6"; case 0x37: return "7"; case 0x38: return "8";
            case 0x39: return "9";
            case 0xC0: return "`";
            case 0xBD: return "-";
            case 0xBB: return "=";
            case 0xDB: return "[";
            case 0xDD: return "]";
            case 0xDC: return "\\";
            case 0xBA: return ";";
            case 0xDE: return "'";
            case 0xBC: return ",";
            case 0xBE: return ".";
            case 0xBF: return "/";
        }
        try { return ((Keys)vk).ToString(); }
        catch { return "?"; }
    }

    string KeyName(int id)
    {
        int i = id - 1;
        if (i < 0 || i >= HKFunc.Length) return "?";
        var sb = new StringBuilder();
        if ((hkMod[i] & 0x0002) != 0) sb.Append("Ctrl+");
        if ((hkMod[i] & 0x0001) != 0) sb.Append("Alt+");
        if ((hkMod[i] & 0x0004) != 0) sb.Append("Shift+");
        sb.Append(VkName(hkVk[i]));
        return sb.ToString();
    }

    static bool IsHotkeyDown(int vk, int mod)
    {
        if (vk <= 0 || !Native.Down(vk)) return false;
        bool ctrl = Native.Down(0x11);
        bool alt = Native.Down(0x12);
        bool shift = Native.Down(0x10);
        if (((mod & 0x0002) != 0) != ctrl) return false;
        if (((mod & 0x0001) != 0) != alt) return false;
        if (((mod & 0x0004) != 0) != shift) return false;
        return true;
    }

    // ================= 关闭热键（F5/F6… 交还给系统） =================
    const int HK_OFFSET_DOWN = HK_COUNT - 1, HK_OFFSET_UP = HK_COUNT;
    const int HK_TOGGLE_ID = HK_COUNT + 1;
    // 校准键不注册为全局热键，避免浏览器、表格等程序失去翻页功能。
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (activeNavKey == "cross" && !capturingKey && pCrossPanel != null && pCrossPanel.Visible
            && (keyData == (Keys.Control | Keys.Z) || keyData == (Keys.Control | Keys.Y)))
        {
            if ((msg.LParam.ToInt64() & (1L << 30)) == 0) ReplayCrossEdit(keyData == (Keys.Control | Keys.Y));
            return true;
        }
        if (timerAutoSync && activeNavKey == "timer" && !hotkeysOff && !capturingKey
            && cmbTimerAutoSrv != null && !cmbTimerAutoSrv.DroppedDown)
        {
            int mods = ((keyData & Keys.Alt) != 0 ? 1 : 0) | ((keyData & Keys.Control) != 0 ? 2 : 0)
                | ((keyData & Keys.Shift) != 0 ? 4 : 0);
            for (int id = HK_OFFSET_DOWN; id <= HK_OFFSET_UP; id++)
            {
                if (DuplicateBinding(id)) continue;
                if ((int)(keyData & Keys.KeyCode) != hkVk[id - 1] || mods != hkMod[id - 1]) continue;
                if ((msg.LParam.ToInt64() & (1L << 30)) == 0) HandleHotkey(id);
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    const int HK_TOGGLE_VK = 0x79;   // F10
    const int HK_TOGGLE_MOD = 0x0002; // Ctrl

    static bool IsReservedHotkey(int vk, int mod)
    {
        return vk == HK_TOGGLE_VK && (mod & 15) == HK_TOGGLE_MOD;
    }

    string ToggleKeyName() { return "Ctrl+F10"; }

    string ActionKey(int id)
    {
        return hotkeysOff || DuplicateBinding(id) ? "" : " (" + KeyName(id) + ")";
    }

    bool hotkeysGameOnly;

    bool IsFilterBinding(int vk, int mod)
    {
        return vk > 0 && Array.IndexOf(filterKeys, vk * 16 + mod) >= 0;
    }

    string BindingConflict(int id, int vk, int mod)
    {
        if (IsReservedHotkey(vk, mod)) return "Ctrl+F10 已用于热键总开关";
        for (int i = 0; i < HK_COUNT; i++)
            if (i + 1 != id && hkVk[i] == vk && hkMod[i] == mod) return "与「" + HKFunc[i] + "」重复";
        if (id > 0 && IsFilterBinding(vk, mod)) return "与画面滤镜快捷键重复";
        string macro = TriggerConflict(vk, mod, keyMacros, -1, new int[0], new int[0]);
        if (macro.Length == 0) macro = CardConflict(vk, mod, null);
        return macro.Length == 0 ? "" : "与" + macro + "重复";
    }

    // 旧配置可能存在重复键；只允许序号最小的绑定处理，避免注册和轮询同时触发。
    bool DuplicateBinding(int id)
    {
        if (id < 1 || id > HK_COUNT) return false;
        for (int i = 0; i < id - 1; i++)
            if (hkVk[i] == hkVk[id-1] && hkMod[i] == hkMod[id-1]) return true;
        return false;
    }

    bool HotkeysOk()
    {
        if (!hkRegistered[HK_TOGGLE_ID]) return false;
        foreach (var card in cardStore.Shortcuts) if (CardKeyConflict(card).Length > 0) return false;
        for (int i = 1; i <= HK_COUNT; i++)
            if (DuplicateBinding(i) || (!hotkeysGameOnly && i < HK_OFFSET_DOWN && !hkRegistered[i])) return false;
        return true;
    }

    void ReleaseHotkeys()
    {
        ReleaseFilterKeys();
        ReleaseCardKeys();
        for (int id = 1; id <= HK_COUNT; id++)
        {
            try { if (hkRegistered[id]) Native.UnregisterHotKey(Handle, id); } catch { }
            hkRegistered[id] = false;
        }
        Native.Log("hotkeys released (off)");
    }

    void ToggleHotkeys()
    {
        hotkeysOff = !hotkeysOff;
        if (hotkeysOff)
        {
            ReleaseAllActiveMacros("hotkeys-off");
            ReleaseHotkeys();
        }
        else ApplyHotkeys();
        if (activeNavKey == "macros") RefreshMacroListUi();
        UpdateHotkeyToggleButton();
        UpdateHotkeyLabels();
        SaveSettings();
        RefreshUi(true);
        try { if (toast != null) toast.ShowText(hotkeysOff ? (hkRegistered[HK_TOGGLE_ID] ? "热键已暂停，按 " + ToggleKeyName() + " 恢复" : "热键已暂停，请点击工具栏恢复") : HotkeysOk() ? "热键已恢复" : "部分热键异常，请检查热键设置"); } catch { }
    }

    void UpdateHotkeyToggleButton()
    {
        SyncSettingsPageUi();
        if (btnHotkeyOff == null) return;
        btnHotkeyOff.Text = (hotkeysOff ? "恢复热键" : "暂停热键") + (hkRegistered[HK_TOGGLE_ID] ? " (" + ToggleKeyName() + ")" : "（手动）");
        if (IsDark)
        {
            btnHotkeyOff.FlatStyle = FlatStyle.Flat;
            btnHotkeyOff.BackColor = hotkeysOff ? Color.FromArgb(56, 40, 20) : Color.FromArgb(33, 38, 45);
            btnHotkeyOff.ForeColor = hotkeysOff ? Color.FromArgb(227, 179, 65) : Color.FromArgb(121, 192, 255);
            btnHotkeyOff.FlatAppearance.BorderColor = hotkeysOff ? Color.FromArgb(165, 112, 36) : Color.FromArgb(54, 59, 66);
            btnHotkeyOff.FlatAppearance.MouseOverBackColor = hotkeysOff ? Color.FromArgb(72, 50, 24) : Color.FromArgb(44, 52, 63);
        }
        else
        {
            btnHotkeyOff.FlatStyle = FlatStyle.Flat;
            btnHotkeyOff.BackColor = Color.FromArgb(248, 250, 252);
            btnHotkeyOff.ForeColor = hotkeysOff ? Color.FromArgb(180, 83, 9) : Color.FromArgb(24, 64, 128);
            btnHotkeyOff.FlatAppearance.BorderColor = hotkeysOff
                ? Color.FromArgb(232, 190, 120) : Color.FromArgb(203, 213, 225);
            btnHotkeyOff.FlatAppearance.MouseOverBackColor = Color.FromArgb(238, 242, 248);
        }
    }

    static uint HotkeyRegistrationMods(int mods) { return (uint)mods | 0x4000u; } // MOD_NOREPEAT

    int RegisterToggleHotkey()
    {
        try { if (hkRegistered[HK_TOGGLE_ID]) Native.UnregisterHotKey(Handle, HK_TOGGLE_ID); } catch { }
        hkRegistered[HK_TOGGLE_ID] = false;
        if (!IsHandleCreated || isClosing) return 0;
        try
        {
            hkRegistered[HK_TOGGLE_ID] = Native.RegisterHotKey(Handle, HK_TOGGLE_ID, HotkeyRegistrationMods(HK_TOGGLE_MOD), (uint)HK_TOGGLE_VK);
        }
        catch { hkRegistered[HK_TOGGLE_ID] = false; }
        return hkRegistered[HK_TOGGLE_ID] ? 0 : 1;
    }

    int RegisterMissingHotkeys()
    {
        int fail = 0;
        if (!hotkeysOff && !hotkeysGameOnly)
        for (int id = 1; id < HK_OFFSET_DOWN; id++)
        {
            if (hkRegistered[id] || DuplicateBinding(id)) continue;
            try { hkRegistered[id] = Native.RegisterHotKey(Handle, id, HotkeyRegistrationMods(hkMod[id - 1]), (uint)hkVk[id - 1]); }
            catch { hkRegistered[id] = false; }
            if (!hkRegistered[id]) fail++;
        }
        if (!hkRegistered[HK_TOGGLE_ID]) fail += RegisterToggleHotkey();
        return fail;
    }

    int ApplyHotkeys()
    {
        int fail = 0;
        for (int id = 1; id <= HK_COUNT; id++)
        {
            try { if (hkRegistered[id]) { Native.UnregisterHotKey(Handle, id); } } catch { }
            hkRegistered[id] = false;
        }
        if (!IsHandleCreated || isClosing) return 0;
        fail = RegisterMissingHotkeys();
        var logItems = new string[HK_OFFSET_DOWN - 1];
        for (int id = 1; id < HK_OFFSET_DOWN; id++) logItems[id - 1] = KeyName(id) + "=" + hkRegistered[id];
        Native.Log("hotkeys: " + string.Join(" ", logItems));
        return fail;
    }

    internal void SyncHotkeysAfterEdit()
    {
        RenderBulletins();
        RefreshMacroListUi();
        if (hotkeysOff)
        {
            ReleaseHotkeys();
            RegisterToggleHotkey();
        }
        else
        {
            ApplyHotkeys();
        }
    }

    List<CrosshairPreset> CrossSwitchGroup()
    {
        var group = crossPresets.FindAll(delegate(CrosshairPreset p) { return p.Starred; });
        return group.Count == 0 ? crossPresets : group;
    }

    string CrossSwitchSummary()
    {
        var group = CrossSwitchGroup();
        var current = crossPresets[activeCrossPresetIdx];
        return (current.Starred ? "★ " : "准星：") + current.Name + "（" + (group.IndexOf(current) + 1) + "/" + group.Count + "）";
    }

    bool SelectNextCrossPreset(bool quick = false)
    {
        var group = quick ? CrossSwitchGroup() : crossPresets;
        int current = group.IndexOf(crossPresets[activeCrossPresetIdx]);
        for (int i = 1; i <= group.Count; i++)
        {
            int idx = crossPresets.IndexOf(group[(current + i) % group.Count]);
            if (!quick && idx == activeCrossPresetIdx) continue;
            if (ApplyCrossPreset(idx, true)) return true;
        }
        return false;
    }

    void UpdateCrossHint()
    {
        if (lblCrossHint == null || overlay == null) return;
        if (hotkeysOff) { lblCrossHint.Text = "热键已暂停，可使用页面按钮调整准星。"; return; }
        bool starred = crossPresets != null && crossPresets.Exists(delegate(CrosshairPreset p) { return p.Starred; });
        lblCrossHint.Text = KeyName(1) + (starred ? " 切换星标 · " : " 切换方案 · ") + (overlay.CustomImage == null ? KeyName(3) + " 换色 · " : "") + KeyName(4) + " 开关准星\r\n"
            + "游戏中看不到准星？请尝试无边框窗口模式。";
    }

    void UpdateHotkeyLabels()
    {
        if (filterKeyHint!=null) RefreshFilterKeyHint();
        try
        {
            if (btnAuto != null) UpdateStartButton();
            if (btnCross != null) btnCross.Text = (overlay.Visible ? "关闭准星" : "开启准星") + ActionKey(4);
            UpdateTimerButtonsStyle();
            UpdateTimerHint();
            if (lblTapGuide != null)
            {
                string hk = KeyName(2);
                string[] tapGuideLines = new string[] {
                    "1. 在 GMod 中连接目标服务器，保留“服务器人数已满”提示框。",
                    "2. 保持游戏在前台，按 " + hk + " 开始连按回车。切出游戏时会暂停发送按键。",
                    "3. 再按 " + hk + " 停止。启用自动停止后，识别到加载画面也会停止。"
                };
                lblTapGuide.Text = ActionKey(2).Length == 0 ? "保留游戏的满员提示，点击上方开始按钮后切回游戏。\r\n切出游戏会暂停发送回车。请在工具箱中点击停止。" : string.Join(Environment.NewLine, tapGuideLines);
            }
            UpdateCrossHint();
            UpdateJoinHint();
            SyncSettingsPageUi();
        }
        catch { }
    }

    void SuspendCaptureBindings()
    {
        ReleaseAllActiveMacros("capture");
        ReleaseHotkeys();
        if (hkRegistered[HK_TOGGLE_ID] && Native.UnregisterHotKey(Handle, HK_TOGGLE_ID))
            hkRegistered[HK_TOGGLE_ID] = false;
    }

    void RestoreCaptureBindings()
    {
        for (int hi = 0; hi < HK_COUNT; hi++) prevHkDown[hi] = true;
        capturingKey = false;
        if (!isClosing && !IsDisposed) SyncHotkeysAfterEdit();
    }

    bool CaptureKey(out int vk, out int mod, Form owner = null, string target = null, bool card = false, bool paste = false)
    {
        int cvk = 0, cmod = 0;
        bool got = false;
        capturingKey = true;
        try
        {
        SuspendCaptureBindings();
        using (var f = new Form())
        {
            f.Text = target == null ? "录制按键" : "录制按键 · " + target;
            f.AutoScaleMode = AutoScaleMode.None;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterParent;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ShowInTaskbar = false;
            f.KeyPreview = true;
            f.ClientSize = card ? new Size(488, 196) : new Size(420, 150);
            f.BackColor = Color.White;

            var lb = new Label();
            lb.Text = card ? "按键盘单键，或在窗口内按鼠标中键、侧键 1 / 2。\r\n可搭配 Ctrl、Alt 或 Shift。更多侧键请用驱动映射。\r\n游戏前台会占用绑定的键盘键，建议选不常用的键。\r\n"
                + (paste ? "先打开聊天框，松键粘贴，手动发送。" : "仅复制到剪贴板。") + "Esc 取消。"
                : "按下新按键，可搭配 Ctrl、Alt 或 Shift\r\nEsc 取消 · Ctrl+F10 保留给热键总开关";
            lb.Font = TrackFont("Microsoft YaHei UI", 10.5f, FontStyle.Regular);
            lb.TextAlign = ContentAlignment.MiddleCenter;
            lb.SetBounds(16, 10, f.ClientSize.Width - 32, card ? 122 : 78);
            f.Controls.Add(lb);

            var lbNow = new Label();
            lbNow.Text = "（等待按键…）";
            lbNow.Font = TrackFont("Microsoft YaHei UI", 12f, FontStyle.Bold);
            lbNow.ForeColor = Color.FromArgb(20, 80, 150);
            lbNow.TextAlign = ContentAlignment.MiddleCenter;
            lbNow.SetBounds(16, card ? 138 : 90, f.ClientSize.Width - 32, 34);
            f.Controls.Add(lbNow);

            Action<int, Keys> accept = delegate(int k, Keys modifiers)
            {
                if (k == 0 || k == (int)Keys.ProcessKey || Native.Down(0x5B) || Native.Down(0x5C)) return;
                if (k == 0x10 || k == 0x11 || k == 0x12 || k == 0x5B || k == 0x5C || k == 0xA0 || k == 0xA1 || k == 0xA2 || k == 0xA3 || k == 0xA4 || k == 0xA5)
                    return;
                if (k == 0x1B)
                {
                    f.DialogResult = DialogResult.Cancel;
                    f.Close();
                    return;
                }
                int m = 0;
                if ((modifiers & Keys.Control) != 0) m |= 0x0002;
                if ((modifiers & Keys.Alt) != 0) m |= 0x0001;
                if ((modifiers & Keys.Shift) != 0) m |= 0x0004;
                if (card && (!CustomStore.AllowedShortcut(k * 16 + m) || IsReservedHotkey(k, m)
                    || (paste && (k == 0x0D || (k == 0x56 && m == 2)))))
                {
                    lbNow.Text = "此键不可用，请换一个键";
                    return;
                }
                cvk = k;
                cmod = m;
                got = true;
                var sb = new StringBuilder();
                if ((m & 0x0002) != 0) sb.Append("Ctrl+");
                if ((m & 0x0001) != 0) sb.Append("Alt+");
                if ((m & 0x0004) != 0) sb.Append("Shift+");
                sb.Append(VkName(k));
                lbNow.Text = sb.ToString();
                f.DialogResult = DialogResult.OK;
                f.Close();
            };

            f.KeyDown += delegate(object sender, KeyEventArgs e) {
                e.SuppressKeyPress = true;
                accept((int)e.KeyCode, e.Modifiers);
            };
            if (card)
            {
                MouseEventHandler mouse = delegate(object sender, MouseEventArgs e) {
                    int button = e.Button == MouseButtons.Middle ? 4 : e.Button == MouseButtons.XButton1 ? 5 : e.Button == MouseButtons.XButton2 ? 6 : 0;
                    if (button != 0) accept(button, Control.ModifierKeys);
                };
                f.MouseUp += mouse;
                lb.MouseUp += mouse;
                lbNow.MouseUp += mouse;
            }

            ThemeDialog(f);
            f.ShowDialog(owner ?? this);
        }
        }
        finally
        {
            RestoreCaptureBindings();
        }
        vk = cvk;
        mod = cmod;

        return got;
    }

    void ShowHotkeyDialog(int focusId = 0)
    {
        using (var f = new Form())
        {
            f.Text = "热键设置 · RX 工具箱";
            f.StartPosition = FormStartPosition.CenterParent;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ShowInTaskbar = false;
            f.BackColor = Color.White;
            f.AutoScaleMode = AutoScaleMode.None;
            f.ClientSize = new Size(756, 464);

            var lbTitle = new Label();
            lbTitle.Text = "双击功能修改按键，修改后自动保存。";
            lbTitle.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            lbTitle.ForeColor = Color.FromArgb(60, 70, 85);
            lbTitle.SetBounds(16, 12, 724, 22);
            f.Controls.Add(lbTitle);

            var lv = new BufferedListView();
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.MultiSelect = false;
            lv.HideSelection = false;
            lv.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lv.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            lv.Columns.Add("分类", 72);
            lv.Columns.Add("功能", 148);
            lv.Columns.Add("当前按键", 116);
            lv.Columns.Add("状态", 118);
            lv.Columns.Add("说明", 246);
            lv.ShowItemToolTips = true;
            lv.SetBounds(16, 42, 724, 306);
            f.Controls.Add(lv);

            var lbHint = new Label();
            lbHint.UseMnemonic = false;
            lbHint.AutoEllipsis = true;
            lbHint.SetBounds(16, 350, 724, 56);
            lbHint.Font = lv.Font;
            f.Controls.Add(lbHint);
            Func<string> state = delegate { return hotkeysOff.ToString() + hotkeysGameOnly.ToString() + string.Join(",", hkRegistered); };
            string displayed = null;
            string defaultHint = "";
            Action refill = delegate
            {
                displayed = state();
                int selected = lv.SelectedIndices.Count == 0 ? focusId - 1 : lv.SelectedIndices[0];
                lbTitle.Text = (hotkeysOff ? "热键已暂停" : "热键已启用") + "    ·    暂停 / 恢复：" + ToggleKeyName()
                    + (hkRegistered[HK_TOGGLE_ID] ? "（已注册）" : "（未注册，请用设置页按钮）") + "    ·    双击修改，自动保存";
                defaultHint = (hotkeysGameOnly ? "普通热键仅在游戏前台轮询，不占用系统组合键。暂停 / 恢复仍为全局热键。" :
                    "注册失败时仅在游戏或工具箱前台轮询，可能与其他软件同时响应。释放占用后可重新检查。")
                    + "\r\n校准键仅在自动模式下使用，适用于倒计时页面或游戏前台。";
                lv.BeginUpdate();
                lv.Items.Clear();
                for (int id = 1; id <= HK_COUNT; id++)
                {
                    var it = new ListViewItem(id == 2 ? "进服" : id == 5 ? "系统" : id <= 4 ? "准星" :
                        id >= HK_OFFSET_DOWN ? "校准" : id == 9 ? "工具" : "倒计时");
                    it.SubItems.Add(HKFunc[id - 1]);
                    it.SubItems.Add(KeyName(id));
                    string conflict = BindingConflict(id, hkVk[id - 1], hkMod[id - 1]);
                    bool duplicate = DuplicateBinding(id);
                    it.SubItems.Add(duplicate ? "重复 · 已停用" : hotkeysOff ? "已暂停" : id >= HK_OFFSET_DOWN ? "仅自动模式" :
                        hotkeysGameOnly ? "游戏前台 · 轮询" : hkRegistered[id] ? "全局已注册" : "注册失败 · 轮询");
                    it.ToolTipText = KeyName(id) + " · " + (conflict.Length > 0 ? conflict : HKTip[id - 1]);
                    it.SubItems.Add(HKTip[id - 1]);
                    it.ForeColor = (duplicate || conflict.Length > 0 || (id < HK_OFFSET_DOWN && !hotkeysOff && !hotkeysGameOnly && !hkRegistered[id]))
                        ? (IsDark ? Color.FromArgb(227, 179, 65) : Color.FromArgb(180, 80, 20))
                        : (IsDark ? Color.FromArgb(230, 237, 243) : Color.FromArgb(30, 41, 59));
                    it.Tag = id;
                    lv.Items.Add(it);
                }
                foreach (var card in cardStore.Shortcuts)
                {
                    string conflict = CardKeyConflict(card);
                    string info = conflict.Length > 0 ? conflict + "优先" : card.Paste ? "直接粘贴，手动发送" : "只复制到剪贴板，按 Ctrl+V 粘贴";
                    var row = new ListViewItem("卡片");
                    row.Tag = card;
                    row.SubItems.Add(card.Title);
                    row.SubItems.Add(CardKeyName(card.Shortcut));
                    row.SubItems.Add(conflict.Length > 0 ? "冲突 · 已停用" : hotkeysOff ? "已暂停" : "仅游戏前台");
                    row.SubItems.Add(info);
                    row.ToolTipText = card.Title + " · " + info;
                    if (conflict.Length > 0)
                    {
                        row.ForeColor = ThemePalette.Warning;
                        if (selected < 0) selected = lv.Items.Count;
                    }
                    lv.Items.Add(row);
                }
                selected = Math.Max(0, Math.Min(selected, lv.Items.Count - 1));
                lv.EndUpdate();
                lv.Items[selected].Selected = true;
                lv.Items[selected].Focused = true;
                if (lv.IsHandleCreated) lv.Items[selected].EnsureVisible();
            };
            var watcher = new System.Windows.Forms.Timer { Interval = 500 };
            watcher.Tick += delegate { if (f.Enabled && !capturingKey && displayed != state()) refill(); };
            f.Disposed += delegate { watcher.Dispose(); };
            f.Shown += delegate { refill(); watcher.Start(); };

            Action<int, int, int> save = delegate(int target, int vk, int mod)
            {
                int[] oldVk = (int[])hkVk.Clone(), oldMod = (int[])hkMod.Clone();
                bool saved = false;
                string error = "保存失败，已恢复原按键。";
                try
                {
                    // 全部重置按最终组合检查，避免旧键位互换时误报。
                    if (target == 0)
                    {
                        Array.Copy(HKDefVk, hkVk, HK_COUNT);
                        Array.Copy(HKDefMod, hkMod, HK_COUNT);
                    }
                    else
                    {
                        hkVk[target - 1] = vk;
                        hkMod[target - 1] = mod;
                    }
                    for (int id = 1; id <= HK_COUNT; id++)
                    {
                        if (target != 0 && target != id) continue;
                        string reason = BindingConflict(id, hkVk[id - 1], hkMod[id - 1]);
                        if (reason.Length == 0) continue;
                        error = HKFunc[id - 1] + "：" + reason + "。未更改按键。";
                        return;
                    }
                    saved = TrySaveSettings();
                }
                finally
                {
                    if (!saved)
                    {
                        Array.Copy(oldVk, hkVk, HK_COUNT);
                        Array.Copy(oldMod, hkMod, HK_COUNT);
                    }
                    else SyncHotkeysAfterEdit();
                    UpdateHotkeyLabels();
                    refill();
                    if (!saved) MessageBox.Show(f, error, "热键设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    else toast.ShowText(target == 0 ? "已恢复全部默认热键" : HKFunc[target - 1] + "：" + KeyName(target));
                }
            };

            Action modify = delegate
            {
                if (lv.SelectedItems.Count == 0)
                {
                    toast.ShowText("请先选中需要修改的行");
                    return;
                }
                var card = lv.SelectedItems[0].Tag as CustomEntry;
                if (card != null)
                {
                    if (ChangeCardKey(card, false, f) && RefreshCardView != null) RefreshCardView();
                    refill();
                    return;
                }
                int id = Convert.ToInt32(lv.SelectedItems[0].Tag);
                int nvk, nmod;
                if (CaptureKey(out nvk, out nmod, f, HKFunc[id - 1])) save(id, nvk, nmod);
                else refill();
            };

            var bMod = new Button();
            bMod.Text = "修改按键…";
            bMod.SetBounds(16, 414, 112, 34);
            bMod.Click += delegate { modify(); };
            f.Controls.Add(bMod);

            var one = new Button { Text = "恢复本项默认" };
            one.SetBounds(138, 414, 116, 34);
            one.Click += delegate
            {
                if (lv.SelectedIndices.Count == 0) return;
                int i = lv.SelectedIndices[0];
                var card = lv.Items[i].Tag as CustomEntry;
                if (card != null)
                {
                    if (!ChangeCardKey(card, true, f)) return;
                    if (RefreshCardView != null) RefreshCardView();
                    refill();
                    lv.SelectedItems.Clear();
                    lv.Focus();
                    return;
                }
                save(i + 1, HKDefVk[i], HKDefMod[i]);
            };
            f.Controls.Add(one);
            lv.SelectedIndexChanged += delegate {
                one.Enabled = bMod.Enabled = lv.SelectedIndices.Count > 0;
                var card = one.Enabled ? lv.SelectedItems[0].Tag as CustomEntry : null;
                one.Text = card != null ? "移除快捷键" : "恢复本项默认";
                lbHint.Text = defaultHint;
                if (card != null)
                {
                    string conflict = CardKeyConflict(card);
                    lbHint.Text = (conflict.Length > 0 ? "快捷键冲突：" + conflict + "，请修改或移除卡片快捷键。" : card.Paste ? "先打开 GMod 聊天框，松开快捷键后自动粘贴，按回车发送。" : "仅在 GMod 前台复制，按 Ctrl+V 粘贴。")
                        + "\r\n移除快捷键会保留卡片。要重新绑定，请右键点击「自定义复制」中的卡片。";
                }
            };
            var check = new Button { Text = "重新检查" };
            check.SetBounds(264, 414, 100, 34);
            check.Click += delegate { SyncHotkeysAfterEdit(); UpdateHotkeyLabels(); refill(); toast.ShowText("已更新热键状态"); };
            f.Controls.Add(check);
            var bDef = new Button();
            bDef.Text = "重置工具箱热键…";
            bDef.SetBounds(490, 414, 130, 34);
            bDef.Click += delegate
            {
                string defMsg = "将 " + HK_COUNT + " 个工具箱热键恢复为默认设置？卡片快捷键和自定义按键规则会保留。";
                if (MessageBox.Show(f, defMsg,
                        "RX 工具箱", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                    return;
                save(0, 0, 0);
            };
            f.Controls.Add(bDef);

            var bClose = new Button();
            bClose.Text = "关闭";
            bClose.SetBounds(640, 414, 100, 34);
            bClose.DialogResult = DialogResult.OK;
            f.Controls.Add(bClose);
            f.AcceptButton = bMod;
            f.CancelButton = bClose;

            lv.DoubleClick += delegate { modify(); };
            ThemeDialog(f);
            Native.Log("hotkey dialog shown");
            f.ShowDialog(this);
        }
        UpdateHotkeyLabels();
    }
}
