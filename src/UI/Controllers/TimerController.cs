using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    readonly TimerService countdown = new TimerService();
    readonly TimerAutoSync.Calibration timerCalibration = new TimerAutoSync.Calibration();

    // ---------- 倒计时与「时间链」核心控制 ----------
    readonly List<string> timerAutoServerAddrs = new List<string>();
    int timerFollowVersion;
    string confirmedFollowAddr = "";
    TimerAutoSync.Match followMatch;

    void ResetTimerFollow(string address)
    {
        timerFollowVersion++;
        confirmedFollowAddr = "";
        followMatch = TimerAutoSync.Match.Pending;
        timerResolvedAutoAddr = address;
        lastTimerAutoScanAt = DateTime.MinValue;
    }

    void RefreshTimerAutoServerCombo()
    {
        if (cmbTimerAutoSrv == null) return;
        bool prevSupp = suppressTimerCtrl;
        suppressTimerCtrl = true;
        try
        {
            var previous = new HashSet<string>(timerAutoServerAddrs, StringComparer.OrdinalIgnoreCase);
            timerAutoServerAddrs.Clear();
            cmbTimerAutoSrv.Items.Clear();

            timerAutoServerAddrs.Add(TIMER_AUTO_FOLLOW_SENTINEL);
            cmbTimerAutoSrv.Items.Add("自动查找我所在的服务器");

            if (string.IsNullOrEmpty(timerAutoServerAddr))
                timerAutoServerAddr = TIMER_AUTO_FOLLOW_SENTINEL;

            int selIdx = string.Equals(timerAutoServerAddr, TIMER_AUTO_FOLLOW_SENTINEL, StringComparison.OrdinalIgnoreCase) ? 0 : -1;
            for (int i = 0; i < favList.Length; i++)
            {
                string[] parts = favList[i].Split('|');
                string addr = parts[0].Trim();
                if (addr.Length == 0) continue;
                string alias = (parts.Length > 1) ? parts[1].Trim() : "";
                string srvName = (i < favName.Length && !string.IsNullOrEmpty(favName[i])) ? favName[i].Trim() : "";
                string disp = alias.Length > 0 ? (alias + " (" + addr + ")") : (srvName.Length > 0 ? (srvName + " (" + addr + ")") : addr);
                timerAutoServerAddrs.Add(addr);
                cmbTimerAutoSrv.Items.Add(disp);
                if (selIdx < 0 && !string.IsNullOrEmpty(timerAutoServerAddr)
                    && string.Equals(addr, timerAutoServerAddr, StringComparison.OrdinalIgnoreCase))
                {
                    selIdx = timerAutoServerAddrs.Count - 1;
                }
            }
            if (selIdx < 0)
            {
                selIdx = 0;
                timerAutoServerAddr = TIMER_AUTO_FOLLOW_SENTINEL;
                ResetTimerFollow("");
            }
            if (timerResolvedAutoAddr.Length > 0 && !timerAutoServerAddrs.Contains(timerResolvedAutoAddr)) ResetTimerFollow("");
            if (!previous.SetEquals(timerAutoServerAddrs))
            {
                timerFollowVersion++;
                lastTimerAutoScanAt = DateTime.MinValue;
            }
            if (selIdx >= 0 && selIdx < cmbTimerAutoSrv.Items.Count)
                cmbTimerAutoSrv.SelectedIndex = selIdx;
            cmbTimerAutoSrv.Enabled = (cmbTimerAutoSrv.Items.Count > 0);
        }
        finally
        {
            suppressTimerCtrl = prevSupp;
        }
    }

    bool IsTimerAutoFollowMode()
    {
        return string.IsNullOrEmpty(timerAutoServerAddr)
            || string.Equals(timerAutoServerAddr, TIMER_AUTO_FOLLOW_SENTINEL, StringComparison.OrdinalIgnoreCase);
    }

    string GetTimerAutoTargetAddr()
    {
        if (IsTimerAutoFollowMode())
        {
            if (!string.IsNullOrEmpty(timerResolvedAutoAddr)) return timerResolvedAutoAddr;
            return "";
        }
        if (!string.IsNullOrEmpty(timerAutoServerAddr)) return timerAutoServerAddr;
        return timerAutoServerAddrs.Count > 1 ? timerAutoServerAddrs[1] : "";
    }

    string GetTimerServerShortLabel(string addr)
    {
        if (string.IsNullOrEmpty(addr)) return "";
        for (int i = 0; i < favList.Length; i++)
        {
            string[] parts = favList[i].Split('|');
            if (parts.Length == 0) continue;
            if (!string.Equals(parts[0].Trim(), addr, StringComparison.OrdinalIgnoreCase)) continue;
            string alias = (parts.Length > 1) ? parts[1].Trim() : "";
            if (alias.Length > 0) return alias;
            if (i < favName.Length && !string.IsNullOrEmpty(favName[i])) return TextFile.Shorten(favName[i].Trim());
            return addr;
        }
        return addr;
    }

    internal static string ServerCaption(string name, ServerRoundState state, long now)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        name = name.Replace('\r', ' ').Replace('\n', ' ').Trim();
        var elements = new System.Globalization.StringInfo(name);
        if (elements.LengthInTextElements > 14) name = elements.SubstringByTextElements(0, 13) + "…";
        if (state == null || !state.Fresh(now) || state.RoundsLeft < 0) return name + " · 剩余局数未知";
        if (state.RoundsLeft == 0)
            return name + (state.RoundPhase == "回合结束" ? " · 最后一局已结束" : " · 最后一局");
        return name + " · 剩 " + state.RoundsLeft + " 局";
    }

    void RefreshTimerAutoFollowServerAsync(bool force)
    {
        if (!timerAutoSync || !IsTimerAutoFollowMode()) return;
        string needle = (mySteamName ?? "").Trim();
        if (needle.Length == 0)
        {
            if (timerAutoSync) UpdateTimerUi();
            return;
        }
        DateTime now = DateTime.Now;
        if (!force && lastTimerAutoScanAt != DateTime.MinValue && (now - lastTimerAutoScanAt).TotalSeconds < 30.0) return;
        if (force && lastTimerAutoScanAt != DateTime.MinValue && (now - lastTimerAutoScanAt).TotalSeconds < 4.0) return;
        if (Interlocked.CompareExchange(ref timerAutoScanBusy, 1, 0) != 0) return;

        lastTimerAutoScanAt = now;
        int version = timerFollowVersion;
        string[] favSnap = (string[])favList.Clone();
        if (favSnap.Length == 0)
        {
            Interlocked.Exchange(ref timerAutoScanBusy, 0);
            ApplyTimerFollowResult(version, "", TimerAutoSync.Match.Empty);
            return;
        }
        ThreadPool.QueueUserWorkItem(delegate
        {
            string foundAddr = "";
            TimerAutoSync.Match match = TimerAutoSync.Match.Unavailable;
            try
            {
                foundAddr = TimerAutoSync.FindServerContainingPlayerName(needle, favSnap, delegate(string host, int port)
                {
                    List<string> names;
                    return ServerQueryService.A2SQueryPlayerNames(host, port, 1500, out names) ? names : null;
                }, out match);
            }
            catch { match = TimerAutoSync.Match.Unavailable; }

            if (isClosing || IsDisposed)
            {
                Interlocked.Exchange(ref timerAutoScanBusy, 0);
                return;
            }

            SafeBeginInvoke(delegate
            {
                Interlocked.Exchange(ref timerAutoScanBusy, 0);
                if (needle == (mySteamName ?? "").Trim()) ApplyTimerFollowResult(version, foundAddr, match);
            });
        });
    }

    void ApplyTimerFollowResult(int version, string foundAddr, TimerAutoSync.Match match = TimerAutoSync.Match.Missing)
    {
        if (version != timerFollowVersion || !timerAutoSync || !IsTimerAutoFollowMode()) return;
        if (!string.IsNullOrEmpty(foundAddr) && !timerAutoServerAddrs.Contains(foundAddr)) return;
        followMatch = match;
        bool changed = timerResolvedAutoAddr != foundAddr;
        timerResolvedAutoAddr = foundAddr ?? "";
        confirmedFollowAddr = timerResolvedAutoAddr;
        SyncTimerFromServerStatus(changed);
    }

    string FollowStatus(bool details)
    {
        if (string.IsNullOrWhiteSpace(mySteamName)) return "未设置昵称";
        if (favList.Length == 0) return "请先添加服务器";
        if (timerAutoScanBusy != 0 || followMatch == TimerAutoSync.Match.Pending) return "正在查找服务器";
        switch (followMatch)
        {
            case TimerAutoSync.Match.Ambiguous: return details ? "多台服务器有匹配昵称，请填写完整昵称或手动选服" : "昵称匹配多台服务器";
            case TimerAutoSync.Match.Unavailable: return details ? "未取得玩家列表，稍后自动重试，也可手动选服" : "玩家列表暂不可用";
            case TimerAutoSync.Match.Incomplete: return details ? "部分服务器未响应，暂未找到昵称，稍后自动重试" : "部分服务器未响应";
            default: return details ? "未在收藏的服务器中找到该昵称" : "未找到所在服务器";
        }
    }

    ServerRoundState GetTimerAutoRoundState()
    {
        string addr = GetTimerAutoTargetAddr();
        if (string.IsNullOrEmpty(addr)) return null;
        ServerRoundState st;
        if (srvRoundMap != null && srvRoundMap.TryGetValue(addr, out st)) return st;
        return null;
    }

    bool HasLiveTime()
    {
        var round = GetTimerAutoRoundState();
        return round != null && round.GetLiveRemainSec(System.Diagnostics.Stopwatch.GetTimestamp()) >= 0;
    }

    bool NeedsTimerNickname()
    {
        return timerAutoSync && IsTimerAutoFollowMode() && GetTimerAutoTargetAddr().Length == 0 && string.IsNullOrWhiteSpace(mySteamName);
    }

    void SetGameNickname(string name)
    {
        name = (name ?? "").Trim();
        if (name == mySteamName) return;
        mySteamName = name;
        ResetTimerFollow("");
        if (timerAutoSync && IsTimerAutoFollowMode()) SyncTimerFromServerStatus(true);
    }

    string TimerSummary()
    {
        string time = CountdownOverlay.FormatMmSs(countdown.RemainingSeconds);
        if (!timerAutoSync)
            return countdown.Running ? (countdown.Paused ? "已暂停 " : "") + time
                : countdown.RemainingSeconds == 0 ? "已结束" : "未启动";
        var round = GetTimerAutoRoundState();
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        string phase = TimerAutoSync.PhaseLabel(round, now);
        if (phase.Length > 0) return (round.IsCachedFallback ? "估算 " : "") + phase + (round.GetLiveRemainSec(now) > 0 ? " " + time : "");
        if (HasLiveTime()) return (round.IsCachedFallback ? "估算 " : "已同步 ") + time;
        if (IsTimerAutoFollowMode() && GetTimerAutoTargetAddr().Length == 0)
            return FollowStatus(false);
        if (timerCalibration.PossibleRestart(now)) return "疑似重启，等待同步";
        return round != null && round.RoundTimeLeft >= 0 ? "暂无最新数据" : "等待同步";
    }

    // 下方编辑器可单独预览另一种模式，实际提醒始终按服务器选择。
    bool editingFiveK;
    List<TimerChainNode> EditorNodes
    {
        get { return !timerAutoSync ? timerNodes : editingFiveK ? timerFiveKNodes : timerAutoNodes; }
    }

    int EditorDuration
    {
        get { return !timerAutoSync ? Math.Max(1, countdown.TotalSeconds)
            : editingFiveK ? TimerAutoSync.FiveKSeconds : TimerAutoSync.NormalSeconds; }
    }

    void SelectChainEditor()
    {
        if (!timerAutoSync) return;
        var state = GetTimerAutoRoundState();
        editingFiveK = chainMode.SelectedIndex == 2 ||
            (chainMode.SelectedIndex == 0 && state != null && state.Is5KMode);
        RefillTimerChainList();
    }

    void SyncTimerFromServerStatus(bool forceUi)
    {
        if (!timerAutoSync) return;
        ServerRoundState st = GetTimerAutoRoundState();
        if (chainMode.SelectedIndex == 0 && editingFiveK != (st != null && st.Is5KMode))
            SelectChainEditor();
        int autoBaseTotal = TimerAutoSync.DurationSeconds(st);
        if (countdown.TotalSeconds != autoBaseTotal)
        {
            countdown.TotalSeconds = autoBaseTotal;
            suppressTimerCtrl = true;
            if (nTimerMin != null) nTimerMin.Value = Math.Max(nTimerMin.Minimum, Math.Min(nTimerMin.Maximum, countdown.TotalSeconds / 60));
            if (nTimerSec != null) nTimerSec.Value = Math.Max(nTimerSec.Minimum, Math.Min(nTimerSec.Maximum, countdown.TotalSeconds % 60));
            suppressTimerCtrl = false;
            forceUi = true;
        }
        long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        bool adjustable = timerCalibration.Observe(GetTimerAutoTargetAddr(), st, nowTicks);
        int liveSec = TimerAutoSync.RemainingSeconds(st, nowTicks, timerAutoOffsetSec);
        if (adjustable) liveSec = Math.Max(0, st.GetLiveRemainSec(nowTicks) + timerCalibration.Offset(timerAutoOffsetSec));
        if (liveSec >= 0) countdown.RemainingSeconds = liveSec;
        EvaluateCurrentTimeline();
        if (timerActiveFlash == 0) { timerFlashDim = false; timerPulseAlpha = 1.0f; }
        SyncTimerOverlay(forceUi);
        UpdateTimerUi();
    }

    void SelectAutoTimerPreset(bool initQuiet)
    {
        timerAutoSync = true;
        countdown.Stop();
        lastTimerAutoUiSec = -1;
        timerAutoPulseEpoch = DateTime.Now;
        SelectChainEditor();
        if (string.IsNullOrEmpty(timerAutoServerAddr))
            timerAutoServerAddr = TIMER_AUTO_FOLLOW_SENTINEL;
        if (IsTimerAutoFollowMode())
            RefreshTimerAutoFollowServerAsync(true);
        SyncTimerFromServerStatus(true);
        RefreshServerStatusAsync(false);
        UpdateTimerButtonsStyle();
        if (!initQuiet) SaveSettings();
    }

    void OnTimerDisplayChanged()
    {
        if (suppressTimerCtrl || suppressSettingsSave) return;
        timerShowEventPreview = chkTimerEventPreview.Checked;
        timerServerInfo = chkTimerServerInfo.Checked;
        timerAdaptiveColor = chkTimerAdaptiveColor.Checked;
        timerUseCard = chkTimerCard.Checked;
        SyncTimerOverlay(true);
        UpdateTimerUi();
        SaveSettings();
    }

    void EvaluateCurrentTimeline()
    {
        var activeNodes = timerNodes;
        if (timerAutoSync)
        {
            var round = GetTimerAutoRoundState();
            activeNodes = round != null && round.Is5KMode ? timerFiveKNodes : timerAutoNodes;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            string phase = TimerAutoSync.PhaseLabel(round, now);
            if (phase.Length > 0 || round == null || round.GetLiveRemainSec(now) < 0)
            {
                timerActiveLabel = phase.Length > 0 ? phase : round == null ? "等待同步" : round.Age(now) > round.ValidForSec ? "暂无最新数据"
                    : string.IsNullOrEmpty(round.RoundPhase) ? "等待同步" : round.RoundPhase;
                if (round == null && IsTimerAutoFollowMode() && GetTimerAutoTargetAddr().Length == 0) timerActiveLabel = FollowStatus(false);
                else if (phase.Length == 0 && timerCalibration.PossibleRestart(now)) timerActiveLabel = "疑似重启，等待同步";
                timerActiveColorIdx = timerColorIdx;
                timerActiveFlash = 0;
                timerFlashDim = false;
                timerPulseAlpha = 1.0f;
                return;
            }
        }
        TimerChainPreset.EvaluateTimeline(activeNodes, countdown.RemainingSeconds, timerColorIdx,
            out timerActiveColorIdx, out timerActiveFlash, out timerActiveLabel);
    }

    void SeekCountdownTo(int targetSec)
    {
        if (timerAutoSync)
        {
            toast.ShowText("自动倒计时模式下时间由状态站实时同步");
            return;
        }
        if (!countdown.Seek(targetSec, TimerService.Now)) return;
        if (countdown.RemainingSeconds == 0)
        {
            timerFlashDim = false;
            timerPulseAlpha = 1.0f;
            UpdateTimerButtonsStyle();
        }

        EvaluateCurrentTimeline();
        SyncTimerOverlay(false);
        UpdateTimerUi();
    }

    void StartOrResetCountdown()
    {
        if (timerAutoSync)
        {
            if (NeedsTimerNickname())
            {
                toast.ShowText("请在倒计时页填写游戏昵称，或手动选择服务器");
                return;
            }
            if (IsTimerAutoFollowMode())
                RefreshTimerAutoFollowServerAsync(true);
            RefreshServerStatusAsync(true);
            SyncTimerFromServerStatus(true);
            if (timerOverlay != null && !timerOverlay.Visible)
            {
                timerOverlay.Visible = true;
                timerOverlay.ApplyBoundsAndTopmost();
            }
            if (timerOverlay != null && timerOverlay.Visible)
                Native.MakeTopmost(timerOverlay.Handle);
            UpdateTimerButtonsStyle();
            toast.ShowText("正在获取服务器的回合时间…");
            return;
        }
        if (countdown.TotalSeconds <= 0)
        {
            toast.ShowText("请先设置大于 0 秒的倒计时时长");
            return;
        }
        countdown.Reset(true, TimerService.Now);
        timerFlashDim = false;

        EvaluateCurrentTimeline();
        if (timerOverlay != null)
        {
            SyncTimerOverlay(true);
            if (!timerOverlay.Visible)
            {
                timerOverlay.Visible = true;
                timerOverlay.ApplyBoundsAndTopmost();
            }
            Native.MakeTopmost(timerOverlay.Handle);
        }
        UpdateTimerButtonsStyle();
        UpdateTimerUi();
        Native.Log("timer start: " + countdown.TotalSeconds + "s, nodes=" + timerNodes.Count);
    }

    void PauseOrResumeCountdown()
    {
        if (!countdown.Running) return;
        countdown.TogglePause(TimerService.Now);
        if (countdown.Paused) timerFlashDim = false;

        EvaluateCurrentTimeline();
        SyncTimerOverlay(false);
        UpdateTimerButtonsStyle();
        UpdateTimerUi();
    }

    void ToggleCountdownOverlay()
    {
        if (timerOverlay == null) return;
        try
        {
            if (timerOverlay.Visible)
            {
                timerOverlay.Visible = false;
                Native.Log("timer overlay hide");
            }
            else
            {
                if (timerAutoSync)
                {
                    if (IsTimerAutoFollowMode())
                        RefreshTimerAutoFollowServerAsync(true);
                    RefreshServerStatusAsync(true);
                    SyncTimerFromServerStatus(true);
                }
                else
                {
                    EvaluateCurrentTimeline();
                    SyncTimerOverlay(true);
                }
                timerOverlay.Visible = true;
                timerOverlay.ApplyBoundsAndTopmost();
                Native.MakeTopmost(timerOverlay.Handle);
                Native.Log("timer overlay show");
            }
        }
        catch (Exception ex) { Native.Log("timer overlay EX: " + ex.Message); }
        UpdateTimerButtonsStyle();
        UpdateTimerUi();
    }

    void SyncTimerOverlay(bool layoutChanged)
    {
        if (timerOverlay == null) return;
        int digits = (countdown.RemainingSeconds >= 6000) ? 6 : 5;
        if (digits != lastTimerDigits)
        {
            lastTimerDigits = digits;
            layoutChanged = true;
        }
        string lbl = timerActiveLabel ?? "";
        if (lbl != lastTimerOverlayLabel)
        {
            lastTimerOverlayLabel = lbl;
            layoutChanged = true;
        }
        var round = timerAutoSync ? GetTimerAutoRoundState() : null;
        bool canPreview = !timerAutoSync || (round != null && round.GetLiveRemainSec(System.Diagnostics.Stopwatch.GetTimestamp()) >= 0);
        string prevTxt = timerShowEventPreview && canPreview ? TimerAutoSync.GetTimerEventPreviewText(countdown.RemainingSeconds, round) : "";
        if (prevTxt != lastTimerPreviewText)
        {
            lastTimerPreviewText = prevTxt;
            layoutChanged = true;
        }
        int effectiveTotal = Math.Max(1, countdown.TotalSeconds);
        if (timerAutoSync && countdown.RemainingSeconds > effectiveTotal) effectiveTotal = countdown.RemainingSeconds;
        timerOverlay.TotalSeconds = effectiveTotal;
        if (timerOverlay.WaitingForSync != !canPreview) layoutChanged = true;
        timerOverlay.WaitingForSync = !canPreview;
        timerOverlay.RemainingSeconds = countdown.RemainingSeconds;
        timerOverlay.ActiveColorIndex = timerActiveColorIdx;
        timerOverlay.FlashDim = timerFlashDim;
        timerOverlay.PulseAlpha = timerPulseAlpha;
        timerOverlay.UseCardStyle = timerUseCard;
        timerOverlay.AdaptiveColor = timerAdaptiveColor;
        timerOverlay.ServerText = timerServerInfo && timerAutoSync
            ? ServerCaption(GetTimerServerShortLabel(GetTimerAutoTargetAddr()), round, System.Diagnostics.Stopwatch.GetTimestamp()) : "";
        timerOverlay.ActiveLabel = lbl;
        timerOverlay.ShowEventPreview = timerShowEventPreview;
        timerOverlay.EventPreviewText = prevTxt;
        long hintNow = System.Diagnostics.Stopwatch.GetTimestamp();
        bool adjustable = timerAutoSync && timerCalibration.Observe(GetTimerAutoTargetAddr(), round, hintNow);
        string calibration = adjustable && hintNow < timerCalibration.HintUntil ? "校准 " + timerCalibration.Offset(timerAutoOffsetSec).ToString("+0;-0;0") + " 秒" : "";
        if (timerOverlay.ReserveCalibration != timerAutoSync) layoutChanged = true;
        timerOverlay.ReserveCalibration = timerAutoSync;
        timerOverlay.CalibrationText = calibration;
        timerOverlay.FontSize = timerFontSize;
        timerOverlay.AnchorIndex = timerAnchorIdx;
        timerOverlay.DisplayDevice = timerScreen;
        timerOverlay.OffsetX = timerOffX;
        timerOverlay.OffsetY = timerOffY;
        if (layoutChanged) timerOverlay.ApplyBoundsAndTopmost();
        timerOverlay.Invalidate();
    }

    void SyncCurrentNodesToActivePreset()
    {
        if (timerAutoSync) return;
        if (activePresetIdx >= 0 && activePresetIdx < timerPresets.Count)
        {
            timerPresets[activePresetIdx].TotalSec = Math.Max(1, countdown.TotalSeconds);
            timerPresets[activePresetIdx].Nodes.Clear();
            for (int i = 0; i < timerNodes.Count; i++)
                timerPresets[activePresetIdx].Nodes.Add(timerNodes[i].Clone());
        }
    }

    void OnTimerDurationEdited()
    {
        if (suppressTimerCtrl || nTimerMin == null || nTimerSec == null) return;
        countdown.TotalSeconds = (int)nTimerMin.Value * 60 + (int)nTimerSec.Value;
        SyncCurrentNodesToActivePreset();
        if (!countdown.Running)
        {
            countdown.Reset(false, TimerService.Now);

            timerFlashDim = false;
            EvaluateCurrentTimeline();
            SyncTimerOverlay(true);
        }
        UpdateTimerButtonsStyle();
        UpdateTimerUi();
        SaveSettings();
    }

    void TickCountdown()
    {
        if (!timerAutoSync && countdown.Running && !countdown.Paused)
        {
            bool secChanged = countdown.Advance(TimerService.Now);
            if (!countdown.Running)
            {
                timerFlashDim = false;
                timerPulseAlpha = 1.0f;
                EvaluateCurrentTimeline();
                SyncTimerOverlay(false);
                UpdateTimerButtonsStyle();
                UpdateTimerUi();
            }
            else
            {
                if (secChanged)
                {
                    EvaluateCurrentTimeline();
                }
                bool wantDim = false;
                float wantPulse = 1.0f;
                if (timerActiveFlash > 0)
                {
                    wantPulse = TimerService.Pulse(timerActiveFlash, countdown.StartedAt, TimerService.Now);

                    wantDim = (wantPulse < 0.55f);
                }
                bool pulseChanged = (Math.Abs(wantPulse - timerPulseAlpha) >= 0.008f) || (wantDim != timerFlashDim);
                if (secChanged || pulseChanged)
                {
                    timerFlashDim = wantDim;
                    timerPulseAlpha = wantPulse;
                }

                if (secChanged)
                {
                    SyncTimerOverlay(false);
                    UpdateTimerUi();
                }
                else if (pulseChanged)
                {
                    if (timerOverlay != null)
                    {
                        timerOverlay.FlashDim = timerFlashDim;
                        timerOverlay.PulseAlpha = timerPulseAlpha;
                        timerOverlay.Invalidate();
                    }
                    UpdateTimerFlashPreview();
                }
            }
        }
        else if (timerAutoSync)
        {
            long secNow = (long)(System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
            bool secChanged = (secNow != lastTimerAutoUiSec);
            if (secChanged)
            {
                lastTimerAutoUiSec = secNow;
                SyncTimerFromServerStatus(false);
            }
            else if (timerActiveFlash > 0)
            {
                float wantPulse = TimerService.Pulse(timerActiveFlash, timerAutoPulseEpoch, DateTime.Now);

                bool wantDim = (wantPulse < 0.55f);
                if (Math.Abs(wantPulse - timerPulseAlpha) >= 0.008f || wantDim != timerFlashDim)
                {
                    timerFlashDim = wantDim;
                    timerPulseAlpha = wantPulse;
                    if (timerOverlay != null)
                    {
                        timerOverlay.FlashDim = timerFlashDim;
                        timerOverlay.PulseAlpha = timerPulseAlpha;
                        timerOverlay.Invalidate();
                    }
                    UpdateTimerFlashPreview();
                }
            }
        }
    }
}
