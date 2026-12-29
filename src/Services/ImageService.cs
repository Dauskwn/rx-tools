using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

internal static class ImageService
{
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

    internal const int LocalImageLimit = 24 * 1024 * 1024;

    internal static byte[] ReadLocalImage(string file)
    {
        using (var stream = File.OpenRead(file))
        {
            if (stream.Length > LocalImageLimit) throw new IOException("本地图片不能超过 24 MB");
            using (var reader = new BinaryReader(stream)) return reader.ReadBytes((int)stream.Length);
        }
    }

    internal static void CheckImageDimensions(int width, int height)
    {
        if (width < 1 || height < 1 || width > 16384 || height > 16384 || (long)width * height > 32000000L)
            throw new InvalidDataException("图片尺寸过大或无效（上限 3200 万像素）");
    }

    internal static Image OpenCardImage(MemoryStream stream)
    {
        if (stream.Length > LocalImageLimit) throw new IOException("图片不能超过 24 MB");
        var image = Image.FromStream(stream, false, false);
        try { CheckImageDimensions(image.Width, image.Height); return image; }
        catch { image.Dispose(); throw; }
    }

    internal static Bitmap CreateThumbBitmapFromBytes(byte[] bytes, int maxSide)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            using (var ms = new MemoryStream(bytes))
            using (var src = OpenCardImage(ms))
            {
                int sw = Math.Max(1, src.Width);
                int sh = Math.Max(1, src.Height);
                float sc = Math.Min((float)maxSide / sw, (float)maxSide / sh);
                if (sc > 1f) sc = 1f;
                int dw = Math.Max(1, (int)Math.Round(sw * sc));
                int dh = Math.Max(1, (int)Math.Round(sh * sc));
                var bmp = new Bitmap(dw, dh, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                try
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                        g.Clear(Color.Transparent);
                        g.DrawImage(src, 0, 0, dw, dh);
                    }
                    return bmp;
                }
                catch { bmp.Dispose(); throw; }
            }
        }
        catch { return null; }
    }

    internal static Bitmap CreateThumbBitmapFromFile(string filePath, int maxSide)
    {
        try
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return null;
            return CreateThumbBitmapFromBytes(ReadLocalImage(filePath), maxSide);
        }
        catch { return null; }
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
            if (b[0] == 192 && b[1] == 0 && (b[2] == 0 || b[2] == 2)) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return true;
            if (b[0] == 198 && b[1] == 51 && b[2] == 100) return true;
            if (b[0] == 203 && b[1] == 0 && b[2] == 113) return true;
            if (b[0] >= 224) return true;
            return false;
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6 && b.Length == 16)
        {
            if (ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.IPv6None)
                || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast)
                return true;
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8) return true;
            if ((b[0] & 0xFE) == 0xFC) return true;
            return false;
        }
        return true;
    }

    internal static bool IsSafeRemoteImageUrl(string url)
    {
        if (string.IsNullOrEmpty(url) || url.IndexOfAny(new[] { '\r', '\n' }) >= 0) return false;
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

    internal static byte[] DownloadRemoteImageBytes(string url)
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
                if (resp.ContentLength > ImageHostingService.CF_IMG_MAX_BYTES)
                    throw new Exception("图片体积超过 10 MB 限制");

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
                        if (total > ImageHostingService.CF_IMG_MAX_BYTES) throw new Exception("图片体积超过 10 MB 限制");
                        ms.Write(buf, 0, n);
                    }
                    byte[] raw = ms.ToArray();
                    using (var vms = new MemoryStream(raw))
                    using (var test = OpenCardImage(vms))
                    {
                        if (test.Width <= 0 || test.Height <= 0) return null;
                    }
                    return raw;
                }
            }
        }
        throw new InvalidOperationException("图片重定向次数过多");
    }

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
}
