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
    static void TestStatusCorrections(Action<string, bool, string> chk)
    {
        long freq = System.Diagnostics.Stopwatch.Frequency;
        var map = new Dictionary<string, ServerRoundState>();
        Func<int, int, ServerRoundState> sample = delegate(int sec, int remain)
        {
            return new ServerRoundState { Key = "a", RoundTimeLeft = remain, RoundsLeft = 3,
                RoundPhase = "回合中", ModeName = "常规模式", ReceivedTicks = (sec + 1L) * freq,
                UpdatedAt = 1000 + sec, ServerTime = 1000 + sec };
        };
        var decisions = new List<string>();
        Action<ServerRoundState> merge = delegate(ServerRoundState st)
        {
            ServerStatusService.MergeServerRoundStates(map, new Dictionary<string, ServerRoundState> { { st.Key, st } },
                delegate(ServerRoundState ignored, string decision, int delta) { decisions.Add(decision); });
        };
        merge(sample(0, 500));
        merge(sample(30, 480));
        var duplicate = sample(36, 480);
        duplicate.ServerTime = duplicate.UpdatedAt = 1030;
        merge(duplicate);
        chk("同回合 +10 秒尖峰及重放不重置计时，保留手动校准",
            TimerAutoSync.RemainingSeconds(map["a"], 37 * freq, -10) == 454 && map["a"].ReceivedTicks == freq, "");
        merge(sample(60, 440));
        chk("回归正常清除异常候选", map["a"].PendingJump == null && map["a"].UpdatedAt == 1060, "");
        merge(sample(90, 400));
        merge(sample(120, 370));
        chk("连续两份独立样本确认 -10 秒调整", map["a"].RoundTimeLeft == 370 && decisions.Contains("confirmed"), "");
        var slow = sample(150, 343); slow.RequestMs = 3500; merge(slow);
        chk("慢请求小幅偏移先沿用本地计时", map["a"].GetLiveRemainSec(151 * freq) == 340, "");
        var nuke = sample(151, 330); nuke.RoundPhase = "核弹倒计时"; merge(nuke);
        chk("核弹切阶段不等待确认", map["a"] == nuke, "");
        var five = sample(153, 318); five.ModeName = "5K"; five.RoundPhase = nuke.RoundPhase; merge(five);
        chk("5K 切换即时接受", map["a"] == five && TimerAutoSync.DurationSeconds(five) == 1080, "");
        merge(sample(155, 300));
        var reset = sample(160, 305); reset.RoundsLeft = 2; merge(reset);
        chk("局数变化及过期基准不拦截新快照", map["a"] == reset, "");
        merge(sample(161, 500)); merge(sample(191, 480));
        chk("暂缓校准不延长有效期", map["a"].GetLiveRemainSec(253 * freq) == -1, "");
        merge(sample(252, 419));
        chk("过期后接受新快照", map["a"].UpdatedAt == 1252, "");
        map.Clear();
        merge(sample(0, 60)); merge(sample(30, 40));
        chk("旧计时临近结束直接接受延时", map["a"].RoundTimeLeft == 40, "");
        merge(sample(31, 20));
        chk("新计时临近结束直接接受缩短", map["a"].RoundTimeLeft == 20, "");
        chk("直连仅补传输时间且排除明显时钟误差", ServerStatusService.DirectDelay(1003, 1000, 6204) == 3
            && ServerStatusService.DirectDelay(1010, 1000, 800) == 0 && ServerStatusService.DirectDelay(999, 1000, 2000) == 0, "");

        var routes = new StatusRoutes();
        int count = 0;
        bool direct; string error;
        Func<string, string> fetch = delegate(string url)
        {
            if (url == ServerStatusService.SERVER_STATUS_API_URL) { count++; throw new WebException("timeout"); }
            return "{\"servers\":[{\"ip\":\"127.0.0.1\",\"port\":1}]}";
        };
        for (int i = 0; i < 3; i++) ServerStatusService.FetchServerStatusWithFallback(fetch, freq, out direct, out error, routes);
        DateTime now = DateTime.UtcNow;
        chk("两次代理失败后暂走直连，到期可重试", count == 2 && !routes.Ready(false, now.AddMinutes(9))
            && routes.Ready(false, now.AddMinutes(11)), "");
        routes.Failed(true, now, 45);
        ServerStatusService.FetchServerStatusWithFallback(delegate(string url) { count++; return ""; }, freq, out direct, out error, routes);
        routes.ProxyOk(); routes.Failed(false, now, 0);
        chk("双线路冷却不发请求，恢复清零且直连退避独立", count == 2 && routes.Ready(false, now)
            && !routes.Ready(true, now.AddSeconds(40)) && routes.Ready(true, now.AddSeconds(46)), "");
        chk("Retry-After 秒数和 HTTP 日期", StatusRoutes.RetrySeconds("65", now) == 65
            && StatusRoutes.RetrySeconds(now.AddSeconds(70).ToString("R"), now) == 70 && StatusRoutes.RetrySeconds("bad", now) == 0, "");
        routes.Failed(false, now.AddSeconds(-60), 120);
        chk("代理探测不绕过限流", !routes.CanProbe(now.AddSeconds(59)) && routes.CanProbe(now.AddSeconds(60)), "");
        routes = new StatusRoutes();
        routes.Failed(false, now.AddMinutes(-2), 0);
        routes.Failed(false, now.AddMinutes(-1), 0);
        count = 0;
        var recovered = ServerStatusService.FetchServerStatusWithFallback(delegate(string url)
        {
            count++;
            if (url != ServerStatusService.SERVER_STATUS_API_URL) throw new WebException("timeout");
            return fetch("mock");
        }, freq, out direct, out error, routes);
        chk("直连故障提前探测代理并恢复", recovered != null && !direct && count == 2 && routes.Ready(false, now), "");
        routes.Failed(false, now.AddMinutes(-2), 0);
        routes.Failed(false, now.AddMinutes(-1), 0);
        routes.Failed(true, now, 120);
        count = 0;
        var first = ServerStatusService.FetchServerStatusWithFallback(fetch, freq, out direct, out error, routes);
        var second = ServerStatusService.FetchServerStatusWithFallback(fetch, freq, out direct, out error, routes);
        chk("直连限流时只探测代理一次，失败后退避", first == null && second == null && count == 1 && !routes.CanProbe(now.AddSeconds(29)), "");
        foreach (int offset in new int[] { -180, 180, -2 })
        {
            var timed = ServerStatusService.FetchServerStatusWithFallback(delegate(string url)
            {
                string data = fetch("mock");
                return url == ServerStatusService.SERVER_STATUS_API_URL
                    ? "{\"fetched_at\":" + (DateTimeOffset.UtcNow.ToUnixTimeSeconds() + offset) + "," + data.Substring(1)
                    : data;
            }, freq, out direct, out error);
            chk("代理时间差 " + offset + " 秒的线路选择",timed != null && direct == (offset != -2)
                && timed["127.0.0.1:1"].Fresh(freq),"");
        }
        chk("服务器 JSON 可带 BOM 与前导换行",
            ServerListService.ParseRemoteServersText("\uFEFF\r\n[{\"addr\":\"127.0.0.1:27015\"}]").Count == 1,"");
    }

    static void TestLastRound(Action<string, bool, string> chk, string tmpDir)
    {
        long f = System.Diagnostics.Stopwatch.Frequency, t = f * 100;
        var opt = new JoinAlerts();
        opt.Read("LastRoundScope", "3");
        bool legacyAll = opt.Scope == 3;
        opt.Read("LastRoundScope", "2");
        chk("旧全部范围保持，旧跟服回退星标，桌面提示默认关闭", legacyAll && opt.Scope == 0 && !opt.Desktop, "");
        opt.Read("LastRoundDesktop", "1");
        chk("可独立开启桌面提示", opt.Desktop && !opt.Enabled, "");
        var watch = new LastRoundWatch();
        var st = new ServerRoundState { ReceivedTicks = t, UpdatedAt = 1000, ServerTime = 1000, RoundsLeft = 0, RoundTimeLeft = 42, RoundPhase = "回合中" };
        chk("默认只标记最后一局，不主动提醒或限制", !watch.Hold(st, t, opt) && watch.Notice(st, t, opt, true) == 0, "");
        opt.Start = opt.End = opt.Wait = true;
        st.RoundTimeLeft = -1; st.RoundPhase = "准备阶段";
        chk("归零准备阶段只提醒一次，不对 -1 发尾声提醒", watch.Notice(st,t,opt,false) == 0 && watch.Notice(st,t,opt,true) == 1
            && watch.Notice(st,t,opt,true) == 0 && !watch.Hold(st,t,opt), "");
        st.RoundPhase = "回合中"; st.RoundTimeLeft = 480;
        chk("等待严格按用户阈值，不影响最后一局早期", !watch.Hold(st,t,opt) && watch.Hold(st,t+f,opt) && watch.Notice(st,t,opt,true) == 0, "");
        st.RoundPhase = "核弹倒计时"; st.RoundTimeLeft = 51;
        var late = new LastRoundWatch();
        chk("阶段提前切换与晚启动均仅发一次尾声提醒", watch.Notice(st,t,opt,true) == 2 && watch.Notice(st,t+f,opt,true) == 0
            && late.Notice(st,t,opt,true) == 2 && late.Notice(st,t+f,opt,true) == 0, "");
        st.RoundsLeft = -1; watch.Notice(st,t,opt,true); st.RoundsLeft = 0;
        chk("短暂未知不重发，过期快照不影响条件", watch.Notice(st,t,opt,true) == 0 && !watch.Hold(st,t+91*f,opt)
            && new LastRoundWatch().Notice(st,t+91*f,opt,true) == 0, "");
        st.IsCachedFallback = true;
        chk("过期兜底缓存不发提醒、不拦截进服", !watch.Hold(st,t,opt) && new LastRoundWatch().Notice(st,t,opt,true) == 0, "");
        st.IsCachedFallback = false; st.RoundPhase = "回合结束"; st.RoundTimeLeft = 9;
        watch.ObserveQuery(st,t,false); watch.ObserveQuery(st,t+6*f,true);
        chk("过渡期单次人数查询失败不能判为重启", watch.Hold(st,t+6*f,opt), "");
        watch.ObserveQuery(st,t+7*f,false); watch.ObserveQuery(st,t+10*f,false); watch.ObserveQuery(st,t+16*f,true);
        chk("尾声连续中断恢复可越过旧状态", !watch.Hold(st,t+16*f,opt), "");
        st.RoundsLeft = 45; watch.Notice(st,t+17*f,opt,false); st.RoundsLeft = 0; st.RoundPhase = "回合中"; st.RoundTimeLeft = 900;
        chk("非固定局数重置后允许再次提醒", watch.Notice(st,t+18*f,opt,true) == 1, "");
        st.ModeName = "5K"; st.RoundTimeLeft = 0;
        int badge;
        watch.ObserveQuery(st,t+21*f,false); watch.ObserveQuery(st,t+24*f,false); watch.ObserveQuery(st,t+30*f,true);
        chk("5K 归零仍在回合中，网络恢复不解除等待", watch.Hold(st,t+30*f,opt) && watch.Notice(st,t+30*f,opt,true) == 0
            && ServerStatusService.FormatRoundCell(st,t+30*f,out badge) == "最后一局 等待结局", "");
        st.RoundPhase = "回合结束"; st.RoundTimeLeft = -1;
        watch.ObserveQuery(st,t+31*f,false); watch.ObserveQuery(st,t+34*f,false); watch.ObserveQuery(st,t+39*f,true);
        chk("5K 明确结束即使没有过渡秒数也能恢复", !st.WaitingForOutcome(t+39*f) && !watch.Hold(st,t+39*f,opt), "");
        string path = Path.Combine(tmpDir,"alert-test.wav");
        foreach (string preset in JoinAlerts.Presets)
        {
            using (var audio=JoinAlerts.OpenSound(tmpDir,preset))
            using (var reader=new BinaryReader(audio)) JoinAlerts.ValidateWave(reader.ReadBytes((int)audio.Length));
            chk("内置提示音可读取并恢复设置："+preset,opt.Read("JoinConnectSound",preset) && opt.ConnectSound==preset &&
                opt.Read("JoinRoundSound",preset) && opt.RoundSound==preset,"");
        }
        File.WriteAllBytes(path, Convert.FromBase64String("UklGRiwAAABXQVZFZm10IBAAAAABAAEAQB8AAEAfAAABAAgAZGF0YQgAAACAgICAgICAgA=="));
        string waveId = JoinAlerts.ImportWave(tmpDir,path);
        File.Delete(path);
        chk("自定义音效独立保存，配置拒绝外部路径", File.Exists(Path.Combine(tmpDir,"sounds",waveId+".wav"))
            && opt.Read("JoinConnectSound",path) && opt.ConnectSound == "system", "");
    }

    static void TestJoinAndStatus(Action<string, bool, string> chk, string tmpDir)
    {
        TestLastRound(chk, tmpDir);
        TestStatusCorrections(chk);
        // ---- 20. 空位蹲服（第 4 档挤服模式）规则与 UI 布局自检（双端共享） ----
        string uriV4 = JoinSession.BuildSteamGmodConnectUri("198.51.100.42:27076");
        string uriHost = JoinSession.BuildSteamGmodConnectUri("play.example.com:27016");
        string uriV6 = JoinSession.BuildSteamGmodConnectUri("[2001:db8::1]:27017");
        string uriDefPort = JoinSession.BuildSteamGmodConnectUri("203.0.113.10");
        chk("空位蹲服 Steam URI 构建与注入拦截（IPv4/域名/IPv6/恶意参数）",
            uriV4 == "steam://rungame/4000/76561202255233023/%2Bconnect%20198.51.100.42%3A27076"
            && uriHost == "steam://rungame/4000/76561202255233023/%2Bconnect%20play.example.com%3A27016"
            && uriV6 == "steam://rungame/4000/76561202255233023/%2Bconnect%20%5B2001%3Adb8%3A%3A1%5D%3A27017"
            && uriDefPort == "steam://rungame/4000/76561202255233023/%2Bconnect%20203.0.113.10%3A27015"
            && JoinSession.BuildSteamGmodConnectUri("") == ""
            && JoinSession.BuildSteamGmodConnectUri("1.2.3.4:27015 +quit") == ""
            && JoinSession.BuildSteamGmodConnectUri("1.2.3.4:27015\" +exec evil") == ""
            && JoinSession.BuildSteamGmodConnectUri("bad host:27015") == ""
            && JoinSession.BuildSteamGmodConnectUri("1.2.3.4:99999") == "",
            uriV4 + " | " + uriV6);

        chk("进服提示区分满员、预留差额、暂缓和可进",
            JoinSession.SlotHint(70,70,true,false)=="满员"
            && JoinSession.SlotHint(69,70,false,false).Contains("还差 8 个空位")
            && JoinSession.SlotHint(62,70,false,false).Contains("还差 1 个空位")
            && JoinSession.SlotHint(61,70,false,true).Contains("暂缓")
            && JoinSession.SlotHint(69,70,true,false).Contains("可尝试")
            && JoinSession.SlotHint(-1,70,true,false).Contains("待确认"),"");
        chk("自动进服 VIP=8 预留位门槛判定（无 VIP 需 >8 空位，有 VIP ≥1 空位）与档位映射",
            !JoinSession.IsSlotAvailable(70, 70, JoinSession.SlotMinFreeForVip(true))
            && JoinSession.IsSlotAvailable(69, 70, JoinSession.SlotMinFreeForVip(true))
            && !JoinSession.IsSlotAvailable(62, 70, JoinSession.SlotMinFreeForVip(false))
            && JoinSession.IsSlotAvailable(61, 70, JoinSession.SlotMinFreeForVip(false))
            && !JoinSession.IsSlotAvailable(0, 0, 1)
            && !JoinSession.IsSlotAvailable(-1, 64, 1)
            && !JoinSession.IsSlotAvailable(65, 64, 1)
            && JoinSession.VIP_RESERVED_SLOTS == 8
            && JoinSession.SlotMinFreeForVip(false) == 9 && JoinSession.SlotMinFreeForVip(true) == 1
            && JoinSession.SlotPollMsFromIndex(0) == 1000 && JoinSession.SlotPollMsFromIndex(1) == 2000 && JoinSession.SlotPollMsFromIndex(2) == 3000 && JoinSession.SlotPollMsFromIndex(3) == 500 && JoinSession.SlotPollMsFromIndex(-1) == 1000,
            "");

        string tmpJoinDir = Path.Combine(tmpDir, "join_slot_ui");
        Directory.CreateDirectory(tmpJoinDir);
        using (var mf = new MainForm(null, new string[] { "测试" }, new string[][] { new string[0] }, tmpJoinDir))
        {
            try
            {
                mf.SwitchNavPage("join");
                int mainLayouts = 0;
                LayoutEventHandler trackLayout = delegate { mainLayouts++; };
                mf.Layout += trackLayout;
                mf.WindowState = FormWindowState.Minimized;
                mainLayouts = 0;
                mf.PerformLayout();
                bool heldLayout = mainLayouts == 0;
                mf.WindowState = FormWindowState.Normal;
                mf.PerformLayout();
                mf.Layout -= trackLayout;
                chk("最小化时保留工作区布局，恢复后允许正常排版", heldLayout && mainLayouts > 0, "");
                int oldSecond = mf.hkVk[1];
                mf.hkVk[1] = mf.hkVk[0];
                chk("旧配置重复键仅首项生效，保留组合和宏不能重复绑定", !mf.DuplicateBinding(1) && mf.DuplicateBinding(2)
                    && mf.BindingConflict(2, mf.hkVk[0], 0).Length > 0 && mf.BindingConflict(2, HK_TOGGLE_VK, HK_TOGGLE_MOD).Length > 0
                    && mf.BindingConflict(2, 0xBB, 0).Length > 0, "");
                mf.hkVk[1] = oldSecond;
                var filterDefaults=DefaultFilterKeys();
                chk("滤镜默认按键为 Alt+1 和 Alt+2，不占用现有热键",
                    CardKeyName(filterDefaults[0])=="Alt+1" && CardKeyName(filterDefaults[1])=="Alt+2"
                    && mf.FilterConflict(filterDefaults[0])=="" && mf.FilterConflict(filterDefaults[1])=="","");
                chk("滤镜改键往返、重复和保留键回退",
                    string.Join(",",ReadFilterKeys("1377,1057"))=="1377,1057"
                    && ReadFilterKeys("1377,1377")[0]==filterDefaults[0]
                    && ReadFilterKeys("1938,1057")[0]==filterDefaults[0]
                    && !ValidFilterKey((int)Keys.W*16) && !ValidFilterKey((int)Keys.Tab*16+1),"");
                mf.SwitchNavPage("filter");
                bool initiallyOff=!mf.filterSettings.Enabled && mf.filterToggle.Text=="启用滤镜";
                mf.ToggleFilter();
                bool ready=mf.filterSettings.Enabled && !mf.filterPaused && mf.filterToggle.Text=="暂停滤镜"
                    && mf.filterToggle.BackColor==System.Drawing.Color.FromArgb(185,28,28);
                mf.ToggleFilter();
                bool pausedFilter=mf.filterPaused && mf.filterToggle.Text=="恢复滤镜"
                    && mf.filterStatus.BackColor==ThemePalette.WarningSoft;
                mf.ToggleFilter();
                chk("滤镜单按钮启用、暂停高亮和恢复",initiallyOff && ready && pausedFilter
                    && !mf.filterPaused && mf.filterToggle.Text=="暂停滤镜","");
                mf.filterToggle.ContextMenuStrip.Items[0].PerformClick();
                chk("滤镜右键停用后返回预览",!mf.filterSettings.Enabled && !mf.filterPaused
                    && mf.filterToggle.Text=="启用滤镜","");
                mf.filterMode.SelectedIndex=0;
                mf.filterNumbers[0].Value=76;
                mf.filterBars[2].Value=88;
                mf.filterMode.SelectedIndex=1;
                chk("自动手动切换参数隔离，两组实拍已内嵌",!mf.filterSettings.Automatic && mf.filterSettings.AutoValues[0]==76
                    && mf.filterBars[0].Value==mf.filterSettings.Current[0] && mf.FilterShot(0,false).Width==480
                    && mf.FilterShot(1,false).Width==480 && mf.FilterShot(0,true).Height==270 && mf.FilterShot(1,true).Height==270,"");
                mf.filterMode.SelectedIndex=0;
                bool autoRestored=mf.filterNumbers[0].Value==76 && mf.filterBars[2].Maximum==100
                    && mf.filterNumbers[2].Value==88 && mf.filterLabels[2].Text=="暗部优先";
                using(var bitmap=new System.Drawing.Bitmap(160,90))
                using(var graphics=System.Drawing.Graphics.FromImage(bitmap))
                {
                    var bounds=new System.Drawing.Rectangle(0,0,160,90);
                    mf.DrawFilterShot(graphics,bounds,0);
                    int original=bitmap.GetPixel(52,22).R;
                    mf.DrawFilterShot(graphics,bounds,1);
                    chk("自动档回切与实拍模拟提亮",autoRestored && bitmap.GetPixel(52,22).R>original,"");
                }
                mf.filterMode.SelectedIndex=1;
                mf.filterNumbers[2].Value=9;
                bool edited=mf.filterSettings.Current[2]==9 && mf.filterBars[2].Value==9 && mf.filterRevert[2].Enabled;
                mf.filterBars[2].Value=FilterSettings.Default(0)[2];
                chk("滤镜精调和滑杆双向同步，单项回到默认时关闭还原按钮",edited
                    && mf.filterNumbers[2].Value==mf.filterBars[2].Value && !mf.filterRevert[2].Enabled
                    && mf.filterSettings.Values[1][2]==FilterSettings.Default(1)[2],"");
                mf.SwitchNavPage("join");
                Control origJoinParent = mf.pJoinPanel.Parent;
                if (origJoinParent != null) origJoinParent.Controls.Remove(mf.pJoinPanel);
                mf.pJoinPanel.Visible = true;
                mf.pJoinPanel.Size = new Size(760, 560);
                mf.joinOptionsOpen = true;
                mf.segJoinMode.SelectedIndex = 0;
                mf.ApplyModeUi();
                mf.LayoutJoin();
                int panelW = mf.pJoinPanel.ClientSize.Width;
                bool slotStateOk = mf.segJoinMode.Items.Length == 2
                    && mf.segLegacyMode.Items.Length == 3
                    && mf.JoinModeIdx == 3
                    && mf.slotHasVip == 1
                    && mf.cmbSlotVip != null && mf.cmbSlotVip.SelectedIndex == 1
                    && mf.pnlSlotOpts != null && mf.pnlSlotOpts.Visible
                    && mf.pnlLegacyOpts != null && !mf.pnlLegacyOpts.Visible
                    && mf.lvSrv != null && mf.lvSrv.CheckBoxes
                    && mf.cmbSpeed != null && !mf.cmbSpeed.Visible
                    && mf.chkOcr != null && !mf.chkOcr.Visible;

                mf.cmbSlotVip.SelectedIndex = 0;
                string savedSlotIni = File.Exists(Path.Combine(tmpJoinDir, "settings.ini"))
                    ? File.ReadAllText(Path.Combine(tmpJoinDir, "settings.ini"), Encoding.UTF8) : "";
                bool slotPersistOk = mf.slotHasVip == 0 && savedSlotIni.Contains("SlotVip=0");
                if (!slotPersistOk) slotStateOk = false;

                mf.cmbSlotAfter.SelectedIndex = 1;
                bool ocrToggleOk = mf.chkOcr != null && !mf.chkOcr.Visible;

                bool row1Fits = mf.lblMode.Width >= 56
                    && mf.lblSpeed.Width >= 76
                    && mf.btnAuto.Right <= mf.lblMode.Left
                    && mf.lblMode.Right <= mf.segJoinMode.Left
                    && mf.segJoinMode.Right <= mf.btnGuide.Left
                    && mf.btnGuide.Right <= panelW;

                bool slotCardFits = mf.pnlSlotOpts.Right <= panelW && mf.pnlSlotOpts.Bottom <= mf.lvSrv.Top
                    && mf.lblSlotMethod != null && mf.lblSlotMethod.Visible
                    && mf.lblSlotMethod.Text.Contains("不要最小化")
                    && mf.lblSlotMethod.Top >= 32
                    && mf.lblSlotMethod.Right <= mf.pnlSlotOpts.ClientSize.Width
                    && mf.lblSlotMethod.Bottom <= mf.pnlSlotOpts.ClientSize.Height;
                bool slotChildrenFits = true;
                Control prevRow1 = null;
                for (int ci = 0; ci < mf.pnlSlotOpts.Controls.Count; ci++)
                {
                    Control ch = mf.pnlSlotOpts.Controls[ci];
                    if (!ch.Visible) continue;
                    if (ch.Left < 0 || ch.Right > mf.pnlSlotOpts.ClientSize.Width || ch.Bottom > mf.pnlSlotOpts.ClientSize.Height)
                        slotChildrenFits = false;
                    if (ch == mf.lblSlotMethod) continue;
                    if (ch.Bottom > 34) slotChildrenFits = false;
                    if (prevRow1 != null && prevRow1.Right > ch.Left)
                        slotChildrenFits = false;
                    prevRow1 = ch;
                }
                if (mf.cmbSlotAfter.Items.Count != 2
                    || !object.Equals(mf.cmbSlotAfter.Items[0], "停止监测")
                    || !object.Equals(mf.cmbSlotAfter.Items[1], "失败后重试"))
                    slotChildrenFits = false;

                mf.segJoinMode.SelectedIndex = 1;
                mf.segLegacyMode.SelectedIndex = 2;
                mf.ApplyModeUi();
                mf.LayoutJoin();
                bool legacyPollOk = mf.JoinModeIdx == 2 && mf.lvSrv.CheckBoxes;

                mf.segLegacyMode.SelectedIndex = 1;
                mf.ApplyModeUi();
                mf.LayoutJoin();
                bool restoreOk = mf.JoinModeIdx == 1
                    && !mf.pnlSlotOpts.Visible
                    && mf.pnlLegacyOpts.Visible
                    && mf.pnlLegacyOpts.Right <= panelW
                    && mf.pnlLegacyOpts.Bottom <= mf.lvSrv.Top
                    && mf.lblLegacyWarn.Text.Contains("冷却机制")
                    && mf.lblLegacyWarn.Right <= mf.pnlLegacyOpts.ClientSize.Width
                    && mf.lblLegacyWarn.Bottom <= mf.pnlLegacyOpts.ClientSize.Height
                    && !mf.lvSrv.CheckBoxes
                    && mf.cmbSpeed.Visible
                    && mf.chkOcr.Visible
                    && mf.btnGuide.Right <= mf.lblSpeed.Left
                    && mf.lblSpeed.Right <= mf.cmbSpeed.Left
                    && mf.cmbSpeed.Right <= mf.chkOcr.Left
                    && mf.chkOcr.Right <= panelW;

                bool colsOk = mf.lvSrv.Columns.Count == 7
                    && mf.lvSrv.Columns[3].Text == "回合"
                    && mf.lvSrv.Columns[3].Width >= 108
                    && mf.lvSrv.Columns[1].Width >= 110;
                int colSum = 0;
                for (int ci = 0; ci < mf.lvSrv.Columns.Count; ci++) colSum += mf.lvSrv.Columns[ci].Width;
                if (colSum > mf.lvSrv.ClientSize.Width + 4) colsOk = false;

                chk("自动进服与古法挤服双栏切换、150% DPI 标签与 7 列不越界校验",
                    slotStateOk && ocrToggleOk && row1Fits && slotCardFits && slotChildrenFits && legacyPollOk && restoreOk && colsOk,
                    string.Format("s={0} o={1} r1={2} sc={3} ch={4} lp={5} rs={6} col={7} W={8}",
                        slotStateOk, ocrToggleOk, row1Fits, slotCardFits, slotChildrenFits, legacyPollOk, restoreOk, colsOk, panelW));
                mf.favList = new string[] { "127.0.0.1:27015|本地示例|" };
                mf.FillSrvList();
                bool noTarget = !mf.btnAuto.Enabled && !mf.BuildTargets(1, true) && !mf.lvSrv.MultiSelect;
                mf.txtNewIp.Text = "127.0.0.1:27016";
                chk("单服模式不默认使用首条收藏，接受明确输入的地址", noTarget && mf.btnAuto.Enabled
                    && mf.BuildTargets(1, true) && mf.joinSession.Targets[0] == mf.txtNewIp.Text, "");
                mf.segJoinMode.SelectedIndex = 0;
                mf.ApplyModeUi();
                chk("自动进服不使用未勾选的收藏", !mf.btnAuto.Enabled && !mf.BuildTargets(3, true), "");
                mf.SetAllChecks(true);
                chk("勾选后恢复启动按钮", mf.btnAuto.Enabled && mf.BuildTargets(3, true), "");
                mf.hotkeysOff = true;
                mf.UpdateHotkeyLabels(); mf.UpdateStatusPills();
                int oldJoinKey = mf.hkVk[1], oldJoinMod = mf.hkMod[1];
                mf.hkVk[1] = (int)Keys.F6;
                mf.hkMod[1] = 0;
                mf.bulletins = Bulletin.Parse(@"[{""id"":""conflict"",""revision"":""1"",""level"":""important"",
                    ""title"":""冲突测试"",""body"":""请修改热键"",""edition"":""all"",""condition"":""join-f6""}]");
                mf.RenderBulletins();
                bool f6Notice = mf.highlighted != null && mf.statusPillBar.Find("news").Text == "公告 1";
                mf.hkMod[1] = 2;
                mf.RenderBulletins();
                bool clearedNotice = mf.highlighted == null;
                mf.hkMod[1] = 0;
                mf.bulletinFlags.Add("read:conflict.1");
                mf.RenderBulletins();
                bool acknowledged = mf.highlighted == null && mf.statusPillBar.Find("news").Text == "公告";
                mf.bulletins[0].Key = "conflict.2";
                mf.RenderBulletins();
                chk("F6 公告改键消失、确认后不打扰、修订后重现",f6Notice && clearedNotice && acknowledged && mf.highlighted != null,"");
                mf.hkVk[1] = oldJoinKey; mf.hkMod[1] = oldJoinMod;
                mf.bulletinFlags.Clear(); mf.bulletins.Clear(); mf.RenderBulletins();
                bool pausedLabels = !mf.btnAuto.Text.Contains(mf.KeyName(2)) && !mf.btnCross.Text.Contains(mf.KeyName(4))
                    && !mf.btnTimerVis.Text.Contains(mf.KeyName(7)) && mf.statusPillBar.Find("hk").Text.Contains("暂停");
                mf.hotkeysOff = false;
                mf.UpdateHotkeyLabels(); mf.UpdateStatusPills();
                chk("暂停和恢复热键同步更新进服、准星、倒计时按钮", pausedLabels && mf.btnAuto.Text.Contains(mf.KeyName(2))
                    && mf.btnCross.Text.Contains(mf.KeyName(4)) && mf.btnTimerVis.Text.Contains(mf.KeyName(7)), "");
                mf.favList = new string[] { "127.0.0.1:27015|A|", "127.0.0.1:27016|B|" };
                mf.FillSrvList();
                mf.serverSearch.Text = "27016";
                chk("筛选保留隐藏目标与正确行映射", mf.lvSrv.Items.Count == 1 && mf.lvSrv.Items[0] == mf.serverRows[1]
                    && mf.BuildTargets(3, true) && mf.joinSession.Targets[0].EndsWith(":27015") && mf.lblListHint.Text.Contains("隐藏"), "");
                mf.serverStars.Add("127.0.0.1:27016");
                chk("服务器列表独立星标与加高行", mf.lvSrv.SmallImageList != null && mf.lvSrv.SmallImageList.ImageSize.Height >= 30
                    && !mf.serverRows[1].Checked && mf.serverRows[1].ToolTipText.Contains("127.0.0.1:27016"), "");
                mf.serverSearch.Clear();
                chk("星标排序不改变查询下标", mf.lvSrv.Items[0] == mf.serverRows[1] && mf.favList[0].Contains("27015"), "");
                var finalState = new ServerRoundState { RoundsLeft = 0, RoundTimeLeft = 100, ReceivedTicks = System.Diagnostics.Stopwatch.GetTimestamp(), RoundPhase = "回合中" };
                mf.srvRoundMap["127.0.0.1:27016"] = finalState;
                mf.serverFilter.SelectedIndex = 5;
                mf.RefreshSrvRoundCells();
                chk("最后一局筛选、文案和隐藏勾选目标", mf.lvSrv.Items.Count == 1 && mf.lvSrv.Items[0].SubItems[3].Text.StartsWith("最后一局")
                    && mf.BuildTargets(3, true) && mf.joinSession.Targets[0].EndsWith(":27015"), "");
                mf.serverFilter.SelectedIndex = 0;
                mf.srvRoundMap.Clear();
                mf.navRail.FitWindow(804);
                bool transient = mf.navRail.Collapsed && !mf.navRailCollapsed;
                mf.navRail.FitWindow(1080);
                chk("窄窗口自动收起导航不覆盖用户偏好", transient && !mf.navRail.Collapsed, "");
                mf.SwitchNavPage("timer");
                mf.timerAutoSync = true;
                mf.SyncTimerFromServerStatus(true);
                mf.UpdateStatusPills();
                chk("缺少昵称时不把手动时间误报为同步结果", mf.lblTimerBig.Text == "--:--" && mf.timerOverlay.WaitingForSync
                    && mf.statusPillBar.Find("timer").Text.Contains("未设置昵称") && mf.timerTimeline.AutoSync
                    && !mf.timerTimeline.IsRunning && mf.btnTimerStart.Text.Contains("填写游戏昵称"), "");
                // 自检不显示主窗体，临时脱离隐藏的父页才能检查按钮自身的可见性。
                Control timerParent = mf.pTimerPanel.Parent;
                Rectangle timerBounds = mf.pTimerPanel.Bounds;
                mf.pTimerPanel.Parent = null;
                mf.LayoutTimer();
                bool timerLayoutOk = !mf.editNickname.Visible;
                string timerLayoutInfo = "empty=" + timerLayoutOk;
                mf.SetGameNickname("测试昵称 & " + new string('长', 32));
                mf.chainOpen = true;
                foreach (int width in new int[] { 600, 760, 960 })
                {
                    mf.pTimerPanel.Width = width;
                    mf.timerAutoSync = true;
                    mf.LayoutTimer();
                    int visLeft = mf.btnTimerVis.Left;
                    timerLayoutInfo += string.Format(" w={0} auto={1}/{2}/{3}/{4} events={5}/{6}", width,
                        visLeft, mf.editNickname.Visible, mf.editNickname.Left, mf.editNickname.Right,
                        mf.previewTimer.Right, mf.btnChainAdd.Left);
                    timerLayoutOk &= visLeft == mf.btnTimerStart.Right + 8
                        && mf.editNickname.Visible && mf.editNickname.Left >= mf.btnTimerVis.Right + 8
                        && mf.editNickname.Right == width - 8 && mf.editNickname.Text.StartsWith("修改昵称")
                        && mf.editNickname.AutoEllipsis && !mf.editNickname.UseMnemonic
                        && mf.previewTimer.Right + 8 <= mf.btnChainAdd.Left;
                    mf.timerAutoSync = false;
                    mf.LayoutTimer();
                    timerLayoutInfo += string.Format(" manual={0}/{1}/{2}", mf.btnTimerPause.Right,
                        mf.resetTimer.Left, mf.resetTimer.Right);
                    timerLayoutOk &= mf.btnTimerVis.Left == visLeft && !mf.editNickname.Visible
                        && mf.btnTimerPause.Left >= mf.btnTimerVis.Right + 8
                        && mf.resetTimer.Left >= mf.btnTimerPause.Right + 8 && mf.resetTimer.Right == width - 8;
                }
                chk("倒计时双模式悬浮窗位置固定，长昵称和窄屏操作按钮不重叠", timerLayoutOk, timerLayoutInfo);
                mf.timerAutoSync = true;
                mf.chainOpen = false;
                mf.pTimerPanel.Bounds = timerBounds;
                mf.pTimerPanel.Parent = timerParent;
                mf.SetGameNickname("本地示例");
                mf.LayoutTimer();
                int beforeSwitch = mf.timerFollowVersion;
                mf.ResetTimerFollow("127.0.0.1:27016");
                mf.ApplyTimerFollowResult(beforeSwitch, "127.0.0.1:27015");
                chk("换服后丢弃上次查询结果", mf.GetTimerAutoTargetAddr() == "127.0.0.1:27016", "");
                mf.srvRoundMap[mf.GetTimerAutoTargetAddr()] = finalState;
                mf.timerAutoNodes.Add(TimerChainPreset.MakeNode(2, 110, 0, 5, 1, 0, "常规提醒"));
                mf.timerFiveKNodes.Add(TimerChainPreset.MakeNode(2, 1050, 0, 5, 2, 0, "5K 提醒"));
                mf.chainMode.SelectedIndex = 2;
                mf.SyncTimerFromServerStatus(true);
                chk("编辑 5K 时常规实战提醒不受影响", mf.timerTimeline.TotalSeconds == 1080
                    && mf.timerTimeline.PreviewOnly && !mf.timerTimeline.IsRunning
                    && mf.timerTimeline.Nodes == mf.timerFiveKNodes && mf.countdown.TotalSeconds == 1020
                    && mf.timerOverlay.ActiveLabel == "常规提醒" && mf.lvTimerChain.Items[0].SubItems[3].Text == "仅预览", "");
                mf.chainMode.SelectedIndex = 0;
                chk("跟随服务器恢复常规时间链", mf.timerTimeline.TotalSeconds == 1020
                    && mf.timerTimeline.IsRunning && mf.timerTimeline.Nodes == mf.timerAutoNodes, "");
                finalState.ModeName = "5K";
                mf.SyncTimerFromServerStatus(false);
                chk("服务器切到 5K 同步更换事件、时长和悬浮提醒", mf.timerTimeline.TotalSeconds == 1080
                    && mf.timerTimeline.IsRunning && mf.timerTimeline.Nodes == mf.timerFiveKNodes
                    && mf.lvTimerChain.Items[0].SubItems[1].Text.StartsWith("17:30")
                    && mf.timerOverlay.ActiveLabel == "5K 提醒", "");
                finalState.ModeName = "常规模式";
                mf.timerAutoNodes.Clear();
                mf.timerFiveKNodes.Clear();
                mf.LayoutTimer();
                mf.chkTimerServerInfo.Checked = true;
                mf.SyncTimerFromServerStatus(true);
                chk("同步悬浮窗附加当前服和剩余局数", mf.chkTimerServerInfo.Enabled
                    && mf.timerOverlay.ServerText.EndsWith(" · 最后一局"), "");
                mf.timerAutoSync = false;
                mf.LayoutTimer();
                mf.chkTimerAdaptiveColor.Checked = mf.chkTimerCard.Checked = mf.chkTimerEventPreview.Checked = true;
                chk("手动计时保留服务器勾选，其他显示选项即时生效", !mf.chkTimerServerInfo.Enabled
                    && mf.chkTimerServerInfo.Checked && mf.timerOverlay.ServerText == ""
                    && mf.timerOverlay.AdaptiveColor && mf.timerOverlay.UseCardStyle && mf.timerOverlay.ShowEventPreview, "");
                mf.chkTimerCard.Checked = false;
                chk("关闭胶囊保留智能调色", mf.timerOverlay.AdaptiveColor && !mf.timerOverlay.UseCardStyle, "");
                mf.chkTimerAdaptiveColor.Checked = mf.chkTimerEventPreview.Checked = false;
                chk("关闭智能调色恢复固定字色", !mf.timerOverlay.AdaptiveColor, "");
                mf.timerAutoSync = true;
                mf.LayoutTimer();
                mf.SyncTimerOverlay(true);
                chk("切回自动计时恢复服务器信息", mf.chkTimerServerInfo.Enabled && mf.timerOverlay.ServerText.Length > 0, "");
                mf.chkTimerServerInfo.Checked = false;
                chk("关闭服务器信息后清空悬浮窗附行", mf.timerOverlay.ServerText == "", "");
                int priorOffset = mf.timerAutoOffsetSec;
                mf.timerAutoOffsetSec = -10;
                finalState.ReceivedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                finalState.RoundPhase = "回合结束"; finalState.RoundTimeLeft = 9;
                mf.SyncTimerFromServerStatus(true);
                chk("重启间隔不套用局内负校准，页面、悬浮窗和摘要一致", mf.countdown.RemainingSeconds > 0
                    && mf.timerOverlay.ActiveLabel == "重启前间隔" && mf.TimerSummary().StartsWith("重启前间隔") && mf.lblTimerState.Text.Contains("重启前间隔"), "");
                finalState.RoundPhase = "核弹倒计时"; finalState.RoundTimeLeft = 51;
                mf.SyncTimerFromServerStatus(true);
                chk("切换阶段后不触发局内时间链", mf.timerOverlay.ActiveLabel == "核弹倒计时" && mf.timerActiveFlash == 0 && mf.countdown.RemainingSeconds > 41, "");
                mf.HandleHotkey(HK_OFFSET_DOWN);
                chk("核弹阶段按键更新悬浮数字和临时提示，不改长期校准", mf.timerOverlay.CalibrationText == "校准 -1 秒"
                    && mf.timerAutoOffsetSec == -10 && mf.countdown.RemainingSeconds == mf.timerOverlay.RemainingSeconds
                    && mf.countdown.RemainingSeconds <= 50 && mf.countdown.RemainingSeconds >= 48, "");
                finalState.RoundPhase = "回合中"; finalState.ModeName = "5K"; finalState.RoundTimeLeft = 0;
                mf.timerAutoOffsetSec = 20;
                mf.SyncTimerFromServerStatus(true); mf.EvaluateCurrentTimeline();
                chk("5K 归零调整外观保留等待结局，正校准不增加时间", mf.countdown.RemainingSeconds == 0 && mf.timerActiveLabel == "5K 等待结局", "");
                mf.timerAutoOffsetSec = priorOffset;
                mf.srvRoundMap.Clear();
                mf.ApplyTimerFollowResult(mf.timerFollowVersion, "", TimerAutoSync.Match.Ambiguous);
                chk("同名歧义清除旧目标、当前服提醒和旧悬浮计时", mf.confirmedFollowAddr == "" && mf.GetTimerAutoTargetAddr() == ""
                    && mf.timerOverlay.WaitingForSync && mf.timerOverlay.ActiveLabel.Contains("多台") && mf.lblTimerState.Text.Contains("手动选服"), "");
                mf.ApplyTimerFollowResult(mf.timerFollowVersion, "");
                chk("找不到昵称时清除旧服时间", mf.GetTimerAutoTargetAddr() == "" && mf.timerOverlay.WaitingForSync
                    && mf.TimerSummary() == "未找到所在服务器", "");
                mf.timerResolvedAutoAddr = "127.0.0.1:27015";
                mf.SetGameNickname("");
                chk("清空昵称后不继续显示以前的跟服结果", mf.NeedsTimerNickname() && mf.timerResolvedAutoAddr.Length == 0, "");
                mf.SwitchNavPage("cross");
                mf.crossPresets = CrosshairPreset.CreateDefaultPresets();
                mf.ApplyCrossPreset(0, true);
                mf.crossPresets[1].Starred = mf.crossPresets[3].Starred = true;
                chk("F5 从普通卡切回首个星标，按顺序循环", mf.SelectNextCrossPreset(true) && mf.activeCrossPresetIdx == 1
                    && mf.SelectNextCrossPreset(true) && mf.activeCrossPresetIdx == 3 && mf.SelectNextCrossPreset(true) && mf.activeCrossPresetIdx == 1, "");
                var editedPreset = mf.crossPresets[1];
                mf.overlay.ScalePct = 150; mf.SaveCrossEdit(mf.crossScale);
                mf.overlay.ScalePct = 200; mf.SaveCrossEdit(mf.crossScale);
                mf.MoveCrossPreset(1, 2);
                mf.ApplyCrossPreset(0, true);
                mf.overlay.ScalePct = 300; mf.SaveCrossEdit();
                mf.ApplyCrossPreset(2, true);
                mf.ReplayCrossEdit(false);
                chk("拖动后各方案独立撤销，连续更改合并", mf.crossPresets[2] == editedPreset && editedPreset.Starred && editedPreset.ScalePct == 100
                    && mf.overlay.ScalePct == 100 && mf.crossPresets[0].ScalePct == 300, "");
                mf.ReplayCrossEdit(true);
                chk("重做恢复最新参数与星标，旧格式默认无星标", mf.overlay.ScalePct == 200 && editedPreset.Starred
                    && !CrosshairPreset.DeserializePresets("old,0,0,2,9,5,2,1,100,0,0,,16711816,100,1")[0].Starred, "");
                mf.RememberCardCopy("first"); mf.RememberCardCopy("second"); mf.RememberCardCopy("first");
                mf.RememberCards = false;
                mf.RememberCardCopy("hidden");
                chk("卡片最近使用去重、排序并遵守暂停记录", mf.RecentCards.Count == 2 && mf.RecentCards[0] == "first" && mf.RecentCards[1] == "second", "");
            }
            finally
            {
                mf.isClosing = true;
                if (mf.tick != null) mf.tick.Stop();
                if (mf.trayIcon != null) mf.trayIcon.Visible = false;
                if (mf.pJoinPanel != null) { try { mf.pJoinPanel.Dispose(); } catch { } }
                if (mf.toast != null) { try { mf.toast.Close(); mf.toast.Dispose(); } catch { } }
                if (mf.overlay != null) { try { mf.overlay.Close(); mf.overlay.Dispose(); } catch { } }
                if (mf.timerOverlay != null) { try { mf.timerOverlay.Close(); mf.timerOverlay.Dispose(); } catch { } }
            }
        }

        chk("OCR 场景分类：区分满人弹窗(modal_full) / 加载插件 / 主菜单 / 弱加载信号",
            OcrService.ClassifyOcrText("Disconnected by SRC_CONREJECT\n服务器已满，已断开连接。") == "modal_full"
            && OcrService.ClassifyOcrText("正在加载插件中... 66%") == "loading_plugin"
            && OcrService.ClassifyOcrText("开始新游戏\n寻找多人游戏") == "menu"
            && OcrService.ClassifyOcrText("Loading map... Sending client info") == "loading",
            "");

        {
            long baseTicks = 1000000000L;
            long freq = System.Diagnostics.Stopwatch.Frequency;
            string probe = "{\"stale\":true,\"fetched_at\":" + (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 20)
                + ",\"servers\":[{\"ip\":\"127.0.0.1\",\"port\":1,\"mode_name\":\"5K\",\"round_time_left\":1080}]}";
            var cached = ServerStatusService.ParseServerStatusJson(probe, baseTicks)["127.0.0.1:1"];
            chk("5K 代理缓存扣减与过期", cached.Is5KMode && cached.IsCachedFallback
                && cached.GetLiveRemainSec(baseTicks) <= 1060 && cached.GetLiveRemainSec(baseTicks) >= 1058
                && cached.GetLiveRemainSec(baseTicks + 71 * freq) == -1, "");
            string roundJson1 = "{\"ok\":true,\"server_time\":1796800000,\"servers\":["
                + "{\"ip\":\"192.0.2.1\",\"port\":27852,\"rounds_left\":7,\"round_time_left\":730,\"round_phase\":\"回合中\",\"updated_at\":1796800000},"
                + "{\"ip\":\"192.0.2.2\",\"port\":27852,\"rounds_left\":3,\"round_time_left\":10,\"round_phase\":\"核弹倒计时\",\"updated_at\":1796800000},"
                + "{\"ip\":\"192.0.2.3\",\"port\":27235,\"rounds_left\":4,\"round_time_left\":1475,\"round_phase\":\"回合中\",\"updated_at\":1796800000},"
                + "{\"ip\":\"192.0.2.4\",\"port\":27076,\"rounds_left\":-1,\"round_time_left\":-1,\"round_phase\":\"空闲\",\"updated_at\":1796800000}"
                + "]}";
            var stMap = new Dictionary<string, ServerRoundState>(StringComparer.OrdinalIgnoreCase);
            var rs1 = ServerStatusService.ParseServerStatusJson(roundJson1, baseTicks);
            ServerStatusService.MergeServerRoundStates(stMap, rs1);
            int bk1, bkNuke, bk5k, bkIdle;
            string c1 = ServerStatusService.FormatRoundCell(stMap["192.0.2.1:27852"], baseTicks, out bk1);
            string cNuke = ServerStatusService.FormatRoundCell(stMap["192.0.2.2:27852"], baseTicks, out bkNuke);
            string c5k = ServerStatusService.FormatRoundCell(stMap["192.0.2.3:27235"], baseTicks, out bk5k);
            string cIdle = ServerStatusService.FormatRoundCell(stMap["192.0.2.4:27076"], baseTicks, out bkIdle);

            // 命中同一份 15s 边缘缓存时不刷新本地 ReceivedTicks 起点
            var rsSame = ServerStatusService.ParseServerStatusJson(roundJson1, baseTicks + freq * 12);
            ServerStatusService.MergeServerRoundStates(stMap, rsSame);
            bool sameCacheKept = (stMap["192.0.2.1:27852"].ReceivedTicks == baseTicks);

            // 服务端新快照更新倒计时 + 超过 90 秒过期回落
            string roundJsonNext = "{\"ok\":true,\"server_time\":1796800020,\"servers\":["
                + "{\"ip\":\"192.0.2.1\",\"port\":27852,\"rounds_left\":7,\"round_time_left\":710,\"round_phase\":\"回合中\",\"updated_at\":1796800020}"
                + "]}";
            ServerStatusService.MergeServerRoundStates(stMap, ServerStatusService.ParseServerStatusJson(roundJsonNext, baseTicks + freq * 20));
            int bkNext;
            string cNext = ServerStatusService.FormatRoundCell(stMap["192.0.2.1:27852"], baseTicks + freq * 25, out bkNext);
            bool staleOk = stMap["192.0.2.1:27852"].GetLiveRemainSec(baseTicks + freq * 120) == -1;

            // 中转站优先 + 中转挂掉自动直连源站 + 双挂汇总报错
            int fbCalls = 0;
            bool usedFb1, usedFb2, usedFb3;
            string fbErr1, fbErr2, fbErr3;
            var fbProxyOk = ServerStatusService.FetchServerStatusWithFallback(delegate(string u)
            {
                fbCalls++;
                if (u == ServerStatusService.SERVER_STATUS_API_URL) return roundJson1;
                throw new Exception("unexpected direct call");
            }, baseTicks, out usedFb1, out fbErr1);

            var fbDirectOk = ServerStatusService.FetchServerStatusWithFallback(delegate(string u)
            {
                if (u == ServerStatusService.SERVER_STATUS_API_URL) throw new WebException("502 Bad Gateway");
                if (u.StartsWith(ServerStatusService.SERVER_STATUS_DIRECT_URL + "?_=", StringComparison.Ordinal)) return roundJsonNext;
                throw new Exception("unexpected url: " + u);
            }, baseTicks, out usedFb2, out fbErr2);

            var fbBothFail = ServerStatusService.FetchServerStatusWithFallback(delegate(string u)
            {
                throw new Exception("down:" + u);
            }, baseTicks, out usedFb3, out fbErr3);

            chk("状态站 JSON 解析：常规/核弹/20+分钟/空闲/缓存不跳表与过期回落",
                c1 == "剩7局 12:10" && bk1 == 1
                && cNuke == "剩3局 核弹00:10" && bkNuke == 2
                && c5k == "剩4局 24:35" && bk5k == 1
                && cIdle == "空闲" && bkIdle == 0
                && sameCacheKept
                && cNext == "剩7局 11:45" && bkNext == 1 && staleOk
                && fbCalls == 1 && fbProxyOk != null && !usedFb1
                && fbDirectOk != null && usedFb2 && fbDirectOk.ContainsKey("192.0.2.1:27852")
                && fbBothFail == null && fbErr3.Contains("proxy=") && fbErr3.Contains("direct=")
                && ServerStatusService.SERVER_STATUS_API_URL == "https://rx-status-proxy-pcqdkjlaby.cn-hangzhou.fcapp.run"
                && ServerStatusService.SERVER_STATUS_DIRECT_URL == "https://neomio.nigigasaki.live/status.php"
                && IsAllowedServerStatusUrl(ServerStatusService.SERVER_STATUS_API_URL, ServerStatusService.SERVER_STATUS_API_URL)
                && !IsAllowedServerStatusUrl(ServerStatusService.SERVER_STATUS_API_URL, "https://rx-status-proxy-pcqdkjlaby.cn-hangzhou.fcapp.run/other")
                && !IsAllowedServerStatusUrl("https://rx-tools.pages.dev/api/server-status", "https://rx-tools.pages.dev/api/server-status")
                && IsAllowedServerStatusUrl(ServerStatusService.SERVER_STATUS_DIRECT_URL, ServerStatusService.SERVER_STATUS_DIRECT_URL + "?_=123")
                && !IsAllowedServerStatusUrl(ServerStatusService.SERVER_STATUS_API_URL, ServerStatusService.SERVER_STATUS_DIRECT_URL)
                && !IsAllowedServerStatusUrl(ServerStatusService.SERVER_STATUS_API_URL, "https://rx-status-proxy-pcqdkjlaby.cn-hangzhou.fcapp.run:8443/")
                && !IsAllowedServerStatusUrl(ServerStatusService.SERVER_STATUS_API_URL, "https://user@rx-status-proxy-pcqdkjlaby.cn-hangzhou.fcapp.run/")
                && !IsAllowedServerStatusUrl("http://neomio.nigigasaki.live/status.php", "http://neomio.nigigasaki.live/status.php")
                && !IsAllowedUpdateUrl(ServerStatusService.SERVER_STATUS_DIRECT_URL, true),
                string.Format("c1={0} nuke={1} 5k={2} idle={3} sc={4} next={5} st={6} fb1={7} fb2={8}",
                    c1, cNuke, c5k, cIdle, sameCacheKept, cNext, staleOk, usedFb1, usedFb2));

            // 自动倒计时与事件预告预留接口自检
            using (var testOv = new CountdownOverlay())
            {
                testOv.ShowEventPreview = false;
                testOv.EventPreviewText = "预告占位";
                testOv.ApplyBoundsAndTopmost();
                int hNoPrev = testOv.Height;
                testOv.ShowEventPreview = true;
                testOv.ApplyBoundsAndTopmost();
                int hWithPrev = testOv.Height;
                string emptyPrev = TimerAutoSync.GetTimerEventPreviewText(0, null);
                var stStd = new ServerRoundState { ModeName = "常规模式", RoundPhase = "回合中" };
                var st5k = new ServerRoundState { ModeName = "5K", RoundPhase = "回合中" };
                var stNuke = new ServerRoundState { ModeName = "常规模式", RoundPhase = "核弹倒计时" };
                string pStd = TimerAutoSync.GetTimerEventPreviewText(715, stStd);
                string pStdOut = TimerAutoSync.GetTimerEventPreviewText(705, stStd);
                string p5k = TimerAutoSync.GetTimerEventPreviewText(760, st5k);
                string pNuke = TimerAutoSync.GetTimerEventPreviewText(110, stNuke);
                chk("自动倒计时与事件预告：常规/5K分支、核弹屏蔽及悬浮窗几何",
                    hWithPrev >= hNoPrev && emptyPrev == ""
                    && pStd == "约40s后触发事件2"
                    && pStdOut == ""
                    && p5k == "约40s后触发事件2"
                    && pNuke == "",
                    string.Format("hNoPrev={0} hWithPrev={1} pStd={2} pStdOut={3} p5k={4} pNuke={5}",
                        hNoPrev, hWithPrev, pStd, pStdOut, p5k, pNuke));
            }

            string[] mockFavs = { "1.1.1.1:27015|一服", "2.2.2.2:27016|二服" };
            TimerAutoSync.Match exact, partial, missing, result;
            string exactHit = TimerAutoSync.FindServerContainingPlayerName("Daus", mockFavs, delegate(string h, int p)
            {
                if (h == "1.1.1.1") return new List<string> { "Dauskwn", "Other" };
                if (h == "2.2.2.2") return new List<string> { "Someone", "daus" };
                return null;
            }, out exact);
            string partHit = TimerAutoSync.FindServerContainingPlayerName("Daus", mockFavs, delegate(string h, int p)
            {
                if (h == "1.1.1.1") return new List<string> { "Dauskwn" };
                return new List<string>();
            }, out partial);
            string missHit = TimerAutoSync.FindServerContainingPlayerName("Nobody", mockFavs, delegate(string h, int p)
            {
                return new List<string> { "Alice", "Bob" };
            }, out missing);
            chk("自动跟随所在服：精确优先匹配、部分匹配兜底与未命中处理",
                exactHit == "2.2.2.2:27016" && partHit == "1.1.1.1:27015" && missHit == "" && exact == TimerAutoSync.Match.Exact
                    && partial == TimerAutoSync.Match.Partial && missing == TimerAutoSync.Match.Missing,
                string.Format("exact={0} part={1} miss={2}", exactHit, partHit, missHit));
            chk("跨服同名或多处部分匹配不按收藏顺序猜服", TimerAutoSync.FindServerContainingPlayerName("A", mockFavs,
                delegate { return new List<string> { "a" }; }, out result) == "" && result == TimerAutoSync.Match.Ambiguous
                && TimerAutoSync.FindServerContainingPlayerName("A", mockFavs, delegate { return new List<string> { "Amy" }; }, out result) == ""
                && result == TimerAutoSync.Match.Ambiguous, "");
            TimerAutoSync.FindServerContainingPlayerName("A", mockFavs, delegate { return null; }, out result);
            chk("玩家列表全部失败和部分无响应均区别于查无此人", result == TimerAutoSync.Match.Unavailable
                && TimerAutoSync.FindServerContainingPlayerName("A", mockFavs, delegate(string h, int p) { return p == 27015 ? null : new List<string>(); }, out result) == ""
                && result == TimerAutoSync.Match.Incomplete, "");
        }
    }
}
