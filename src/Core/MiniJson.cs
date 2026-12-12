using System;
using System.Collections.Generic;
using System.Text;

internal static class MiniJson
{
    const int MAX_DEPTH = 64;

    public static object Parse(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        int i = text[0] == '\uFEFF' ? 1 : 0;
        object v = ParseValue(text, ref i, 0);
        SkipWs(text, ref i);
        if (i != text.Length) throw new FormatException("JSON trailing data");
        return v;
    }

    static void SkipWs(string s, ref int i)
    {
        while (i < s.Length)
        {
            char c = s[i];
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n') { i++; continue; }
            break;
        }
    }

    static object ParseValue(string s, ref int i, int depth)
    {
        if (depth > MAX_DEPTH) throw new FormatException("JSON nesting depth exceeded");
        SkipWs(s, ref i);
        if (i >= s.Length) throw new FormatException("JSON value expected");
        char c = s[i];
        if (c == '{') return ParseObject(s, ref i, depth + 1);
        if (c == '[') return ParseArray(s, ref i, depth + 1);
        if (c == '"') return ParseString(s, ref i);
        if (c == 't' && i + 4 <= s.Length && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
        if (c == 'f' && i + 5 <= s.Length && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
        if (c == 'n' && i + 4 <= s.Length && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
        return ParseNumber(s, ref i);
    }

    static Dictionary<string, object> ParseObject(string s, ref int i, int depth)
    {
        if (depth > MAX_DEPTH) throw new FormatException("JSON nesting depth exceeded");
        var d = new Dictionary<string, object>();
        i++;                     // {
        SkipWs(s, ref i);
        if (i < s.Length && s[i] == '}') { i++; return d; }
        while (true)
        {
            string k = ParseString(s, ref i);
            SkipWs(s, ref i);
            if (i >= s.Length || s[i++] != ':' || d.ContainsKey(k)) throw new FormatException("Invalid JSON key");
            d.Add(k, ParseValue(s, ref i, depth));
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; break; }
            if (i >= s.Length || s[i++] != ',') throw new FormatException("Invalid JSON object");
        }
        return d;
    }

    static List<object> ParseArray(string s, ref int i, int depth)
    {
        if (depth > MAX_DEPTH) throw new FormatException("JSON nesting depth exceeded");
        var list = new List<object>();
        i++;                     // [
        SkipWs(s, ref i);
        if (i < s.Length && s[i] == ']') { i++; return list; }
        while (true)
        {
            list.Add(ParseValue(s, ref i, depth));
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; break; }
            if (i >= s.Length || s[i++] != ',') throw new FormatException("Invalid JSON array");
        }
        return list;
    }

    static string ParseString(string s, ref int i)
    {
        SkipWs(s, ref i);
        if (i >= s.Length || s[i] != '"') throw new FormatException("JSON string expected");
        i++;
        var sb = new StringBuilder();
        while (i < s.Length)
        {
            char c = s[i++];
            if (c == '"') return sb.ToString();
            if (c < 32) throw new FormatException("Invalid JSON control character");
            if (c != '\\') { sb.Append(c); continue; }
            if (i >= s.Length) break;
            char e = s[i++];
            switch (e)
            {
                case '"': sb.Append('"'); break;
                case '\\': sb.Append('\\'); break;
                case '/': sb.Append('/'); break;
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case 'u':
                    int code;
                    if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), System.Globalization.NumberStyles.AllowHexSpecifier, null, out code))
                        throw new FormatException("Invalid JSON unicode escape");
                    sb.Append((char)code);
                    i += 4;
                    break;
                default: throw new FormatException("Invalid JSON escape");
            }
        }
        throw new FormatException("Unterminated JSON string");
    }

    static double ParseNumber(string s, ref int i)
    {
        int start = i;
        while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E')) i++;
        string token = s.Substring(start, i - start);
        double d;
        if (!System.Text.RegularExpressions.Regex.IsMatch(token, @"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([Ee][+-]?[0-9]+)?$")
            || !double.TryParse(token, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)
            || double.IsInfinity(d)) throw new FormatException("Invalid JSON number");
        return d;
    }

    internal static string JsonEsc(string s)
    {
        if (s == null) return "";
        var sb = new StringBuilder(s.Length + 16);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '"') sb.Append("\\\"");
            else if (c == '\\') sb.Append("\\\\");
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (c < ' ') sb.Append("\\u" + ((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    internal static string JsonUnesc(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\' && i + 1 < s.Length)
            {
                char n = s[i + 1];
                if (n == 'n') { sb.Append('\n'); i++; continue; }
                if (n == 'r') { sb.Append('\r'); i++; continue; }
                if (n == 't') { sb.Append('\t'); i++; continue; }
                if (n == '"') { sb.Append('"'); i++; continue; }
                if (n == '\\') { sb.Append('\\'); i++; continue; }
                if (n == 'u' && i + 5 < s.Length)
                {
                    int code;
                    if (int.TryParse(s.Substring(i + 2, 4), System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out code))
                    {
                        sb.Append((char)code);
                        i += 5;
                        continue;
                    }
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    internal static string JsonField(string json, string key)
    {
        if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key)) return "";
        try
        {
            var dict = MiniJson.Parse(json) as Dictionary<string, object>;
            if (dict == null) return "";
            object val;
            if (!dict.TryGetValue(key, out val) || val == null) return "";
            var s = val as string;
            if (s != null) return s;
            if (val is bool) return ((bool)val) ? "true" : "false";
            return Convert.ToString(val, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        }
        catch
        {
            return "";
        }
    }

    internal static string JsonDictStr(Dictionary<string, object> d, string key)
    {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null) return "";
        var s = v as string;
        if (s != null) return s;
        return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    internal static long JsonDictLong(Dictionary<string, object> d, string key, long defVal)
    {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null) return defVal;
        try { return Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture); }
        catch { return defVal; }
    }

    internal static int JsonDictInt(Dictionary<string, object> d, string key, int defVal)
    {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null) return defVal;
        try { return Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture); }
        catch { return defVal; }
    }
}
