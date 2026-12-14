using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

// RXPACK1：无压缩、无文件名。每条仅含标题、分组、类型和正文或原图，尾部 SHA256 防损坏。
internal sealed class CardPack
{
    const int MaxBytes = 64 * 1024 * 1024, MaxText = 65536;
    internal const int MaxCards = 500;
    const string Magic = "RXPACK1\n";
    static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    readonly List<CustomEntry> items = new List<CustomEntry>();
    readonly Dictionary<string, byte[]> images = new Dictionary<string, byte[]>();
    readonly AppPaths paths;
    readonly CustomStore owner;
    readonly List<CustomEntry> snapshot = new List<CustomEntry>();
    bool imported;

    internal int Count { get { return items.Count; } }
    internal IList<CustomEntry> Entries { get { return items.AsReadOnly(); } }
    internal int Duplicates { get; private set; }
    internal int Links { get { return 0; } }

    CardPack(AppPaths paths, CustomStore store) { this.paths = paths; owner = store; }

    static void Require(bool ok)
    {
        if (!ok) throw new InvalidDataException("卡片包损坏、格式不支持或超过安全限制。");
    }

    static string Local(string file)
    {
        string full = Path.GetFullPath(file);
        Require(full.Length > 3 && full[1] == ':' && full.IndexOf(':', 2) < 0
            && new DriveInfo(Path.GetPathRoot(full)).DriveType != DriveType.Network);
        var chain = new Stack<string>();
        for (string p = full; p != null; p = Path.GetDirectoryName(p)) chain.Push(p);
        foreach (string p in chain)
        {
            try { Require((File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return full;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileInfoNative
    {
        public uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle, out FileInfoNative info);

    static byte[] Load(string file, int limit)
    {
        using (var stream = File.OpenRead(Local(file)))
        using (var reader = new BinaryReader(stream))
        {
            FileInfoNative info;
            Require(GetFileInformationByHandle(stream.SafeFileHandle, out info) && info.Links == 1);
            return Bytes(reader, stream.Length, limit);
        }
    }

    static byte[] Original(AppPaths paths, string source)
    {
        string full = paths.ResolveLocalImagePath(source);
        Require(full.Length != 0 && !source.Contains("..") && !source.Contains("\r") && !source.Contains("\n"));
        return Load(full, ImageService.LocalImageLimit);
    }

    static byte[] Bytes(BinaryReader reader, long length, int max)
    {
        Require(length >= 0 && length <= max && length <= reader.BaseStream.Length - reader.BaseStream.Position);
        byte[] data = reader.ReadBytes((int)length);
        Require(data.Length == length);
        return data;
    }

    static void CheckText(string text, int limit, bool single)
    {
        Require(text.Length <= limit && TextFile.CleanCtrl(text, single) == text
            && !text.StartsWith("\uFEFF", StringComparison.Ordinal)
            && text.IndexOf(CustomBody.CUSTOM_IMG_DEL_META_PREFIX, StringComparison.OrdinalIgnoreCase) < 0);
        if (!single) Require(!string.IsNullOrWhiteSpace(text) && !text.TrimStart().StartsWith("[RXIMG:", StringComparison.OrdinalIgnoreCase));
    }

    static void WriteText(BinaryWriter writer, string text, int limit, bool single)
    {
        CheckText(text, limit, single);
        byte[] data = Utf8.GetBytes(text);
        writer.Write(data.Length); writer.Write(data);
    }

    static string ReadText(BinaryReader reader, int limit, bool single)
    {
        string text = Utf8.GetString(Bytes(reader, reader.ReadInt32(), limit * 3));
        CheckText(text, limit, single);
        return text;
    }

    // 在交给 GDI+ 前检查 GIF 画布、每帧边界和累计帧开销。
    static int GifFrames(byte[] raw)
    {
        using (var r = new BinaryReader(new MemoryStream(raw, false)))
        {
            var s = r.BaseStream;
            s.Position = 6;
            int w = r.ReadUInt16(), h = r.ReadUInt16(), frames = 0;
            ImageService.CheckImageDimensions(w, h);
            int flags = r.ReadByte(); s.Position += 2;
            if ((flags & 128) != 0) s.Position += 6 << (flags & 7);
            while (true)
            {
                int tag = r.ReadByte();
                if (tag == 59) { Require(frames > 0 && s.Position == s.Length); return frames; }
                if (tag == 33) r.ReadByte();
                else
                {
                    Require(tag == 44 && ++frames <= 500 && (long)w * h * frames <= 64000000);
                    int x = r.ReadUInt16(), y = r.ReadUInt16(), fw = r.ReadUInt16(), fh = r.ReadUInt16();
                    Require(fw > 0 && fh > 0 && x + fw <= w && y + fh <= h);
                    flags = r.ReadByte();
                    if ((flags & 128) != 0) s.Position += 6 << (flags & 7);
                    int code = r.ReadByte(); Require(code >= 2 && code <= 8);
                }
                int size;
                while ((size = r.ReadByte()) != 0) s.Position += size;
            }
        }
    }

    static string Validate(byte[] raw, ref long budget)
    {
        int n = raw.Length;
        Require(n >= 14);
        bool gif = ImageService.IsGifBytes(raw);
        bool png = raw[0] == 137 && raw[1] == 80 && raw[2] == 78 && raw[3] == 71
            && Encoding.ASCII.GetString(raw, n - 8, 4) == "IEND";
        bool jpg = raw[0] == 255 && raw[1] == 216 && raw[n - 2] == 255 && raw[n - 1] == 217;
        bool bmp = raw[0] == 66 && raw[1] == 77 && BitConverter.ToInt32(raw, 2) == n;
        Require(gif || png || jpg || bmp);
        int frames = gif ? GifFrames(raw) : 1;
        ImageFormat expected = gif ? ImageFormat.Gif : png ? ImageFormat.Png : jpg ? ImageFormat.Jpeg : ImageFormat.Bmp;
        using (var stream = new MemoryStream(raw, false))
        using (var image = ImageService.OpenCardImage(stream))
        {
            Require(image.RawFormat.Guid == expected.Guid);
            budget -= (long)image.Width * image.Height * frames;
            Require(budget >= 0);
            if (gif && frames > 1) Require(image.GetFrameCount(FrameDimension.Time) == frames);
            using (var bitmap = new Bitmap(image.Width, image.Height))
            using (var g = Graphics.FromImage(bitmap))
                for (int i = 0; i < frames; i++)
                {
                    if (frames > 1) image.SelectActiveFrame(FrameDimension.Time, i);
                    g.DrawImageUnscaled(image, 0, 0);
                }
        }
        return gif ? ".gif" : png ? ".png" : jpg ? ".jpg" : ".bmp";
    }

    internal static void Export(string file, AppPaths paths, List<CustomEntry> cards)
    {
        Require(cards.Count > 0 && cards.Count <= MaxCards);
        string target = Local(file);
        Require(string.Equals(Path.GetExtension(target), ".rxpack", StringComparison.OrdinalIgnoreCase));
        string temp = Path.Combine(Path.GetDirectoryName(target), Guid.NewGuid().ToString("N") + ".tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            using (var writer = new BinaryWriter(stream))
            {
                created = true;
                writer.Write(Utf8.GetBytes(Magic)); writer.Write(cards.Count);
                long budget = 160000000;
                foreach (var card in cards)
                {
                    int kind; string source;
                    CustomBody.ParseCustomBody(card.Body, out kind, out source);
                    if (kind == 2) throw new InvalidDataException("离线卡片包不支持图床直链，请先保存为本地图片。");
                    WriteText(writer, card.Title, 512, true);
                    WriteText(writer, card.Group ?? "", 32, true);
                    writer.Write((byte)kind);
                    if (kind == 0) WriteText(writer, card.Body, MaxText, false);
                    else
                    {
                        byte[] raw = Original(paths, source);
                        Require(stream.Position + 4 + raw.Length <= MaxBytes - 32);
                        Validate(raw, ref budget);
                        writer.Write(raw.Length); writer.Write(raw);
                    }
                    Require(stream.Position <= MaxBytes - 32);
                }
                writer.Flush(); stream.Position = 0;
                using (var sha = SHA256.Create()) writer.Write(sha.ComputeHash(stream));
                writer.Flush(); stream.Flush(true);
            }
            if (File.Exists(target)) File.Replace(temp, target, null);
            else File.Move(temp, target);
            created = false;
        }
        finally { if (created) File.Delete(temp); }
    }

    static string Key(string text, byte[] raw)
    {
        if (raw == null) return "T" + text.Replace("\r\n", "\n").Replace('\r', '\n');
        using (var sha = SHA256.Create()) return "I" + Convert.ToBase64String(sha.ComputeHash(raw));
    }

    HashSet<string> Existing(bool withImages)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < owner.Count; i++)
        {
            CustomEntry card = owner[i]; snapshot.Add(card);
            int kind; string source;
            CustomBody.ParseCustomBody(card.Body, out kind, out source);
            if (kind == 0) keys.Add(Key(card.Body, null));
            if (kind != 1 || !withImages) continue;
            try { keys.Add(Key(null, Original(paths, source))); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return keys;
    }

    internal static CardPack Read(string file, AppPaths paths, CustomStore store)
    {
        Require(!store.ReadFailed);
        byte[] data = Load(file, MaxBytes);
        int length = data.Length - 32;
        Require(length >= Magic.Length + 4);
        using (var sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(data, 0, length);
            for (int i = 0; i < hash.Length; i++) Require(hash[i] == data[length + i]);
        }
        var pack = new CardPack(paths, store);
        using (var stream = new MemoryStream(data, 0, length, false))
        using (var r = new BinaryReader(stream))
        {
            Require(Utf8.GetString(r.ReadBytes(Magic.Length)) == Magic);
            int count = r.ReadInt32(); Require(count > 0 && count <= MaxCards);
            long budget = 160000000;
            var keys = pack.Existing(false);
            bool checkedImages = false;
            for (int i = 0; i < count; i++)
            {
                string title = ReadText(r, 512, true), group = ReadText(r, 32, true);
                byte kind = r.ReadByte(); Require(kind <= 1);
                string body = null, ext = null;
                byte[] raw = null;
                if (kind == 0) body = ReadText(r, MaxText, false);
                else
                {
                    raw = Bytes(r, r.ReadInt32(), ImageService.LocalImageLimit);
                    ext = Validate(raw, ref budget);
                    if (!checkedImages)
                    {
                        pack.snapshot.Clear(); keys.UnionWith(pack.Existing(true)); checkedImages = true;
                    }
                }
                if (!keys.Add(Key(body, raw))) { pack.Duplicates++; continue; }
                if (raw != null)
                {
                    string name = Guid.NewGuid().ToString("N") + ext;
                    pack.images.Add(name, raw);
                    body = CustomBody.BuildLocalImageBody(Path.Combine("custom-images", name));
                }
                pack.items.Add(new CustomEntry(title, body, null, group));
            }
            Require(stream.Position == length);
        }
        return pack;
    }

    internal static Bitmap Preview(AppPaths paths, CardPack pack, CustomEntry entry)
    {
        int kind; string source;
        if (!CustomBody.ParseCustomBody(entry.Body, out kind, out source) || kind != 1) return null;
        byte[] bytes;
        if (pack == null) bytes = Original(paths, source);
        else if (!pack.images.TryGetValue(Path.GetFileName(source), out bytes)) return null;
        return ImageService.CreateThumbBitmapFromBytes(bytes, 160);
    }

    internal bool Import(CustomStore store) { return Import(store, items); }

    internal bool Import(CustomStore store, IList<CustomEntry> selection)
    {
        if (imported || store != owner || store.ReadFailed || store.Count != snapshot.Count || selection == null || selection.Count == 0) return false;
        for (int i = 0; i < snapshot.Count; i++) if (snapshot[i] != store[i]) return false;
        var wanted = new HashSet<CustomEntry>(selection);
        var chosen = items.FindAll(wanted.Contains);
        if (chosen.Count != selection.Count) return false;
        var required = new HashSet<string>();
        foreach (var entry in chosen)
        {
            int kind; string source;
            if (CustomBody.ParseCustomBody(entry.Body, out kind, out source)) required.Add(Path.GetFileName(source));
        }
        var created = new List<string>();
        try
        {
            Local(paths.Custom);
            string meta = Path.Combine(paths.Root, CustomStore.MetaName);
            Local(meta); Local(meta + ".previous");
            if (required.Count > 0) Directory.CreateDirectory(Local(paths.Images));
            foreach (var pair in images)
            {
                if (!required.Contains(pair.Key)) continue;
                string full = Local(Path.Combine(paths.Images, pair.Key));
                using (var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created.Add(full);
                    stream.Write(pair.Value, 0, pair.Value.Length); stream.Flush(true);
                }
            }
            imported = store.AppendBatch(chosen);
            return imported;
        }
        catch (Exception ex) { Native.LogWarn("import card pack", ex); return false; }
        finally
        {
            if (!imported) foreach (string path in created)
                try { File.Delete(Local(path)); }
                catch (Exception ex) { Native.LogWarn("rollback card image", ex); }
        }
    }
}
