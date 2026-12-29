using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal sealed class SettingsStore
{
    internal static IEnumerable<KeyValuePair<string, string>> Read(string path)
    {
        foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
        {
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line.Substring(0, eq).Trim();
            if (key.Length > 0) yield return new KeyValuePair<string, string>(key, line.Substring(eq + 1).Trim());
        }
    }

    readonly StringBuilder buffer = new StringBuilder();

    internal void Set(string key, object value)
    {
        if (String.IsNullOrEmpty(key) || key.IndexOfAny(new[] { '=', '\r', '\n', '\0' }) >= 0)
            throw new ArgumentException("无效的设置名称", "key");
        string text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        // 部分列表格式使用其他控制字符分隔，不能整体清洗。
        buffer.Append(key).Append('=').Append(text.Replace('\r',' ').Replace('\n',' ').Replace('\0',' ')).Append("\r\n");
    }

    internal bool Save(string path)
    {
        return TextFile.AtomicWriteText(path, buffer.ToString());
    }
}
