using System;
using System.IO;
using System.Text;

internal static class LocalHealth
{
    enum State { Present, Missing, Unknown }

    // 逐级检查，不能先探测末端文件再判断父目录是否为链接。
    static State Probe(string root, string source, bool directory, bool card)
    {
        try
        {
            string path = source.Trim().Replace('/', '\\');
            if (!Path.IsPathRooted(path)) path = Path.Combine(root, path);
            string prefix = card ? root + "custom-images\\" : root;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || path.IndexOf(':', 2) >= 0)
                return State.Unknown;
            string current = path.Substring(0, 3);
            FileAttributes attrs = FileAttributes.Directory;
            string tail = path.Substring(3);
            if (directory) tail = tail.TrimEnd('\\');
            if (tail.Length != 0)
            {
                string[] parts = tail.Split('\\');
                foreach (string part in parts)
                    if (part.Length == 0 || part.TrimEnd(' ', '.') != part) return State.Unknown;
                foreach (string part in parts)
                {
                    current = Path.Combine(current, part);
                    attrs = File.GetAttributes(current);
                    if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0) return State.Unknown;
                }
            }
            return ((attrs & FileAttributes.Directory) != 0) == directory ? State.Present : State.Unknown;
        }
        catch (FileNotFoundException) { return State.Missing; }
        catch (DirectoryNotFoundException) { return State.Missing; }
        catch { return State.Unknown; }
    }

    static string Read(string root, string name, out string text)
    {
        text = null;
        string path = root + name;
        State state = Probe(root, path, false, false);
        if (state == State.Missing) return "未创建";
        if (state == State.Present)
        {
            try
            {
                using (var reader = new StreamReader(path, new UTF8Encoding(false, true)))
                {
                    if (reader.BaseStream.Length > 16 * 1024 * 1024) return "文件过大，未检查";
                    text = reader.ReadToEnd();
                    return "可读";
                }
            }
            catch { }
        }
        return "无法读取";
    }

    sealed class Counts
    {
        int total, missing, skipped;
        internal void Add(State state)
        {
            total++;
            if (state == State.Missing) missing++;
            if (state == State.Unknown) skipped++;
        }
        public override string ToString()
        {
            return total == 0 ? "无引用" : "引用 " + total + "，缺失 " + missing + (skipped == 0 ? "" : "，未检查 " + skipped);
        }
    }

    internal static string Inspect(AppPaths paths, string[] crossImages)
    {
        const string unavailable = "数据目录：未确认可用的本地目录，已跳过检查";
        try
        {
            string root = paths.Root.Replace('/', '\\');
            if (root.Length < 3 || root[1] != ':' || root[2] != '\\' || !char.IsLetter(root[0]) || root[0] > 127)
                return unavailable;
            root = root.TrimEnd('\\') + "\\";
            DriveType drive = new DriveInfo(root.Substring(0, 3)).DriveType;
            if (drive != DriveType.Fixed && drive != DriveType.Removable && drive != DriveType.Ram) return unavailable;
            State dir = Probe(root, root, true, false);
            if (dir != State.Present) return dir == State.Missing ? "数据目录：不存在" : unavailable;
            using (var entries = Directory.EnumerateFileSystemEntries(root).GetEnumerator()) entries.MoveNext();

            var result = new StringBuilder("数据目录：可读");
            string text;
            result.AppendLine().Append("设置：").Append(Read(root, "settings.ini", out text));
            var cross = new Counts();
            foreach (string image in crossImages ?? new string[0])
                if (!string.IsNullOrWhiteSpace(image)) cross.Add(Probe(root, image, false, false));
            result.AppendLine().Append("准星图：").Append(cross);

            string status = Read(root, "custom.txt", out text);
            var cards = new Counts();
            if (text != null)
                foreach (string record in text.Split('\u0002'))
                {
                    int sep = record.IndexOf('\u0001'), kind;
                    string source;
                    if (sep >= 0 && CustomBody.ParseCustomBody(record.Substring(sep + 1), out kind, out source) && kind == 1)
                        cards.Add(Probe(root, source, false, true));
                }
            result.AppendLine().Append("本地卡片图片：").Append(text == null ? status : cards.ToString());
            return result.ToString();
        }
        catch { return unavailable; }
    }
}
