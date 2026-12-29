using System;
using System.Collections.Generic;
using System.Text;

public class TimerChainNode
{
    public int TriggerMode = 0;   // 0=持续N秒, 1=时间区间, 2=此后一直
    public int StartSec = 90;
    public int EndSec = 0;
    public int DurationSec = 5;
    public int ColorIdx = -1;     // -1=不变, 0..6 对应 CountdownOverlay.TimerPalette
    public int FlashMode = 0;     // 0=不闪烁, 1=低频, 2=中频, 3=高频
    public string LabelText = "";

    public TimerChainNode Clone()
    {
        var n = new TimerChainNode();
        n.TriggerMode = TriggerMode;
        n.StartSec = StartSec;
        n.EndSec = EndSec;
        n.DurationSec = DurationSec;
        n.ColorIdx = ColorIdx;
        n.FlashMode = FlashMode;
        n.LabelText = LabelText ?? "";
        return n;
    }

    public int EffectiveStartSec()
    {
        if (TriggerMode == 1) return Math.Max(StartSec, EndSec);
        return Math.Max(0, StartSec);
    }

    public int EffectiveEndSec()
    {
        if (TriggerMode == 0)
            return Math.Max(0, StartSec - Math.Max(1, DurationSec) + 1);
        if (TriggerMode == 1)
            return Math.Max(0, Math.Min(StartSec, EndSec));
        return 0;
    }

    public bool IsActiveAt(int remSec)
    {
        if (remSec < 0) return false;
        int hi = EffectiveStartSec();
        int lo = EffectiveEndSec();
        return remSec >= lo && remSec <= hi;
    }

    public string FormatTimeRange()
    {
        if (TriggerMode == 0)
            return CountdownOverlay.FormatMmSs(StartSec) + " 起持续 " + Math.Max(1, DurationSec) + " 秒";
        if (TriggerMode == 1)
            return CountdownOverlay.FormatMmSs(EffectiveStartSec()) + " ~ " + CountdownOverlay.FormatMmSs(EffectiveEndSec());
        return CountdownOverlay.FormatMmSs(StartSec) + " 以后";
    }

    public string FormatEffects()
    {
        var parts = new List<string>();
        if (ColorIdx >= 0 && ColorIdx < CountdownOverlay.TimerColorNames.Length)
            parts.Add("变色[" + CountdownOverlay.TimerColorNames[ColorIdx] + "]");
        if (FlashMode == 1) parts.Add("低频闪烁");
        else if (FlashMode == 2) parts.Add("中频闪烁");
        else if (FlashMode == 3) parts.Add("高频闪烁");
        if (!string.IsNullOrEmpty(LabelText))
            parts.Add("标注“" + LabelText + "”");
        return parts.Count > 0 ? string.Join(" + ", parts.ToArray()) : "无动作";
    }

    public static int CompareNodes(TimerChainNode a, TimerChainNode b)
    {
        int c = b.EffectiveStartSec().CompareTo(a.EffectiveStartSec());
        if (c != 0) return c;
        return b.EffectiveEndSec().CompareTo(a.EffectiveEndSec());
    }
}

public class TimerChainPreset
{
    public string Name = "新方案";
    public int TotalSec = 1080;
    public List<TimerChainNode> Nodes = new List<TimerChainNode>();

    public TimerChainPreset Clone()
    {
        var p = new TimerChainPreset();
        p.Name = Name;
        p.TotalSec = TotalSec;
        for (int i = 0; i < Nodes.Count; i++) p.Nodes.Add(Nodes[i].Clone());
        return p;
    }

    public static TimerChainNode MakeNode(int mode, int startSec, int endSec, int durSec, int colorIdx, int flashMode, string label)
    {
        var n = new TimerChainNode();
        n.TriggerMode = mode;
        n.StartSec = startSec;
        n.EndSec = endSec;
        n.DurationSec = durSec;
        n.ColorIdx = colorIdx;
        n.FlashMode = flashMode;
        n.LabelText = label ?? "";
        return n;
    }

    static List<TimerChainNode> CreateDefaultAnnotatedNodes()
    {
        var nodes = new List<TimerChainNode>();
        nodes.Add(MakeNode(0, 930, 0, 5, -1, 0, "15:00 轻收开门"));
        nodes.Add(MakeNode(0, 880, 0, 5, -1, 0, "14:30到13:30间 刷支援"));
        nodes.Add(MakeNode(0, 690, 0, 5, -1, 0, "11:00左右 刷支援"));
        nodes.Add(MakeNode(0, 690, 0, 5, -1, 0, "11:20 事件②"));
        nodes.Add(MakeNode(0, 665, 0, 5, -1, 0, "轻收即将放毒倒计时"));
        nodes.Add(MakeNode(1, 630, 595, 5, -1, 1, ""));
        nodes.Add(MakeNode(0, 500, 0, 5, -1, 0, "7:50 事件③"));
        nodes.Add(MakeNode(0, 470, 0, 5, -1, 0, "7:15左右 刷支援"));
        nodes.Add(MakeNode(0, 210, 0, 5, -1, 0, "3:10 紧急疏散"));
        nodes.Add(MakeNode(1, 190, 120, 5, 5, 1, ""));
        nodes.Add(MakeNode(0, 150, 0, 5, -1, 0, "2:00 核弹激活倒计时"));
        nodes.Add(MakeNode(1, 120, 0, 5, 5, 2, ""));
        nodes.Add(MakeNode(1, 20, 0, 5, 5, 3, ""));
        return nodes;
    }

    public static List<TimerChainPreset> CreateDefaultPresets()
    {
        var list = new List<TimerChainPreset>();

        var pStd = new TimerChainPreset();
        pStd.Name = "标准对局";
        pStd.TotalSec = 1080;
        list.Add(pStd);

        var pAnnot = new TimerChainPreset();
        pAnnot.Name = "标准对局(带标注)";
        pAnnot.TotalSec = 1080;
        pAnnot.Nodes.AddRange(CreateDefaultAnnotatedNodes());
        list.Add(pAnnot);

        return list;
    }

    static string CanonicalSortedNodes(List<TimerChainNode> nodes)
    {
        if (nodes == null || nodes.Count == 0) return "";
        var copy = new List<TimerChainNode>(nodes.Count);
        for (int i = 0; i < nodes.Count; i++) copy.Add(nodes[i]);
        copy.Sort(TimerChainNode.CompareNodes);
        return SerializeNodes(copy);
    }

    public static bool MigrateLegacyDefaultAnnotatedPreset(List<TimerChainPreset> presets, List<TimerChainNode> customNodes)
    {
        var legacyNodes = new List<TimerChainNode>();
        legacyNodes.Add(MakeNode(0, 1050, 0, 5, -1, 0, "17:00 事件①"));
        legacyNodes.AddRange(CreateDefaultAnnotatedNodes());
        string legacyKey = CanonicalSortedNodes(legacyNodes);

        bool changed = false;
        if (presets != null)
        {
            for (int i = 0; i < presets.Count; i++)
            {
                TimerChainPreset p = presets[i];
                if (p == null || p.Name != "标准对局(带标注)" || p.TotalSec != 1080) continue;
                if (p.Nodes != null && p.Nodes.Count == 14 && CanonicalSortedNodes(p.Nodes) == legacyKey)
                {
                    p.Nodes = CreateDefaultAnnotatedNodes();
                    changed = true;
                }
            }
        }
        if (customNodes != null && customNodes.Count == 14 && CanonicalSortedNodes(customNodes) == legacyKey)
        {
            customNodes.Clear();
            customNodes.AddRange(CreateDefaultAnnotatedNodes());
            changed = true;
        }
        return changed;
    }

    public static void EvaluateTimeline(List<TimerChainNode> nodes, int remSec, int defaultColorIdx,
        out int outColorIdx, out int outFlashMode, out string outLabel)
    {
        int defC = ((defaultColorIdx % CountdownOverlay.TimerPalette.Length) + CountdownOverlay.TimerPalette.Length) % CountdownOverlay.TimerPalette.Length;
        outColorIdx = defC;
        outFlashMode = 0;
        outLabel = "";
        if (nodes == null || nodes.Count == 0) return;

        int labelStart = -1;
        var sorted = new List<TimerChainNode>(nodes);
        sorted.Sort(TimerChainNode.CompareNodes);
        for (int i = 0; i < sorted.Count; i++)
        {
            TimerChainNode n = sorted[i];
            if (!n.IsActiveAt(remSec)) continue;
            if (n.ColorIdx >= 0 && n.ColorIdx < CountdownOverlay.TimerPalette.Length)
                outColorIdx = n.ColorIdx;
            if (n.FlashMode > 0)
                outFlashMode = n.FlashMode;
            if (!string.IsNullOrEmpty(n.LabelText))
            {
                int start = n.EffectiveStartSec();
                outLabel = start == labelStart ? CombineLabels(outLabel, n.LabelText) : n.LabelText;
                labelStart = start;
            }
        }
    }

    /// <summary>查找剩余时间小于 remSec、即将触发的下一条带文字标注的事件。</summary>
    public static TimerChainNode FindNextUpcomingNode(List<TimerChainNode> nodes, int remSec)
    {
        if (nodes == null || nodes.Count == 0) return null;
        TimerChainNode best = null;
        int bestStart = -1;
        for (int i = 0; i < nodes.Count; i++)
        {
            TimerChainNode n = nodes[i];
            if (n == null || string.IsNullOrEmpty(n.LabelText)) continue;
            int st = n.EffectiveStartSec();
            if (st < remSec && st > bestStart)
            {
                bestStart = st;
                best = n;
            }
            else if (st == bestStart && best != null)
            {
                if (best.LabelText == n.LabelText) continue;
                best = best.Clone();
                best.LabelText = CombineLabels(best.LabelText, n.LabelText);
            }
        }
        return best;
    }

    static string CombineLabels(string first, string second)
    {
        return first == second ? first : first + " · " + second;
    }

    static string ToB64(string s)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? ""));
    }

    static string FromB64(string b64)
    {
        if (string.IsNullOrEmpty(b64)) return "";
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(b64)); }
        catch { return ""; }
    }

    public static string SerializeNodes(List<TimerChainNode> nodes)
    {
        if (nodes == null || nodes.Count == 0) return "";
        var arr = new string[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            TimerChainNode n = nodes[i];
            arr[i] = n.TriggerMode + "," + n.StartSec + "," + n.EndSec + ","
                + n.DurationSec + "," + n.ColorIdx + "," + n.FlashMode + "," + ToB64(n.LabelText);
        }
        return string.Join(";", arr);
    }

    public static List<TimerChainNode> DeserializeNodes(string raw)
    {
        var list = new List<TimerChainNode>();
        if (string.IsNullOrEmpty(raw)) return list;
        string[] parts = raw.Split(';');
        for (int i = 0; i < parts.Length; i++)
        {
            string item = parts[i].Trim();
            if (item.Length == 0) continue;
            string[] f = item.Split(',');
            if (f.Length < 6) continue;
            int mode, st, en, dur, col, fl;
            if (!int.TryParse(f[0], out mode) || !int.TryParse(f[1], out st) || !int.TryParse(f[2], out en)
                || !int.TryParse(f[3], out dur) || !int.TryParse(f[4], out col) || !int.TryParse(f[5], out fl))
                continue;
            var n = new TimerChainNode();
            n.TriggerMode = Math.Max(0, Math.Min(2, mode));
            n.StartSec = Math.Max(0, Math.Min(10859, st));
            n.EndSec = Math.Max(0, Math.Min(10859, en));
            n.DurationSec = Math.Max(1, Math.Min(3600, dur));
            n.ColorIdx = (col >= -1 && col < CountdownOverlay.TimerPalette.Length) ? col : -1;
            n.FlashMode = Math.Max(0, Math.Min(3, fl));
            n.LabelText = f.Length >= 7 ? FromB64(f[6]) : "";
            list.Add(n);
        }
        list.Sort(TimerChainNode.CompareNodes);
        return list;
    }

    public static string SerializePresets(List<TimerChainPreset> presets)
    {
        if (presets == null || presets.Count == 0) return "";
        var arr = new string[presets.Count];
        for (int i = 0; i < presets.Count; i++)
        {
            TimerChainPreset p = presets[i];
            arr[i] = ToB64(p.Name) + ":" + p.TotalSec + ":" + SerializeNodes(p.Nodes);
        }
        return string.Join("|", arr);
    }

    public static List<TimerChainPreset> DeserializePresets(string raw)
    {
        var list = new List<TimerChainPreset>();
        if (string.IsNullOrEmpty(raw)) return list;
        string[] parts = raw.Split('|');
        for (int i = 0; i < parts.Length; i++)
        {
            string one = parts[i].Trim();
            if (one.Length == 0) continue;
            int c1 = one.IndexOf(':');
            if (c1 <= 0) continue;
            int c2 = one.IndexOf(':', c1 + 1);
            if (c2 <= c1) continue;
            string nm = FromB64(one.Substring(0, c1));
            int tot;
            if (!int.TryParse(one.Substring(c1 + 1, c2 - c1 - 1), out tot) || tot <= 0) continue;
            var p = new TimerChainPreset();
            p.Name = string.IsNullOrEmpty(nm) ? "未命名方案" : nm;
            p.TotalSec = Math.Max(1, Math.Min(10859, tot));
            p.Nodes = DeserializeNodes(one.Substring(c2 + 1));
            list.Add(p);
        }
        return list;
    }
}
