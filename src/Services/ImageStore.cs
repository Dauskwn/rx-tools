using System;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class ImageStore
{
    readonly AppPaths paths;

    internal ImageStore(AppPaths paths) { this.paths = paths; }

    internal byte[] ReadCached(string url)
    {
        try
        {
            string file = paths.GetRemoteCachePath(url);
            if (!File.Exists(file)) return null;
            byte[] raw = ImageService.ReadLocalImage(file);
            using (var stream = new MemoryStream(raw))
            using (var image = ImageService.OpenCardImage(stream)) return raw;
        }
        catch (Exception) { return null; }
    }

    internal bool CacheImage(string url, byte[] raw)
    {
        if (raw == null || raw.Length == 0 || raw.Length > ImageService.LocalImageLimit) return false;
        return TextFile.AtomicWrite(paths.GetRemoteCachePath(url), delegate(Stream s) { s.Write(raw, 0, raw.Length); });
    }

    // 从上传返回到卡片真正落盘之间的临时凭证。仅允许精确匹配 RX 直链，按 Windows 用户加密。
    string PendingPath(string url)
    {
        if (!Regex.IsMatch(url ?? "", @"\Ahttps://rx-tools\.pages\.dev/img/[0-9a-f]{24}\.(gif|png|jpg|webp)\z")) return null;
        return Path.Combine(paths.Root, "pending-uploads", Path.GetFileName(url) + ".dat");
    }

    internal bool RememberUpload(string url, string token)
    {
        string path = PendingPath(url);
        if (path == null || !Regex.IsMatch(token ?? "", @"\A[0-9a-f]{32}\z")) return false;
        try
        {
            byte[] encrypted = ProtectedData.Protect(Encoding.ASCII.GetBytes(token), Encoding.ASCII.GetBytes(url), DataProtectionScope.CurrentUser);
            return TextFile.AtomicWriteText(path, Convert.ToBase64String(encrypted));
        }
        catch (CryptographicException) { return false; }
    }

    internal string RecoverUpload(string url)
    {
        string path = PendingPath(url);
        if (path == null) return "";
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 4096) return "";
            byte[] encrypted = Convert.FromBase64String(File.ReadAllText(path));
            return Encoding.ASCII.GetString(ProtectedData.Unprotect(encrypted, Encoding.ASCII.GetBytes(url), DataProtectionScope.CurrentUser));
        }
        catch (Exception) { return ""; }
    }

    internal void CompleteUpload(string body)
    {
        int kind; string url;
        if (!CustomBody.ParseCustomBody(body, out kind, out url) || kind != 2) return;
        string token = CustomBody.ExtractCustomDeleteToken(body);
        if (token.Length == 0 || RecoverUpload(url) != token) return;
        try { File.Delete(PendingPath(url)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal string SaveImageBytesToStore(byte[] raw, string fileNameHint)
    {
        if (raw == null || raw.Length == 0) throw new ArgumentException("图片数据为空");
        string dir = paths.Images;
        Directory.CreateDirectory(dir);

        string safeName;
        string mime = ImageService.GuessImageMimeAndExt(fileNameHint, raw, out safeName);
        string ext = ".png";
        if (mime == "image/gif") ext = ".gif";
        else if (mime == "image/jpeg") ext = ".jpg";
        else if (mime == "image/bmp") ext = ".bmp";
        else if (mime == "image/png") ext = ".png";

        string fname = "img_" + DateTime.Now.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N") + ext;
        string dst = Path.Combine(dir, fname);

        if (mime == "image/gif" || mime == "image/png" || mime == "image/jpeg" || mime == "image/bmp")
        {
            if (!TextFile.AtomicWrite(dst, delegate(Stream stream) { stream.Write(raw, 0, raw.Length); }))
                throw new IOException("本地图片写入失败");
        }
        else
        {
            using (var ms = new MemoryStream(raw))
            using (var src = ImageService.OpenCardImage(ms))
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
}
