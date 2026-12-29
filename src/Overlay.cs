using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// 值类型让方案复制、撤销和编辑草稿不共享可变对象。0 表示沿用基础参数。
internal struct CrossDetails
{
    internal int DotColor, DotOpacity, DotShape, EdgeColor, EdgeOpacity;
    internal int VerticalLength, VerticalGap, HiddenArms, Radius, RingWidth;

    internal string Encode()
    {
        if (Equals(default(CrossDetails))) return "";
        return string.Join(":", new int[] { 1, DotColor, DotOpacity, DotShape, EdgeColor, EdgeOpacity,
            VerticalLength, VerticalGap, HiddenArms, Radius, RingWidth });
    }

    internal static CrossDetails Decode(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 160) return new CrossDetails();
        string[] parts = text.Split(':');
        int[] max = { 1, 16777216, 100, 2, 16777216, 100, 40, 31, 15, 70, 6 };
        int[] v = new int[max.Length];
        if (parts.Length < v.Length || parts[0] != "1") return new CrossDetails();
        for (int i = 1; i < v.Length; i++)
            if (!int.TryParse(parts[i], out v[i]) || v[i] < 0 || v[i] > max[i]) return new CrossDetails();
        return new CrossDetails { DotColor = v[1], DotOpacity = v[2], DotShape = v[3], EdgeColor = v[4], EdgeOpacity = v[5],
            VerticalLength = v[6], VerticalGap = v[7], HiddenArms = v[8], Radius = v[9], RingWidth = v[10] };
    }
}

public class Overlay : Form
{
    internal CrossDetails Details;
    public static readonly Color[] Palette = { Color.Lime, Color.Cyan, Color.DeepSkyBlue, Color.Yellow, Color.OrangeRed, Color.White };
    public static readonly string[] ColorNames = { "荧光绿", "青色", "天蓝", "亮黄", "橙红", "纯白", "自定义 RGB" };
    public static readonly string[] Styles = { "十字(带缺口)", "完整十字", "圆点", "V 形", "同心圆", "T 形", "像素点", "圆环", "圆环十字" };
    public int CustomRgb = 0xff0088;
    public int ScalePct = 100;
    public bool ScaleStroke = true;
    internal int ScaledStrokeWidth { get { return ScaleStroke ? Scaled(Thickness) : Thickness; } }
    internal int Scaled(int value)
    {
        return value <= 0 ? 0 : Math.Max(1, (value * Math.Max(50, Math.Min(500, ScalePct)) + 50) / 100);
    }
    internal int CanvasSide
    {
        get
        {
            if (CustomImage != null) return 240;
            int extent = Math.Max(Scaled(Length) + Scaled(Gap), Scaled(Details.Radius));
            extent = Math.Max(extent, Scaled(VerticalLength) + Scaled(VerticalGap));
            return Math.Max(240, 2 * (extent + 32));
        }
    }
    int VerticalLength { get { return Details.VerticalLength == 0 ? Length : Details.VerticalLength; } }
    int VerticalGap { get { return Details.VerticalGap == 0 ? Gap : Details.VerticalGap - 1; } }
    int colorIndex;

    public Color HairColor = Color.Lime;
    public int Thickness = 2, Length = 9, Gap = 5, DotSize = 2;
    public int OutlineWidth = 1;    // 0..2px 黑色外描边（亮/暗背景全清晰）
    public int OpacityPct = 100;    // 20..100% 不透明度
    public int StyleIndex = 0;
    public const int OffsetMin = -20;
    public const int OffsetMax = 20;
    public int OffsetX = 0, OffsetY = 0;
    // 自定义准星图片（导入 PNG/BMP，保留完整 32-bit 透明通道）；路径为空表示用内置矢量样式
    public Bitmap CustomImage;
    public string CustomImagePath = "";

    public static int ClampOffset(int v)
    {
        return Math.Max(OffsetMin, Math.Min(OffsetMax, v));
    }

    int lastLeft = 0, lastTop = 0;

    public Overlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(240, 240);
        Visible = false;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x20;       // WS_EX_TRANSPARENT（鼠标穿透）
            cp.ExStyle |= 0x80000;    // WS_EX_LAYERED（32-bit 每像素 Alpha）
            cp.ExStyle |= 0x80;       // WS_EX_TOOLWINDOW
            cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
            return cp;
        }
    }

    public int ColorIndex
    {
        get
        {
            return colorIndex;
        }
        set
        {
            colorIndex = Math.Max(0, Math.Min(value, Palette.Length));
            HairColor = colorIndex == Palette.Length ? Color.FromArgb(CustomRgb | unchecked((int)0xff000000)) : Palette[colorIndex];
            RedrawLayered();
        }
    }

    public void CycleColor()
    {
        ColorIndex = (ColorIndex + 1) % ColorNames.Length;
    }

    public void CycleStyle()
    {
        StyleIndex = (StyleIndex + 1) % Styles.Length;
        RedrawLayered();
    }

    public new void Invalidate()
    {
        RedrawLayered();
    }

    public void CenterAndRedraw()
    {
        Rectangle scr = Native.GetTargetScreenBounds();
        lastLeft = scr.X + (scr.Width - Width) / 2 + ClampOffset(OffsetX);
        lastTop = scr.Y + (scr.Height - Height) / 2 + ClampOffset(OffsetY);
        RedrawLayered();
        if (IsHandleCreated) Native.MakeTopmost(Handle);
    }

    public void RedrawLayered()
    {
        if (IsDisposed || !IsHandleCreated || !Visible) return;
        try
        {
            Rectangle scr = Native.GetTargetScreenBounds();
            int w = CanvasSide, h = w;
            lastLeft = scr.X + (scr.Width - w) / 2 + ClampOffset(OffsetX);
            lastTop = scr.Y + (scr.Height - h) / 2 + ClampOffset(OffsetY);
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(0, 0, 0, 0));
                    DrawCrosshair(g, w / 2f, h / 2f);
                }
                int pct = Math.Max(20, Math.Min(100, OpacityPct));
                byte alpha = (byte)Math.Round(pct * 255.0 / 100.0);
                Native.PushLayeredBitmap(Handle, bmp, lastLeft, lastTop, alpha);
            }
        }
        catch { }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            if (!IsHandleCreated) CreateHandle();
            CenterAndRedraw();
        }
    }

    public void DrawCrosshair(Graphics g, float cx, float cy)
    {
        if (CustomImage != null)
        {
            float side = Math.Max(8f, Math.Min(232f, (Length + Gap) * 2f));
            float sc = side / Math.Max(1, Math.Max(CustomImage.Width, CustomImage.Height));
            float iw = Math.Max(1f, CustomImage.Width * sc);
            float ih = Math.Max(1f, CustomImage.Height * sc);
            var oldInterp = g.InterpolationMode;
            var oldOffset = g.PixelOffsetMode;
            g.InterpolationMode = (sc >= 1.5f) ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            int dx = (int)Math.Round(cx - iw / 2f);
            int dy = (int)Math.Round(cy - ih / 2f);
            int dw = Math.Max(1, (int)Math.Round(iw));
            int dh = Math.Max(1, (int)Math.Round(ih));
            g.DrawImage(CustomImage, new Rectangle(dx, dy, dw, dh), 0, 0, CustomImage.Width, CustomImage.Height, GraphicsUnit.Pixel);
            g.InterpolationMode = oldInterp;
            g.PixelOffsetMode = oldOffset;
            return;
        }

        int stroke = ScaledStrokeWidth;
        int ow = ScaleStroke ? Scaled(OutlineWidth) : OutlineWidth;
        int dot = ScaleStroke ? Scaled(DotSize) : DotSize;
        int gap = Scaled(Gap), length = Scaled(Length);
        int x = (int)Math.Floor(cx), y = (int)Math.Floor(cy);
        if (ow > 0)
        {
            int edge = Details.EdgeColor == 0 ? 0x0a0e14 : Details.EdgeColor - 1;
            int alpha = Details.EdgeOpacity == 0 ? 205 : (Details.EdgeOpacity * 255 + 50) / 100;
            DrawVectorPass(g, x, y, gap, length, Color.FromArgb(alpha, Color.FromArgb(edge)), stroke, dot, ow);
        }
        DrawVectorPass(g, x, y, gap, length, HairColor, stroke, dot, 0);
    }

    void DrawVectorPass(Graphics g, int cx, int cy, int g0, int len, Color col, int stroke, int dot, int pad)
    {
        int penW = stroke + pad * 2;
        var oldSm = g.SmoothingMode;
        bool useAA = (StyleIndex == 2 || StyleIndex == 3 || StyleIndex == 4 || StyleIndex == 7 || StyleIndex == 8);
        g.SmoothingMode = useAA ? SmoothingMode.AntiAlias : SmoothingMode.None;
        Color point = col;
        if (pad == 0)
        {
            if (Details.DotColor != 0) point = Color.FromArgb(255, Color.FromArgb(Details.DotColor - 1));
            if (Details.DotOpacity > 0) point = Color.FromArgb((Details.DotOpacity * 255 + 50) / 100, point);
        }

        using (var pen = new Pen(col, penW))
        using (var brush = new SolidBrush(col))
        using (var pointBrush = new SolidBrush(point))
        {
            switch (StyleIndex)
            {
                case 7:
                case 8:
                {
                    int radius = Details.Radius > 0 ? Scaled(Details.Radius) : StyleIndex == 7 ? len + g0 : Math.Max(1, g0);
                    if (Details.RingWidth > 0) pen.Width = (ScaleStroke ? Scaled(Details.RingWidth) : Details.RingWidth) + pad * 2;
                    float x = cx - ((stroke & 1) == 0 ? 0.5f : 0f), y = cy - ((stroke & 1) == 0 ? 0.5f : 0f);
                    g.DrawEllipse(pen, x - radius, y - radius, radius * 2, radius * 2);
                    if (StyleIndex == 8)
                    {
                        g.SmoothingMode = SmoothingMode.None;
                        goto case 0;
                    }
                    if (dot > 0) DrawCenterPoint(g, pointBrush, cx, cy, stroke, dot + 2 * pad, true);
                    break;
                }
                case 0:
                case 1:
                case 5:
                {
                    // 奇数线宽以中心像素为轴，偶数线宽以像素边界为轴。矩形的右下端不包含在内。
                    int odd = stroke & 1, radius = g0 + len + pad;
                    int start = StyleIndex == 1 || g0 == 0 ? 0 : g0 + odd - pad;
                    int arm = radius + odd - start;
                    int left = cx - penW / 2, top = cy - penW / 2;
                    int hidden = Details.HiddenArms;
                    if ((hidden & 1) == 0) g.FillRectangle(brush, cx - radius, top, arm, penW);
                    if ((hidden & 2) == 0) g.FillRectangle(brush, cx + start, top, arm, penW);
                    int vg = Scaled(VerticalGap), vr = vg + Scaled(VerticalLength) + pad;
                    int vs = StyleIndex == 1 || vg == 0 ? 0 : vg + odd - pad;
                    if (StyleIndex != 5 && (hidden & 4) == 0) g.FillRectangle(brush, left, cy - vr, penW, vr + odd - vs);
                    if ((hidden & 8) == 0) g.FillRectangle(brush, left, cy + vs, penW, vr + odd - vs);
                    if (dot > 0 && StyleIndex != 1) DrawCenterPoint(g, pointBrush, cx, cy, stroke, dot + pad * 2, false);
                    break;
                }
                case 2:
                {
                    float r = Math.Max(2.5f, (DotSize > 0 ? DotSize : Thickness) * 1.6f) * (ScaleStroke ? ScalePct / 100f : 1f) + pad;
                    g.FillEllipse(brush, cx - r, cy - r, r * 2f, r * 2f);
                    break;
                }
                case 3:
                {
                    float s = len + g0;
                    float half = (float)Math.Round(s * 0.45f);
                    float top = (float)Math.Round(s * 0.27f);
                    float bot = (float)Math.Round(s * 0.45f);
                    if (half > len + 2f) half = len + 2f;
                    if (half < 2f) half = 2f;
                    if (top < 1f) top = 1f;
                    if (bot < 2f) bot = 2f;
                    var pts = new PointF[]
                    {
                        new PointF(cx - half, cy - top),
                        new PointF(cx,        cy + bot),
                        new PointF(cx + half, cy - top)
                    };
                    pen.LineJoin = LineJoin.Miter;
                    pen.StartCap = pad > 0 ? LineCap.Square : LineCap.Flat;
                    pen.EndCap = pad > 0 ? LineCap.Square : LineCap.Flat;
                    g.DrawLines(pen, pts);
                    if (dot > 0)
                    {
                        DrawCenterPoint(g, pointBrush, cx, cy, 1, dot + pad * 2, true);
                    }
                    break;
                }
                case 4:
                {
                    float rOut = len + g0;
                    float rIn = Math.Max(3.5f, rOut * 0.45f);
                    float tw = Math.Max(1f, stroke * 0.6f) + pad * 2f;
                    using (var thinPen = new Pen(col, tw))
                    {
                        g.DrawEllipse(thinPen, cx - rOut, cy - rOut, rOut * 2f, rOut * 2f);
                        g.DrawEllipse(thinPen, cx - rIn, cy - rIn, rIn * 2f, rIn * 2f);
                    }
                    if (dot > 0)
                    {
                        DrawCenterPoint(g, pointBrush, cx, cy, 1, dot + pad * 2, true);
                    }
                    break;
                }
                case 6:
                {
                    int side = (dot > 0 ? dot : ScaleStroke ? Scaled(1) : 1) + pad * 2;
                    g.FillRectangle(brush, cx - side / 2, cy - side / 2, side, side);
                    break;
                }
            }
        }
        g.SmoothingMode = oldSm;
    }

    void DrawCenterPoint(Graphics g, SolidBrush brush, int cx, int cy, int stroke, int side, bool round)
    {
        int odd = stroke & 1;
        if (Details.DotShape == 2 || (Details.DotShape == 0 && round))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float r = (side + 1 - odd) / 2f;
            g.FillEllipse(brush, cx - r, cy - r, side, side);
            return;
        }
        g.SmoothingMode = SmoothingMode.None;
        int dx = cx - side / 2, dy = cy - side / 2;
        if ((side & 1) == odd) { g.FillRectangle(brush, dx, dy, side, side); return; }
        // 点与线宽奇偶不一致，半像素边缘均分，四角各占四分之一。
        dx -= 1 - odd; dy -= 1 - odd;
        Color col = brush.Color;
        using (var edge = new SolidBrush(Color.FromArgb((col.A + 1) / 2, col)))
        using (var corner = new SolidBrush(Color.FromArgb((col.A + 2) / 4, col)))
        {
            if (side > 1)
            {
                g.FillRectangle(brush, dx + 1, dy + 1, side - 1, side - 1);
                g.FillRectangle(edge, dx + 1, dy, side - 1, 1);
                g.FillRectangle(edge, dx + 1, dy + side, side - 1, 1);
                g.FillRectangle(edge, dx, dy + 1, 1, side - 1);
                g.FillRectangle(edge, dx + side, dy + 1, 1, side - 1);
            }
            g.FillRectangle(corner, dx, dy, 1, 1);
            g.FillRectangle(corner, dx + side, dy, 1, 1);
            g.FillRectangle(corner, dx, dy + side, 1, 1);
            g.FillRectangle(corner, dx + side, dy + side, 1, 1);
        }
    }

    /// <summary>
    /// 准备 32-bit 每像素透明准星位图：
    /// - 带透明通道的 PNG：完整保留原有 8-bit Alpha 渐变与柔和光晕；
    /// - 无透明通道的 JPG/BMP：LockBits 极速将接近左上角底色的像素柔化扣透明。
    /// </summary>
    public static Bitmap PrepareCrosshairImage(string path)
    {
        try
        {
            CrosshairImages.CheckPath(path);
            using (var stream = new System.IO.MemoryStream(ImageService.ReadLocalImage(path)))
            using (var image = ImageService.OpenCardImage(stream))
                return PrepareCrosshairImage(image);
        }
        catch { return null; }
    }

    internal static Bitmap PrepareCrosshairImage(Image src)
    {
        Bitmap work = null;
        try
        {
            ImageService.CheckImageDimensions(src.Width, src.Height);
            int nw = src.Width, nh = src.Height;
            if (nw > 256 || nh > 256)
            {
                float scale = 256f / Math.Max(nw, nh);
                nw = Math.Max(1, (int)Math.Round(nw * scale));
                nh = Math.Max(1, (int)Math.Round(nh * scale));
            }
            work = new Bitmap(nw, nh, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(work))
            {
                g.Clear(Color.FromArgb(0, 0, 0, 0));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(src, 0, 0, nw, nh);
            }
            var rect = new Rectangle(0, 0, nw, nh);
            BitmapData bd = work.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = Math.Abs(bd.Stride) * nh;
                byte[] buf = new byte[byteCount];
                Marshal.Copy(bd.Scan0, buf, 0, byteCount);

                bool hasAlpha = false;
                for (int y = 0; y < nh && !hasAlpha; y++)
                {
                    int row = y * bd.Stride;
                    for (int x = 0; x < nw; x++)
                    {
                        if (buf[row + x * 4 + 3] < 250) { hasAlpha = true; break; }
                    }
                }

                if (!hasAlpha && byteCount >= 4)
                {
                    byte kb = buf[0], kg = buf[1], kr = buf[2];
                    bool anyVisible = false;
                    for (int y = 0; y < nh; y++)
                    {
                        int row = y * bd.Stride;
                        for (int x = 0; x < nw; x++)
                        {
                            int idx = row + x * 4;
                            int d = Math.Abs(buf[idx] - kb) + Math.Abs(buf[idx + 1] - kg) + Math.Abs(buf[idx + 2] - kr);
                            if (d < 36) buf[idx + 3] = 0;
                            else if (d < 64) buf[idx + 3] = (byte)((d - 36) * 255 / 28);
                            if (buf[idx + 3] > 0) anyVisible = true;
                        }
                    }
                    // 单色图片不能整张当作背景去掉。
                    if (anyVisible) Marshal.Copy(buf, 0, bd.Scan0, byteCount);
                }
            }
            finally
            {
                work.UnlockBits(bd);
            }

            Bitmap ret = work;
            work = null;
            return ret;
        }
        catch { return null; }
        finally
        {
            if (work != null) try { work.Dispose(); } catch { }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (CustomImage != null)
            {
                try { CustomImage.Dispose(); } catch { }
                CustomImage = null;
            }
        }
        base.Dispose(disposing);
    }
}

public class CountdownOverlay : Form
{
    internal const int OffsetLimit = 32768;
    internal string ServerText = "";
    int serverHeight;
    bool positioning, adaptive;
    readonly Timer contrastTimer = new Timer { Interval = 50 };
    float light, targetLight;
    int sampleDelay;
    internal bool AdaptiveColor
    {
        get { return adaptive; }
        set { if (adaptive != value) { adaptive = value; ResetContrast(); } }
    }

    float hueMix, targetHueMix;

    void ResetContrast()
    {
        if (contrastFrame != null) { contrastFrame.Dispose(); contrastFrame = null; }
        light = targetLight = hueMix = targetHueMix = 0;
        sampleDelay = 0;
        contrastTimer.Enabled = adaptive && Visible && !positioning;
    }

    internal static float EaseLight(float current, float target)
    {
        float diff = target-current;
        if (Math.Abs(diff) < .012f) return target;
        // 大幅明暗变化加快追踪，但每帧移动不超过原来的最大步幅。
        float rate = Math.Min(.48f, .18f + Math.Max(0f, Math.Abs(diff)-.1f)*3.5f);
        return current + Math.Max(-.18f, Math.Min(.18f, diff*rate));
    }

    Bitmap contrastFrame;

    // 每个预设固定一个备用色，避免转动视角时在多个候选色之间跳动。
    internal static Color AlternateColor(Color preset)
    {
        if (preset.ToArgb() == Color.Lime.ToArgb()) return Color.FromArgb(129, 40, 196);
        if (preset.ToArgb() == Color.Cyan.ToArgb() || preset.ToArgb() == Color.DeepSkyBlue.ToArgb())
            return Color.FromArgb(150, 28, 9);
        if (preset.ToArgb() == Color.FromArgb(255, 68, 68).ToArgb()) return Color.Yellow;
        return Color.FromArgb(0, 70, 174);
    }

    static bool SimilarChroma(Color a, Color b)
    {
        // 用通道差的跨度近似颜色差异，排除三个通道同时变亮或变暗的部分。
        int r = a.R-b.R, g = a.G-b.G, bDiff = a.B-b.B;
        return Math.Max(r,Math.Max(g,bDiff)) - Math.Min(r,Math.Min(g,bDiff)) < 120;
    }

    internal static void SampleBackground(Bitmap frame, Rectangle window, Color? preset, ref float brightness, ref float mix)
    {
        int matches = 0, conflicts = 0;
        Color alternate = preset.HasValue ? AlternateColor(preset.Value) : Color.Empty;
        double original = preset.HasValue ? RelativeLight(preset.Value)+.05 : 0;
        double backup = preset.HasValue ? RelativeLight(alternate)+.05 : 0;
        // window 是截取区域内的相对坐标。只统计窗口之外的边，贴屏时跳过缺失边。
        int sum = 0, squares = 0, count = 0;
        for (int side = 0; side < 4; side++)
        {
            bool horizontal = side < 2;
            int edge = side == 0 ? window.Top-4 : side == 1 ? window.Bottom+3
                     : side == 2 ? window.Left-4 : window.Right+3;
            if (edge < 0 || edge >= (horizontal ? frame.Height : frame.Width)) continue;
            int n = horizontal ? 24 : 12;
            for (int i = 0; i < n; i++)
            {
                int x = horizontal ? window.Left + (2*i+1)*window.Width/(2*n) : edge;
                int y = horizontal ? edge : window.Top + (2*i+1)*window.Height/(2*n);
                if (x < 0 || y < 0 || x >= frame.Width || y >= frame.Height) continue;
                Color c = frame.GetPixel(x,y);
                count++;
                if (preset.HasValue)
                {
                    double bg = RelativeLight(c)+.05;
                    double before = Math.Max(original,bg)/Math.Min(original,bg);
                    double after = Math.Max(backup,bg)/Math.Min(backup,bg);
                    // 实验阈值。只有亮度和颜色都相近，且备用色明显改善对比才投票。
                    if (before < 2.2 && SimilarChroma(c, preset.Value) && after >= before*1.35) matches++;
                    if (after < 2.2 && SimilarChroma(c, alternate)) conflicts++;
                }
                int v = (54*c.R + 183*c.G + 19*c.B) >> 8;
                sum += v;
                squares += v*v;
            }
        }
        if (count == 0) return;
        if (preset.HasValue)
        {
            // 至少四成撞色才切换，降至两成再恢复。备用色撞色同样严重时保留原色。
            if (matches <= conflicts || matches*5 <= count) mix = 0;
            else if (matches*5 >= count*2 && (matches-conflicts)*5 >= count) mix = 1;
        }
        float mean = sum/(float)count;
        double deviation = Math.Sqrt(Math.Max(0, squares/(double)count - (double)mean*mean));
        // 明暗混杂时均值不可靠，逐渐回到原色与高对比描边。
        float confidence = (float)Math.Max(0, Math.Min(1, (90-deviation)/50));
        float next = confidence * Math.Max(0f, Math.Min(1f, (mean-90f)/108f));
        if (Math.Abs(next-brightness) > .07f) brightness = next;
    }

    void AdjustContrast()
    {
        if (!Visible || !adaptive || positioning) return;
        if (sampleDelay-- <= 0)
        {
            sampleDelay = 4;
            try
            {
                Native.RECT rect;
                Rectangle screen;
                IntPtr previous = IntPtr.Zero;
                try
                {
                    try { previous = Native.SetThreadDpiAwarenessContext(new IntPtr(-3)); }
                    catch (EntryPointNotFoundException) { }
                    if (!Native.GetWindowRect(Handle, out rect)) return;
                    screen = Screen.FromHandle(Handle).Bounds;
                }
                finally { if (previous != IntPtr.Zero) Native.SetThreadDpiAwarenessContext(previous); }
                Rectangle window = Rectangle.FromLTRB(rect.L, rect.T, rect.R, rect.B);
                Rectangle area = Rectangle.Intersect(screen, Rectangle.Inflate(window, 4, 4));
                if (area.Width > 0 && area.Height > 0)
                {
                    if (contrastFrame == null || contrastFrame.Size != area.Size)
                    {
                        Bitmap previousFrame = contrastFrame;
                        contrastFrame = new Bitmap(area.Width, area.Height);
                        if (previousFrame != null) previousFrame.Dispose();
                    }
                    using (var g = Graphics.FromImage(contrastFrame))
                        g.CopyFromScreen(area.Location, Point.Empty, area.Size);
                    window.Offset(-area.X, -area.Y);
                    SampleBackground(contrastFrame, window, UseCardStyle ? (Color?)null : ActivePreset, ref targetLight, ref targetHueMix);
                }
            }
            catch (System.ComponentModel.Win32Exception) { sampleDelay = 39; targetLight = targetHueMix = 0; }
            catch (ExternalException) { sampleDelay = 39; targetLight = targetHueMix = 0; }
            catch (ArgumentException) { sampleDelay = 39; targetLight = targetHueMix = 0; }
            catch (OutOfMemoryException) { sampleDelay = 39; targetLight = targetHueMix = 0; }
        }
        if (light == targetLight && hueMix == targetHueMix) return;
        hueMix = EaseLight(hueMix, targetHueMix);
        light = EaseLight(light, targetLight);
        RedrawLayered();
    }

    static Color Blend(Color a, Color b, float t)
    {
        return Color.FromArgb(a.A, (int)Math.Round(a.R+(b.R-a.R)*t),
            (int)Math.Round(a.G+(b.G-a.G)*t), (int)Math.Round(a.B+(b.B-a.B)*t));
    }

    Color AdjustText(Color c) { return TimerTextColor(c, UseCardStyle, light); }

    internal static Color TimerTextColor(Color c, bool card, float light)
    {
        // 深色胶囊始终保持亮字；透明样式在亮景改为深色字。
        return card ? Blend(c, Color.White, light*.55f) : Blend(c, Color.FromArgb(7,16,29), light*.94f);
    }
    public static readonly Color[] TimerPalette = {
        Color.Lime, Color.Cyan, Color.DeepSkyBlue, Color.Yellow,
        Color.FromArgb(255, 165, 0), Color.FromArgb(255, 68, 68), Color.White
    };
    public static readonly string[] TimerColorNames = {
        "荧光绿", "青色", "天蓝", "亮黄", "橙黄", "亮红", "纯白"
    };
    public static readonly string[] AnchorNames = { "左上角", "顶部居中", "右上角", "左下角", "右下角", "屏幕居中(准星下)" };

    public int FontSize = 28;
    int activeColorIndex;
    public int ActiveColorIndex
    {
        get { return activeColorIndex; }
        set
        {
            if (activeColorIndex == value) return;
            activeColorIndex = value;
            hueMix = targetHueMix = 0;
            sampleDelay = 0;
        }
    }
    Color ActivePreset { get { return TimerPalette[((ActiveColorIndex % TimerPalette.Length) + TimerPalette.Length) % TimerPalette.Length]; } }
    public int AnchorIndex = 1;
    internal string DisplayDevice = "";
    Rectangle lastDisplay;

    Rectangle DisplayBounds()
    {
        if (DisplayDevice.Length != 0)
            foreach (var screen in Screen.AllScreens)
                if (screen.DeviceName == DisplayDevice) return screen.Bounds;
        return Native.GetTargetScreenBounds();
    }

    internal void RefreshDisplay()
    {
        if (lastDisplay != DisplayBounds()) RedrawLayered();
        Native.MakeTopmost(Handle);
    }
    public int OffsetX = 0;
    public int OffsetY = 24;
    public int TotalSeconds = 1080;
    public int RemainingSeconds = 1080;
    public bool WaitingForSync;
    public bool FlashDim = false;
    public float PulseAlpha = 1.0f;       // 0.28..1.0 平滑正弦脉冲
    bool useCardStyle;
    public bool UseCardStyle
    {
        get { return useCardStyle; }
        set { if (useCardStyle != value) { useCardStyle = value; ResetContrast(); } }
    }     // true=半透明深色圆角胶囊+进度条，false=高清纯数字
    public string ActiveLabel = "";
    public bool ShowEventPreview = false;
    public string EventPreviewText = "";
    internal string CalibrationText = "";
    internal bool ReserveCalibration;
    int calibrationHeight;

    Font cachedFont;
    int cachedFontSize = -1;
    Font cachedLabelFont;
    int cachedLabelFontSize = -1;
    Font cachedPreviewFont;
    int cachedPreviewFontSize = -1;
    int cachedDigitH = 40;
    int cachedLabelH = 0;
    int lastW = 160, lastH = 64, lastX = 0, lastY = 24;

    public CountdownOverlay()
    {
        contrastTimer.Tick += delegate { AdjustContrast(); };
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(160, 64);
        Visible = false;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            if (!positioning) cp.ExStyle |= 0x20; // WS_EX_TRANSPARENT
            cp.ExStyle |= 0x80000;    // WS_EX_LAYERED (32bpp 每像素 Alpha)
            cp.ExStyle |= 0x80;       // WS_EX_TOOLWINDOW
            if (!positioning) cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
            return cp;
        }
    }

    public static string FormatMmSs(int totalSec)
    {
        if (totalSec < 0) totalSec = 0;
        int m = totalSec / 60;
        int s = totalSec % 60;
        return m.ToString("00") + ":" + s.ToString("00");
    }

    Font EnsureFont()
    {
        int sz = Math.Max(12, Math.Min(72, FontSize));
        if (cachedFont == null || cachedFontSize != sz)
        {
            if (cachedFont != null) { try { cachedFont.Dispose(); } catch { } }
            cachedFont = new Font("Consolas", (float)sz, FontStyle.Bold);
            cachedFontSize = sz;
        }
        return cachedFont;
    }

    Font EnsureLabelFont()
    {
        int lsz = Math.Max(11, (int)Math.Round(FontSize * 0.52));
        if (cachedLabelFont == null || cachedLabelFontSize != lsz)
        {
            if (cachedLabelFont != null) { try { cachedLabelFont.Dispose(); } catch { } }
            cachedLabelFont = new Font("Microsoft YaHei UI", (float)lsz, FontStyle.Bold);
            cachedLabelFontSize = lsz;
        }
        return cachedLabelFont;
    }

    Font EnsurePreviewFont()
    {
        int psz = Math.Max(10, (int)Math.Round(FontSize * 0.42));
        if (cachedPreviewFont == null || cachedPreviewFontSize != psz)
        {
            if (cachedPreviewFont != null) { try { cachedPreviewFont.Dispose(); } catch { } }
            cachedPreviewFont = new Font("Microsoft YaHei UI", (float)psz, FontStyle.Regular);
            cachedPreviewFontSize = psz;
        }
        return cachedPreviewFont;
    }

    public new void Invalidate()
    {
        RedrawLayered();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        ResetContrast();
        if (Visible)
        {
            if (!IsHandleCreated) CreateHandle();
            ApplyBoundsAndTopmost();
            RedrawLayered();
        }
    }

    // 临时副本参与鼠标命中，实际计时窗始终保持鼠标穿透。
    internal bool PickPosition(Form owner, out Point offset)
    {
        offset = new Point(OffsetX, OffsetY);
        using (var preview = new CountdownOverlay {
            positioning = true, Cursor = Cursors.SizeAll, Text = "拖动倒计时，松开固定",
            FontSize = FontSize, ActiveColorIndex = ActiveColorIndex, UseCardStyle = UseCardStyle,
            TotalSeconds = TotalSeconds, RemainingSeconds = RemainingSeconds, WaitingForSync = WaitingForSync,
            ActiveLabel = ActiveLabel, ServerText = ServerText, ShowEventPreview = ShowEventPreview,
            EventPreviewText = EventPreviewText, ReserveCalibration = ReserveCalibration, CalibrationText = CalibrationText,
            DisplayDevice = DisplayDevice, AnchorIndex = AnchorIndex, OffsetX = OffsetX, OffsetY = OffsetY })
        {
            preview.ComputeGeometry();
            preview.Bounds = new Rectangle(preview.lastX, preview.lastY, preview.lastW, preview.lastH);
            Point grip = Point.Empty;
            bool moving = false;
            preview.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right) { preview.DialogResult = DialogResult.Cancel; return; }
                if (e.Button != MouseButtons.Left) return;
                grip = e.Location;
                moving = true;
                preview.Capture = true;
            };
            preview.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!moving || !preview.Capture) return;
                Point p = preview.PointToScreen(e.Location);
                Rectangle area = preview.lastDisplay;
                preview.Location = new Point(Math.Max(area.Left, Math.Min(area.Right-preview.Width, p.X-grip.X)),
                    Math.Max(area.Top, Math.Min(area.Bottom-preview.Height, p.Y-grip.Y)));
            };
            Point chosen = offset;
            preview.MouseUp += delegate(object sender, MouseEventArgs e)
            {
                if (!moving || e.Button != MouseButtons.Left) return;
                moving = false;
                chosen = preview.PositionOffset(preview.Location);
                preview.DialogResult = DialogResult.OK;
            };
            preview.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) preview.DialogResult = DialogResult.Cancel;
            };
            bool restore = Visible;
            try
            {
                if (restore) Hide();
                if (preview.ShowDialog(owner) != DialogResult.OK) return false;
                offset = chosen;
                return true;
            }
            finally { if (restore && !IsDisposed) Visible = true; }
        }
    }

    Point PositionOffset(Point position)
    {
        Point origin = AnchorOrigin(lastDisplay, lastW, lastH, AnchorIndex);
        int shift = AnchorIndex == 3 || AnchorIndex == 4 ? 0 : calibrationHeight;
        return new Point(position.X-origin.X, position.Y-origin.Y+shift);
    }

    void ComputeGeometry()
    {
        Font f = EnsureFont();
        string curText = WaitingForSync ? "--:--" : FormatMmSs(RemainingSeconds);
        string sample = curText.Length > 5 ? "888:88" : "88:88";
        Size szD = TextRenderer.MeasureText(sample, f, new Size(2000, 1000), TextFormatFlags.NoPadding);
        int padX = UseCardStyle ? 20 : 12;
        int padTop = UseCardStyle ? 8 : 4;
        int padBot = UseCardStyle ? 12 : 6;
        int digitW = Math.Max(92, szD.Width + padX * 2);
        int digitH = Math.Max(34, szD.Height + 4);
        cachedDigitH = digitH;

        int w = digitW;
        int h = padTop + digitH + padBot;
        serverHeight = 0;
        if (!string.IsNullOrEmpty(ServerText))
        {
            Size info = TextRenderer.MeasureText(ServerText, EnsurePreviewFont(), new Size(2000,1000),
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            serverHeight = info.Height + 3;
            w = Math.Max(w, info.Width + padX*2 + 8);
            h += serverHeight;
        }
        calibrationHeight = 0;
        if (ReserveCalibration)
        {
            Size slot = TextRenderer.MeasureText("校准 +120 秒", EnsurePreviewFont(), new Size(2000, 1000), TextFormatFlags.NoPadding);
            calibrationHeight = slot.Height + 3;
            w = Math.Max(w, slot.Width + padX * 2 + 8);
            h += calibrationHeight;
        }
        cachedLabelH = 0;
        if (!string.IsNullOrEmpty(ActiveLabel))
        {
            Font lf = EnsureLabelFont();
            Size szL = TextRenderer.MeasureText(ActiveLabel, lf, new Size(2000, 1000), TextFormatFlags.NoPadding);
            w = Math.Max(w, szL.Width + padX * 2 + 8);
            cachedLabelH = szL.Height;
            h += szL.Height + 4;
        }
        if (ShowEventPreview && !string.IsNullOrEmpty(EventPreviewText))
        {
            Font pf = EnsurePreviewFont();
            Size szP = TextRenderer.MeasureText(EventPreviewText, pf, new Size(2000, 1000), TextFormatFlags.NoPadding);
            w = Math.Max(w, szP.Width + padX * 2 + 8);
            h += szP.Height + 3;
        }

        lastW = w;
        lastH = h;

        lastDisplay = DisplayBounds();
        // 校准区域向上扩展，保持已有的游戏计时对齐位置。
        int shift = AnchorIndex == 3 || AnchorIndex == 4 ? 0 : calibrationHeight;
        Point location = AnchorLocation(lastDisplay, w, h, AnchorIndex, OffsetX, OffsetY - shift);
        lastX = location.X;
        lastY = location.Y;
    }

    static Point AnchorOrigin(Rectangle scr, int w, int h, int anchor)
    {
        int sw = scr.Width;
        int sh = scr.Height;
        int margin = 20;
        int bx, by;
        switch (anchor)
        {
            case 0: bx = scr.X + margin; by = scr.Y + margin; break;
            case 2: bx = scr.X + sw - w - margin; by = scr.Y + margin; break;
            case 3: bx = scr.X + margin; by = scr.Y + sh - h - margin; break;
            case 4: bx = scr.X + sw - w - margin; by = scr.Y + sh - h - margin; break;
            case 5: bx = scr.X + (sw - w) / 2; by = scr.Y + sh / 2 + 24; break;
            default: bx = scr.X + (sw - w) / 2; by = scr.Y + margin; break;
        }
        return new Point(bx, by);
    }

    internal static Point AnchorLocation(Rectangle scr, int w, int h, int anchor, int dx, int dy)
    {
        Point origin = AnchorOrigin(scr, w, h, anchor);
        return new Point(Math.Max(scr.Left, Math.Min(scr.Right - w, origin.X + dx)),
                         Math.Max(scr.Top, Math.Min(scr.Bottom - h, origin.Y + dy)));
    }

    public void ApplyBoundsAndTopmost()
    {
        try
        {
            ComputeGeometry();
            if (IsHandleCreated)
            {
                if (Visible) RedrawLayered();
                Native.MakeTopmost(Handle);
            }
            else
            {
                Size = new Size(lastW, lastH);
                Location = new Point(lastX, lastY);
            }
        }
        catch { }
    }

    static double LinearChannel(byte channel)
    {
        double c = channel/255.0;
        return c <= .04045 ? c/12.92 : Math.Pow((c+.055)/1.055, 2.4);
    }

    internal static double RelativeLight(Color c)
    {
        return .2126*LinearChannel(c.R) + .7152*LinearChannel(c.G) + .0722*LinearChannel(c.B);
    }

    internal static Color ContrastOutline(Color fg)
    {
        // 黑白描边的对比度相等时，字色相对亮度约为 0.179。
        return RelativeLight(fg) >= .179 ? Color.Black : Color.White;
    }

    void DrawSmoothOutlinedText(Graphics g, string text, Font f, Color fg, Color outline, RectangleF rc, StringFormat sf)
    {
        if (adaptive && !UseCardStyle) outline = ContrastOutline(fg);
        using (var ob = new SolidBrush(outline))
        {
            int[] dx = { -1, 1, 0, 0, -1, 1, -1, 1 };
            int[] dy = { 0, 0, -1, 1, -1, -1, 1, 1 };
            for (int i = 0; i < dx.Length; i++)
                g.DrawString(text, f, ob, new RectangleF(rc.X + dx[i], rc.Y + dy[i], rc.Width, rc.Height), sf);
        }
        using (var fb = new SolidBrush(fg))
            g.DrawString(text, f, fb, rc, sf);
    }

    public void RedrawLayered()
    {
        if (IsDisposed || !IsHandleCreated || !Visible) return;
        try
        {
            ComputeGeometry();
            int w = Math.Max(64, lastW);
            int h = Math.Max(32, lastH);
            using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(0, 0, 0, 0));
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                    Color preset = ActivePreset;
                    Color baseFg = UseCardStyle ? AdjustText(preset) : Blend(preset, AlternateColor(preset), hueMix);
                    if (positioning) g.Clear(Color.FromArgb(150, 20, 45, 78));
                    float mul = Math.Max(0.25f, Math.Min(1.0f, PulseAlpha));
                    if (FlashDim && mul > 0.99f) mul = 0.35f;
                    int dAlpha = (int)Math.Round(255f * mul);
                    Color digitFg = Color.FromArgb(dAlpha, baseFg.R, baseFg.G, baseFg.B);

                    if (UseCardStyle)
                    {
                        int topInset = string.IsNullOrEmpty(CalibrationText) ? calibrationHeight : 0;
                        var cardRect = new Rectangle(1, 1 + topInset, w - 3, h - 3 - topInset);
                        using (var bg = new SolidBrush(Color.FromArgb(182, 13, 18, 28)))
                            Native.FillRoundedRect(g, bg, cardRect, 11);
                        using (var border = new Pen(Color.FromArgb(108, baseFg.R, baseFg.G, baseFg.B), 1.2f))
                            Native.DrawRoundedRect(g, border, cardRect, 11);

                        // 底部极细实时进度条
                        int barPad = 12;
                        int barW = Math.Max(12, w - barPad * 2);
                        int barY = h - 7;
                        using (var track = new SolidBrush(Color.FromArgb(55, 255, 255, 255)))
                            Native.FillRoundedRect(g, track, new Rectangle(barPad, barY, barW, 3), 2);
                        if (TotalSeconds > 0)
                        {
                            float frac = WaitingForSync ? 0f : Math.Max(0f, Math.Min(1f, (float)RemainingSeconds / TotalSeconds));
                            int fillW = (int)Math.Round(barW * frac);
                            if (fillW > 2)
                            {
                                using (var fill = new SolidBrush(Color.FromArgb(225, baseFg.R, baseFg.G, baseFg.B)))
                                    Native.FillRoundedRect(g, fill, new Rectangle(barPad, barY, fillW, 3), 2);
                            }
                        }
                    }

                    string text = WaitingForSync ? "--:--" : FormatMmSs(RemainingSeconds);
                    Font f = EnsureFont();
                    Color outline = UseCardStyle ? Color.FromArgb(160, 0, 0, 0) : Color.FromArgb(220, 12, 16, 22);
                    int padTop = UseCardStyle ? 6 : 2;

                    using (var sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        sf.FormatFlags = StringFormatFlags.NoWrap;

                        bool hasPreview = ShowEventPreview && !string.IsNullOrEmpty(EventPreviewText);
                        if (calibrationHeight > 0 && !string.IsNullOrEmpty(CalibrationText))
                            DrawSmoothOutlinedText(g, CalibrationText, EnsurePreviewFont(), AdjustText(Color.White), outline,
                                new RectangleF(4, padTop, w - 8, calibrationHeight), sf);
                        padTop += calibrationHeight;
                        if (serverHeight > 0)
                        {
                            DrawSmoothOutlinedText(g, ServerText, EnsurePreviewFont(), AdjustText(Color.White), outline,
                                new RectangleF(4, padTop, w-8, serverHeight), sf);
                            padTop += serverHeight;
                        }
                        int botMargin = UseCardStyle ? 10 : 2;
                        if (!string.IsNullOrEmpty(ActiveLabel))
                        {
                            DrawSmoothOutlinedText(g, text, f, digitFg, outline, new RectangleF(0, padTop, w, cachedDigitH), sf);
                            Font lf = EnsureLabelFont();
                            float ly = padTop + cachedDigitH;
                            float lh = hasPreview ? (cachedLabelH + 2) : Math.Max(16, h - ly - botMargin);
                            DrawSmoothOutlinedText(g, ActiveLabel, lf, baseFg, outline, new RectangleF(4, ly, w - 8, lh), sf);
                            if (hasPreview)
                            {
                                Font pf = EnsurePreviewFont();
                                float py = ly + lh;
                                Color prevFg = AdjustText(Color.FromArgb(228, 226, 232, 240));
                                DrawSmoothOutlinedText(g, EventPreviewText, pf, prevFg, outline, new RectangleF(4, py, w - 8, Math.Max(14, h - py - botMargin)), sf);
                            }
                        }
                        else if (hasPreview)
                        {
                            DrawSmoothOutlinedText(g, text, f, digitFg, outline, new RectangleF(0, padTop, w, cachedDigitH), sf);
                            Font pf = EnsurePreviewFont();
                            float py = padTop + cachedDigitH + 2;
                            Color prevFg = AdjustText(Color.FromArgb(228, 226, 232, 240));
                            DrawSmoothOutlinedText(g, EventPreviewText, pf, prevFg, outline, new RectangleF(4, py, w - 8, Math.Max(14, h - py - botMargin)), sf);
                        }
                        else
                        {
                            DrawSmoothOutlinedText(g, text, f, digitFg, outline, new RectangleF(0, padTop, w, h - padTop - (UseCardStyle ? 8 : 2)), sf);
                        }
                    }
                }
                Native.PushLayeredBitmap(Handle, bmp, lastX, lastY, 255);
            }
        }
        catch { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            contrastTimer.Dispose();
            if (contrastFrame != null) { contrastFrame.Dispose(); contrastFrame = null; }
            if (cachedFont != null) { try { cachedFont.Dispose(); } catch { } cachedFont = null; }
            if (cachedLabelFont != null) { try { cachedLabelFont.Dispose(); } catch { } cachedLabelFont = null; }
            if (cachedPreviewFont != null) { try { cachedPreviewFont.Dispose(); } catch { } cachedPreviewFont = null; }
        }
        base.Dispose(disposing);
    }
}

public class CrosshairPreset
{
    public const int Limit = 24;
    public static string UniqueName(List<CrosshairPreset> list, string name)
    {
        string root = string.IsNullOrWhiteSpace(name) ? "新方案" : name.Trim();
        string candidate = root;
        int n = 2;
        while (list.Exists(delegate(CrosshairPreset p) { return string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase); }))
            candidate = root + " " + n++;
        return candidate;
    }
    public string Name = "新方案";
    public int StyleIndex = 0;
    public int ColorIndex = 0;
    public int Rgb = 0xff0088;
    public int ScalePct = 100;
    public bool ScaleStroke = true;
    public int Thickness = 2;
    public int Length = 9;
    public int Gap = 5;
    public int DotSize = 2;
    public int OutlineWidth = 1;
    public int OpacityPct = 100;
    public int OffsetX = 0;
    public int OffsetY = 0;
    public string CustomImagePath = "";

    public bool Starred;
    internal CrossDetails Details;

    public CrosshairPreset Clone()
    {
        return (CrosshairPreset)MemberwiseClone();
    }

    internal void CopyAppearanceTo(CrosshairPreset p)
    {
        p.Details = Details;
        p.StyleIndex = StyleIndex;
        p.ColorIndex = ColorIndex;
        p.Rgb = Rgb;
        p.ScalePct = ScalePct;
        p.ScaleStroke = ScaleStroke;
        p.Thickness = Thickness;
        p.Length = Length;
        p.Gap = Gap;
        p.DotSize = DotSize;
        p.OutlineWidth = OutlineWidth;
        p.OpacityPct = OpacityPct;
        p.OffsetX = OffsetX;
        p.OffsetY = OffsetY;
        p.CustomImagePath = CustomImagePath ?? "";
    }

    public void ClampFields()
    {
        Name = string.IsNullOrEmpty(Name) ? "新方案" : Name.Trim();
        if (Name.Length == 0) Name = "新方案";
        StyleIndex = Math.Max(0, Math.Min(Overlay.Styles.Length - 1, StyleIndex));
        ColorIndex = Math.Max(0, Math.Min(Overlay.Palette.Length, ColorIndex));
        Rgb &= 0xffffff;
        ScalePct = Math.Max(50, Math.Min(500, ScalePct));
        Thickness = Math.Max(1, Math.Min(6, Thickness));
        Length = Math.Max(1, Math.Min(40, Length));
        Gap = Math.Max(0, Math.Min(30, Gap));
        DotSize = Math.Max(0, Math.Min(8, DotSize));
        OutlineWidth = Math.Max(0, Math.Min(2, OutlineWidth));
        OpacityPct = Math.Max(20, Math.Min(100, OpacityPct));
        OffsetX = Overlay.ClampOffset(OffsetX);
        OffsetY = Overlay.ClampOffset(OffsetY);
        if (CustomImagePath == null) CustomImagePath = "";
    }

    public static CrosshairPreset FromOverlay(string name, Overlay o)
    {
        var p = new CrosshairPreset();
        p.Name = string.IsNullOrEmpty(name) ? "新方案" : name.Trim();
        if (o != null)
        {
            p.StyleIndex = o.StyleIndex;
            p.Details = o.Details;
            p.ColorIndex = o.ColorIndex;
            p.Rgb = o.CustomRgb;
            p.ScalePct = o.ScalePct;
            p.ScaleStroke = o.ScaleStroke;
            p.Thickness = o.Thickness;
            p.Length = o.Length;
            p.Gap = o.Gap;
            p.DotSize = o.DotSize;
            p.OutlineWidth = o.OutlineWidth;
            p.OpacityPct = o.OpacityPct;
            p.OffsetX = o.OffsetX;
            p.OffsetY = o.OffsetY;
            p.CustomImagePath = o.CustomImagePath ?? "";
        }
        p.ClampFields();
        return p;
    }

    public void ApplyScalarToOverlay(Overlay o)
    {
        if (o == null) return;
        ClampFields();
        o.StyleIndex = StyleIndex;
        o.Details = Details;
        o.ScalePct = ScalePct;
        o.ScaleStroke = ScaleStroke;
        if (ColorIndex == Overlay.Palette.Length) o.CustomRgb = Rgb;
        o.ColorIndex = ColorIndex;
        o.Thickness = Thickness;
        o.Length = Length;
        o.Gap = Gap;
        o.DotSize = DotSize;
        o.OutlineWidth = OutlineWidth;
        o.OpacityPct = OpacityPct;
        o.OffsetX = OffsetX;
        o.OffsetY = OffsetY;
    }

    public bool MatchesOverlay(Overlay o)
    {
        if (o == null) return false;
        ClampFields();
        return StyleIndex == o.StyleIndex
            && Details.Equals(o.Details)
            && ScalePct == o.ScalePct && ScaleStroke == o.ScaleStroke
            && ColorIndex == o.ColorIndex
            && (ColorIndex != Overlay.Palette.Length || Rgb == o.CustomRgb)
            && Thickness == o.Thickness
            && Length == o.Length
            && Gap == o.Gap
            && DotSize == o.DotSize
            && OutlineWidth == o.OutlineWidth
            && OpacityPct == o.OpacityPct
            && OffsetX == Overlay.ClampOffset(o.OffsetX)
            && OffsetY == Overlay.ClampOffset(o.OffsetY)
            && string.Equals(CustomImagePath ?? "", o.CustomImagePath ?? "", StringComparison.OrdinalIgnoreCase);
    }

    public string DescribeSummary()
    {
        ClampFields();
        string baseDesc = string.IsNullOrEmpty(CustomImagePath)
            ? (Overlay.Styles[StyleIndex] + " · " + Overlay.ColorNames[ColorIndex] + " · " + OpacityPct + "%")
            : ("自定义图片(" + Path.GetFileName(CustomImagePath) + ") · " + OpacityPct + "%");
        if (OffsetX != 0 || OffsetY != 0)
            baseDesc += " · 偏移(" + (OffsetX >= 0 ? "+" : "") + OffsetX + "," + (OffsetY >= 0 ? "+" : "") + OffsetY + ")";
        return Name + "：" + baseDesc;
    }

    public static List<CrosshairPreset> CreateDefaultPresets()
    {
        var list = new List<CrosshairPreset>();
        list.Add(new CrosshairPreset
        {
            Name = "步枪十字", StyleIndex = 0, ColorIndex = 0, Thickness = 2, Length = 9, Gap = 5, DotSize = 2, OutlineWidth = 1, OpacityPct = 100
        });
        list.Add(new CrosshairPreset
        {
            Name = "精准圆点", StyleIndex = 2, ColorIndex = 1, Thickness = 2, Length = 6, Gap = 3, DotSize = 2, OutlineWidth = 1, OpacityPct = 100
        });
        list.Add(new CrosshairPreset
        {
            Name = "散弹同心", StyleIndex = 4, ColorIndex = 4, Thickness = 2, Length = 12, Gap = 6, DotSize = 2, OutlineWidth = 1, OpacityPct = 90
        });
        list.Add(new CrosshairPreset
        {
            Name = "经典白十", StyleIndex = 1, ColorIndex = 5, Thickness = 1, Length = 10, Gap = 0, DotSize = 0, OutlineWidth = 1, OpacityPct = 95
        });
        return list;
    }

    public static string SerializePresets(List<CrosshairPreset> list)
    {
        if (list == null || list.Count == 0) return "";
        var sb = new StringBuilder();
        int cap = Math.Min(Limit, list.Count);
        for (int i = 0; i < cap; i++)
        {
            CrosshairPreset p = list[i];
            if (p == null) continue;
            p.ClampFields();
            if (sb.Length > 0) sb.Append(';');
            sb.Append(Uri.EscapeDataString(p.Name)).Append(',')
              .Append(p.StyleIndex).Append(',')
              .Append(p.ColorIndex).Append(',')
              .Append(p.Thickness).Append(',')
              .Append(p.Length).Append(',')
              .Append(p.Gap).Append(',')
              .Append(p.DotSize).Append(',')
              .Append(p.OutlineWidth).Append(',')
              .Append(p.OpacityPct).Append(',')
              .Append(p.OffsetX).Append(',')
              .Append(p.OffsetY).Append(',')
              .Append(Uri.EscapeDataString(p.CustomImagePath ?? "")).Append(',').Append(p.Rgb)
              .Append(',').Append(p.ScalePct).Append(',').Append(p.ScaleStroke ? 1 : 0)
              .Append(',').Append(p.Starred ? 1 : 0);
            string detail = p.Details.Encode();
            if (detail.Length > 0) sb.Append(',').Append(detail);
        }
        return sb.ToString();
    }

    public static List<CrosshairPreset> DeserializePresets(string raw)
    {
        var list = new List<CrosshairPreset>();
        if (!string.IsNullOrEmpty(raw))
        {
            string[] items = raw.Split(';');
            for (int i = 0; i < items.Length && list.Count < Limit; i++)
            {
                string one = (items[i] ?? "").Trim();
                if (one.Length == 0) continue;
                string[] parts = one.Split(',');
                if (parts.Length < 11) continue;
                try
                {
                    int st, col, th, ln, gp, dt, ow, op, ox, oy;
                    if (!int.TryParse(parts[1], out st) || !int.TryParse(parts[2], out col)
                        || !int.TryParse(parts[3], out th) || !int.TryParse(parts[4], out ln)
                        || !int.TryParse(parts[5], out gp) || !int.TryParse(parts[6], out dt)
                        || !int.TryParse(parts[7], out ow) || !int.TryParse(parts[8], out op)
                        || !int.TryParse(parts[9], out ox) || !int.TryParse(parts[10], out oy))
                        continue;

                    var p = new CrosshairPreset();
                    p.Name = Uri.UnescapeDataString(parts[0]);
                    p.StyleIndex = st;
                    p.ColorIndex = col;
                    p.Thickness = th;
                    p.Length = ln;
                    p.Gap = gp;
                    p.DotSize = dt;
                    p.OutlineWidth = ow;
                    p.OpacityPct = op;
                    p.OffsetX = ox;
                    p.OffsetY = oy;
                    p.CustomImagePath = parts.Length >= 12 ? Uri.UnescapeDataString(parts[11]) : "";
                    int rgb;
                    if (parts.Length >= 13 && int.TryParse(parts[12], out rgb)) p.Rgb = rgb;
                    int scale;
                    if (parts.Length >= 14 && int.TryParse(parts[13], out scale)) p.ScalePct = scale;
                    if (parts.Length >= 15) p.ScaleStroke = parts[14] != "0";
                    p.Starred = parts.Length >= 16 && parts[15] == "1";
                    if (parts.Length >= 17) p.Details = CrossDetails.Decode(parts[16]);
                    p.ClampFields();
                    list.Add(p);
                }
                catch { }
            }
        }
        if (list.Count == 0) return CreateDefaultPresets();
        return list;
    }

    public static void DrawMiniIcon(Graphics g, CrosshairPreset p, Rectangle box)
    {
        if (g == null || p == null || box.Width < 8 || box.Height < 8) return;
        SmoothingMode oldSm = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var wellBg = new SolidBrush(Color.FromArgb(20, 26, 36)))
            Native.FillRoundedRect(g, wellBg, box, 4);
        using (var wellEdge = new Pen(Color.FromArgb(52, 62, 76), 1f))
            Native.DrawRoundedRect(g, wellEdge, new Rectangle(box.X, box.Y, box.Width - 1, box.Height - 1), 4);

        float cx = box.X + box.Width / 2f;
        float cy = box.Y + box.Height / 2f;
        float r = Math.Min(box.Width, box.Height) * 0.30f;
        int cidx = Math.Max(0, Math.Min(Overlay.Palette.Length - 1, p.ColorIndex));
        Color col = p.ColorIndex == Overlay.Palette.Length ? Color.FromArgb(p.Rgb | unchecked((int)0xff000000)) : Overlay.Palette[cidx];

        if (!string.IsNullOrEmpty(p.CustomImagePath))
        {
            using (var pen = new Pen(Color.FromArgb(125, 211, 252), 1.4f))
            {
                g.DrawEllipse(pen, cx - r * 0.85f, cy - r * 0.85f, r * 1.7f, r * 1.7f);
                g.DrawLine(pen, cx - r * 1.1f, cy, cx - r * 0.45f, cy);
                g.DrawLine(pen, cx + r * 0.45f, cy, cx + r * 1.1f, cy);
                g.DrawLine(pen, cx, cy - r * 1.1f, cx, cy - r * 0.45f);
                g.DrawLine(pen, cx, cy + r * 0.45f, cx, cy + r * 1.1f);
            }
            using (var badge = new SolidBrush(Color.FromArgb(56, 189, 248)))
                g.FillEllipse(badge, box.Right - 6, box.Y + 2, 4, 4);
            g.SmoothingMode = oldSm;
            return;
        }

        using (var pen = new Pen(col, 1.5f))
        using (var brush = new SolidBrush(col))
        {
            switch (p.StyleIndex)
            {
                case 7:
                case 8:
                    float radius = r * (p.StyleIndex == 7 ? 0.9f : 0.48f);
                    g.DrawEllipse(pen, cx - radius, cy - radius, radius * 2, radius * 2);
                    if (p.StyleIndex == 8) goto case 0;
                    if (p.DotSize > 0) g.FillEllipse(brush, cx - 1, cy - 1, 2, 2);
                    break;
                case 6:
                    g.FillRectangle(brush, cx - 2, cy - 2, 4, 4);
                    break;
                case 0:
                    g.DrawLine(pen, cx - r, cy, cx - r * 0.38f, cy);
                    g.DrawLine(pen, cx + r * 0.38f, cy, cx + r, cy);
                    g.DrawLine(pen, cx, cy - r, cx, cy - r * 0.38f);
                    g.DrawLine(pen, cx, cy + r * 0.38f, cx, cy + r);
                    if (p.DotSize > 0) g.FillEllipse(brush, cx - 1.3f, cy - 1.3f, 2.6f, 2.6f);
                    break;
                case 1:
                    g.DrawLine(pen, cx - r, cy, cx + r, cy);
                    g.DrawLine(pen, cx, cy - r, cx, cy + r);
                    break;
                case 2:
                    g.FillEllipse(brush, cx - r * 0.42f, cy - r * 0.42f, r * 0.84f, r * 0.84f);
                    break;
                case 3:
                {
                    var pts = new PointF[]
                    {
                        new PointF(cx - r * 0.85f, cy - r * 0.45f),
                        new PointF(cx, cy + r * 0.55f),
                        new PointF(cx + r * 0.85f, cy - r * 0.45f)
                    };
                    g.DrawLines(pen, pts);
                    break;
                }
                case 4:
                    g.DrawEllipse(pen, cx - r * 0.9f, cy - r * 0.9f, r * 1.8f, r * 1.8f);
                    g.DrawEllipse(pen, cx - r * 0.42f, cy - r * 0.42f, r * 0.84f, r * 0.84f);
                    break;
                default:
                    g.DrawLine(pen, cx - r, cy, cx - r * 0.35f, cy);
                    g.DrawLine(pen, cx + r * 0.35f, cy, cx + r, cy);
                    g.DrawLine(pen, cx, cy + r * 0.35f, cx, cy + r);
                    if (p.DotSize > 0) g.FillEllipse(brush, cx - 1.2f, cy - 1.2f, 2.4f, 2.4f);
                    break;
            }
        }
        g.SmoothingMode = oldSm;
    }
}
