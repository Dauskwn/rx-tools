using System.Collections.Generic;

internal static class CrosshairCollection
{
    // 两篇文章均标注 2026-03-12 修订；CS2 参数表另行动态更新。仅展示出处，不访问网络。
    const string Cs = "https://prosettings.net/blog/best-cs2-crosshair-codes/";
    const string Val = "https://prosettings.net/blog/best-valorant-crosshair-codes/";

    internal sealed class Entry
    {
        internal readonly CrosshairPreset Preset;
        internal readonly string Group, Source, Credit;
        internal readonly int SuggestedScale;

        internal Entry(CrosshairPreset preset, string group, string source, string credit)
        {
            Preset = preset;
            Group = group;
            Source = source;
            Credit = credit;
            // 仅按工具箱画出的尺寸改善辨识度，不推断显示器 DPI 或游戏拉伸倍率。
            int span = preset.StyleIndex == 6 ? preset.DotSize : 2 * (preset.Length + preset.Gap);
            SuggestedScale = span <= 4 ? 300 : span <= 8 ? 200 : span <= 12 ? 150 : 100;
        }

        internal CrosshairPreset ForDisplay(int percent)
        {
            var copy = Preset.Clone();
            copy.ScalePct = percent == 0 ? SuggestedScale : percent;
            return copy;
        }
    }

    internal static List<Entry> Build()
    {
        return new List<Entry>(20)
        {
            // Crosshair parameters 的像素值，非游戏控制台单位。顺序：臂长、粗细、间隔。
            StaticCross("donk", 0xffff00, 2, 2, 1),
            StaticCross("s1mple", 0x00ffdf, 3, 2, 2),
            StaticCross("XANTARES", 0x32fa32, 5, 1, 5),
            StaticCross("EliGE", 0xff0000, 3, 2, 0, outline: 1),

            Valorant("ZmjjKK", "0;s;1;P;c;7;u;000000FF;h;0;0l;3;0v;3;0g;1;0o;2;0a;1;0f;0;1b;0;S;c;0;s;1.2;o;1"),
            Valorant("aspas", "0;s;1;P;c;5;o;1;0l;4;0v;3;0g;1;0o;0;0a;1;0f;0;1b;0;S;c;0;s;1.2;o;1"),
            Valorant("nAts", "0;P;c;1;o;1.000;0a;1.000;0l;2;0t;1;0o;2;0f;0;1b;0"),
            Valorant("cNed", "0;s;1;P;h;0;f;0;0l;5;0o;0;0a;1;0f;0;1b;0;S;c;6;s;0.949;o;1"),

            // 热门依据：同表多人参数一致，或正文明确提及常用样式。非下载量排行。
            StaticCross("绿短十字", 0x00ff00, 2, 2, 1, shared: "Spinx、YEKINDAR、sh1ro、b1t、rain"),
            StaticCross("青短十字", 0x00ffff, 2, 2, 1, shared: "magixx、Twistzz、device"),
            Valorant("经典 1422", "0;P;c;5;h;0;0l;4;0o;2;0a;1;1b;0", "TenZ · 常用 1422，已去除动态效果"),
            Valorant("白方点", "0;s;1;P;o;1;d;1;m;1;0b;0;1b;0", "Demon1 原码 · 与 tarik、JohnOlsen 同形"),

            Original("雪线", 1, 0xf4fbff, 1, 11, 0, 0, new CrossDetails(), "醒目"),
            Original("金梭", 0, 0xffda45, 2, 12, 4, 2, new CrossDetails { VerticalLength = 5, VerticalGap = 4 }, "醒目"),
            Original("碧波", 4, 0x42f6dc, 2, 8, 5, 0, new CrossDetails(), "醒目"),
            Original("双岸", 0, 0xff7777, 3, 8, 6, 3, new CrossDetails { HiddenArms = 12, DotColor = 0xffffff + 1 }, "醒目"),

            Original("星轨", 8, 0x78dcff, 2, 7, 7, 2, new CrossDetails { RingWidth = 1, DotColor = 0xffffff + 1 }),
            Original("萤火", 7, 0xbeff64, 1, 6, 3, 3, new CrossDetails { DotShape = 2, DotColor = 0xffca39 + 1 }),
            Original("落日", 5, 0xffbd5b, 2, 10, 5, 3, new CrossDetails { VerticalLength = 6, DotShape = 2 }),
            Original("桃峰", 3, 0xff83ba, 3, 7, 5, 2, new CrossDetails { DotColor = 0xffffff + 1, DotShape = 2 })
        };
    }

    private static Entry StaticCross(string name, int rgb, int length, int thickness, int gap,
        int outline = 0, int opacity = 100, string shared = null)
    {
        var preset = new CrosshairPreset { Name = name, ColorIndex = Overlay.Palette.Length, Rgb = rgb,
            Length = length, Thickness = thickness, Gap = gap, DotSize = 0, OutlineWidth = outline, OpacityPct = opacity };
        return new Entry(preset, shared == null ? "CS2" : "热门", Cs, "CS2 · " + (shared ?? name));
    }

    private static Entry Valorant(string name, string code, string popular = null)
    {
        string info;
        var preset = CrosshairCode.Parse(code, out info);
        if (preset == null) throw new System.FormatException(name + "：" + info);
        preset.Name = name;
        return new Entry(preset, popular == null ? "瓦" : "热门", Val, "无畏契约 · " + (popular ?? name));
    }

    private static Entry Original(string name, int style, int rgb, int thickness, int length, int gap, int dot, CrossDetails details, string group = "原创")
    {
        return new Entry(new CrosshairPreset { Name = name, StyleIndex = style, ColorIndex = Overlay.Palette.Length,
            Rgb = rgb, Thickness = thickness, Length = length, Gap = gap, DotSize = dot, OutlineWidth = 1, Details = details },
            group, "", "RX 工具箱 · 原创");
    }
}
