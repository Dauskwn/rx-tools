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
    int ocrBusy, baselineBusy;
    long clearBaseline, nextBaseline;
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
    readonly object pasteGate = new object();
    void StopActiveJoin(string toastMsg, string logReason)
    {
        bool wasTyping = joinSession.Typing;
        joinSession.Stop();

        if (wasTyping) lock (pasteGate)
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

    string lastPasteText;
    uint lastPasteSequence, pasteStartSequence;

    bool PrepareJoinPaste(string command)
    {
        try
        {
            uint before = Native.GetClipboardSequenceNumber();
            if (before != (lastPasteSequence == 0 ? pasteStartSequence : lastPasteSequence))
            {
                StopActiveJoin("剪贴板已有新内容，已停止自动粘贴", "stop: clipboard changed");
                return false;
            }
            if (lastPasteSequence == 0)
            {
                savedClipboardText = Clipboard.GetText();
                if (string.IsNullOrEmpty(savedClipboardText) && (Clipboard.ContainsImage() || Clipboard.ContainsFileDropList()))
                {
                    StopActiveJoin("剪贴板有图片或文件，请先保存再使用自动粘贴", "stop: non-text clipboard");
                    return false;
                }
                if (before != Native.GetClipboardSequenceNumber()) return false;
            }
            if (lastPasteText == command && lastPasteSequence != 0)
                return JoinSession.OwnsPaste(command, lastPasteSequence, Clipboard.GetText(), Native.GetClipboardSequenceNumber());
            Clipboard.SetDataObject(command, true, 0, 0);
            lastPasteText = command;
            lastPasteSequence = Native.GetClipboardSequenceNumber();
            return JoinSession.OwnsPaste(command, lastPasteSequence, Clipboard.GetText(), Native.GetClipboardSequenceNumber());
        }
        catch (Exception) { return false; }
    }

    // 只认本次实际写入的那一份，玩家后来复制的相同命令也要保留。
    void RestoreClipboardAfterStop()
    {
        try
        {
            if (lastPasteSequence == 0 || lastPasteSequence != Native.GetClipboardSequenceNumber()) return;
            if (!JoinSession.OwnsPaste(lastPasteText, lastPasteSequence, Clipboard.GetText(), Native.GetClipboardSequenceNumber())) return;
            if (!string.IsNullOrEmpty(savedClipboardText))
            {
                Clipboard.SetDataObject(savedClipboardText, true, 0, 0);
                Native.Log("clipboard: restored original");
            }
            else
            {
                try { Clipboard.Clear(); Native.Log("clipboard: cleared connect residue"); } catch { }
            }
        }
        catch (Exception ex) { Native.Log("clipboard restore EX: " + ex.Message); }
        finally { savedClipboardText = lastPasteText = null; lastPasteSequence = 0; }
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

        if (m != 0 && !BuildTargets(m, false)) return;
        try
        {
            if (!joinSession.TryReserveJoin(@"Local\RXToolbox_ActiveJoin"))
            {
                toast.ShowText("另一个工具箱正在挤服，请先停止那边的进服任务");
                return;
            }
        }
        catch (Exception ex)
        {
            Native.LogWarn("join reservation", ex);
            toast.ShowText("无法确认其他实例的挤服状态，本次未启动");
            return;
        }

        if (m == 0)
        {
            joinSession.StartTap();

            UpdateStartButton();
            toast.ShowText("已开启连按回车：请保持游戏在前台并保留满员弹窗，" + JoinStopHint());
            Native.Log("start: mode=tap");
            RefreshUi(true);
            return;
        }

        if (m == 3)
        {
            clearBaseline = nextBaseline = 0;
            joinSession.StartWatch();
            foreach (var watch in lastRoundWatches.Values) watch.ResetQueries();
            if (joinAlerts.Wait) RefreshServerStatusAsync(false);

            savedClipboardText = null;

            RefreshActiveTargetRowHighlight();
            UpdateJoinHint();
            UpdateStartButton();
            toast.ShowText("已开始监测 " + joinSession.Targets.Count + " 台服务器，空位足够时将通过 Steam 连接");
            RefreshUi(true);
            TickSlotWatch();
            return;
        }

        savedClipboardText = lastPasteText = null;
        lastPasteSequence = 0;
        pasteStartSequence = Native.GetClipboardSequenceNumber();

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

    void PollJoinRoster(long now, long freq)
    {
        if (now < joinSession.NextRosterTicks) return;
        string address = joinSession.CurrentAddress;
        string nickname = joinSession.AttemptName;
        long attempt = joinSession.AttemptTicks;
        int generation = joinSession.Generation;
        joinSession.NextRosterTicks = long.MaxValue;
        Task.Run(delegate
        {
            var result = JoinSession.Roster.Unknown;
            try { result = ServerQueryService.QueryJoinRoster(address, nickname); }
            catch (Exception ex) { Native.LogWarn("QueryJoinRoster", ex); }
            SafeBeginInvoke(delegate
            {
                long received = System.Diagnostics.Stopwatch.GetTimestamp();
                if (!joinSession.Active || !joinSession.Watching || !joinSession.RosterGuard
                    || generation != joinSession.Generation || attempt != joinSession.AttemptTicks
                    || address != joinSession.CurrentAddress || received >= joinSession.CooldownUntilTicks) return;
                joinSession.NextRosterTicks = received + 8L * freq;
                if (received - now > 6L * freq || nickname != (mySteamName ?? "").Trim())
                    result = JoinSession.Roster.Unknown;
                joinSession.ObserveRoster(result, received);
                Native.Log("slotwatch: roster=" + result + " streak=" + joinSession.RosterHits);
                joinSession.LastEvent = result == JoinSession.Roster.Loading ? "有玩家可能仍在加载"
                    : result == JoinSession.Roster.PossibleSelf ? "有匹配昵称，暂停重试"
                    : result == JoinSession.Roster.NotFull ? "服务器未满，继续观察"
                    : result == JoinSession.Roster.Unknown ? "名单无法核实，继续观察"
                    : joinSession.RosterHits == 0 ? "游戏状态待确认"
                    : "完整满员名单未找到自己 " + joinSession.RosterHits + "/3";
                UpdateJoinHint();
                RefreshUi(true);
            });
        });
    }

    void TickSlotWatch()
    {
        if (!joinSession.Active || !joinSession.Watching) return;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        long freq = System.Diagnostics.Stopwatch.Frequency;

        if (joinSession.CooldownUntilTicks > 0)
        {
            if (joinSession.RosterGuard && now < joinSession.CooldownUntilTicks)
                PollJoinRoster(now, freq);
            if (now >= joinSession.CooldownUntilTicks)
            {
                if (joinSession.RosterGuard)
                {
                    StopActiveJoin("三分钟内未确认进服失败，已停止重试", "slotwatch: roster timeout, stop safely");
                    return;
                }
                if ((joinSession.OcrHoldSend || joinSession.EndOcrChecks < 2 || !joinSession.SawConfirmFail)
                    && joinSession.AttemptName.Length > 0 && joinSession.AttemptName == (mySteamName ?? "").Trim()
                    && now < joinSession.AttemptTicks + 180L * freq)
                {
                    joinSession.RosterGuard = true;
                    joinSession.CooldownUntilTicks = joinSession.AttemptTicks + 180L * freq;
                    joinSession.LastEvent = "识屏未确认，核对目标服名单";
                    Native.Log("slotwatch: checking roster during uncertain cooldown");
                    PollJoinRoster(now, freq);
                    UpdateJoinHint();
                    RefreshUi(true);
                    return;
                }
                if (joinSession.OcrHoldSend)
                {
                    if (!joinSession.CooldownExtended)
                    {
                        joinSession.CooldownExtended = true;
                        joinSession.CooldownUntilTicks = now + 20L * freq;
                        joinSession.CooldownUiTicks = now + freq;
                        joinSession.LastEvent = joinSession.HoldText + "，延长观察 20 秒…";
                        Native.Log("slotwatch: holding cooldown +20s during load/connect (scene=" + joinSession.LastOcrScene + ")");
                        UpdateJoinHint();
                        RefreshUi(true);
                        return;
                    }
                    StopActiveJoin(joinSession.OcrBlockedReason == JoinSession.Unresponsive
                        ? "游戏曾无响应，无法确认进服状态，已停止重试以防重复连接"
                        : "游戏仍在连接或加载，已停止重试", "slotwatch: protected stop after extension, scene=" + joinSession.LastOcrScene);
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
                    StopActiveJoin("无法确认连接是否失败，已停止重试。请查看游戏画面。", "slotwatch: end-of-cooldown OCR incomplete -> stop safely");
                    return;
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

    JoinAlerts joinAlerts = new JoinAlerts();
    readonly Dictionary<string, LastRoundWatch> lastRoundWatches = new Dictionary<string, LastRoundWatch>(StringComparer.OrdinalIgnoreCase);

    LastRoundWatch WatchFor(string address)
    {
        LastRoundWatch watch;
        if (!lastRoundWatches.TryGetValue(address, out watch)) lastRoundWatches[address] = watch = new LastRoundWatch();
        return watch;
    }

    bool IsLastRound(string addr)
    {
        ServerRoundState state;
        return srvRoundMap.TryGetValue(addr, out state) && state.RoundsLeft == 0 && state.Fresh(System.Diagnostics.Stopwatch.GetTimestamp());
    }

    bool HoldLastRound(string addr)
    {
        ServerRoundState state;
        return joinAlerts.Wait && srvRoundMap.TryGetValue(addr, out state)
            && WatchFor(addr).Hold(state, System.Diagnostics.Stopwatch.GetTimestamp(), joinAlerts);
    }

    void TickLastRoundAlerts()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        var starts = new List<string>();
        var ends = new List<string>();
        string target = null;
        foreach (ListViewItem row in serverRows)
        {
            string addr = (string)row.Tag;
            ServerRoundState state;
            if (!srvRoundMap.TryGetValue(addr, out state)) continue;
            bool selected = joinAlerts.Scope == 0 ? serverStars.Contains(addr) : joinAlerts.Scope == 1 ? row.Checked
                : joinAlerts.Scope == 3;
            int notice = WatchFor(addr).Notice(state, now, joinAlerts, selected);
            if (notice == 0) continue;
            if (target == null || (notice != 1 && ends.Count == 0)) target = addr;
            string label = GetTimerServerShortLabel(addr);
            if (label.Length > 20) label = label.Substring(0, 19) + "…";
            if (notice == 1) starts.Add(label);
            else ends.Add(label + "（" + TimeSpan.FromSeconds(state.GetLiveRemainSec(now)).ToString(@"mm\:ss") + "）");
        }
        if (starts.Count + ends.Count == 0) return;
        Func<List<string>, string> names = delegate(List<string> list) {
            return list.Count <= 2 ? string.Join("、", list) : list[0] + " 等 " + list.Count + " 台";
        };
        var messages = new List<string>();
        if (ends.Count > 0) messages.Add("最后一局倒计时：" + names(ends));
        if (starts.Count > 0) messages.Add(names(starts) + " 已进入最后一局");
        if (joinAlerts.Desktop) ShowRoundPopup(string.Join(" · ", messages), target);
        else toast.ShowText(string.Join(" · ", messages));
        JoinAlerts.Play(paths.Root, joinAlerts.RoundSound, true);
    }

    void SampleJoinBaseline(int generation, long now)
    {
        if (slotAfterMode == 0 || now < nextBaseline || Interlocked.CompareExchange(ref baselineBusy,1,0) != 0) return;
        nextBaseline = now + 5L * System.Diagnostics.Stopwatch.Frequency;
        long previousAttempt = joinSession.AttemptTicks;
        Task.Run(delegate
        {
            bool clear = false;
            try { clear = OcrService.CaptureClearBaseline(); }
            catch (Exception ex) { Native.LogWarn("join baseline",ex); }
            finally { Interlocked.Exchange(ref baselineBusy,0); }
            SafeBeginInvoke(delegate
            {
                if (generation == joinSession.Generation && joinSession.Watching && joinSession.CooldownUntilTicks == 0
                    && previousAttempt == joinSession.AttemptTicks) clearBaseline = clear ? now : 0;
            });
        });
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
        int targetVersion = joinSession.TargetVersion;
        int myGen = Interlocked.CompareExchange(ref joinSession.Generation, 0, 0);
        int pollMs = JoinSession.SlotPollMsFromIndex(slotPollIdx);
        long freq = System.Diagnostics.Stopwatch.Frequency;

        SampleJoinBaseline(myGen, System.Diagnostics.Stopwatch.GetTimestamp());
        joinSession.Rounds++;
        int bestFree = -1;
        string bestAddress = "";
        long earliestRetry = 0;
        int held = 0, syncing = 0, unknown = 0, overtime = 0;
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
                    if (ok && players >= 0 && maxPlayers > 0 && players <= maxPlayers && maxPlayers - players > bestFree)
                    {
                        bestFree = maxPlayers - players;
                        bestAddress = addr;
                    }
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

                    bool awaiting = false;
                    if (joinAlerts.Wait)
                    {
                        ServerRoundState state;
                        srvRoundMap.TryGetValue(addr, out state);
                        long now = System.Diagnostics.Stopwatch.GetTimestamp();
                        WatchFor(addr).ObserveQuery(state, now, ok && maxPlayers > 0);
                        if (state == null || !state.Fresh(now) || state.RoundsLeft < 0)
                        {
                            awaiting = srvStatusBusy != 0 && now - joinSession.StartedTicks < 8L * freq;
                            if (awaiting) syncing++; else unknown++;
                        }
                    }
                    if (HoldLastRound(addr))
                    {
                        held++;
                        if (srvRoundMap[addr].WaitingForOutcome(System.Diagnostics.Stopwatch.GetTimestamp())) overtime++;
                    }
                    else if (!awaiting && ok && JoinSession.IsSlotAvailable(players, maxPlayers, minFree) && joinSession.CooldownUntilTicks <= 0)
                    {
                        long retry = joinSession.RetryDeadline(addr);
                        if (retry > System.Diagnostics.Stopwatch.GetTimestamp())
                            earliestRetry = earliestRetry == 0 ? retry : Math.Min(earliestRetry, retry);
                        else if (Interlocked.CompareExchange(ref joinSession.Claimed, 1, 0) == 0)
                        {
                            ExecuteSlotTrigger(addr, alias, players, maxPlayers);
                            return;
                        }
                    }

                    if (pending == 0)
                    {
                        if (targetVersion != joinSession.TargetVersion) return;
                        if (joinSession.CooldownUntilTicks <= 0)
                            joinSession.SetWatchResult(joinSession.Targets.Count, held, overtime, syncing, bestFree, minFree, earliestRetry);
                        if (bestFree >= 0) lastServerRefresh = DateTime.Now.ToString("HH:mm:ss");
                        if (srvSortCol >= 0 || serverFilter.SelectedIndex >= 3 || serverSearch.TextLength > 0) FilterServers();
                        if (joinSession.CooldownUntilTicks <= 0 && earliestRetry != 0)
                            joinSession.LastEvent = "有空位，继续监测";
                        else if (joinSession.CooldownUntilTicks <= 0 && syncing > 0)
                            joinSession.LastEvent = "正在确认 " + syncing + " 台服务器的回合状态…";
                        else if (joinSession.CooldownUntilTicks <= 0 && held > 0)
                            joinSession.LastEvent = (overtime == held ? held + " 台 5K 计时归零，等待结局" : held + " 台处于最后一局尾声，暂缓连接") + (held < snap.Length ? " · 其余继续监测" : "");
                        else if (joinSession.CooldownUntilTicks <= 0 && bestFree < minFree)
                            joinSession.LastEvent = bestFree < 0 ? "本轮未取得人数，正在重试"
                                : bestFree == 0 ? "有响应的服务器均已满员"
                                : GetTimerServerShortLabel(bestAddress) + " · 还差 " + (minFree-bestFree) + " 个空位（预留位）";
                        if (unknown > 0 && joinSession.CooldownUntilTicks <= 0 && bestFree < minFree)
                            joinSession.LastEvent += " · " + unknown + " 台回合未知，按空位判断";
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

        JoinAlerts.Play(paths.Root, joinAlerts.ConnectSound, false);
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
            joinSession.BeginCooldown(mySteamName, clearBaseline);
            clearBaseline = nextBaseline = 0;
            TriggerOcrCheckAsync(true); // 先捕捉短暂的连接进度，再识别弹窗

            Native.Log("slotwatch: triggered + 35s cooldown -> " + addr);
            toast.ShowText("已请求连接：" + hitSummary + "（同服保护 30 秒）");
            UpdateJoinHint();
            RefreshUi(true);
        }
    }

    void TriggerOcrCheckAsync(bool probeProgress = false)
    {
        int generation = joinSession.Generation;
        long attempt = joinSession.AttemptTicks;
        if (Interlocked.CompareExchange(ref ocrBusy, 1, 0) != 0)
        {
            // 上一轮 OCR 仍在运行时，独立抓取短暂进度条，不共享识别引擎。
            if (probeProgress) Task.Run(delegate
            {
                try
                {
                    if (!OcrService.ProbeConnectProgress(attempt)) return;
                    long observed = System.Diagnostics.Stopwatch.GetTimestamp();
                    SafeBeginInvoke(delegate
                    {
                        if (joinSession.Generation == generation && joinSession.AttemptTicks == attempt)
                            joinSession.ObserveDialog("clear", observed);
                    });
                }
                catch (Exception ex) { Native.LogWarn("JoinProgress", ex); }
            });
            return;
        }
        joinSession.TapOcrAt = DateTime.Now;
        Task.Run(delegate
        {
            string scene = "fail";
            string lastOcrRaw = "";
            long sample = System.Diagnostics.Stopwatch.GetTimestamp();
            string dialog = "unknown";
            bool sawProgress = false;
            try
            {
                if (probeProgress) sawProgress = OcrService.ProbeConnectProgress(attempt);
                sample = System.Diagnostics.Stopwatch.GetTimestamp();
                scene = ocrService.OcrScene(out lastOcrRaw, out dialog);
            }
            catch (Exception ex) { Native.LogWarn("OcrScene", ex); scene = "fail"; dialog = "unknown"; }
            finally { Interlocked.Exchange(ref ocrBusy, 0); }

            SafeBeginInvoke(delegate
            {
                if (!joinSession.Active || generation != joinSession.Generation || (!joinSession.Watching && chkOcr != null && !chkOcr.Checked)) return;
                if (joinSession.Watching && (attempt != joinSession.AttemptTicks || joinSession.CooldownUntilTicks == 0)) return;
                if (sawProgress && joinSession.Watching)
                {
                    joinSession.ObserveDialog("clear", sample);
                    Native.Log("slotwatch: observed connection progress before OCR");
                }
                if (scene != joinSession.LastOcrScene) { joinSession.LastOcrScene = scene; Native.Log("enter-mode: ocr scene=" + scene + " dialog=" + dialog); }
                if (scene != lastOcrRawScene && Environment.GetEnvironmentVariable("RX_OCR_DUMP") == "1")
                {
                    lastOcrRawScene = scene;
                    string dump = (lastOcrRaw ?? "").Replace("\r", " ").Replace("\n", " | ");
                    if (dump.Length > 300) dump = dump.Substring(0, 300);
                    Native.Log("ocr dump [" + scene + "] " + dump);
                }
                if (joinSession.Watching)
                {
                    if (joinSession.RecordScene(scene, sample, dialog))
                    {
                        StopActiveJoin("GMod 持续无响应，推测正在进服，已停止重试",
                            "slotwatch: consecutive hung frames, probable loading -> stop retry");
                        return;
                    }
                    if (scene != "fail") joinSession.TapOcrFail = 0;
                    if (scene == "nogame") joinSession.OcrBlockedReason = "未找到游戏窗口";
                }

                if (joinSession.Watching && scene == "modal_blocked")
                {
                    joinSession.OcrHoldSend = true;
                    joinSession.SawConfirmFail = false;
                    if (joinSession.ObserveDialog(dialog, sample))
                        StopActiveJoin("已停止重试：" + dialog.Substring("blocked:".Length),
                            "slotwatch: confirmed " + dialog);
                    return;
                }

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
                    if (joinSession.Watching) joinSession.ObserveDialog(dialog, sample);
                    joinSession.OcrLoadingHits = 0;
                    if (joinSession.Watching)
                    {
                        joinSession.OcrHoldSend = true;
                        joinSession.OcrBlockedReason = "";
                        joinSession.SawConfirmFail = false;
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
                // 第三次名单确认后再取一帧，避免抢在正在处理的加载画面之前恢复。
                bool rosterRetry = joinSession.Watching && joinSession.ConfirmRosterRetry(sample)
                    && joinSession.AttemptName == (mySteamName ?? "").Trim();
                if (rosterRetry || (joinSession.Watching && joinSession.ObserveDialog(dialog, sample)))
                {
                    joinSession.ResumeWatch();
                    joinSession.LastEvent = rosterRetry ? "连续三次满员且未找到自己，恢复等待空位"
                        : dialog == "restart" ? "服务器提示重启，继续监测空位"
                        : dialog == "disconnect" ? "连接已断开，继续监测空位"
                        : dialog == "failed" ? "连接失败，恢复监测服务器状态" : "已确认满员，恢复监测（同服保护 30 秒）";
                    toast.ShowText(joinSession.LastEvent);
                    Native.Log(rosterRetry ? "slotwatch: roster confirmed, resume polling"
                        : "slotwatch: fresh " + dialog + " dialog confirmed twice, resume polling");
                    RefreshActiveTargetRowHighlight();
                    UpdateJoinHint();
                    RefreshUi(true);
                    return;
                }

                // 先交给双帧确认，单帧弹窗及空白帧都不能解除已有保护。
                if (joinSession.HoldUncertain(scene)) return;
                joinSession.OcrHoldSend = false;
                if (joinSession.Watching && (JoinSession.IsRetryDialog(dialog) || scene == "menu" || scene == "list"))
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

                // 识别失败不能当作连接失败。
                if (scene == "fail")
                {
                    joinSession.TapOcrFail++;
                    Native.Log("enter-mode: ocr fail " + joinSession.TapOcrFail + "/3");
                    if (joinSession.TapOcrFail >= 3)
                    {
                        joinSession.TapOcrFail = 0;
                        if (joinSession.Watching)
                        {
                            if (joinSession.AttemptName.Length > 0)
                            {
                                joinSession.OcrBlockedReason = "暂时无法识别画面";
                                return;
                            }
                            StopActiveJoin("连续三次无法识别游戏画面，已停止重试。请查看游戏窗口。", "slotwatch: ocr unavailable -> stop safely");
                            return;
                        }
                        if (chkOcr != null) chkOcr.Checked = false;
                        SaveSettings();
                        Native.Log("enter-mode: ocr disabled automatically");
                        toast.ShowText("连续三次识别失败，已关闭自动停止。" + JoinStopHint());
                    }
                }
                else joinSession.TapOcrFail = 0;
            });
        });
    }

    Action pasteCompleted;
    void TickActiveJoin()
    {
        Action complete=Interlocked.Exchange(ref pasteCompleted,null);
        if (complete!=null)
        {
            Interlocked.Exchange(ref pasteBusy,0);
            complete();
        }
        if (joinSession.Active)
        {
            if (joinSession.Watching)
            {
                TickSlotWatch();
                // 选用“失败后重试”进入 35 秒冷却时强制启用后台识屏防误踢，不依赖古法模式的独立勾选框
                if (joinSession.CooldownUntilTicks > 0)
                {
                    int interval = joinSession.WatchOcrIntervalMs(System.Diagnostics.Stopwatch.GetTimestamp());
                    if ((DateTime.Now - joinSession.TapOcrAt).TotalMilliseconds >= interval)
                        TriggerOcrCheckAsync();
                }
            }
            else if (!joinSession.Typing)
            {
                if (!joinSession.OcrHoldSend && (DateTime.Now - lastEnter).TotalMilliseconds >= IntervalMs)
                {
                    IntPtr game = Native.GetForegroundWindow();
                    int generation = joinSession.Generation;
                    string fgOld = Native.ForegroundProcess();
                    if (Native.IsGmodProcess(fgOld) && game == Native.GetForegroundWindow() && Interlocked.CompareExchange(ref pasteBusy, 1, 0) == 0)
                    {
                        lastEnter = DateTime.Now;
                        sent++;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try { if (joinSession.CanSend(generation, game, Native.GetForegroundWindow())) Native.PressEnter(); }
                            catch { }
                            finally { Interlocked.Exchange(ref pasteBusy, 0); }
                        });
                    }
                }
            }
            else if (!joinSession.OcrHoldSend && (DateTime.Now - lastEnter).TotalMilliseconds >= IntervalMs)
            {
                IntPtr game = Native.GetForegroundWindow();
                int generation = joinSession.Generation;
                string fg = Native.ForegroundProcess();
                if (Native.IsGmodProcess(fg) && game == Native.GetForegroundWindow())
                {
                    string addr2 = joinSession.PeekTarget();
                    if (addr2.Length > 0)
                    {
                        lastEnter = DateTime.Now;

                        if (Interlocked.CompareExchange(ref pasteBusy, 1, 0) == 0)
                        {
                            string command = "connect " + addr2;
                            if (PrepareJoinPaste(command))
                            {
                                int version=joinSession.TargetVersion;
                                uint sequence = lastPasteSequence;
                                ThreadPool.QueueUserWorkItem(delegate
                                {
                                    bool queued=false;
                                    try
                                    {
                                        // Stop 先使会话失效，再等按键完成后恢复剪贴板与输入法。
                                        lock (pasteGate)
                                        {
                                            if (!joinSession.CanSend(generation, game, Native.GetForegroundWindow()) || Native.GetClipboardSequenceNumber() != sequence) return;
                                            Native.PressCtrlV();
                                            Thread.Sleep(24);
                                            if (!joinSession.CanSend(generation, game, Native.GetForegroundWindow()) || Native.GetClipboardSequenceNumber()!=sequence) return;
                                            Native.PressEnter();
                                        }
                                        // 由下一次 UI Tick 提交轮询位置，取消或更换目标后丢弃旧结果。
                                        Action commit=new Action(delegate
                                        {
                                            if (generation!=joinSession.Generation || version!=joinSession.TargetVersion || !joinSession.Typing) return;
                                            joinSession.NextTarget();
                                            sent++;
                                            Native.Log("paste: connect "+addr2);
                                            RefreshActiveTargetRowHighlight();
                                        });
                                        queued=true;
                                        Interlocked.Exchange(ref pasteCompleted,commit);
                                    }
                                    catch { }
                                    finally { if (!queued) Interlocked.Exchange(ref pasteBusy, 0); }
                                });
                            }
                            else
                            {
                                Interlocked.Exchange(ref pasteBusy, 0);
                                Native.Log("paste skipped: clipboard unavailable or changed");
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
