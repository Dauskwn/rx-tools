using System;
using System.Collections.Generic;

internal static class TimerAutoSync
{
    internal enum Match { Pending, Missing, Exact, Partial, Ambiguous, Unavailable, Incomplete, Empty }

    internal static string FindServerContainingPlayerName(string myName, string[] favSnapshot, Func<string, int, List<string>> queryPlayers, out Match match)
    {
        match = Match.Empty;
        string needle = (myName ?? "").Trim();
        if (needle.Length == 0 || favSnapshot == null || favSnapshot.Length == 0 || queryPlayers == null) return "";

        var addrs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < favSnapshot.Length; i++)
        {
            string raw = favSnapshot[i] ?? "";
            int bar = raw.IndexOf('|');
            string addr = (bar >= 0 ? raw.Substring(0, bar) : raw).Trim();
            if (addr.Length > 0 && seen.Add(addr)) addrs.Add(addr);
        }
        if (addrs.Count == 0) return "";

        int[] hits = ServerQueryService.QueryBatch<int>(addrs.Count, 4000, delegate(int slot)
        {
            string host;
            int port;
            if (!ServerListService.ParseHostPort(addrs[slot], out host, out port)) return 0;
            var names = queryPlayers(host, port);
            if (names == null) return 0;
            // 0 is also the default for failed or timed-out workers. -1 is a real negative reply.
            int best = -1;
            foreach (string name in names)
            {
                string pn = (name ?? "").Trim();
                if (string.Equals(pn, needle, StringComparison.OrdinalIgnoreCase)) return 2;
                if (pn.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0) best = 1;
            }
            return best;
        });
        int rank = Array.IndexOf(hits, 2) >= 0 ? 2 : 1;
        int first = Array.IndexOf(hits, rank);
        if (first >= 0)
        {
            if (first != Array.LastIndexOf(hits, rank)) { match = Match.Ambiguous; return ""; }
            match = rank == 2 ? Match.Exact : Match.Partial;
            return addrs[first];
        }
        match = Array.IndexOf(hits, -1) < 0 ? Match.Unavailable : Array.IndexOf(hits, 0) >= 0 ? Match.Incomplete : Match.Missing;
        return "";
    }

    static string FormatEventCountdownTip(int diffSec, string label)
    {
        if (diffSec <= 0) return "即将触发" + label;
        if (diffSec <= 90) return "约" + diffSec + "s后触发" + label;
        int m = diffSec / 60;
        int s = diffSec % 60;
        return s == 0 ? ("约" + m + "分钟后触发" + label) : ("约" + m + "分" + s + "秒后触发" + label);
    }

    internal static string GetTimerEventPreviewText(int remainSec, ServerRoundState roundState)
    {
        if (remainSec <= 0) return "";
        if (roundState != null && !string.IsNullOrEmpty(roundState.RoundPhase))
        {
            string ph = roundState.RoundPhase;
            if (ph.IndexOf("核弹", StringComparison.Ordinal) >= 0
                || ph.IndexOf("准备", StringComparison.Ordinal) >= 0
                || ph.IndexOf("结束", StringComparison.Ordinal) >= 0
                || ph.IndexOf("空闲", StringComparison.Ordinal) >= 0
                || ph.IndexOf("等待", StringComparison.Ordinal) >= 0)
            {
                return "";
            }
        }

        bool is5k = (roundState != null && roundState.Is5KMode);
        int[] secs = is5k ? new int[] { 720, 480, 360 } : new int[] { 675, 480, 260 };
        string[] labels = new string[] { "事件2", "事件3", "事件4" };

        for (int i = 0; i < secs.Length; i++)
        {
            int diff = remainSec - secs[i];
            if (diff >= 36 && diff <= 45)
                return FormatEventCountdownTip(diff, labels[i]);
        }
        return "";
    }

    // 过渡阶段使用状态站自己的时钟，不把局内校准和自定义时间链套到另一种计时上。
    internal static string PhaseLabel(ServerRoundState state, long now)
    {
        if (state == null || state.Age(now) > state.ValidForSec) return "";
        if (state.WaitingForOutcome(now)) return "5K 等待结局";
        string phase = state.RoundPhase ?? "";
        if (phase == "回合结束")
        {
            if (state.GetLiveRemainSec(now) <= 0) return state.RoundsLeft == 0 ? "最后一局已结束" : "回合结束";
            return state.RoundsLeft == 0 ? "重启前间隔" : "回合间隔";
        }
        return phase.Contains("核弹") || phase.Contains("准备") || phase.Contains("等待") || phase == "空闲" ? phase : "";
    }

    internal sealed class Calibration
    {
        string address;
        int rounds = -1;
        int? local;
        bool nuke;
        long lastEnd;
        internal long HintUntil;

        internal void Clear() { local = null; HintUntil = 0; }

        internal bool Observe(string target, ServerRoundState state, long now)
        {
            if (!string.Equals(target, address, StringComparison.OrdinalIgnoreCase))
            {
                address = target; rounds = -1; nuke = false; lastEnd = 0; Clear();
            }
            if (state == null || state.Age(now) > state.ValidForSec) return false;
            string phase = state.RoundPhase ?? "";
            bool isNuke = phase.Contains("核弹");
            if (!state.IsCachedFallback)
            {
                if (state.RoundsLeft == 0 && phase == "回合结束" && state.ReceivedTicks > 0)
                    lastEnd = state.ReceivedTicks - (state.Age(state.ReceivedTicks) * System.Diagnostics.Stopwatch.Frequency);
                else if (phase == "回合中" || isNuke || phase.Contains("准备") || state.RoundsLeft > 0) lastEnd = 0;
                if (state.RoundsLeft >= 0 && rounds != state.RoundsLeft) { Clear(); rounds = state.RoundsLeft; }
                if (nuke != isNuke || phase.Contains("准备") || phase.Contains("等待") || phase.Contains("结束") || phase == "空闲" || state.WaitingForOutcome(now)) Clear();
                nuke = isNuke;
            }
            return state.GetLiveRemainSec(now) > 0 && (phase == "回合中" || isNuke) && nuke == isNuke;
        }

        internal bool PossibleRestart(long now)
        {
            return lastEnd > 0 && now >= lastEnd && now - lastEnd <= 180L * System.Diagnostics.Stopwatch.Frequency;
        }

        internal int Offset(int baseline) { return local ?? (nuke ? 0 : baseline); }
        internal void Adjust(int baseline, int delta, long now)
        {
            local = Math.Max(-120, Math.Min(120, Offset(baseline) + delta));
            HintUntil = now + 2L * System.Diagnostics.Stopwatch.Frequency;
        }
    }

    internal const int NormalSeconds = 17 * 60, FiveKSeconds = 18 * 60;

    internal static int DurationSeconds(ServerRoundState state)
    {
        return state != null && state.Is5KMode ? FiveKSeconds : NormalSeconds;
    }

    internal static int RemainingSeconds(ServerRoundState state, long nowTicks, int offset)
    {
        int live = state == null ? -1 : state.GetLiveRemainSec(nowTicks);
        if (PhaseLabel(state, nowTicks).Length > 0) return live;
        return live < 0 ? -1 : Math.Max(0, live + offset);
    }
}
