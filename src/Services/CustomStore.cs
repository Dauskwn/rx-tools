using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// 所有改动先落盘，成功后才切换当前列表并回收失去引用的本地图片。
internal sealed class CustomStore
{
    readonly AppPaths paths;
    List<CustomEntry> entries = new List<CustomEntry>();
    internal readonly List<CustomEntry> Shortcuts = new List<CustomEntry>();
    void SyncShortcuts()
    {
        Shortcuts.Clear();
        foreach (var item in entries) if (item.Shortcut > 0) Shortcuts.Add(item);
    }
    internal int Count { get { return entries.Count; } }
    internal bool ReadFailed { get; private set; }
    bool idsPersisted;
    string unindexedText;

    internal bool EnsureIdsPersisted()
    {
        if (ReadFailed) return false;
        if (idsPersisted) return true;
        try
        {
            string text = ReadOptional(paths.Custom) ?? "";
            if (text != unindexedText) return false;
            string path = Path.Combine(paths.Root, MetaName);
            if (MatchingMetadata(path, ReadOptional(path), text, ParseRecords(text)) != null) return false;
            idsPersisted = TextFile.AtomicWriteText(path, Metadata(text, entries));
            if (idsPersisted) unindexedText = null;
            return idsPersisted;
        }
        catch (Exception ex) { Native.LogWarn("save card ids", ex); return false; }
    }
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
        {
            meta.Append('\n').Append(item.Id).Append('\t').Append(item.Starred ? '1' : '0').Append('\t').Append(item.Group);
            if (item.Shortcut > 0) meta.Append('\t').Append(item.Shortcut);
            if (item.Paste) meta.Append("\tpaste");
        }
        return meta.ToString();
    }

    static bool ApplyMetadata(string text, string meta, List<CustomEntry> items)
    {
        string[] lines = meta.TrimStart('\uFEFF').Split('\n');
        if (lines.Length != items.Count + 1 || lines[0] != Digest(text)) return false;
        var used = new HashSet<Guid>();
        var bound = new HashSet<int>();
        var next = new List<CustomEntry>();
        for (int i = 0; i < items.Count; i++)
        {
            string[] cols = lines[i + 1].Split('\t');
            Guid id;
            if ((cols.Length != 3 && cols.Length != 4 && !(cols.Length == 5 && cols[4] == "paste")) || !Guid.TryParseExact(cols[0], "N", out id) || !used.Add(id)
                || (cols[1] != "0" && cols[1] != "1") || cols[2].Length > 32 || TextFile.CleanCtrl(cols[2], true) != cols[2]) return false;
            int key = 0;
            if (cols.Length >= 4 && (!int.TryParse(cols[3], out key) || !AllowedShortcut(key) || !bound.Add(key))) return false;
            next.Add(new CustomEntry(items[i].Title, items[i].Body, id.ToString("N"), cols[2], cols[1] == "1", key, cols.Length == 5));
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

    static string ReadOptional(string path)
    {
        try { return File.ReadAllText(path, Encoding.UTF8); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    static string MatchingMetadata(string path, string primary, string text, List<CustomEntry> items)
    {
        if (primary != null && ApplyMetadata(text, primary, items)) return primary;
        string backup = ReadOptional(path + ".previous");
        return backup != null && ApplyMetadata(text, backup, items) ? backup : null;
    }

    internal static string BackupMetadata(string root, byte[] before, byte[] after)
    {
        string path = Path.Combine(root, MetaName);
        string text = Encoding.UTF8.GetString(before);
        var items = ParseRecords(text);
        if (MatchingMetadata(path, ReadOptional(path), text, items) == null) return null;
        string next = Encoding.UTF8.GetString(after);
        if (ParseRecords(next).Count != items.Count) throw new InvalidDataException("备份中的卡片数量与原文不匹配");
        return Metadata(next, items);
    }

    internal static bool SavePair(string root, string meta, Func<bool> writeBody)
    {
        string path = Path.Combine(root, MetaName);
        // 上次可能只写完元数据。不能用错配的主文件覆盖唯一匹配正文的副本。
        string primary = ReadOptional(path);
        string text = ReadOptional(Path.Combine(root, "custom.txt")) ?? "";
        string matched = MatchingMetadata(path, primary, text, ParseRecords(text));
        if (matched != null && matched == primary && !TextFile.AtomicWriteText(path + ".previous", primary)) return false;
        string previous = matched ?? primary;
        if (!TextFile.AtomicWriteText(path, meta)) return false;
        bool committed = false;
        try { committed = writeBody(); return committed; }
        finally
        {
            if (!committed)
            {
                if (previous == null)
                {
                    try { if (File.Exists(path)) File.Delete(path); }
                    catch (Exception ex) { Native.Log("custom metadata cleanup failed: " + ex.Message); }
                }
                else if (!TextFile.AtomicWriteText(path, previous)) Native.Log("custom metadata rollback failed");
            }
        }
    }

    internal void Load()
    {
        removedCard = null;
        ReadFailed = true;
        try
        {
            string text = ReadOptional(paths.Custom) ?? "";
            var loaded = ParseRecords(text);
            entries = loaded;
            string meta = Path.Combine(paths.Root, MetaName);
            idsPersisted = MatchingMetadata(meta, ReadOptional(meta), text, loaded) != null;
            unindexedText = idsPersisted ? null : text;
            ReadFailed = false;
        }
        catch (Exception ex) { Native.Log("custom load: " + ex.Message); }
        finally { SyncShortcuts(); }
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
        idsPersisted = true;
        unindexedText = null;
        SyncShortcuts();
        return true;
    }

    internal static bool AllowedShortcut(int key)
    {
        int vk = key / 16, mod = key % 16;
        if (key <= 0 || mod > 7) return false;
        // Windows 可直接识别中键、XButton1、XButton2；额外侧键按驱动映射的键码处理。
        if (vk >= 4 && vk <= 6) return true;
        if (vk < 8 || vk > 254 || vk == 0x1B || vk == 0x5B || vk == 0x5C
            || (vk >= 0x10 && vk <= 0x12) || (vk >= 0xA0 && vk <= 0xA5)) return false;
        return Enum.IsDefined(typeof(System.Windows.Forms.Keys), vk);
    }

    internal bool SetShortcut(CustomEntry target, int key, bool paste = false)
    {
        int index = entries.IndexOf(target);
        if (index < 0 || (key != 0 && (!AllowedShortcut(key) || Shortcuts.Exists(x => x != target && x.Shortcut == key)))) return false;
        var next = new List<CustomEntry>(entries);
        next[index] = new CustomEntry(target.Title,target.Body,target.Id,target.Group,target.Starred,key,paste);
        return Commit(next);
    }

    internal bool AssignGroup(List<string> ids, string group)
    {
        if (ids == null || ids.Count == 0 || group == null) return false;
        group = group.Trim();
        if (group.Length > 32 || group == "未分组" || group == "全部分组" || TextFile.CleanCtrl(group,true) != group) return false;
        var wanted = new HashSet<string>(ids);
        var next = new List<CustomEntry>(entries);
        for (int i = 0; i < Count; ++i)
        {
            var item = entries[i];
            if (wanted.Remove(item.Id)) next[i] = new CustomEntry(item.Title,item.Body,item.Id,group,item.Starred,item.Shortcut,item.Paste);
        }
        return wanted.Count == 0 && Commit(next);
    }

    internal bool AppendBatch(List<CustomEntry> items)
    {
        if (items == null || items.Count == 0) return false;
        var next = new List<CustomEntry>(entries);
        foreach (var item in items)
        {
            if (item == null || item.Group == null || item.Group.Length > 32 || item.Group != TextFile.CleanCtrl(item.Group,true)
                || item.Title != TextFile.CleanCtrl(item.Title,true) || item.Body != TextFile.CleanCtrl(item.Body,false)) return false;
            next.Add(new CustomEntry(item.Title,item.Body,null,item.Group));
        }
        return Commit(next);
    }

    internal bool SaveOfflineCopy(CustomEntry original, byte[] bytes, bool replace)
    {
        int index = entries.IndexOf(original), kind;
        string url;
        if (ReadFailed || index < 0 || !CustomBody.ParseCustomBody(original.Body, out kind, out url) || kind != 2
            || (replace && CustomBody.ExtractCustomDeleteToken(original.Body).Length != 0)) return false;
        using (var check = ImageService.CreateThumbBitmapFromBytes(bytes, 16)) if (check == null) return false;
        string rel = new ImageStore(paths).SaveImageBytesToStore(bytes, "offline.png");
        string body = CustomBody.BuildLocalImageBody(rel);
        bool saved = false;
        try
        {
            saved = replace ? Update(index, original.Title, body) : Append(original.Title + "（离线）", body, original.Group);
            return saved;
        }
        finally { if (!saved) CleanupUnreferencedImage(body); }
    }

    internal bool Append(string title, string body, string group = "")
    {
        group = TextFile.CleanCtrl(group, true).Trim();
        if (group.Length > 32) return false;
        if (!Commit(new List<CustomEntry>(entries) { new CustomEntry(title, body, null, group) })) return false;
        new ImageStore(paths).CompleteUpload(body);
        return true;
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
                next[i] = new CustomEntry(item.Title, item.Body, item.Id, group, entireGroup ? item.Starred : star, item.Shortcut, item.Paste);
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
        string oldToken = CustomBody.ExtractCustomDeleteToken(old.Body);
        if (oldToken.Length > 0 && old.Body != body)
        {
            int kind; string oldUrl, nextUrl;
            CustomBody.ParseCustomBody(old.Body, out kind, out oldUrl);
            if (CustomBody.ParseCustomBody(body, out kind, out nextUrl) && kind == 2 && oldUrl == nextUrl)
            {
                if (CustomBody.ExtractCustomDeleteToken(body).Length == 0) body = CustomBody.BuildUrlImageBody(nextUrl, oldToken);
            }
            else if (!new ImageStore(paths).RememberUpload(oldUrl, oldToken)) return false;
        }
        var next = new List<CustomEntry>(entries);
        next[index] = new CustomEntry(title, body, old.Id, old.Group, old.Starred, old.Shortcut, old.Paste);
        if (!Commit(next)) return false;
        new ImageStore(paths).CompleteUpload(body);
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
        CustomEntry restored = removedCard;
        if (restored.Shortcut > 0 && Shortcuts.Exists(x => x.Shortcut == restored.Shortcut))
            restored = new CustomEntry(restored.Title,restored.Body,restored.Id,restored.Group,restored.Starred);
        var next = new List<CustomEntry>(entries);
        next.Insert(Math.Min(removedIndex, next.Count), restored);
        if (!Commit(next)) return false;
        removedCard = null;
        return true;
    }

    // 云端原图删除后，关联卡片只提交一次，写盘失败时整组保留。
    internal bool RemoveRxImageCards(string url)
    {
        if (!ImageStore.IsValidRxImageUrl(url)) return false;
        var next = new List<CustomEntry>(entries);
        int removed = next.RemoveAll(delegate(CustomEntry item) {
            int kind; string link;
            return CustomBody.ParseCustomBody(item.Body, out kind, out link)
                && kind == 2 && string.Equals(link, url, StringComparison.Ordinal);
        });
        return removed == 0 || Commit(next);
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
