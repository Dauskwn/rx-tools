using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class ImageGuideBanner : Control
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
