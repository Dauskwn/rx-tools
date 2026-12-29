using System;
using System.IO;
using System.Text;

internal static class TextFile
{
    internal static string Shorten(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Length > 60 ? s.Substring(0, 60) + "…" : s;
    }

    internal static string CleanCtrl(string s, bool singleLine)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\u0001' || c == '\u0002' || c == '\u0003' || c == '\u0004') { sb.Append(' '); continue; }
            if (c < ' ')
            {
                if (!singleLine && (c == '\r' || c == '\n' || c == '\t')) sb.Append(c);
                else sb.Append(' ');
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    internal static bool AtomicWriteText(string path, string content)
    {
        return AtomicWrite(path, delegate(Stream stream)
        {
            using (var writer = new StreamWriter(stream, Encoding.UTF8, 4096, true)) writer.Write(content ?? "");
        });
    }

    internal static bool AtomicWrite(string path, Action<Stream> write)
    {
        if (string.IsNullOrEmpty(path)) return false;
        string tmp = null;
        try
        {
            path = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string candidate = Path.Combine(dir, Path.GetRandomFileName());
            using (var stream = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                tmp = candidate;
                write(stream);
                if (stream.CanWrite) stream.Flush(true);
            }
            // 仅重试提交，不重复执行写入委托。
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                    break;
                }
                catch (IOException ex)
                {
                    int code = ex.HResult & 0xffff;
                    if (attempt >= 2 || (code != 32 && code != 33)) throw;
                    System.Threading.Thread.Sleep(20 * (attempt + 1));
                }
            }
            tmp = null;
            return true;
        }
        catch (Exception ex)
        {
            Native.Log("AtomicWrite fail (" + path + "): " + ex.Message);
            return false;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }
}
