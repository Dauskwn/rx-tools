using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

internal static class ImageClipboard
{
    static bool TrySetClipboardImageBytes(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0) return false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using (var ms = new MemoryStream(bytes))
                using (var src = ImageService.OpenCardImage(ms))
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

    internal static bool CopyImageFile(string path)
    {
        try { return TrySetClipboardImageBytes(ImageService.ReadLocalImage(path)); }
        catch (Exception ex) { Native.Log("copy image: " + ex.GetType().Name); return false; }
    }
}
