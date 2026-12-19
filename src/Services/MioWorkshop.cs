using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

internal static class MioWorkshop
{
    internal const string ManifestUrl = "https://neomio.nigigasaki.live/workshop_collection_manifest.json";

    internal sealed class Entry
    {
        internal string Id, Title, Detail;
        internal bool Found;
        internal string Link { get { return "https://steamcommunity.com/sharedfiles/filedetails/?id=" + Id; } }
    }

    internal static List<Entry> Parse(string json)
    {
        var items = MiniJson.Parse(json) as List<object>;
        if (items == null || items.Count == 0 || items.Count > 256)
            throw new InvalidDataException("工坊清单为空或格式异常");
        var seen = new HashSet<string>();
        var entries = new List<Entry>();
        foreach (object raw in items)
        {
            var row = raw as Dictionary<string, object>;
            object value;
            string id = row != null && row.TryGetValue("PublishedFileId", out value) ? value as string : null;
            ulong numeric;
            if (id == null || !Regex.IsMatch(id, @"\A[1-9][0-9]{0,19}\z") || !ulong.TryParse(id, out numeric))
                throw new InvalidDataException("工坊清单含无效 ID");
            if (!seen.Add(id)) continue;
            string title = row.TryGetValue("Title",out value) ? value as string : null;
            title = Regex.Replace(title ?? "", @"[\p{C}\s]+", " ").Trim();
            if (title.Length > 150) title = title.Substring(0,150);
            entries.Add(new Entry { Id=id, Title=title.Length==0 ? id : title });
        }
        return entries;
    }

    // 仅读取 Steam 已记录的两组清单号。没有记录时不推测安装版本。
    internal static HashSet<string> PendingUpdates(string acf)
    {
        var installed = new Dictionary<string,string>();
        var available = new Dictionary<string,string>();
        var result = new HashSet<string>();
        if (string.IsNullOrEmpty(acf)) return result;
        var stack = new List<string>();
        string key = null;
        foreach (Match match in Regex.Matches(acf, "\"([^\"\\r\\n]*)\"|[{}]"))
        {
            if (match.Value == "{")
            {
                if (key==null || stack.Count>=12) return result;
                stack.Add(key);
                key=null;
            }
            else if (match.Value == "}")
            {
                if (stack.Count==0 || key!=null) return result;
                stack.RemoveAt(stack.Count-1);
            }
            else if (key==null) key=match.Groups[1].Value;
            else
            {
                string value=match.Groups[1].Value;
                if (stack.Count==3 && stack[0]=="AppWorkshop" && Regex.IsMatch(value,@"\A[1-9][0-9]{0,19}\z"))
                {
                    if (stack[1]=="WorkshopItemsInstalled" && key=="manifest") installed[stack[2]]=value;
                    if (stack[1]=="WorkshopItemDetails" && key=="latest_manifest") available[stack[2]]=value;
                }
                key=null;
            }
        }
        if (stack.Count!=0 || key!=null) return result;
        foreach (var item in installed)
        {
            string latest;
            if (available.TryGetValue(item.Key,out latest) && latest!=item.Value) result.Add(item.Key);
        }
        return result;
    }

    internal static string IssueReport(List<Entry> entries)
    {
        var lines=new List<string>();
        foreach (var entry in entries)
            if (!entry.Found) lines.Add(entry.Title+" · "+entry.Detail+"\r\n"+entry.Link);
        return string.Join("\r\n",lines.ToArray());
    }

    internal static void Check(List<Entry> entries, AddonLibrary library, Func<bool> cancelled)
    {
        var ids = new HashSet<string>();
        foreach (var entry in entries) ids.Add(entry.Id);
        var local = library.Workshop(cancelled,ids);
        var pending = PendingUpdates(library.SteamWorkshopState());
        if (cancelled()) return;
        foreach (var entry in entries)
        {
            var hit = local.Find(x=>x.Id==entry.Id && x.IndexReadable);
            var bad = local.Find(x=>x.Id==entry.Id && !x.IndexReadable);
            bool update = hit!=null && hit.Origin!="游戏缓存" && pending.Contains(entry.Id);
            entry.Found = hit!=null && bad==null && !update;
            entry.Detail = bad!=null ? (bad.Problem==null ? "GMA 资源为空" : "GMA 读取失败，请核对下载")
                : update ? "Steam 记录有待更新" : hit!=null ? "已找到 · " + hit.Origin : "未找到本地 GMA";
        }
        entries.Sort(delegate(Entry a,Entry b) {
            int priority = a.Found.CompareTo(b.Found);
            return priority!=0 ? priority : StringComparer.OrdinalIgnoreCase.Compare(a.Title,b.Title);
        });
    }
}
