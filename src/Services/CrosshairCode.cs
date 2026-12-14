using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

// 离线转换为现有静态准星。CS 格式参考 akiver/csgo-sharecode 7.0.1 的字段布局。
internal static class CrosshairCode
{
    const string Alphabet = "ABCDEFGHJKLMNOPQRSTUVWXYZabcdefhijkmnopqrstuvwxyz23456789";
    static readonly int[] CsColors = { 0xff0000, 0x00ff00, 0xffff00, 0x0000ff, 0x00ffff };
    static readonly int[] ValColors = { 0xffffff, 0x00ff00, 0x7fff00, 0xdfff00, 0xffff00, 0x00ffff, 0xff00ff, 0xff0000 };

    internal static CrosshairPreset Parse(string input, out string info)
    {
        info = "粘贴一套准星码或整段参数。多行 CS 指令请一起粘贴，也可点右侧示例试用。";
        string code = (input ?? "").Trim();
        if (code.Length == 0) return null;
        if (code.Length > 1024) { info = "分享码过长"; return null; }
        try
        {
            CrosshairPreset p;
            if (Regex.IsMatch(code, @"(?<![A-Za-z0-9_])RX-")) p = CrosshairShare.Decode(code);
            else if (code.StartsWith("0;", StringComparison.Ordinal)) p = Valorant(code);
            else if (code.StartsWith("cl_crosshair", StringComparison.OrdinalIgnoreCase)) p = CsSettings(code);
            else if (code.StartsWith("CS", StringComparison.Ordinal)) p = CounterStrike(code);
            else p = Overwatch(code);
            if (p.OpacityPct <= 0 || (p.Length <= 0 && p.DotSize <= 0)) throw new FormatException("主准星不可见，无法导入");
            if (p.Length <= 0) p.StyleIndex = 6;
            if (p.Name != "RX") p.ColorIndex = Overlay.Palette.Length;
            p.ClampFields();
            info = p.Name + "  ·  #" + p.Rgb.ToString("X6") + "  ·  " + p.OpacityPct + "%";
            return p;
        }
        catch (FormatException e) { info = e.Message; return null; }
    }

    internal const string CsExample = "cl_crosshairsize 2\r\ncl_crosshairthickness 0.5\r\ncl_crosshairgap -2\r\ncl_crosshairdot 1\r\ncl_crosshair_drawoutline 1\r\ncl_crosshaircolor 1";
    internal const string OwExample = "类型：圆环十字；颜色：绿色；粗细：1；准星长度：5；中央间隔：6；准点大小：2；不透明度：100%；轮廓不透明度：0%";

    static double Number(string text, double min, double max)
    {
        double value;
        if (!double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out value) || double.IsNaN(value) || value < min || value > max)
            throw new FormatException("准星参数无效或超出范围：" + text);
        return value;
    }

    static int OwColor(string value)
    {
        switch (value.TrimEnd('色'))
        {
            case "绿": case "green": return 0x00ff00;
            case "青": case "青绿": case "天蓝": case "cyan": case "aqua": return 0x00ffff;
            case "黄": case "yellow": return 0xffff00;
            case "白": case "white": return 0xffffff;
            case "黑": case "black": return 0;
            case "红": case "red": return 0xff0000;
            case "蓝": case "blue": return 0x0000ff;
            case "品红": case "洋红": case "magenta": return 0xff00ff;
            case "粉": case "粉红": case "pink": return 0xff69b4;
            case "紫": case "purple": return 0xa020f0;
            case "橙": case "orange": return 0xff8000;
        }
        if (Regex.IsMatch(value, @"^#[a-f0-9]{6}$")) return Convert.ToInt32(value.Substring(1), 16);
        throw new FormatException("无法识别颜色，可改用 #RRGGBB");
    }

    // 守望先锋的攻略通常给出逐项设置，支持中英文表格和单行键值对。
    static CrosshairPreset Overwatch(string code)
    {
        int style = -1, rgb = 0x00ff00, width = 1, len = -1, gap = 4, dot = -1;
        int alpha = 100, dotAlpha = 100, outline = 1, outlineAlpha = 0;
        int edgeColor = 0, pointColor = 0;
        foreach (string raw in Regex.Split(code.ToLowerInvariant(), @"[;；,，、\r\n]+"))
        {
            string row = raw.Trim(' ', '\t', '|', '-', '*', '•');
            if (row == "" || row == "ow" || row == "ow2" || row == "守望先锋" || row == "overwatch 2") continue;
            string[] pair = row.Split(new char[] { ':', '：', '=', '\t', '|' }, 2);
            if (pair.Length == 1)
            {
                Match m = Regex.Match(row, @"^([a-z\u4e00-\u9fff ]+)([0-9]+(?:\.[0-9]+)?[%％]?)$");
                if (!m.Success) throw new FormatException("请粘贴完整准星码，或按「守望示例」填写参数");
                pair = new string[] { m.Groups[1].Value, m.Groups[2].Value };
            }
            string key = pair[0].Trim().Replace(" ", "");
            string v = pair[1].Trim().Replace(" ", "");
            string pct = v.TrimEnd('%', '％');
            switch (key)
            {
                case "类型": case "准星类型": case "type": case "reticletype": case "crosshairtype":
                    if (style >= 0) throw new FormatException("请一次只复制一套准星参数");
                    switch (v)
                    {
                        case "十字": case "十字线": case "十字准星": case "crosshair": case "crosshairs": style = 0; break;
                        case "点": case "准点": case "圆点": case "dot": style = 6; break;
                        case "圆": case "圆形": case "圆圈": case "圆环": case "circle": style = 7; break;
                        case "圆环十字": case "圆形和十字线": case "圆圈和十字线": case "圆形+十字": case "circleandcrosshairs": case "circle+crosshairs": case "circleandcrosshair": style = 8; break;
                        default: throw new FormatException("目前支持十字、点、圆环和圆环十字");
                    }
                    break;
                case "颜色": case "color": case "colour": rgb = OwColor(v); break;
                case "粗细": case "厚度": case "线宽": case "thickness": width = Pixels(Number(v, 0, 100)); break;
                case "长度": case "准星长度": case "十字线长度": case "crosshairlength": case "length": len = Pixels(Number(v, 0, 100)); break;
                case "中央间隔": case "中心间距": case "中心间隔": case "中心间隙": case "间距": case "centergap": gap = Pixels(Number(v, 0, 100)); break;
                case "准点大小": case "中心点大小": case "点大小": case "圆点大小": case "dotsize": dot = Pixels(Number(v, 0, 100)); break;
                case "准点不透明度": case "中心点不透明度": case "点不透明度": case "圆点不透明度": case "dotopacity": dotAlpha = Pixels(Number(pct, 0, 100)); break;
                case "不透明度": case "opacity": alpha = Pixels(Number(pct, 0, 100)); break;
                case "轮廓不透明度": case "描边不透明度": case "outlineopacity": outlineAlpha = Pixels(Number(pct, 0, 100)); break;
                case "轮廓粗细": case "描边粗细": case "outlinethickness": outline = Pixels(Number(v, 0, 100)); break;
                case "outlinecolor": case "轮廓颜色": case "描边颜色": edgeColor = OwColor(v) + 1; break;
                case "dotcolor": case "准点颜色": case "中心点颜色": pointColor = OwColor(v) + 1; break;
                case "showaccuracy": case "scalewithresolution": case "outlineshift": case "rotation": case "dottype": case "reticledot":
                case "显示精度": case "精度显示": case "根据分辨率调整": case "轮廓偏移": case "旋转": case "准点类型": break;
                default: throw new FormatException("无法识别参数：" + pair[0]);
            }
        }
        if (style < 0 && len <= 0 && dot < 0) throw new FormatException("请提供准星类型、准星长度或准点大小");
        if (style < 0) style = len > 0 ? 0 : 6;
        if (dot < 0) dot = style == 6 ? 3 : 0;
        if (dotAlpha == 0) dot = 0;
        if (len < 0) len = 5;
        if (style == 8 && len == 0) style = 7;
        if (style == 7) { len = Math.Max(1, gap); gap = 0; }
        if (style == 6 || alpha == 0 || len == 0) { len = 0; alpha = dotAlpha; if (pointColor > 0) rgb = pointColor - 1; }
        return new CrosshairPreset { Name = "守望先锋", StyleIndex = style, Rgb = rgb, Thickness = width,
            Details = new CrossDetails { DotColor = pointColor, EdgeColor = edgeColor, EdgeOpacity = outlineAlpha,
                DotOpacity = dot > 0 && dotAlpha < alpha ? Math.Max(1, Pixels(100.0 * dotAlpha / alpha)) : 0 },
            Length = len, Gap = gap, DotSize = dot, OpacityPct = alpha, OutlineWidth = outlineAlpha > 0 ? outline : 0 };
    }

    static CrosshairPreset CsSettings(string code)
    {
        var fields = new Dictionary<string, double>();
        foreach (string row in code.ToLowerInvariant().Split(';', '\r', '\n'))
        {
            if (string.IsNullOrWhiteSpace(row)) continue;
            Match m = Regex.Match(row.Trim(), "^cl_crosshair([a-z0-9_]+)\\s+(?:\"([^\"]+)\"|(\\S+))$");
            if (!m.Success) throw new FormatException("请只复制 cl_crosshair 开头的准星设置");
            string key = m.Groups[1].Value, value = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
            fields[key] = value == "true" ? 1 : value == "false" ? 0 : Number(value, -100, 1000);
        }
        if (!fields.ContainsKey("size") && !fields.ContainsKey("dot"))
            throw new FormatException((fields.Count == 1 && fields.ContainsKey("thickness") ? "只识别到线宽。" : "缺少准星大小或中心点。")
                + "请一次粘贴整套参数，或点「CS 示例」。");
        Func<string, double, double> get = delegate(string key, double fallback) { double n; return fields.TryGetValue(key, out n) ? n : fallback; };
        int color = Pixels(get("color", 1)), width = Math.Max(1, Pixels(get("thickness", 1) * 2.25));
        int r = Pixels(get("color_r", 0)), g = Pixels(get("color_g", 255)), b = Pixels(get("color_b", 0));
        double alpha = get("usealpha", 1) == 0 ? 255 : get("alpha", 255);
        if (color < 0 || color > 5 || (r | g | b) < 0 || (r | g | b) > 255 || alpha < 0 || alpha > 255)
            throw new FormatException("CS 颜色或不透明度超出范围");
        return new CrosshairPreset { Name = "CS 配置", StyleIndex = get("_t", 0) == 1 ? 5 : 0,
            Rgb = color == 5 ? (r << 16) | (g << 8) | b : CsColors[color], Thickness = width,
            Length = Pixels(get("size", 0) * 2.25), Gap = Pixels(4 + get("gap", 0)), DotSize = get("dot", 0) == 1 ? width : 0,
            OutlineWidth = get("_drawoutline", 0) == 1 ? Pixels(get("_outlinethickness", 1)) : 0, OpacityPct = Pixels(alpha * 100 / 255) };
    }

    static CrosshairPreset CounterStrike(string code)
    {
        bool legacy = Regex.IsMatch(code, @"\ACSGO(?:-[A-Za-z0-9]{5}){5}\z|\ACSGO[A-Za-z0-9]{25}\z");
        if (!legacy && !(code.Length == 46 && code.StartsWith("CS", StringComparison.Ordinal)))
            throw new FormatException("格式不符，请检查是否复制了完整的准星码");
        string digits = legacy ? code.Substring(4).Replace("-", "") : code.Substring(2);
        byte[] b = new byte[legacy ? 18 : 32];
        for (int i = digits.Length - 1; i >= 0; --i)
        {
            int carry = Alphabet.IndexOf(digits[i]);
            if (carry < 0) throw new FormatException("CS 分享码含无效字符，注意大小写");
            for (int j = b.Length - 1; j >= 0; --j)
            {
                carry += b[j] * Alphabet.Length;
                b[j] = (byte)(carry & 255);
                carry >>= 8;
            }
            if (carry != 0) throw new FormatException("CS 分享码数值超出范围");
        }
        int sum = 0;
        for (int i = 1; i < b.Length; ++i) sum += b[i];
        if ((sum & 255) != b[0]) throw new FormatException("CS 准星码校验失败，请检查是否复制错码");
        int rgb, alpha, outline;
        double gap, length, thickness;
        bool dot, tee;
        if (legacy && b[1] == 1)
        {
            int index = b[10] & 7;
            rgb = index < 5 ? CsColors[index] : Rgb(b, 4);
            alpha = (b[13] & 64) == 0 ? 255 : b[7];
            dot = (b[13] & 16) != 0; tee = (b[13] & 128) != 0;
            outline = (b[10] & 8) == 0 ? 0 : (b[3] + 1) / 2;
            // 旧版为游戏单位，按 1080p 近似转换；负间距允许闭合。
            gap = 4 + unchecked((sbyte)b[2]) / 10.0;
            length = b[14] * 0.225;
            thickness = b[12] * 0.225;
        }
        else if (legacy && (b[1] == 3 || b[1] == 4))
        {
            rgb = Rgb(b, 3); alpha = b[6];
            dot = (b[2] & 64) != 0; tee = (b[2] & 128) != 0;
            outline = b[1] == 3 ? (b[2] >> 5) & 1 : (b[13] >> 4) & 3;
            gap = b[7]; length = b[8]; thickness = (b[12] >> 7) | ((b[13] & 15) << 1);
        }
        else if (!legacy && b[1] == 1 && (b[2] | b[3]) != 0)
        {
            rgb = Rgb(b, 5); alpha = b[8];
            dot = (b[4] & 64) != 0; tee = (b[4] & 128) != 0;
            outline = b[12] == 0 ? 0 : b[13] >> 6;
            gap = unchecked((short)(b[14] | (b[15] << 8))); length = b[16]; thickness = b[13] & 63;
        }
        else throw new FormatException("不支持的 CS 准星码版本");
        int width = Math.Max(1, Pixels(thickness));
        return new CrosshairPreset { Name = legacy ? "CSGO / CS2" : "CS2", Rgb = rgb, Thickness = width,
            Length = length > 0 ? Math.Max(1, Pixels(length)) : 0, Gap = Pixels(gap), DotSize = dot ? width : 0,
            OutlineWidth = outline, OpacityPct = Pixels(alpha * 100.0 / 255), StyleIndex = tee ? 5 : 0 };
    }

    static int Pixels(double n) { return (int)Math.Round(n, MidpointRounding.AwayFromZero); }
    static int Rgb(byte[] b, int i) { return (b[i] << 16) | (b[i + 1] << 8) | b[i + 2]; }

    static CrosshairPreset Valorant(string code)
    {
        string[] fields = code.Split(';');
        string section = "";
        var values = new Dictionary<string, double>();
        int custom = -1;
        for (int i = 1; i < fields.Length; i++)
        {
            string k = fields[i];
            if (k == "P" || k == "A" || k == "S") { section = k; continue; }
            if (++i >= fields.Length || !Regex.IsMatch(k, @"\A[01]?[a-z]\z")) throw new FormatException("无畏契约分享码不完整");
            string v = fields[i];
            if (k == "u" && Regex.IsMatch(v, @"\A[0-9A-Fa-f]{6}(?:[0-9A-Fa-f]{2})?\z"))
            {
                if (section == "P") custom = int.Parse(v.Substring(0, 6), NumberStyles.HexNumber);
                continue;
            }
            double number;
            if (!double.TryParse(v, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number)
                || double.IsNaN(number) || number < 0 || number > 1000) throw new FormatException("无畏契约准星参数无效");
            if (section == "P")
            {
                if (k == "u" || (k == "c" && number != Math.Floor(number))
                    || ((k == "a" || k == "o" || k == "0a" || k == "1a") && number > 1))
                    throw new FormatException("主准星参数超出范围");
                values[k] = number;
            }
        }
        bool recognized = false;
        foreach (string key in values.Keys)
            if (Regex.IsMatch(key, @"\A(?:[chtozdafsm]|[01][btloamfse])\z")) recognized = true;
        if (!recognized) throw new FormatException("找不到主准星（P）参数");
        Func<string, double, double> get = delegate(string k, double fallback) { double n; return values.TryGetValue(k, out n) ? n : fallback; };
        int color = Pixels(get("c", 0));
        if (color > 8 || (color == 8 && custom < 0)) throw new FormatException("主准星颜色无效");
        bool inner = get("0b", 1) != 0 && get("0a", 0.8) > 0 && get("0l", 6) > 0;
        bool outer = get("1b", 1) != 0 && get("1a", 0.35) > 0 && get("1l", 2) > 0;
        string line = inner ? "0" : "1";
        int dot = get("d", 0) > 0 && get("a", 1) > 0 ? Pixels(get("z", 2)) : 0;
        return new CrosshairPreset { Name = "无畏契约 · " + (inner ? "内线" : outer ? "外线" : "中心点"),
            Details = new CrossDetails { EdgeOpacity = get("h", 1) > 0 ? Pixels(100 * get("o", 0.5)) : 0,
                VerticalLength = get(line + "g", 0) == 1 ? Math.Min(40, Pixels(get(line + "v", 0))) : 0 },
            Rgb = color == 8 ? custom : ValColors[color], DotSize = dot,
            Length = inner || outer ? Pixels(get(line + "l", inner ? 6 : 2)) : 0,
            Gap = Pixels(get(line + "o", inner ? 3 : 10)), Thickness = Pixels(get(line + "t", 2)),
            OutlineWidth = get("h", 1) == 0 || get("o", 0.5) == 0 ? 0 : Pixels(get("t", 1)),
            OpacityPct = Pixels(100 * (inner || outer ? get(line + "a", inner ? 0.8 : 0.35) : get("a", 1))) };
    }
}
