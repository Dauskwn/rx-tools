using System;
using System.Drawing;
using System.Windows.Forms;

// WinForms 默认在深色背景上用黑色绘制禁用文字。
internal sealed class ToolActionButton : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Enabled) { base.OnPaint(e); return; }
        e.Graphics.Clear(ThemePalette.SurfaceAlt);
        using (var border = new Pen(ThemePalette.Border))
            e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ThemePalette.TextMuted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}

public partial class MainForm
{
    void CreateToolUtilityButtons()
    {
        btnFeedback = new Button { Text="意见反馈", FlatStyle=FlatStyle.Flat };
        btnFeedback.Click += delegate { ShowFeedback(); };
        headerBar.Controls.Add(btnFeedback);
        btnHotkeyOff = new Button { FlatStyle = FlatStyle.Flat };
        btnHotkeyOff.Click += delegate { ToggleHotkeys(); };
        btnToolMenu = new Button { Text = "更多 ▾", FlatStyle = FlatStyle.Flat };
        var tip = new ToolTip(uiComponents);
        tip.SetToolTip(btnHotkeyOff, "暂停后，游戏将接收原来的快捷键。正在运行的进服任务需单独停止。");
        var menu = new ContextMenuStrip(uiComponents);
        menu.Items.Add("热键设置…", null, delegate { ShowHotkeyDialog(); });
        menu.Items.Add("运行诊断…", null, delegate { ShowDiagnostics(); });
        menu.Items.Add("意见反馈…", null, delegate { ShowFeedback(); });
        menu.Items.Add("查看运行日志", null, delegate { OpenLocalLog(); });
        menu.Items.Add("打开数据目录", null, delegate { OpenDataFolder(); });
        btnToolMenu.Click += delegate { menu.Show(btnToolMenu, new Point(btnToolMenu.Width, btnToolMenu.Height), ToolStripDropDownDirection.BelowLeft); };
        headerBar.Controls.Add(btnHotkeyOff);
        headerBar.Controls.Add(btnToolMenu);
    }

    int LayoutToolActions(int right)
    {
        if (btnToolMenu == null) return right;
        bool show = activeNavKey == "join" || activeNavKey == "timer" || activeNavKey == "cross" || activeNavKey == "macros";
        btnHotkeyOff.Visible = btnToolMenu.Visible = show;
        btnFeedback.Visible = !show && right>=295 && activeNavKey!="fav" && activeNavKey!="custom" &&
            !(activeNavKey??"").StartsWith("data:",StringComparison.Ordinal);
        if (btnFeedback.Visible) { btnFeedback.SetBounds(right-92,9,92,32); return right-100; }
        if (!show) return right;
        btnToolMenu.SetBounds(right - 72, 9, 72, 32);
        btnHotkeyOff.SetBounds(right - 246, 9, 166, 32);
        return right - 254;
    }

    static void StyleMainAction(Button button, bool stop)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.ForeColor = button.Enabled ? Color.White : ThemePalette.TextMuted;
        button.BackColor = !button.Enabled ? ThemePalette.SurfaceAlt : stop ? Color.FromArgb(185, 28, 28) : Color.FromArgb(37, 99, 235);
        button.FlatAppearance.BorderColor = button.Enabled ? button.BackColor : ThemePalette.Border;
        button.FlatAppearance.MouseOverBackColor = stop ? Color.FromArgb(153, 27, 27) : Color.FromArgb(29, 78, 216);
        button.FlatAppearance.MouseDownBackColor = stop ? Color.FromArgb(127, 29, 29) : Color.FromArgb(30, 64, 175);
    }

    void ShowThemeMenu()
    {
        var menu = new ContextMenuStrip();
        string[] labels = { "跟随系统", "夜间深色", "护眼浅色" };
        foreach (int mode in new int[] { 0, 2, 1 })
        {
            var item = new ToolStripMenuItem(labels[mode]) { Checked = themeMode == mode };
            item.Click += delegate { themeMode = mode; ApplyTheme(); SyncSettingsPageUi(); SaveSettings(); };
            menu.Items.Add(item);
        }
        menu.Closed += delegate { SafeBeginInvoke(delegate { menu.Dispose(); }); };
        menu.Show(statusPillBar, new Point(statusPillBar.Width - 8, 0), ToolStripDropDownDirection.AboveLeft);
    }

    void SetNavActivity(string key, bool active)
    {
        var item = navRail.FindItem(key);
        if (item == null || item.HasDot == active) return;
        item.HasDot = active;
        navRail.Invalidate();
    }

    void UpdateStatusPills()
    {
        if (statusPillBar == null) return;
        var cross = statusPillBar.Find("cross");
        cross.Text = overlay.Visible ? "准星：已开启" : "准星：已关闭";
        cross.DotColor = overlay.Visible ? ThemePalette.Success : ThemePalette.TextMuted;
        var join = statusPillBar.Find("join");
        bool waiting = joinSession.OcrHoldSend || (joinSession.Watching && (joinSession.CooldownUntilTicks > 0 || joinSession.Waiting != JoinSession.WaitReason.Slots));
        join.Text = "进服：" + joinSession.Summary();
        join.DotColor = !joinSession.Active ? ThemePalette.TextMuted : waiting ? ThemePalette.Warning : ThemePalette.Success;
        var timer = statusPillBar.Find("timer");
        timer.Text = "倒计时：" + TimerSummary();
        bool live = timerAutoSync ? HasLiveTime() : countdown.Running && !countdown.Paused;
        timer.DotColor = live ? (timerAutoSync && GetTimerAutoRoundState().IsCachedFallback ? ThemePalette.Warning : ThemePalette.Success)
            : timerAutoSync || countdown.Paused ? ThemePalette.Warning : ThemePalette.TextMuted;
        var hk = statusPillBar.Find("hk");
        bool ok = HotkeysOk();
        hk.Text = hotkeysOff ? "热键：已暂停" : !ok ? "热键：需检查" : hotkeysGameOnly ? "热键：仅游戏" : "热键：正常";
        hk.DotColor = hotkeysOff ? ThemePalette.Warning : ok ? ThemePalette.Success : ThemePalette.Danger;
        var theme = statusPillBar.Find("theme");
        theme.Text = themeMode == 0 ? (IsDark ? "跟随系统（深色）" : "跟随系统（浅色）") : themeMode == 1 ? "夜间深色" : "护眼浅色";
        theme.DotColor = ThemePalette.Accent;
        SetNavActivity("cross", overlay.Visible);
        SetNavActivity("timer", live);
        SetNavActivity("join", joinSession.Active);
        SetNavActivity("macros", CountActiveMacros() > 0);
        btnCross.Text = (overlay.Visible ? "关闭准星" : "开启准星") + ActionKey(4);
        statusPillBar.Invalidate();
    }

    void BuildStatusBar()
    {
        statusPillBar = new StatusPillBar();
        statusPillBar.Dock = DockStyle.Bottom;
        statusPillBar.Pills.Add(new StatusPillBar.Pill
        {
            Key = "cross", Text = "准星：关闭", DotColor = ThemePalette.TextMuted,
            Tooltip = "打开「屏幕准星」",
            OnClick = delegate { SwitchNavPage("cross"); }
        });
        statusPillBar.Pills.Add(new StatusPillBar.Pill
        {
            Key = "join", Text = "进服：未启动", DotColor = ThemePalette.TextMuted,
            Tooltip = "单击跳转到「挤服助手」",
            OnClick = delegate { SwitchNavPage("join"); }
        });
        statusPillBar.Pills.Add(new StatusPillBar.Pill
        {
            Key = "timer", Text = "倒计时：未启动", DotColor = ThemePalette.TextMuted,
            Tooltip = "单击跳转到「倒计时」",
            OnClick = delegate { SwitchNavPage("timer"); }
        });
        statusPillBar.Pills.Add(new StatusPillBar.Pill
        {
            Key = "hk", Text = "热键：正常", DotColor = ThemePalette.Success,
            Tooltip = "单击打开「热键设置」查看或修改快捷键",
            OnClick = delegate { ShowHotkeyDialog(); }
        });
        statusPillBar.Pills.Add(new StatusPillBar.Pill
        {
            Key = "news", Text = "公告", DotColor = ThemePalette.TextMuted, RightAlign = true,
            Tooltip = "查看消息公告与兼容性提醒", OnClick = OpenBulletins
        });
        statusPillBar.Pills.Add(new StatusPillBar.Pill
        {
            Key = "theme", Text = "护眼浅色", DotColor = ThemePalette.Accent, RightAlign = true,
            Tooltip = "左键切换浅色 / 深色，右键选择主题或跟随系统",
            OnClick = delegate { themeMode = IsDark ? 2 : 1; ApplyTheme(); SyncSettingsPageUi(); SaveSettings(); },
            OnRightClick = ShowThemeMenu
        });
    }
}
