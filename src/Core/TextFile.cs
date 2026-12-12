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
        if (string.IsNullOrEmpty(path)) return false;
        string tmp = path + ".tmp";
        try
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(tmp, content ?? "", Encoding.UTF8);
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(tmp, path, null);
                    return true;
                }
                catch
                {
                    File.Copy(tmp, path, true);
                    return true;
                }
            }
            else
            {
                try
                {
                    File.Move(tmp, path);
                    return true;
                }
                catch
                {
                    File.Copy(tmp, path, true);
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            Native.Log("AtomicWriteText fail (" + path + "): " + ex.Message);
            return false;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }
}
