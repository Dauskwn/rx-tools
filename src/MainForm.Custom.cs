using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WSize = Windows.Foundation.Size;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

public partial class MainForm
{
    static string Shorten(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Length > 60 ? s.Substring(0, 60) + "…" : s;
    }

    // ===================== 自定义文本 =====================

    string customPath = "";
    string[] cTitles = new string[0];
    string[] cTexts = new string[0];
    int customSampleVer = 0;
    int customCardsGen = 0;
    MemoryStream customPreviewStream;
    PictureBox customPreviewPic;

    internal const int BUILTIN_IMAGE_SAMPLE_VER = 1;
    internal const string BUILTIN_SAMPLE_GIF_TITLE = "唐蛇-直链GIF图样例";
    internal const string BUILTIN_SAMPLE_GIF_URL = "https://picui.ogmua.cn/s1/2026/12/08/6b170a55a206d.gif";
    internal const string BUILTIN_SAMPLE_STATIC_TITLE = "蛆猝死-本地静态图样例";
    internal const string BUILTIN_SAMPLE_STATIC_RES = "sample_qucusi.jpg";
    internal const string BUILTIN_SAMPLE_STATIC_REL = @"custom-images\sample_qucusi.jpg";

    internal const string CUSTOM_IMG_LOCAL_PREFIX = "[RXIMG:LOCAL]";
    internal const string CUSTOM_IMG_URL_PREFIX = "[RXIMG:URL]";
    internal const string CUSTOM_IMG_DEL_META_PREFIX = "[RXMETA:DEL]";

    internal static bool IsGifSource(string src)
    {
        if (string.IsNullOrEmpty(src)) return false;
        string s = src.Trim();
        int q = s.IndexOfAny(new char[] { '?', '#' });
        if (q >= 0) s = s.Substring(0, q);
        return s.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsGifBytes(byte[] raw)
    {
        return raw != null && raw.Length >= 6
            && raw[0] == 0x47 && raw[1] == 0x49 && raw[2] == 0x46 && raw[3] == 0x38
            && (raw[4] == 0x37 || raw[4] == 0x39) && raw[5] == 0x61;
    }

    /// <summary>
    /// 智能推荐图片存储方式：1=本地直发（静态图片），2=图床直链（GIF 动图）。
    /// </summary>
    internal static int RecommendImageStorageKind(bool isGif)
    {
        return isGif ? 2 : 1;
    }

    internal static string ExtractUrlHostShort(string url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        string u = url.Trim();
        Uri parsed;
        if (Uri.TryCreate(u, UriKind.Absolute, out parsed) && !string.IsNullOrEmpty(parsed.Host))
            return parsed.Host;
        return Shorten(u);
    }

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

    string GetCustomImagesDir()
    {
        string baseDir = !string.IsNullOrEmpty(dataRootDir)
            ? dataRootDir
            : Path.GetDirectoryName(Application.ExecutablePath);
        return Path.Combine(baseDir ?? "", "custom-images");
    }

    string GetCustomImageCacheDir()
    {
        return Path.Combine(GetCustomImagesDir(), "cache");
    }

    internal static string ResolveLocalImagePathUnder(string baseDir, string storedPath)
    {
        if (string.IsNullOrEmpty(baseDir)) return "";
        string p = (storedPath ?? "").Trim();
        if (p.Length == 0) return "";
        if (p.StartsWith("\\\\", StringComparison.Ordinal) || p.StartsWith("//", StringComparison.Ordinal))
            return "";
        try
        {
            string imgRoot = Path.GetFullPath(Path.Combine(baseDir, "custom-images"));
            if (!imgRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                imgRoot += Path.DirectorySeparatorChar;
            string candidate = Path.IsPathRooted(p)
                ? Path.GetFullPath(p)
                : Path.GetFullPath(Path.Combine(baseDir, p));
            if (!candidate.StartsWith(imgRoot, StringComparison.OrdinalIgnoreCase))
                return "";
            return candidate;
        }
        catch { return ""; }
    }

    string ResolveLocalImagePath(string storedPath)
    {
        string baseDir = !string.IsNullOrEmpty(dataRootDir)
            ? dataRootDir
            : Path.GetDirectoryName(Application.ExecutablePath);
        return ResolveLocalImagePathUnder(baseDir ?? "", storedPath);
    }

    static string HashUrlKey16(string url)
    {
        byte[] data = Encoding.UTF8.GetBytes((url ?? "").Trim());
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            byte[] h = sha.ComputeHash(data);
            var sb = new StringBuilder(16);
            for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
            return sb.ToString();
        }
    }

    string GetRemoteCachePath(string url)
    {
        return Path.Combine(GetCustomImageCacheDir(), HashUrlKey16(url) + ".img");
    }

    static Bitmap CreateThumbBitmapFromBytes(byte[] bytes, int maxSide)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            using (var ms = new MemoryStream(bytes))
            using (var src = Image.FromStream(ms))
            {
                int sw = Math.Max(1, src.Width);
                int sh = Math.Max(1, src.Height);
                float sc = Math.Min((float)maxSide / sw, (float)maxSide / sh);
                if (sc > 1f) sc = 1f;
                int dw = Math.Max(1, (int)Math.Round(sw * sc));
                int dh = Math.Max(1, (int)Math.Round(sh * sc));
                var bmp = new Bitmap(dw, dh, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                    g.Clear(Color.Transparent);
                    g.DrawImage(src, 0, 0, dw, dh);
                }
                return bmp;
            }
        }
        catch { return null; }
    }

    static Bitmap CreateThumbBitmapFromFile(string filePath, int maxSide)
    {
        try
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return null;
            return CreateThumbBitmapFromBytes(File.ReadAllBytes(filePath), maxSide);
        }
        catch { return null; }
    }

    string ImportImageFileToStore(string srcFilePath)
    {
        string dir = GetCustomImagesDir();
        Directory.CreateDirectory(dir);
        string ext = (Path.GetExtension(srcFilePath) ?? "").ToLowerInvariant();
        if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".bmp" && ext != ".gif")
            ext = ".png";
        string fname = "img_" + DateTime.Now.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext;
        string dst = Path.Combine(dir, fname);
        File.Copy(srcFilePath, dst, true);
        return Path.Combine("custom-images", fname);
    }

    string SaveClipboardImageToStore(Image img)
    {
        string dir = GetCustomImagesDir();
        Directory.CreateDirectory(dir);
        string fname = "img_" + DateTime.Now.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".png";
        string dst = Path.Combine(dir, fname);
        using (var copy = new Bitmap(img.Width, img.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(copy))
            {
                g.Clear(Color.Transparent);
                g.DrawImage(img, 0, 0, img.Width, img.Height);
            }
            copy.Save(dst, System.Drawing.Imaging.ImageFormat.Png);
        }
        return Path.Combine("custom-images", fname);
    }

    string SaveImageBytesToStore(byte[] raw, string fileNameHint)
    {
        if (raw == null || raw.Length == 0) throw new ArgumentException("图片数据为空");
        string dir = GetCustomImagesDir();
        Directory.CreateDirectory(dir);

        string safeName;
        string mime = GuessImageMimeAndExt(fileNameHint, raw, out safeName);
        string ext = ".png";
        if (mime == "image/gif") ext = ".gif";
        else if (mime == "image/jpeg") ext = ".jpg";
        else if (mime == "image/bmp") ext = ".bmp";
        else if (mime == "image/png") ext = ".png";

        string fname = "img_" + DateTime.Now.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext;
        string dst = Path.Combine(dir, fname);

        if (mime == "image/gif" || mime == "image/png" || mime == "image/jpeg" || mime == "image/bmp")
        {
            File.WriteAllBytes(dst, raw);
        }
        else
        {
            using (var ms = new MemoryStream(raw))
            using (var src = Image.FromStream(ms))
            using (var copy = new Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(copy))
                {
                    g.Clear(Color.Transparent);
                    g.DrawImage(src, 0, 0, src.Width, src.Height);
                }
                copy.Save(dst, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        return Path.Combine("custom-images", fname);
    }

    sealed class ImageGuideBanner : Control
    {
        int tone = 0; // 0=蓝灰引导, 1=绿色推荐, 2=靛蓝GIF推荐, 3=琥珀温和提醒
        string bannerText = "";
        Font fText;

        public ImageGuideBanner(Font font)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                   | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            fText = font;
        }

        public void SetState(int newTone, string text)
        {
            string t = text ?? "";
            if (tone == newTone && bannerText == t) return;
            tone = newTone;
            bannerText = t;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int w = ClientSize.Width, h = ClientSize.Height;
            g.Clear(Parent != null ? Parent.BackColor : ThemePalette.Surface);
            if (w <= 8 || h <= 8) return;

            bool dark = ThemePalette.Dark;
            Color bg, bd, bar, fg;
            if (tone == 1)
            {
                bg = dark ? Color.FromArgb(16, 44, 34) : Color.FromArgb(236, 253, 245);
                bd = dark ? Color.FromArgb(30, 92, 68) : Color.FromArgb(167, 243, 208);
                bar = Color.FromArgb(16, 185, 129);
                fg = dark ? Color.FromArgb(187, 247, 218) : Color.FromArgb(6, 95, 70);
            }
            else if (tone == 2)
            {
                bg = dark ? Color.FromArgb(26, 30, 58) : Color.FromArgb(238, 242, 255);
                bd = dark ? Color.FromArgb(67, 76, 148) : Color.FromArgb(199, 210, 254);
                bar = Color.FromArgb(99, 102, 241);
                fg = dark ? Color.FromArgb(214, 222, 255) : Color.FromArgb(55, 48, 163);
            }
            else if (tone == 3)
            {
                bg = dark ? Color.FromArgb(52, 36, 14) : Color.FromArgb(255, 251, 235);
                bd = dark ? Color.FromArgb(133, 88, 26) : Color.FromArgb(253, 230, 138);
                bar = Color.FromArgb(245, 158, 11);
                fg = dark ? Color.FromArgb(254, 235, 185) : Color.FromArgb(146, 64, 14);
            }
            else
            {
                bg = dark ? Color.FromArgb(24, 34, 48) : Color.FromArgb(241, 245, 249);
                bd = dark ? Color.FromArgb(52, 72, 98) : Color.FromArgb(203, 213, 225);
                bar = Color.FromArgb(59, 130, 246);
                fg = dark ? Color.FromArgb(210, 222, 238) : Color.FromArgb(51, 65, 85);
            }

            Rectangle outer = new Rectangle(0, 0, w - 1, h - 1);
            using (var bb = new SolidBrush(bg))
                Native.FillRoundedRect(g, bb, outer, 6);
            using (var bp = new Pen(bd, 1f))
                Native.DrawRoundedRect(g, bp, outer, 6);

            Rectangle stripe = new Rectangle(4, 6, 4, Math.Max(8, h - 12));
            using (var sb = new SolidBrush(bar))
                Native.FillRoundedRect(g, sb, stripe, 2);

            Rectangle tr = new Rectangle(16, 4, Math.Max(40, w - 26), Math.Max(16, h - 8));
            TextRenderer.DrawText(
                g,
                bannerText,
                fText ?? Font,
                tr,
                fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }
    }

    static bool TrySetClipboardImageBytes(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0) return false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using (var ms = new MemoryStream(bytes))
                using (var src = Image.FromStream(ms))
                using (var bmp = new Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        g.DrawImage(src, 0, 0, src.Width, src.Height);
                    }
                    Clipboard.SetImage(bmp);
                    return true;
                }
            }
            catch
            {
                if (attempt < 2) System.Threading.Thread.Sleep(25);
            }
        }
        return false;
    }

    internal static bool IsPrivateOrLoopbackIp(IPAddress ip)
    {
        if (ip == null) return true;
        try { if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4(); } catch { }
        if (IPAddress.IsLoopback(ip)) return true;
        byte[] b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork && b.Length == 4)
        {
            if (b[0] == 0 || b[0] == 10 || b[0] == 127) return true;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;
            if (b[0] == 169 && b[1] == 254) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] >= 224) return true;
            return false;
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6 && b.Length == 16)
        {
            if (ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.IPv6None)
                || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast)
                return true;
            if ((b[0] & 0xFE) == 0xFC) return true;
            return false;
        }
        return true;
    }

    internal static bool IsSafeRemoteImageUrl(string url)
    {
        if (string.IsNullOrEmpty(url)) return false;
        Uri uri;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
        if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
        if (uri.IsLoopback) return false;
        string host = (uri.DnsSafeHost ?? "").Trim().ToLowerInvariant();
        if (host.Length == 0 || host == "localhost"
            || host.EndsWith(".local", StringComparison.Ordinal)
            || host.EndsWith(".internal", StringComparison.Ordinal))
            return false;
        IPAddress literalIp;
        if (IPAddress.TryParse(host, out literalIp) && IsPrivateOrLoopbackIp(literalIp))
            return false;
        return true;
    }

    static byte[] DownloadRemoteImageBytes(string url)
    {
        string currentUrl = (url ?? "").Trim();
        for (int hop = 0; hop <= 3; hop++)
        {
            if (!IsSafeRemoteImageUrl(currentUrl))
                throw new InvalidOperationException("仅支持公网 https:// 图片直链");

            Uri curUri = new Uri(currentUrl);
            IPAddress literalIp;
            if (!IPAddress.TryParse(curUri.DnsSafeHost, out literalIp))
            {
                IPAddress[] addrs = Dns.GetHostAddresses(curUri.DnsSafeHost);
                if (addrs == null || addrs.Length == 0)
                    throw new InvalidOperationException("无法解析图片域名");
                for (int ai = 0; ai < addrs.Length; ai++)
                {
                    if (IsPrivateOrLoopbackIp(addrs[ai]))
                        throw new InvalidOperationException("禁止访问内网或回环地址的图片链接");
                }
            }

            var req = (HttpWebRequest)WebRequest.Create(currentUrl);
            req.Method = "GET";
            req.AllowAutoRedirect = false;
            req.Timeout = 8000;
            req.ReadWriteTimeout = 8000;
            req.UserAgent = "Mozilla/5.0";
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                int code = (int)resp.StatusCode;
                if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                {
                    string loc = resp.Headers["Location"];
                    if (string.IsNullOrEmpty(loc)) return null;
                    Uri nextUri;
                    if (!Uri.TryCreate(curUri, loc, out nextUri)) return null;
                    currentUrl = nextUri.AbsoluteUri;
                    continue;
                }
                if (resp.ContentLength > 8 * 1024 * 1024)
                    throw new Exception("图片体积超过 8 MB 限制");

                using (var st = resp.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    if (st == null) return null;
                    byte[] buf = new byte[16384];
                    int total = 0;
                    int n;
                    while ((n = st.Read(buf, 0, buf.Length)) > 0)
                    {
                        total += n;
                        if (total > 8 * 1024 * 1024) throw new Exception("图片体积超过 8 MB 限制");
                        ms.Write(buf, 0, n);
                    }
                    byte[] raw = ms.ToArray();
                    using (var vms = new MemoryStream(raw))
                    using (var test = Image.FromStream(vms))
                    {
                        if (test.Width <= 0 || test.Height <= 0) return null;
                    }
                    return raw;
                }
            }
        }
        throw new InvalidOperationException("图片重定向次数过多");
    }

    internal const string PICUI_UPLOAD_API = "https://picui.cn/api/v1/upload";

    internal static string GuessImageMimeAndExt(string fileName, byte[] raw, out string safeFileName)
    {
        string ext = "";
        string mime = "";

        if (raw != null && raw.Length >= 6)
        {
            // GIF87a / GIF89a
            if (raw[0] == 0x47 && raw[1] == 0x49 && raw[2] == 0x46 && raw[3] == 0x38
                && (raw[4] == 0x37 || raw[4] == 0x39) && raw[5] == 0x61)
            {
                ext = ".gif";
                mime = "image/gif";
            }
        }
        if (ext.Length == 0 && raw != null && raw.Length >= 4)
        {
            // PNG: 89 50 4E 47
            if (raw[0] == 0x89 && raw[1] == 0x50 && raw[2] == 0x4E && raw[3] == 0x47)
            {
                ext = ".png";
                mime = "image/png";
            }
            // JPEG: FF D8 FF
            else if (raw[0] == 0xFF && raw[1] == 0xD8 && raw[2] == 0xFF)
            {
                ext = ".jpg";
                mime = "image/jpeg";
            }
        }
        if (ext.Length == 0 && raw != null && raw.Length >= 12)
        {
            // WebP: RIFF....WEBP
            if (raw[0] == 0x52 && raw[1] == 0x49 && raw[2] == 0x46 && raw[3] == 0x46
                && raw[8] == 0x57 && raw[9] == 0x45 && raw[10] == 0x42 && raw[11] == 0x50)
            {
                ext = ".webp";
                mime = "image/webp";
            }
        }
        if (ext.Length == 0 && raw != null && raw.Length >= 2)
        {
            // BMP: BM
            if (raw[0] == 0x42 && raw[1] == 0x4D)
            {
                ext = ".bmp";
                mime = "image/bmp";
            }
        }

        if (ext.Length == 0)
        {
            string rawExt = (Path.GetExtension(fileName ?? "") ?? "").ToLowerInvariant();
            if (rawExt == ".gif") { ext = ".gif"; mime = "image/gif"; }
            else if (rawExt == ".jpg" || rawExt == ".jpeg") { ext = ".jpg"; mime = "image/jpeg"; }
            else if (rawExt == ".webp") { ext = ".webp"; mime = "image/webp"; }
            else if (rawExt == ".bmp") { ext = ".bmp"; mime = "image/bmp"; }
            else { ext = ".png"; mime = "image/png"; }
        }

        safeFileName = "upload" + ext;
        return mime;
    }

    internal static string ParsePicuiUploadUrl(string json, out string errorMsg)
    {
        errorMsg = "";
        if (string.IsNullOrEmpty(json))
        {
            errorMsg = "图床返回空响应";
            return "";
        }
        string trimmed = json.Trim();
        if (!trimmed.StartsWith("{") || !trimmed.EndsWith("}"))
        {
            errorMsg = "图床响应格式异常";
            return "";
        }

        string msg = JsonField(trimmed, "message").Replace("\\/", "/");
        Match ms = Regex.Match(trimmed, "\"status\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
        bool ok = ms.Success && string.Equals(ms.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
        if (!ok)
        {
            errorMsg = !string.IsNullOrEmpty(msg) ? msg : "图床拒绝本次上传";
            return "";
        }

        string url = "";
        Match ml = Regex.Match(trimmed, "\"links\"\\s*:\\s*\\{[\\s\\S]*?\"url\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        if (ml.Success)
            url = JsonUnesc(ml.Groups[1].Value);
        else
            url = JsonField(trimmed, "url");
        url = (url ?? "").Replace("\\/", "/").Trim();

        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            errorMsg = "未从图床响应中找到有效直链";
            return "";
        }
        return url;
    }

    static string UploadImageBytesToPicui(byte[] raw, string fileName, out string errorMsg)
    {
        errorMsg = "";
        if (raw == null || raw.Length == 0)
        {
            errorMsg = "图片内容为空";
            return "";
        }
        if (raw.Length > 15 * 1024 * 1024)
        {
            errorMsg = "图片超过 15 MB 上限，无法上传";
            return "";
        }

        string safeName;
        string mime = GuessImageMimeAndExt(fileName, raw, out safeName);
        string boundary = "----RXToolboxBoundary" + Guid.NewGuid().ToString("N");

        byte[] headerBytes = Encoding.UTF8.GetBytes(
            "--" + boundary + "\r\n"
            + "Content-Disposition: form-data; name=\"file\"; filename=\"" + safeName + "\"\r\n"
            + "Content-Type: " + mime + "\r\n\r\n");
        byte[] footerBytes = Encoding.UTF8.GetBytes("\r\n--" + boundary + "--\r\n");

        byte[] bodyBytes;
        using (var bodyMs = new MemoryStream(headerBytes.Length + raw.Length + footerBytes.Length))
        {
            bodyMs.Write(headerBytes, 0, headerBytes.Length);
            bodyMs.Write(raw, 0, raw.Length);
            bodyMs.Write(footerBytes, 0, footerBytes.Length);
            bodyBytes = bodyMs.ToArray();
        }

        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

        string respText = "";
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(PICUI_UPLOAD_API);
            req.Method = "POST";
            req.ContentType = "multipart/form-data; boundary=" + boundary;
            req.Accept = "application/json";
            req.UserAgent = "Mozilla/5.0";
            req.Timeout = 25000;
            req.ReadWriteTimeout = 25000;
            req.ContentLength = bodyBytes.Length;

            using (var reqSt = req.GetRequestStream())
            {
                reqSt.Write(bodyBytes, 0, bodyBytes.Length);
            }
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var st = resp.GetResponseStream())
            using (var sr = new StreamReader(st, Encoding.UTF8))
            {
                respText = sr.ReadToEnd();
            }
        }
        catch (WebException wex)
        {
            if (wex.Response != null)
            {
                try
                {
                    using (var er = wex.Response)
                    using (var st = er.GetResponseStream())
                    using (var sr = new StreamReader(st, Encoding.UTF8))
                    {
                        respText = sr.ReadToEnd();
                    }
                }
                catch { }
            }
            if (string.IsNullOrEmpty(respText))
            {
                errorMsg = "网络请求失败：" + wex.Message;
                return "";
            }
        }
        catch (Exception ex)
        {
            errorMsg = "上传失败：" + ex.Message;
            return "";
        }

        return ParsePicuiUploadUrl(respText, out errorMsg);
    }

    internal const string CF_IMG_UPLOAD_API = "https://rx-tools.pages.dev/api/img/upload";
    internal const string CF_IMG_DELETE_API = "https://rx-tools.pages.dev/api/img/delete";
    internal const int PICUI_GUEST_MAX_BYTES = 2 * 1024 * 1024;
    internal const int CF_IMG_MAX_BYTES = 10 * 1024 * 1024;

    internal static string ParseCfImageUploadResult(
        string json,
        out long ipUsedBytes,
        out long ipQuotaBytes,
        out bool dedup,
        out string errorMsg)
    {
        string ignoredToken;
        return ParseCfImageUploadResult(json, out ignoredToken, out ipUsedBytes, out ipQuotaBytes, out dedup, out errorMsg);
    }

    internal static string ParseCfImageUploadResult(
        string json,
        out string delToken,
        out long ipUsedBytes,
        out long ipQuotaBytes,
        out bool dedup,
        out string errorMsg)
    {
        delToken = "";
        ipUsedBytes = 0;
        ipQuotaBytes = 0;
        dedup = false;
        errorMsg = "";

        if (string.IsNullOrEmpty(json))
        {
            errorMsg = "RX 图床返回空响应";
            return "";
        }
        string trimmed = json.Trim();
        if (!trimmed.StartsWith("{") || !trimmed.EndsWith("}"))
        {
            errorMsg = "RX 图床响应格式异常";
            return "";
        }

        Match mUsed = Regex.Match(trimmed, "\"ipUsedBytes\"\\s*:\\s*(\\d+)");
        if (mUsed.Success) long.TryParse(mUsed.Groups[1].Value, out ipUsedBytes);

        Match mQuota = Regex.Match(trimmed, "\"ipQuotaBytes\"\\s*:\\s*(\\d+)");
        if (mQuota.Success) long.TryParse(mQuota.Groups[1].Value, out ipQuotaBytes);

        Match mDedup = Regex.Match(trimmed, "\"dedup\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
        dedup = mDedup.Success && string.Equals(mDedup.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);

        Match mOk = Regex.Match(trimmed, "\"ok\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
        bool ok = mOk.Success && string.Equals(mOk.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
        if (!ok)
        {
            string err = JsonField(trimmed, "error").Replace("\\/", "/").Trim();
            errorMsg = !string.IsNullOrEmpty(err) ? err : "RX 图床拒绝本次上传";
            return "";
        }

        string url = JsonField(trimmed, "url").Replace("\\/", "/").Trim();
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            errorMsg = "未从 RX 图床响应中找到有效直链";
            return "";
        }
        delToken = JsonField(trimmed, "delToken").Trim();
        return url;
    }

    internal static bool ParseCfImageDeleteResult(
        string json,
        out long refundedBytes,
        out long ipUsedBytes,
        out long ipQuotaBytes,
        out bool alreadyDeleted,
        out string errorMsg)
    {
        refundedBytes = 0;
        ipUsedBytes = 0;
        ipQuotaBytes = 0;
        alreadyDeleted = false;
        errorMsg = "";

        if (string.IsNullOrEmpty(json))
        {
            errorMsg = "RX 图床返回空响应";
            return false;
        }
        string trimmed = json.Trim();
        if (!trimmed.StartsWith("{") || !trimmed.EndsWith("}"))
        {
            errorMsg = "RX 图床响应格式异常";
            return false;
        }

        Match mRef = Regex.Match(trimmed, "\"refundedBytes\"\\s*:\\s*(\\d+)");
        if (mRef.Success) long.TryParse(mRef.Groups[1].Value, out refundedBytes);

        Match mUsed = Regex.Match(trimmed, "\"ipUsedBytes\"\\s*:\\s*(\\d+)");
        if (mUsed.Success) long.TryParse(mUsed.Groups[1].Value, out ipUsedBytes);

        Match mQuota = Regex.Match(trimmed, "\"ipQuotaBytes\"\\s*:\\s*(\\d+)");
        if (mQuota.Success) long.TryParse(mQuota.Groups[1].Value, out ipQuotaBytes);

        Match mAlready = Regex.Match(trimmed, "\"alreadyDeleted\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
        alreadyDeleted = mAlready.Success && string.Equals(mAlready.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);

        Match mOk = Regex.Match(trimmed, "\"ok\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
        bool ok = mOk.Success && string.Equals(mOk.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
        if (!ok)
        {
            string err = JsonField(trimmed, "error").Replace("\\/", "/").Trim();
            errorMsg = !string.IsNullOrEmpty(err) ? err : "云端删除失败";
            return false;
        }
        return true;
    }

    static bool DeleteCfImageRemote(
        string url,
        string delToken,
        out long refundedBytes,
        out long ipUsedBytes,
        out long ipQuotaBytes,
        out string errorMsg)
    {
        refundedBytes = 0;
        ipUsedBytes = 0;
        ipQuotaBytes = 0;
        errorMsg = "";

        if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(delToken))
        {
            errorMsg = "缺少直链地址或删除凭证";
            return false;
        }

        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

        string bodyJson = "{\"url\":\"" + JsonEsc(url.Trim()) + "\",\"delToken\":\"" + JsonEsc(delToken.Trim()) + "\"}";
        byte[] bodyBytes = Encoding.UTF8.GetBytes(bodyJson);
        string respText = "";
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(CF_IMG_DELETE_API);
            req.Method = "POST";
            req.ContentType = "application/json; charset=utf-8";
            req.Accept = "application/json";
            req.UserAgent = "RXToolbox/" + APP_VERSION_NUM;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            req.ContentLength = bodyBytes.Length;

            using (var reqSt = req.GetRequestStream())
            {
                reqSt.Write(bodyBytes, 0, bodyBytes.Length);
            }
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var st = resp.GetResponseStream())
            using (var sr = new StreamReader(st, Encoding.UTF8))
            {
                respText = sr.ReadToEnd();
            }
        }
        catch (WebException wex)
        {
            if (wex.Response != null)
            {
                try
                {
                    using (var er = wex.Response)
                    using (var st = er.GetResponseStream())
                    using (var sr = new StreamReader(st, Encoding.UTF8))
                    {
                        respText = sr.ReadToEnd();
                    }
                }
                catch { }
            }
            if (string.IsNullOrEmpty(respText))
            {
                errorMsg = "网络请求失败：" + wex.Message;
                return false;
            }
        }
        catch (Exception ex)
        {
            errorMsg = "请求失败：" + ex.Message;
            return false;
        }

        bool alreadyDeleted;
        return ParseCfImageDeleteResult(respText, out refundedBytes, out ipUsedBytes, out ipQuotaBytes, out alreadyDeleted, out errorMsg);
    }

    static string UploadImageBytesToCf(
        byte[] raw,
        string fileName,
        out string delToken,
        out long ipUsedBytes,
        out long ipQuotaBytes,
        out bool dedup,
        out string errorMsg)
    {
        delToken = "";
        ipUsedBytes = 0;
        ipQuotaBytes = 0;
        dedup = false;
        errorMsg = "";

        if (raw == null || raw.Length == 0)
        {
            errorMsg = "图片内容为空";
            return "";
        }
        if (raw.Length > CF_IMG_MAX_BYTES)
        {
            errorMsg = "图片超过 10 MB 单张上限，无法上传";
            return "";
        }

        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

        string respText = "";
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(CF_IMG_UPLOAD_API);
            req.Method = "POST";
            req.ContentType = "application/octet-stream";
            req.Accept = "application/json";
            req.UserAgent = "RXToolbox/" + APP_VERSION_NUM;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.ContentLength = raw.Length;

            using (var reqSt = req.GetRequestStream())
            {
                reqSt.Write(raw, 0, raw.Length);
            }
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var st = resp.GetResponseStream())
            using (var sr = new StreamReader(st, Encoding.UTF8))
            {
                respText = sr.ReadToEnd();
            }
        }
        catch (WebException wex)
        {
            if (wex.Response != null)
            {
                try
                {
                    using (var er = wex.Response)
                    using (var st = er.GetResponseStream())
                    using (var sr = new StreamReader(st, Encoding.UTF8))
                    {
                        respText = sr.ReadToEnd();
                    }
                }
                catch { }
            }
            if (string.IsNullOrEmpty(respText))
            {
                errorMsg = "网络请求失败：" + wex.Message;
                return "";
            }
        }
        catch (Exception ex)
        {
            errorMsg = "上传失败：" + ex.Message;
            return "";
        }

        return ParseCfImageUploadResult(respText, out delToken, out ipUsedBytes, out ipQuotaBytes, out dedup, out errorMsg);
    }

    static string UploadImageBytesAuto(
        byte[] raw,
        string fileName,
        out string hostLabel,
        out string quotaNote,
        out string delToken,
        out string errorMsg)
    {
        hostLabel = "";
        quotaNote = "";
        delToken = "";
        errorMsg = "";

        if (raw == null || raw.Length == 0)
        {
            errorMsg = "图片内容为空";
            return "";
        }
        if (raw.Length > CF_IMG_MAX_BYTES)
        {
            errorMsg = string.Format("图片体积 {0:0.0} MB 超过 10 MB 单张上限，请压缩后再试",
                raw.Length / (1024.0 * 1024.0));
            return "";
        }

        if (raw.Length <= PICUI_GUEST_MAX_BYTES)
        {
            hostLabel = "PICUI 免费图床";
            return UploadImageBytesToPicui(raw, fileName, out errorMsg);
        }

        hostLabel = "RX 专属图床 (CF R2)";
        long used, quota;
        bool dedup;
        string url = UploadImageBytesToCf(raw, fileName, out delToken, out used, out quota, out dedup, out errorMsg);
        if (!string.IsNullOrEmpty(url) && quota > 0)
        {
            quotaNote = string.Format("\r\n当前 IP 配额：{0:0.0} / {1:0} MB{2}",
                used / (1024.0 * 1024.0),
                quota / (1024.0 * 1024.0),
                dedup ? "（秒传去重）" : "");
        }
        return url;
    }

    void LoadRemoteThumbAsync(string url, CustomPhraseCard targetCard, int gen)
    {
        string cachePath = GetRemoteCachePath(url);
        if (File.Exists(cachePath))
        {
            Bitmap cached = CreateThumbBitmapFromFile(cachePath, 128);
            if (cached != null)
            {
                if (targetCard.ThumbImage != null) targetCard.ThumbImage.Dispose();
                targetCard.ThumbImage = cached;
                targetCard.Invalidate();
                return;
            }
        }

        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                byte[] bytes = DownloadRemoteImageBytes(url);
                if (bytes == null || bytes.Length == 0) return;
                try
                {
                    Directory.CreateDirectory(GetCustomImageCacheDir());
                    File.WriteAllBytes(cachePath, bytes);
                }
                catch { }
                Bitmap bmp = CreateThumbBitmapFromBytes(bytes, 128);
                if (bmp == null) return;
                SafeBeginInvoke(delegate
                {
                    if (isClosing || IsDisposed || targetCard.IsDisposed || gen != customCardsGen)
                    {
                        bmp.Dispose();
                        return;
                    }
                    if (targetCard.ThumbImage != null) targetCard.ThumbImage.Dispose();
                    targetCard.ThumbImage = bmp;
                    targetCard.Invalidate();
                });
            }
            catch (Exception ex) { Native.LogWarn("custom-img-dl", ex); }
        });
    }

    void CopyCustomEntry(string title, string rawBody, bool forceStaticBitmap)
    {
        int kind;
        string imgSrc;
        if (!ParseCustomBody(rawBody, out kind, out imgSrc))
        {
            CopyToClipboard(title, rawBody);
            return;
        }

        if (kind == 1)
        {
            string fullPath = ResolveLocalImagePath(imgSrc);
            if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
            {
                if (toast != null) toast.ShowText("找不到本地图片文件：" + imgSrc);
                return;
            }
            byte[] bytes = File.ReadAllBytes(fullPath);
            if (TrySetClipboardImageBytes(bytes))
            {
                if (toast != null)
                {
                    toast.ShowText(IsGifSource(fullPath)
                        ? ("已复制静态首帧：" + title + "（发动图请改用图床直链）")
                        : ("已复制图片：" + title));
                }
            }
            else if (toast != null) toast.ShowText("复制图片失败，请检查文件格式或剪贴板占用");
        }
        else if (kind == 2)
        {
            if (forceStaticBitmap)
            {
                string cp = GetRemoteCachePath(imgSrc);
                if (!File.Exists(cp))
                {
                    if (toast != null) toast.ShowText("图片尚未缓存完成，请稍候重试");
                    return;
                }
                if (TrySetClipboardImageBytes(File.ReadAllBytes(cp)))
                {
                    if (toast != null) toast.ShowText("已复制静态图片：" + title);
                }
                else if (toast != null) toast.ShowText("复制图片失败，请检查剪贴板占用");
                return;
            }

            if (TrySetClipboardText(imgSrc))
            {
                bool gif = IsGifSource(imgSrc);
                if (toast != null)
                {
                    toast.ShowText(gif
                        ? ("已复制动图直链：" + title)
                        : ("已复制图片直链：" + title));
                }
            }
            else if (toast != null) toast.ShowText("复制失败：剪贴板正被其它软件占用");
        }
    }

    void DisposeCustomPreviewImage()
    {
        try
        {
            if (customPreviewPic != null && !customPreviewPic.IsDisposed)
            {
                var old = customPreviewPic.Image;
                customPreviewPic.Image = null;
                if (old != null) old.Dispose();
            }
        }
        catch { }
        try
        {
            if (customPreviewStream != null)
            {
                customPreviewStream.Dispose();
                customPreviewStream = null;
            }
        }
        catch { }
    }

    void TryCleanupOrphanLocalImage(string rawBody, int ignoreIndex)
    {
        int kind;
        string src;
        if (!ParseCustomBody(rawBody, out kind, out src) || kind != 1) return;
        string full = ResolveLocalImagePath(src);
        string storeDir = Path.GetFullPath(GetCustomImagesDir()) + Path.DirectorySeparatorChar;
        if (string.IsNullOrEmpty(full) || !full.StartsWith(storeDir, StringComparison.OrdinalIgnoreCase)) return;

        for (int i = 0; i < cTexts.Length; i++)
        {
            if (i == ignoreIndex) continue;
            int k2;
            string s2;
            if (ParseCustomBody(cTexts[i], out k2, out s2) && k2 == 1)
            {
                if (string.Equals(ResolveLocalImagePath(s2), full, StringComparison.OrdinalIgnoreCase))
                    return;
            }
        }
        try { if (File.Exists(full)) File.Delete(full); } catch { }
    }

    void RemoveCustomEntryAt(int idx)
    {
        if (idx < 0 || idx >= cTitles.Length) return;
        string removedBody = cTexts[idx];
        var nt = new string[cTitles.Length - 1];
        var nx = new string[cTexts.Length - 1];
        for (int k = 0, j = 0; k < cTitles.Length; k++)
        {
            if (k == idx) continue;
            nt[j] = cTitles[k]; nx[j] = cTexts[k]; j++;
        }
        cTitles = nt; cTexts = nx;
        SaveCustom();
        TryCleanupOrphanLocalImage(removedBody, -1);
    }

    void DeleteCloudImageInBackground(string title, string url, string delToken)
    {
        try
        {
            string cp = GetRemoteCachePath(url);
            if (!string.IsNullOrEmpty(cp) && File.Exists(cp)) File.Delete(cp);
        }
        catch { }

        if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(delToken)) return;

        ThreadPool.QueueUserWorkItem(delegate
        {
            long refunded, used, quota;
            string err;
            bool ok = DeleteCfImageRemote(url, delToken, out refunded, out used, out quota, out err);
            SafeBeginInvoke(delegate
            {
                if (toast == null) return;
                if (ok)
                {
                    if (refunded > 0 && quota > 0)
                    {
                        toast.ShowText(string.Format("已删除并销毁云端原图（释放 {0:0.0} MB，IP 已用 {1:0.0}/{2:0} MB）",
                            refunded / (1024.0 * 1024.0),
                            used / (1024.0 * 1024.0),
                            quota / (1024.0 * 1024.0)));
                    }
                    else if (refunded > 0)
                    {
                        toast.ShowText("已删除卡片并销毁云端原图：" + title);
                    }
                    else
                    {
                        toast.ShowText("已删除卡片（云端原图已不存在）");
                    }
                }
                else
                {
                    toast.ShowText("本地卡片已删，但云端原图删除失败：" + err);
                }
            });
        });
    }

    void LoadCustom()
    {
        try
        {
            if (!File.Exists(customPath)) return;
            string raw = File.ReadAllText(customPath, Encoding.UTF8);
            string[] recs = raw.Split('\u0002');
            var ts = new List<string>();
            var cs = new List<string>();
            for (int i = 0; i < recs.Length; i++)
            {
                string rec = recs[i];
                if (rec.Length == 0) continue;
                int p = rec.IndexOf('\u0001');
                if (p < 0) { ts.Add(rec); cs.Add(""); }
                else { ts.Add(rec.Substring(0, p)); cs.Add(rec.Substring(p + 1)); }
            }
            cTitles = ts.ToArray();
            cTexts = cs.ToArray();
        }
        catch (Exception ex) { Native.Log("custom load: " + ex.Message); }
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

    static bool AtomicWriteText(string path, string content)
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

    bool SaveCustom()
    {
        try
        {
            var sb = new StringBuilder();
            for (int i = 0; i < cTitles.Length; i++)
                sb.Append(CleanCtrl(cTitles[i], true)).Append('\u0001').Append(CleanCtrl(cTexts[i], false)).Append('\u0002');
            return AtomicWriteText(customPath, sb.ToString());
        }
        catch (Exception ex)
        {
            Native.Log("custom save: " + ex.Message);
            return false;
        }
    }

    internal static bool TryExtractBuiltinSampleStaticImage(string dataDir)
    {
        try
        {
            if (string.IsNullOrEmpty(dataDir)) return false;
            var asm = Assembly.GetExecutingAssembly();
            byte[] raw;
            using (var st = asm.GetManifestResourceStream(BUILTIN_SAMPLE_STATIC_RES))
            {
                if (st == null) return false;
                using (var ms = new MemoryStream())
                {
                    st.CopyTo(ms);
                    raw = ms.ToArray();
                }
            }
            if (raw == null || raw.Length == 0) return false;

            string dst = Path.GetFullPath(Path.Combine(dataDir, BUILTIN_SAMPLE_STATIC_REL));
            string dir = Path.GetDirectoryName(dst);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            if (!File.Exists(dst) || new FileInfo(dst).Length == 0)
                File.WriteAllBytes(dst, raw);
            return File.Exists(dst) && new FileInfo(dst).Length > 0;
        }
        catch (Exception ex)
        {
            Native.Log("extract builtin sample image fail: " + ex.Message);
            return false;
        }
    }

    internal static bool MergeBuiltinImageSamples(ref string[] titles, ref string[] texts, string dataDir, out bool allReady)
    {
        allReady = true;
        if (titles == null) titles = new string[0];
        if (texts == null) texts = new string[0];

        int count = titles.Length;
        var ts = new List<string>(count + 2);
        var cs = new List<string>(count + 2);
        bool hasGif = false;
        bool hasStatic = false;

        for (int i = 0; i < count; i++)
        {
            string t = titles[i] ?? "";
            string b = (i < texts.Length && texts[i] != null) ? texts[i] : "";
            ts.Add(t);
            cs.Add(b);

            string tTrim = t.Trim();
            if (string.Equals(tTrim, BUILTIN_SAMPLE_GIF_TITLE, StringComparison.OrdinalIgnoreCase))
                hasGif = true;
            if (string.Equals(tTrim, BUILTIN_SAMPLE_STATIC_TITLE, StringComparison.OrdinalIgnoreCase))
                hasStatic = true;

            int k;
            string src;
            if (ParseCustomBody(b, out k, out src))
            {
                string srcTrim = (src ?? "").Trim();
                if (k == 2 && string.Equals(srcTrim, BUILTIN_SAMPLE_GIF_URL, StringComparison.OrdinalIgnoreCase))
                    hasGif = true;
                if (k == 1 && srcTrim.EndsWith(BUILTIN_SAMPLE_STATIC_RES, StringComparison.OrdinalIgnoreCase))
                    hasStatic = true;
            }
        }

        bool added = false;
        if (!hasGif)
        {
            ts.Add(BUILTIN_SAMPLE_GIF_TITLE);
            cs.Add(BuildUrlImageBody(BUILTIN_SAMPLE_GIF_URL));
            added = true;
        }
        if (!hasStatic)
        {
            if (TryExtractBuiltinSampleStaticImage(dataDir))
            {
                ts.Add(BUILTIN_SAMPLE_STATIC_TITLE);
                cs.Add(BuildLocalImageBody(BUILTIN_SAMPLE_STATIC_REL));
                added = true;
            }
            else
            {
                allReady = false;
            }
        }

        if (added)
        {
            titles = ts.ToArray();
            texts = cs.ToArray();
        }
        return added;
    }

    void EnsureBuiltinImageSamples()
    {
        try
        {
            if (customSampleVer >= BUILTIN_IMAGE_SAMPLE_VER || string.IsNullOrEmpty(dataRootDir))
                return;

            bool allReady;
            bool added = MergeBuiltinImageSamples(ref cTitles, ref cTexts, dataRootDir, out allReady);
            if (added)
            {
                bool saved = SaveCustom();
                if (!saved)
                {
                    Native.Log("builtin image samples save failed; deferring CustomSampleVer bump");
                    return;
                }
                RebuildCustomPage();
                Native.Log("builtin image samples injected");
            }
            if (allReady)
            {
                customSampleVer = BUILTIN_IMAGE_SAMPLE_VER;
                SaveSettings();
            }
        }
        catch (Exception ex)
        {
            Native.Log("ensure builtin image samples fail: " + ex.Message);
        }
    }

    void RebuildCustomPage()
    {
        try
        {
            DisposeCustomPreviewImage();
            bool wasActive = (activeNavKey == "custom");
            Control old;
            if (navPages.TryGetValue("custom", out old) && old != null)
            {
                if (old.Parent != null) old.Parent.Controls.Remove(old);
                ForgetOrigColors(old);
                old.Dispose();
            }
            customPage = BuildCustomPage();
            string navGroup = "文本工具";
            RegisterNavPage("custom", "自定义复制", navGroup, NavIconKind.Bookmark, cTitles.Length, customPage);
            ThemeControlTree(customPage);
            if (wasActive) SwitchNavPage("custom");
            UpdateNavBadges();
        }
        catch (Exception ex) { Native.Log("rebuild custom page fail: " + ex.Message); }
    }

    void ShowCustomImageHelpDialog(IWin32Window owner)
    {
        using (var hf = new Form())
        {
            hf.Text = "图片发送原理与说明";
            hf.StartPosition = FormStartPosition.CenterParent;
            hf.FormBorderStyle = FormBorderStyle.FixedDialog;
            hf.MinimizeBox = false;
            hf.MaximizeBox = false;
            hf.ShowInTaskbar = false;
            hf.BackColor = Color.White;

            Font fSec = TrackFont("Microsoft YaHei UI", 9.8f, FontStyle.Bold);
            Font fBody = TrackFont("Microsoft YaHei UI", 9.1f, FontStyle.Regular);
            Font fBtn = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);

            const int marginX = 18;
            const int maxW = 496;
            int y = 18;

            Action<string, string> addSection = delegate(string heading, string body)
            {
                var lbHead = new Label();
                lbHead.AutoSize = true;
                lbHead.MaximumSize = new Size(maxW, 0);
                lbHead.Font = fSec;
                lbHead.ForeColor = Color.FromArgb(20, 66, 136);
                lbHead.Text = heading;
                lbHead.Location = new Point(marginX, y);
                hf.Controls.Add(lbHead);
                Size hp = lbHead.GetPreferredSize(new Size(maxW, 0));
                y += hp.Height + 6;

                var lbBody = new Label();
                lbBody.AutoSize = true;
                lbBody.MaximumSize = new Size(maxW, 0);
                lbBody.Font = fBody;
                lbBody.ForeColor = Color.FromArgb(70, 82, 100);
                lbBody.Text = body;
                lbBody.Location = new Point(marginX, y);
                hf.Controls.Add(lbBody);
                Size bp = lbBody.GetPreferredSize(new Size(maxW, 0));
                y += bp.Height + 16;
            };

            addSection(
                "为什么分\u201C本地图片\u201D和\u201C图床直链\u201D？",
                "静态图（PNG / JPG）存本地就行：点卡片会把图片写进剪贴板，去游戏聊天框按 Ctrl+V 就能发，不占云端额度、无网速依赖且永久有效。\r\n"
                + "GIF 动图直接走剪贴板只剩静态第一帧，因此需要上传生成直链，在聊天框粘贴链接由游戏渲染出动画。");

            addSection(
                "免费上传怎么分流？",
                "2 MB 以内走免登录公共图床 PICUI，不占个人额度。\r\n"
                + "2~10 MB 自动走 RX 自建图床（Cloudflare R2），单张上限 10 MB，每个 IP 免费配额 100 MB；相同文件会自动秒传，不重复扣额度。");

            addSection(
                "删除卡片后会怎样？",
                "本地图片：删除卡片时会自动清理本地文件。\r\n"
                + "RX 图床（2~10 MB）：上传时会保存本地删除凭证，右键卡片或编辑页删除时可选\u201C删除并销毁云端图片\u201D，同时退还对应 IP 配额。\r\n"
                + "PICUI（2 MB 以内）或手贴外部链接：图床不支持匿名删图，删除仅移除本地卡片。");

            int clientW = marginX * 2 + maxW;
            var btnOk = new Button();
            btnOk.Text = "知道了";
            btnOk.Font = fBtn;
            btnOk.BackColor = Color.FromArgb(232, 242, 255);
            btnOk.ForeColor = Color.FromArgb(20, 66, 136);
            btnOk.SetBounds(clientW - marginX - 96, y, 96, 32);
            btnOk.DialogResult = DialogResult.OK;
            hf.Controls.Add(btnOk);

            hf.ClientSize = new Size(clientW, y + 48);
            hf.AcceptButton = btnOk;
            hf.CancelButton = btnOk;
            ThemeDialog(hf);
            hf.ShowDialog(owner);
        }
    }

    bool ShowCustomImageDialog(string initTitle, string initBody, out string outTitle, out string outBody)
    {
        return ShowCustomImageDialog(initTitle, initBody, "", false, out outTitle, out outBody);
    }

    bool ShowCustomImageDialog(
        string initTitle,
        string initBody,
        string prefillFilePath,
        bool preferUrlMode,
        out string outTitle,
        out string outBody)
    {
        outTitle = "";
        outBody = "";
        int initKind;
        string initSrc;
        ParseCustomBody(initBody ?? "", out initKind, out initSrc);

        bool ok = false;
        string resTitle = "";
        string resBody = "";

        string initDelToken = ExtractCustomDeleteToken(initBody ?? "");
        string stagedLocalRel = (initKind == 1) ? initSrc : "";
        byte[] importedBytes = null;
        string importedFileName = "";
        bool hasFreshImport = false;
        bool currentIsGif = false;
        string uploadedUrlForCurrent = "";
        string uploadedDelToken = "";
        MemoryStream dlgPreviewMs = null;

        using (var f = new Form())
        {
            f.Text = string.IsNullOrEmpty(initTitle) ? "添加图片" : ("编辑图片 - " + initTitle);
            f.StartPosition = FormStartPosition.CenterParent;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ShowInTaskbar = false;
            f.AllowDrop = true;
            f.BackColor = Color.White;
            f.ClientSize = new Size(560, 488);

            Font fLbl = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            Font fBold = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            Font fSmall = TrackFont("Microsoft YaHei UI", 8.6f, FontStyle.Regular);

            // 第 1 行：卡片名称
            var lbName = new Label();
            lbName.Text = "名称：";
            lbName.Font = fLbl;
            lbName.SetBounds(16, 18, 78, 22);
            f.Controls.Add(lbName);

            var txtName = new TextBox();
            txtName.Font = fLbl;
            txtName.Text = initTitle ?? "";
            txtName.SetBounds(96, 15, 448, 26);
            f.Controls.Add(txtName);

            // 第 2 行：统一一步导入栏
            var lbImport = new Label();
            lbImport.Text = "来源：";
            lbImport.Font = fLbl;
            lbImport.SetBounds(16, 54, 78, 22);
            f.Controls.Add(lbImport);

            var btnPickAny = new Button();
            btnPickAny.Text = "选择图片 / GIF…";
            btnPickAny.Font = fLbl;
            btnPickAny.BackColor = Color.FromArgb(232, 242, 255);
            btnPickAny.ForeColor = Color.FromArgb(20, 66, 136);
            btnPickAny.SetBounds(96, 49, 164, 30);
            f.Controls.Add(btnPickAny);

            var btnPasteAny = new Button();
            btnPasteAny.Text = "从剪贴板导入";
            btnPasteAny.Font = fLbl;
            btnPasteAny.SetBounds(268, 49, 136, 30);
            f.Controls.Add(btnPasteAny);

            var lbDropHint = new Label();
            lbDropHint.Text = "支持拖入图片";
            lbDropHint.Font = fSmall;
            lbDropHint.ForeColor = Color.FromArgb(110, 122, 138);
            lbDropHint.SetBounds(412, 55, 94, 22);
            f.Controls.Add(lbDropHint);

            var btnImgHelp = new Button();
            btnImgHelp.Text = "?";
            btnImgHelp.Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Bold);
            btnImgHelp.SetBounds(514, 49, 30, 30);
            btnImgHelp.Click += delegate { ShowCustomImageHelpDialog(f); };
            f.Controls.Add(btnImgHelp);

            var dlgTip = new ToolTip();
            dlgTip.InitialDelay = 300;
            dlgTip.SetToolTip(btnPasteAny, "快捷键：窗口内直接按 Ctrl+V 导入图片或直链");
            dlgTip.SetToolTip(btnImgHelp, "工作原理与使用说明");
            f.Disposed += delegate { dlgTip.Dispose(); };

            // 第 3 行：智能存储推荐横幅
            var banner = new ImageGuideBanner(fSmall);
            banner.SetBounds(16, 88, 528, 48);
            f.Controls.Add(banner);

            // 第 4 行：存储方式分段切换
            var segMode = new RxSegmentedControl();
            segMode.Items = new string[]
            {
                "本地图片（静图推荐）",
                "图床直链（GIF 动图推荐）"
            };
            segMode.SetBounds(16, 144, 528, 34);
            int startSeg = (initKind == 2 || preferUrlMode) ? 1 : 0;
            segMode.SetSelectedSilent(startSeg);
            f.Controls.Add(segMode);

            // 第 5 行 A：本地直发面板
            var pLocal = new Panel();
            pLocal.SetBounds(16, 186, 528, 86);
            f.Controls.Add(pLocal);

            var lbPath = new Label();
            lbPath.Text = "当前文件：";
            lbPath.Font = fLbl;
            lbPath.SetBounds(0, 7, 78, 22);
            pLocal.Controls.Add(lbPath);

            var txtPath = new TextBox();
            txtPath.Font = fLbl;
            txtPath.ReadOnly = true;
            txtPath.Text = (initKind == 1 && !string.IsNullOrEmpty(initSrc)) ? initSrc : "尚未选择图片";
            txtPath.SetBounds(80, 4, 448, 26);
            pLocal.Controls.Add(txtPath);

            var lbLocalGuide = new Label();
            lbLocalGuide.Text = "图片保存在本地目录，点卡片后在游戏聊天框按 Ctrl+V 发送。\r\n"
                              + "适合截图和静态表情，GIF 动图请切到右侧“图床直链”。";
            lbLocalGuide.Font = fSmall;
            lbLocalGuide.ForeColor = Color.FromArgb(95, 108, 126);
            lbLocalGuide.SetBounds(80, 35, 448, 48);
            pLocal.Controls.Add(lbLocalGuide);

            // 第 5 行 B：图床直链面板
            var pUrl = new Panel();
            pUrl.SetBounds(16, 186, 528, 86);
            f.Controls.Add(pUrl);

            var lbUrl = new Label();
            lbUrl.Text = "图片直链：";
            lbUrl.Font = fLbl;
            lbUrl.SetBounds(0, 7, 78, 22);
            pUrl.Controls.Add(lbUrl);

            var txtUrl = new TextBox();
            txtUrl.Font = fLbl;
            txtUrl.Text = (initKind == 2) ? initSrc : "";
            txtUrl.SetBounds(80, 4, 240, 26);
            pUrl.Controls.Add(txtUrl);

            var btnUploadNow = new Button();
            btnUploadNow.Text = "上传生成直链";
            btnUploadNow.Font = fLbl;
            btnUploadNow.BackColor = Color.FromArgb(232, 242, 255);
            btnUploadNow.ForeColor = Color.FromArgb(20, 66, 136);
            btnUploadNow.SetBounds(326, 3, 122, 28);
            pUrl.Controls.Add(btnUploadNow);

            var btnTestUrl = new Button();
            btnTestUrl.Text = "预览";
            btnTestUrl.Font = fLbl;
            btnTestUrl.SetBounds(454, 3, 74, 28);
            pUrl.Controls.Add(btnTestUrl);

            var lbUrlGuide = new Label();
            lbUrlGuide.Text = "自动免费上传：2 MB 以内走 PICUI，2~10 MB 走 RX 图床（单 IP 限 100 MB）。\r\n"
                            + "也可直接粘贴已有链接；已选图时直接点“保存”会自动上传。";
            lbUrlGuide.Font = fSmall;
            lbUrlGuide.ForeColor = Color.FromArgb(95, 108, 126);
            lbUrlGuide.SetBounds(80, 38, 448, 44);
            pUrl.Controls.Add(lbUrlGuide);

            // 第 6 行：实时动态预览区
            var grpPrev = new GroupBox();
            grpPrev.Text = "预览";
            grpPrev.Font = fLbl;
            grpPrev.SetBounds(16, 278, 528, 156);
            f.Controls.Add(grpPrev);

            var picBox = new PictureBox();
            picBox.SizeMode = PictureBoxSizeMode.Zoom;
            picBox.BorderStyle = BorderStyle.FixedSingle;
            picBox.BackColor = Color.FromArgb(248, 250, 253);
            picBox.SetBounds(12, 22, 216, 122);
            grpPrev.Controls.Add(picBox);

            var lbPrevInfo = new Label();
            lbPrevInfo.Text = "暂无预览";
            lbPrevInfo.Font = fSmall;
            lbPrevInfo.ForeColor = Color.FromArgb(95, 108, 126);
            lbPrevInfo.SetBounds(240, 24, 276, 120);
            grpPrev.Controls.Add(lbPrevInfo);

            // 第 7 行：底部保存确认栏
            var lbSaveHint = new Label();
            lbSaveHint.Text = "";
            lbSaveHint.Font = fSmall;
            lbSaveHint.ForeColor = Color.FromArgb(95, 108, 126);
            lbSaveHint.SetBounds(16, 448, 312, 22);
            f.Controls.Add(lbSaveHint);

            var btnSave = new Button();
            btnSave.Text = "保存";
            btnSave.Font = fBold;
            btnSave.BackColor = Color.FromArgb(232, 242, 255);
            btnSave.ForeColor = Color.FromArgb(20, 66, 136);
            btnSave.SetBounds(334, 442, 106, 32);

            var btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Font = fLbl;
            btnCancel.SetBounds(448, 442, 96, 32);
            btnCancel.DialogResult = DialogResult.Cancel;

            bool isBusyUploading = false;

            Action clearDlgPrev = delegate
            {
                var old = picBox.Image;
                picBox.Image = null;
                if (old != null) old.Dispose();
                if (dlgPreviewMs != null) { dlgPreviewMs.Dispose(); dlgPreviewMs = null; }
            };

            Func<int, string> formatByteSize = delegate(int len)
            {
                if (len >= 1024 * 1024)
                    return string.Format("{0:0.00} MB", len / (1024.0 * 1024.0));
                return Math.Max(1, len / 1024) + " KB";
            };

            Action<byte[], string> loadBytesPreview = delegate(byte[] raw, string info)
            {
                clearDlgPrev();
                try
                {
                    if (raw == null || raw.Length == 0) { lbPrevInfo.Text = "暂无预览"; return; }
                    var ms = new MemoryStream(raw);
                    var im = Image.FromStream(ms);
                    dlgPreviewMs = ms;
                    picBox.Image = im;
                    lbPrevInfo.Text = info
                        + "\r\n尺寸：" + im.Width + " × " + im.Height
                        + "\r\n大小：" + formatByteSize(raw.Length);
                }
                catch (Exception ex)
                {
                    clearDlgPrev();
                    lbPrevInfo.Text = "图片解析失败：" + ex.Message;
                }
            };

            Action refreshSmartUi = delegate
            {
                bool isUrlTab = (segMode.SelectedIndex == 1);
                pLocal.Visible = !isUrlTab;
                pUrl.Visible = isUrlTab;

                string uTrim = (txtUrl.Text ?? "").Trim();
                bool hasValidUrl = uTrim.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                                || uTrim.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
                bool hasLocalBytes = (importedBytes != null && importedBytes.Length > 0);
                bool hasLocalSource = hasLocalBytes || !string.IsNullOrEmpty(stagedLocalRel);
                bool hasAny = hasLocalSource || hasValidUrl;
                bool effectiveGif = hasLocalBytes
                    ? currentIsGif
                    : (!string.IsNullOrEmpty(stagedLocalRel) ? IsGifSource(stagedLocalRel) : (hasValidUrl && IsGifSource(uTrim)));

                if (!hasAny)
                {
                    banner.SetState(0, "选择、Ctrl+V 粘贴或拖入图片即可。静图默认存本地，GIF 动图走图床直链。");
                }
                else if (effectiveGif)
                {
                    if (isUrlTab)
                        banner.SetState(2, "GIF 动图需走图床直链，粘贴到游戏聊天框才能保留动画。");
                    else
                        banner.SetState(3, "注意：GIF 存本地只能发静态第一帧，保留动画请切到“图床直链”。");
                }
                else
                {
                    if (!isUrlTab)
                        banner.SetState(1, "静态图片，直接存本地即可，免上传且不会失效。");
                    else
                        banner.SetState(3, "这是静态图，存本地就能直接 Ctrl+V 发送，没必要传图床。");
                }

                if (!isBusyUploading)
                {
                    bool alreadyUploadedSame = hasLocalBytes
                        && !string.IsNullOrEmpty(uploadedUrlForCurrent)
                        && string.Equals(uTrim, uploadedUrlForCurrent, StringComparison.Ordinal);
                    if (alreadyUploadedSame)
                    {
                        btnUploadNow.Text = "已生成直链";
                        btnUploadNow.Enabled = false;
                    }
                    else if (hasLocalBytes)
                    {
                        btnUploadNow.Text = "上传生成直链";
                        btnUploadNow.Enabled = true;
                    }
                    else
                    {
                        btnUploadNow.Text = "选图并上传…";
                        btnUploadNow.Enabled = true;
                    }
                }

                if (!isUrlTab)
                {
                    if (hasLocalSource)
                        lbSaveHint.Text = effectiveGif ? "仅保存静态首帧" : "存入本地目录";
                    else if (hasValidUrl)
                        lbSaveHint.Text = "下载并存入本地目录";
                    else
                        lbSaveHint.Text = "请先选择图片";
                }
                else
                {
                    bool needUpload = hasLocalBytes && (!hasValidUrl || (hasFreshImport && string.IsNullOrEmpty(uploadedUrlForCurrent)));
                    if (needUpload)
                    {
                        lbSaveHint.Text = (importedBytes.Length > PICUI_GUEST_MAX_BYTES)
                            ? "保存时自动上传至 RX 图床"
                            : "保存时自动上传至 PICUI";
                    }
                    else if (hasValidUrl)
                    {
                        lbSaveHint.Text = "保存直链卡片";
                    }
                    else
                    {
                        lbSaveHint.Text = "请先选择图片或粘贴直链";
                    }
                }
            };

            segMode.SelectedIndexChanged += delegate { refreshSmartUi(); };
            txtUrl.TextChanged += delegate { refreshSmartUi(); };

            Action<bool> setUploadUi = delegate(bool uploading)
            {
                isBusyUploading = uploading;
                bool en = !uploading;
                btnPickAny.Enabled = en;
                btnPasteAny.Enabled = en;
                btnUploadNow.Enabled = en;
                btnTestUrl.Enabled = en;
                btnSave.Enabled = en;
                segMode.Enabled = en;
                if (uploading)
                {
                    btnUploadNow.Text = "上传中…";
                    btnSave.Text = "上传中…";
                }
                else
                {
                    btnSave.Text = "保存";
                    refreshSmartUi();
                }
            };

            Func<byte[], string, string, string, bool> tryAcceptImportedBytes = delegate(byte[] raw, string fileName, string sourceDisplay, string autoTitle)
            {
                if (raw == null || raw.Length == 0)
                {
                    MessageBox.Show(f, "图片文件为空。", "导入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                try
                {
                    using (var vms = new MemoryStream(raw))
                    using (var test = Image.FromStream(vms))
                    {
                        if (test.Width <= 0 || test.Height <= 0)
                            throw new Exception("无效的图片尺寸");
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(f, "无法识别图片格式（支持 PNG / JPG / BMP / GIF）：\r\n" + ex.Message, "导入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }

                importedBytes = raw;
                importedFileName = fileName ?? "image.png";
                hasFreshImport = true;
                stagedLocalRel = "";
                uploadedUrlForCurrent = "";
                uploadedDelToken = "";
                currentIsGif = IsGifBytes(raw) || IsGifSource(importedFileName);

                txtPath.Text = sourceDisplay;
                txtUrl.Text = "";
                if (txtName.Text.Trim().Length == 0 && !string.IsNullOrEmpty(autoTitle))
                    txtName.Text = autoTitle;

                int recKind = preferUrlMode ? 2 : RecommendImageStorageKind(currentIsGif);
                preferUrlMode = false;
                segMode.SetSelectedSilent(recKind == 2 ? 1 : 0);

                string routeHint = currentIsGif
                    ? ((raw.Length > PICUI_GUEST_MAX_BYTES)
                        ? "GIF 动图（保存将走 RX 图床）"
                        : "GIF 动图（保存将走 PICUI）")
                    : "静态图片";
                loadBytesPreview(raw, routeHint);
                refreshSmartUi();
                return true;
            };

            Action<string> pullUrlPreviewAsync = delegate(string u)
            {
                btnTestUrl.Enabled = false;
                btnTestUrl.Text = "加载中…";
                lbPrevInfo.Text = "正在加载预览…";
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        byte[] raw = DownloadRemoteImageBytes(u);
                        if (raw == null || raw.Length == 0) throw new Exception("未获取到有效图片数据");
                        try
                        {
                            Directory.CreateDirectory(GetCustomImageCacheDir());
                            File.WriteAllBytes(GetRemoteCachePath(u), raw);
                        }
                        catch { }
                        if (!f.IsDisposed && f.IsHandleCreated)
                        {
                            f.BeginInvoke(new MethodInvoker(delegate
                            {
                                if (f.IsDisposed) return;
                                btnTestUrl.Enabled = true;
                                btnTestUrl.Text = "预览";
                                bool gif = IsGifBytes(raw) || IsGifSource(u);
                                if (!hasFreshImport)
                                {
                                    importedBytes = raw;
                                    importedFileName = gif ? "remote.gif" : "remote.png";
                                    currentIsGif = gif;
                                    uploadedUrlForCurrent = u;
                                }
                                loadBytesPreview(raw, gif ? "直链 GIF 动图（已缓存）" : "直链静态图（已缓存）");
                                refreshSmartUi();
                            }));
                        }
                    }
                    catch (Exception ex)
                    {
                        if (!f.IsDisposed && f.IsHandleCreated)
                        {
                            f.BeginInvoke(new MethodInvoker(delegate
                            {
                                if (f.IsDisposed) return;
                                btnTestUrl.Enabled = true;
                                btnTestUrl.Text = "预览";
                                lbPrevInfo.Text = "预览失败：" + ex.Message;
                            }));
                        }
                    }
                });
            };

            Action<bool> startUploadCurrentAsync = delegate(bool autoCloseOnSuccess)
            {
                if (importedBytes == null || importedBytes.Length == 0) return;
                byte[] raw = importedBytes;
                string fn = string.IsNullOrEmpty(importedFileName) ? (currentIsGif ? "upload.gif" : "upload.png") : importedFileName;
                bool useCf = raw.Length > PICUI_GUEST_MAX_BYTES;
                loadBytesPreview(raw, useCf ? "正在上传至 RX 图床…" : "正在上传至 PICUI…");
                setUploadUi(true);

                ThreadPool.QueueUserWorkItem(delegate
                {
                    string hostLabel, quotaNote, newDelToken, err;
                    string uploadedUrl = UploadImageBytesAuto(raw, fn, out hostLabel, out quotaNote, out newDelToken, out err);
                    if (!string.IsNullOrEmpty(uploadedUrl))
                    {
                        try
                        {
                            Directory.CreateDirectory(GetCustomImageCacheDir());
                            File.WriteAllBytes(GetRemoteCachePath(uploadedUrl), raw);
                        }
                        catch { }
                    }
                    if (!f.IsDisposed && f.IsHandleCreated)
                    {
                        f.BeginInvoke(new MethodInvoker(delegate
                        {
                            if (f.IsDisposed) return;
                            if (!string.IsNullOrEmpty(uploadedUrl))
                            {
                                uploadedUrlForCurrent = uploadedUrl;
                                uploadedDelToken = newDelToken ?? "";
                                segMode.SetSelectedSilent(1);
                                txtUrl.Text = uploadedUrl;
                                setUploadUi(false);
                                loadBytesPreview(raw, "已上传至 " + hostLabel + quotaNote);
                                if (autoCloseOnSuccess)
                                {
                                    string nm = (txtName.Text ?? "").Trim();
                                    if (nm.Length == 0) nm = currentIsGif ? "GIF动图" : "图片";
                                    resTitle = nm;
                                    resBody = BuildUrlImageBody(uploadedUrl, uploadedDelToken);
                                    ok = true;
                                    f.DialogResult = DialogResult.OK;
                                    f.Close();
                                }
                            }
                            else
                            {
                                setUploadUi(false);
                                lbPrevInfo.Text = "上传失败：" + err;
                                MessageBox.Show(f, "上传图床失败：" + err, "上传失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }
                        }));
                    }
                });
            };

            Func<bool> tryFinishLocalSave = delegate
            {
                string nm = (txtName.Text ?? "").Trim();
                if (nm.Length == 0)
                {
                    MessageBox.Show(f, "请输入卡片名称。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    txtName.Focus();
                    return false;
                }
                string rel = stagedLocalRel;
                try
                {
                    if (hasFreshImport && importedBytes != null && importedBytes.Length > 0)
                    {
                        rel = SaveImageBytesToStore(importedBytes, importedFileName);
                    }
                    else if (string.IsNullOrEmpty(rel))
                    {
                        if (importedBytes != null && importedBytes.Length > 0)
                        {
                            rel = SaveImageBytesToStore(importedBytes, importedFileName);
                        }
                        else
                        {
                            string u = (txtUrl.Text ?? "").Trim();
                            if (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                            {
                                byte[] dl = DownloadRemoteImageBytes(u);
                                if (dl != null && dl.Length > 0)
                                    rel = SaveImageBytesToStore(dl, IsGifBytes(dl) || IsGifSource(u) ? "remote.gif" : "remote.png");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(f, "保存图片到本地目录失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }
                if (string.IsNullOrEmpty(rel))
                {
                    MessageBox.Show(f, "请先在上方导入一张图片（选择文件、剪贴板导入或拖入窗口）。", "尚未选择图片", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                resTitle = nm;
                resBody = BuildLocalImageBody(rel);
                ok = true;
                f.DialogResult = DialogResult.OK;
                f.Close();
                return true;
            };

            Action openPickDialog = delegate
            {
                using (var ofd = new OpenFileDialog())
                {
                    ofd.Title = "选择图片或 GIF 动图（自动匹配最佳存储方式）";
                    ofd.Filter = "图片与 GIF (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*";
                    if (ofd.ShowDialog(f) == DialogResult.OK && !string.IsNullOrEmpty(ofd.FileName))
                    {
                        try
                        {
                            byte[] raw = File.ReadAllBytes(ofd.FileName);
                            tryAcceptImportedBytes(raw, Path.GetFileName(ofd.FileName), ofd.FileName, Path.GetFileNameWithoutExtension(ofd.FileName));
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(f, "读取文件失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }
                }
            };

            btnPickAny.Click += delegate { openPickDialog(); };

            Func<bool, bool> doImportFromClipboard = delegate(bool silentIfNotImage)
            {
                try
                {
                    if (Clipboard.ContainsFileDropList())
                    {
                        var files = Clipboard.GetFileDropList();
                        if (files != null && files.Count > 0)
                        {
                            for (int fi = 0; fi < files.Count; fi++)
                            {
                                string fp = files[fi];
                                string ext = (Path.GetExtension(fp) ?? "").ToLowerInvariant();
                                if (File.Exists(fp) && (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif"))
                                {
                                    byte[] raw = File.ReadAllBytes(fp);
                                    tryAcceptImportedBytes(raw, Path.GetFileName(fp), fp, Path.GetFileNameWithoutExtension(fp));
                                    return true;
                                }
                            }
                        }
                    }
                    if (Clipboard.ContainsImage())
                    {
                        Image cim = Clipboard.GetImage();
                        if (cim != null)
                        {
                            byte[] pngBytes;
                            using (var bmp = new Bitmap(cim))
                            using (var ms = new MemoryStream())
                            {
                                cim.Dispose();
                                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                                pngBytes = ms.ToArray();
                            }
                            tryAcceptImportedBytes(pngBytes, "clipboard.png", "（剪贴板图片，将存为本地 PNG）", "截图 " + DateTime.Now.ToString("HH-mm-ss"));
                            return true;
                        }
                    }
                    if (Clipboard.ContainsText())
                    {
                        string ct = (Clipboard.GetText() ?? "").Trim();
                        if (ct.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || ct.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        {
                            hasFreshImport = false;
                            stagedLocalRel = "";
                            uploadedUrlForCurrent = ct;
                            segMode.SetSelectedSilent(1);
                            txtUrl.Text = ct;
                            if (txtName.Text.Trim().Length == 0)
                                txtName.Text = IsGifSource(ct) ? ("动图 " + DateTime.Now.ToString("HH-mm-ss")) : ("网络图 " + DateTime.Now.ToString("HH-mm-ss"));
                            refreshSmartUi();
                            pullUrlPreviewAsync(ct);
                            return true;
                        }
                    }
                    if (!silentIfNotImage)
                        MessageBox.Show(f, "剪贴板中未检测到图片、图片文件或 https:// 图片直链。", "剪贴板为空", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return false;
                }
                catch (Exception ex)
                {
                    if (!silentIfNotImage)
                        MessageBox.Show(f, "读取剪贴板失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            };

            btnPasteAny.Click += delegate
            {
                if (!isBusyUploading) doImportFromClipboard(false);
            };

            f.KeyPreview = true;
            f.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.V)
                {
                    if (isBusyUploading)
                    {
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                        return;
                    }
                    bool inTextBox = (f.ActiveControl is TextBoxBase);
                    bool imported = doImportFromClipboard(inTextBox);
                    if (imported || !inTextBox)
                    {
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                    }
                }
            };

            f.DragEnter += delegate(object s, DragEventArgs e)
            {
                if (isBusyUploading) { e.Effect = DragDropEffects.None; return; }
                if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                    e.Effect = DragDropEffects.Copy;
                else
                    e.Effect = DragDropEffects.None;
            };
            f.DragDrop += delegate(object s, DragEventArgs e)
            {
                if (isBusyUploading || e.Data == null) return;
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null || files.Length == 0) return;
                for (int fi = 0; fi < files.Length; fi++)
                {
                    string fp = files[fi];
                    string ext = (Path.GetExtension(fp) ?? "").ToLowerInvariant();
                    if (File.Exists(fp) && (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif"))
                    {
                        try
                        {
                            byte[] raw = File.ReadAllBytes(fp);
                            tryAcceptImportedBytes(raw, Path.GetFileName(fp), fp, Path.GetFileNameWithoutExtension(fp));
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(f, "读取拖入文件失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        return;
                    }
                }
                MessageBox.Show(f, "请拖入 PNG / JPG / BMP / GIF 格式的图片文件。", "不支持的文件", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            btnUploadNow.Click += delegate
            {
                if (isBusyUploading) return;
                if (importedBytes == null || importedBytes.Length == 0)
                {
                    using (var ofd = new OpenFileDialog())
                    {
                        ofd.Title = "选择要上传到图床的图片或 GIF";
                        ofd.Filter = "图片与 GIF (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*";
                        if (ofd.ShowDialog(f) != DialogResult.OK || string.IsNullOrEmpty(ofd.FileName))
                            return;
                        try
                        {
                            byte[] raw = File.ReadAllBytes(ofd.FileName);
                            if (!tryAcceptImportedBytes(raw, Path.GetFileName(ofd.FileName), ofd.FileName, Path.GetFileNameWithoutExtension(ofd.FileName)))
                                return;
                            segMode.SetSelectedSilent(1);
                            refreshSmartUi();
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(f, "读取文件失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                    }
                }

                // 引导：普通静态图片提示改存本地，省图床配额且不失效
                if (!currentIsGif)
                {
                    DialogResult dr = MessageBox.Show(
                        f,
                        "这是静态图，存本地就能在游戏里直接 Ctrl+V 发送，免上传也不会失效。\r\n\r\n"
                        + "改存本地吗？（“是”存本地，“否”继续传图床）",
                        "存储建议",
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Information,
                        MessageBoxDefaultButton.Button1);
                    if (dr == DialogResult.Cancel) return;
                    if (dr == DialogResult.Yes)
                    {
                        segMode.SelectedIndex = 0;
                        return;
                    }
                }

                startUploadCurrentAsync(false);
            };

            btnTestUrl.Click += delegate
            {
                string u = (txtUrl.Text ?? "").Trim();
                if (!u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(f, "请输入以 http:// 或 https:// 开头的完整图片直链。", "地址无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                pullUrlPreviewAsync(u);
            };

            // 初始加载（拖入预填 / 编辑本地图 / 编辑直链图）
            if (!string.IsNullOrEmpty(prefillFilePath) && File.Exists(prefillFilePath))
            {
                try
                {
                    byte[] raw = File.ReadAllBytes(prefillFilePath);
                    tryAcceptImportedBytes(raw, Path.GetFileName(prefillFilePath), prefillFilePath, Path.GetFileNameWithoutExtension(prefillFilePath));
                }
                catch { }
            }
            else if (initKind == 1 && !string.IsNullOrEmpty(initSrc))
            {
                string fp = ResolveLocalImagePath(initSrc);
                if (File.Exists(fp))
                {
                    try
                    {
                        byte[] raw = File.ReadAllBytes(fp);
                        importedBytes = raw;
                        importedFileName = Path.GetFileName(fp);
                        currentIsGif = IsGifBytes(raw) || IsGifSource(fp);
                        loadBytesPreview(raw, currentIsGif
                            ? "本地 GIF（仅发静态首帧）"
                            : "本地静态图片");
                    }
                    catch { }
                }
            }
            else if (initKind == 2 && !string.IsNullOrEmpty(initSrc))
            {
                uploadedUrlForCurrent = initSrc;
                currentIsGif = IsGifSource(initSrc);
                string cp = GetRemoteCachePath(initSrc);
                if (File.Exists(cp))
                {
                    try
                    {
                        byte[] raw = File.ReadAllBytes(cp);
                        importedBytes = raw;
                        importedFileName = (IsGifBytes(raw) || currentIsGif) ? "cached.gif" : "cached.png";
                        currentIsGif = IsGifBytes(raw) || currentIsGif;
                        loadBytesPreview(raw, currentIsGif ? "直链 GIF 动图（已缓存）" : "直链静态图（已缓存）");
                    }
                    catch { }
                }
                else
                {
                    f.Shown += delegate { pullUrlPreviewAsync(initSrc); };
                }
            }

            btnSave.Click += delegate
            {
                if (isBusyUploading) return;
                string nm = (txtName.Text ?? "").Trim();
                if (nm.Length == 0)
                {
                    MessageBox.Show(f, "请输入卡片名称。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    txtName.Focus();
                    return;
                }

                if (segMode.SelectedIndex == 0)
                {
                    // 本地模式：如果导入的是 GIF 动图，确认是否转为图床直链保留动画
                    bool isGif = (importedBytes != null && importedBytes.Length > 0)
                        ? currentIsGif
                        : (!string.IsNullOrEmpty(stagedLocalRel) && IsGifSource(stagedLocalRel));
                    if (isGif && importedBytes != null && importedBytes.Length > 0)
                    {
                        DialogResult dr = MessageBox.Show(
                            f,
                            "这是 GIF 动图，存本地在游戏里只会发出静态第一帧。\r\n\r\n"
                            + "自动传图床保留动画吗？（“是”传图床，“否”仅存本地首帧）",
                            "保留动图建议",
                            MessageBoxButtons.YesNoCancel,
                            MessageBoxIcon.Question,
                            MessageBoxDefaultButton.Button1);
                        if (dr == DialogResult.Cancel) return;
                        if (dr == DialogResult.Yes)
                        {
                            segMode.SetSelectedSilent(1);
                            refreshSmartUi();
                            startUploadCurrentAsync(true);
                            return;
                        }
                    }
                    tryFinishLocalSave();
                }
                else
                {
                    string u = (txtUrl.Text ?? "").Trim();
                    bool validUrl = u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                                 || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
                    bool needAutoUpload = (importedBytes != null && importedBytes.Length > 0)
                        && (!validUrl || (hasFreshImport && string.IsNullOrEmpty(uploadedUrlForCurrent)));

                    if (needAutoUpload)
                    {
                        if (!currentIsGif)
                        {
                            DialogResult dr = MessageBox.Show(
                                f,
                                "这是静态图，存本地就能在游戏里直接 Ctrl+V 发送，免上传也不会失效。\r\n\r\n"
                                + "改存本地吗？（“是”存本地，“否”继续传图床）",
                                "存储建议",
                                MessageBoxButtons.YesNoCancel,
                                MessageBoxIcon.Information,
                                MessageBoxDefaultButton.Button1);
                            if (dr == DialogResult.Cancel) return;
                            if (dr == DialogResult.Yes)
                            {
                                segMode.SetSelectedSilent(0);
                                refreshSmartUi();
                                tryFinishLocalSave();
                                return;
                            }
                        }
                        startUploadCurrentAsync(true);
                        return;
                    }

                    if (!validUrl)
                    {
                        MessageBox.Show(f, "请先选择图片或输入以 http:// / https:// 开头的直链。", "未设置图片", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        txtUrl.Focus();
                        return;
                    }
                    string tokToSave = "";
                    if (string.Equals(u, uploadedUrlForCurrent, StringComparison.Ordinal) && !string.IsNullOrEmpty(uploadedDelToken))
                        tokToSave = uploadedDelToken;
                    else if (initKind == 2 && string.Equals(u, initSrc, StringComparison.Ordinal) && !string.IsNullOrEmpty(initDelToken))
                        tokToSave = initDelToken;
                    resTitle = nm;
                    resBody = BuildUrlImageBody(u, tokToSave);
                    ok = true;
                    f.DialogResult = DialogResult.OK;
                    f.Close();
                }
            };
            f.Controls.Add(btnSave);
            f.Controls.Add(btnCancel);

            f.AcceptButton = btnSave;
            f.CancelButton = btnCancel;
            refreshSmartUi();
            ThemeDialog(f);
            f.ShowDialog(this);

            clearDlgPrev();
        }

        if (ok)
        {
            outTitle = resTitle;
            outBody = resBody;
        }
        return ok;
    }

    Panel BuildCustomPage()
    {
        Font ui = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
        Font mono = TrackFont("Consolas", 10f, FontStyle.Regular);
        Font btnBold = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Bold);
        Font cardFont = TrackFont("Microsoft YaHei UI", 10.5f, FontStyle.Bold);

        var page = new Panel();
        page.Text = "自定义";
        page.Padding = new Padding(0);
        page.BackColor = Color.White;
        page.Disposed += delegate { DisposeCustomPreviewImage(); };

        var pCards = new Panel();
        pCards.SetBounds(0, 0, page.ClientSize.Width, page.ClientSize.Height);
        pCards.Dock = DockStyle.Fill;
        pCards.AllowDrop = true;
        page.Controls.Add(pCards);

        var pEdit = new Panel();
        pEdit.SetBounds(0, 0, page.ClientSize.Width, page.ClientSize.Height);
        pEdit.Dock = DockStyle.Fill;
        pEdit.Visible = false;
        page.Controls.Add(pEdit);

        var bEdit = new Button();
        bEdit.Text = "⚙ 编辑条目";
        bEdit.Font = btnBold;
        bEdit.SetBounds(10, 6, 122, 34);
        pCards.Controls.Add(bEdit);

        var bAddImg = new Button();
        bAddImg.Text = "🖼 添加图片";
        bAddImg.Font = btnBold;
        bAddImg.BackColor = Color.FromArgb(232, 242, 255);
        bAddImg.ForeColor = Color.FromArgb(20, 66, 136);
        bAddImg.SetBounds(140, 6, 126, 34);
        pCards.Controls.Add(bAddImg);

        var tip = new Label();
        tip.Text = "左键复制，右键管理，可拖入图片";
        tip.ForeColor = Color.DimGray;
        tip.AutoEllipsis = true;
        tip.UseMnemonic = false;
        tip.SetBounds(274, 12, 220, 22);
        pCards.Controls.Add(tip);

        var segCardKind = new RxSegmentedControl();
        segCardKind.Items = new string[] { "全部", "文案", "图片" };
        segCardKind.SetBounds(500, 8, 132, 30);
        pCards.Controls.Add(segCardKind);

        var lblCardFilter = new Label();
        lblCardFilter.Text = "筛选：";
        lblCardFilter.ForeColor = Color.Gray;
        lblCardFilter.SetBounds(640, 12, 44, 22);
        pCards.Controls.Add(lblCardFilter);

        var txtCardFilter = new TextBox();
        txtCardFilter.Font = ui;
        txtCardFilter.SetBounds(686, 8, 144, 26);
        pCards.Controls.Add(txtCardFilter);

        var preview = new TextBox();
        preview.Font = mono;
        preview.Multiline = true;
        preview.ReadOnly = true;
        preview.ScrollBars = ScrollBars.Vertical;
        preview.BorderStyle = BorderStyle.FixedSingle;
        preview.BackColor = Color.FromArgb(250, 252, 255);
        preview.SetBounds(10, 46, Math.Max(200, pCards.ClientSize.Width - 20), 84);
        pCards.Controls.Add(preview);

        customPreviewPic = new PictureBox();
        customPreviewPic.SizeMode = PictureBoxSizeMode.Zoom;
        customPreviewPic.BorderStyle = BorderStyle.FixedSingle;
        customPreviewPic.BackColor = Color.FromArgb(248, 250, 253);
        customPreviewPic.Visible = false;
        customPreviewPic.SetBounds(Math.Max(10, pCards.ClientSize.Width - 126), 46, 116, 84);
        pCards.Controls.Add(customPreviewPic);

        Action layoutCardsTop = delegate
        {
            int w = pCards.ClientSize.Width;
            if (w < 200) return;
            int right = w - 10;
            txtCardFilter.Left = Math.Max(480, right - txtCardFilter.Width);
            lblCardFilter.Left = txtCardFilter.Left - 44;

            bool showSeg = (w >= 740);
            segCardKind.Visible = showSeg;
            if (showSeg)
            {
                segCardKind.SetBounds(lblCardFilter.Left - 140, 8, 132, 30);
                tip.Width = Math.Max(60, segCardKind.Left - tip.Left - 8);
            }
            else
            {
                tip.Width = Math.Max(80, lblCardFilter.Left - tip.Left - 8);
            }

            if (customPreviewPic != null && customPreviewPic.Visible)
            {
                customPreviewPic.SetBounds(w - 10 - 116, 46, 116, 84);
                preview.SetBounds(10, 46, Math.Max(120, customPreviewPic.Left - 18), 84);
            }
            else
            {
                preview.SetBounds(10, 46, Math.Max(120, w - 20), 84);
            }
        };
        pCards.Resize += delegate { layoutCardsTop(); };

        Action<string> showPreviewForBody = delegate(string rawBody)
        {
            int k;
            string src;
            if (!ParseCustomBody(rawBody, out k, out src))
            {
                DisposeCustomPreviewImage();
                if (customPreviewPic != null) customPreviewPic.Visible = false;
                preview.Text = rawBody;
                preview.Select(0, 0);
                layoutCardsTop();
                return;
            }

            byte[] imgBytes = null;
            if (k == 1)
            {
                string fp = ResolveLocalImagePath(src);
                if (File.Exists(fp))
                {
                    try { imgBytes = File.ReadAllBytes(fp); } catch { }
                }
                preview.Text = IsGifSource(fp)
                    ? ("[本地GIF] " + fp + "\r\n仅复制了静态首帧，想发动态图请右键转为图床直链")
                    : ("[本地图] " + fp + "\r\n已复制图片，游戏聊天框按 Ctrl+V 发送");
            }
            else
            {
                string cp = GetRemoteCachePath(src);
                if (File.Exists(cp))
                {
                    try { imgBytes = File.ReadAllBytes(cp); } catch { }
                }
                preview.Text = "[直链] " + src + "\r\n已复制链接，游戏聊天框按 Ctrl+V 回车发送";
            }
            preview.Select(0, 0);

            DisposeCustomPreviewImage();
            if (imgBytes != null && customPreviewPic != null)
            {
                try
                {
                    var ms = new MemoryStream(imgBytes);
                    var im = Image.FromStream(ms);
                    customPreviewStream = ms;
                    customPreviewPic.Image = im;
                    customPreviewPic.Visible = true;
                }
                catch
                {
                    DisposeCustomPreviewImage();
                    if (customPreviewPic != null) customPreviewPic.Visible = false;
                }
            }
            else if (customPreviewPic != null)
            {
                customPreviewPic.Visible = false;
            }
            layoutCardsTop();
        };

        var flow = new FlowLayoutPanel();
        flow.SetBounds(10, 138, pCards.ClientSize.Width - 20, pCards.ClientSize.Height - 146);
        flow.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        flow.AutoScroll = true;
        flow.FlowDirection = FlowDirection.LeftToRight;
        flow.WrapContents = true;
        flow.Padding = new Padding(0, 4, 0, 0);
        flow.AllowDrop = true;
        pCards.Controls.Add(flow);

        var hover = new ToolTip(uiComponents);
        hover.AutoPopDelay = 20000;
        hover.InitialDelay = 250;
        hover.ReshowDelay = 80;
        hover.ShowAlways = true;

        var bBack = new Button();
        bBack.Text = "← 返回卡片页";
        bBack.Font = btnBold;
        bBack.SetBounds(10, 6, 136, 34);
        pEdit.Controls.Add(bBack);

        var tip2 = new Label();
        tip2.Text = "选中左侧条目后可在右侧修改名称和内容（切换条目或返回时会自动保存修改）";
        tip2.ForeColor = Color.DimGray;
        tip2.SetBounds(156, 12, 680, 22);
        pEdit.Controls.Add(tip2);

        var gL = new GroupBox();
        gL.Text = "我的列表";
        gL.Font = ui;
        gL.SetBounds(10, 46, 380, pEdit.ClientSize.Height - 56);
        gL.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
        pEdit.Controls.Add(gL);

        var list = new BufferedListBox();
        list.Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Regular);
        list.BorderStyle = BorderStyle.FixedSingle;
        list.IntegralHeight = false;
        list.SetBounds(12, 24, 356, 200);
        gL.Controls.Add(list);

        var bAdd = new Button(); bAdd.Text = "+文本";
        var bAddImgInEdit = new Button(); bAddImgInEdit.Text = "+图片";
        bAddImgInEdit.BackColor = Color.FromArgb(232, 242, 255);
        bAddImgInEdit.ForeColor = Color.FromArgb(20, 66, 136);
        var bDel = new Button(); bDel.Text = "删除";
        var bUp = new Button(); bUp.Text = "上移";
        var bDown = new Button(); bDown.Text = "下移";
        gL.Controls.Add(bAdd); gL.Controls.Add(bAddImgInEdit); gL.Controls.Add(bDel); gL.Controls.Add(bUp); gL.Controls.Add(bDown);

        var gR = new GroupBox();
        gR.Text = "编辑选中条目";
        gR.Font = ui;
        gR.SetBounds(400, 46, pEdit.ClientSize.Width - 410, pEdit.ClientSize.Height - 56);
        gR.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        pEdit.Controls.Add(gR);

        var lTitle = new Label(); lTitle.Text = "名称（卡片上显示的标题）："; lTitle.SetBounds(12, 26, 240, 22);
        var tTitle = new TextBox(); tTitle.Font = ui; tTitle.SetBounds(12, 50, gR.ClientSize.Width - 24, 26);
        tTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        var lText = new Label(); lText.Text = "内容（点击卡片实际复制的文本）："; lText.SetBounds(12, 86, 280, 22);
        var tText = new TextBox(); tText.Font = mono; tText.Multiline = true;
        tText.ScrollBars = ScrollBars.Vertical;
        tText.SetBounds(12, 110, 400, 200);

        var bSave = new Button(); bSave.Text = "保存修改 (Ctrl+S)";
        bSave.BackColor = Color.FromArgb(228, 242, 255);
        bSave.ForeColor = Color.FromArgb(24, 64, 128);
        bSave.FlatStyle = FlatStyle.Flat;
        bSave.FlatAppearance.BorderColor = Color.FromArgb(165, 198, 238);
        var bCopy = new Button(); bCopy.Text = "复制内容";
        var bEditImgRow = new Button(); bEditImgRow.Text = "编辑图片…";
        bEditImgRow.Visible = false;
        var lblPos = new Label(); lblPos.ForeColor = Color.Gray;
        gR.Controls.Add(lTitle); gR.Controls.Add(tTitle); gR.Controls.Add(lText);
        gR.Controls.Add(tText); gR.Controls.Add(bSave); gR.Controls.Add(bCopy); gR.Controls.Add(bEditImgRow); gR.Controls.Add(lblPos);

        // 统一排版：pEdit 在首次显示前 ClientSize 不可靠，
        // 之前用构造期高度算按钮位置，结果按钮被列表面板挡在底下
        Action layoutEdit = delegate
        {
            int sw = pEdit.ClientSize.Width, sh = pEdit.ClientSize.Height;
            if (sw <= 0 || sh <= 0) return;

            gL.SetBounds(10, 46, 380, Math.Max(140, sh - 56));
            gR.SetBounds(400, 46, Math.Max(240, sw - 410), Math.Max(140, sh - 56));

            int lh = Math.Max(60, gL.ClientSize.Height - 78);
            list.SetBounds(12, 24, Math.Max(80, gL.ClientSize.Width - 24), lh);

            int by = Math.Max(24 + lh + 8, gL.ClientSize.Height - 40);
            bAdd.SetBounds(12, by, 70, 30);
            bAddImgInEdit.SetBounds(87, by, 70, 30);
            bDel.SetBounds(162, by, 66, 30);
            bUp.SetBounds(233, by, 65, 30);
            bDown.SetBounds(303, by, 65, 30);

            tTitle.Width = Math.Max(80, gR.ClientSize.Width - 24);
            int th = Math.Max(60, gR.ClientSize.Height - 166);
            tText.SetBounds(12, 110, Math.Max(80, gR.ClientSize.Width - 24), th);

            int ry = Math.Max(110 + th + 8, gR.ClientSize.Height - 44);
            bSave.SetBounds(12, ry, 146, 32);
            bCopy.SetBounds(168, ry, 110, 32);
            bEditImgRow.SetBounds(286, ry, 106, 32);
            lblPos.SetBounds(bEditImgRow.Visible ? 402 : 290, ry + 7, 140, 22);
        };
        pEdit.Resize += delegate { layoutEdit(); };
        gL.Resize += delegate { layoutEdit(); };
        gR.Resize += delegate { layoutEdit(); };
        pEdit.HandleCreated += delegate { try { BeginInvoke((MethodInvoker)delegate { layoutEdit(); }); } catch { } };

        int currentEditIdx = -1;
        bool suppressLoad = false;
        bool editingImageRow = false;

        Func<string, string> formatListRowPrefix = delegate(string body)
        {
            int ik;
            string isrc;
            if (!ParseCustomBody(body, out ik, out isrc)) return "";
            if (ik == 1) return IsGifSource(isrc) ? "[本地GIF] " : "[本地图] ";
            return IsGifSource(isrc) ? "[动图链] " : "[图片链] ";
        };

        Action<int, bool> saveEditAt = delegate(int idx, bool syncTitleBox)
        {
            if (idx < 0 || idx >= cTitles.Length) return;
            string newTitle = tTitle.Text.Trim();
            string newText = editingImageRow ? cTexts[idx] : tText.Text;
            if (newTitle.Length == 0)
            {
                if (!editingImageRow && cTexts[idx] != newText)
                {
                    cTexts[idx] = newText;
                    SaveCustom();
                    toast.ShowText("名称不能为空，已保留原名称并保存正文");
                }
                if (syncTitleBox)
                {
                    suppressLoad = true;
                    tTitle.Text = cTitles[idx];
                    suppressLoad = false;
                }
                return;
            }
            if (cTitles[idx] != newTitle || cTexts[idx] != newText)
            {
                cTitles[idx] = newTitle;
                cTexts[idx] = newText;
                SaveCustom();
                if (idx < list.Items.Count)
                {
                    suppressLoad = true;
                    list.Items[idx] = formatListRowPrefix(cTexts[idx]) + newTitle;
                    suppressLoad = false;
                }
            }
        };

        Action commitPendingEdit = delegate
        {
            saveEditAt(currentEditIdx, true);
        };

        Action<int> loadInto = delegate(int i)
        {
            suppressLoad = true;
            currentEditIdx = i;
            if (i < 0 || i >= cTitles.Length)
            {
                editingImageRow = false;
                tTitle.Text = ""; tText.Text = ""; lblPos.Text = "";
                tTitle.Enabled = false; tText.Enabled = false; bSave.Enabled = false;
                tText.ReadOnly = false; bEditImgRow.Visible = false;
                suppressLoad = false;
                layoutEdit();
                return;
            }
            tTitle.Enabled = true; tText.Enabled = true; bSave.Enabled = true;
            tTitle.Text = cTitles[i];
            int ik;
            string isrc;
            if (ParseCustomBody(cTexts[i], out ik, out isrc))
            {
                editingImageRow = true;
                tText.ReadOnly = true;
                bEditImgRow.Visible = true;
                lText.Text = "图片信息（请点下方“编辑图片…”修改）：";
                tText.Text = (ik == 1)
                    ? ("类型：本地" + (IsGifSource(isrc) ? " GIF 动图" : "图片") + "\r\n路径：" + isrc)
                    : ("类型：图床直链" + (IsGifSource(isrc) ? " (GIF)" : "") + "\r\nURL：" + isrc
                        + (!string.IsNullOrEmpty(ExtractCustomDeleteToken(cTexts[i])) ? "\r\n云端权限：支持删除时同步销毁云端原图并退还配额" : ""));
            }
            else
            {
                editingImageRow = false;
                tText.ReadOnly = false;
                bEditImgRow.Visible = false;
                lText.Text = "内容（点击卡片实际复制的文本）：";
                tText.Text = cTexts[i];
            }
            lblPos.Text = "第 " + (i + 1) + " / " + cTitles.Length + " 条";
            suppressLoad = false;
            layoutEdit();
        };

        Action rebuildList = delegate
        {
            suppressLoad = true;
            list.BeginUpdate();
            list.Items.Clear();
            for (int i = 0; i < cTitles.Length; i++)
            {
                list.Items.Add(formatListRowPrefix(cTexts[i]) + cTitles[i]);
            }
            list.EndUpdate();
            suppressLoad = false;
            if (list.Items.Count > 0)
            {
                list.SelectedIndex = 0;
                loadInto(0);
            }
            else loadInto(-1);
        };

        Action rebuildCards = null;
        rebuildCards = delegate
        {
            customCardsGen++;
            int curGen = customCardsGen;
            ClearAndDisposeControls(flow);
            string q = txtCardFilter.Text.Trim();
            int kindFilter = segCardKind.SelectedIndex; // 0=全部, 1=仅文案, 2=仅图片
            int shownCards = 0;
            Color[] stripePalette = new Color[]
            {
                Color.FromArgb(37, 99, 235), Color.FromArgb(16, 185, 129),
                Color.FromArgb(139, 92, 246), Color.FromArgb(245, 158, 11),
                Color.FromArgb(236, 72, 153), Color.FromArgb(14, 165, 233)
            };
            for (int i = 0; i < cTitles.Length; i++)
            {
                int idx = i;
                string rawBody = cTexts[idx] ?? "";
                int kind;
                string imgSrc;
                bool isImg = ParseCustomBody(rawBody, out kind, out imgSrc);

                if (kindFilter == 1 && isImg) continue;
                if (kindFilter == 2 && !isImg) continue;

                if (q.Length > 0)
                {
                    bool match = cTitles[i].IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                              || rawBody.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!match) continue;
                }
                shownCards++;

                var card = new CustomPhraseCard();
                card.TitleText = cTitles[idx];
                card.StripeColor = stripePalette[idx % stripePalette.Length];

                if (!isImg)
                {
                    bool hasDyn = rawBody.IndexOf("{target}", StringComparison.Ordinal) >= 0 || rawBody.IndexOf('^') >= 0;
                    bool multiLn = rawBody.IndexOf('\n') >= 0;
                    card.BodyText = rawBody;
                    card.HasTargetPlaceholder = hasDyn;
                    card.IsMultiLine = multiLn;
                    string tipText = rawBody;
                    if (tipText.Length > 600) tipText = tipText.Substring(0, 600) + " …";
                    hover.SetToolTip(card, string.IsNullOrEmpty(tipText) ? "（空）左键复制 / 右键管理" : tipText + Environment.NewLine + "（左键单击复制，右键编辑/串联复制/删除）");
                }
                else if (kind == 1)
                {
                    string full = ResolveLocalImagePath(imgSrc);
                    bool gif = IsGifSource(full);
                    bool exists = File.Exists(full);
                    string sizeText = "";
                    if (exists)
                    {
                        try
                        {
                            long fbytes = new FileInfo(full).Length;
                            sizeText = (fbytes >= 1024 * 1024)
                                ? string.Format("{0:0.0} MB", fbytes / (1024.0 * 1024.0))
                                : (Math.Max(1L, fbytes / 1024L) + " KB");
                        }
                        catch { sizeText = ""; }
                    }
                    card.CustomBadgeText = gif ? "本地GIF" : "本地图";
                    card.CustomBadgeTone = gif ? 2 : 0;
                    card.ThumbPlaceholder = exists ? "图" : "缺失";
                    if (!exists)
                        card.BodyText = "本地文件已丢失";
                    else if (gif)
                        card.BodyText = "仅发静态首帧\n右键可转图床直链";
                    else
                        card.BodyText = string.IsNullOrEmpty(sizeText) ? "本地图片" : ("本地图片，" + sizeText);
                    if (exists)
                        card.ThumbImage = CreateThumbBitmapFromFile(full, 128);
                    hover.SetToolTip(card, full + Environment.NewLine + (gif ? "左键复制首帧，右键可转为动图直链" : "左键复制图片，右键管理"));
                }
                else
                {
                    bool gif = IsGifSource(imgSrc);
                    string hostShort = ExtractUrlHostShort(imgSrc);
                    string hostLabel = string.Equals(hostShort, "rx-tools.pages.dev", StringComparison.OrdinalIgnoreCase) ? "RX 图床" : hostShort;
                    string delTok = ExtractCustomDeleteToken(rawBody);
                    card.CustomBadgeText = gif ? "直链GIF" : "直链图";
                    card.CustomBadgeTone = gif ? 2 : 1;
                    card.ThumbPlaceholder = "加载中";
                    card.BodyText = (gif ? "动图直链\n" : "图片直链\n") + hostLabel;
                    LoadRemoteThumbAsync(imgSrc, card, curGen);
                    hover.SetToolTip(card, imgSrc + Environment.NewLine + (!string.IsNullOrEmpty(delTok) ? "左键复制直链，右键可销毁云端原图" : "左键复制直链，右键管理"));
                }

                card.Click += delegate
                {
                    showPreviewForBody(cTexts[idx]);
                    CopyCustomEntry(cTitles[idx], cTexts[idx], false);
                };
                card.CardRightClick += delegate(object s, MouseEventArgs e)
                {
                    var menu = new ContextMenuStrip();
                    menu.Closed += delegate { SafeBeginInvoke(delegate { menu.Dispose(); }); };

                    if (!isImg)
                    {
                        string resolved = cTexts[idx];
                        var mCopy = new ToolStripMenuItem("复制内容：" + Shorten(cTitles[idx]));
                        mCopy.Click += delegate { CopyCustomEntry(cTitles[idx], cTexts[idx], false); };
                        menu.Items.Add(mCopy);

                        if (resolved.IndexOf('\n') >= 0)
                        {
                            var mChain = new ToolStripMenuItem("以 ; 串联复制（控制台连招）");
                            mChain.Click += delegate
                            {
                                string[] lns = resolved.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
                                var nonEmpty = new List<string>();
                                for (int li = 0; li < lns.Length; li++)
                                {
                                    string tr = lns[li].Trim();
                                    if (tr.Length > 0) nonEmpty.Add(tr);
                                }
                                string joined = string.Join("; ", nonEmpty.ToArray());
                                CopyToClipboard(cTitles[idx] + " (串联)", joined);
                            };
                            menu.Items.Add(mChain);
                        }

                        var mEdit = new ToolStripMenuItem("编辑此条目");
                        mEdit.Click += delegate
                        {
                            pCards.Visible = false;
                            pEdit.Visible = true;
                            layoutEdit();
                            rebuildList();
                            if (idx >= 0 && idx < list.Items.Count) list.SelectedIndex = idx;
                            tText.Focus();
                        };
                        menu.Items.Add(mEdit);
                    }
                    else if (kind == 1)
                    {
                        string full = ResolveLocalImagePath(imgSrc);
                        bool gif = IsGifSource(full);
                        var mMain = new ToolStripMenuItem("复制图片");
                        mMain.Click += delegate { CopyCustomEntry(cTitles[idx], cTexts[idx], false); };
                        menu.Items.Add(mMain);

                        if (gif)
                        {
                            var mToUrl = new ToolStripMenuItem("转为图床直链（保留动图）…");
                            mToUrl.Click += delegate
                            {
                                string nt, nb;
                                if (ShowCustomImageDialog(cTitles[idx], cTexts[idx], "", true, out nt, out nb))
                                {
                                    string oldBody = cTexts[idx];
                                    cTitles[idx] = nt;
                                    cTexts[idx] = nb;
                                    SaveCustom();
                                    if (oldBody != nb) TryCleanupOrphanLocalImage(oldBody, idx);
                                    rebuildCards();
                                    UpdateNavBadges();
                                    showPreviewForBody(nb);
                                    if (toast != null) toast.ShowText("已转为动图直链卡片：" + nt);
                                }
                            };
                            menu.Items.Add(mToUrl);
                        }

                        var mOpenDir = new ToolStripMenuItem("打开所在文件夹");
                        mOpenDir.Click += delegate
                        {
                            try
                            {
                                if (File.Exists(full))
                                    System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + full + "\"");
                                else if (Directory.Exists(GetCustomImagesDir()))
                                    System.Diagnostics.Process.Start("explorer.exe", GetCustomImagesDir());
                            }
                            catch { }
                        };
                        menu.Items.Add(mOpenDir);

                        var mEditImg = new ToolStripMenuItem("编辑…");
                        mEditImg.Click += delegate
                        {
                            string nt, nb;
                            if (ShowCustomImageDialog(cTitles[idx], cTexts[idx], out nt, out nb))
                            {
                                string oldBody = cTexts[idx];
                                cTitles[idx] = nt;
                                cTexts[idx] = nb;
                                SaveCustom();
                                if (oldBody != nb) TryCleanupOrphanLocalImage(oldBody, idx);
                                rebuildCards();
                                UpdateNavBadges();
                                if (toast != null) toast.ShowText("已保存：" + nt);
                            }
                        };
                        menu.Items.Add(mEditImg);
                    }
                    else
                    {
                        bool gif = IsGifSource(imgSrc);
                        var mMain = new ToolStripMenuItem("复制直链");
                        mMain.Click += delegate { CopyCustomEntry(cTitles[idx], cTexts[idx], false); };
                        menu.Items.Add(mMain);

                        var mStatic = new ToolStripMenuItem("复制静态图");
                        mStatic.Click += delegate { CopyCustomEntry(cTitles[idx], cTexts[idx], true); };
                        menu.Items.Add(mStatic);

                        if (!gif)
                        {
                            var mToLocal = new ToolStripMenuItem("转为本地保存");
                            mToLocal.Click += delegate
                            {
                                string cp = GetRemoteCachePath(imgSrc);
                                ThreadPool.QueueUserWorkItem(delegate
                                {
                                    try
                                    {
                                        byte[] raw = File.Exists(cp) ? File.ReadAllBytes(cp) : DownloadRemoteImageBytes(imgSrc);
                                        if (raw == null || raw.Length == 0) throw new Exception("无法获取图片数据");
                                        string rel = SaveImageBytesToStore(raw, "converted.png");
                                        SafeBeginInvoke(delegate
                                        {
                                            if (idx >= 0 && idx < cTexts.Length)
                                            {
                                                cTexts[idx] = BuildLocalImageBody(rel);
                                                SaveCustom();
                                                rebuildCards();
                                                showPreviewForBody(cTexts[idx]);
                                                if (toast != null) toast.ShowText("已转为本地保存：" + cTitles[idx]);
                                            }
                                        });
                                    }
                                    catch (Exception ex)
                                    {
                                        SafeBeginInvoke(delegate
                                        {
                                            if (toast != null) toast.ShowText("转存本地失败：" + ex.Message);
                                        });
                                    }
                                });
                            };
                            menu.Items.Add(mToLocal);
                        }

                        var mEditImg = new ToolStripMenuItem("编辑…");
                        mEditImg.Click += delegate
                        {
                            string nt, nb;
                            if (ShowCustomImageDialog(cTitles[idx], cTexts[idx], out nt, out nb))
                            {
                                string oldBody = cTexts[idx];
                                cTitles[idx] = nt;
                                cTexts[idx] = nb;
                                SaveCustom();
                                if (oldBody != nb) TryCleanupOrphanLocalImage(oldBody, idx);
                                rebuildCards();
                                UpdateNavBadges();
                                if (toast != null) toast.ShowText("已保存：" + nt);
                            }
                        };
                        menu.Items.Add(mEditImg);
                    }

                    string cardDelTok = (isImg && kind == 2) ? ExtractCustomDeleteToken(cTexts[idx]) : "";
                    menu.Items.Add(new ToolStripSeparator());
                    if (isImg && kind == 2 && !string.IsNullOrEmpty(cardDelTok))
                    {
                        string delTitleSnap = cTitles[idx];
                        string delUrlSnap = imgSrc;
                        var mDelCloud = new ToolStripMenuItem("删除并销毁云端图片");
                        mDelCloud.Click += delegate
                        {
                            DialogResult dr = MessageBox.Show(
                                this,
                                "确定删除卡片“" + delTitleSnap + "”并销毁云端原图吗？\r\n\r\n"
                                + "将退还占用的 IP 配额，原直链会失效。",
                                "销毁云端图片",
                                MessageBoxButtons.OKCancel,
                                MessageBoxIcon.Warning,
                                MessageBoxDefaultButton.Button2);
                            if (dr != DialogResult.OK) return;
                            RemoveCustomEntryAt(idx);
                            DisposeCustomPreviewImage();
                            if (customPreviewPic != null) customPreviewPic.Visible = false;
                            layoutCardsTop();
                            rebuildCards();
                            UpdateNavBadges();
                            toast.ShowText("正在销毁云端原图…");
                            DeleteCloudImageInBackground(delTitleSnap, delUrlSnap, cardDelTok);
                        };
                        menu.Items.Add(mDelCloud);

                        var mDelLocalOnly = new ToolStripMenuItem("仅删除本地卡片");
                        mDelLocalOnly.Click += delegate
                        {
                            RemoveCustomEntryAt(idx);
                            DisposeCustomPreviewImage();
                            if (customPreviewPic != null) customPreviewPic.Visible = false;
                            layoutCardsTop();
                            rebuildCards();
                            UpdateNavBadges();
                            toast.ShowText("已删除本地卡片");
                        };
                        menu.Items.Add(mDelLocalOnly);
                    }
                    else
                    {
                        var mDel = new ToolStripMenuItem((isImg && kind == 2) ? "删除（仅本地）" : "删除");
                        mDel.Click += delegate
                        {
                            RemoveCustomEntryAt(idx);
                            DisposeCustomPreviewImage();
                            if (customPreviewPic != null) customPreviewPic.Visible = false;
                            layoutCardsTop();
                            rebuildCards();
                            UpdateNavBadges();
                            toast.ShowText("已删除条目");
                        };
                        menu.Items.Add(mDel);
                    }
                    menu.Show(card, e.Location);
                };
                flow.Controls.Add(card);
            }

            if (cTitles.Length == 0)
            {
                var empty = new Label();
                empty.Text = "暂无条目，点“编辑条目”加文案，点“添加图片”或直接拖入图片";
                empty.ForeColor = Color.Gray;
                empty.AutoSize = true;
                empty.Margin = new Padding(8, 20, 0, 0);
                flow.Controls.Add(empty);
            }
            else if (shownCards == 0)
            {
                var empty = new Label();
                empty.Text = (q.Length > 0) ? ("没有匹配“" + q + "”的卡片") : "当前分类下暂无卡片";
                empty.ForeColor = Color.Gray;
                empty.AutoSize = true;
                empty.Margin = new Padding(8, 20, 0, 0);
                flow.Controls.Add(empty);
            }
            ThemeControlTree(flow);
        };

        Action<string> appendImageCardFromDialog = delegate(string prefillFile)
        {
            string nt, nb;
            if (ShowCustomImageDialog("", "", prefillFile ?? "", false, out nt, out nb))
            {
                var nts = new string[cTitles.Length + 1];
                var nxs = new string[cTexts.Length + 1];
                Array.Copy(cTitles, nts, cTitles.Length);
                Array.Copy(cTexts, nxs, cTexts.Length);
                nts[nts.Length - 1] = nt;
                nxs[nxs.Length - 1] = nb;
                cTitles = nts; cTexts = nxs;
                SaveCustom();
                rebuildCards();
                UpdateNavBadges();
                showPreviewForBody(nb);
                if (toast != null) toast.ShowText("已添加图片卡片：" + nt);
            }
        };

        bAddImg.Click += delegate { appendImageCardFromDialog(""); };

        DragEventHandler onCardsDragEnter = delegate(object s, DragEventArgs e)
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.Copy;
            else
                e.Effect = DragDropEffects.None;
        };
        DragEventHandler onCardsDragDrop = delegate(object s, DragEventArgs e)
        {
            if (e.Data == null) return;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            for (int fi = 0; fi < files.Length; fi++)
            {
                string fp = files[fi];
                string ext = (Path.GetExtension(fp) ?? "").ToLowerInvariant();
                if (File.Exists(fp) && (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif"))
                {
                    SafeBeginInvoke(delegate { appendImageCardFromDialog(fp); });
                    return;
                }
            }
            if (toast != null) toast.ShowText("请拖入 PNG / JPG / BMP / GIF 图片文件");
        };
        pCards.DragEnter += onCardsDragEnter;
        pCards.DragDrop += onCardsDragDrop;
        flow.DragEnter += onCardsDragEnter;
        flow.DragDrop += onCardsDragDrop;

        segCardKind.SelectedIndexChanged += delegate { rebuildCards(); };
        txtCardFilter.TextChanged += delegate { rebuildCards(); };
        txtCardFilter.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                txtCardFilter.Text = "";
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };

        list.SelectedIndexChanged += delegate
        {
            if (suppressLoad) return;
            if (currentEditIdx >= 0 && currentEditIdx != list.SelectedIndex)
                saveEditAt(currentEditIdx, false);
            loadInto(list.SelectedIndex);
        };

        bAdd.Click += delegate
        {
            commitPendingEdit();
            var nt = new string[cTitles.Length + 1];
            var nx = new string[cTexts.Length + 1];
            Array.Copy(cTitles, nt, cTitles.Length);
            Array.Copy(cTexts, nx, cTexts.Length);
            nt[nt.Length - 1] = "新条目 " + (cTitles.Length + 1);
            nx[nx.Length - 1] = "";
            cTitles = nt; cTexts = nx;
            SaveCustom();
            rebuildList();
            list.SelectedIndex = list.Items.Count - 1;
            tTitle.Focus();
            tTitle.SelectAll();
            UpdateNavBadges();
        };

        bAddImgInEdit.Click += delegate
        {
            commitPendingEdit();
            string nt, nb;
            if (ShowCustomImageDialog("", "", "", false, out nt, out nb))
            {
                var nts = new string[cTitles.Length + 1];
                var nxs = new string[cTexts.Length + 1];
                Array.Copy(cTitles, nts, cTitles.Length);
                Array.Copy(cTexts, nxs, cTexts.Length);
                nts[nts.Length - 1] = nt;
                nxs[nxs.Length - 1] = nb;
                cTitles = nts; cTexts = nxs;
                SaveCustom();
                rebuildList();
                list.SelectedIndex = list.Items.Count - 1;
                UpdateNavBadges();
                if (toast != null) toast.ShowText("已添加图片卡片：" + nt);
            }
        };

        bDel.Click += delegate
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= cTitles.Length) return;
            string dTitle = cTitles[i];
            string dBody = cTexts[i];
            int dk;
            string dsrc;
            string delTok = ExtractCustomDeleteToken(dBody);
            bool syncCloud = false;
            if (ParseCustomBody(dBody, out dk, out dsrc) && dk == 2 && !string.IsNullOrEmpty(delTok))
            {
                DialogResult dr = MessageBox.Show(
                    this,
                    "条目“" + dTitle + "”有云端原图，要一并销毁并退还配额吗？\r\n\r\n"
                    + "选“是”同步销毁云端原图，选“否”仅删本地卡片。",
                    "删除云端图片",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button1);
                if (dr == DialogResult.Cancel) return;
                syncCloud = (dr == DialogResult.Yes);
            }
            currentEditIdx = -1;
            RemoveCustomEntryAt(i);
            rebuildList();
            if (list.Items.Count > 0)
                list.SelectedIndex = Math.Min(i, list.Items.Count - 1);
            UpdateNavBadges();
            if (syncCloud)
            {
                toast.ShowText("正在销毁云端原图…");
                DeleteCloudImageInBackground(dTitle, dsrc, delTok);
            }
        };

        Action<int> move = delegate(int dir)
        {
            commitPendingEdit();
            int i = list.SelectedIndex;
            int j = i + dir;
            if (i < 0 || j < 0 || j >= cTitles.Length) return;
            string t = cTitles[i]; cTitles[i] = cTitles[j]; cTitles[j] = t;
            t = cTexts[i]; cTexts[i] = cTexts[j]; cTexts[j] = t;
            SaveCustom();
            currentEditIdx = -1;
            rebuildList();
            list.SelectedIndex = j;
        };
        bUp.Click += delegate { move(-1); };
        bDown.Click += delegate { move(1); };

        Action doSaveCurrent = delegate
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= cTitles.Length) return;
            string name = tTitle.Text.Trim();
            if (name.Length == 0) { toast.ShowText("名称不能为空"); return; }
            cTitles[i] = name;
            if (!editingImageRow) cTexts[i] = tText.Text;
            bool ok = SaveCustom();
            int keep = i;
            currentEditIdx = -1;
            rebuildList();
            list.SelectedIndex = keep;
            toast.ShowText(ok ? ("已保存：" + name) : "保存失败，请检查文件权限");
        };

        bSave.Click += delegate { doSaveCurrent(); };

        bEditImgRow.Click += delegate
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= cTitles.Length) return;
            string nt, nb;
            if (ShowCustomImageDialog(tTitle.Text.Trim(), cTexts[i], out nt, out nb))
            {
                string oldBody = cTexts[i];
                cTitles[i] = nt;
                cTexts[i] = nb;
                SaveCustom();
                if (oldBody != nb) TryCleanupOrphanLocalImage(oldBody, i);
                currentEditIdx = -1;
                rebuildList();
                list.SelectedIndex = i;
                toast.ShowText("已保存图片卡片：" + nt);
            }
        };

        KeyEventHandler ctrlSHandler = delegate(object s, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.S)
            {
                doSaveCurrent();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        tTitle.KeyDown += ctrlSHandler;
        tText.KeyDown += ctrlSHandler;

        bCopy.Click += delegate
        {
            int i = list.SelectedIndex;
            if (editingImageRow && i >= 0 && i < cTitles.Length)
                CopyCustomEntry(cTitles[i], cTexts[i], false);
            else
                CopyToClipboard(tTitle.Text, tText.Text);
        };

        bEdit.Click += delegate
        {
            pCards.Visible = false;
            pEdit.Visible = true;
            layoutEdit();
            rebuildList();
        };

        bBack.Click += delegate
        {
            commitPendingEdit();
            pEdit.Visible = false;
            pCards.Visible = true;
            rebuildCards();
            UpdateNavBadges();
        };

        if (cTitles.Length == 0)
        {
            cTitles = new string[] { "示例快捷文本" };
            cTexts = new string[] { "点击左上角「⚙ 编辑条目」即可修改或新增你常用的快捷发言、公告或备忘（单击卡片自动复制到剪贴板）" };
            SaveCustom();
        }
        rebuildCards();
        layoutCardsTop();

        return page;
    }
}
