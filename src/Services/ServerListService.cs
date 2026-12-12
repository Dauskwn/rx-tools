using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

internal static class ServerListService
{
    internal static string[] LoadFavorites(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                int n = 0;
                for (int i = 0; i < lines.Length; i++) if (lines[i].Trim().Length > 0) n++;
                var favList = new string[n];
                int k = 0;
                for (int i = 0; i < lines.Length; i++)
                    if (lines[i].Trim().Length > 0) favList[k++] = lines[i].Trim();
                return favList;
            }
        }
        catch (Exception ex) { Native.Log("favs load: " + ex.Message); }
        return new string[0];
    }

    internal static bool SaveFavorites(string path, string[] favList)
    {
        try { return TextFile.AtomicWriteText(path, string.Join(Environment.NewLine, favList)); }
        catch (Exception ex) { Native.Log("favs save: " + ex.Message); return false; }
    }

    internal static string AddrOf(string entry)
    {
        if (string.IsNullOrEmpty(entry)) return "";
        int bar = entry.IndexOf('|');
        return (bar >= 0 ? entry.Substring(0, bar) : entry).Trim();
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
            string host;
            int port;
            if (addr.IndexOf(':') < 0 || !ParseHostPort(addr, out host, out port)) return;
            addr = host + ":" + port;
            if (!seen.Add(addr)) return;
            list.Add(new string[] { addr, alias });
        };

        if (text.StartsWith("[", StringComparison.Ordinal) || text.StartsWith("{", StringComparison.Ordinal))
        {
            object root;
            try { root = MiniJson.Parse(text); } catch (FormatException) { return list; }
            var entries = root as List<object> ?? new List<object> { root };
            foreach (object entry in entries)
            {
                var obj = entry as Dictionary<string, object>;
                if (obj != null) addPair(MiniJson.JsonDictStr(obj, "addr"), MiniJson.JsonDictStr(obj, "alias"));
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

    internal static string[] MergeOnlineServers(string[] existing, List<string[]> incoming, out int addedCount, ISet<string> ignored = null)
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
                if ((ignored != null && ignored.Contains(addr)) || !known.Add(addr)) continue;
                string alias = (item.Length > 1 && !string.IsNullOrEmpty(item[1]))
                    ? item[1].Replace("|", " ").Trim() : "";
                merged.Add(alias.Length > 0 ? (addr + "|" + alias) : addr);
                addedCount++;
            }
        }
        return merged.ToArray();
    }
}
