using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

public partial class MainForm
{
    // ===== 玩家版现代壳层（左侧可折叠导航栏 + 顶部信息栏 + 底部状态胶囊栏） =====
    NavRail navRail;
    Panel playerRightHost;
    Panel headerBar;
    Panel pageHost;
    StatusPillBar statusPillBar;

    Label lblHeaderTitle;
    Label lblHeaderSub;

    Panel joinNavPage, crossNavPage, timerNavPage, macroNavPage;

    Dictionary<string, Control> navPages = new Dictionary<string, Control>(StringComparer.Ordinal);
    string activeNavKey = "";
    bool navRailCollapsed = false;

    void BuildPlayerShell()
    {
        BuildStatusBar();

        // 左侧可折叠导航栏
        navRail = new NavRail();
        navRail.Dock = DockStyle.Left;
        navRail.SelectionChanged += delegate(string key) { SwitchNavPage(key); };
        navRail.CollapseToggled += delegate
        {
            navRailCollapsed = navRail.UserCollapsed;
            SaveSettings();
            LayoutHeaderBar();
            SyncSettingsPageUi();
        };

        // 右侧主工作区
        playerRightHost = new NavWorkspace(navRail);
        playerRightHost.Dock = DockStyle.Fill;
        playerRightHost.BackColor = ThemePalette.Canvas;

        // 顶部精简信息栏（当前页面标题 + 副标题）
        headerBar = new Panel();
        headerBar.Dock = DockStyle.Top;
        headerBar.Height = 50;
        headerBar.BackColor = ThemePalette.Surface;
        headerBar.Paint += delegate(object snd, PaintEventArgs pe)
        {
            using (var pen = new Pen(ThemePalette.BorderSubtle, 1f))
                pe.Graphics.DrawLine(pen, 0, headerBar.Height - 1, headerBar.Width, headerBar.Height - 1);
        };

        lblHeaderTitle = new Label();
        lblHeaderTitle.Font = TrackFont("Microsoft YaHei UI", 11.5f, FontStyle.Bold);
        lblHeaderTitle.ForeColor = ThemePalette.TextPrimary;
        lblHeaderTitle.BackColor = Color.Transparent;
        lblHeaderTitle.AutoEllipsis = true;
        lblHeaderTitle.UseMnemonic = false;
        lblHeaderTitle.SetBounds(16, 6, 420, 22);
        headerBar.Controls.Add(lblHeaderTitle);

        lblHeaderSub = new Label();
        lblHeaderSub.Font = TrackFont("Microsoft YaHei UI", 8.2f, FontStyle.Regular);
        lblHeaderSub.ForeColor = ThemePalette.TextMuted;
        lblHeaderSub.BackColor = Color.Transparent;
        lblHeaderSub.AutoEllipsis = true;
        lblHeaderSub.UseMnemonic = false;
        lblHeaderSub.SetBounds(16, 28, 420, 16);
        headerBar.Controls.Add(lblHeaderSub);

        headerBar.Resize += delegate { LayoutHeaderBar(); };

        pageHost = new Panel();
        pageHost.Dock = DockStyle.Fill;
        pageHost.BackColor = ThemePalette.Surface;

        playerRightHost.Controls.Add(pageHost);
        BuildBulletinBar(playerRightHost);
        playerRightHost.Controls.Add(headerBar);

        Controls.Add(playerRightHost);
        Controls.Add(navRail);
        Controls.Add(statusPillBar);

        // 注册玩家版页面
        BuildPlayerToolNavPages();

        customPage = BuildCustomPage();
        RegisterNavPage("custom", "自定义复制", "文本工具", NavIconKind.Bookmark, cardStore.Count, customPage);

        settingsPage = BuildSettingsPage();
        RegisterNavPage("settings", "设置", "BOTTOM", NavIconKind.Settings, 0, settingsPage);

        aboutPage = BuildAboutPage();
        RegisterNavPage("about", "关于与更新", "BOTTOM", NavIconKind.Info, 0, aboutPage);

        LayoutHeaderBar();
        SwitchNavPage("join");
    }

    void RegisterNavPage(string key, string title, string group, NavIconKind icon, int count, Control pageCtrl)
    {
        if (pageCtrl == null) return;
        pageCtrl.Dock = DockStyle.Fill;
        pageCtrl.Visible = false;
        navPages[key] = pageCtrl;
        if (pageHost != null && pageCtrl.Parent != pageHost)
            pageHost.Controls.Add(pageCtrl);

        NavItem existing = navRail.FindItem(key);
        if (existing == null)
        {
            navRail.Items.Add(new NavItem
            {
                Key = key,
                Text = title,
                Group = group,
                Icon = icon,
                BadgeCount = count
            });
        }
        else
        {
            existing.Text = title;
            existing.BadgeCount = count;
        }
        navRail.Invalidate();
    }

    void BuildPlayerToolNavPages()
    {
        joinNavPage = new Panel();
        joinNavPage.BackColor = ThemePalette.Surface;
        CreateJoinPanel(joinNavPage, 6);

        crossNavPage = new Panel();
        crossNavPage.BackColor = ThemePalette.Surface;
        CreateCrossPanel(crossNavPage, 6);

        timerNavPage = new Panel();
        timerNavPage.BackColor = ThemePalette.Surface;
        CreateTimerPanel(timerNavPage, 6);

        macroNavPage = new Panel();
        macroNavPage.BackColor = ThemePalette.Surface;
        CreateMacroPanel(macroNavPage, 6);

        CreateToolUtilityButtons();
        macroNavPage.Resize += delegate { LayoutMacroPanel(); };

        RegisterNavPage("join", "挤服助手", "实用工具", NavIconKind.Server, 0, joinNavPage);
        RegisterNavPage("cross", "屏幕准星", "实用工具", NavIconKind.Crosshair, 0, crossNavPage);
        RegisterNavPage("timer", "倒计时", "实用工具", NavIconKind.Timer, 0, timerNavPage);
        RegisterNavPage("macros", "自定义按键", "实用工具", NavIconKind.Keyboard, 0, macroNavPage);
        RegisterNavPage("addons", "美化管理", "实用工具", NavIconKind.Layers, 0, addonHost);
        RegisterNavPage("filter", "画面滤镜", "实用工具", NavIconKind.Theme, 0, CreateFilterPage());

        LoadFavs();
        FillSrvList();
        ApplyModeUi();
        UpdateHotkeyLabels();
    }

    void SwitchNavPage(string key)
    {
        if (string.IsNullOrEmpty(key) || !navPages.ContainsKey(key)) return;
        if (key == "addons" && !PrepareAddonPage()) { navRail.SelectKey(activeNavKey,false); return; }
        activeNavKey = key;
        if (navRail != null) navRail.SelectKey(key, false);

        foreach (var kv in navPages)
            kv.Value.Visible = (kv.Key == key);

        Control cur = navPages[key];
        cur.BringToFront();

        if (key == "join") { LayoutJoin(); }
        else if (key == "cross") { LayoutCrossPanel(); if (crossPreview != null) crossPreview.Invalidate(); }
        else if (key == "timer") { LayoutTimer(); }
        else if (key == "macros") { LayoutMacroPanel(); RefreshMacroListUi(); }
        else if (key == "settings") { SyncSettingsPageUi(); LayoutSettingsPage(); }

        UpdateHeaderBar();
    }

    void UpdateHeaderBar()
    {
        if (lblHeaderTitle == null || lblHeaderSub == null) return;
        NavItem it = (navRail != null) ? navRail.FindItem(activeNavKey) : null;
        string title = (it != null) ? it.Text : "RX 工具箱";
        lblHeaderTitle.Text = title;

        if (activeNavKey == "join")
            lblHeaderSub.Text = "已收藏 " + favList.Length + " 台服务器 · 点击列标题排序";
        else if (activeNavKey == "cross")
            lblHeaderSub.Text = CrossSummary();
        else if (activeNavKey == "filter")
            lblHeaderSub.Text = "Windows 调色 · 仅在 GMod 前台生效";
        else if (activeNavKey == "addons")
            lblHeaderSub.Text = "本地美化包";
        else if (activeNavKey == "timer")
            lblHeaderSub.Text = TimerSummary();
        else if (activeNavKey == "macros")
            lblHeaderSub.Text = MacroSummary();
        else if (activeNavKey == "custom")
            lblHeaderSub.Text = "共 " + cardStore.Count + " 张卡片 · 点击卡片即可复制";
        else if (activeNavKey == "settings")
            lblHeaderSub.Text = "外观、侧边栏、全局热键、更新与日志";
        else if (activeNavKey == "about")
            lblHeaderSub.Text = AppInfo.APP_VERSION + " · 构建 " + AppInfo.APP_BUILD_DATE + " · 单文件绿色版";

        LayoutHeaderBar();
    }

    void LayoutHeaderBar()
    {
        if (headerBar == null) return;
        int w = headerBar.ClientSize.Width;
        if (w < 200) return;

        int titleMax = Math.Max(160, LayoutToolActions(w - 14) - 24);
        if (lblHeaderTitle != null) lblHeaderTitle.Width = titleMax;
        if (lblHeaderSub != null) lblHeaderSub.Width = titleMax;
    }

    internal void UpdateNavBadges()
    {
        if (navRail == null) return;
        NavItem custIt = navRail.FindItem("custom");
        if (custIt != null) custIt.BadgeCount = cardStore.Count;
        navRail.Invalidate();
        UpdateHeaderBar();
    }

}
