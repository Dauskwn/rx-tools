using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

internal sealed class JoinSession
{
    internal bool Active { get; private set; }
    internal bool Typing { get; private set; }
    internal bool Watching { get; private set; }
    internal bool SawConfirmFail = false;
    internal bool CooldownExtended = false;
    internal int EndOcrChecks = 0;
    internal string OcrBlockedReason = "";

    internal int Generation = 0;
    internal int InFlight = 0;
    internal int Claimed = 0;
    internal long StartedTicks = 0;
    internal long NextPollTicks = 0;
    internal long CooldownUntilTicks = 0;
    internal long CooldownUiTicks = 0;
    internal int Rounds = 0, OkCount = 0, FailCount = 0;
    internal string LastEvent = "";

    internal int OcrLoadingHits = 0;
    internal bool OcrHoldSend = false;
    internal string LastOcrScene = "";   // 已看到一次读条，先别再发 connect（等确认）

    internal readonly List<string> Targets = new List<string>();
    internal string CurrentAddress = "";

    int targetIndex;
    internal DateTime TapOcrAt = DateTime.MinValue;
    internal int TapOcrFail = 0;

    internal void SetTargets(List<string> next)
    {
        Targets.Clear();
        Targets.AddRange(next);
        if (targetIndex >= Targets.Count) targetIndex = 0;
    }

    internal string NextTarget()
    {
        if (Targets.Count == 0) return "";
        CurrentAddress = Targets[targetIndex];
        targetIndex = (targetIndex + 1) % Targets.Count;
        return CurrentAddress;
    }

    internal void Stop()
    {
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
        CooldownUntilTicks = 0;
        CooldownExtended = false;
        EndOcrChecks = 0;
        SawConfirmFail = false;
        OcrBlockedReason = "";
        CurrentAddress = "";
        Interlocked.Exchange(ref Claimed, 0);
        NextPollTicks = 0;
        LastEvent = "冷却结束，恢复监听";
    }

    internal void BeginCooldown()
    {
        CooldownUntilTicks = System.Diagnostics.Stopwatch.GetTimestamp() + 35L * System.Diagnostics.Stopwatch.Frequency;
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
