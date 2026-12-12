using System;
using System.Drawing;
using System.IO;

internal sealed class ImageStore
{
    readonly AppPaths paths;

    internal ImageStore(AppPaths paths) { this.paths = paths; }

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

        string fname = "img_" + DateTime.Now.ToString("yyyyMMddHHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext;
        string dst = Path.Combine(dir, fname);

        if (mime == "image/gif" || mime == "image/png" || mime == "image/jpeg" || mime == "image/bmp")
        {
            File.WriteAllBytes(dst, raw);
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
