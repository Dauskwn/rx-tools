using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;

// 每个窗口一份，仅在串行刷新任务内访问。两条线路的 Retry-After 互不影响。
internal sealed class StatusRoutes
{
    int failures;
    DateTime proxyAfter, directAfter, probeAfter;
    readonly Random jitter = new Random();
    internal bool Ready(bool direct, DateTime now) { return now >= (direct ? directAfter : proxyAfter); }
    internal bool CanProbe(DateTime now) { return failures >= 2 && now >= probeAfter; }
    internal void ProxyOk() { failures = 0; proxyAfter = probeAfter = DateTime.MinValue; }
    internal void Failed(bool direct, DateTime now, int retry)
    {
        if (direct) directAfter = now.AddSeconds(retry);
        else
        {
            // 直连也不可用时可提前探测，但不能绕过代理 Retry-After。
            probeAfter = now.AddSeconds(Math.Max(30, retry));
            if (++failures >= 2) retry = Math.Max(retry, 600 + jitter.Next(31));
            proxyAfter = now.AddSeconds(retry);
        }
    }

    internal static int RetrySeconds(string header, DateTime now)
    {
        int seconds;
        if (int.TryParse(header, out seconds)) return Math.Max(0, Math.Min(86400, seconds));
        DateTimeOffset date;
        return DateTimeOffset.TryParse(header, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out date)
            ? (int)Math.Max(0, Math.Min(86400, Math.Ceiling((date.UtcDateTime - now).TotalSeconds))) : 0;
    }

    internal static int ErrorDelay(Exception error)
    {
        var web = error as WebException;
        if (web == null || web.Response == null) return 0;
        using (var response = web.Response)
        {
            var http = response as HttpWebResponse;
            if (http == null) return 0;
            int delay = RetrySeconds(http.Headers["Retry-After"], DateTime.UtcNow);
            return (int)http.StatusCode == 429 ? Math.Max(30, delay) : delay;
        }
    }
}

internal static class ServerStatusService
{
    internal const string SERVER_STATUS_API_URL = "https://rx-status-proxy-pcqdkjlaby.cn-hangzhou.fcapp.run";
    internal const string SERVER_STATUS_DIRECT_URL = "https://neomio.nigigasaki.live/status.php";

    internal static Dictionary<string, ServerRoundState> FetchServerStatusWithFallback(
        Func<string, string> httpGet, long nowTicks, out bool usedFallback, out string errLog, StatusRoutes routes = null)
    {
        usedFallback = false;
        errLog = "";
        if (httpGet == null) return null;

        if (routes == null) routes = new StatusRoutes();
        bool skippedProxy = !routes.Ready(false, DateTime.UtcNow);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            bool direct = attempt == 1;
            string prefix = direct ? "; direct=" : attempt == 2 ? "; probe=" : "proxy=";
            if (attempt == 2)
            {
                if (!skippedProxy || !routes.CanProbe(DateTime.UtcNow)) break;
            }
            else if (direct ? !routes.Ready(true, DateTime.UtcNow) : skippedProxy)
            {
                errLog += prefix + "cooldown";
                continue;
            }
            string url = direct ? SERVER_STATUS_DIRECT_URL + "?_=" + (DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 15) : SERVER_STATUS_API_URL;
            var watch = Stopwatch.StartNew();
            try
            {
                string raw = httpGet(url);
                watch.Stop();
                var parsed = ParseServerStatusJson(raw, nowTicks, direct, watch.ElapsedMilliseconds, true);
                if (parsed == null || parsed.Count == 0) throw new FormatException("invalid status json");
                usedFallback = direct;
                if (!direct) routes.ProxyOk();
                return parsed;
            }
            catch (Exception ex)
            {
                int retry = StatusRoutes.ErrorDelay(ex);
                routes.Failed(direct, DateTime.UtcNow, retry);
                errLog += prefix + ex.Message + " ms=" + watch.ElapsedMilliseconds + " retry=" + retry;
            }
        }
        return null;
    }

    internal static Dictionary<string, ServerRoundState> ParseServerStatusJson(string json, long nowTicks, bool direct = false, long requestMs = 0,
        bool checkProxyTime = false)
    {
        if (string.IsNullOrEmpty(json)) return null;
        Dictionary<string, object> root;
        try { root = MiniJson.Parse(json) as Dictionary<string, object>; }
        catch { return null; }
        if (root == null) return null;

        object srvObj;
        if (!root.TryGetValue("servers", out srvObj)) return null;
        var arr = srvObj as List<object>;
        if (arr == null) return null;

        long topSrvTime = MiniJson.JsonDictLong(root, "server_time", 0L);
        long fetchedAt = MiniJson.JsonDictLong(root, "fetched_at", 0L);
        bool stale = string.Equals(MiniJson.JsonDictStr(root, "stale"), "true", StringComparison.OrdinalIgnoreCase);
        int ttl = MiniJson.JsonDictInt(root, "server_status_ttl", 90);
        long utc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int validFor = ttl > 0 ? Math.Min(90, ttl) : 90;
        // 代理时间落在未来或整份快照已过期时交给原有直连退避流程，不延长缓存寿命。
        if (checkProxyTime && !direct && fetchedAt > 0 && (fetchedAt > utc + 5 || utc - fetchedAt > validFor))
            throw new FormatException("proxy timestamp outside validity window");
        long cacheAge = fetchedAt > 0 ? Math.Max(0L, utc - fetchedAt) : (stale ? 91L : 0L);
        // 只补直连响应中可信的整秒延迟。代理的 fetched_at 已经包含传输时间。
        if (direct && !stale && fetchedAt <= 0 && topSrvTime > 0)
            cacheAge = DirectDelay(utc, topSrvTime, requestMs);
        var map = new Dictionary<string, ServerRoundState>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < arr.Count && i < 128; i++)
        {
            var item = arr[i] as Dictionary<string, object>;
            if (item == null) continue;
            string ip = MiniJson.JsonDictStr(item, "ip").Trim();
            int port = MiniJson.JsonDictInt(item, "port", 0);
            if (ip.Length == 0 || port < 1 || port > 65535) continue;

            var st = new ServerRoundState();
            st.Key = ip + ":" + port;
            st.RoundsLeft = MiniJson.JsonDictInt(item, "rounds_left", -1);
            st.RoundTimeLeft = MiniJson.JsonDictInt(item, "round_time_left", -1);
            st.RoundPhase = MiniJson.JsonDictStr(item, "round_phase").Trim();
            st.ModeName = MiniJson.JsonDictStr(item, "mode_name").Trim();
            st.ServerTime = topSrvTime;
            st.IsCachedFallback = stale;
            st.CacheAgeSec = cacheAge;
            st.ValidForSec = validFor;
            st.UpdatedAt = MiniJson.JsonDictLong(item, "updated_at", topSrvTime);
            st.ReceivedTicks = nowTicks;
            st.Direct = direct;
            st.RequestMs = requestMs;
            map[st.Key] = st;
        }
        return map;
    }

    internal static long DirectDelay(long utc, long server, long ms)
    {
        long age = utc - server;
        return age > 0 && age <= ms / 1000 + 1 ? Math.Min(age, ms / 1000) : 0;
    }

    // 只比较同服同阶段的有效样本。保留旧起点时绝不延长快照寿命。
    static bool HoldCorrection(ServerRoundState prev, ServerRoundState next, Action<ServerRoundState, string, int> diagnostic)
    {
        if (prev.RoundPhase != next.RoundPhase || prev.ModeName != next.ModeName || prev.RoundsLeft != next.RoundsLeft
            || next.UpdatedAt <= 0 || prev.UpdatedAt <= 0 || next.ReceivedTicks <= prev.ReceivedTicks) return false;
        int expected = prev.GetLiveRemainSec(next.ReceivedTicks);
        int actual = next.GetLiveRemainSec(next.ReceivedTicks);
        if (expected <= 0 || actual <= 0) return false;
        int delta = actual - expected;
        // 大幅重置可能是轮询间隔内开了新局；临近结束时也不等待下一次轮询。
        // 直连轮询约 30～33 秒，临近结束时下一份确认可能已经跨局。
        if (Math.Abs(delta) > 60 || Math.Min(expected, actual) <= 35) return false;
        bool slow = next.RequestMs >= 2000;
        if (Math.Abs(delta) < (slow ? 2 : 5)) return false;
        ServerRoundState candidate = prev.PendingJump;
        if (candidate != null && next.UpdatedAt <= candidate.UpdatedAt) return true;
        int predicted = candidate == null ? -1 : candidate.GetLiveRemainSec(next.ReceivedTicks);
        bool confirmed = predicted > 0 && Math.Abs(predicted - actual) <= 2;
        // 互相矛盾时用最新样本重新等待确认；旧基准到期后直接采用新快照。
        if (!confirmed) prev.PendingJump = next;
        if (diagnostic != null) diagnostic(next, confirmed ? "confirmed" : candidate == null ? "hold" : "inconsistent", delta);
        return !confirmed;
    }

    internal static void MergeServerRoundStates(Dictionary<string, ServerRoundState> currentMap, Dictionary<string, ServerRoundState> incomingMap,
        Action<ServerRoundState, string, int> diagnostic = null)
    {
        if (currentMap == null || incomingMap == null) return;
        foreach (KeyValuePair<string, ServerRoundState> kv in incomingMap)
        {
            ServerRoundState next = kv.Value;
            if (next == null) continue;
            ServerRoundState prev;
            if (currentMap.TryGetValue(kv.Key, out prev) && prev != null)
            {
                // 命中同一份 15 秒边缘缓存（server_time 与 updated_at 未变）时，保留原本地计时起点不跳表
                if (next.UpdatedAt > 0 && (next.UpdatedAt < prev.UpdatedAt
                    || (prev.PendingJump != null && next.UpdatedAt < prev.PendingJump.UpdatedAt))) continue;
                if (next.GetLiveRemainSec(next.ReceivedTicks) < 0 && next.RoundTimeLeft >= 0
                    && prev.GetLiveRemainSec(next.ReceivedTicks) >= 0) continue;
                if (next.ServerTime > 0 && prev.ServerTime > 0
                    && next.ServerTime == prev.ServerTime && next.UpdatedAt == prev.UpdatedAt
                    && next.RoundPhase == prev.RoundPhase && next.RoundsLeft == prev.RoundsLeft
                    && (next.ModeName.Length == 0 || prev.ModeName.Length == 0 || next.ModeName == prev.ModeName))
                {
                    prev.IsCachedFallback = next.IsCachedFallback;
                    if (next.ModeName.Length > 0) prev.ModeName = next.ModeName;
                    continue;
                }
                if (HoldCorrection(prev, next, diagnostic)) continue;
            }
            currentMap[kv.Key] = next;
        }
    }

    internal static string FormatRoundCell(ServerRoundState st, long nowTicks, out int badgeKind)
    {
        badgeKind = 0;
        if (st == null) return "—";
        bool last = st.RoundsLeft == 0;
        if (last && !st.Fresh(nowTicks)) return "待同步";
        string rPrefix = last ? "最后一局 " : (st.RoundsLeft >= 0) ? ("剩" + st.RoundsLeft + "局 ") : "";
        if (last) badgeKind = 3;
        int liveSec = st.GetLiveRemainSec(nowTicks);
        bool isNuke = !string.IsNullOrEmpty(st.RoundPhase) && st.RoundPhase.IndexOf("核弹", StringComparison.Ordinal) >= 0;
        if (st.WaitingForOutcome(nowTicks)) return rPrefix + "等待结局";
        if (last && st.RoundPhase == "回合结束") return liveSec > 0 ? "重启前间隔 " + liveSec + "秒" : "最后一局 已结束";

        if (liveSec < 0)
        {
            if (!string.IsNullOrEmpty(st.RoundPhase)) return rPrefix + st.RoundPhase;
            return rPrefix.Length > 0 ? rPrefix.Trim() : "—";
        }

        string mmss = (liveSec / 60).ToString("00") + ":" + (liveSec % 60).ToString("00");
        if (isNuke)
        {
            badgeKind = 2;
            return rPrefix + "核弹" + mmss;
        }
        badgeKind = last ? 3 : 1;
        return rPrefix + mmss;
    }
}
