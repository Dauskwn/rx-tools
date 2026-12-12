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
    static void TestJoinAndStatus(Action<string, bool, string> chk, string tmpDir)
    {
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
                mf.favList = new string[] { "127.0.0.1:27015|A|", "127.0.0.1:27016|B|" };
                mf.FillSrvList();
                mf.serverSearch.Text = "27016";
                chk("筛选保留隐藏目标与正确行映射", mf.lvSrv.Items.Count == 1 && mf.lvSrv.Items[0] == mf.serverRows[1]
                    && mf.BuildTargets(3, true) && mf.joinSession.Targets[0].EndsWith(":27015") && mf.lblListHint.Text.Contains("隐藏"), "");
                mf.serverStars.Add("127.0.0.1:27016");
                mf.serverSearch.Clear();
                chk("星标排序不改变查询下标", mf.lvSrv.Items[0] == mf.serverRows[1] && mf.favList[0].Contains("27015"), "");
                mf.navRail.FitWindow(804);
                bool transient = mf.navRail.Collapsed && !mf.navRailCollapsed;
                mf.navRail.FitWindow(1080);
                chk("窄窗口自动收起导航不覆盖用户偏好", transient && !mf.navRail.Collapsed, "");
                mf.timerAutoSync = true;
                mf.SyncTimerFromServerStatus(true);
                mf.UpdateStatusPills();
                chk("缺少昵称时不把手动时间误报为同步结果", mf.lblTimerBig.Text == "--:--" && mf.timerOverlay.WaitingForSync
                    && mf.statusPillBar.Find("timer").Text.Contains("未设置昵称") && mf.timerTimeline.AutoSync
                    && !mf.timerTimeline.IsRunning && mf.btnTimerStart.Text.Contains("填写游戏昵称"), "");
                mf.SetGameNickname("本地示例");
                int beforeSwitch = mf.timerFollowVersion;
                mf.ResetTimerFollow("127.0.0.1:27016");
                mf.ApplyTimerFollowResult(beforeSwitch, "127.0.0.1:27015");
                chk("换服后丢弃上次查询结果", mf.GetTimerAutoTargetAddr() == "127.0.0.1:27016", "");
                mf.ApplyTimerFollowResult(mf.timerFollowVersion, "");
                chk("找不到昵称时清除旧服时间", mf.GetTimerAutoTargetAddr() == "" && mf.timerOverlay.WaitingForSync
                    && mf.TimerSummary() == "未找到所在服务器", "");
                mf.timerResolvedAutoAddr = "127.0.0.1:27015";
                mf.SetGameNickname("");
                chk("清空昵称后不继续显示以前的跟服结果", mf.NeedsTimerNickname() && mf.timerResolvedAutoAddr.Length == 0, "");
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
                + "{\"ip\":\"192.0.2.11\",\"port\":27852,\"rounds_left\":7,\"round_time_left\":730,\"round_phase\":\"回合中\",\"updated_at\":1796800000},"
                + "{\"ip\":\"192.0.2.12\",\"port\":27852,\"rounds_left\":3,\"round_time_left\":10,\"round_phase\":\"核弹倒计时\",\"updated_at\":1796800000},"
                + "{\"ip\":\"192.0.2.13\",\"port\":27235,\"rounds_left\":4,\"round_time_left\":1475,\"round_phase\":\"回合中\",\"updated_at\":1796800000},"
                + "{\"ip\":\"192.0.2.14\",\"port\":27076,\"rounds_left\":-1,\"round_time_left\":-1,\"round_phase\":\"空闲\",\"updated_at\":1796800000}"
                + "]}";
            var stMap = new Dictionary<string, ServerRoundState>(StringComparer.OrdinalIgnoreCase);
            var rs1 = ServerStatusService.ParseServerStatusJson(roundJson1, baseTicks);
            ServerStatusService.MergeServerRoundStates(stMap, rs1);
            int bk1, bkNuke, bk5k, bkIdle;
            string c1 = ServerStatusService.FormatRoundCell(stMap["192.0.2.11:27852"], baseTicks, out bk1);
            string cNuke = ServerStatusService.FormatRoundCell(stMap["192.0.2.12:27852"], baseTicks, out bkNuke);
            string c5k = ServerStatusService.FormatRoundCell(stMap["192.0.2.13:27235"], baseTicks, out bk5k);
            string cIdle = ServerStatusService.FormatRoundCell(stMap["192.0.2.14:27076"], baseTicks, out bkIdle);

            // 命中同一份 15s 边缘缓存时不刷新本地 ReceivedTicks 起点
            var rsSame = ServerStatusService.ParseServerStatusJson(roundJson1, baseTicks + freq * 12);
            ServerStatusService.MergeServerRoundStates(stMap, rsSame);
            bool sameCacheKept = (stMap["192.0.2.11:27852"].ReceivedTicks == baseTicks);

            // 服务端新快照更新倒计时 + 超过 90 秒过期回落
            string roundJsonNext = "{\"ok\":true,\"server_time\":1796800020,\"servers\":["
                + "{\"ip\":\"192.0.2.11\",\"port\":27852,\"rounds_left\":7,\"round_time_left\":710,\"round_phase\":\"回合中\",\"updated_at\":1796800020}"
                + "]}";
            ServerStatusService.MergeServerRoundStates(stMap, ServerStatusService.ParseServerStatusJson(roundJsonNext, baseTicks + freq * 20));
            int bkNext;
            string cNext = ServerStatusService.FormatRoundCell(stMap["192.0.2.11:27852"], baseTicks + freq * 25, out bkNext);
            bool staleOk = stMap["192.0.2.11:27852"].GetLiveRemainSec(baseTicks + freq * 120) == -1;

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
                && fbDirectOk != null && usedFb2 && fbDirectOk.ContainsKey("192.0.2.11:27852")
                && fbBothFail == null && fbErr3.Contains("proxy=") && fbErr3.Contains("direct=")
                && ServerStatusService.SERVER_STATUS_API_URL == "https://rx-tools.pages.dev/api/server-status"
                && ServerStatusService.SERVER_STATUS_DIRECT_URL == "https://neomio.nigigasaki.live/status.php"
                && IsAllowedServerStatusUrl(ServerStatusService.SERVER_STATUS_API_URL, ServerStatusService.SERVER_STATUS_API_URL)
                && IsAllowedServerStatusUrl(ServerStatusService.SERVER_STATUS_DIRECT_URL, ServerStatusService.SERVER_STATUS_DIRECT_URL + "?_=123")
                && !IsAllowedServerStatusUrl(ServerStatusService.SERVER_STATUS_API_URL, ServerStatusService.SERVER_STATUS_DIRECT_URL)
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
            string exactHit = TimerAutoSync.FindServerContainingPlayerName("Daus", mockFavs, delegate(string h, int p)
            {
                if (h == "1.1.1.1") return new List<string> { "Dauskwn", "Other" };
                if (h == "2.2.2.2") return new List<string> { "Someone", "daus" };
                return null;
            });
            string partHit = TimerAutoSync.FindServerContainingPlayerName("Daus", mockFavs, delegate(string h, int p)
            {
                if (h == "1.1.1.1") return new List<string> { "Dauskwn" };
                return new List<string>();
            });
            string missHit = TimerAutoSync.FindServerContainingPlayerName("Nobody", mockFavs, delegate(string h, int p)
            {
                return new List<string> { "Alice", "Bob" };
            });
            chk("自动跟随所在服：精确优先匹配、部分匹配兜底与未命中处理",
                exactHit == "2.2.2.2:27016" && partHit == "1.1.1.1:27015" && missHit == "",
                string.Format("exact={0} part={1} miss={2}", exactHit, partHit, missHit));
        }
    }
}
