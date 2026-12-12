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
        buffer.Append(key).Append('=').Append(value).Append("\r\n");
    }

    internal bool Save(string path)
    {
        return TextFile.AtomicWriteText(path, buffer.ToString());
    }
}
