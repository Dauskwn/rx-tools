using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

public partial class MainForm
{
    readonly JoinSession joinSession = new JoinSession();
    readonly OcrService ocrService = new OcrService();
    int ocrBusy;
    string lastOcrRawScene = "";

    string SingleJoinTarget()
    {
        string selected = SelectedAddr();
        if (selected.Length > 0) return selected;
        string host;
        int port;
        return txtNewIp != null && ServerListService.ParseHostPort(txtNewIp.Text.Trim(), out host, out port)
            ? host + ":" + port : "";
    }

    bool BuildTargets(int mode, bool quiet)
    {
        var nextTargets = new List<string>();
        if (mode == 2 || mode == 3)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (lvSrv != null)
                for (int i = 0; i < serverRows.Count; i++)
                    if (serverRows[i].Checked)
                    {
                        string a = Convert.ToString(serverRows[i].Tag);
                        string h; int p;
                        if (!string.IsNullOrEmpty(a) && ServerListService.ParseHostPort(a, out h, out p))
                        {
                            string norm = h + ":" + p;
                            if (seen.Add(norm)) nextTargets.Add(norm);
                        }
                    }
            if (nextTargets.Count == 0)
            {
                if (!quiet)
                {
                    toast.ShowText(mode == 3
                        ? "自动进服：先在列表里勾选至少一个服务器"
                        : "多服轮询：先在列表里勾选至少一个服务器");
                    Native.Log("start: " + (mode == 3 ? "slotwatch" : "poll") + " but nothing checked");
                }
                return false;
            }
        }
        else
        {
            string a = SingleJoinTarget();
            if (a.Length == 0)
            {
                if (!quiet) toast.ShowText("单一 IP：先在列表里点选一个服务器，或填 IP:端口");
                return false;
            }
            nextTargets.Add(a);
        }
        joinSession.SetTargets(nextTargets);
        if (!quiet)
        {
            string mname = (mode == 3) ? "slotwatch" : (mode == 2 ? "poll" : "one");
            Native.Log("start: mode=" + mname + " targets=" + joinSession.Targets.Count + " first=" + joinSession.Targets[0]);
        }
        return true;
    }

    void SyncActiveTargets()
    {
        if (!joinSession.Active || (!joinSession.Typing && !joinSession.Watching)) return;
        int m = JoinModeIdx;
        if (m == 1 || m == 2 || m == 3)
        {
            if (!BuildTargets(m, true))
            {
                StopActiveJoin("未指定目标服务器，已停止进服任务", "stop: targets empty");
            }
            else if (joinSession.Watching)
            {
                UpdateJoinHint();
                RefreshUi(false);
            }
        }
    }

    // 统一权威停止入口：确保任何原因停止时都还原输入法、还原剪贴板、复位全部状态
    void StopActiveJoin(string toastMsg, string logReason)
    {
        bool wasTyping = joinSession.Typing;
        joinSession.Stop();

        if (wasTyping)
        {
            if (savedLayout != IntPtr.Zero || savedTempLayout != IntPtr.Zero)
            {
                IntPtr gameBack = Native.FindGameWindow();
                Native.RestoreLayout(gameBack, savedLayout, savedTempLayout);
                if (gameBack != IntPtr.Zero && savedLayout != IntPtr.Zero)
                    Native.Log("ime: restored");
                savedLayout = IntPtr.Zero;
                savedTempLayout = IntPtr.Zero;
            }
            RestoreClipboardAfterStop();
        }

        RefreshActiveTargetRowHighlight();
        UpdateJoinHint();
        UpdateStartButton();
        if (!string.IsNullOrEmpty(logReason)) Native.Log(logReason);
        if (!string.IsNullOrEmpty(toastMsg)) toast.ShowText(toastMsg);
        RefreshUi(true);
    }

    // 停止挤服后收尾：剪贴板里如果还是我们写的 connect，就还原成玩家原来的内容（没有就清空）
    void RestoreClipboardAfterStop()
    {
        try
        {
            string cur = "";
            try { if (Clipboard.ContainsText()) cur = Clipboard.GetText(); } catch { }
            bool ours = cur != null && cur.StartsWith("connect ", StringComparison.OrdinalIgnoreCase) && cur.Length < 120;
            if (!ours)
            {
                // 玩家自己复制了新内容，不动它
                return;
            }
            if (!string.IsNullOrEmpty(savedClipboardText))
            {
                if (TrySetClipboardText(savedClipboardText)) Native.Log("clipboard: restored original");
                else { try { Clipboard.Clear(); } catch { } }
            }
            else
            {
                try { Clipboard.Clear(); Native.Log("clipboard: cleared connect residue"); } catch { }
            }
            savedClipboardText = null;
        }
        catch (Exception ex) { Native.Log("clipboard restore EX: " + ex.Message); }
    }

    void ToggleStart()
    {
        if (joinSession.Active || joinSession.Typing)
        {
            StopActiveJoin(joinSession.Watching ? "已停止自动进服" : "已停止古法挤服", "stop: user toggle");
            return;
        }

        int m = JoinModeIdx;
        joinSession.TapOcrFail = 0;
        joinSession.TapOcrAt = DateTime.MinValue;
        lastEnter = DateTime.MinValue;

        if (m == 0)
        {
            joinSession.StartTap();

            UpdateStartButton();
            toast.ShowText("已开启连按回车：请保持游戏在前台并保留满员弹窗，按 " + KeyName(2) + " 可随时停止");
            Native.Log("start: mode=tap");
            RefreshUi(true);
            return;
        }

        if (!BuildTargets(m, false)) return;

        if (m == 3)
        {
            joinSession.StartWatch();

            savedClipboardText = null;

            RefreshActiveTargetRowHighlight();
            UpdateJoinHint();
            UpdateStartButton();
            toast.ShowText("已开始监测 " + joinSession.Targets.Count + " 台服务器，空位足够时将通过 Steam 连接");
            RefreshUi(true);
            TickSlotWatch();
            return;
        }

        savedClipboardText = null;
        try
        {
            if (Clipboard.ContainsText())
            {
                string curClip = Clipboard.GetText();
                if (!string.IsNullOrEmpty(curClip) && !curClip.StartsWith("connect ", StringComparison.OrdinalIgnoreCase))
                    savedClipboardText = curClip;
            }
        }
        catch { }

        joinSession.StartTyping();

        ResetTimerFollow(joinSession.CurrentAddress);
        if (timerAutoSync && IsTimerAutoFollowMode()) SyncTimerFromServerStatus(true);

        IntPtr gw = Native.FindGameWindow();
        if (gw != IntPtr.Zero)
        {
            if (Native.GetForegroundWindow() != gw)
            {
                try
                {
                    if (Native.IsIconic(gw)) Native.ShowWindow(gw, 9);
                    else Native.ShowWindow(gw, 5);
                    Native.SetForegroundWindow(gw);
                }
                catch { }
            }
            savedLayout = Native.SwitchToEnglish(gw, out savedTempLayout);
            Native.Log("ime: switched to english, old=" + savedLayout.ToInt64());
        }
        else
        {
            Native.Log("paste: game window not found at start");
        }

        RefreshActiveTargetRowHighlight();
        UpdateStartButton();
        string what = (joinSession.Targets.Count > 1)
            ? ("正在轮询 " + joinSession.Targets.Count + " 个服")
            : ("正在挤 " + joinSession.Targets[0]);
        toast.ShowText("已开启（打开游戏控制台 ~ 即可自动粘贴），" + what);
        RefreshUi(true);
    }

    int IntervalMs
    {
        get
        {
            if (cmbSpeed == null) return 200;
            switch (cmbSpeed.SelectedIndex)
            {
                case 0: return 100;
                case 1: return 200;
                case 2: return 300;
                case 3: return 500;
                default: return 900;
            }
        }
    }

    void TickSlotWatch()
    {
        if (!joinSession.Active || !joinSession.Watching) return;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        long freq = System.Diagnostics.Stopwatch.Frequency;

        if (joinSession.CooldownUntilTicks > 0)
        {
            if (now >= joinSession.CooldownUntilTicks)
            {
                if (joinSession.OcrHoldSend)
                {
                    if (!joinSession.CooldownExtended)
                    {
                        joinSession.CooldownExtended = true;
                        joinSession.CooldownUntilTicks = now + 20L * freq;
                        joinSession.CooldownUiTicks = now + freq;
                        joinSession.LastEvent = "检测到正在加载/连接，延迟确认中…";
                        Native.Log("slotwatch: holding cooldown +20s during load/connect (scene=" + joinSession.LastOcrScene + ")");
                        UpdateJoinHint();
                        RefreshUi(true);
                        return;
                    }
                    StopActiveJoin("游戏仍在连接或加载，已停止重试", "slotwatch: still loading after cooldown extension -> stop");
                    return;
                }
                if (!joinSession.SawConfirmFail && !string.IsNullOrEmpty(joinSession.OcrBlockedReason))
                {
                    StopActiveJoin(joinSession.OcrBlockedReason + "，已停止重试。若尚未进服，请恢复游戏窗口后重新启动。",
                        "slotwatch: stopped safely at cooldown end (" + joinSession.OcrBlockedReason + ")");
                    return;
                }
                if (joinSession.EndOcrChecks < 2)
                {
                    if (!joinSession.CooldownExtended)
                    {
                        joinSession.CooldownExtended = true;
                        joinSession.CooldownUntilTicks = now + 5L * freq;
                        joinSession.CooldownUiTicks = now + freq;
                        joinSession.LastEvent = "冷却结束前最终识屏确认中 (" + joinSession.EndOcrChecks + "/2)…";
                        Native.Log("slotwatch: waiting for 2 end-of-cooldown OCR checks (" + joinSession.EndOcrChecks + "/2)");
                        UpdateJoinHint();
                        RefreshUi(true);
                        return;
                    }
                    // 即使超 5 秒兜底，若连最后一次有效检查都没做完且未确认失败，宁可停下也不误踢
                    if (!joinSession.SawConfirmFail)
                    {
                        StopActiveJoin("无法确认连接是否失败，已停止重试。请查看游戏画面。", "slotwatch: end-of-cooldown OCR incomplete -> stop safely");
                        return;
                    }
                }

                joinSession.ResumeWatch();

                Native.Log("slotwatch: cooldown finished, resume polling");
                RefreshActiveTargetRowHighlight();
                UpdateJoinHint();
                RefreshUi(true);
            }
            else if (now >= joinSession.CooldownUiTicks)
            {
                joinSession.CooldownUiTicks = now + freq;
                UpdateJoinHint();
                RefreshUi(true);
            }
            return;
        }

        if (now >= joinSession.CooldownUiTicks)
        {
            joinSession.CooldownUiTicks = now + freq;
            UpdateJoinHint();
        }

        if (Interlocked.CompareExchange(ref joinSession.InFlight, 0, 0) == 0 && now >= joinSession.NextPollTicks)
        {
            StartSlotWatchRound();
        }
    }

    void StartSlotWatchRound()
    {
        if (!joinSession.Active || !joinSession.Watching || isClosing) return;
        if (joinSession.Targets == null || joinSession.Targets.Count == 0)
        {
            StopActiveJoin("已取消所有目标，自动进服已停止", "slotwatch: targets empty");
            return;
        }

        string[] snap = joinSession.Targets.ToArray();
        int myGen = Interlocked.CompareExchange(ref joinSession.Generation, 0, 0);
        int pollMs = JoinSession.SlotPollMsFromIndex(slotPollIdx);
        long freq = System.Diagnostics.Stopwatch.Frequency;

        joinSession.Rounds++;
        int bestFree = -1;
        joinSession.NextPollTicks = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(pollMs * (freq / 1000.0));
        Interlocked.Exchange(ref joinSession.InFlight, snap.Length);

        for (int i = 0; i < snap.Length; i++)
        {
            string addr = snap[i];
            string host;
            int port;
            if (!ServerListService.ParseHostPort(addr, out host, out port))
            {
                Interlocked.Decrement(ref joinSession.InFlight);
                continue;
            }

            string alias = "";
            for (int k = 0; k < favList.Length; k++)
            {
                if (string.Equals(ServerListService.AddrOf(favList[k]), addr, StringComparison.OrdinalIgnoreCase))
                {
                    string[] ps = favList[k].Split('|');
                    if (ps.Length > 1) alias = ps[1].Trim();
                    break;
                }
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                string srvName = "", mapName = "";
                int pingMs = -1, players = 0, maxPlayers = 0;
                bool ok = false;
                try
                {
                    ok = ServerQueryService.A2SQuery(host, port, 1600, out srvName, out mapName, out pingMs, out players, out maxPlayers);
                }
                catch { ok = false; }
                SafeBeginInvoke(delegate
                {
                    if (isClosing || IsDisposed || !joinSession.Active || !joinSession.Watching) return;
                    if (myGen != Interlocked.CompareExchange(ref joinSession.Generation, 0, 0)) return;
                    // 启停和计数均在 UI 线程。旧轮次的迟到结果不能扣减新任务的计数。
                    int pending = Interlocked.Decrement(ref joinSession.InFlight);
                    // 请求在途时用户可能已经取消勾选或切换了 VIP 选项。
                    if (joinSession.Targets == null || !joinSession.Targets.Contains(addr)) return;
                    int minFree = JoinSession.SlotMinFreeForVip(slotHasVip == 1);
                    if (ok && maxPlayers > 0) bestFree = Math.Max(bestFree, Math.Max(0, maxPlayers - players));
                    if (ok) joinSession.OkCount++;
                    else joinSession.FailCount++;

                    int fi = -1;
                    for (int k = 0; k < favList.Length; k++)
                    {
                        if (string.Equals(ServerListService.AddrOf(favList[k]), addr, StringComparison.OrdinalIgnoreCase))
                        {
                            fi = k;
                            break;
                        }
                    }
                    if (fi >= 0 && fi < favCount.Length)
                    {
                        favCount[fi] = ok ? players : -1;
                        favMax[fi] = ok ? maxPlayers : 0;
                        if (fi < favMap.Length) favMap[fi] = ok ? (mapName ?? "") : "";
                        if (fi < favPing.Length) favPing[fi] = ok ? pingMs : -1;
                        if (ok && fi < favName.Length && !string.IsNullOrEmpty(srvName)) favName[fi] = srvName;
                        if (ok && CacheSrvName(fi, srvName)) SaveFavs();
                        UpdateSrvRow(fi);
                    }

                    if (ok && JoinSession.IsSlotAvailable(players, maxPlayers, minFree) && joinSession.CooldownUntilTicks <= 0)
                    {
                        if (Interlocked.CompareExchange(ref joinSession.Claimed, 1, 0) == 0)
                        {
                            ExecuteSlotTrigger(addr, alias, players, maxPlayers);
                            return;
                        }
                    }

                    if (pending == 0)
                    {
                        if (bestFree >= 0) lastServerRefresh = DateTime.Now.ToString("HH:mm:ss");
                        if (srvSortCol >= 0 || serverFilter.SelectedIndex >= 3 || serverSearch.TextLength > 0) FilterServers();
                        if (joinSession.CooldownUntilTicks <= 0 && bestFree < minFree)
                            joinSession.LastEvent = bestFree < 0 ? "本轮未取得人数，正在重试"
                                : bestFree == 0 ? "有响应的服务器均已满员"
                                : string.Format("最多剩 {0} 个空位，需至少 {1} 个", bestFree, minFree);
                        UpdateJoinHint();
                    }
                });
            });
        }
    }

    void ExecuteSlotTrigger(string addr, string alias, int players, int maxPlayers)
    {
        string label = string.IsNullOrEmpty(alias) ? addr : (alias + " (" + addr + ")");
        joinSession.CurrentAddress = addr;
        RefreshActiveTargetRowHighlight();
        try { System.Media.SystemSounds.Asterisk.Play(); } catch { }

        bool launched = false;
        string uri = JoinSession.BuildSteamGmodConnectUri(addr);
        if (!string.IsNullOrEmpty(uri))
        {
            try
            {
                using (var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true })) { }
                launched = true;
                Native.Log("slotwatch steam connect -> " + addr + " (" + players + "/" + maxPlayers + ")");
            }
            catch (Exception ex)
            {
                Native.Log("slotwatch steam connect EX: " + ex.Message);
                joinSession.LastEvent = "Steam 拉起失败：" + ex.Message;
                toast.ShowText("无法唤起 Steam 进服：" + ex.Message);
            }
        }

        if (!launched)
        {
            Interlocked.Exchange(ref joinSession.Claimed, 0);
            joinSession.CurrentAddress = "";
            RefreshActiveTargetRowHighlight();
            UpdateJoinHint();
            return;
        }

        ResetTimerFollow(addr);
        if (timerAutoSync && IsTimerAutoFollowMode()) SyncTimerFromServerStatus(true);
        string hitSummary = label + " " + players + "/" + maxPlayers + " [Steam]";
        joinSession.LastEvent = "已触发 " + hitSummary;

        if (slotAfterMode == 0)
        {
            StopActiveJoin("发现空位，已发起进服：" + hitSummary, "slotwatch: triggered once -> " + addr);
        }
        else
        {
            joinSession.BeginCooldown();

            Native.Log("slotwatch: triggered + 35s cooldown -> " + addr);
            toast.ShowText("已请求连接：" + hitSummary + "（35 秒内不会重复连接）");
            UpdateJoinHint();
            RefreshUi(true);
        }
    }

    void TriggerOcrCheckAsync()
    {
        if (Interlocked.CompareExchange(ref ocrBusy, 1, 0) != 0) return;
        joinSession.TapOcrAt = DateTime.Now;
        int generation = joinSession.Generation;
        Task.Run(delegate
        {
            string scene = "fail";
            string lastOcrRaw = "";
            try { scene = ocrService.OcrScene(out lastOcrRaw); }
            catch (Exception ex) { Native.LogWarn("OcrScene", ex); scene = "fail"; }
            finally { Interlocked.Exchange(ref ocrBusy, 0); }

            SafeBeginInvoke(delegate
            {
                if (!joinSession.Active || generation != joinSession.Generation) return;
                if (scene != joinSession.LastOcrScene) { joinSession.LastOcrScene = scene; Native.Log("enter-mode: ocr scene=" + scene); }
                if (scene != lastOcrRawScene && Environment.GetEnvironmentVariable("RX_OCR_DUMP") == "1")
                {
                    lastOcrRawScene = scene;
                    string dump = (lastOcrRaw ?? "").Replace("\r", " ").Replace("\n", " | ");
                    if (dump.Length > 300) dump = dump.Substring(0, 300);
                    Native.Log("ocr dump [" + scene + "] " + dump);
                }
                if (joinSession.Watching && joinSession.CooldownUntilTicks > 0 && joinSession.SlotWatchCooldownRemainSec() <= 6)
                    joinSession.EndOcrChecks++;

                if (scene == "loading_plugin")
                {
                    if (joinSession.Watching)
                    {
                        joinSession.OcrLoadingHits = 0;
                        joinSession.OcrHoldSend = true;
                        joinSession.OcrBlockedReason = "";
                        StopActiveJoin("检测到插件加载画面，已停止重试", "slotwatch: ocr 加载插件 x1 -> joined, stop");
                        return;
                    }
                    // 古法挤服：连续两帧读到才认进服；第一帧就先停止发 Enter，避免误踢。
                    joinSession.OcrLoadingHits++;
                    joinSession.OcrHoldSend = true;
                    joinSession.OcrBlockedReason = "";
                    Native.Log("enter-mode: ocr 加载插件 hit " + joinSession.OcrLoadingHits + "/2 (暂停发送)");
                    if (joinSession.OcrLoadingHits < 2) return;
                    joinSession.OcrLoadingHits = 0;
                    StopActiveJoin("检测到插件加载画面，已停止重试", "enter-mode: ocr 加载插件 x2 -> joined, stop");
                    return;
                }
                if (scene == "loading" || scene == "connecting")
                {
                    joinSession.OcrLoadingHits = 0;
                    if (joinSession.Watching)
                    {
                        joinSession.OcrHoldSend = true;
                        joinSession.OcrBlockedReason = "";
                        joinSession.SawConfirmFail = false;
                        Native.Log("slotwatch: ocr hold cooldown (" + scene + ")");
                    }
                    else
                    {
                        // 弱信号（加载中/Loadingmap…）对暴力挤服不常驻，单帧不暂停
                        Native.Log("enter-mode: ocr weak loading ignored");
                        joinSession.OcrHoldSend = false;
                    }
                    return;
                }
                joinSession.OcrLoadingHits = 0;
                joinSession.OcrHoldSend = false;

                if (joinSession.Watching && (scene == "modal_full" || scene == "menu" || scene == "list"))
                {
                    joinSession.SawConfirmFail = true;
                    joinSession.OcrBlockedReason = "";
                }
                else if (joinSession.Watching && scene == "minimized")
                {
                    joinSession.OcrBlockedReason = "GMod 已最小化，无法后台识屏确认";
                    return;
                }
                else if (joinSession.Watching && scene == "occluded_blank")
                {
                    joinSession.OcrBlockedReason = "捕获到的游戏画面是黑屏";
                    return;
                }

                // menu / list / console / modal_full / other 一律视为"还没进服"，什么都不做
                if (scene == "fail")
                {
                    joinSession.TapOcrFail++;
                    Native.Log("enter-mode: ocr fail " + joinSession.TapOcrFail + "/3");
                    if (joinSession.TapOcrFail >= 3)
                    {
                        joinSession.TapOcrFail = 0;
                        if (joinSession.Watching)
                        {
                            StopActiveJoin("连续三次无法识别游戏画面，已停止重试。请查看游戏窗口。", "slotwatch: ocr unavailable -> stop safely");
                            return;
                        }
                        if (chkOcr != null) chkOcr.Checked = false;
                        SaveSettings();
                        Native.Log("enter-mode: ocr disabled automatically");
                        toast.ShowText("连续三次识别失败，已关闭自动停止。按 " + KeyName(2) + " 手动停止重连。");
                    }
                }
                else joinSession.TapOcrFail = 0;
            });
        });
    }

    void TickActiveJoin()
    {
        if (joinSession.Active)
        {
            if (joinSession.Watching)
            {
                TickSlotWatch();
                // 选用“失败后重试”进入 35 秒冷却时强制启用后台识屏防误踢，不依赖古法模式的独立勾选框
                if (joinSession.CooldownUntilTicks > 0)
                {
                    int cdRem = joinSession.SlotWatchCooldownRemainSec();
                    double ocrInt = (cdRem <= 6 && joinSession.EndOcrChecks < 2) ? 1.5 : 2.0;
                    if ((DateTime.Now - joinSession.TapOcrAt).TotalSeconds >= ocrInt)
                        TriggerOcrCheckAsync();
                }
            }
            else if (!joinSession.Typing)
            {
                if ((DateTime.Now - lastEnter).TotalMilliseconds >= IntervalMs)
                {
                    string fgOld = Native.ForegroundProcess();
                    if (Array.IndexOf(GameProcs, fgOld) >= 0 && Interlocked.CompareExchange(ref pasteBusy, 1, 0) == 0)
                    {
                        lastEnter = DateTime.Now;
                        sent++;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try { Native.PressEnter(); }
                            catch { }
                            finally { Interlocked.Exchange(ref pasteBusy, 0); }
                        });
                    }
                }
            }
            else if (!joinSession.OcrHoldSend && (DateTime.Now - lastEnter).TotalMilliseconds >= IntervalMs)
            {
                string fg = Native.ForegroundProcess();
                if (Array.IndexOf(GameProcs, fg) >= 0)
                {
                    string addr2 = joinSession.NextTarget();
                    if (addr2.Length > 0)
                    {
                        lastEnter = DateTime.Now;

                        if (Interlocked.CompareExchange(ref pasteBusy, 1, 0) == 0)
                        {
                            if (TrySetClipboardText("connect " + addr2))
                            {
                                sent++;
                                Native.Log("paste: connect " + addr2);
                                RefreshActiveTargetRowHighlight();
                                ThreadPool.QueueUserWorkItem(delegate
                                {
                                    try
                                    {
                                        Native.PressCtrlV();
                                        Thread.Sleep(24);
                                        Native.PressEnter();
                                    }
                                    catch { }
                                    finally { Interlocked.Exchange(ref pasteBusy, 0); }
                                });
                            }
                            else
                            {
                                Interlocked.Exchange(ref pasteBusy, 0);
                                Native.Log("paste skip: clipboard locked for " + addr2);
                            }
                        }
                    }
                }
            }

            // 每 2 秒后台异步看一眼画面，判断是不是已经挤进去了（0 毫秒阻塞 UI 线程）
            if (!joinSession.Watching)
            {
                bool ocrOn = (chkOcr == null || chkOcr.Checked);
                if (ocrOn && (DateTime.Now - joinSession.TapOcrAt).TotalSeconds >= 2.0)
                {
                    TriggerOcrCheckAsync();
                }
            }
        }
    }
}
