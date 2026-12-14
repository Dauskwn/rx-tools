using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.RegularExpressions;

// 只保留准星实际使用的静态画面。备份不直接收录配置中指向的外部文件。
internal static class CrosshairImages
{
    internal static void CheckPath(string path)
    {
        if (string.IsNullOrEmpty(path) || !Regex.IsMatch(path, @"\A[A-Za-z]:[\\/]") || path.IndexOf(':', 2) >= 0
            || Array.IndexOf(path.Split('\\', '/'), "..") >= 0)
            throw new IOException("准星图片需要使用本地文件");
        string full = Path.GetFullPath(path);
        for (string dir = Path.GetDirectoryName(full); dir != null; dir = Path.GetDirectoryName(dir))
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new IOException("准星图片目录不能是链接");
        if ((File.GetAttributes(full) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new IOException("准星图片不能是链接或目录");
    }

    internal static byte[] Encode(Image image)
    {
        using (var stream = new MemoryStream())
        {
            image.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }
    }

    internal static byte[] Snapshot(string path)
    {
        using (var image = Overlay.PrepareCrosshairImage(path))
        {
            if (image == null) throw new InvalidDataException("准星图片无法读取：" + Path.GetFileName(path));
            return Encode(image);
        }
    }

    internal static string Store(string dataDir, byte[] png)
    {
        if (png == null || png.Length > 512 * 1024) throw new InvalidDataException("准星图片大小异常");
        using (var stream = new MemoryStream(png))
        using (var image = ImageService.OpenCardImage(stream))
            if (image.RawFormat.Guid != ImageFormat.Png.Guid || image.Width > 256 || image.Height > 256)
                throw new InvalidDataException("准星图片格式或尺寸异常");
        string hash = MainForm.Sha256Bytes(png);
        string dir = Path.Combine(dataDir, "crosshairs");
        Directory.CreateDirectory(dir);
        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new IOException("不能写入链接目录");
        string path = Path.Combine(dir, hash + ".png");
        if (File.Exists(path))
        {
            CheckPath(path);
            if (MainForm.Sha256File(path) != hash) throw new IOException("本地准星图片存在冲突");
        }
        else if (!TextFile.AtomicWrite(path, delegate(Stream s) { s.Write(png, 0, png.Length); }))
            throw new IOException("无法保存准星图片，请检查目录权限");
        return path;
    }
}
