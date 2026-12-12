using System;
using System.Collections.Generic;

internal static class ServerStatusService
{
    internal const string SERVER_STATUS_API_URL = "https://rx-tools.pages.dev/api/server-status";
    internal const string SERVER_STATUS_DIRECT_URL = "https://neomio.nigigasaki.live/status.php";

    internal static Dictionary<string, ServerRoundState> FetchServerStatusWithFallback(
        Func<string, string> httpGet, long nowTicks, out bool usedFallback, out string errLog)
    {
        usedFallback = false;
        errLog = "";
        if (httpGet == null) return null;

        string primaryErr = "";
        try
        {
            string raw1 = httpGet(SERVER_STATUS_API_URL);
            var parsed1 = ParseServerStatusJson(raw1, nowTicks);
            if (parsed1 != null && parsed1.Count > 0) return parsed1;
            primaryErr = "empty or invalid proxy json";
        }
        catch (Exception ex)
        {
            primaryErr = ex.Message;
        }

        // 中转站不可达时，兜底直连源站（按 15 秒桶带查询参数避开本地过期缓存）
        string fallbackErr = "";
        try
        {
            long bucket = (long)((DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds / 15.0);
            string directUrl = SERVER_STATUS_DIRECT_URL + "?_=" + bucket;
            string raw2 = httpGet(directUrl);
            var parsed2 = ParseServerStatusJson(raw2, nowTicks);
            if (parsed2 != null && parsed2.Count > 0)
            {
                usedFallback = true;
                errLog = "proxy=" + primaryErr;
                return parsed2;
            }
            fallbackErr = "empty or invalid direct json";
        }
        catch (Exception ex2)
        {
            fallbackErr = ex2.Message;
        }

        errLog = "proxy=" + primaryErr + "; direct=" + fallbackErr;
        return null;
    }

    internal static Dictionary<string, ServerRoundState> ParseServerStatusJson(string json, long nowTicks)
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
        long cacheAge = fetchedAt > 0 ? Math.Max(0L, utc - fetchedAt) : (stale ? 91L : 0L);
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
            st.ValidForSec = ttl > 0 ? Math.Min(90, ttl) : 90;
            st.UpdatedAt = MiniJson.JsonDictLong(item, "updated_at", topSrvTime);
            st.ReceivedTicks = nowTicks;
            map[st.Key] = st;
        }
        return map;
    }

    internal static void MergeServerRoundStates(Dictionary<string, ServerRoundState> currentMap, Dictionary<string, ServerRoundState> incomingMap)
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
                if (next.UpdatedAt > 0 && next.UpdatedAt < prev.UpdatedAt) continue;
                if (next.ServerTime > 0 && prev.ServerTime > 0
                    && next.ServerTime == prev.ServerTime && next.UpdatedAt == prev.UpdatedAt)
                {
                    prev.IsCachedFallback = next.IsCachedFallback;
                    if (next.ModeName.Length > 0) prev.ModeName = next.ModeName;
                    continue;
                }
            }
            currentMap[kv.Key] = next;
        }
    }

    internal static string FormatRoundCell(ServerRoundState st, long nowTicks, out int badgeKind)
    {
        badgeKind = 0;
        if (st == null) return "—";
        string rPrefix = (st.RoundsLeft >= 0) ? ("剩" + st.RoundsLeft + "局 ") : "";
        int liveSec = st.GetLiveRemainSec(nowTicks);
        bool isNuke = !string.IsNullOrEmpty(st.RoundPhase) && st.RoundPhase.IndexOf("核弹", StringComparison.Ordinal) >= 0;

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
        badgeKind = 1;
        return rPrefix + mmss;
    }
}
