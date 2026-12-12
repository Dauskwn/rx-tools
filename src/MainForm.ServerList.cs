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
    // ===== A2S 网络查询引擎（带超时 DNS 解析与分包重组）=====
    static byte[] A2SReq(byte[] challenge)
    {
        var ms = new MemoryStream();
        ms.Write(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, 0, 4);
        byte[] q = Encoding.ASCII.GetBytes("TSource Engine Query");
        ms.Write(q, 0, q.Length);
        ms.WriteByte(0);
        if (challenge != null) ms.Write(challenge, 0, 4);
        return ms.ToArray();
    }

    static IPEndPoint ResolveEndPoint(string host, int port, int timeoutMs)
    {
        IPAddress ip;
        if (IPAddress.TryParse(host, out ip))
            return new IPEndPoint(ip, port);
        try
        {
            IPAddress[] addrs = null;
            using (var done = new ManualResetEventSlim(false))
            {
                Dns.BeginGetHostAddresses(host, delegate(IAsyncResult ar)
                {
                    try { addrs = Dns.EndGetHostAddresses(ar); }
                    catch { }
                    try { done.Set(); }
                    catch { }
                }, null);
                if (!done.Wait(Math.Max(300, timeoutMs)))
                    return null;
            }
            if (addrs == null) return null;
            for (int i = 0; i < addrs.Length; i++)
                if (addrs[i].AddressFamily == AddressFamily.InterNetwork)
                    return new IPEndPoint(addrs[i], port);
            if (addrs.Length > 0) return new IPEndPoint(addrs[0], port);
        }
        catch { }
        return null;
    }

    static bool IsSimpleHeader(byte[] buf, byte type)
    {
        return buf != null && buf.Length >= 5
            && buf[0] == 0xFF && buf[1] == 0xFF && buf[2] == 0xFF && buf[3] == 0xFF
            && buf[4] == type;
    }

    static bool IsSplitHeader(byte[] buf)
    {
        return buf != null && buf.Length > 12
            && buf[0] == 0xFE && buf[1] == 0xFF && buf[2] == 0xFF && buf[3] == 0xFF;
    }

    static bool SameEndPoint(IPEndPoint a, IPEndPoint b)
    {
        return a != null && b != null && a.Port == b.Port && a.Address.Equals(b.Address);
    }

    static byte[] ReceiveA2SPayload(UdpClient udp, IPEndPoint ep, byte[] first)
    {
        if (first == null || first.Length < 5) return null;
        if (first[0] == 0xFF && first[1] == 0xFF && first[2] == 0xFF && first[3] == 0xFF)
            return first;
        if (!IsSplitHeader(first)) return null;
        if ((first[7] & 0x80) != 0) return null; // BZip2 压缩分片不直接拼接

        int total = first[8];
        int idx0 = first[9];
        if (total <= 0 || total > 16 || idx0 < 0 || idx0 >= total) return null;

        byte id0 = first[4], id1 = first[5], id2 = first[6], id3 = first[7];
        byte[][] chunks = new byte[total][];
        chunks[idx0] = new byte[first.Length - 12];
        Array.Copy(first, 12, chunks[idx0], 0, chunks[idx0].Length);
        int received = 1;

        int guard = 0;
        while (received < total && guard < 24)
        {
            guard++;
            byte[] rr;
            IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
            try { rr = udp.Receive(ref from); }
            catch { break; }
            if (!SameEndPoint(from, ep) || !IsSplitHeader(rr)) continue;
            if (rr[4] != id0 || rr[5] != id1 || rr[6] != id2 || rr[7] != id3) continue;
            if (rr[8] != total) continue;
            int idx = rr[9];
            if (idx >= 0 && idx < total && chunks[idx] == null)
            {
                chunks[idx] = new byte[rr.Length - 12];
                Array.Copy(rr, 12, chunks[idx], 0, chunks[idx].Length);
                received++;
            }
        }
        if (received < total) return null;

        var ms = new MemoryStream();
        for (int i = 0; i < total; i++)
        {
            byte[] ch = chunks[i];
            if (ch == null || ch.Length > 65536 || ms.Length + ch.Length > 65536) return null;
            ms.Write(ch, 0, ch.Length);
        }
        return ms.ToArray();
    }

    static bool A2SQuery(string host, int port, int timeoutMs, out string name, out int players, out int maxPlayers)
    {
        string dummyMap;
        int dummyPing;
        return A2SQuery(host, port, timeoutMs, out name, out dummyMap, out dummyPing, out players, out maxPlayers);
    }

    static bool A2SQuery(string host, int port, int timeoutMs, out string name, out string map, out int pingMs, out int players, out int maxPlayers)
    {
        name = "";
        map = "";
        pingMs = -1;
        players = 0;
        maxPlayers = 0;
        try
        {
            var ep = ResolveEndPoint(host, port, timeoutMs);
            if (ep == null) return false;
            using (var udp = new UdpClient(ep.AddressFamily))
            {
                udp.Client.ReceiveTimeout = timeoutMs;
                udp.Client.SendTimeout = timeoutMs;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                byte[] req = A2SReq(null);
                udp.Send(req, req.Length, ep);
                IPEndPoint from = new IPEndPoint(ep.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
                byte[] resp = udp.Receive(ref from);
                long rtt = sw.ElapsedMilliseconds;
                if (!SameEndPoint(from, ep)) return false;

                int tries = 0;
                while (resp != null && resp.Length >= 9 && IsSimpleHeader(resp, 0x41) && tries < 2)
                {
                    tries++;
                    sw.Restart();
                    byte[] req2 = A2SReq(new byte[] { resp[5], resp[6], resp[7], resp[8] });
                    udp.Send(req2, req2.Length, ep);
                    from = new IPEndPoint(ep.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
                    resp = udp.Receive(ref from);
                    rtt = sw.ElapsedMilliseconds;
                    if (!SameEndPoint(from, ep)) return false;
                }

                resp = ReceiveA2SPayload(udp, ep, resp);
                if (resp == null || resp.Length < 6 || !IsSimpleHeader(resp, 0x49)) return false;
                pingMs = (int)Math.Max(1, Math.Min(9999, rtt));
                int p = 6;
                int nend = p;
                while (nend < resp.Length && resp[nend] != 0) nend++;
                if (nend >= resp.Length) return false;
                name = Encoding.UTF8.GetString(resp, p, Math.Max(0, nend - p));
                p = nend + 1;

                // 第 1 个附带字段为当前地图名，后面 2 个为 folder 与 game
                for (int i = 0; i < 3; i++)
                {
                    int start = p;
                    while (p < resp.Length && resp[p] != 0) p++;
                    if (p >= resp.Length) return false;
                    if (i == 0) map = Encoding.UTF8.GetString(resp, start, Math.Max(0, p - start));
                    p++;
                }

                p += 2; // AppID
                if (p + 1 >= resp.Length) return false;
                players = resp[p];
                maxPlayers = resp[p + 1];
                return true;
            }
        }
        catch { return false; }
    }

    static byte[] A2SPlayersReq(byte[] challenge)
    {
        var req = new byte[9];
        req[0] = 0xFF; req[1] = 0xFF; req[2] = 0xFF; req[3] = 0xFF;
        req[4] = 0x55; // 'U' = A2S_PLAYER
        if (challenge != null && challenge.Length >= 4)
        {
            req[5] = challenge[0];
            req[6] = challenge[1];
            req[7] = challenge[2];
            req[8] = challenge[3];
        }
        else
        {
            req[5] = 0xFF; req[6] = 0xFF; req[7] = 0xFF; req[8] = 0xFF;
        }
        return req;
    }

    static bool A2SPlayersRawQuery(string host, int port, int timeoutMs, out byte[] payload, out int pingMs)
    {
        payload = null;
        pingMs = -1;
        try
        {
            var ep = ResolveEndPoint(host, port, timeoutMs);
            if (ep == null) return false;
            using (var udp = new UdpClient())
            {
                udp.Client.ReceiveTimeout = timeoutMs;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                byte[] req = A2SPlayersReq(null);
                udp.Send(req, req.Length, ep);
                IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                byte[] resp = udp.Receive(ref from);
                long rtt = sw.ElapsedMilliseconds;
                if (!SameEndPoint(from, ep)) return false;

                int tries = 0;
                while (resp != null && resp.Length >= 9 && IsSimpleHeader(resp, 0x41) && tries < 2)
                {
                    tries++;
                    sw.Restart();
                    byte[] req2 = A2SPlayersReq(new byte[] { resp[5], resp[6], resp[7], resp[8] });
                    udp.Send(req2, req2.Length, ep);
                    from = new IPEndPoint(IPAddress.Any, 0);
                    resp = udp.Receive(ref from);
                    rtt = sw.ElapsedMilliseconds;
                    if (!SameEndPoint(from, ep)) return false;
                }

                resp = ReceiveA2SPayload(udp, ep, resp);
                if (resp == null || resp.Length < 6 || !IsSimpleHeader(resp, 0x44)) return false;
                pingMs = (int)Math.Max(1, Math.Min(9999, rtt));
                payload = resp;
                return true;
            }
        }
        catch { return false; }
    }

    internal static List<string> ParseA2SPlayerNames(byte[] resp)
    {
        var list = new List<string>();
        if (resp == null || resp.Length < 6 || !IsSimpleHeader(resp, 0x44)) return list;
        int declared = resp[5];
        int p = 6;
        while (p < resp.Length && list.Count < declared + 16)
        {
            p++; // skip player chunk index
            if (p >= resp.Length) break;
            int nStart = p;
            while (p < resp.Length && resp[p] != 0) p++;
            if (p >= resp.Length) break;
            string name = Encoding.UTF8.GetString(resp, nStart, Math.Max(0, p - nStart));
            p++; // skip NUL
            if (p + 8 > resp.Length) break;
            p += 8; // skip score + duration
            if (!string.IsNullOrWhiteSpace(name)) list.Add(name);
        }
        return list;
    }

    internal static bool A2SQueryPlayerNames(string host, int port, int timeoutMs, out List<string> names)
    {
        names = new List<string>();
        byte[] resp;
        int pingMs;
        if (!A2SPlayersRawQuery(host, port, timeoutMs, out resp, out pingMs)) return false;
        names = ParseA2SPlayerNames(resp);
        return true;
    }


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

    internal sealed class ServerRoundState
    {
        public string Key = "";
        public int RoundsLeft = -1;
        public int RoundTimeLeft = -1;
        public string RoundPhase = "";
        public string ModeName = "";
        public long ServerTime = 0;
        public long UpdatedAt = 0;
        public long ReceivedTicks = 0;

        internal bool Is5KMode
        {
            get { return !string.IsNullOrEmpty(ModeName) && ModeName.IndexOf("5K", StringComparison.OrdinalIgnoreCase) >= 0; }
        }

        public int GetLiveRemainSec(long nowTicks)
        {
            if (RoundTimeLeft < 0) return -1;
            long sampleAge = (ServerTime > 0 && UpdatedAt > 0) ? Math.Max(0L, ServerTime - UpdatedAt) : 0L;
            long freq = System.Diagnostics.Stopwatch.Frequency;
            long elapsedSec = (freq > 0 && nowTicks > ReceivedTicks && ReceivedTicks > 0)
                ? (long)((nowTicks - ReceivedTicks) / (double)freq)
                : 0L;
            if (sampleAge + elapsedSec > 90L) return -1;
            return (int)Math.Max(0L, (long)RoundTimeLeft - sampleAge - elapsedSec);
        }
    }

    static string JsonDictStr(Dictionary<string, object> d, string key)
    {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null) return "";
        var s = v as string;
        if (s != null) return s;
        return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    static long JsonDictLong(Dictionary<string, object> d, string key, long defVal)
    {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null) return defVal;
        try { return Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture); }
        catch { return defVal; }
    }

    static int JsonDictInt(Dictionary<string, object> d, string key, int defVal)
    {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null) return defVal;
        try { return Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture); }
        catch { return defVal; }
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

        long topSrvTime = JsonDictLong(root, "server_time", 0L);
        var map = new Dictionary<string, ServerRoundState>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < arr.Count && i < 128; i++)
        {
            var item = arr[i] as Dictionary<string, object>;
            if (item == null) continue;
            string ip = JsonDictStr(item, "ip").Trim();
            int port = JsonDictInt(item, "port", 0);
            if (ip.Length == 0 || port < 1 || port > 65535) continue;

            var st = new ServerRoundState();
            st.Key = ip + ":" + port;
            st.RoundsLeft = JsonDictInt(item, "rounds_left", -1);
            st.RoundTimeLeft = JsonDictInt(item, "round_time_left", -1);
            st.RoundPhase = JsonDictStr(item, "round_phase").Trim();
            st.ModeName = JsonDictStr(item, "mode_name").Trim();
            st.ServerTime = topSrvTime;
            st.UpdatedAt = JsonDictLong(item, "updated_at", topSrvTime);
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
                if (next.ServerTime > 0 && prev.ServerTime > 0
                    && next.ServerTime == prev.ServerTime && next.UpdatedAt == prev.UpdatedAt)
                {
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

    static string AddrOf(string entry)
    {
        if (string.IsNullOrEmpty(entry)) return "";
        int bar = entry.IndexOf('|');
        return (bar >= 0 ? entry.Substring(0, bar) : entry).Trim();
    }

    int laidW = -1, laidH = -1;

    void LayoutJoin()
    {
        if (pJoinPanel == null) return;
        int W = pJoinPanel.ClientSize.Width;
        int H = pJoinPanel.ClientSize.Height;
        laidW = W;
        laidH = H;
        if (W < 360) W = 360;
        if (H < 260) H = 260;

        int m = JoinModeIdx;
        if (btnAuto != null) btnAuto.SetBounds(8, 4, 156, 38);
        if (lblMode != null) lblMode.SetBounds(168, 13, 56, 22);
        if (segJoinMode != null) segJoinMode.SetBounds(226, 8, 168, 30);
        if (btnGuide != null) btnGuide.SetBounds(400, 10, 26, 26);
        int optW = Math.Max(200, W - 16);
        if (m == 3)
        {
            if (chkOcr != null) chkOcr.SetBounds(434, 12, Math.Max(120, Math.Min(164, W - 440)), 24);
            if (pnlSlotOpts != null)
            {
                pnlSlotOpts.SetBounds(8, 44, optW, 62);
                if (lblSlotMethod != null)
                {
                    lblSlotMethod.Visible = true;
                    lblSlotMethod.SetBounds(12, 36, Math.Max(160, optW - 24), 20);
                }
            }
        }
        else
        {
            if (lblSpeed != null) lblSpeed.SetBounds(432, 13, 80, 22);
            if (cmbSpeed != null) cmbSpeed.SetBounds(512, 10, 78, 26);
            if (chkOcr != null) chkOcr.SetBounds(596, 12, Math.Max(120, Math.Min(164, W - 600)), 24);
            if (pnlLegacyOpts != null)
            {
                pnlLegacyOpts.SetBounds(8, 44, optW, 62);
                if (lblLegacyHintMini != null)
                {
                    bool showMini = (optW >= 540);
                    lblLegacyHintMini.Visible = showMini;
                    if (showMini) lblLegacyHintMini.SetBounds(372, 8, optW - 380, 20);
                }
                if (lblLegacyWarn != null) lblLegacyWarn.SetBounds(12, 36, Math.Max(160, optW - 24), 20);
            }
        }

        int bar2Y = 112;
        int listTop = 148;

        int bx = W - 8;
        if (btnRefreshFav != null)
        {
            btnRefreshFav.SetBounds(bx - 104, bar2Y, 104, 28);
            bx -= 112;
        }
        if (btnSyncSrv != null)
        {
            btnSyncSrv.SetBounds(bx - 82, bar2Y, 82, 28);
            bx -= 90;
        }
        if (btnUncheckAll != null)
        {
            btnUncheckAll.SetBounds(bx - 74, bar2Y, 74, 28);
            bx -= 80;
        }
        if (btnCheckAll != null)
        {
            btnCheckAll.SetBounds(bx - 64, bar2Y, 64, 28);
            bx -= 72;
        }
        if (lblListHint != null) lblListHint.SetBounds(8, bar2Y + 6, Math.Max(120, bx - 12), 22);

        int pageW = W + 16;
        LayoutToolBar();

        int hintH = 42;
        int hintY = H - 6 - hintH;
        int ipY = hintY - 36;
        if (ipY < listTop + 80) ipY = listTop + 80;

        if (lblJoinHint != null) lblJoinHint.SetBounds(8, hintY, W - 16, hintH);
        if (lblNewIp != null) lblNewIp.SetBounds(8, ipY + 6, 54, 22);
        if (txtNewIp != null) txtNewIp.SetBounds(64, ipY + 2, 176, 26);
        if (lblNewAlias != null) lblNewAlias.SetBounds(248, ipY + 6, 40, 22);
        if (txtNewAlias != null) txtNewAlias.SetBounds(290, ipY + 2, 96, 26);
        if (btnAddFav != null) btnAddFav.SetBounds(394, ipY, 104, 30);
        if (btnPasteFav != null) btnPasteFav.SetBounds(504, ipY, 84, 30);
        if (btnEditFav != null) btnEditFav.SetBounds(594, ipY, 76, 30);
        if (btnDelFav != null) btnDelFav.SetBounds(676, ipY, 88, 30);

        int listBottom = (m == 0) ? (hintY - 8) : (ipY - 10);
        int listH = Math.Max(80, listBottom - listTop);
        if (lblTapGuide != null) lblTapGuide.SetBounds(8, listTop, W - 16, listH);
        if (lvSrv != null) lvSrv.SetBounds(8, listTop, W - 16, listH);
        if (lvSrv != null && lvSrv.Columns.Count == 7)
        {
            bool wide = (W >= 840);
            int wAlias = wide ? 90 : 84;
            int wMap = wide ? 104 : 84;
            int wRound = wide ? 116 : 110;
            int wPing = 66;
            int wPl = wide ? 102 : 98;
            int wAddr = wide ? 158 : 152;
            int wReal = Math.Max(110, W - 16 - wAlias - wMap - wRound - wPing - wPl - wAddr - 26);
            lvSrv.Columns[0].Width = wAlias;
            lvSrv.Columns[1].Width = wReal;
            lvSrv.Columns[2].Width = wMap;
            lvSrv.Columns[3].Width = wRound;
            lvSrv.Columns[4].Width = wPing;
            lvSrv.Columns[5].Width = wPl;
            lvSrv.Columns[6].Width = wAddr;
        }
        else if (lvSrv != null && lvSrv.Columns.Count == 4)
        {
            int wAddr = 156, wPl = 104, wAlias = 106;
            int wReal = W - 16 - wAddr - wPl - wAlias - 26;
            if (wReal < 160) wReal = 160;
            lvSrv.Columns[0].Width = wAlias;
            lvSrv.Columns[1].Width = wReal;
            lvSrv.Columns[2].Width = wPl;
            lvSrv.Columns[3].Width = wAddr;
        }
    }

    int SelectedFavIndex()
    {
        if (lvSrv == null || lvSrv.SelectedIndices.Count == 0) return -1;
        if (lvSrv.FocusedItem != null && lvSrv.FocusedItem.Selected) return lvSrv.FocusedItem.Index;
        return lvSrv.SelectedIndices[0];
    }

    List<int> SelectedIndexList()
    {
        var list = new List<int>();
        if (lvSrv == null) return list;
        foreach (ListViewItem it in lvSrv.SelectedItems) list.Add(it.Index);
        list.Sort();
        return list;
    }

    string SelectedAddr()
    {
        int i = SelectedFavIndex();
        if (i < 0 || i >= lvSrv.Items.Count) return "";
        return Convert.ToString(lvSrv.Items[i].Tag);
    }

    void FillSrvList() { FillSrvList(null); }

    void FillSrvList(string selectAddr)
    {
        if (lvSrv == null) return;

        Interlocked.Increment(ref favVersion);
        favPending = 0;
        favDirty = false;
        if (btnRefreshFav != null) { btnRefreshFav.Enabled = true; btnRefreshFav.Text = "↻ 刷新人数"; }

        var checks = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        string oldSel = SelectedAddr();
        for (int i = 0; i < lvSrv.Items.Count; i++)
        {
            string t = Convert.ToString(lvSrv.Items[i].Tag);
            if (t != null) checks[t] = lvSrv.Items[i].Checked;
        }
        if (string.IsNullOrEmpty(selectAddr)) selectAddr = oldSel;

        suppressListCheck = true;
        lvSrv.BeginUpdate();
        lvSrv.Items.Clear();
        favCount = new int[favList.Length];
        favMax = new int[favList.Length];
        favName = new string[favList.Length];
        favMap = new string[favList.Length];
        favPing = new int[favList.Length];
        for (int i = 0; i < favList.Length; i++)
        {
            favCount[i] = -2;      // -2 = 还没查过（显示 —），-1 = 查询失败
            favMax[i] = 0;
            favName[i] = "";
            favMap[i] = "";
            favPing[i] = -1;
            string addr = AddrOf(favList[i]);
            string[] parts = favList[i].Split('|');
            string nm = (parts.Length > 1) ? parts[1].Trim() : "";
            string cached = (parts.Length > 2) ? parts[2].Trim() : "";
            if (cached.Length > 0) favName[i] = cached;

            var it = new ListViewItem(nm);
            it.UseItemStyleForSubItems = false;
            it.SubItems.Add(cached.Length > 0 ? cached : "—");
            it.SubItems.Add("—");
            it.SubItems.Add("—");
            it.SubItems.Add("—");
            it.SubItems.Add("—");
            it.SubItems.Add(addr);
            it.Tag = addr;
            bool want;
            if (chkPrefAuthoritative) want = chkPref.Contains(addr);   // 刚读完 ini：以文件为准
            else if (checks.ContainsKey(addr)) want = checks[addr];    // 运行中重建：保持现状
            else if (chkPrefLoaded) want = chkPref.Contains(addr);
            else want = true;                                          // 从没存过 → 默认全选
            it.Checked = want;
            lvSrv.Items.Add(it);
            UpdateSrvRow(i);
        }
        lvSrv.EndUpdate();
        suppressListCheck = false;
        chkPrefAuthoritative = false;

        int sel = -1;
        for (int i = 0; i < lvSrv.Items.Count; i++)
            if (string.Equals(Convert.ToString(lvSrv.Items[i].Tag), selectAddr, StringComparison.OrdinalIgnoreCase)) { sel = i; break; }
        if (sel < 0 && lvSrv.Items.Count > 0) sel = 0;
        if (sel >= 0)
        {
            lvSrv.Items[sel].Selected = true;
            lvSrv.Items[sel].Focused = true;
            lvSrv.EnsureVisible(sel);
            pendingSelAddr = Convert.ToString(lvSrv.Items[sel].Tag);
        }
        UpdateJoinHint();
        RefreshTimerAutoServerCombo();
    }

    void UpdateSrvRow(int i)
    {
        if (lvSrv == null || i < 0 || i >= lvSrv.Items.Count || i >= favCount.Length || i >= favList.Length) return;
        ListViewItem it = lvSrv.Items[i];
        it.UseItemStyleForSubItems = false;

        string[] parts = favList[i].Split('|');
        string alias = (parts.Length > 1) ? parts[1].Trim() : "";
        string addr = parts[0].Trim();
        bool isCurrentTarget = (typingOn || slotWatchOn) && autoOn && !string.IsNullOrEmpty(currentTargetAddr)
            && string.Equals(addr, currentTargetAddr, StringComparison.OrdinalIgnoreCase);

        string col0 = isCurrentTarget ? ("▶ " + (alias.Length > 0 ? alias : "目标服")) : alias;
        if (it.SubItems[0].Text != col0) it.SubItems[0].Text = col0;
        Color rowBg = IsDark ? Color.FromArgb(13, 17, 23) : Color.White;
        it.BackColor = rowBg;
        it.SubItems[0].BackColor = rowBg;
        it.SubItems[1].BackColor = rowBg;
        it.SubItems[2].BackColor = rowBg;
        it.SubItems[4].BackColor = rowBg;
        it.SubItems[6].BackColor = rowBg;
        it.SubItems[0].ForeColor = isCurrentTarget
            ? (IsDark ? Color.FromArgb(88, 166, 255) : Color.FromArgb(24, 64, 128))
            : (IsDark ? Color.FromArgb(230, 237, 243) : Color.FromArgb(30, 41, 59));
        it.SubItems[0].Font = TrackFont("Microsoft YaHei UI", 9f, isCurrentTarget ? FontStyle.Bold : FontStyle.Regular);

        string rname = (i < favName.Length && favName[i] != null) ? favName[i].Trim() : "";
        if (rname.Length == 0) rname = "—";
        if (it.SubItems[1].Text != rname) it.SubItems[1].Text = rname;
        it.SubItems[1].ForeColor = IsDark ? Color.FromArgb(201, 209, 217) : Color.FromArgb(51, 65, 85);

        // 地图列
        string mp = (i < favMap.Length && !string.IsNullOrEmpty(favMap[i])) ? favMap[i] : "—";
        if (it.SubItems[2].Text != mp) it.SubItems[2].Text = mp;
        it.SubItems[2].ForeColor = ThemePalette.TextSecondary;

        // 回合列（状态站中转缓存 + 本地秒推算）
        ApplySrvRoundSubItem(addr, it, rowBg, System.Diagnostics.Stopwatch.GetTimestamp());

        // 延迟列
        int ping = (i < favPing.Length) ? favPing[i] : -1;
        string pingTxt = (ping > 0) ? (ping + "ms") : "—";
        if (it.SubItems[4].Text != pingTxt) it.SubItems[4].Text = pingTxt;
        it.SubItems[4].ForeColor = (ping <= 0) ? ThemePalette.TextMuted
            : (ping < 65 ? ThemePalette.Success : (ping < 140 ? ThemePalette.Warning : ThemePalette.Danger));

        string txt;
        Color fg;
        Color bg = rowBg;
        bool boldCount = false;
        int[] capTag = null;
        if (favCount[i] == -3)
        {
            txt = "查询中…";
            fg = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(100, 116, 139);
        }
        else if (favCount[i] == -2)
        {
            txt = "—";
            fg = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(140, 148, 160);
        }
        else if (favCount[i] < 0)
        {
            txt = "超时/失败";
            fg = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(140, 148, 160);
        }
        else
        {
            bool full = favMax[i] > 0 && favCount[i] >= favMax[i];
            txt = favCount[i] + "/" + favMax[i] + (full ? " [满]" : " [空]");
            capTag = new int[] { favCount[i], favMax[i] };
            if (IsDark)
            {
                fg = full ? Color.FromArgb(255, 161, 152) : Color.FromArgb(126, 231, 135);
                bg = full ? Color.FromArgb(68, 28, 34) : Color.FromArgb(22, 58, 38);
            }
            else
            {
                fg = full ? Color.FromArgb(185, 28, 28) : Color.FromArgb(21, 128, 61);
                bg = full ? Color.FromArgb(254, 226, 226) : Color.FromArgb(220, 252, 231);
            }
            boldCount = true;
        }
        if (it.SubItems[5].Text != txt) it.SubItems[5].Text = txt;
        it.SubItems[5].ForeColor = fg;
        it.SubItems[5].BackColor = bg;
        it.SubItems[5].Tag = capTag;
        it.SubItems[5].Font = TrackFont("Microsoft YaHei UI", 9f, boldCount ? FontStyle.Bold : FontStyle.Regular);

        it.SubItems[6].ForeColor = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(100, 116, 139);
        if (lvSrv.IsHandleCreated) lvSrv.Invalidate(it.Bounds);
    }

    bool ApplySrvRoundSubItem(string addr, ListViewItem it, Color rowBg, long nowTicks)
    {
        if (it == null || it.SubItems.Count < 4) return false;
        ServerRoundState st = null;
        if (!string.IsNullOrEmpty(addr)) srvRoundMap.TryGetValue(addr, out st);
        int kind;
        string rtxt = FormatRoundCell(st, nowTicks, out kind);
        Color rfg = ThemePalette.TextMuted;
        Color rbg = rowBg;
        bool rbold = false;
        if (kind == 1)
        {
            rfg = IsDark ? Color.FromArgb(125, 190, 255) : Color.FromArgb(24, 78, 148);
        }
        else if (kind == 2)
        {
            rfg = IsDark ? Color.FromArgb(253, 186, 116) : Color.FromArgb(194, 65, 12);
            rbg = IsDark ? Color.FromArgb(72, 34, 24) : Color.FromArgb(255, 237, 213);
            rbold = true;
        }

        var sub = it.SubItems[3];
        bool changed = (sub.Text != rtxt) || (sub.BackColor != rbg) || (sub.ForeColor != rfg);
        if (sub.Text != rtxt) sub.Text = rtxt;
        sub.ForeColor = rfg;
        sub.BackColor = rbg;
        sub.Font = TrackFont("Microsoft YaHei UI", 8.8f, rbold ? FontStyle.Bold : FontStyle.Regular);
        return changed;
    }

    void RefreshSrvRoundCells()
    {
        if (lvSrv == null || lvSrv.Items.Count == 0) return;
        Color rowBg = IsDark ? Color.FromArgb(13, 17, 23) : Color.White;
        long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < lvSrv.Items.Count; i++)
        {
            ListViewItem it = lvSrv.Items[i];
            string addr = Convert.ToString(it.Tag) ?? "";
            if (ApplySrvRoundSubItem(addr, it, rowBg, nowTicks) && lvSrv.IsHandleCreated)
            {
                try
                {
                    if (it.SubItems.Count > 3) lvSrv.Invalidate(it.SubItems[3].Bounds);
                }
                catch { }
            }
        }
    }

    void RefreshServerStatusAsync(bool force)
    {
        DateTime now = DateTime.Now;
        if (!force && srvStatusBackoffUntil > now) return;
        if (force && lastSrvStatusAt != DateTime.MinValue && (now - lastSrvStatusAt).TotalSeconds < 5.0) return;
        double minIntervalSec = srvStatusFallbackMode ? 30.0 : 20.0;
        if (!force && lastSrvStatusAt != DateTime.MinValue && (now - lastSrvStatusAt).TotalSeconds < minIntervalSec) return;
        if (Interlocked.CompareExchange(ref srvStatusBusy, 1, 0) != 0) return;

        lastSrvStatusAt = now;
        ThreadPool.QueueUserWorkItem(delegate
        {
            Dictionary<string, ServerRoundState> parsed = null;
            bool usedFallback = false;
            string errMsg = null;
            try
            {
                long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                parsed = FetchServerStatusWithFallback(
                    delegate(string targetUrl) { return HttpGetStatusText(targetUrl, 4500); },
                    nowTicks, out usedFallback, out errMsg);
            }
            catch (Exception ex)
            {
                errMsg = ex.Message;
            }

            if (isClosing || IsDisposed)
            {
                Interlocked.Exchange(ref srvStatusBusy, 0);
                return;
            }

            SafeBeginInvoke(delegate
            {
                Interlocked.Exchange(ref srvStatusBusy, 0);
                if (parsed == null)
                {
                    srvStatusBackoffUntil = DateTime.Now.AddSeconds(30);
                    Native.Log("srv status failed: " + (errMsg ?? "empty"));
                    return;
                }
                srvStatusBackoffUntil = DateTime.MinValue;
                if (usedFallback && !srvStatusFallbackMode)
                    Native.Log("srv status fallback to direct (" + errMsg + ")");
                else if (!usedFallback && srvStatusFallbackMode)
                    Native.Log("srv status recovered to proxy");
                srvStatusFallbackMode = usedFallback;
                MergeServerRoundStates(srvRoundMap, parsed);
                RefreshSrvRoundCells();
                if (timerAutoSync) SyncTimerFromServerStatus(false);
                UpdateJoinHint();
            });
        });
    }

    void RefreshActiveTargetRowHighlight()
    {
        if (lvSrv == null) return;
        for (int i = 0; i < lvSrv.Items.Count && i < favList.Length; i++)
            UpdateSrvRow(i);
    }

    void SortSrvListByColumn(int col)
    {
        if (lvSrv == null || favList.Length <= 1 || favPending > 0) return;
        if (srvSortCol == col) srvSortAsc = !srvSortAsc;
        else { srvSortCol = col; srvSortAsc = true; }

        int n = favList.Length;
        var checks = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < lvSrv.Items.Count; i++)
        {
            string a = Convert.ToString(lvSrv.Items[i].Tag);
            if (a != null) checks[a] = lvSrv.Items[i].Checked;
        }
        string selAddr = SelectedAddr();

        int[] order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;

        Array.Sort(order, delegate(int a, int b)
        {
            int cmp = 0;
            if (col == 0)
            {
                string[] pa = favList[a].Split('|');
                string[] pb = favList[b].Split('|');
                string aa = pa.Length > 1 ? pa[1] : "";
                string ab = pb.Length > 1 ? pb[1] : "";
                cmp = string.Compare(aa, ab, StringComparison.CurrentCultureIgnoreCase);
            }
            else if (col == 1)
            {
                string na = a < favName.Length ? (favName[a] ?? "") : "";
                string nb = b < favName.Length ? (favName[b] ?? "") : "";
                cmp = string.Compare(na, nb, StringComparison.CurrentCultureIgnoreCase);
            }
            else if (col == 2)
            {
                string ma = a < favMap.Length ? (favMap[a] ?? "") : "";
                string mb = b < favMap.Length ? (favMap[b] ?? "") : "";
                cmp = string.Compare(ma, mb, StringComparison.OrdinalIgnoreCase);
            }
            else if (col == 3)
            {
                ServerRoundState sa = null, sb = null;
                srvRoundMap.TryGetValue(AddrOf(favList[a]), out sa);
                srvRoundMap.TryGetValue(AddrOf(favList[b]), out sb);
                long nowT = System.Diagnostics.Stopwatch.GetTimestamp();
                int la = (sa != null) ? sa.GetLiveRemainSec(nowT) : -1;
                int lb = (sb != null) ? sb.GetLiveRemainSec(nowT) : -1;
                int ra = (la >= 0) ? 0 : (sa != null ? 1 : 2);
                int rb = (lb >= 0) ? 0 : (sb != null ? 1 : 2);
                if (ra != rb) cmp = ra - rb;
                else if (la != lb) cmp = la.CompareTo(lb);
                else cmp = ((sa != null && sa.RoundsLeft >= 0) ? sa.RoundsLeft : 999).CompareTo((sb != null && sb.RoundsLeft >= 0) ? sb.RoundsLeft : 999);
            }
            else if (col == 4)
            {
                int pa = (a < favPing.Length && favPing[a] > 0) ? favPing[a] : int.MaxValue;
                int pb = (b < favPing.Length && favPing[b] > 0) ? favPing[b] : int.MaxValue;
                cmp = pa.CompareTo(pb);
            }
            else if (col == 5)
            {
                // 按空位优先级排序：有空位(0) < 满员(1) < 未查/失败(2)
                int rankA = (favCount[a] >= 0 && favMax[a] > 0) ? (favCount[a] < favMax[a] ? 0 : 1) : 2;
                int rankB = (favCount[b] >= 0 && favMax[b] > 0) ? (favCount[b] < favMax[b] ? 0 : 1) : 2;
                if (rankA != rankB) cmp = rankA - rankB;
                else cmp = favCount[b] - favCount[a];
            }
            else
            {
                cmp = string.Compare(AddrOf(favList[a]), AddrOf(favList[b]), StringComparison.OrdinalIgnoreCase);
            }
            return srvSortAsc ? cmp : -cmp;
        });

        string[] newFav = new string[n];
        int[] newCnt = new int[n];
        int[] newMax = new int[n];
        string[] newNam = new string[n];
        string[] newMap = new string[n];
        int[] newPing = new int[n];
        for (int i = 0; i < n; i++)
        {
            int old = order[i];
            newFav[i] = favList[old];
            newCnt[i] = old < favCount.Length ? favCount[old] : -2;
            newMax[i] = old < favMax.Length ? favMax[old] : 0;
            newNam[i] = old < favName.Length ? favName[old] : "";
            newMap[i] = old < favMap.Length ? favMap[old] : "";
            newPing[i] = old < favPing.Length ? favPing[old] : -1;
        }
        favList = newFav;
        SaveFavs();

        suppressListCheck = true;
        lvSrv.BeginUpdate();
        lvSrv.Items.Clear();
        favCount = newCnt;
        favMax = newMax;
        favName = newNam;
        favMap = newMap;
        favPing = newPing;
        for (int i = 0; i < n; i++)
        {
            string addr = AddrOf(favList[i]);
            string[] parts = favList[i].Split('|');
            string nm = (parts.Length > 1) ? parts[1].Trim() : "";
            string cached = favName[i] ?? "";
            var it = new ListViewItem(nm);
            it.UseItemStyleForSubItems = false;
            it.SubItems.Add(cached.Length > 0 ? cached : "—");
            it.SubItems.Add("—");
            it.SubItems.Add("—");
            it.SubItems.Add("—");
            it.SubItems.Add("—");
            it.SubItems.Add(addr);
            it.Tag = addr;
            it.Checked = !checks.ContainsKey(addr) || checks[addr];
            lvSrv.Items.Add(it);
            UpdateSrvRow(i);
        }
        lvSrv.EndUpdate();
        suppressListCheck = false;

        for (int i = 0; i < lvSrv.Items.Count; i++)
        {
            if (string.Equals(Convert.ToString(lvSrv.Items[i].Tag), selAddr, StringComparison.OrdinalIgnoreCase))
            {
                lvSrv.Items[i].Selected = true;
                lvSrv.Items[i].Focused = true;
                break;
            }
        }
        SyncActiveTargets();
        UpdateJoinHint();
        RefreshTimerAutoServerCombo();
    }

    void UpdateJoinHint()
    {
        if (lblJoinHint == null) return;
        string a = SelectedAddr();
        string selTxt = (a.Length == 0) ? "（未选中）" : a;
        int ix = SelectedFavIndex();
        if (ix >= 0 && ix < favCount.Length && favCount[ix] >= 0)
        {
            bool full = favMax[ix] > 0 && favCount[ix] >= favMax[ix];
            selTxt += string.Format("　在线 {0}/{1} {2}", favCount[ix], favMax[ix], full ? "[满员]" : "[有空位]");
        }
        ServerRoundState selRound = null;
        if (a.Length > 0 && srvRoundMap.TryGetValue(a, out selRound) && selRound != null)
        {
            int rk;
            string rs = FormatRoundCell(selRound, System.Diagnostics.Stopwatch.GetTimestamp(), out rk);
            if (!string.IsNullOrEmpty(rs) && rs != "—")
                selTxt += "　回合：" + rs;
        }
        int nchk = 0;
        if (lvSrv != null) for (int i = 0; i < lvSrv.Items.Count; i++) if (lvSrv.Items[i].Checked) nchk++;
        int total = (lvSrv == null) ? 0 : lvSrv.Items.Count;
        string mode;
        int m = JoinModeIdx;
        if (m == 3)
        {
            string vipTxt = (slotHasVip == 1) ? "有 VIP（剩 ≥1 空位即进）" : "无 VIP（避开 8 预留位，需 >8 空位）";
            int pollMs = SlotPollMsFromIndex(slotPollIdx);
            string pollTxt = (pollMs < 1000 ? (pollMs / 1000.0).ToString("0.#") : (pollMs / 1000).ToString()) + " 秒查一次";
            string afterTxt = (slotAfterMode == 1) ? "失败后 35 秒重试" : "触发后停止";
            if (autoOn && slotWatchOn)
            {
                long secElapsed = Math.Max(0, (long)((System.Diagnostics.Stopwatch.GetTimestamp() - slotWatchStartedTicks) / (double)System.Diagnostics.Stopwatch.Frequency));
                TimeSpan ts = TimeSpan.FromSeconds(secElapsed);
                string durStr = string.Format("{0:00}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
                int tCount = (targets == null) ? 0 : targets.Count;
                int remCd = SlotWatchCooldownRemainSec();
                string stTxt = (remCd > 0)
                    ? ("冷却保护 " + remCd + "s · " + slotWatchLastEvent)
                    : (string.IsNullOrEmpty(slotWatchLastEvent) ? "后台等空位中…" : slotWatchLastEvent);
                lblJoinHint.Text = string.Format(
                    "自动进服中 {0} · 监听 {1} 服 · 第 {2} 轮（正常 {3} / 超时 {4}）\r\n状态：{5}　｜　{6} · {7}",
                    durStr, tCount, slotWatchRounds, slotWatchOkCount, slotWatchFailCount,
                    stTxt, vipTxt, afterTxt);
                return;
            }
            lblJoinHint.Text = string.Format(
                "已勾选 {0} / {1} 个服　｜　{2} · 每 {3} · {4}\r\n满员期间只在后台查人数、不发连接请求，不会触发 30 秒冷却；空位达标后走 Steam 后台直连",
                nchk, total, vipTxt, pollTxt, afterTxt);
            if (lblListHint != null && total == 0)
                lblListHint.Text = "列表为空：请在下方填写 IP:端口 后点击“★ 加入收藏”，或复制地址后点击“粘贴加服”";
            return;
        }
        if (m == 0) mode = "古法挤服 · 连按回车：在游戏内点“连接”保持满员弹窗，切回游戏按 " + KeyName(2) + " 自动回车重连";
        else if (m == 2) mode = "古法挤服 · 多服轮询：在游戏内按 ~ 开控制台再按 " + KeyName(2) + "，按顺序向勾选服发 connect";
        else mode = "古法挤服 · 单一 IP：在游戏内按 ~ 开控制台再按 " + KeyName(2) + "，连续向选中服发 connect";
        int nsel = (lvSrv == null) ? 0 : lvSrv.SelectedItems.Count;
        string multi = (nsel > 1) ? ("（已选 " + nsel + " 行，单一 IP 将使用当前焦点行）") : "";
        lblJoinHint.Text = string.Format(
            "选中目标：{0}{1}　｜　多服已勾 {2} / {3} 个\r\n{4}",
            selTxt, multi, nchk, total, mode);
        if (lblListHint != null && total == 0 && m != 0)
            lblListHint.Text = "列表为空：请在下方填写 IP:端口 后点击“★ 加入收藏”，或复制地址后点击“粘贴加服”";
    }

    void SetAllChecks(bool on)
    {
        if (lvSrv == null) return;
        suppressListCheck = true;
        lvSrv.BeginUpdate();
        for (int i = 0; i < lvSrv.Items.Count; i++) lvSrv.Items[i].Checked = on;
        lvSrv.EndUpdate();
        suppressListCheck = false;
        SyncActiveTargets();
        UpdateJoinHint();
        RefreshUi(false);
    }

    int favPending = 0;
    // 启动首刷的补查：只对失败的服再查一次，手动刷新不补
    bool bootRefresh = false;
    System.Windows.Forms.Timer retryTimer;
    System.Collections.Generic.List<int> retryList = new System.Collections.Generic.List<int>();
    int retryPos = 0;
    bool favDirty = false;

    void RefreshAllFavs()
    {
        if (lvSrv == null) return;
        if (favList.Length == 0)
        {
            toast.ShowText("列表是空的，先加一个服务器");
            return;
        }
        if (favPending > 0) return;

        RefreshServerStatusAsync(true);

        int myVer = Interlocked.Increment(ref favVersion);
        favPending = favList.Length;
        favDirty = false;
        if (btnRefreshFav != null) { btnRefreshFav.Enabled = false; btnRefreshFav.Text = "刷新中…"; }
        for (int i = 0; i < favList.Length && i < lvSrv.Items.Count; i++)
        {
            favCount[i] = -3;
            UpdateSrvRow(i);
        }
        UpdateJoinHint();

        for (int i = 0; i < favList.Length; i++)
        {
            int fi = i;
            string addrQ = AddrOf(favList[i]);
            int colon = addrQ.LastIndexOf(':');
            int pn2;
            if (colon <= 0 || !int.TryParse(addrQ.Substring(colon + 1), out pn2))
            {
                DoneOneFav(myVer, fi, addrQ, false, 0, 0, "", "", -1);
                continue;
            }
            string host2 = addrQ.Substring(0, colon).Trim();
            Task.Run(delegate
            {
                string nm2 = "", mp2 = "";
                int p3 = 0, m3 = 0, png2 = -1;
                bool ok2 = false;
                try { ok2 = A2SQuery(host2, pn2, 1400, out nm2, out mp2, out png2, out p3, out m3); }
                catch { ok2 = false; }
                int pv = ok2 ? p3 : 0, mv = ok2 ? m3 : 0, pgv = ok2 ? png2 : -1;
                bool okv = ok2;
                string nmv = ok2 ? nm2 : "";
                string mpv = ok2 ? mp2 : "";
                SafeBeginInvoke(delegate { DoneOneFav(myVer, fi, addrQ, okv, pv, mv, nmv, mpv, pgv); });
            });
        }
    }

    // 启动首刷后，把失败的服再串行补查一遍（间隔 350ms、超时 2.5s），避免并发丢包
    void StartRetryFailedFavs()
    {
        retryList.Clear();
        for (int i = 0; i < favCount.Length; i++)
            if (favCount[i] < 0) retryList.Add(i);
        if (retryList.Count == 0) return;
        Native.Log("startup retry: " + retryList.Count + " failed servers");
        retryPos = 0;
        if (retryTimer == null)
        {
            retryTimer = new System.Windows.Forms.Timer(uiComponents);
            retryTimer.Interval = 350;
            retryTimer.Tick += delegate { RetryNextFav(); };
        }
        retryTimer.Start();
    }

    void RetryNextFav()
    {
        if (isClosing || retryPos >= retryList.Count)
        {
            if (retryTimer != null) retryTimer.Stop();
            Native.Log("startup retry done");
            return;
        }
        int i = retryList[retryPos++];
        if (i < 0 || i >= favList.Length || i >= favCount.Length) return;
        string addrQ = AddrOf(favList[i]);
        int colon = addrQ.LastIndexOf(':');
        int pn2;
        if (colon <= 0 || !int.TryParse(addrQ.Substring(colon + 1), out pn2)) return;
        string host2 = addrQ.Substring(0, colon).Trim();
        int fi = i;
        int myVer = favVersion;
        Task.Run(delegate
        {
            string nm2 = "", mp2 = "";
            int p3 = 0, m3 = 0, png2 = -1;
            bool ok2 = false;
            try { ok2 = A2SQuery(host2, pn2, 2500, out nm2, out mp2, out png2, out p3, out m3); }
            catch { ok2 = false; }
            if (!ok2) return;                       // 还失败就保留「超时/失败」
            int pv = p3, mv = m3, pgv = png2;
            string nmv = nm2, mpv = mp2;
            SafeBeginInvoke(delegate
            {
                if (myVer != favVersion) return;
                if (fi < 0 || fi >= favCount.Length) return;
                favCount[fi] = pv;
                favMax[fi] = mv;
                if (fi < favMap.Length) favMap[fi] = mpv;
                if (fi < favPing.Length) favPing[fi] = pgv;
                if (!string.IsNullOrEmpty(nmv) && fi < favName.Length) favName[fi] = nmv;
                if (CacheSrvName(fi, nmv)) SaveFavs();
                UpdateSrvRow(fi);
                UpdateJoinHint();
                Native.Log("startup retry ok: " + addrQ + " " + pv + "/" + mv);
            });
        });
    }

    void QueryFavOne(int i)
    {
        if (i < 0 || i >= favList.Length || i >= favCount.Length) return;
        int myVer = favVersion;
        string addrQ = AddrOf(favList[i]);
        int colon = addrQ.LastIndexOf(':');
        int pn2;
        if (colon <= 0 || !int.TryParse(addrQ.Substring(colon + 1), out pn2))
        {
            favCount[i] = -1;
            UpdateSrvRow(i);
            return;
        }
        string host2 = addrQ.Substring(0, colon).Trim();
        int fi = i;
        favCount[fi] = -3;
        UpdateSrvRow(fi);

        Task.Run(delegate
        {
            string nm2 = "", mp2 = "";
            int p3 = 0, m3 = 0, png2 = -1;
            bool ok2 = false;
            try { ok2 = A2SQuery(host2, pn2, 850, out nm2, out mp2, out png2, out p3, out m3); }
            catch { ok2 = false; }
            int pv = ok2 ? p3 : 0, mv = ok2 ? m3 : 0, pgv = ok2 ? png2 : -1;
            bool okv = ok2;
            SafeBeginInvoke(delegate
            {
                if (myVer != favVersion || fi >= favCount.Length || fi >= favList.Length) return;
                if (!string.Equals(AddrOf(favList[fi]), addrQ, StringComparison.OrdinalIgnoreCase)) return;
                favCount[fi] = okv ? pv : -1;
                favMax[fi] = okv ? mv : 0;
                if (fi < favMap.Length) favMap[fi] = okv ? mp2 : "";
                if (fi < favPing.Length) favPing[fi] = okv ? pgv : -1;
                if (okv && fi < favName.Length && !string.IsNullOrEmpty(nm2)) favName[fi] = nm2;
                if (okv && CacheSrvName(fi, nm2)) SaveFavs();
                UpdateSrvRow(fi);
                if (fi == SelectedFavIndex()) UpdateJoinHint();
            });
        });
    }

    bool CacheSrvName(int i, string name)
    {
        if (i < 0 || i >= favList.Length) return false;
        name = (name == null) ? "" : CleanCtrl(name.Replace('|', ' ').Trim(), true);
        if (name.Length == 0) return false;
        string[] parts = favList[i].Split('|');
        string cur = (parts.Length > 2) ? parts[2].Trim() : "";
        if (cur == name) return false;
        string alias = (parts.Length > 1) ? parts[1].Trim() : "";
        string addr = parts[0].Trim();
        favList[i] = addr + "|" + alias + "|" + name;
        return true;
    }

    void DoneOneFav(int ver, int fi, string expectedAddr, bool ok, int players, int maxP, string srvName, string mapName, int pingMs)
    {
        if (ver != favVersion) return;
        if (fi >= 0 && fi < favCount.Length && fi < favList.Length
            && string.Equals(AddrOf(favList[fi]), expectedAddr, StringComparison.OrdinalIgnoreCase))
        {
            favCount[fi] = ok ? players : -1;
            favMax[fi] = ok ? maxP : 0;
            if (fi < favMap.Length) favMap[fi] = ok ? (mapName ?? "") : "";
            if (fi < favPing.Length) favPing[fi] = ok ? pingMs : -1;
            if (ok && fi < favName.Length && !string.IsNullOrEmpty(srvName)) favName[fi] = srvName;
            if (ok && CacheSrvName(fi, srvName)) favDirty = true;
            UpdateSrvRow(fi);
        }
        if (favPending > 0) favPending--;
        if (favPending <= 0)
        {
            favPending = 0;
            if (bootRefresh)
            {
                bootRefresh = false;
                StartRetryFailedFavs();
            }
            if (favDirty) { favDirty = false; SaveFavs(); }
            if (btnRefreshFav != null) { btnRefreshFav.Enabled = true; btnRefreshFav.Text = "↻ 刷新人数"; }
            int openSlots = 0, okTotal = 0;
            for (int k = 0; k < favCount.Length; k++)
            {
                if (favCount[k] >= 0)
                {
                    okTotal++;
                    if (favMax[k] > 0 && favCount[k] < favMax[k]) openSlots++;
                }
            }
            if (okTotal > 0)
                toast.ShowText("刷新完成：" + openSlots + " 个服有空位（共响应 " + okTotal + "/" + favCount.Length + "）");
            UpdateJoinHint();
            RefreshUi(true);
        }
    }

    void AddFavEntry(string addr, string aliasInput, string srvRealName)
    {
        addr = (addr == null) ? "" : addr.Trim();
        if (addr.Length == 0) return;
        for (int i = 0; i < favList.Length; i++)
            if (string.Equals(AddrOf(favList[i]), addr, StringComparison.OrdinalIgnoreCase)) return;

        string alias = (aliasInput == null) ? "" : CleanCtrl(aliasInput.Replace('|', ' ').Trim(), true);
        string real = (srvRealName == null) ? "" : CleanCtrl(srvRealName.Replace('|', ' ').Trim(), true);
        var nf = new string[favList.Length + 1];
        Array.Copy(favList, nf, favList.Length);
        nf[nf.Length - 1] = addr + "|" + alias + "|" + real;
        favList = nf;
        SaveFavs();
        FillSrvList(addr);
        Native.Log("fav add: " + addr + " alias=" + alias + " real=" + real);
        toast.ShowText("已加入收藏：" + (alias.Length > 0 ? alias : (real.Length > 0 ? real : addr)));
        QueryFavOne(SelectedFavIndex());
    }

    void PasteAndAddFav()
    {
        try
        {
            string clip = Clipboard.ContainsText() ? (Clipboard.GetText() ?? "").Trim() : "";
            if (clip.Length == 0)
            {
                toast.ShowText("剪贴板为空，请先复制服务器 IP:端口");
                return;
            }
            // 支持从一段带字的群消息里提取 IP:端口
            Match m = Regex.Match(clip, @"([a-zA-Z0-9\.\-]+:\d{2,5})");
            string candidate = m.Success ? m.Groups[1].Value : clip;
            string host;
            int port;
            if (!ParseHostPort(candidate, out host, out port))
            {
                toast.ShowText("剪贴板里没找到有效的 IP:端口");
                return;
            }
            if (txtNewIp != null) txtNewIp.Text = host + ":" + port;
            AddFavFromBox();
        }
        catch (Exception ex)
        {
            toast.ShowText("读取剪贴板失败：" + ex.Message);
        }
    }

    void AddFavFromBox()
    {
        string ip = (txtNewIp == null) ? "" : txtNewIp.Text.Trim();
        string alias = (txtNewAlias == null) ? "" : txtNewAlias.Text.Trim();
        string host;
        int port;
        if (!ParseHostPort(ip, out host, out port))
        {
            toast.ShowText("格式写成 IP:端口，例如 127.0.0.1:27015");
            return;
        }
        string addr = host + ":" + port;
        for (int i = 0; i < favList.Length; i++)
            if (string.Equals(AddrOf(favList[i]), addr, StringComparison.OrdinalIgnoreCase))
            {
                toast.ShowText("这个地址已经在列表里了");
                return;
            }

        toast.ShowText("正在查询服务器信息…");
        string h = host;
        int p = port;
        string al = alias;
        Task.Run(delegate
        {
            string nm = null;
            try
            {
                string n0;
                int pc, mc;
                if (A2SQuery(h, p, 900, out n0, out pc, out mc)) nm = n0;
            }
            catch { }
            SafeBeginInvoke(delegate
            {
                AddFavEntry(h + ":" + p, al, nm);
                if (txtNewIp != null) txtNewIp.Text = "";
                if (txtNewAlias != null) txtNewAlias.Text = "";
            });
        });
    }

    void DeleteSelectedFav()
    {
        if (lvSrv == null) return;
        var idxs = SelectedIndexList();
        if (idxs.Count == 0)
        {
            toast.ShowText("先在列表里选中要删除的服务器");
            return;
        }
        string what = (idxs.Count == 1) ? AddrOf(favList[idxs[0]]) : (idxs.Count + " 个服务器");
        if (MessageBox.Show(this, "从收藏里删除 " + what + " ？\r\n\r\n（只删本地列表，不影响服务器）",
                "RX 工具箱", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;

        var keep = new List<string>();
        for (int i = 0; i < favList.Length; i++)
            if (!idxs.Contains(i)) keep.Add(favList[i]);
        favList = keep.ToArray();
        SaveFavs();
        FillSrvList();
        SyncActiveTargets();
        Native.Log("fav del " + idxs.Count + " rows");
        toast.ShowText("已删除 " + what);
    }

    internal static bool ParseHostPort(string raw, out string host, out int port)
    {
        host = "";
        port = 0;
        if (raw == null) return false;
        string ip = raw.Trim();
        if (ip.StartsWith("steam://connect/", StringComparison.OrdinalIgnoreCase))
            ip = ip.Substring(16).Trim();
        if (ip.StartsWith("connect ", StringComparison.OrdinalIgnoreCase))
            ip = ip.Substring(8).Trim();
        ip = ip.TrimEnd('/');
        int c = ip.LastIndexOf(':');
        string h = (c > 0) ? ip.Substring(0, c).Trim() : ip;
        string pt = (c > 0) ? ip.Substring(c + 1).Trim() : "27015";
        int pv;
        if (h.Length == 0 || h.Length > 253 || !int.TryParse(pt, out pv) || pv <= 0 || pv > 65535) return false;
        for (int i = 0; i < h.Length; i++)
        {
            char ch = h[i];
            bool okCh = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'z')
                     || (ch >= 'A' && ch <= 'Z') || ch == '.' || ch == '-';
            if (!okCh) return false;
        }
        host = h;
        port = pv;
        return true;
    }

    void EditSelectedFav()
    {
        int ix = SelectedFavIndex();
        if (ix < 0 || ix >= favList.Length)
        {
            toast.ShowText("先在列表里选中要编辑的服务器");
            return;
        }
        ShowEditFav(ix);
    }

    void ShowEditFav(int ix)
    {
        if (ix < 0 || ix >= favList.Length) return;
        string[] parts = favList[ix].Split('|');
        string oldAddr = parts[0].Trim();
        string oldAlias = (parts.Length > 1) ? parts[1].Trim() : "";
        string oldName = (parts.Length > 2) ? parts[2].Trim() : "";

        DialogResult dr;
        string alias;
        string rawIp;
        using (var f = new Form())
        {
            f.Text = "编辑收藏 · " + oldAddr;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterParent;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ShowInTaskbar = false;
            f.ClientSize = new Size(470, 240);
            f.BackColor = Color.White;
            f.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);

            var l1 = new Label();
            l1.Text = "备注名（列表里显示的短名字，留空则清空备注）";
            l1.ForeColor = Color.FromArgb(70, 80, 95);
            l1.SetBounds(14, 12, 440, 20);
            f.Controls.Add(l1);

            var tAlias = new TextBox();
            tAlias.SetBounds(14, 34, 440, 26);
            tAlias.Text = oldAlias;
            f.Controls.Add(tAlias);

            var l2 = new Label();
            l2.Text = "IP:端口（服务器换 IP 就改这里）";
            l2.ForeColor = Color.FromArgb(70, 80, 95);
            l2.SetBounds(14, 72, 440, 20);
            f.Controls.Add(l2);

            var tIp = new TextBox();
            tIp.SetBounds(14, 94, 440, 26);
            tIp.Text = oldAddr;
            f.Controls.Add(tIp);

            var hint = new Label();
            hint.Text = "改 IP 会自动重新探测真名和人数；备注名只影响显示，不影响连接。";
            hint.ForeColor = Color.FromArgb(120, 126, 136);
            hint.SetBounds(14, 128, 440, 40);
            f.Controls.Add(hint);

            var bOk = new Button();
            bOk.Text = "保存";
            bOk.SetBounds(262, 194, 92, 32);
            bOk.DialogResult = DialogResult.OK;
            f.Controls.Add(bOk);

            var bNo = new Button();
            bNo.Text = "取消";
            bNo.SetBounds(366, 194, 88, 32);
            bNo.DialogResult = DialogResult.Cancel;
            f.Controls.Add(bNo);

            f.AcceptButton = bOk;
            f.CancelButton = bNo;
            ThemeDialog(f);
            tAlias.SelectAll();
            tAlias.Focus();

            dr = f.ShowDialog(this);
            alias = CleanCtrl(tAlias.Text.Replace('|', ' ').Trim(), true);
            rawIp = tIp.Text.Trim();
        }
        if (dr != DialogResult.OK) return;

        string newHost;
        int newPort;
        if (!ParseHostPort(rawIp, out newHost, out newPort))
        {
            toast.ShowText("IP 格式不对：写成 IP:端口，例如 1.2.3.4:27015");
            return;
        }
        string newAddr = newHost + ":" + newPort;
        bool addrChanged = !string.Equals(newAddr, oldAddr, StringComparison.OrdinalIgnoreCase);

        if (addrChanged)
        {
            for (int i = 0; i < favList.Length; i++)
            {
                if (i == ix) continue;
                if (string.Equals(AddrOf(favList[i]), newAddr, StringComparison.OrdinalIgnoreCase))
                {
                    toast.ShowText("列表里已经有 " + newAddr + " 了");
                    return;
                }
            }
        }

        favList[ix] = newAddr + "|" + alias + "|" + (addrChanged ? "" : oldName);
        SaveFavs();
        FillSrvList(newAddr);
        SyncActiveTargets();
        Native.Log("fav edit: " + oldAddr + " -> " + favList[ix]);
        if (!addrChanged)
        {
            toast.ShowText(alias.Length > 0 ? ("已保存备注名：" + alias) : "已清空备注名");
            return;
        }
        toast.ShowText("已改到 " + newAddr + "，正在重新探测");
        for (int i = 0; i < favList.Length; i++)
            if (string.Equals(AddrOf(favList[i]), newAddr, StringComparison.OrdinalIgnoreCase)) { QueryFavOne(i); break; }
    }

    void SetChecksOnSelection(bool on)
    {
        if (lvSrv == null) return;
        var idxs = SelectedIndexList();
        if (idxs.Count == 0)
        {
            toast.ShowText("先选中几行");
            return;
        }
        suppressListCheck = true;
        for (int k = 0; k < idxs.Count; k++)
            if (idxs[k] < lvSrv.Items.Count) lvSrv.Items[idxs[k]].Checked = on;
        suppressListCheck = false;
        SyncActiveTargets();
        UpdateJoinHint();
        RefreshUi(false);
    }

    void RefreshSelectedFavs()
    {
        var idxs = SelectedIndexList();
        if (idxs.Count == 0)
        {
            toast.ShowText("先选中几行");
            return;
        }
        for (int k = 0; k < idxs.Count; k++) QueryFavOne(idxs[k]);
        toast.ShowText("正在刷新 " + idxs.Count + " 个服务器的人数…");
    }

    internal static List<string[]> ParseRemoteServersText(string raw)
    {
        var list = new List<string[]>();
        if (string.IsNullOrEmpty(raw)) return list;
        string text = raw.Trim().TrimStart('\uFEFF');
        if (text.Length == 0) return list;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Action<string, string> addPair = delegate(string rawAddr, string rawAlias)
        {
            string addr = (rawAddr ?? "").Trim();
            string alias = (rawAlias ?? "").Replace("|", " ").Replace("\r", "").Replace("\n", "").Replace("\t", " ").Trim();
            if (addr.Length == 0 || addr.IndexOfAny(new char[] { ' ', '\t', '\r', '\n', '/', '|' }) >= 0) return;
            int colon = addr.LastIndexOf(':');
            if (colon <= 0 || colon >= addr.Length - 1) return;
            string host = addr.Substring(0, colon).Trim();
            if (host.Length == 0) return;
            int port;
            if (!int.TryParse(addr.Substring(colon + 1), out port) || port < 1 || port > 65535) return;
            if (!seen.Add(addr)) return;
            list.Add(new string[] { addr, alias });
        };

        if (text.StartsWith("[", StringComparison.Ordinal) || text.StartsWith("{", StringComparison.Ordinal))
        {
            MatchCollection ms = Regex.Matches(text, @"\{[^{}]*\}");
            for (int i = 0; i < ms.Count; i++)
            {
                string obj = ms[i].Value;
                addPair(JsonField(obj, "addr"), JsonField(obj, "alias"));
            }
            return list;
        }

        string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            string ln = lines[i].Trim();
            if (ln.Length == 0 || ln.StartsWith("#", StringComparison.Ordinal)) continue;
            int bar = ln.IndexOf('|');
            if (bar >= 0) addPair(ln.Substring(0, bar), ln.Substring(bar + 1));
            else addPair(ln, "");
        }
        return list;
    }

    internal static string[] MergeOnlineServers(string[] existing, List<string[]> incoming, out int addedCount)
    {
        addedCount = 0;
        var merged = new List<string>();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (existing != null)
        {
            for (int i = 0; i < existing.Length; i++)
            {
                string raw = (existing[i] ?? "").Trim();
                if (raw.Length == 0) continue;
                merged.Add(raw);
                string a = AddrOf(raw);
                if (a.Length > 0) known.Add(a);
            }
        }
        if (incoming != null)
        {
            for (int i = 0; i < incoming.Count; i++)
            {
                string[] item = incoming[i];
                if (item == null || item.Length == 0 || string.IsNullOrEmpty(item[0])) continue;
                string addr = item[0].Trim();
                if (!known.Add(addr)) continue;
                string alias = (item.Length > 1 && !string.IsNullOrEmpty(item[1]))
                    ? item[1].Replace("|", " ").Trim() : "";
                merged.Add(alias.Length > 0 ? (addr + "|" + alias) : addr);
                addedCount++;
            }
        }
        return merged.ToArray();
    }

    void TriggerManualServerSync()
    {
        if (!string.IsNullOrEmpty(updLatestServersUrl))
        {
            SyncOnlineServersAsync(updLatestServersUrl, updLatestServersSha, true);
            return;
        }
        if (string.IsNullOrEmpty(updateUrl) || !IsAllowedUpdateUrl(updateUrl))
        {
            if (toast != null) toast.ShowText("未配置线上更新地址");
            return;
        }
        SyncOnlineServersAsync("", "", true);
    }

    void SyncOnlineServersAsync(string srvUrl, string srvSha, bool manual)
    {
        if (!string.IsNullOrEmpty(srvUrl) && !IsAllowedUpdateUrl(srvUrl))
        {
            if (manual && toast != null) toast.ShowText("线上服务器地址不符合安全策略");
            return;
        }
        if (srvSyncBusy)
        {
            if (manual && toast != null) toast.ShowText("正在同步线上列表，请稍候…");
            return;
        }
        srvSyncBusy = true;
        if (manual && btnSyncSrv != null)
        {
            btnSyncSrv.Enabled = false;
            btnSyncSrv.Text = "同步中…";
        }

        string initialUrl = srvUrl ?? "";
        string initialSha = srvSha ?? "";
        string updUrl = updateUrl;

        var th = new Thread(delegate()
        {
            string url = initialUrl;
            string sha = initialSha;
            string errMsg = null;
            bool emptyRemote = false;
            List<string[]> parsed = null;

            try
            {
                if (string.IsNullOrEmpty(url))
                {
                    if (string.IsNullOrEmpty(updUrl) || !IsAllowedUpdateUrl(updUrl))
                        throw new Exception("未配置线上更新地址");
                    string verJson = HttpGetText(updUrl, 10000);
                    url = JsonField(verJson, "serversUrl");
                    sha = JsonField(verJson, "serversSha256");
                    if (string.IsNullOrEmpty(url)) emptyRemote = true;
                }
                if (!emptyRemote)
                {
                    if (!IsAllowedUpdateUrl(url))
                        throw new Exception("线上服务器地址不符合 HTTPS 安全策略");
                    byte[] rawBytes = HttpGetBytesWithFallback(url, 10000, "RXToolbox/" + APP_VERSION_NUM, 256 * 1024);
                    if (!string.IsNullOrEmpty(sha))
                    {
                        if (sha.Length != 64 || !string.Equals(Sha256Bytes(rawBytes), sha, StringComparison.OrdinalIgnoreCase))
                            throw new Exception("服务器列表校验不一致");
                    }
                    parsed = ParseRemoteServersText(Encoding.UTF8.GetString(rawBytes));
                }
            }
            catch (Exception ex)
            {
                errMsg = ex.Message;
                Native.Log("server sync EX: " + ex.Message);
            }

            if (isClosing || IsDisposed)
            {
                srvSyncBusy = false;
                return;
            }

            SafeBeginInvoke(delegate
            {
                srvSyncBusy = false;
                if (btnSyncSrv != null)
                {
                    btnSyncSrv.Enabled = true;
                    btnSyncSrv.Text = "同步线上";
                }
                if (!string.IsNullOrEmpty(url))
                {
                    updLatestServersUrl = url;
                    updLatestServersSha = sha ?? "";
                }
                else if (emptyRemote)
                {
                    updLatestServersUrl = "";
                    updLatestServersSha = "";
                }
                if (errMsg != null)
                {
                    if (manual && toast != null) toast.ShowText("同步线上列表失败：" + errMsg);
                    return;
                }
                if (emptyRemote || parsed == null || parsed.Count == 0)
                {
                    if (manual && toast != null) toast.ShowText("线上暂未发布服务器列表");
                    return;
                }

                int added;
                string[] next = MergeOnlineServers(favList, parsed, out added);
                if (added > 0)
                {
                    string keepSel = SelectedAddr();
                    favList = next;
                    SaveFavs();
                    FillSrvList(keepSel);
                    RefreshAllFavs();
                    UpdateHeaderBar();
                    Native.Log("server sync: added " + added + " (total " + favList.Length + ")");
                    if (toast != null)
                    {
                        toast.ShowText(manual
                            ? ("已同步线上列表：新增 " + added + " 个（已有备注已保留）")
                            : ("已同步线上服务器列表：新增 " + added + " 个"));
                    }
                }
                else if (manual && toast != null)
                {
                    toast.ShowText("线上列表中的服务器均已在收藏中（共 " + favList.Length + " 个）");
                }
            });
        });
        th.IsBackground = true;
        th.Start();
    }
}
