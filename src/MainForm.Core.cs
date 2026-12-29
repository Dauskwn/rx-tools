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

public partial class MainForm : Form
{
    Overlay overlay;
    Toast toast;
    System.Windows.Forms.Timer tick;
    ComboBox cmbSpeed;
    ComboBox cmbStyle;
    ComboBox cmbColor;
    NumericUpDown nThick, nLen, nGap, nDot, nCrossOutline, nCrossOpacity;
    NumericUpDown nCrossOffX, nCrossOffY;
    Label lblCrossOffBadge;
    CrosshairPreview crossPreview;
    Panel pCrossPanel, cardCrossPreset, cardCrossOffset;
    CrosshairPresetStrip crossPresetStrip;
    Button btnCrossPresetAdd;
    List<CrosshairPreset> crossPresets = CrosshairPreset.CreateDefaultPresets();
    int activeCrossPresetIdx = 0;
    bool closeToTrayOn = false;
    bool trayHintShown = false;
    bool allowRealExit = false;
    CheckBox chkCloseToTray;
    NotifyIcon trayIcon;
    ContextMenuStrip trayMenu;
    ToolStripMenuItem trayMiCross, trayMiTimer, trayMiHotkeys, trayMiPresetRoot;
    string lastTrayText = "";
    RxSegmentedControl segJoinMode;
    Button btnAuto;

    int slotHasVip = 1;        // 0=无 VIP（避开 8 个预留位，需 >8 空位），1=有 VIP（≥1 空位，默认）
    int slotPollIdx = 3;       // 0..3 -> 1000, 2000, 3000, 500 ms
    int slotAfterMode = 0;     // 0=停止, 1=失败后重试
    volatile bool isClosing = false;
    public static bool IsDark = false;
    int themeMode = 2;   // 0 = 跟随系统，1 = 夜间深色，2 = 护眼浅色（默认）
    Panel pTimerPanel, pTimerDiv1, pTimerDiv2;
    TimelineCanvas timerTimeline;
    CheckBox chkTimerEventPreview, chkTimerServerInfo, chkTimerAdaptiveColor, chkTimerCard;
    CountdownOverlay timerOverlay;
    bool timerUseCard = false;
    bool timerServerInfo, timerAdaptiveColor;
    bool timerAutoSync = false, timerShowEventPreview = false;
    int timerAutoOffsetSec = 0;
    string timerAutoServerAddr = "";
    long lastTimerAutoUiSec = -1;
    DateTime timerAutoPulseEpoch = DateTime.Now;
    float timerPulseAlpha = 1.0f;
    int lastTimerDigits = 5;
    int timerFontSize = 28, timerColorIdx = 0, timerAnchorIdx = 1, timerOffX = 0, timerOffY = 24;
    string timerScreen = "";
    List<TimerChainPreset> timerPresets = TimerChainPreset.CreateDefaultPresets();
    int activePresetIdx = 0;
    List<TimerChainNode> timerNodes = new List<TimerChainNode>();
    List<TimerChainNode> timerAutoNodes = new List<TimerChainNode>();
    List<TimerChainNode> timerFiveKNodes = new List<TimerChainNode>();
    int timerActiveColorIdx = 0, timerActiveFlash = 0;
    string timerActiveLabel = "", lastTimerOverlayLabel = "", lastTimerPreviewText = "";
    bool timerFlashDim = false;
    Button btnTimerStart, btnTimerPause, btnTimerVis, btnTimerAddPreset, btnTimerAppearance;
    Button btnChainAdd, btnChainEdit, btnChainDel, btnChainClear;
    Label lblTimerBig, lblTimerState, lblTimerHint, lblTimerChainTitle, lblTimerAutoSrv, lblTimerAutoOffset, lblTimerAutoOffsetUnit;
    NumericUpDown nTimerMin, nTimerSec, nTimerAutoOffset;
    ComboBox cmbTimerAutoSrv;
    FlowLayoutPanel flpTimerPresets;
    BufferedListView lvTimerChain;
    bool suppressTimerCtrl = false;
    int lastAddedTriggerMode = 0;
    ToolTip timerPresetTip;
    DateTime lastOverlayTopmost = DateTime.MinValue;
    IntPtr lastFgHwnd = IntPtr.Zero;
    DateTime fgBoostTopmostAt = DateTime.MinValue;
    Dictionary<Control, Color> origFore = new Dictionary<Control, Color>();
    Dictionary<Control, Color> origBack = new Dictionary<Control, Color>();
    Dictionary<Button, FlatStyle> origFlatStyle = new Dictionary<Button, FlatStyle>();
    Dictionary<Button, Color> origBorder = new Dictionary<Button, Color>();
    HashSet<Control> themeHooked = new HashSet<Control>();
    Dictionary<Control, TextBoxFrame> textFrames = new Dictionary<Control, TextBoxFrame>();
    ContextMenuStrip sharedTextBoxMenu;
    TextBox activeTextBoxMenuTarget;
    int favVersion = 0;
    int pasteBusy = 0;
    string savedClipboardText = null;

    bool suppressSettingsSave = false;
    System.ComponentModel.IContainer uiComponents = new System.ComponentModel.Container();
    List<IDisposable> ownedGdi = new List<IDisposable>();
    Dictionary<string, Font> fontPool = new Dictionary<string, Font>(StringComparer.Ordinal);

    int[] favCount = new int[0];
    string[] favName = new string[0];
    string[] favMap = new string[0];
    int[] favPing = new int[0];
    int[] favMax = new int[0];
    Dictionary<string, ServerRoundState> srvRoundMap = new Dictionary<string, ServerRoundState>(StringComparer.OrdinalIgnoreCase);
    int srvStatusBusy = 0;
    DateTime lastSrvStatusAt = DateTime.MinValue;
    DateTime srvStatusBackoffUntil = DateTime.MinValue;
    long lastRoundUiSec = -1;
    bool srvStatusFallbackMode = false;
    readonly StatusRoutes srvStatusRoutes = new StatusRoutes();
    readonly Random statusJitter = new Random();
    double statusExtraSeconds;
    // ===== 关于 / 自动更新 =====
    string updateUrl = AppInfo.UPDATE_URL_DEFAULT;
    Control aboutPage, customPage, settingsPage;
    readonly AppPaths paths;
    string mySteamName = "";
    const string TIMER_AUTO_FOLLOW_SENTINEL = "__AUTO_FOLLOW__";
    string timerResolvedAutoAddr = "";
    DateTime lastTimerAutoScanAt = DateTime.MinValue;
    int timerAutoScanBusy = 0;
    LogView changelogHost;
    Label lblUpdState;
    string updLatestNotes = "";
    Button btnUpdCheck, btnUpdOpen;
    CheckBox chkAutoUpdate;
    Thread updThread;
    volatile bool updBusy;
    volatile bool srvSyncBusy;
    string updLatestUrl = "", updLatestVersion = "";
    string updLatestSha = "";
    bool startupCheckDone;
    bool autoUpdateOn = true;

    static string Esc0(string s)
    {
        if (s == null) return "null";
        return s.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }

    internal string PromptText(string title, string label, string def)
    {
        return PromptText(title, label, def, false);
    }

    string PromptText(string title, string label, string def, bool multiline)
    {
        using (var f = new Form())
        {
            f.Text = title;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterParent;
            f.MaximizeBox = false;
            f.MinimizeBox = false;
            f.ClientSize = multiline ? new Size(480, 220) : new Size(400, 130);
            var lb = new Label();
            lb.Text = label;
            lb.SetBounds(12, 12, f.ClientSize.Width - 24, 22);
            f.Controls.Add(lb);
            var tb = new TextBox();
            tb.Text = def ?? "";
            if (multiline)
            {
                tb.Multiline = true;
                tb.AcceptsReturn = true;
                tb.WordWrap = true;
                tb.ScrollBars = ScrollBars.Vertical;
                tb.SetBounds(12, 38, f.ClientSize.Width - 24, 122);
            }
            else
            {
                tb.SetBounds(12, 38, f.ClientSize.Width - 24, 24);
            }
            f.Controls.Add(tb);
            int btnY = multiline ? 174 : 80;
            var ok = new Button();
            ok.Text = "确定";
            ok.DialogResult = DialogResult.OK;
            ok.SetBounds(f.ClientSize.Width - 188, btnY, 80, 30);
            f.Controls.Add(ok);
            var cancel = new Button();
            cancel.Text = "取消";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.SetBounds(f.ClientSize.Width - 100, btnY, 80, 30);
            f.Controls.Add(cancel);
            if (!multiline) f.AcceptButton = ok;
            f.CancelButton = cancel;
            ThemeDialog(f);
            return f.ShowDialog(this) == DialogResult.OK ? tb.Text.Trim() : null;
        }
    }

    string[] favList = new string[0];
    CheckBox chkOcr;

    // ===== V1.4 / V1.5 挤服页控件与状态 =====
    Panel pJoinPanel, pnlSlotOpts, pnlLegacyOpts;
    RadioButton rbTapMode, rbOneIp, rbPollMode, rbSlotMode;
    RxSegmentedControl segLegacyMode;
    BufferedListView lvSrv;
    Button btnRefreshFav, btnSyncSrv, btnCheckAll, btnUncheckAll, btnAddFav, btnPasteFav, btnDelFav, btnEditFav;
    ContextMenuStrip cmsSrv;
    Label lblMode, lblSpeed, lblSlotMethod, lblLegacyHintMini, lblLegacyWarn, lblListHint, lblJoinHint, lblNewIp, lblNewAlias, lblTapGuide, lblCrossHint;
    ComboBox cmbSlotVip, cmbSlotPollSec, cmbSlotAfter;
    TextBox txtNewIp, txtNewAlias;
    Button btnGuide;
    bool suppressListCheck = false;
    // 收藏轮询的勾选偏好（addr 集合）；chkPrefLoaded 区分"没存过"和"用户就是要全不选"
    System.Collections.Generic.HashSet<string> chkPref = new System.Collections.Generic.HashSet<string>();
    bool chkPrefLoaded = false;
    bool chkPrefAuthoritative = false;   // 刚读完 ini，这一次重建以文件偏好为准
    bool suppressModeEvent = false;
    string pendingSelAddr = "";
    IntPtr savedLayout = IntPtr.Zero;
    IntPtr savedTempLayout = IntPtr.Zero;
    bool notifiedInternalError = false;
    int srvSortCol = -1;
    bool srvSortAsc = true;

    // ===== 可自定义热键：索引 = id-1 =====
    const int HK_COUNT = 10;
    static readonly int[] HKDefVk = { 0x74, 0x75, 0x76, 0x77, 0x7A, 0x78, 0x79, 0x78, (int)Keys.PageDown, (int)Keys.PageUp };
    static readonly int[] HKDefMod = { 0, 0, 0, 0, 0x0002, 0, 0, 0x0002, 0, 0 };
    static readonly string[] HKFunc = {
        "准星 切换方案", "自动进服/挤服 启停", "准星 换颜色", "准星 显示/隐藏", "退出工具",
        "倒计时 开始/重置", "倒计时 显示/隐藏", "倒计时 暂停/继续",
        "自动倒计时 −1 秒", "自动倒计时 +1 秒"
    };
    static readonly string[] HKTip = {
        "有星标时只切换星标，否则循环全部",
        "启停自动进服或古法挤服",
        "切换当前方案的颜色并自动保存",
        "把准星显示出来或收起来",
        "直接关掉工具箱",
        "按设定时长从头开始倒计时",
        "显示或隐藏屏幕倒计时悬浮窗",
        "暂停或继续当前倒计时",
        "校准值减 1 秒，最小 −120 秒", "校准值加 1 秒，最大 +120 秒"
    };
    bool[] prevHkDown = new bool[HK_COUNT];
    bool[] hkRegistered = new bool[HK_TOGGLE_ID + 1];
    bool hotkeysOff;                     // 用户临时关闭热键（F5 等交还系统）
    DateTime lastHkRetry = DateTime.MinValue;
    Button btnHotkeyOff;
    int[] hkVk = new int[HK_COUNT];
    int[] hkMod = new int[HK_COUNT];
    bool capturingKey = false;
    Button btnCross, btnToolMenu, btnCrossImg, btnCrossImgPaste;
    Label lblCrossImg;
    string crossImgToLoad = "";

    DateTime lastEnter = DateTime.MinValue;
    int sent = 0;
    DateTime lastUi = DateTime.MinValue;


    static readonly object[] TapIntervals = { "100 ms", "200 ms", "300 ms", "500 ms", "900 ms" };

    public void NotifyInternalError()
    {
        if (notifiedInternalError) return;
        notifiedInternalError = true;
        SafeBeginInvoke(delegate
        {
            try { if (toast != null) toast.ShowText("发生内部错误，详情已写入 rx.log（点右上角“查看日志”可查看）"); }
            catch { }
        });
    }

    bool IsHotkeyPollAllowed()
    {
        try
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            if (fg == Handle) return true;
            using (var cur = System.Diagnostics.Process.GetCurrentProcess())
            {
                if (Native.PidOf(fg) == cur.Id) return true;
            }
            string fp = Native.ForegroundProcess();
            return Native.IsGmodProcess(fp);
        }
        catch { return false; }
    }

    internal Font TrackFont(string family, float size, FontStyle style)
    {
        string key = family + "|" + size.ToString("F2") + "|" + ((int)style).ToString();
        Font f;
        if (fontPool.TryGetValue(key, out f) && f != null)
            return f;
        f = new Font(family, size, style);
        fontPool[key] = f;
        ownedGdi.Add(f);
        return f;
    }

    internal void SafeBeginInvoke(MethodInvoker action)
    {
        if (isClosing || IsDisposed || !IsHandleCreated) return;
        try
        {
            BeginInvoke(new MethodInvoker(delegate
            {
                if (isClosing || IsDisposed) return;
                try { action(); } catch (Exception ex) { Native.Log("UI invoke EX: " + ex.Message); }
            }));
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
        catch { }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        // 最小化时 Windows 会暂时报告零尺寸，保留子窗口的布局直到恢复。
        // 让恢复后的正常布局继续处理跨屏、最大化及实际尺寸变化。
        if (WindowState == FormWindowState.Minimized || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        base.OnLayout(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_RX_WAKE)
        {
            RestoreFromTray();
            return;
        }
        if (m.Msg == 0x0312)   // WM_HOTKEY
        {
            int id = m.WParam.ToInt32();
            if (id == FilterKeyBase || id == FilterKeyBase+1) { HandleFilterKey(id-FilterKeyBase,m.LParam.ToInt64()); return; }
            if (id >= CardIdBase && id < CardIdBase + 4096) { HandleCardMessage(id, m.LParam.ToInt64()); return; }
            Native.Log("WM_HOTKEY id=" + id + " capturing=" + capturingKey + " off=" + hotkeysOff
                + " fg=" + ForegroundTitle());
            if (capturingKey) return;
            if (id == HK_TOGGLE_ID) { ToggleHotkeys(); return; }
            if (hotkeysOff || hotkeysGameOnly || DuplicateBinding(id)) return;
            if (id >= 1 && id < HK_OFFSET_DOWN) { HandleHotkey(id); return; }
        }
        if (m.Msg == 0x001A && themeMode == 0)   // WM_SETTINGCHANGE（系统深浅色切换时联动）
        {
            base.WndProc(ref m);
            try
            {
                if (!isClosing && !IsDisposed && IsHandleCreated && IsDark != Native.IsSystemDarkMode())
                    SafeBeginInvoke(delegate { ApplyTheme(); });
            }
            catch { }
            return;
        }
        if (m.Msg == 0x007E)   // WM_DISPLAYCHANGE（切换分辨率后强制重排并重绘，防止双缓冲表面残留）
        {
            base.WndProc(ref m);
            try
            {
                if (!isClosing && !IsDisposed && IsHandleCreated)
                {
                    PerformLayout();
                    Control activePage;
                    if (navPages != null && !string.IsNullOrEmpty(activeNavKey) && navPages.TryGetValue(activeNavKey, out activePage) && activePage != null)
                        activePage.PerformLayout();
                    Invalidate(true);
                }
            }
            catch { }
            return;
        }
        base.WndProc(ref m);
    }

    bool enhancedScaling;
    bool? startupScaling;
    protected override void CreateHandle()
    {
        // 仅在主窗体建窗时请求 GDI 增强，保持 96 DPI 布局和其他线程原有坐标系。
        if (!startupScaling.HasValue) startupScaling = enhancedScaling && Native.SupportsGdiScaling();
        if (!startupScaling.Value) { base.CreateHandle(); return; }
        IntPtr previous = Native.SetThreadDpiAwarenessContext(Native.GdiScaled);
        try { base.CreateHandle(); }
        finally { if (previous != IntPtr.Zero) Native.SetThreadDpiAwarenessContext(previous); }
        if (previous == IntPtr.Zero) Native.Log("GDI 增强缩放不可用，沿用原缩放");
    }

    public MainForm(string icoPath, string[] tabTitles, string[][] tabItems, string dataDir)
    {
        AutoScaleMode = AutoScaleMode.None;
        Text = "RX 工具箱 " + AppInfo.APP_VERSION + AppInfo.APP_EDITION_SUFFIX;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(960, 720);
        MinimumSize = new Size(820, 560);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Color.FromArgb(248, 250, 252);

        try
        {
            if (!string.IsNullOrEmpty(icoPath) && File.Exists(icoPath))
                Icon = new Icon(icoPath);
            else
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch { }

        for (int i = 0; i < HK_COUNT; i++)
        {
            hkVk[i] = HKDefVk[i];
            hkMod[i] = HKDefMod[i];
        }
        paths = new AppPaths(dataDir);
        Native.Log("==================== " + AppInfo.APP_VERSION + " 启动 ====================");
        Native.Log("exe: " + Application.ExecutablePath);
        Native.Log("os: " + Environment.OSVersion.VersionString + " 64bit=" + Environment.Is64BitProcess
            + " 日志: " + Native.LogPath);
        cardStore = new CustomStore(paths);
        imageStore = new ImageStore(paths);
        cardStore.Load();

        overlay = new Overlay();
        timerOverlay = new CountdownOverlay();
        toast = new Toast { AvoidWindow = timerOverlay };

        BuildPlayerShell();

        LoadSettings();
        InitTrayIcon();
        UpdateTrayIconVisibility();
        SyncCrossPresetUiState();
        navRail.SetCollapsed(navRailCollapsed);
        navRail.FitWindow(ClientSize.Width);
        ClientSizeChanged += delegate { if (WindowState != FormWindowState.Minimized) navRail.FitWindow(ClientSize.Width); };
        ApplyTheme();
        FillSrvList();
        ApplyModeUi();
        EnsureBuiltinImageSamples();
        UpdateHotkeyLabels();
        if (!string.IsNullOrEmpty(crossImgToLoad)) LoadCrosshairImage(crossImgToLoad, true);
        ReconcileCrossPreset();
        initializingSettings = false;
        if (deferredSettingsSave) SaveSettings();

        string startTab = Environment.GetEnvironmentVariable("RX_START_TAB");
        if (string.IsNullOrEmpty(startTab)) startTab = startupKey;
        if (!string.IsNullOrEmpty(startTab))
        {
            int si;
            if (navPages.ContainsKey(startTab)) SwitchNavPage(startTab);
            else if (int.TryParse(startTab, out si))
            {
                string[] numMap = { "join", "cross", "timer", "custom", "about", "settings" };
                if (si >= 0 && si < numMap.Length) SwitchNavPage(numMap[si]);
            }
        }

        tick = new System.Windows.Forms.Timer();
        tick.Interval = 20;
        tick.Tick += OnTick;
        tick.Start();

        RefreshUi(true);
        Native.Log("main form ready");
    }

    static bool TrySetClipboardText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, false, 2, 10);
                return true;
            }
            catch
            {
                if (attempt < 2) Thread.Sleep(5);
            }
        }
        return false;
    }

    internal bool CopyToClipboard(string title, string body)
    {
        try
        {
            if (string.IsNullOrEmpty(body))
            {
                return false;
            }
            if (TrySetClipboardText(body))
            {
                toast.ShowText("已复制：" + title);
                Native.Log("copy: length=" + (body ?? "").Length);
                return true;
            }
            else
            {
                toast.ShowText("复制失败：剪贴板正被其它软件占用");
                Native.Log("copy busy");
            }
        }
        catch (Exception ex)
        {
            toast.ShowText("复制失败：" + ex.Message);
            Native.Log("copy EX: " + ex.GetType().Name);
        }
        return false;
    }



    internal void ClearAndDisposeControls(Control parent)
    {
        if (parent == null) return;
        while (parent.Controls.Count > 0)
        {
            Control c = parent.Controls[0];
            parent.Controls.RemoveAt(0);
            ForgetOrigColors(c);
            c.Dispose();
        }
    }



    // ===================== 工具页（挤服助手 + 屏幕准星） =====================


    // ===================== 主题系统（跟随系统 / 夜间深色 / 护眼浅色） =====================
    void HookDarkScrollBar(Control c)
    {
        if (c == null) return;
        if (c.IsHandleCreated) Native.ApplyDarkScrollBar(c.Handle, IsDark);
        if (!themeHooked.Add(c)) return;
        c.HandleCreated += delegate { try { if (!c.IsDisposed) Native.ApplyDarkScrollBar(c.Handle, IsDark); } catch { } };
        c.Disposed += delegate { themeHooked.Remove(c); };
    }

    void RecordOrigColors(Control c)
    {
        if (c == null || c.IsDisposed || (origFore.ContainsKey(c) && origBack.ContainsKey(c))) return;
        c.Disposed += OnThemedControlDisposed;
        Color of = c.ForeColor;
        Color ob = c.BackColor;
        if (!(c is CrosshairPreview))
        {
            if (ob != Color.Transparent && ob.A > 0 && ob.R < 100 && ob.G < 100 && ob.B < 115)
            {
                if (c is TabPage || c is TextBox || c is ListBox || c is ListView || c is NumericUpDown || c is ComboBox)
                    ob = Color.White;
                else if (c is Label || c is CheckBox || c is RadioButton)
                    ob = Color.Transparent;
                else
                    ob = Color.FromArgb(248, 250, 252);
            }
            if (of.R > 185 && of.G > 185 && of.B > 185)
                of = Color.FromArgb(30, 41, 59);
        }
        origFore[c] = of;
        origBack[c] = ob;
        var b = c as Button;
        if (b != null)
        {
            origFlatStyle[b] = b.FlatStyle;
            origBorder[b] = b.FlatAppearance.BorderColor;
        }
    }

    void SetDynamicLabelColor(Control c, Color fc)
    {
        if (c == null) return;
        if (origBack.ContainsKey(c))
        {
            origFore[c] = fc;
            ThemeControlTree(c);
        }
        else
        {
            c.ForeColor = fc;
        }
    }

    void CaptureOrigColorsTree(Control root)
    {
        if (root == null) return;
        for (int i = 0; i < root.Controls.Count; i++)
            CaptureOrigColorsTree(root.Controls[i]);
        RecordOrigColors(root);
    }

    internal void ThemeControlTree(Control root)
    {
        if (root == null) return;
        CaptureOrigColorsTree(root);
        ApplyThemeToNode(root);
    }

    void EnsureCleanTextBoxMenu(TextBox tb)
    {
        if (tb == null || tb.ContextMenuStrip != null) return;
        if (sharedTextBoxMenu == null)
        {
            var menu = new ContextMenuStrip(uiComponents);
            menu.ShowImageMargin = false;

            var miUndo = new ToolStripMenuItem("撤销");
            var sep1 = new ToolStripSeparator();
            var miCut = new ToolStripMenuItem("剪切");
            var miCopy = new ToolStripMenuItem("复制");
            var miCopyAll = new ToolStripMenuItem("复制全部");
            var miPaste = new ToolStripMenuItem("粘贴");
            var miDelete = new ToolStripMenuItem("删除");
            var sep2 = new ToolStripSeparator();
            var miSelectAll = new ToolStripMenuItem("全选");

            menu.Items.AddRange(new ToolStripItem[]
            {
                miUndo, sep1, miCut, miCopy, miCopyAll, miPaste, miDelete, sep2, miSelectAll
            });

            menu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                var cur = menu.SourceControl as TextBox;
                if (cur == null || cur.IsDisposed) { e.Cancel = true; return; }
                activeTextBoxMenuTarget = cur;

                bool ro = cur.ReadOnly;
                bool hasSel = (cur.SelectionLength > 0);
                bool hasText = (cur.TextLength > 0);

                if (ro)
                {
                    miUndo.Visible = false;
                    sep1.Visible = false;
                    miCut.Visible = false;
                    miPaste.Visible = false;
                    miDelete.Visible = false;
                    sep2.Visible = false;

                    miCopy.Visible = true;
                    miCopy.Enabled = hasSel;
                    miCopyAll.Visible = true;
                    miCopyAll.Enabled = hasText;
                    miSelectAll.Visible = true;
                    miSelectAll.Enabled = hasText;
                }
                else
                {
                    miUndo.Visible = true;
                    miUndo.Enabled = cur.CanUndo;
                    sep1.Visible = true;
                    miCut.Visible = true;
                    miCut.Enabled = hasSel;
                    miCopy.Visible = true;
                    miCopy.Enabled = hasSel;
                    miCopyAll.Visible = false;

                    bool canPaste = false;
                    try { canPaste = Clipboard.ContainsText(); }
                    catch { canPaste = false; }
                    miPaste.Visible = true;
                    miPaste.Enabled = canPaste;

                    miDelete.Visible = true;
                    miDelete.Enabled = hasSel;
                    sep2.Visible = true;
                    miSelectAll.Visible = true;
                    miSelectAll.Enabled = hasText;
                }
            };

            menu.Closed += delegate { activeTextBoxMenuTarget = null; };

            miUndo.Click += delegate
            {
                var cur = activeTextBoxMenuTarget;
                if (cur != null && !cur.IsDisposed && !cur.ReadOnly && cur.CanUndo) cur.Undo();
            };
            miCut.Click += delegate
            {
                var cur = activeTextBoxMenuTarget;
                if (cur != null && !cur.IsDisposed && !cur.ReadOnly && cur.SelectionLength > 0) cur.Cut();
            };
            miCopy.Click += delegate
            {
                var cur = activeTextBoxMenuTarget;
                if (cur != null && !cur.IsDisposed && cur.SelectionLength > 0) cur.Copy();
            };
            miCopyAll.Click += delegate
            {
                var cur = activeTextBoxMenuTarget;
                if (cur != null && !cur.IsDisposed && cur.TextLength > 0)
                {
                    if (TrySetClipboardText(cur.Text))
                    {
                        if (toast != null) toast.ShowText("已复制全部内容");
                    }
                    else if (toast != null)
                    {
                        toast.ShowText("复制失败：剪贴板正被其它软件占用");
                    }
                }
            };
            miPaste.Click += delegate
            {
                var cur = activeTextBoxMenuTarget;
                if (cur != null && !cur.IsDisposed && !cur.ReadOnly) cur.Paste();
            };
            miDelete.Click += delegate
            {
                var cur = activeTextBoxMenuTarget;
                if (cur != null && !cur.IsDisposed && !cur.ReadOnly && cur.SelectionLength > 0) cur.SelectedText = "";
            };
            miSelectAll.Click += delegate
            {
                var cur = activeTextBoxMenuTarget;
                if (cur != null && !cur.IsDisposed && cur.TextLength > 0) cur.SelectAll();
            };

            sharedTextBoxMenu = menu;
        }
        tb.ContextMenuStrip = sharedTextBoxMenu;
    }

    void ApplyThemeToNode(Control root)
    {
        if (root == null) return;

        Color darkPageBg = Color.FromArgb(22, 27, 34);
        Color darkPanelBg = Color.FromArgb(28, 33, 40);
        Color darkInputBg = Color.FromArgb(13, 17, 23);
        Color darkBtnBg = Color.FromArgb(33, 38, 45);
        Color darkBtnBorder = Color.FromArgb(54, 59, 66);
        Color darkText = Color.FromArgb(230, 237, 243);
        Color darkMuted = Color.FromArgb(139, 148, 158);
        Color darkBlue = Color.FromArgb(88, 166, 255);
        Color darkDivider = Color.FromArgb(48, 54, 61);

        if (root is CrosshairPreview || root is WrapList || root is NavRail || root is RxSegmentedControl
            || root is TimelineCanvas || root is StatusPillBar || root is CustomPhraseCard
            || root is CrosshairPresetStrip)
        {
            root.Invalidate();
            return;
        }

        Color ob, of;
        if (!origBack.TryGetValue(root, out ob)) { ob = root.BackColor; origBack[root] = ob; }
        if (!origFore.TryGetValue(root, out of)) { of = root.ForeColor; origFore[root] = of; }

        if (root is TabPage)
        {
            root.BackColor = IsDark ? darkPageBg : Color.FromArgb(250, 251, 253);
            root.ForeColor = IsDark ? darkText : of;
        }
        else if (root is Panel && Convert.ToString(root.Tag) == "rx-warn-bar")
        {
            root.BackColor = IsDark ? Color.FromArgb(240, 173, 78) : Color.FromArgb(217, 119, 6);
        }
        else if (root is Panel && Convert.ToString(root.Tag) == "rx-warn")
        {
            root.BackColor = IsDark ? Color.FromArgb(46, 33, 18) : Color.FromArgb(255, 246, 229);
            root.ForeColor = IsDark ? Color.FromArgb(227, 179, 65) : Color.FromArgb(166, 56, 12);
        }
        else if (root is Panel && Convert.ToString(root.Tag) == "rx-surface-card")
        {
            root.BackColor = ThemePalette.SurfaceAlt;
            root.ForeColor = ThemePalette.TextPrimary;
            root.Invalidate();
        }
        else if (root is Panel && !(root is FlowLayoutPanel) && root.Height <= 2 && root.Controls.Count == 0)
        {
            root.BackColor = IsDark ? darkDivider : ob;
        }
        else if (root is Panel || root is GroupBox)
        {
            bool elevated = (ob.R >= 236 && ob.G >= 238 && ob.B >= 242 && ob.R < 253);
            root.BackColor = IsDark ? (elevated ? darkPanelBg : darkPageBg)
                                    : (ob == Color.White ? Color.FromArgb(250, 251, 253) : ob);
            root.ForeColor = IsDark ? darkText : of;
            var sc = root as ScrollableControl;
            if (sc != null && sc.AutoScroll) HookDarkScrollBar(root);
        }
        else if (root is TextBox || root is ListBox || root is ListView || root is NumericUpDown || root is ComboBox)
        {
            if (root is NumericUpDown) ToolboxMenuRenderer.StyleSpinner((NumericUpDown)root);
            root.BackColor = IsDark ? darkInputBg : (ob == Color.White ? Color.White : ob);
            if (Convert.ToString(root.Tag) == "rx-preview")
            {
                var tbPrev = root as TextBox;
                bool emptyHint = tbPrev != null && tbPrev.Text.StartsWith("单击条目复制指令", StringComparison.Ordinal);
                root.ForeColor = IsDark ? (emptyHint ? darkMuted : darkText)
                                        : (emptyHint ? Color.FromArgb(140, 150, 165) : Color.FromArgb(20, 28, 40));
            }
            else
            {
                root.ForeColor = IsDark ? darkText : of;
            }
            if (root is TextBox || root is ListBox || root is ListView || root is ComboBox)
                HookDarkScrollBar(root);
            if (root is TextBox)
            {
                TextBoxFrame tf;
                if (!textFrames.TryGetValue(root, out tf))
                {
                    tf = new TextBoxFrame((TextBox)root);
                    textFrames[root] = tf;
                }
                tf.RedrawFrame();
                EnsureCleanTextBoxMenu((TextBox)root);
            }
            var blv = root as BufferedListView;
            if (blv != null) blv.RefreshTheme();
        }
        else if (root is Button)
        {
            var b = (Button)root;
            if (b != btnAuto && b != btnHotkeyOff && b != btnTimerStart && b != btnTimerVis && (flpTimerPresets == null || b.Parent != flpTimerPresets))
            {
                string tagStr = Convert.ToString(b.Tag);
                if (IsDark)
                {
                    b.FlatStyle = FlatStyle.Flat;
                    b.FlatAppearance.MouseDownBackColor = Color.FromArgb(52, 62, 76);
                    if (tagStr == "rx-card")
                    {
                        b.BackColor = Color.FromArgb(28, 35, 46);
                        b.ForeColor = darkText;
                        b.FlatAppearance.BorderColor = Color.FromArgb(54, 65, 82);
                        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(36, 45, 58);
                    }
                    else if (of.R > of.B + 40 && of.R > 120)
                    {
                        b.BackColor = Color.FromArgb(54, 26, 31);
                        b.ForeColor = Color.FromArgb(255, 161, 152);
                        b.FlatAppearance.BorderColor = Color.FromArgb(140, 52, 60);
                        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(72, 32, 38);
                        b.FlatAppearance.MouseDownBackColor = Color.FromArgb(86, 38, 44);
                    }
                    else if (ob.B > ob.R + 12)
                    {
                        b.BackColor = Color.FromArgb(27, 47, 74);
                        b.ForeColor = Color.FromArgb(121, 192, 255);
                        b.FlatAppearance.BorderColor = Color.FromArgb(56, 139, 253);
                        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(35, 60, 94);
                        b.FlatAppearance.MouseDownBackColor = Color.FromArgb(42, 72, 112);
                    }
                    else
                    {
                        b.BackColor = darkBtnBg;
                        b.ForeColor = darkText;
                        b.FlatAppearance.BorderColor = darkBtnBorder;
                        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(44, 52, 63);
                    }
                }
                else
                {
                    b.FlatStyle = FlatStyle.Flat;
                    b.FlatAppearance.MouseOverBackColor = Color.Empty;
                    b.FlatAppearance.MouseDownBackColor = Color.Empty;
                    if (tagStr == "rx-card")
                    {
                        b.BackColor = ob;
                        b.ForeColor = Color.FromArgb(24, 34, 48);
                        b.FlatAppearance.BorderColor = Color.FromArgb(160, 190, 225);
                        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(224, 236, 252);
                    }
                    else if (of.R > of.B + 40 && of.R > 120)
                    {
                        b.BackColor = Color.FromArgb(254, 242, 242);
                        b.ForeColor = of;
                        b.FlatAppearance.BorderColor = Color.FromArgb(232, 180, 180);
                        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(254, 226, 226);
                    }
                    else if (ob.B > ob.R + 12)
                    {
                        b.BackColor = ob;
                        b.ForeColor = Color.FromArgb(24, 64, 128);
                        Color bc;
                        b.FlatAppearance.BorderColor = (origBorder.TryGetValue(b, out bc) && bc != Color.Empty && bc != Color.Black)
                            ? bc : Color.FromArgb(165, 198, 238);
                    }
                    else
                    {
                        b.BackColor = (ob.R >= 242 && ob.G >= 242 && ob.B >= 242) ? Color.FromArgb(248, 250, 252) : ob;
                        b.ForeColor = Color.FromArgb(30, 41, 59);
                        Color bc;
                        b.FlatAppearance.BorderColor = (origBorder.TryGetValue(b, out bc) && bc != Color.Empty && bc != Color.Black && bc != Color.Silver)
                            ? bc : Color.FromArgb(203, 213, 225);
                        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(238, 242, 248);
                    }
                }
            }
        }
        else if (root is Label || root is CheckBox || root is RadioButton)
        {
            var lnk = root as LinkLabel;
            if (IsDark)
            {
                if (root == lblTapGuide)
                {
                    root.BackColor = Color.FromArgb(38, 32, 22);
                    root.ForeColor = Color.FromArgb(230, 198, 135);
                }
                else
                {
                    root.BackColor = Color.Transparent;

                    if (lnk != null)
                    {
                        lnk.LinkColor = darkBlue;
                        lnk.VisitedLinkColor = darkBlue;
                        lnk.ActiveLinkColor = Color.FromArgb(121, 192, 255);
                        lnk.ForeColor = darkText;
                    }
                    else if (of.R > 140 && of.B < 50)
                    {
                        root.ForeColor = Color.FromArgb(227, 179, 65);
                    }
                    else if (of.G > of.R + 40)
                    {
                        root.ForeColor = Color.FromArgb(63, 185, 80);
                    }
                    else if (of.B > of.R + 28)
                    {
                        root.ForeColor = darkBlue;
                    }
                    else if (of == Color.Gray || of == Color.DimGray || (of.R >= 85 && of.G >= 85 && of.B >= 85 && Math.Abs(of.R - of.B) < 26))
                    {
                        root.ForeColor = darkMuted;
                    }
                    else
                    {
                        root.ForeColor = darkText;
                    }
                }
            }
            else
            {
                if (root == lblTapGuide)
                    root.BackColor = ob;
                else if (ob == Color.White || ob == Color.FromArgb(250, 251, 253) || ob == Color.FromArgb(247, 249, 252)
                    || ob == Color.FromArgb(242, 246, 252) || ob == Color.Transparent)
                    root.BackColor = Color.Transparent;
                else
                    root.BackColor = ob;
                root.ForeColor = of;
                if (lnk != null)
                {
                    lnk.LinkColor = Color.FromArgb(37, 99, 235);
                    lnk.VisitedLinkColor = lnk.LinkColor;
                    lnk.ActiveLinkColor = Color.FromArgb(20, 70, 150);
                }
            }
        }

        if (root is ScrollBar) HookDarkScrollBar(root);
        for (int i = 0; i < root.Controls.Count; i++)
            ApplyThemeToNode(root.Controls[i]);
    }

    void ApplyTheme()
    {
        IsDark = (themeMode == 1) || (themeMode == 0 && Native.IsSystemDarkMode());
        if (!(ToolStripManager.Renderer is ToolboxMenuRenderer)) ToolStripManager.Renderer = new ToolboxMenuRenderer();
        if (IsHandleCreated) Native.SetDarkTitleBar(Handle, IsDark);

        BackColor = ThemePalette.Canvas;

        ThemeControlTree(this);
        if (headerBar != null)
        {
            headerBar.BackColor = ThemePalette.Surface;
            headerBar.Invalidate();
        }
        if (lblHeaderTitle != null) lblHeaderTitle.ForeColor = ThemePalette.TextPrimary;
        if (lblHeaderSub != null) lblHeaderSub.ForeColor = ThemePalette.TextMuted;
        if (pageHost != null) pageHost.BackColor = ThemePalette.Surface;
        RenderBulletins();
        if (navRail != null) navRail.Invalidate();
        if (statusPillBar != null) statusPillBar.Invalidate();
        if (playerRightHost != null) playerRightHost.BackColor = ThemePalette.Canvas;
        if (segJoinMode != null) segJoinMode.Invalidate();
        if (segLegacyMode != null) segLegacyMode.Invalidate();
        if (lblSlotMethod != null)
            lblSlotMethod.ForeColor = IsDark ? Color.FromArgb(125, 190, 255) : Color.FromArgb(24, 78, 148);
        if (lblLegacyWarn != null)
            lblLegacyWarn.ForeColor = IsDark ? Color.FromArgb(240, 173, 78) : Color.FromArgb(166, 72, 14);
        if (timerTimeline != null) timerTimeline.Invalidate();

        UpdateStartButton();
        UpdateHotkeyToggleButton();
        UpdateFilterToggle();
        UpdateTimerButtonsStyle();
        UpdateTimerUi();

        if (lvSrv != null)
        {
            for (int i = 0; i < favList.Length && i < serverRows.Count; i++)
                UpdateSrvRow(i);
            lvSrv.RefreshTheme();
        }
        if (lvTimerChain != null)
        {
            UpdateTimerChainRowsState();
            lvTimerChain.RefreshTheme();
        }
        if (lvMacros != null)
        {
            RefreshMacroListUi();
            lvMacros.RefreshTheme();
        }
        RenderChangelog();
        SyncCrossPresetUiState();
        SyncSettingsPageUi();
        RefreshUi(true);
        Invalidate(true);
    }

    void OnThemedControlDisposed(object sender, EventArgs args)
    {
        // 父窗体发出 Disposed 时子控件已脱离控件树。
        ForgetOrigColors((Control)sender);
    }

    internal void ForgetOrigColors(Control c)
    {
        if (c == null) return;
        c.Disposed -= OnThemedControlDisposed;
        origFore.Remove(c);
        origBack.Remove(c);
        themeHooked.Remove(c);
        textFrames.Remove(c);
        var b = c as Button;
        if (b != null)
        {
            origFlatStyle.Remove(b);
            origBorder.Remove(b);
        }
        for (int i = 0; i < c.Controls.Count; i++)
            ForgetOrigColors(c.Controls[i]);
    }

    internal void ThemeDialog(Form dlg)
    {
        if (dlg == null) return;
        CaptureOrigColorsTree(dlg);
        if (IsDark)
        {
            dlg.BackColor = Color.FromArgb(22, 27, 34);
            dlg.ForeColor = Color.FromArgb(230, 237, 243);
            dlg.HandleCreated += delegate { Native.SetDarkTitleBar(dlg.Handle, true); };
            if (dlg.IsHandleCreated) Native.SetDarkTitleBar(dlg.Handle, true);
        }
        ThemeControlTree(dlg);
    }

    // 开发用：RX_DUMP_UI=1 把每页控件的文本/坐标/可见性写到 dump-ui.log，
    // 布局改动可以先看数字，不必截图。

    void ImportCrosshairImage()
    {
        if (!CanAddCrossPreset()) return;
        using (var dlg = new OpenFileDialog())
        {
            dlg.Title = "选择准星图片（建议 PNG 透明底，黑底 JPG 也能扣）";
            dlg.Filter = "图片 (*.png;*.bmp;*.jpg;*.jpeg;*.gif)|*.png;*.bmp;*.jpg;*.jpeg;*.gif|所有文件 (*.*)|*.*";
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            LoadCrosshairImage(dlg.FileName, false);
        }
    }

    void LoadCrosshairImage(string path, bool silent)
    {
        if (string.IsNullOrEmpty(path))
        {
            if (!silent) toast.ShowText("找不到这张图片：" + path);
            return;
        }
        Bitmap bmp = Overlay.PrepareCrosshairImage(path);
        if (bmp == null)
        {
            if (!silent) toast.ShowText("这张图片读不出来（换 PNG/BMP 试试）");
            return;
        }
        if (!silent)
        {
            using (bmp) AddManagedCrosshair(Path.GetFileNameWithoutExtension(path), bmp);
            return;
        }
        if (overlay.CustomImage != null) { try { overlay.CustomImage.Dispose(); } catch { } }
        overlay.CustomImage = bmp;
        overlay.CustomImagePath = path;
        overlay.Invalidate();
        if (crossPreview != null) crossPreview.Invalidate();
        SyncCrossPresetUiState();
        RefreshUi(true);
    }

    void AddManagedCrosshair(string name, Bitmap image)
    {
        if (image == null) { toast.ShowText("准星图片无效或尺寸过大"); return; }
        var p = CrosshairPreset.FromOverlay(name, overlay);
        try { p.CustomImagePath = CrosshairImages.Store(paths.Root, CrosshairImages.Encode(image)); }
        catch (Exception ex) { toast.ShowText("导入失败：" + ex.Message); return; }
        CreateCrossPreset(p);
    }

    void PasteCrosshairImage()
    {
        if (!CanAddCrossPreset()) return;
        try
        {
            if (!Clipboard.ContainsImage())
            {
                toast.ShowText("剪贴板里没有图片");
                return;
            }
            Image img = Clipboard.GetImage();
            if (img == null)
            {
                toast.ShowText("剪贴板里的图片读不出来");
                return;
            }
            using (img)
            using (var prepared = Overlay.PrepareCrosshairImage(img)) AddManagedCrosshair("粘贴图片", prepared);
        }
        catch (Exception ex)
        {
            Native.Log("crosshair paste EX: " + ex.Message);
            toast.ShowText("粘贴失败：" + ex.Message);
        }
    }

    void ToggleCross()
    {
        try
        {
            if (overlay.Visible)
            {
                overlay.Visible = false;
                toast.ShowText("准星：关闭");
                Native.Log("cross hide");
            }
            else
            {
                overlay.Visible = true;
                overlay.CenterAndRedraw();
                toast.ShowText("准星：开启");
                Native.Log("cross show");
            }
        }
        catch (Exception ex) { Native.Log("cross EX: " + ex.Message); }
        RefreshUi(true);
    }

    void RefreshUi(bool force)
    {
        if (!force && (DateTime.Now - lastUi).TotalMilliseconds < 400) return;
        lastUi = DateTime.Now;
        int m = JoinModeIdx;

        string tg;
        if (joinSession.Active && (joinSession.Typing || joinSession.Watching) && joinSession.Targets != null && joinSession.Targets.Count > 0)
        {
            tg = (joinSession.Targets.Count == 1)
                ? joinSession.Targets[0]
                : (joinSession.Watching
                    ? (joinSession.Targets.Count + " 台服务器")
                    : ((string.IsNullOrEmpty(joinSession.CurrentAddress) ? joinSession.Targets[0] : joinSession.CurrentAddress) + "（共 " + joinSession.Targets.Count + " 台）"));
        }
        else if (m == 0)
        {
            tg = "连按回车";
        }
        else if (m == 2 || m == 3)
        {
            int nchk = 0;
            if (lvSrv != null) for (int i = 0; i < serverRows.Count; i++) if (serverRows[i].Checked) nchk++;
            tg = nchk > 0 ? ("已勾 " + nchk + " 个服") : "未勾选";
        }
        else
        {
            string selAddr = SelectedAddr();
            tg = selAddr.Length > 0 ? selAddr : "未选服";
        }

        // 进服/挤服进行中：顶部常驻提醒（含当前热键），停止后自动收起
        if (joinSession.Active || joinSession.Typing)
        {
            string runningMode;
            if (joinSession.Watching)
            {
                if (joinSession.CooldownUntilTicks > 0)
                {
                    int remCd = joinSession.SlotWatchCooldownRemainSec();
                    toast.ShowPersistent((joinSession.RosterGuard ? "核对名单 · 剩余 " : "自动进服 · 冷却剩余 ") + remCd + " 秒 · " + JoinStopHint());
                }
                else
                {
                    toast.ShowPersistent(joinSession.Summary() + " · " + tg + " · " + JoinStopHint());
                }
            }
            else
            {
                runningMode = joinSession.OcrHoldSend ? joinSession.HoldText : joinSession.Typing
                    ? ("粘贴 connect · " + tg)
                    : "游戏内连按回车";
                toast.ShowPersistent("古法挤服 · " + runningMode + " · " + JoinStopHint());
            }
        }
        else
        {
            toast.HideIfPersistent();
        }

        UpdateStatusPills();
        UpdateHeaderBar();
        UpdateTrayTooltip();
    }

    void OnTick(object sender, EventArgs e)
    {
        TickFilter();
        if (pJoinPanel != null && pJoinPanel.Visible && !isClosing
            && (pJoinPanel.ClientSize.Width != laidW || pJoinPanel.ClientSize.Height != laidH))
            LayoutJoin();

        if (pendingSelAddr.Length > 0 && lvSrv != null && lvSrv.Items.Count > 0)
        {
            string want = pendingSelAddr;
            pendingSelAddr = "";
            int wantIx = -1;
            for (int i = 0; i < lvSrv.Items.Count; i++)
                if (string.Equals(Convert.ToString(lvSrv.Items[i].Tag), want, StringComparison.OrdinalIgnoreCase)) { wantIx = i; break; }
            if (wantIx >= 0 && (lvSrv.SelectedIndices.Count != 1 || lvSrv.SelectedIndices[0] != wantIx))
            {
                lvSrv.SelectedIndices.Clear();
                lvSrv.Items[wantIx].Selected = true;
                lvSrv.Items[wantIx].Focused = true;
                lvSrv.EnsureVisible(wantIx);
                UpdateJoinHint();
            }
        }

        // 注册失败时每 5 秒重试一次（可能被别的程序临时占用）
        if (!capturingKey && (DateTime.Now - lastHkRetry).TotalSeconds > 5)
        {
            lastHkRetry = DateTime.Now;
            bool toggleBefore = hkRegistered[HK_TOGGLE_ID];
            RegisterMissingHotkeys();
            if (toggleBefore != hkRegistered[HK_TOGGLE_ID]) UpdateHotkeyToggleButton();
        }

        // 动态热键轮询兜底（抓键弹窗期间严禁触发；用户关掉热键时也不许轮询）
        bool anyUnreg = false;
        if (!capturingKey && !hotkeysOff)
        {
            for (int hi = 0; hi < HK_COUNT; hi++)
            {
                int id = hi + 1;
                if (DuplicateBinding(id)) continue;
                if (id >= HK_OFFSET_DOWN)
                {
                    bool pressed = timerAutoSync && IsHotkeyDown(hkVk[hi], hkMod[hi]);
                    if (pressed && !prevHkDown[hi] && IsGameForegroundProcess()) HandleHotkey(id);
                    prevHkDown[hi] = pressed;
                }
                else if (!hkRegistered[id])
                {
                    anyUnreg = !hotkeysGameOnly;
                    bool down = IsHotkeyDown(hkVk[hi], hkMod[hi]);
                    if (down && !prevHkDown[hi])
                    {
                        prevHkDown[hi] = true;
                        if (hotkeysGameOnly ? IsGameForegroundProcess() : IsHotkeyPollAllowed())
                        {
                            Native.Log("POLL_HOTKEY id=" + id + " fg=" + ForegroundTitle());
                            HandleHotkey(id);
                            if (id == 5) return;
                        }
                    }
                    else if (!down)
                    {
                        prevHkDown[hi] = false;
                    }
                }
                else
                {
                    prevHkDown[hi] = false;
                }
            }
        }

        TickCountdown();

        bool needOverlay = (overlay != null && overlay.Visible);
        bool needTimer = (timerOverlay != null && timerOverlay.Visible);
        if (needOverlay || needTimer)
        {
            DateTime now = DateTime.Now;
            IntPtr fg = Native.GetForegroundWindow();
            if (fg != lastFgHwnd)
            {
                lastFgHwnd = fg;
                fgBoostTopmostAt = now.AddMilliseconds(220);
            }
            bool boostDue = (fgBoostTopmostAt != DateTime.MinValue && now >= fgBoostTopmostAt);
            if (boostDue) fgBoostTopmostAt = DateTime.MinValue;
            if (boostDue || (now - lastOverlayTopmost).TotalSeconds >= 2.0)
            {
                lastOverlayTopmost = now;
                if (needOverlay) { try { overlay.CenterAndRedraw(); } catch { } }
                if (needTimer) { try { timerOverlay.RefreshDisplay(); } catch { } }
            }
        }

        // 动态节能频率：空闲时 160ms，有活动挤服/倒计时/悬浮窗/轮询热键/游戏内自定义按键时保持 20ms 高响应
        TickKeyMacros();
        bool cardPolling = TickCardShortcuts();
        if (tick != null)
        {
            bool fast = cardPolling || joinSession.Active || countdown.Running || needOverlay || needTimer || anyUnreg || IsMacroTickHighFreqNeeded();
            int wantInterval = fast || ((timerAutoSync || hotkeysGameOnly) && !hotkeysOff && !capturingKey && IsGameForegroundProcess()) ? 20 : (filterInGame ? 64 : 160);
            if (tick.Interval != wantInterval) tick.Interval = wantInterval;
        }

        TickActiveJoin();
        bool joinVisible = (!isClosing && Visible && pJoinPanel != null && pJoinPanel.Visible);
        bool lastRoundActive = joinAlerts.Enabled || (joinAlerts.Wait && joinSession.Watching);
        if (!isClosing && (joinVisible || timerAutoSync || lastRoundActive))
        {
            RefreshServerStatusAsync(false);
            if (timerAutoSync && IsTimerAutoFollowMode()
                && !string.IsNullOrWhiteSpace(mySteamName)
                && (DateTime.Now - lastTimerAutoScanAt).TotalSeconds >= 30.0)
            {
                RefreshTimerAutoFollowServerAsync(false);
            }
        }
        if (!isClosing && (joinVisible || lastRoundActive) && srvRoundMap.Count > 0)
        {
            long secNow = (long)(System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
            if (secNow != lastRoundUiSec)
            {
                lastRoundUiSec = secNow;
                if (lastRoundActive) TickLastRoundAlerts();
                if (joinVisible)
                {
                    if (serverFilter.SelectedIndex == 5 || (serverFilter.SelectedIndex == 4 && joinAlerts.Wait)) FilterServers();
                    RefreshSrvRoundCells();
                }
            }
        }
        RefreshUi(false);
    }

    // 只在首屏显示后分批建立隐藏页的原生句柄，不切页、不抢焦点。
    void PrepareInfoPages()
    {
        var pending = new Queue<Control>();
        pending.Enqueue(settingsPage);
        pending.Enqueue(aboutPage);
        var warm = new System.Windows.Forms.Timer(uiComponents) { Interval = 16 };
        warm.Tick += delegate
        {
            if (isClosing || IsDisposed) { warm.Dispose(); return; }
            var budget = System.Diagnostics.Stopwatch.StartNew();
            while (pending.Count > 0 && budget.ElapsedMilliseconds < 6)
            {
                var c = pending.Dequeue();
                if (c == null || c.IsDisposed || c.Visible) continue;
                if (!c.IsHandleCreated) { IntPtr handle = c.Handle; }
                foreach (Control child in c.Controls) pending.Enqueue(child);
            }
            if (pending.Count == 0) warm.Dispose();
        };
        warm.Start();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        InitBulletins();
        var failedFiles = new List<string>();
        if (settingsReloadFailed) failedFiles.Add("设置");
        if (favoritesReadFailed) failedFiles.Add("服务器收藏");
        if (failedFiles.Count > 0) toast.ShowText(string.Join("、",failedFiles)+"读取失败，已禁止覆盖。解除文件占用后请重启。");
        PrepareInfoPages();
        Native.SetDarkTitleBar(Handle, IsDark);
        Native.ShowWindow(Handle, 5);
        try
        {
            if (pageHost != null) pageHost.PerformLayout();
            LayoutHeaderBar();
            if (pJoinPanel != null) LayoutJoin();
            LayoutCrossPanel();
            if (pTimerPanel != null) LayoutTimer();
        }
        catch { }
        // 上次关过热键就保持关闭，只挂开关热键
        if (hotkeysOff) { ReleaseHotkeys(); RegisterToggleHotkey(); }
        else ApplyHotkeys();
        UpdateHotkeyToggleButton();
        // 非管理员只记一行日志，不弹任何对话框
        if (!Native.IsElevated())
            Native.Log("not elevated (asInvoker): if an elevated window has focus, hotkeys may be blocked by UIPI");

        if (!hotkeysOff && !HotkeysOk())
        {
            bool otherEd = Program.IsOtherEditionRunning();
            Native.Log("hotkey registration or binding issue; opposite edition running=" + otherEd);
            try
            {
                if (toast != null)
                {
                    toast.ShowText(otherEd
                        ? "另一版本也在运行，请检查热键是否冲突"
                        : "部分热键未生效：可打开“热键设置”检查状态");
                }
            }
            catch { }
        }
        if (Program.AfterUpdate)
        {
            try
            {
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                CleanupUpdateArtifacts(Application.ExecutablePath, "", true);
            }
            catch { }
        }
        // 启动后自动刷一次服务器状态（人数 + 真实名），失败的再串行补查一遍
        if (favList.Length > 0)
        {
            var bootTimer = new System.Windows.Forms.Timer();
            bootTimer.Interval = 1200;
            bootTimer.Tick += delegate
            {
                bootTimer.Stop();
                bootTimer.Dispose();
                if (isClosing || lvSrv == null || favList.Length == 0) return;
                Native.Log("startup refresh: " + favList.Length + " servers");
                bootRefresh = true;
                try { RefreshAllFavs(); }
                catch (Exception ex) { bootRefresh = false; Native.Log("startup refresh EX: " + ex.Message); }
            };
            bootTimer.Start();
        }
        if (Environment.GetEnvironmentVariable("RX_DUMP_UI") == "1") DumpUi();
        // 启动后静默检查更新（失败不打扰）
        if (autoUpdateOn && !startupCheckDone)
        {
            startupCheckDone = true;
            var updTimer = new System.Windows.Forms.Timer();
            updTimer.Interval = 2000;
            updTimer.Tick += delegate
            {
                updTimer.Stop();
                updTimer.Dispose();
                if (isClosing) return;
                try { CheckUpdate(false); } catch { }
            };
            updTimer.Start();
        }
        Native.Log("shown");
    }

    void InitTrayIcon()
    {
        if (trayIcon != null) return;
        trayMenu = new ContextMenuStrip(uiComponents);
        var miShow = new ToolStripMenuItem("显示主窗口", null, delegate { RestoreFromTray(); });
        miShow.Font = TrackFont("Microsoft YaHei UI", 9f, FontStyle.Bold);
        trayMenu.Items.Add(miShow);
        var stopJoin = new ToolStripMenuItem();
        int shownGeneration = -1;
        stopJoin.Click += delegate {
            if (joinSession.Active && joinSession.Generation == shownGeneration)
                StopActiveJoin("已停止进服任务", "stop: tray");
        };
        trayMenu.Items.Add(stopJoin);
        trayMenu.Items.Add(new ToolStripSeparator());

        trayMiCross = new ToolStripMenuItem("屏幕准星 (" + KeyName(4) + ")", null, delegate { ToggleCross(); });
        trayMenu.Items.Add(trayMiCross);

        trayMiPresetRoot = new ToolStripMenuItem("切换准星方案");
        trayMenu.Items.Add(trayMiPresetRoot);

        trayMiTimer = new ToolStripMenuItem("倒计时悬浮窗 (" + KeyName(7) + ")", null, delegate { ToggleCountdownOverlay(); });
        trayMenu.Items.Add(trayMiTimer);

        trayMiHotkeys = new ToolStripMenuItem("关闭全局热键", null, delegate { ToggleHotkeys(); });
        trayMenu.Items.Add(trayMiHotkeys);

        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("彻底退出", null, delegate { ExitAppReal(); });

        trayMenu.Opening += delegate
        {
            shownGeneration = joinSession.Generation;
            stopJoin.Visible = joinSession.Active;
            stopJoin.Text = (joinSession.Watching ? "停止自动进服" : "停止古法挤服") + " · " + joinSession.Summary();
            if (trayMiCross != null)
            {
                trayMiCross.Text = "屏幕准星" + ActionKey(4);
                trayMiCross.Checked = (overlay != null && overlay.Visible);
            }
            if (trayMiTimer != null)
            {
                trayMiTimer.Text = "倒计时悬浮窗" + ActionKey(7);
                trayMiTimer.Checked = (timerOverlay != null && timerOverlay.Visible);
            }
            if (trayMiHotkeys != null)
            {
                trayMiHotkeys.Text = (hotkeysOff ? "恢复热键" : "暂停热键") + (hkRegistered[HK_TOGGLE_ID] ? " (" + ToggleKeyName() + ")" : "");
            }
            if (trayMiPresetRoot != null)
            {
                var oldItems = trayMiPresetRoot.DropDownItems;
                for (int old = oldItems.Count - 1; old >= 0; old--)
                {
                    var item = oldItems[old];
                    oldItems.RemoveAt(old);
                    item.Dispose();
                }
                if (crossPresets != null)
                {
                    for (int i = 0; i < crossPresets.Count; i++)
                    {
                        int pidx = i;
                        var sub = new ToolStripMenuItem(crossPresets[i].Name, null, delegate { ApplyCrossPreset(pidx, false); });
                        sub.Checked = (pidx == activeCrossPresetIdx && crossPresets[i].MatchesOverlay(overlay));
                        trayMiPresetRoot.DropDownItems.Add(sub);
                    }
                }
            }
        };

        trayIcon = new NotifyIcon(uiComponents);
        trayIcon.Icon = Icon != null ? Icon : SystemIcons.Application;
        trayIcon.ContextMenuStrip = trayMenu;
        trayIcon.MouseClick += delegate(object snd, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) RestoreFromTray();
        };
        UpdateTrayTooltip();
    }

    void UpdateTrayIconVisibility()
    {
        if (trayIcon == null) return;
        bool want = closeToTrayOn || !Visible;
        if (trayIcon.Visible != want)
        {
            try { trayIcon.Visible = want; } catch { }
        }
    }

    void UpdateTrayTooltip()
    {
        if (trayIcon == null) return;
        string txt = "RX 工具箱 " + AppInfo.APP_VERSION;
        if (overlay != null && overlay.Visible) txt += " · 准星开";
        if (timerOverlay != null && timerOverlay.Visible) txt += " · 倒计时开";
        if (joinSession.Active) txt += " · 进服：" + joinSession.Summary();
        if (hotkeysOff) txt += " · 热键已暂停";
        if (txt.Length > 63) txt = txt.Substring(0, 62) + "…";
        if (txt != lastTrayText)
        {
            lastTrayText = txt;
            try { trayIcon.Text = txt; } catch { }
        }
    }

    void HideToTray()
    {
        if (isClosing || IsDisposed) return;
        InitTrayIcon();
        Hide();
        UpdateTrayIconVisibility();
        UpdateTrayTooltip();
        if (!trayHintShown)
        {
            trayHintShown = true;
            if (toast != null)
                toast.ShowText("已缩进系统托盘：单击右下角图标恢复，右键可彻底退出");
        }
    }

    void RestoreFromTray()
    {
        if (isClosing || IsDisposed) return;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Native.ShowWindow(Handle, 5);
        Activate();
        Native.SetForegroundWindow(Handle);
        Native.SetDarkTitleBar(Handle, IsDark);
        UpdateTrayIconVisibility();
        LayoutCrossPanel();
    }

    void ExitAppReal()
    {
        allowRealExit = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && closeToTrayOn && !allowRealExit && !isClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        isClosing = true;
        ReleaseFilterKeys();
        StopFilter(true);
        try
        {
            ReleaseAllActiveMacros("close");
            if (joinSession.Active || joinSession.Typing)
                StopActiveJoin(null, "close: stop active join");
        }
        catch { }
        for (int id = 1; id <= HK_COUNT; id++)
        {
            try { if (hkRegistered[id]) Native.UnregisterHotKey(Handle, id); } catch { }
        }
        ReleaseCardKeys();
        try { if (hkRegistered[HK_TOGGLE_ID]) Native.UnregisterHotKey(Handle, HK_TOGGLE_ID); } catch { }
        SaveSettings();
        try
        {
            if (trayIcon != null)
            {
                trayIcon.Visible = false;
                trayIcon.Dispose();
                trayIcon = null;
            }
        }
        catch { }
        try { if (trayMenu != null) { trayMenu.Dispose(); trayMenu = null; } } catch { }
        try { if (tick != null) { tick.Stop(); tick.Dispose(); tick = null; } } catch (Exception ex) { Native.Log("tick dispose: " + ex.Message); }
        try { if (uiComponents != null) { uiComponents.Dispose(); uiComponents = null; } } catch { }
        try { if (toast != null) { toast.Close(); toast.Dispose(); toast = null; } } catch { }
        try { if (overlay != null) { overlay.Close(); overlay.Dispose(); overlay = null; } } catch { }
        try { if (timerOverlay != null) { timerOverlay.Close(); timerOverlay.Dispose(); timerOverlay = null; } } catch { }
        for (int i = 0; i < ownedGdi.Count; i++)
        {
            try { if (ownedGdi[i] != null) ownedGdi[i].Dispose(); } catch { }
        }
        ownedGdi.Clear();
        fontPool.Clear();
        base.OnFormClosed(e);
    }
}
