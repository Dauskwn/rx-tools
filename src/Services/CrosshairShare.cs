using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

internal static class CrosshairShare
{
    // RX-1: 固定字段白名单。名称、个人偏移、星标和文件路径永远不入码。
    static void PutColor(byte[] data, int pos, int rgb)
    {
        for (int i = 0; i < 4; i++) data[pos+i] = (byte)((rgb >> (8*i)) & 255);
    }

    static int ColorAt(byte[] data, int pos)
    {
        return data[pos] | data[pos+1] << 8 | data[pos+2] << 16 | data[pos+3] << 24;
    }

    internal static string Encode(CrosshairPreset p)
    {
        if (!string.IsNullOrEmpty(p.CustomImagePath)) throw new InvalidOperationException("图片方案请导出透明 PNG");
        var d = p.Details;
        var b = new byte[] { (byte)p.StyleIndex, (byte)p.ColorIndex, (byte)p.Thickness, (byte)p.Length, (byte)p.Gap,
            (byte)p.DotSize, (byte)p.OutlineWidth, (byte)p.OpacityPct, (byte)(p.ScalePct & 255), (byte)(p.ScalePct >> 8),
            (byte)(p.ScaleStroke ? 1 : 0), (byte)d.DotOpacity, (byte)d.DotShape, (byte)d.EdgeOpacity,
            (byte)d.VerticalLength, (byte)d.VerticalGap, (byte)d.HiddenArms, (byte)d.Radius, (byte)d.RingWidth,
            0,0,0,0, 0,0,0,0, 0,0,0,0, 0,0,0,0 };
        PutColor(b, 19, p.ColorIndex == Overlay.Palette.Length ? p.Rgb : 0);
        PutColor(b, 23, d.DotColor); PutColor(b, 27, d.EdgeColor);
        using (var sha = System.Security.Cryptography.SHA256.Create())
            Array.Copy(sha.ComputeHash(b, 0, 31), 0, b, 31, 4);
        return "RX-1-" + Convert.ToBase64String(b).TrimEnd('=').Replace('+','-').Replace('/','_');
    }

    internal static CrosshairPreset Decode(string text)
    {
        var matches = Regex.Matches(text, @"(?<![A-Za-z0-9_])RX-(\d+)-([A-Za-z0-9_-]+)");
        if (matches.Count > 1) throw new FormatException("一次只可导入一个 RX 准星码");
        if (matches.Count != 1 || matches[0].Groups[2].Length != 47) throw new FormatException("RX 准星码不完整，请重新复制");
        if (matches[0].Groups[1].Value != "1") throw new FormatException("暂不支持此版本的 RX 准星码");
        byte[] b = Convert.FromBase64String(matches[0].Groups[2].Value.Replace('-', '+').Replace('_', '/') + "=");
        var p = new CrosshairPreset { Name = "RX", StyleIndex = b[0], ColorIndex = b[1], Thickness = b[2], Length = b[3], Gap = b[4],
            DotSize = b[5], OutlineWidth = b[6], OpacityPct = b[7], ScalePct = b[8] + 256*b[9], ScaleStroke = b[10] == 1,
            Rgb = ColorAt(b,19), Details = new CrossDetails { DotOpacity = b[11], DotShape = b[12], EdgeOpacity = b[13],
                VerticalLength = b[14], VerticalGap = b[15], HiddenArms = b[16], Radius = b[17], RingWidth = b[18],
                DotColor = ColorAt(b,23), EdgeColor = ColorAt(b,27) } };
        p.ClampFields();
        p.Details = CrossDetails.Decode(p.Details.Encode());
        if (Encode(p) != matches[0].Value) throw new FormatException("RX 准星码校验失败，请检查是否复制完整");
        if (p.ColorIndex < Overlay.Palette.Length) p.Rgb = Overlay.Palette[p.ColorIndex].ToArgb() & 0xffffff;
        return p;
    }

    internal static Bitmap Render(CrosshairPreset p)
    {
        using (var renderer = new Overlay())
        {
            p = p.Clone();
            p.ApplyScalarToOverlay(renderer);
            if (!string.IsNullOrEmpty(p.CustomImagePath))
            {
                renderer.CustomImage = Overlay.PrepareCrosshairImage(p.CustomImagePath);
                if (renderer.CustomImage == null) throw new IOException("图片无法读取，请先重新选择图片");
            }
            int side = renderer.CanvasSide, c = side / 2;
            using (var layer = new Bitmap(side, side, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(layer)) renderer.DrawCrosshair(g,c,c);
                // 按原中心对称裁边，非对称方案不按包围盒重新定位。
                int odd = renderer.CustomImage != null ? 0 : p.StyleIndex == 6 ? ((p.ScaleStroke ? renderer.Scaled(Math.Max(1,p.DotSize)) : Math.Max(1,p.DotSize)) & 1)
                    : p.StyleIndex == 2 || p.StyleIndex == 3 || p.StyleIndex == 4 ? 1 : renderer.ScaledStrokeWidth & 1;
                int r = -1;
                // 一行只跨一次 GDI+ 边界。以调整透明度前的覆盖范围裁边。
                var row = new int[side];
                var bits = layer.LockBits(new Rectangle(0,0,side,side),
                    p.OpacityPct < 100 ? ImageLockMode.ReadWrite : ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int y = 0; y < side; y++)
                    {
                        IntPtr start = IntPtr.Add(bits.Scan0, bits.Stride * y);
                        Marshal.Copy(start, row, 0, side);
                        bool changed = false;
                        for (int x = 0; x < side; x++)
                        {
                            int alpha = (int)((uint)row[x] >> 24);
                            if (alpha == 0) continue;
                            r = Math.Max(r, Math.Max(c - Math.Min(x,y), Math.Max(x,y) - c + 1 - odd));
                            if (p.OpacityPct >= 100) continue;
                            row[x] = (row[x] & 0xffffff) | (((alpha*p.OpacityPct+50)/100) << 24);
                            changed = true;
                        }
                        if (changed) Marshal.Copy(row, 0, start, side);
                    }
                }
                finally { layer.UnlockBits(bits); }
                if (r < 0) throw new InvalidOperationException("准星没有可见像素，请先检查方案");
                r = Math.Min(c - odd, r + 1);
                int size = 2*r + odd;
                return layer.Clone(new Rectangle(c-r,c-r,size,size), PixelFormat.Format32bppArgb);
            }
        }
    }
}
