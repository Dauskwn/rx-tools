using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// 所有改动先落盘，成功后才切换当前列表并回收失去引用的本地图片。
internal sealed class CustomStore
{
    readonly AppPaths paths;
    List<CustomEntry> entries = new List<CustomEntry>();
    internal int Count { get { return entries.Count; } }
    internal bool ReadFailed { get; private set; }
    internal CustomEntry this[int index] { get { return entries[index]; } }

    internal CustomStore(AppPaths paths) { this.paths = paths; }

    internal const string MetaName = "custom-meta.txt";
    static string Digest(string text)
    {
        using (var hash = System.Security.Cryptography.SHA256.Create())
            return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text.TrimStart('\uFEFF'))));
    }

    // 旧版仍可读取 custom.txt。元数据必须和整份正文匹配，避免还原旧备份后串档。
    static string Metadata(string text, List<CustomEntry> items)
    {
        var meta = new StringBuilder(Digest(text));
        foreach (var item in items)
            meta.Append('\n').Append(item.Id).Append('\t').Append(item.Starred ? '1' : '0').Append('\t').Append(item.Group);
        return meta.ToString();
    }

    static bool ApplyMetadata(string text, string meta, List<CustomEntry> items)
    {
        string[] lines = meta.TrimStart('\uFEFF').Split('\n');
        if (lines.Length != items.Count + 1 || lines[0] != Digest(text)) return false;
        var used = new HashSet<Guid>();
        var next = new List<CustomEntry>();
        for (int i = 0; i < items.Count; i++)
        {
            string[] cols = lines[i + 1].Split('\t');
            Guid id;
            if (cols.Length != 3 || !Guid.TryParseExact(cols[0], "N", out id) || !used.Add(id)
                || (cols[1] != "0" && cols[1] != "1") || cols[2].Length > 32 || TextFile.CleanCtrl(cols[2], true) != cols[2]) return false;
            next.Add(new CustomEntry(items[i].Title, items[i].Body, id.ToString("N"), cols[2], cols[1] == "1"));
        }
        items.Clear(); items.AddRange(next);
        return true;
    }

    static List<CustomEntry> ParseRecords(string text)
    {
        var items = new List<CustomEntry>();
        foreach (string record in text.TrimStart('\uFEFF').Split('\u0002'))
        {
            if (record.Length == 0) continue;
            int sep = record.IndexOf('\u0001');
            items.Add(sep < 0 ? new CustomEntry(record, "") : new CustomEntry(record.Substring(0, sep), record.Substring(sep + 1)));
        }
        return items;
    }

    internal static string RebindMetadata(byte[] before, byte[] after, byte[] metadata)
    {
        string text = Encoding.UTF8.GetString(before), next = Encoding.UTF8.GetString(after);
        var items = ParseRecords(text);
        if (metadata != null && !ApplyMetadata(text, Encoding.UTF8.GetString(metadata), items))
            throw new InvalidDataException("卡片分组信息与正文不匹配");
        if (ParseRecords(next).Count != items.Count) throw new InvalidDataException("卡片数量不匹配");
        return Metadata(next, items);
    }

    internal static bool SavePair(string root, string meta, Func<bool> writeBody)
    {
        string path = Path.Combine(root, MetaName);
        // 先保留上一份匹配记录，正文写入失败或中途退出时可恢复。
        string previous = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
        if (previous != null && !TextFile.AtomicWriteText(path + ".previous", previous)) return false;
        if (!TextFile.AtomicWriteText(path, meta)) return false;
        bool committed = false;
        try { committed = writeBody(); return committed; }
        finally
        {
            if (!committed)
            {
                if (previous != null) TextFile.AtomicWriteText(path, previous);
                else if (File.Exists(path)) File.Delete(path);
            }
        }
    }

    internal void Load()
    {
        removedCard = null;
        ReadFailed = true;
        try
        {
            string text;
            try { text = File.ReadAllText(paths.Custom, Encoding.UTF8); }
            catch (FileNotFoundException) { text = ""; }
            var loaded = ParseRecords(text);
            entries = loaded;
            string meta = Path.Combine(paths.Root, MetaName);
            foreach (string file in new string[] { meta, meta + ".previous" })
            {
                try { if (ApplyMetadata(text, File.ReadAllText(file, Encoding.UTF8), loaded)) break; }
                catch (FileNotFoundException) { }
            }
            ReadFailed = false;
        }
        catch (Exception ex) { Native.Log("custom load: " + ex.Message); }
    }

    bool Commit(List<CustomEntry> next)
    {
        if (ReadFailed) return false;
        var sb = new StringBuilder();
        foreach (var item in next)
            sb.Append(TextFile.CleanCtrl(item.Title, true)).Append('\u0001')
              .Append(TextFile.CleanCtrl(item.Body, false)).Append('\u0002');
        string text = sb.ToString();
        try
        {
            if (File.Exists(paths.Custom) && !File.Exists(Path.Combine(paths.Root, MetaName)) && !File.Exists(paths.Custom + ".pre-ux3"))
                File.Copy(paths.Custom, paths.Custom + ".pre-ux3");
            if (!SavePair(paths.Root, Metadata(text, next), delegate { return TextFile.AtomicWriteText(paths.Custom, text); })) return false;
        }
        catch (Exception ex) { Native.LogWarn("save cards", ex); return false; }
        entries = next;
        return true;
    }

    internal bool Append(string title, string body, string group = "")
    {
        group = TextFile.CleanCtrl(group, true).Trim();
        if (group.Length > 32) return false;
        return Commit(new List<CustomEntry>(entries) { new CustomEntry(title, body, null, group) });
    }

    internal bool Organize(int index, string group, bool star, bool entireGroup)
    {
        group = TextFile.CleanCtrl(group, true).Trim();
        if (index < 0 || index >= Count || group.Length > 32) return false;
        var next = new List<CustomEntry>(entries);
        for (int i = 0; i < Count; i++)
        {
            var item = entries[i];
            if (i == index || (entireGroup && item.Group == entries[index].Group))
                next[i] = new CustomEntry(item.Title, item.Body, item.Id, group, entireGroup ? item.Starred : star);
        }
        return Commit(next);
    }

    internal bool Move(int source, int destination)
    {
        if (source < 0 || source >= Count || destination < 0 || destination >= Count) return false;
        var next = new List<CustomEntry>(entries);
        next.RemoveAt(source); next.Insert(destination, entries[source]);
        return Commit(next);
    }

    internal bool MergeSamples(out bool added, out bool ready)
    {
        if (ReadFailed) { added = ready = false; return false; }
        string[] titles = entries.ConvertAll(item => item.Title).ToArray();
        string[] texts = entries.ConvertAll(item => item.Body).ToArray();
        added = CustomSamples.MergeBuiltinImageSamples(ref titles, ref texts, paths.Root, out ready);
        if (!added) return true;
        var next = new List<CustomEntry>(entries);
        for (int i = Count; i < titles.Length; i++) next.Add(new CustomEntry(titles[i], texts[i]));
        return Commit(next);
    }

    internal bool Swap(int i, int j)
    {
        var next = new List<CustomEntry>(entries);
        next[i] = entries[j];
        next[j] = entries[i];
        return Commit(next);
    }

    internal bool Update(int index, string title, string body)
    {
        var old = entries[index];
        if (old.Title == title && old.Body == body) return true;
        var next = new List<CustomEntry>(entries);
        next[index] = new CustomEntry(title, body, old.Id, old.Group, old.Starred);
        if (!Commit(next)) return false;
        if (old.Body != body) CleanupUnreferencedImage(old.Body);
        return true;
    }

    CustomEntry removedCard;
    int removedIndex;

    internal void FinishRemoval()
    {
        if (removedCard == null) return;
        string body = removedCard.Body;
        removedCard = null;
        CleanupUnreferencedImage(body);
    }

    internal bool UndoRemoval()
    {
        if (removedCard == null || entries.Exists(x => x.Id == removedCard.Id)) return false;
        var next = new List<CustomEntry>(entries);
        next.Insert(Math.Min(removedIndex, next.Count), removedCard);
        if (!Commit(next)) return false;
        removedCard = null;
        return true;
    }

    internal bool RemoveAt(int index, bool allowUndo = false)
    {
        if (index < 0 || index >= Count) return false;
        CustomEntry old = entries[index];
        var next = new List<CustomEntry>(entries);
        next.RemoveAt(index);
        if (!Commit(next)) return false;
        if (allowUndo)
        {
            CustomEntry previous = removedCard;
            removedCard = old;
            removedIndex = index;
            if (previous != null) CleanupUnreferencedImage(previous.Body);
        }
        else CleanupUnreferencedImage(old.Body);
        return true;
    }

    string LocalPath(string body)
    {
        int kind;
        string source;
        return CustomBody.ParseCustomBody(body, out kind, out source) && kind == 1
            ? paths.ResolveLocalImagePath(source) : "";
    }

    void CleanupUnreferencedImage(string body)
    {
        string full = LocalPath(body);
        if (string.IsNullOrEmpty(full)) return;
        if (removedCard != null && string.Equals(LocalPath(removedCard.Body), full, StringComparison.OrdinalIgnoreCase)) return;
        foreach (var item in entries)
            if (string.Equals(LocalPath(item.Body), full, StringComparison.OrdinalIgnoreCase)) return;
        try { File.Delete(full); }
        catch (Exception ex) { Native.LogWarn("card image cleanup", ex); }
    }
}
