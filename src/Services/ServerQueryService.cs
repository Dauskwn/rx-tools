using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class ServerQueryService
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
        if (port < 1 || port > 65535) return null;
        IPAddress ip;
        if (IPAddress.TryParse(host, out ip))
            return new IPEndPoint(ip, port);
        try
        {
            var resolve = Dns.GetHostAddressesAsync(host);
            if (!resolve.Wait(Math.Max(300, timeoutMs))) return null;
            IPAddress[] addrs = resolve.Result;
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
            IPEndPoint from = new IPEndPoint(ep.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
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

    internal static bool A2SQuery(string host, int port, int timeoutMs, out string name, out int players, out int maxPlayers)
    {
        string dummyMap;
        int dummyPing;
        return A2SQuery(host, port, timeoutMs, out name, out dummyMap, out dummyPing, out players, out maxPlayers);
    }

    internal static bool A2SQuery(string host, int port, int timeoutMs, out string name, out string map, out int pingMs, out int players, out int maxPlayers)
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
            using (var udp = new UdpClient(ep.AddressFamily))
            {
                udp.Client.ReceiveTimeout = timeoutMs;
                udp.Client.SendTimeout = timeoutMs;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                byte[] req = A2SPlayersReq(null);
                udp.Send(req, req.Length, ep);
                IPAddress any = ep.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any;
                IPEndPoint from = new IPEndPoint(any, 0);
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
                    from = new IPEndPoint(any, 0);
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
        return ReadPlayerNames(resp, false);
    }

    // 普通列表允许显示部分结果。自动重试必须逐条核对，包括空名和尾部长度。
    internal static List<string> ReadPlayerNames(byte[] resp, bool strict)
    {
        var list = new List<string>();
        if (resp == null || resp.Length < 6 || !IsSimpleHeader(resp, 0x44)) return list;
        int declared = resp[5];
        int records = 0;
        int p = 6;
        while (p < resp.Length && list.Count < declared + 16)
        {
            records++;
            p++; // skip player chunk index
            if (p >= resp.Length) break;
            int nStart = p;
            while (p < resp.Length && resp[p] != 0) p++;
            if (p >= resp.Length) break;
            string name = Encoding.UTF8.GetString(resp, nStart, Math.Max(0, p - nStart));
            p++; // skip NUL
            if (p + 8 > resp.Length) break;
            p += 8; // skip score + duration
            if (strict || !string.IsNullOrWhiteSpace(name)) list.Add(name);
        }
        if (strict && (records != declared || list.Count != declared || p != resp.Length)) list.Clear();
        return list;
    }

    internal static JoinSession.Roster QueryJoinRoster(string address, string nickname)
    {
        string host, title;
        int port, players, capacity, ping;
        byte[] payload;
        if (!ServerListService.ParseHostPort(address, out host, out port)
            || !A2SQuery(host, port, 1500, out title, out players, out capacity)
            || capacity <= 0 || players < 0 || players > capacity) return JoinSession.Roster.Unknown;
        if (players < capacity) return JoinSession.Roster.NotFull;
        if (!A2SPlayersRawQuery(host, port, 1500, out payload, out ping)) return JoinSession.Roster.Unknown;
        return JoinSession.CheckRoster(nickname, players, capacity, ReadPlayerNames(payload, true));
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

    // 仅在后台线程使用。到期只返回已完成的快照，不释放仍在使用的同步对象。
    internal static T[] QueryBatch<T>(int count, int timeoutMs, Func<int, T> query)
    {
        var results = new T[count];
        int next = -1;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var workers = new Task[Math.Min(8, count)];
        for (int i = 0; i < workers.Length; i++)
        {
            workers[i] = Task.Run(delegate
            {
                while (clock.ElapsedMilliseconds < timeoutMs)
                {
                    int ix = Interlocked.Increment(ref next);
                    if (ix >= count) break;
                    try
                    {
                        T result = query(ix);
                        lock (results) { if (clock.ElapsedMilliseconds < timeoutMs) results[ix] = result; }
                    }
                    catch (Exception ex) { Native.LogWarn("QueryBatch", ex); }
                }
            });
        }
        Task.WaitAll(workers, Math.Max(0, timeoutMs - (int)clock.ElapsedMilliseconds));
        lock (results) { return (T[])results.Clone(); }
    }

}
