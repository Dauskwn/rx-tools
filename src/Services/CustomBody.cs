using System;

internal static class CustomBody
{
    internal const string CUSTOM_IMG_LOCAL_PREFIX = "[RXIMG:LOCAL]";
    internal const string CUSTOM_IMG_URL_PREFIX = "[RXIMG:URL]";
    internal const string CUSTOM_IMG_DEL_META_PREFIX = "[RXMETA:DEL]";

    internal static string BuildLocalImageBody(string path)
    {
        return CUSTOM_IMG_LOCAL_PREFIX + (path ?? "").Trim();
    }

    internal static string BuildUrlImageBody(string url)
    {
        return BuildUrlImageBody(url, "");
    }

    internal static string BuildUrlImageBody(string url, string delToken)
    {
        string u = (url ?? "").Trim();
        string tok = (delToken ?? "").Trim();
        if (tok.Length > 0)
            return CUSTOM_IMG_URL_PREFIX + u + "\n" + CUSTOM_IMG_DEL_META_PREFIX + tok;
        return CUSTOM_IMG_URL_PREFIX + u;
    }

    internal static string ExtractCustomDeleteToken(string rawBody)
    {
        string raw = rawBody ?? "";
        if (!raw.StartsWith(CUSTOM_IMG_URL_PREFIX, StringComparison.Ordinal)) return "";
        string[] lines = raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 1; i < lines.Length; i++)
        {
            string ln = lines[i].Trim();
            if (ln.StartsWith(CUSTOM_IMG_DEL_META_PREFIX, StringComparison.Ordinal))
                return ln.Substring(CUSTOM_IMG_DEL_META_PREFIX.Length).Trim();
        }
        return "";
    }

    /// <summary>
    /// 解析自定义条目正文：kind 0=纯文本，1=本地图片/GIF，2=图床直链（历史记录若带换行附加内容会自动截取首行）。
    /// </summary>
    internal static bool ParseCustomBody(string rawBody, out int kind, out string imgSource)
    {
        string raw = rawBody ?? "";
        if (raw.StartsWith(CUSTOM_IMG_LOCAL_PREFIX, StringComparison.Ordinal))
        {
            string rest = raw.Substring(CUSTOM_IMG_LOCAL_PREFIX.Length);
            int nl = rest.IndexOfAny(new char[] { '\r', '\n' });
            imgSource = (nl >= 0 ? rest.Substring(0, nl) : rest).Trim();
            kind = 1;
            return true;
        }
        if (raw.StartsWith(CUSTOM_IMG_URL_PREFIX, StringComparison.Ordinal))
        {
            string rest = raw.Substring(CUSTOM_IMG_URL_PREFIX.Length);
            int nl = rest.IndexOfAny(new char[] { '\r', '\n' });
            imgSource = (nl >= 0 ? rest.Substring(0, nl) : rest).Trim();
            kind = 2;
            return true;
        }
        kind = 0;
        imgSource = "";
        return false;
    }
}
