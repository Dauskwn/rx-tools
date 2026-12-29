using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

internal sealed class JoinSession
{
    // 同一 Windows 会话内的管理版、玩家版和 DEV 共用。进程退出时系统自动关闭句柄。
    EventWaitHandle joinLease;
    internal bool TryReserveJoin(string name)
    {
        if (joinLease != null) return false;
        bool created;
        var handle = new EventWaitHandle(false, EventResetMode.ManualReset, name, out created);
        if (!created) { handle.Dispose(); return false; }
        joinLease = handle;
        return true;
    }

    internal bool Active { get; private set; }
    internal bool Typing { get; private set; }
    internal bool Watching { get; private set; }
    internal bool SawConfirmFail = false;
    internal bool CooldownExtended = false;
    internal int EndOcrChecks = 0;
    internal const string Unresponsive = "游戏暂时无响应";
    internal string HoldText { get { return OcrBlockedReason == Unresponsive ? "等待游戏响应" : "确认加载中"; } }

    // 无响应期间前台截图可能是旧帧，空白或未知画面不能解除保护。
    internal bool HoldUncertain(string scene)
    {
        if (!Watching) return false;
        if (scene != "hung" && (!OcrHoldSend || scene == "loading" || scene == "connecting"
            || scene == "loading_plugin" || scene == "menu" || scene == "list")) return false;
        if (scene == "hung") OcrBlockedReason = Unresponsive;
        OcrHoldSend = true;
        SawConfirmFail = false;
        OcrLoadingHits = 0;
        return true;
    }

    internal string OcrBlockedReason = "";

    internal int Generation = 0;
    internal int InFlight = 0;
    internal int Claimed = 0;
    internal long StartedTicks = 0;
    internal long NextPollTicks = 0;
    internal long CooldownUntilTicks = 0;
    readonly Dictionary<string, long> retryAfter = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    internal long AttemptTicks { get; private set; }
    bool centerWasClear;
    long firstDialogTicks;
    string firstDialogKind;

    internal enum Roster { Unknown, NotFull, Loading, PossibleSelf, FullAbsent }
    internal bool RosterGuard;
    internal long NextRosterTicks;
    internal int RosterHits;
    internal string AttemptName = "";
    long lastRosterHit;

    internal static Roster CheckRoster(string nickname, int players, int capacity, List<string> names)
    {
        if (string.IsNullOrWhiteSpace(nickname) || capacity <= 0 || players != capacity
            || names == null || names.Count != capacity) return Roster.Unknown;
        foreach (string raw in names)
        {
            string name = (raw ?? "").Trim();
            if (name.Length == 0 || name.Contains("�") || System.Text.RegularExpressions.Regex.IsMatch(name,
                @"^(unconnected|connecting|loading|joining|正在加载|加载中|正在连接|连接中|载入中)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return Roster.Loading;
            if (name.IndexOf(nickname.Trim(), StringComparison.OrdinalIgnoreCase) >= 0) return Roster.PossibleSelf;
        }
        return Roster.FullAbsent;
    }

    internal bool ObserveRoster(Roster result, long now)
    {
        long freq = System.Diagnostics.Stopwatch.Frequency;
        if (!RosterGuard || now >= CooldownUntilTicks || result != Roster.FullAbsent
            || LastOcrScene == "modal_blocked" || LastOcrScene == "hung" || LastOcrScene == "loading" || LastOcrScene == "connecting" || LastOcrScene == "nogame")
        {
            RosterHits = 0;
            return false;
        }
        if (now - lastRosterHit > 15L * freq) RosterHits = 0;
        if (RosterHits > 0 && now - lastRosterHit < 6L * freq) return false;
        lastRosterHit = now;
        return ++RosterHits >= 3;
    }

    internal bool ConfirmRosterRetry(long sample)
    {
        return RosterGuard && RosterHits >= 3 && sample >= lastRosterHit && sample < CooldownUntilTicks
            && sample - lastRosterHit <= 6L * System.Diagnostics.Stopwatch.Frequency;
    }

    internal int WatchOcrIntervalMs(long now)
    {
        if (RosterGuard) return 1500;
        if (now - AttemptTicks < 10L * System.Diagnostics.Stopwatch.Frequency
            || CooldownUntilTicks - now <= 6L * System.Diagnostics.Stopwatch.Frequency) return 500;
        return 750;
    }

    long firstHungSample, previousHungSample;

    // 连接后持续无响应通常发生在读图阶段。单次超时只暂停，不判定已进服。
    internal bool RecordScene(string scene, long sample, string dialog = "unknown")
    {
        if (!Watching || CooldownUntilTicks == 0 || sample < AttemptTicks) return false;
        long freq = System.Diagnostics.Stopwatch.Frequency;
        if (scene != "hung" || previousHungSample == 0 || sample - previousHungSample > 6L * freq)
            firstHungSample = sample;
        previousHungSample = scene == "hung" ? sample : 0;
        bool likelyLoading = scene == "hung" && sample - firstHungSample >= freq;
        LastOcrScene = scene;
        if (scene == "hung" || scene == "loading" || scene == "loading_plugin" || scene == "connecting" || scene == "nogame") RosterHits = 0;
        bool clearFailure = scene == "menu" || scene == "list" || IsRetryDialog(dialog);
        if (scene == "modal_blocked" || scene == "modal_unknown" || (scene == "modal_full" && dialog != "full")) RosterHits = 0;
        if (!clearFailure || sample < CooldownUntilTicks - 6L * System.Diagnostics.Stopwatch.Frequency)
            EndOcrChecks = 0;
        else EndOcrChecks++;
        return likelyLoading;
    }

    internal long RetryDeadline(string address)
    {
        long until;
        return retryAfter.TryGetValue(address, out until) ? until : 0;
    }

    internal bool CanLaunch(string address, long now)
    {
        return now >= RetryDeadline(address);
    }

    internal static bool IsRetryDialog(string dialog)
    {
        return dialog == "full" || dialog == "failed" || dialog == "disconnect" || dialog == "restart";
    }

    internal bool ObserveDialog(string dialog, long sample)
    {
        if (!Watching || CooldownUntilTicks == 0 || sample < AttemptTicks) return false;
        if (dialog == "clear") centerWasClear = true;
        bool blocked = dialog != null && dialog.StartsWith("blocked:", StringComparison.Ordinal);
        if (!blocked && (!centerWasClear || !IsRetryDialog(dialog))) { firstDialogKind = null; return false; }
        long freq = System.Diagnostics.Stopwatch.Frequency;
        if (dialog != firstDialogKind || sample - firstDialogTicks > 5L * freq)
        {
            firstDialogKind = dialog;
            firstDialogTicks = sample;
            return false;
        }
        return sample - firstDialogTicks >= freq && sample - AttemptTicks >= 4L * freq;
    }
    internal long CooldownUiTicks = 0;
    internal int Rounds = 0, OkCount = 0, FailCount = 0;
    internal string LastEvent = "";
    internal enum WaitReason { Slots, Checking, Restart, Outcome, Retry }
    internal WaitReason Waiting;

    long nextEligible;
    int missingSlots;
    internal bool WaitingForProtection { get { return nextEligible!=0; } }
    internal string PollHint(long now)
    {
        if (Waiting != WaitReason.Slots || !Watching || CooldownUntilTicks!=0) return "";
        if (nextEligible > now)
        {
            int seconds=(int)Math.Ceiling((nextEligible-now)/(double)System.Diagnostics.Stopwatch.Frequency);
            return "同服保护剩余 " + seconds + " 秒";
        }
        return missingSlots>0 ? "还差 " + missingSlots + " 个空位" : "";
    }

    internal string Summary()
    {
        if (!Active) return "未启动";
        if (!Watching) return OcrHoldSend ? HoldText : Typing ? "正在重连" : "连按回车";
        if (CooldownUntilTicks > 0 && RosterGuard) return "核对满员名单";
        if (CooldownUntilTicks > 0) return OcrHoldSend ? HoldText : "冷却中";
        switch (Waiting)
        {
            case WaitReason.Checking: return "确认回合中";
            case WaitReason.Restart: return "等待重启";
            case WaitReason.Outcome: return "5K 等待结局";
            case WaitReason.Retry: return "查询重试中";
            default:
                string hint=PollHint(System.Diagnostics.Stopwatch.GetTimestamp());
                return hint.Length==0 ? "等待空位" : hint;
        }
    }

    internal void SetWatchResult(int total, int held, int overtime, int syncing, int bestFree, int minFree=1, long protectedUntil=0)
    {
        nextEligible=protectedUntil;
        missingSlots=bestFree>0 && held==0 && syncing==0 ? Math.Max(0,minFree-bestFree) : 0;
        Waiting = total > 0 && overtime == total ? WaitReason.Outcome
            : total > 0 && held == total ? WaitReason.Restart
            : syncing > 0 && held + syncing == total ? WaitReason.Checking
            : bestFree < 0 ? WaitReason.Retry : WaitReason.Slots;
    }

    internal int OcrLoadingHits = 0;
    internal volatile bool OcrHoldSend = false;
    internal bool CanSend(int generation, IntPtr expected, IntPtr foreground)
    {
        return expected != IntPtr.Zero && foreground == expected && !OcrHoldSend
            && generation == Interlocked.CompareExchange(ref Generation, 0, 0) && Active && !Watching;
    }

    internal static bool OwnsPaste(string written, uint sequence, string current, uint currentSequence)
    {
        return sequence != 0 && sequence == currentSequence && !string.IsNullOrEmpty(written) && written == current;
    }
    internal string LastOcrScene = "";   // 已看到一次读条，先别再发 connect（等确认）

    internal readonly List<string> Targets = new List<string>();
    internal int TargetVersion { get; private set; }
    internal string CurrentAddress = "";

    int targetIndex;
    internal DateTime TapOcrAt = DateTime.MinValue;
    internal int TapOcrFail = 0;

    internal void SetTargets(List<string> next)
    {
        if (Targets.Count == next.Count)
        {
            bool same = true;
            for (int i = 0; i < next.Count; i++) if (next[i] != Targets[i]) { same = false; break; }
            if (same) return;
        }
        TargetVersion++;
        nextEligible=0; missingSlots=0;
        if (Watching && CooldownUntilTicks == 0) { Waiting = WaitReason.Slots; LastEvent = ""; }
        Targets.Clear();
        Targets.AddRange(next);
        if (targetIndex >= Targets.Count) targetIndex = 0;
    }

    internal string PeekTarget() { return Targets.Count==0 ? "" : Targets[targetIndex]; }

    internal string NextTarget()
    {
        if (Targets.Count == 0) return "";
        CurrentAddress = Targets[targetIndex];
        targetIndex = (targetIndex + 1) % Targets.Count;
        return CurrentAddress;
    }

    internal void Stop()
    {
        RosterGuard = false;
        Interlocked.Increment(ref Generation);
        Watching = false;
        SawConfirmFail = false;
        CooldownExtended = false;
        EndOcrChecks = 0;
        OcrBlockedReason = "";
        Interlocked.Exchange(ref InFlight, 0);
        Interlocked.Exchange(ref Claimed, 0);
        CooldownUntilTicks = 0;

        OcrHoldSend = false;
        OcrLoadingHits = 0;
        Active = false;
        if (joinLease != null) { joinLease.Dispose(); joinLease = null; }
        Typing = false;
        CurrentAddress = "";
    }

    internal void StartTap()
    {
        Typing = false;
        Watching = false;
        Active = true;
        CurrentAddress = "";
    }

    internal void StartWatch()
    {
        nextEligible=0; missingSlots=0;
        Interlocked.Increment(ref Generation);
        Interlocked.Exchange(ref InFlight, 0);
        Interlocked.Exchange(ref Claimed, 0);
        StartedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        NextPollTicks = 0;
        CooldownUntilTicks = 0;
        CooldownUiTicks = 0;
        Rounds = 0;
        OkCount = 0;
        FailCount = 0;
        LastEvent = "";
        Waiting = WaitReason.Slots;
        SawConfirmFail = false;
        CooldownExtended = false;
        EndOcrChecks = 0;
        OcrBlockedReason = "";
        Typing = false;
        Watching = true;
        Active = true;
        CurrentAddress = "";
    }

    internal void StartTyping()
    {
        Typing = true;
        Active = true;
        targetIndex = 0;
        CurrentAddress = Targets[0];
    }

    internal void ResumeWatch()
    {
        nextEligible=0; missingSlots=0;
        RosterGuard = false;
        CooldownUntilTicks = 0;
        CooldownExtended = false;
        EndOcrChecks = 0;
        SawConfirmFail = false;
        OcrBlockedReason = "";
        OcrHoldSend = false;
        CurrentAddress = "";
        Interlocked.Exchange(ref Claimed, 0);
        NextPollTicks = 0;
        LastEvent = "冷却结束，恢复监听";
        Waiting = WaitReason.Slots;
    }

    internal void BeginCooldown(string nickname = "", long clearBaseline = 0)
    {
        // 触发后整批空位查询失效，恢复监听不能复用冷却前的结果。
        Interlocked.Increment(ref Generation);
        Interlocked.Exchange(ref InFlight, 0);
        RosterGuard = false;
        RosterHits = 0;
        NextRosterTicks = 0;
        AttemptName = (nickname ?? "").Trim();
        TapOcrFail = 0;
        previousHungSample = 0;
        LastOcrScene = "";
        AttemptTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        centerWasClear = clearBaseline > 0 && clearBaseline <= AttemptTicks
            && AttemptTicks - clearBaseline <= 5L * System.Diagnostics.Stopwatch.Frequency;
        firstDialogKind = null;
        if (!string.IsNullOrEmpty(CurrentAddress))
            retryAfter[CurrentAddress] = AttemptTicks + 30L * System.Diagnostics.Stopwatch.Frequency;
        CooldownUntilTicks = AttemptTicks + 35L * System.Diagnostics.Stopwatch.Frequency;
        CooldownUiTicks = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency;
        CooldownExtended = false;
        EndOcrChecks = 0;
        SawConfirmFail = false;
        OcrBlockedReason = "";
        TapOcrAt = DateTime.Now;
        OcrLoadingHits = 0;
        OcrHoldSend = false;
    }

    // ===== 自动进服（满员零发包防 30s 冷却 + 并行 A2S 查空位 + VIP=8 预留位过滤 + Steam 后台直连）=====
    internal const int VIP_RESERVED_SLOTS = 8;

    internal static int SlotMinFreeForVip(bool hasVip)
    {
        return hasVip ? 1 : (VIP_RESERVED_SLOTS + 1);
    }

    internal static int SlotPollMsFromIndex(int idx)
    {
        switch (idx)
        {
            case 0: return 1000;
            case 1: return 2000;
            case 2: return 3000;
            case 3: return 500;
            default: return 1000;
        }
    }

    internal static string SlotHint(int players, int capacity, bool vip, bool hold)
    {
        if (capacity <= 0 || players < 0 || players > capacity) return "人数待确认";
        if (players == capacity) return "满员";
        int need = SlotMinFreeForVip(vip) - (capacity - players);
        if (need > 0) return "预留位，还差 " + need + " 个空位";
        return hold ? "最后一局暂缓" : "可尝试进服";
    }

    internal static bool IsSlotAvailable(int players, int maxPlayers, int minFreeSlots)
    {
        if (maxPlayers <= 0 || players < 0 || players > maxPlayers) return false;
        int need = (minFreeSlots < 1) ? 1 : minFreeSlots;
        return (maxPlayers - players) >= need;
    }

    internal static string BuildSteamGmodConnectUri(string addr)
    {
        if (string.IsNullOrWhiteSpace(addr)) return "";
        string raw = addr.Trim();
        if (raw.IndexOfAny(new char[] { ' ', '\t', '\r', '\n', '"', '\'', '\\', '/', '?', '#', '&' }) >= 0)
            return "";

        string target = "";
        if (raw.StartsWith("[", StringComparison.Ordinal))
        {
            int close = raw.IndexOf(']');
            if (close <= 1) return "";
            string ipStr = raw.Substring(1, close - 1);
            IPAddress ip6;
            if (!IPAddress.TryParse(ipStr, out ip6) || ip6.AddressFamily != AddressFamily.InterNetworkV6)
                return "";
            int port = 27015;
            if (close + 1 < raw.Length)
            {
                if (raw[close + 1] != ':') return "";
                string pt = raw.Substring(close + 2);
                if (!int.TryParse(pt, out port) || port <= 0 || port > 65535) return "";
            }
            target = "[" + ip6.ToString() + "]:" + port;
        }
        else
        {
            string h;
            int p;
            if (!ServerListService.ParseHostPort(raw, out h, out p)) return "";
            if (h.StartsWith(".", StringComparison.Ordinal) || h.EndsWith(".", StringComparison.Ordinal)
                || h.IndexOf("..", StringComparison.Ordinal) >= 0)
                return "";
            target = h + ":" + p;
        }
        return "steam://rungame/4000/76561202255233023/" + Uri.EscapeDataString("+connect " + target);
    }

    internal int SlotWatchCooldownRemainSec()
    {
        if (CooldownUntilTicks <= 0) return 0;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (now >= CooldownUntilTicks) return 0;
        return (int)Math.Ceiling((double)(CooldownUntilTicks - now) / System.Diagnostics.Stopwatch.Frequency);
    }
}
