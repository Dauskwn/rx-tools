using System;
using System.Collections.Generic;

internal static class TimerAutoSync
{
    internal static string FindServerContainingPlayerName(string myName, string[] favSnapshot, Func<string, int, List<string>> queryPlayers)
    {
        string needle = (myName ?? "").Trim();
        if (needle.Length == 0 || favSnapshot == null || favSnapshot.Length == 0 || queryPlayers == null) return "";

        var addrs = new List<string>();
        for (int i = 0; i < favSnapshot.Length; i++)
        {
            string raw = favSnapshot[i] ?? "";
            int bar = raw.IndexOf('|');
            string addr = (bar >= 0 ? raw.Substring(0, bar) : raw).Trim();
            if (addr.Length > 0) addrs.Add(addr);
        }
        if (addrs.Count == 0) return "";

        int[] hits = ServerQueryService.QueryBatch<int>(addrs.Count, 4000, delegate(int slot)
        {
            string host;
            int port;
            if (!ServerListService.ParseHostPort(addrs[slot], out host, out port)) return 0;
            var names = queryPlayers(host, port);
            if (names == null) return 0;
            int best = 0;
            foreach (string name in names)
            {
                string pn = (name ?? "").Trim();
                if (string.Equals(pn, needle, StringComparison.OrdinalIgnoreCase)) return 2;
                if (pn.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0) best = 1;
            }
            return best;
        });
        int match = Array.IndexOf(hits, 2);
        if (match < 0) match = Array.IndexOf(hits, 1);
        return match < 0 ? "" : addrs[match];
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

    internal static int DurationSeconds(ServerRoundState state)
    {
        return state != null && state.Is5KMode ? 1080 : 1020;
    }

    internal static int RemainingSeconds(ServerRoundState state, long nowTicks, int offset)
    {
        int live = state == null ? -1 : state.GetLiveRemainSec(nowTicks);
        return live < 0 ? -1 : Math.Max(0, live + offset);
    }
}
