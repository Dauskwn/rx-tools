using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

public class KeyMacroItem
{
    public const int ModeToggleHold = 0;
    public const int ModeToggleRepeat = 1;
    public const int ModeTapOnce = 2;

    public string Name;
    public bool Enabled;
    public int TriggerVk;
    public int TriggerMod;
    public int Mode;
    public List<int> TargetVks;
    public int IntervalMs;
    public bool StopOnOpposite;

    public KeyMacroItem()
    {
        Name = "";
        Enabled = true;
        TriggerVk = 0;
        TriggerMod = 0;
        Mode = ModeToggleHold;
        TargetVks = new List<int>();
        IntervalMs = 150;
        StopOnOpposite = true;
    }

    public KeyMacroItem Clone()
    {
        var copy = new KeyMacroItem();
        copy.Name = Name ?? "";
        copy.Enabled = Enabled;
        copy.TriggerVk = TriggerVk;
        copy.TriggerMod = TriggerMod;
        copy.Mode = Mode;
        copy.TargetVks = (TargetVks != null) ? new List<int>(TargetVks) : new List<int>();
        copy.IntervalMs = ClampInterval(IntervalMs);
        copy.StopOnOpposite = StopOnOpposite;
        return copy;
    }

    public bool ContainsTargetVk(int vk)
    {
        if (TargetVks == null) return false;
        int norm = NormalizeTargetVk(vk);
        for (int i = 0; i < TargetVks.Count; i++)
        {
            if (NormalizeTargetVk(TargetVks[i]) == norm) return true;
        }
        return false;
    }

    public static int ClampInterval(int ms)
    {
        if (ms < 50) return 50;
        if (ms > 5000) return 5000;
        return ms;
    }

    public static int NormalizeTargetVk(int vk)
    {
        if (vk == 0x10) return 0xA0; // VK_SHIFT -> VK_LSHIFT
        if (vk == 0x11) return 0xA2; // VK_CONTROL -> VK_LCONTROL
        if (vk == 0x12) return 0xA4; // VK_MENU -> VK_LMENU
        return vk;
    }

    public static List<KeyMacroItem> CreateDefaultMacros()
    {
        var list = new List<KeyMacroItem>();

        var sprint = new KeyMacroItem();
        sprint.Name = "自动奔跑";
        sprint.Enabled = true;
        sprint.TriggerVk = 0xBB; // =
        sprint.TriggerMod = 0;
        sprint.Mode = ModeToggleHold;
        sprint.TargetVks.Add(0x57); // W
        sprint.TargetVks.Add(0xA0); // LShift
        sprint.IntervalMs = 150;
        sprint.StopOnOpposite = true;
        list.Add(sprint);

        var walk = new KeyMacroItem();
        walk.Name = "自动前进（步行）";
        walk.Enabled = false;
        walk.TriggerVk = 0xBD; // -
        walk.TriggerMod = 0;
        walk.Mode = ModeToggleHold;
        walk.TargetVks.Add(0x57); // W
        walk.IntervalMs = 150;
        walk.StopOnOpposite = true;
        list.Add(walk);

        return list;
    }

    public static string ModeDisplayName(int mode)
    {
        if (mode == ModeToggleRepeat) return "切换连发";
        if (mode == ModeTapOnce) return "瞬时组合";
        return "切换按住";
    }

    public static string FormatVkName(int vk)
    {
        switch (vk)
        {
            case 0: return "未设置";
            case 0x10:
            case 0xA0: return "Shift";
            case 0xA1: return "RShift";
            case 0x11:
            case 0xA2: return "Ctrl";
            case 0xA3: return "RCtrl";
            case 0x12:
            case 0xA4: return "Alt";
            case 0xA5: return "RAlt";
            case 0x20: return "Space";
            case 0x09: return "Tab";
            case 0x0D: return "Enter";
            case 0x08: return "Back";
            case 0x14: return "CapsLock";
            case 0x26: return "Up";
            case 0x28: return "Down";
            case 0x25: return "Left";
            case 0x27: return "Right";
            case 0x30: return "0"; case 0x31: return "1"; case 0x32: return "2";
            case 0x33: return "3"; case 0x34: return "4"; case 0x35: return "5";
            case 0x36: return "6"; case 0x37: return "7"; case 0x38: return "8";
            case 0x39: return "9";
            case 0xC0: return "`";
            case 0xBD: return "-";
            case 0xBB: return "=";
            case 0xDB: return "[";
            case 0xDD: return "]";
            case 0xDC: return "\\";
            case 0xBA: return ";";
            case 0xDE: return "'";
            case 0xBC: return ",";
            case 0xBE: return ".";
            case 0xBF: return "/";
        }
        try { return ((Keys)vk).ToString(); }
        catch { return "VK" + vk; }
    }

    public static string FormatTrigger(int vk, int mod)
    {
        if (vk <= 0) return "未设置";
        var sb = new StringBuilder();
        if ((mod & 0x0002) != 0) sb.Append("Ctrl+");
        if ((mod & 0x0001) != 0) sb.Append("Alt+");
        if ((mod & 0x0004) != 0) sb.Append("Shift+");
        sb.Append(FormatVkName(vk));
        return sb.ToString();
    }

    public static string FormatCombo(List<int> vks)
    {
        if (vks == null || vks.Count == 0) return "未设置";
        var parts = new List<string>();
        for (int i = 0; i < vks.Count; i++)
        {
            if (vks[i] > 0) parts.Add(FormatVkName(vks[i]));
        }
        return parts.Count == 0 ? "未设置" : string.Join(" + ", parts.ToArray());
    }

    public static bool MatchesTrigger(
        int triggerVk, int triggerMod,
        bool vkDown, bool ctrlDown, bool altDown, bool shiftDown,
        bool heldCtrl, bool heldAlt, bool heldShift)
    {
        if (triggerVk <= 0 || !vkDown) return false;
        bool wantCtrl = (triggerMod & 0x0002) != 0;
        bool wantAlt = (triggerMod & 0x0001) != 0;
        bool wantShift = (triggerMod & 0x0004) != 0;

        if (wantCtrl) { if (!ctrlDown) return false; }
        else if (ctrlDown && !heldCtrl) return false;

        if (wantAlt) { if (!altDown) return false; }
        else if (altDown && !heldAlt) return false;

        if (wantShift) { if (!shiftDown) return false; }
        else if (shiftDown && !heldShift) return false;

        return true;
    }

    static string EscField(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '%' || c == ';' || c == '|' || c == ',' || c == '\r' || c == '\n')
                sb.Append('%').Append(((int)c).ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            else
                sb.Append(c);
        }
        return sb.ToString();
    }

    static string UnescField(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '%' && i + 2 < s.Length)
            {
                int code;
                if (int.TryParse(s.Substring(i + 1, 2), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out code))
                {
                    sb.Append((char)code);
                    i += 2;
                    continue;
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    public static string SerializeList(List<KeyMacroItem> list)
    {
        if (list == null || list.Count == 0) return "";
        var items = new List<string>();
        for (int i = 0; i < list.Count; i++)
        {
            KeyMacroItem m = list[i];
            if (m == null) continue;
            var vkStrs = new List<string>();
            if (m.TargetVks != null)
            {
                for (int j = 0; j < m.TargetVks.Count; j++)
                {
                    int tv = NormalizeTargetVk(m.TargetVks[j]);
                    if (tv > 0 && tv <= 255) vkStrs.Add(tv.ToString());
                }
            }
            string rec = EscField(m.Name)
                + "|" + (m.Enabled ? "1" : "0")
                + "|" + m.TriggerVk
                + "|" + m.TriggerMod
                + "|" + m.Mode
                + "|" + string.Join(",", vkStrs.ToArray())
                + "|" + ClampInterval(m.IntervalMs)
                + "|" + (m.StopOnOpposite ? "1" : "0");
            items.Add(rec);
        }
        return string.Join(";", items.ToArray());
    }

    public static List<KeyMacroItem> DeserializeList(string raw)
    {
        var list = new List<KeyMacroItem>();
        if (string.IsNullOrEmpty(raw)) return list;
        string[] segs = raw.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < segs.Length; i++)
        {
            string[] parts = segs[i].Split('|');
            if (parts.Length < 6) continue;
            int tvk, tmod, mode;
            if (!int.TryParse(parts[2], out tvk) || tvk <= 0 || tvk > 255) continue;
            if (!int.TryParse(parts[3], out tmod)) tmod = 0;
            if (!int.TryParse(parts[4], out mode) || mode < 0 || mode > 2) mode = ModeToggleHold;

            var m = new KeyMacroItem();
            m.Name = UnescField(parts[0]);
            if (string.IsNullOrEmpty(m.Name)) m.Name = "规则" + (list.Count + 1);
            m.Enabled = (parts[1] == "1");
            m.TriggerVk = tvk;
            m.TriggerMod = (tmod & 0x0007);
            m.Mode = mode;

            string[] targets = parts[5].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int j = 0; j < targets.Length && m.TargetVks.Count < 8; j++)
            {
                int kv;
                if (int.TryParse(targets[j], out kv) && kv > 0 && kv <= 255)
                {
                    kv = NormalizeTargetVk(kv);
                    if (!m.TargetVks.Contains(kv)) m.TargetVks.Add(kv);
                }
            }
            if (m.TargetVks.Count == 0) continue;

            int iv = 150;
            if (parts.Length > 6 && int.TryParse(parts[6], out iv))
                m.IntervalMs = ClampInterval(iv);
            else
                m.IntervalMs = 150;

            m.StopOnOpposite = (parts.Length > 7) ? (parts[7] != "0") : true;
            list.Add(m);
        }
        return list;
    }
}

public partial class MainForm
{
    List<KeyMacroItem> keyMacros = KeyMacroItem.CreateDefaultMacros();
    bool macrosEnabled = true;
    bool macrosGameOnly = true;
    bool[] prevMacroDown = new bool[0];
    bool[] macroActive = new bool[0];
    DateTime[] macroLastRepeat = new DateTime[0];
    readonly HashSet<int> macroHeldVks = new HashSet<int>();
    bool prevOppositeSDown = false;
    // 点按和持续按住共用一份已按下集合，由 UI 线程统一释放。
    readonly Queue<KeyValuePair<KeyMacroItem,int>> macroTapQueue = new Queue<KeyValuePair<KeyMacroItem,int>>();
    System.Windows.Forms.Timer macroTapTimer;
    KeyMacroItem currentTap;

    Panel pMacroPanel;
    int macroTopOffset = 50;
    CheckBox chkMacrosEnabled, chkMacrosGameOnly;
    Label lblMacroStatus, lblMacroHint;
    Button btnMacroStopAll, btnMacroAdd, btnMacroEdit, btnMacroDel, btnMacroReset;
    BufferedListView lvMacros;
    bool suppressMacroCheckEvent = false;
    bool macroWaitingGame;
    readonly HashSet<int> macroConflicts = new HashSet<int>();

    static string TriggerConflict(int vk, int mod, List<KeyMacroItem> rules, int skip, int[] keys, int[] mods)
    {
        if (IsReservedHotkey(vk, mod)) return "热键总开关";
        for (int i = 0; i < keys.Length; i++)
            if (keys[i] == vk && mods[i] == mod) return "工具箱热键「" + HKFunc[i] + "」";
        for (int i = 0; i < rules.Count; i++)
        {
            KeyMacroItem other = rules[i];
            if (i != skip && other != null && other.Enabled && other.TriggerVk == vk && other.TriggerMod == mod)
                return "规则「" + other.Name + "」";
        }
        return "";
    }

    string MacroBindingConflict(int vk, int mod, int skip)
    {
        string conflict = TriggerConflict(vk, mod, keyMacros, skip, hkVk, hkMod);
        if (conflict.Length != 0) return conflict;
        if (IsFilterBinding(vk, mod)) return "画面滤镜快捷键";
        return CardConflict(vk, mod, null);
    }

    string MacroConflictAt(int idx)
    {
        var m = keyMacros[idx];
        if (m.Mode == KeyMacroItem.ModeToggleHold && m.ContainsTargetVk(m.TriggerVk)) return "本规则的按住组合";
        return MacroBindingConflict(m.TriggerVk, m.TriggerMod, idx);
    }

    bool CanEnableMacro(int idx)
    {
        string reason = MacroConflictAt(idx);
        if (reason.Length == 0) return true;
        if (toast != null) toast.ShowText("触发键已被" + reason + "占用，请修改后再启用");
        return false;
    }

    void EnsureMacroRuntimeArrays()
    {
        int n = (keyMacros == null) ? 0 : keyMacros.Count;
        if (prevMacroDown.Length != n) prevMacroDown = new bool[n];
        if (macroActive.Length != n) macroActive = new bool[n];
        if (macroLastRepeat.Length != n) macroLastRepeat = new DateTime[n];
    }

    bool HasAnyActiveMacro()
    {
        for (int i = 0; i < macroActive.Length; i++)
            if (macroActive[i]) return true;
        return macroHeldVks.Count > 0 || currentTap != null || macroTapQueue.Count > 0;
    }

    bool IsGameForegroundProcess()
    {
        try
        {
            string fp = Native.ForegroundProcess();
            return Native.IsGmodProcess(fp);
        }
        catch { return false; }
    }

    bool IsMacroTickHighFreqNeeded()
    {
        if (!macrosEnabled || hotkeysOff || capturingKey) return false;
        if (HasAnyActiveMacro()) return true;
        if (keyMacros == null || keyMacros.Count == 0) return false;
        bool hasEnabled = false;
        for (int i = 0; i < keyMacros.Count; i++)
        {
            if (keyMacros[i] != null && keyMacros[i].Enabled && keyMacros[i].TriggerVk > 0)
            {
                hasEnabled = true;
                break;
            }
        }
        if (!hasEnabled) return false;
        if (!macrosGameOnly) return true;
        return IsGameForegroundProcess();
    }

    void SyncMacroHeldKeys()
    {
        var desired = new HashSet<int>();
        if (keyMacros != null && !isClosing && !hotkeysOff && macrosEnabled)
        {
            EnsureMacroRuntimeArrays();
            for (int i = 0; i < keyMacros.Count; i++)
            {
                KeyMacroItem m = keyMacros[i];
                if (m == null || !m.Enabled || !macroActive[i] || m.Mode != KeyMacroItem.ModeToggleHold) continue;
                if (m.TargetVks == null) continue;
                for (int j = 0; j < m.TargetVks.Count; j++)
                {
                    int tv = KeyMacroItem.NormalizeTargetVk(m.TargetVks[j]);
                    if (tv > 0 && tv <= 255) desired.Add(tv);
                }
            }
        }

        if (currentTap != null && !isClosing && !hotkeysOff && macrosEnabled)
            AddTapTargets(desired, currentTap);
        var toRelease = new List<int>();
        foreach (int vk in macroHeldVks)
        {
            if (!desired.Contains(vk)) toRelease.Add(vk);
        }
        for (int i = toRelease.Count - 1; i >= 0; i--)
        {
            try { Native.KeyUp(toRelease[i]); } catch { }
            macroHeldVks.Remove(toRelease[i]);
        }

        foreach (int vk in desired)
        {
            if (!macroHeldVks.Contains(vk))
            {
                try { Native.KeyDown(vk); } catch { }
                macroHeldVks.Add(vk);
            }
        }
    }

    void ReleaseAllActiveMacros(string reason)
    {
        bool hadActive = HasAnyActiveMacro();
        if (macroTapTimer != null) macroTapTimer.Stop();
        currentTap = null;
        macroTapQueue.Clear();
        for (int i = 0; i < macroActive.Length; i++) macroActive[i] = false;
        for (int i = 0; i < prevMacroDown.Length; i++) prevMacroDown[i] = false;
        prevOppositeSDown = false;

        if (macroHeldVks.Count > 0)
        {
            var rel = new List<int>(macroHeldVks);
            macroHeldVks.Clear();
            for (int i = rel.Count - 1; i >= 0; i--)
            {
                try { Native.KeyUp(rel[i]); } catch { }
            }
        }
        if (hadActive)
        {
            Native.Log("macros released: " + (reason ?? ""));
            if (!isClosing) RefreshMacroListUi();
        }
    }

    static void AddTapTargets(HashSet<int> desired, KeyMacroItem tap)
    {
        foreach (int key in tap.TargetVks)
        {
            int vk = KeyMacroItem.NormalizeTargetVk(key);
            if (vk > 0 && vk <= 255) desired.Add(vk);
        }
    }

    static bool TapModifiersDown(int mods, bool ctrl, bool alt, bool shift)
    {
        return ((mods & 2) != 0 && ctrl) || ((mods & 1) != 0 && alt) || ((mods & 4) != 0 && shift);
    }

    void EnqueueMacroTap(KeyMacroItem m)
    {
        if (macroTapQueue.Count >= 16) return;
        if (m.Mode == KeyMacroItem.ModeToggleRepeat)
            foreach (var item in macroTapQueue) if (item.Key == m) return;
        macroTapQueue.Enqueue(new KeyValuePair<KeyMacroItem,int>(m,Environment.TickCount));
    }

    void StartNextMacroTap()
    {
        if (currentTap != null || macroTapQueue.Count == 0) return;
        if (isClosing || capturingKey || hotkeysOff || !macrosEnabled || (macrosGameOnly && !IsGameForegroundProcess()))
        {
            ReleaseAllActiveMacros("cancel-tap");
            return;
        }
        while (macroTapQueue.Count > 0)
        {
            var request = macroTapQueue.Peek();
            var m = request.Key;
            int index = keyMacros.IndexOf(m);
            if (!m.Enabled || index < 0 || macroConflicts.Contains(index)
                || (m.Mode == KeyMacroItem.ModeToggleRepeat && !macroActive[index])
                || unchecked(Environment.TickCount - request.Value) > 500)
            {
                macroTapQueue.Dequeue();
                continue;
            }
            if (m.TriggerMod != 0 && TapModifiersDown(m.TriggerMod, Native.Down(0x11), Native.Down(0x12), Native.Down(0x10))) return;
            if (macroTapTimer == null)
            {
                macroTapTimer = new System.Windows.Forms.Timer(uiComponents) { Interval = 25 };
                macroTapTimer.Tick += delegate {
                    macroTapTimer.Stop();
                    currentTap = null;
                    SyncMacroHeldKeys();
                    StartNextMacroTap();
                };
            }
            currentTap = macroTapQueue.Dequeue().Key;
            SyncMacroHeldKeys();
            macroTapTimer.Start();
            return;
        }
    }

    void TickKeyMacros()
    {
        EnsureMacroRuntimeArrays();
        if (capturingKey || hotkeysOff || !macrosEnabled || keyMacros == null || keyMacros.Count == 0)
        {
            if (HasAnyActiveMacro()) ReleaseAllActiveMacros("disabled");
            return;
        }

        bool allowFg = !macrosGameOnly || IsGameForegroundProcess();
        if (activeNavKey == "macros" && macroWaitingGame == allowFg) RefreshMacroListUi();
        if (!allowFg)
        {
            if (HasAnyActiveMacro()) ReleaseAllActiveMacros("leave-game");
            for (int i = 0; i < prevMacroDown.Length; i++) prevMacroDown[i] = false;
            prevOppositeSDown = false;
            return;
        }

        // 若正在按住 W 自动奔跑/前进且用户按下 S（非宏自身按住 S），自动安全解除
        bool needOppCheck = false;
        bool holdingOwnS = macroHeldVks.Contains(0x53);
        if (!holdingOwnS)
        {
            for (int i = 0; i < keyMacros.Count; i++)
            {
                KeyMacroItem m = keyMacros[i];
                if (m != null && macroActive[i] && m.Mode == KeyMacroItem.ModeToggleHold && m.StopOnOpposite && m.ContainsTargetVk(0x57))
                {
                    needOppCheck = true;
                    break;
                }
            }
        }
        if (needOppCheck)
        {
            bool sDown = Native.Down(0x53);
            if (sDown && !prevOppositeSDown)
            {
                string stoppedName = "";
                for (int i = 0; i < keyMacros.Count; i++)
                {
                    KeyMacroItem m = keyMacros[i];
                    if (m != null && macroActive[i] && m.Mode == KeyMacroItem.ModeToggleHold && m.StopOnOpposite && m.ContainsTargetVk(0x57))
                    {
                        macroActive[i] = false;
                        if (stoppedName.Length == 0) stoppedName = m.Name;
                    }
                }
                SyncMacroHeldKeys();
                RefreshMacroListUi();
                if (toast != null && stoppedName.Length > 0)
                    toast.ShowText("已停止：" + stoppedName);
            }
            prevOppositeSDown = sDown;
        }
        else
        {
            prevOppositeSDown = false;
        }

        bool heldShift = macroHeldVks.Contains(0x10) || macroHeldVks.Contains(0xA0) || macroHeldVks.Contains(0xA1);
        bool heldCtrl = macroHeldVks.Contains(0x11) || macroHeldVks.Contains(0xA2) || macroHeldVks.Contains(0xA3);
        bool heldAlt = macroHeldVks.Contains(0x12) || macroHeldVks.Contains(0xA4) || macroHeldVks.Contains(0xA5);

        bool ctrlDown = Native.Down(0x11);
        bool altDown = Native.Down(0x12);
        bool shiftDown = Native.Down(0x10);
        DateTime now = DateTime.Now;
        bool changed = false;

        for (int i = 0; i < keyMacros.Count; i++)
        {
            KeyMacroItem m = keyMacros[i];
            if (m == null || !m.Enabled || macroConflicts.Contains(i) || m.TriggerVk <= 0 || m.TargetVks == null || m.TargetVks.Count == 0)
            {
                prevMacroDown[i] = false;
                if (macroActive[i])
                {
                    macroActive[i] = false;
                    changed = true;
                }
                continue;
            }

            if (currentTap != null && currentTap.ContainsTargetVk(m.TriggerVk)) continue;
            bool downNow = KeyMacroItem.MatchesTrigger(
                m.TriggerVk, m.TriggerMod,
                Native.Down(m.TriggerVk), ctrlDown, altDown, shiftDown,
                heldCtrl, heldAlt, heldShift);

            if (downNow && !prevMacroDown[i])
            {
                prevMacroDown[i] = true;
                if (m.Mode == KeyMacroItem.ModeToggleHold)
                {
                    macroActive[i] = !macroActive[i];
                    SyncMacroHeldKeys();
                    heldShift = macroHeldVks.Contains(0x10) || macroHeldVks.Contains(0xA0) || macroHeldVks.Contains(0xA1);
                    heldCtrl = macroHeldVks.Contains(0x11) || macroHeldVks.Contains(0xA2) || macroHeldVks.Contains(0xA3);
                    heldAlt = macroHeldVks.Contains(0x12) || macroHeldVks.Contains(0xA4) || macroHeldVks.Contains(0xA5);
                    changed = true;
                    if (toast != null)
                        toast.ShowText((macroActive[i] ? "已开启：" : "已停止：") + m.Name + "（" + KeyMacroItem.FormatCombo(m.TargetVks) + "）");
                }
                else if (m.Mode == KeyMacroItem.ModeToggleRepeat)
                {
                    macroActive[i] = !macroActive[i];
                    macroLastRepeat[i] = now;
                    changed = true;
                    if (macroActive[i]) EnqueueMacroTap(m);
                    if (toast != null)
                        toast.ShowText((macroActive[i] ? "连发中：" : "已停止连发：") + m.Name);
                }
                else
                {
                    EnqueueMacroTap(m);
                    if (toast != null)
                        toast.ShowText("已触发：" + m.Name + "（" + KeyMacroItem.FormatCombo(m.TargetVks) + "）");
                }
            }
            else if (!downNow)
            {
                prevMacroDown[i] = false;
            }

            if (m.Mode == KeyMacroItem.ModeToggleRepeat && macroActive[i])
            {
                int iv = KeyMacroItem.ClampInterval(m.IntervalMs);
                if ((now - macroLastRepeat[i]).TotalMilliseconds >= iv)
                {
                    macroLastRepeat[i] = now;
                    EnqueueMacroTap(m);
                }
            }
        }

        StartNextMacroTap();
        if (changed) RefreshMacroListUi();
    }

    void CreateMacroPanel(Panel host, int topOffset)
    {
        macroTopOffset = topOffset;
        pMacroPanel = new Panel();
        pMacroPanel.Location = new Point(0, topOffset);
        pMacroPanel.Size = new Size(Math.Max(400, host.ClientSize.Width), Math.Max(300, host.ClientSize.Height - topOffset));
        pMacroPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        pMacroPanel.BackColor = Color.FromArgb(250, 251, 253);

        chkMacrosEnabled = new CheckBox();
        chkMacrosEnabled.Text = "启用自定义按键";
        chkMacrosEnabled.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        chkMacrosEnabled.AutoSize = true;
        chkMacrosEnabled.Checked = macrosEnabled;
        chkMacrosEnabled.Location = new Point(16, 12);
        chkMacrosEnabled.CheckedChanged += delegate
        {
            if (suppressSettingsSave) return;
            macrosEnabled = chkMacrosEnabled.Checked;
            if (!macrosEnabled) ReleaseAllActiveMacros("ui-disable");
            RefreshMacroListUi();
            SaveSettings();
        };
        pMacroPanel.Controls.Add(chkMacrosEnabled);

        chkMacrosGameOnly = new CheckBox();
        chkMacrosGameOnly.Text = "仅在 GMod 前台生效";
        chkMacrosGameOnly.Font = TrackFont("Microsoft YaHei UI", 9.2f, FontStyle.Regular);
        chkMacrosGameOnly.AutoSize = true;
        chkMacrosGameOnly.Checked = macrosGameOnly;
        chkMacrosGameOnly.Location = new Point(166, 13);
        chkMacrosGameOnly.CheckedChanged += delegate
        {
            if (suppressSettingsSave) return;
            macrosGameOnly = chkMacrosGameOnly.Checked;
            if (macrosGameOnly && !IsGameForegroundProcess() && HasAnyActiveMacro())
                ReleaseAllActiveMacros("game-only-toggle");
            RefreshMacroListUi();
            SaveSettings();
        };
        pMacroPanel.Controls.Add(chkMacrosGameOnly);

        lblMacroStatus = new Label();
        lblMacroStatus.Font = TrackFont("Microsoft YaHei UI", 9f, FontStyle.Regular);
        lblMacroStatus.ForeColor = Color.FromArgb(90, 102, 120);
        lblMacroStatus.TextAlign = ContentAlignment.MiddleRight;
        lblMacroStatus.AutoEllipsis = true;
        lblMacroStatus.UseMnemonic = false;
        lblMacroStatus.SetBounds(430, 11, 210, 24);
        pMacroPanel.Controls.Add(lblMacroStatus);

        btnMacroStopAll = new ToolActionButton();
        btnMacroStopAll.Text = "全部停止";
        btnMacroStopAll.Font = TrackFont("Microsoft YaHei UI", 9f, FontStyle.Regular);
        btnMacroStopAll.ForeColor = Color.FromArgb(180, 40, 40);
        btnMacroStopAll.SetBounds(650, 9, 96, 28);
        btnMacroStopAll.Click += delegate
        {
            ReleaseAllActiveMacros("manual-stop");
            RefreshMacroListUi();
            if (toast != null) toast.ShowText("已释放全部按住/连发按键");
        };
        pMacroPanel.Controls.Add(btnMacroStopAll);

        lvMacros = new BufferedListView();
        lvMacros.View = View.Details;
        lvMacros.FullRowSelect = true;
        lvMacros.CheckBoxes = true;
        lvMacros.MultiSelect = false;
        lvMacros.GridLines = false;
        lvMacros.HideSelection = false;
        lvMacros.ShowItemToolTips = true;
        lvMacros.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
        lvMacros.Columns.Add("规则名称", 156);
        lvMacros.Columns.Add("触发键", 104);
        lvMacros.Columns.Add("模式", 88);
        lvMacros.Columns.Add("组合按键", 240);
        lvMacros.Columns.Add("状态", 110);
        lvMacros.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
        {
            if (suppressMacroCheckEvent || e.Item == null) return;
            int idx = e.Item.Index;
            if (idx < 0 || idx >= keyMacros.Count) return;
            if (e.Item.Checked && !CanEnableMacro(idx))
            {
                SafeBeginInvoke(RefreshMacroListUi); return;
            }
            keyMacros[idx].Enabled = e.Item.Checked;
            if (!e.Item.Checked && macroActive.Length > idx && macroActive[idx])
            {
                macroActive[idx] = false;
                SyncMacroHeldKeys();
            }
            SaveSettings();
            SafeBeginInvoke(RefreshMacroListUi);
        };
        lvMacros.DoubleClick += delegate { EditSelectedMacro(); };
        lvMacros.SelectedIndexChanged += delegate { UpdateMacroActionButtons(); };

        var ctxMacro = new ContextMenuStrip(uiComponents);
        ctxMacro.Items.Add("编辑规则…", null, delegate { EditSelectedMacro(); });
        ctxMacro.Items.Add("启用 / 停用", null, delegate { ToggleSelectedMacroEnabled(); });
        ctxMacro.Items.Add("删除规则", null, delegate { DeleteSelectedMacro(); });
        lvMacros.ContextMenuStrip = ctxMacro;
        pMacroPanel.Controls.Add(lvMacros);

        btnMacroAdd = new Button();
        btnMacroAdd.Text = "新建规则…";
        btnMacroAdd.Font = TrackFont("Microsoft YaHei UI", 9.2f, FontStyle.Bold);
        btnMacroAdd.BackColor = Color.FromArgb(232, 242, 255);
        btnMacroAdd.ForeColor = Color.FromArgb(20, 66, 136);
        btnMacroAdd.SetBounds(16, 360, 108, 30);
        btnMacroAdd.Click += delegate { AddNewMacro(); };
        pMacroPanel.Controls.Add(btnMacroAdd);

        btnMacroEdit = new ToolActionButton();
        btnMacroEdit.Text = "编辑…";
        btnMacroEdit.Font = TrackFont("Microsoft YaHei UI", 9.2f, FontStyle.Regular);
        btnMacroEdit.SetBounds(132, 360, 86, 30);
        btnMacroEdit.Click += delegate { EditSelectedMacro(); };
        pMacroPanel.Controls.Add(btnMacroEdit);

        btnMacroDel = new ToolActionButton();
        btnMacroDel.Text = "删除";
        btnMacroDel.Font = TrackFont("Microsoft YaHei UI", 9.2f, FontStyle.Regular);
        btnMacroDel.ForeColor = Color.FromArgb(180, 40, 40);
        btnMacroDel.SetBounds(226, 360, 78, 30);
        btnMacroDel.Click += delegate { DeleteSelectedMacro(); };
        pMacroPanel.Controls.Add(btnMacroDel);

        btnMacroReset = new Button();
        btnMacroReset.Text = "恢复默认";
        btnMacroReset.Font = TrackFont("Microsoft YaHei UI", 9.2f, FontStyle.Regular);
        btnMacroReset.SetBounds(648, 360, 98, 30);
        btnMacroReset.Click += delegate
        {
            if (MessageBox.Show(this, "确定要恢复为默认的“自动奔跑 / 自动前进”预设吗？自定义规则将被替换。",
                "恢复默认", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;
            ReleaseAllActiveMacros("reset");
            keyMacros = KeyMacroItem.CreateDefaultMacros();
            bool skipped = false;
            for (int i = 0; i < keyMacros.Count; i++)
                if (keyMacros[i].Enabled && MacroConflictAt(i).Length > 0)
                {
                    keyMacros[i].Enabled = false;
                    skipped = true;
                }
            EnsureMacroRuntimeArrays();
            SaveSettings();
            RefreshMacroListUi();
            if (toast != null) toast.ShowText(skipped ? "已恢复默认预设，按键冲突的规则未启用" : "已恢复默认自定义按键预设");
        };
        pMacroPanel.Controls.Add(btnMacroReset);

        lblMacroHint = new Label();
        lblMacroHint.Text = "勾选规则后，按触发键执行。点击「全部停止」可立即松开所有由工具箱按住的按键。";
        lblMacroHint.Font = TrackFont("Microsoft YaHei UI", 8.8f, FontStyle.Regular);
        lblMacroHint.ForeColor = Color.FromArgb(100, 112, 128);
        lblMacroHint.AutoEllipsis = true;
        lblMacroHint.UseMnemonic = false;
        lblMacroHint.SetBounds(16, 398, 720, 22);
        pMacroPanel.Controls.Add(lblMacroHint);

        host.Controls.Add(pMacroPanel);
        RefreshMacroListUi();
        LayoutMacroPanel();
    }

    void LayoutMacroPanel()
    {
        if (pMacroPanel == null || lvMacros == null) return;
        if (pMacroPanel.Parent != null)
        {
            int pw = Math.Max(320, pMacroPanel.Parent.ClientSize.Width);
            int ph = Math.Max(220, pMacroPanel.Parent.ClientSize.Height - macroTopOffset);
            if (pMacroPanel.Left != 0 || pMacroPanel.Top != macroTopOffset || pMacroPanel.Width != pw || pMacroPanel.Height != ph)
                pMacroPanel.SetBounds(0, macroTopOffset, pw, ph);
        }
        int w = pMacroPanel.ClientSize.Width;
        int h = pMacroPanel.ClientSize.Height;
        if (w < 300 || h < 200) return;

        int padX = 16;
        if (btnMacroStopAll != null)
            btnMacroStopAll.SetBounds(w - padX - 96, 9, 96, 28);
        if (lblMacroStatus != null && chkMacrosGameOnly != null && btnMacroStopAll != null)
        {
            int stLeft = chkMacrosGameOnly.Right + 10;
            int stW = Math.Max(80, btnMacroStopAll.Left - stLeft - 10);
            lblMacroStatus.SetBounds(stLeft, 11, stW, 24);
        }

        int botY = h - 66;
        int hintY = h - 30;
        if (btnMacroAdd != null) btnMacroAdd.SetBounds(padX, botY, 108, 30);
        if (btnMacroEdit != null) btnMacroEdit.SetBounds(padX + 116, botY, 86, 30);
        if (btnMacroDel != null) btnMacroDel.SetBounds(padX + 210, botY, 78, 30);
        if (btnMacroReset != null) btnMacroReset.SetBounds(w - padX - 98, botY, 98, 30);
        if (lblMacroHint != null) lblMacroHint.SetBounds(padX, hintY, Math.Max(200, w - padX * 2), 22);

        int lvTop = 46;
        int lvW = Math.Max(260, w - padX * 2);
        int lvH = Math.Max(100, botY - lvTop - 12);
        lvMacros.SetBounds(padX, lvTop, lvW, lvH);

        if (lvMacros.Columns.Count >= 5)
        {
            int c0 = lvW < 740 ? 134 : 160, c1 = lvW < 740 ? 124 : 148, c2 = 150, c4 = 108;
            int c3 = Math.Max(100, lvW - c0 - c1 - c2 - c4 - 24);
            lvMacros.Columns[0].Width = c0;
            lvMacros.Columns[1].Width = c1;
            lvMacros.Columns[2].Width = c2;
            lvMacros.Columns[3].Width = c3;
            lvMacros.Columns[4].Width = c4;
        }
    }

    string MacroSummary()
    {
        if (!macrosEnabled) return "自定义按键已关闭";
        if (hotkeysOff) return "热键已暂停";
        return "已勾选 " + CountEnabledMacros() + " / " + keyMacros.Count + " 条规则 · "
            + (macroConflicts.Count > 0 ? macroConflicts.Count + " 条冲突" : macrosGameOnly ? "仅限游戏" : "所有程序");
    }

    int CountEnabledMacros()
    {
        if (keyMacros == null) return 0;
        int n = 0;
        for (int i = 0; i < keyMacros.Count; i++)
            if (keyMacros[i] != null && keyMacros[i].Enabled) n++;
        return n;
    }

    int CountActiveMacros()
    {
        int n = 0;
        for (int i = 0; i < macroActive.Length; i++)
            if (macroActive[i]) n++;
        return n;
    }

    void UpdateMacroActionButtons()
    {
        bool hasSel = (lvMacros != null && lvMacros.SelectedIndices.Count > 0);
        if (btnMacroEdit != null) btnMacroEdit.Enabled = hasSel;
        if (btnMacroDel != null) btnMacroDel.Enabled = hasSel;
        if (btnMacroStopAll != null) btnMacroStopAll.Enabled = HasAnyActiveMacro();
    }

    void RefreshMacroListUi()
    {
        EnsureMacroRuntimeArrays();
        macroWaitingGame = macrosGameOnly && !IsGameForegroundProcess();
        macroConflicts.Clear();
        bool release = false;
        for (int i = 0; i < keyMacros.Count; i++)
        {
            var m = keyMacros[i];
            if (m == null || !m.Enabled || MacroConflictAt(i).Length == 0) continue;
            macroConflicts.Add(i);
            if (macroActive[i]) { macroActive[i] = false; release = true; }
        }
        if (release) SyncMacroHeldKeys();
        if (lblMacroHint != null) lblMacroHint.Text = macroConflicts.Count > 0 ? "触发键冲突的规则已暂停。双击规则修改触发键，或取消勾选重复的规则。"
            : macrosGameOnly ? "切出游戏会自动松开按键。双击编辑规则，点击「全部停止」结束按住和连发。"
            : "当前允许在其他程序中触发。点击「全部停止」结束按住和连发。";
        if (chkMacrosEnabled != null && chkMacrosEnabled.Checked != macrosEnabled)
        {
            suppressSettingsSave = true;
            chkMacrosEnabled.Checked = macrosEnabled;
            suppressSettingsSave = false;
        }
        if (chkMacrosGameOnly != null && chkMacrosGameOnly.Checked != macrosGameOnly)
        {
            suppressSettingsSave = true;
            chkMacrosGameOnly.Checked = macrosGameOnly;
            suppressSettingsSave = false;
        }

        if (lblMacroStatus != null)
        {
            int actCnt = CountActiveMacros();
            if (!macrosEnabled || hotkeysOff)
            {
                lblMacroStatus.Text = macrosEnabled ? "热键已暂停" : "自定义按键已关闭";
                lblMacroStatus.ForeColor = ThemePalette.Warning;
            }
            else if (actCnt > 0)
            {
                lblMacroStatus.Text = actCnt + " 条规则正在运行";
                lblMacroStatus.ForeColor = ThemePalette.Success;
            }
            else
            {
                int ready = CountEnabledMacros() - macroConflicts.Count;
                lblMacroStatus.Text = ready == 0 ? (macroConflicts.Count > 0 ? "触发键冲突" : "尚未勾选规则")
                    : ready + " 条规则 · " + (macroWaitingGame ? "等待游戏前台" : "等待触发");
                lblMacroStatus.ForeColor = ThemePalette.TextSecondary;
            }
        }

        if (lvMacros != null)
        {
            int selIdx = (lvMacros.SelectedIndices.Count > 0) ? lvMacros.SelectedIndices[0] : -1;
            suppressMacroCheckEvent = true;
            lvMacros.BeginUpdate();
            lvMacros.Items.Clear();
            for (int i = 0; i < keyMacros.Count; i++)
            {
                KeyMacroItem m = keyMacros[i];
                if (m == null) continue;
                string modeText = KeyMacroItem.ModeDisplayName(m.Mode);
                if (m.Mode == KeyMacroItem.ModeToggleRepeat)
                    modeText += " (" + m.IntervalMs + "ms)";
                string stText;
                if (!m.Enabled) stText = "未勾选";
                else if (macroConflicts.Contains(i)) stText = "触发键冲突";
                else if (!macrosEnabled) stText = "总开关已关";
                else if (hotkeysOff) stText = "热键已暂停";
                else if (i < macroActive.Length && macroActive[i]) stText = (m.Mode == KeyMacroItem.ModeToggleHold) ? "按住中" : "连发中";
                else stText = macroWaitingGame ? "等待游戏前台" : "等待触发";

                var item = new ListViewItem(m.Name);
                item.Checked = m.Enabled;
                item.SubItems.Add(KeyMacroItem.FormatTrigger(m.TriggerVk, m.TriggerMod));
                item.SubItems.Add(modeText);
                item.SubItems.Add(KeyMacroItem.FormatCombo(m.TargetVks));
                item.SubItems.Add(stText);
                item.UseItemStyleForSubItems = false;
                item.SubItems[1].BackColor = ThemePalette.AccentSoft;
                item.SubItems[1].ForeColor = ThemePalette.AccentSoftFg;
                item.ToolTipText = item.SubItems[1].Text + " → " + item.SubItems[3].Text;
                if (macroConflicts.Contains(i))
                {
                    item.SubItems[4].BackColor = ThemePalette.DangerSoft;
                    item.SubItems[4].ForeColor = ThemePalette.Danger;
                    item.ToolTipText += " · 已被" + MacroConflictAt(i) + "占用";
                }
                else if (macroActive[i])
                {
                    item.SubItems[4].BackColor = ThemePalette.SuccessSoft;
                    item.SubItems[4].ForeColor = ThemePalette.Success;
                }
                if (i < macroActive.Length && macroActive[i])
                    item.ForeColor = ThemePalette.Success;
                else if (!m.Enabled || !macrosEnabled)
                    item.ForeColor = ThemePalette.TextMuted;
                lvMacros.Items.Add(item);
            }
            if (selIdx >= 0 && selIdx < lvMacros.Items.Count)
                lvMacros.Items[selIdx].Selected = true;
            lvMacros.EndUpdate();
            suppressMacroCheckEvent = false;
        }
        UpdateMacroActionButtons();
        if (activeNavKey == "macros") UpdateHeaderBar();
    }

    void AddNewMacro()
    {
        var proto = new KeyMacroItem();
        proto.Name = "新按键组合";
        proto.Enabled = true;
        proto.TriggerVk = 0;
        proto.TriggerMod = 0;
        proto.Mode = KeyMacroItem.ModeToggleHold;
        proto.TargetVks.Add(0x57); // W
        proto.IntervalMs = 150;
        proto.StopOnOpposite = true;

        KeyMacroItem created = ShowMacroEditDialog(proto, true);
        if (created == null) return;
        ReleaseAllActiveMacros("before-add");
        keyMacros.Add(created);
        EnsureMacroRuntimeArrays();
        SaveSettings();
        RefreshMacroListUi();
        if (lvMacros != null && lvMacros.Items.Count > 0)
        {
            lvMacros.SelectedIndices.Clear();
            lvMacros.Items[lvMacros.Items.Count - 1].Selected = true;
        }
    }

    void EditSelectedMacro()
    {
        if (lvMacros == null || lvMacros.SelectedIndices.Count == 0) return;
        int idx = lvMacros.SelectedIndices[0];
        if (idx < 0 || idx >= keyMacros.Count) return;

        KeyMacroItem updated = ShowMacroEditDialog(keyMacros[idx].Clone(), false, idx);
        if (updated == null) return;
        ReleaseAllActiveMacros("before-edit");
        keyMacros[idx] = updated;
        EnsureMacroRuntimeArrays();
        SaveSettings();
        RefreshMacroListUi();
    }

    void ToggleSelectedMacroEnabled()
    {
        if (lvMacros == null || lvMacros.SelectedIndices.Count == 0) return;
        int idx = lvMacros.SelectedIndices[0];
        if (idx < 0 || idx >= keyMacros.Count) return;
        if (!keyMacros[idx].Enabled && !CanEnableMacro(idx)) return;
        keyMacros[idx].Enabled = !keyMacros[idx].Enabled;
        if (!keyMacros[idx].Enabled && macroActive.Length > idx && macroActive[idx])
        {
            macroActive[idx] = false;
            SyncMacroHeldKeys();
        }
        SaveSettings();
        RefreshMacroListUi();
    }

    void DeleteSelectedMacro()
    {
        if (lvMacros == null || lvMacros.SelectedIndices.Count == 0) return;
        int idx = lvMacros.SelectedIndices[0];
        if (idx < 0 || idx >= keyMacros.Count) return;
        if (MessageBox.Show(this, "确定要删除规则“" + keyMacros[idx].Name + "”吗？",
            "删除规则", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;
        ReleaseAllActiveMacros("before-delete");
        keyMacros.RemoveAt(idx);
        EnsureMacroRuntimeArrays();
        SaveSettings();
        RefreshMacroListUi();
    }

    bool CaptureSingleTargetVk(IWin32Window owner, out int vk)
    {
        int cvk = 0;
        bool got = false;
        capturingKey = true;
        try
        {
            SuspendCaptureBindings();
            using (var f = new Form())
            {
                f.AutoScaleMode = AutoScaleMode.None;
                f.Text = "添加目标按键";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.KeyPreview = true;
                f.ClientSize = new Size(380, 140);
                f.BackColor = Color.White;

                var lb = new Label();
                lb.Text = "请按下要加入组合的目标按键\r\n（按 Esc 取消）";
                lb.Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Regular);
                lb.TextAlign = ContentAlignment.MiddleCenter;
                lb.SetBounds(16, 22, 348, 52);
                f.Controls.Add(lb);

                var lbWait = new Label();
                lbWait.Text = "（等待按键…）";
                lbWait.Font = TrackFont("Microsoft YaHei UI", 11.5f, FontStyle.Bold);
                lbWait.ForeColor = Color.FromArgb(20, 80, 150);
                lbWait.TextAlign = ContentAlignment.MiddleCenter;
                lbWait.SetBounds(16, 82, 348, 30);
                f.Controls.Add(lbWait);

                f.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    e.Handled = e.SuppressKeyPress = true;
                    int k = (int)e.KeyCode;
                    if (k == 0 || k == (int)Keys.ProcessKey) return;
                    if (k == 0x5B || k == 0x5C) return;
                    if (k == 0x1B)
                    {
                        f.DialogResult = DialogResult.Cancel;
                        f.Close();
                        return;
                    }
                    cvk = KeyMacroItem.NormalizeTargetVk(k);
                    got = true;
                    lbWait.Text = KeyMacroItem.FormatVkName(cvk);
                    f.DialogResult = DialogResult.OK;
                    f.Close();
                };

                ThemeDialog(f);
                f.ShowDialog(owner);
            }
        }
        finally { RestoreCaptureBindings(); }
        vk = cvk;
        return got;
    }

    KeyMacroItem ShowMacroEditDialog(KeyMacroItem work, bool isNew, int editing = -1)
    {
        KeyMacroItem result = null;
        int curTrigVk = work.TriggerVk;
        int curTrigMod = work.TriggerMod;
        var curTargets = new List<int>();
        if (work.TargetVks != null)
        {
            for (int i = 0; i < work.TargetVks.Count; i++)
            {
                int norm = KeyMacroItem.NormalizeTargetVk(work.TargetVks[i]);
                if (norm > 0 && !curTargets.Contains(norm)) curTargets.Add(norm);
            }
        }

        using (var f = new Form())
        {
            f.Text = isNew ? "新建自定义按键规则" : "编辑自定义按键规则";
            f.StartPosition = FormStartPosition.CenterParent;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ShowInTaskbar = false;
            f.BackColor = Color.White;
            f.ClientSize = new Size(540, 412);

            Font fLbl = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            Font fBold = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);

            var lbName = new Label();
            lbName.Text = "规则名称：";
            lbName.Font = fLbl;
            lbName.SetBounds(18, 18, 86, 24);
            f.Controls.Add(lbName);

            var txtName = new TextBox();
            txtName.Font = fLbl;
            txtName.Text = work.Name ?? "";
            txtName.SetBounds(108, 15, 290, 26);
            f.Controls.Add(txtName);

            var chkEn = new CheckBox();
            chkEn.Text = "启用规则";
            chkEn.Font = fLbl;
            chkEn.Checked = work.Enabled;
            chkEn.AutoSize = true;
            chkEn.Location = new Point(418, 18);
            f.Controls.Add(chkEn);

            var lbTrig = new Label();
            lbTrig.Text = "触发按键：";
            lbTrig.Font = fLbl;
            lbTrig.SetBounds(18, 56, 86, 24);
            f.Controls.Add(lbTrig);

            var txtTrig = new TextBox();
            txtTrig.Font = fBold;
            txtTrig.ReadOnly = true;
            txtTrig.Text = KeyMacroItem.FormatTrigger(curTrigVk, curTrigMod);
            txtTrig.SetBounds(108, 53, 210, 26);
            f.Controls.Add(txtTrig);

            var btnCapTrig = new Button();
            btnCapTrig.Text = "录入触发键…";
            btnCapTrig.Font = fLbl;
            btnCapTrig.SetBounds(328, 52, 192, 28);
            btnCapTrig.Click += delegate
            {
                int nvk, nmod;
                if (CaptureKey(out nvk, out nmod, f))
                {
                    curTrigVk = nvk;
                    curTrigMod = nmod;
                    txtTrig.Text = KeyMacroItem.FormatTrigger(curTrigVk, curTrigMod);
                }
            };
            f.Controls.Add(btnCapTrig);

            var lbMode = new Label();
            lbMode.Text = "触发模式：";
            lbMode.Font = fLbl;
            lbMode.SetBounds(18, 94, 86, 24);
            f.Controls.Add(lbMode);

            var cmbMode = new ThemedComboBox();
            cmbMode.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbMode.Font = fLbl;
            cmbMode.Items.Add("切换按住（按一次持续按住，再按松开）");
            cmbMode.Items.Add("切换连发（按一次自动循环点按，再按停止）");
            cmbMode.Items.Add("瞬时组合（每按一次触发键，同步按一次组合）");
            cmbMode.SelectedIndex = (work.Mode >= 0 && work.Mode <= 2) ? work.Mode : 0;
            cmbMode.SetBounds(108, 91, 412, 26);
            f.Controls.Add(cmbMode);

            var grpQuick = new GroupBox();
            grpQuick.Text = "快速勾选常用游戏按键（可自由多选搭配）";
            grpQuick.Font = fLbl;
            grpQuick.SetBounds(18, 128, 502, 92);
            f.Controls.Add(grpQuick);

            int[] quickVks = new int[]
            {
                0x57, 0x41, 0x53, 0x44, 0xA0, 0xA2,
                0xA4, 0x20, 0x45, 0x52, 0x46, 0x43
            };
            string[] quickLabels = new string[]
            {
                "W", "A", "S", "D", "Shift", "Ctrl",
                "Alt", "Space", "E", "R", "F", "C"
            };
            var quickBoxes = new CheckBox[quickVks.Length];
            bool suppressQuick = false;

            var lblCombo = new Label();
            lblCombo.Font = fBold;
            lblCombo.ForeColor = Color.FromArgb(20, 72, 148);
            lblCombo.AutoEllipsis = true;
            lblCombo.UseMnemonic = false;
            lblCombo.SetBounds(18, 228, 326, 26);
            f.Controls.Add(lblCombo);

            Action syncComboUi = delegate
            {
                suppressQuick = true;
                for (int qi = 0; qi < quickBoxes.Length; qi++)
                {
                    if (quickBoxes[qi] != null)
                        quickBoxes[qi].Checked = curTargets.Contains(quickVks[qi]);
                }
                suppressQuick = false;
                lblCombo.Text = "当前组合：" + KeyMacroItem.FormatCombo(curTargets);
            };

            for (int qi = 0; qi < quickVks.Length; qi++)
            {
                int col = qi % 6;
                int row = qi / 6;
                int vkCap = quickVks[qi];
                var cb = new CheckBox();
                cb.Text = quickLabels[qi];
                cb.Font = fLbl;
                cb.AutoSize = true;
                cb.Location = new Point(16 + col * 80, 24 + row * 28);
                cb.CheckedChanged += delegate
                {
                    if (suppressQuick) return;
                    if (cb.Checked)
                    {
                        if (!curTargets.Contains(vkCap))
                        {
                            if (curTargets.Count >= 6)
                            {
                                cb.Checked = false;
                                return;
                            }
                            curTargets.Add(vkCap);
                        }
                    }
                    else
                    {
                        curTargets.Remove(vkCap);
                    }
                    lblCombo.Text = "当前组合：" + KeyMacroItem.FormatCombo(curTargets);
                };
                quickBoxes[qi] = cb;
                grpQuick.Controls.Add(cb);
            }

            var btnAddOther = new Button();
            btnAddOther.Text = "添加其他键…";
            btnAddOther.Font = fLbl;
            btnAddOther.SetBounds(348, 226, 102, 28);
            btnAddOther.Click += delegate
            {
                if (curTargets.Count >= 6)
                {
                    MessageBox.Show(f, "每条规则最多支持同时搭配 6 个按键。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                int extraVk;
                if (CaptureSingleTargetVk(f, out extraVk))
                {
                    if (!curTargets.Contains(extraVk)) curTargets.Add(extraVk);
                    syncComboUi();
                }
            };
            f.Controls.Add(btnAddOther);

            var btnClearCombo = new Button();
            btnClearCombo.Text = "清空";
            btnClearCombo.Font = fLbl;
            btnClearCombo.SetBounds(456, 226, 64, 28);
            btnClearCombo.Click += delegate
            {
                curTargets.Clear();
                syncComboUi();
            };
            f.Controls.Add(btnClearCombo);

            var lbIv = new Label();
            lbIv.Text = "连发间隔(ms)：";
            lbIv.Font = fLbl;
            lbIv.SetBounds(18, 272, 106, 24);
            f.Controls.Add(lbIv);

            var numIv = new NumericUpDown();
            numIv.Font = fLbl;
            numIv.Minimum = 50;
            numIv.Maximum = 5000;
            numIv.Increment = 50;
            numIv.Value = KeyMacroItem.ClampInterval(work.IntervalMs);
            numIv.SetBounds(126, 269, 90, 26);
            f.Controls.Add(numIv);

            var chkStopOpp = new CheckBox();
            chkStopOpp.Text = "工具箱按住 W 时，手动按 S 即可停止";
            chkStopOpp.Font = fLbl;
            chkStopOpp.Checked = work.StopOnOpposite;
            chkStopOpp.AutoSize = true;
            chkStopOpp.Location = new Point(18, 308);
            f.Controls.Add(chkStopOpp);

            Action syncModeFields = delegate
            {
                int md = cmbMode.SelectedIndex;
                numIv.Enabled = (md == KeyMacroItem.ModeToggleRepeat);
                lbIv.Enabled = (md == KeyMacroItem.ModeToggleRepeat);
                chkStopOpp.Enabled = (md == KeyMacroItem.ModeToggleHold);
            };
            cmbMode.SelectedIndexChanged += delegate { syncModeFields(); };

            var conflict = new Label { UseMnemonic = false, AutoEllipsis = true };
            conflict.SetBounds(18, 334, 500, 22);
            f.Controls.Add(conflict);
            Action showConflict = delegate
            {
                string other = curTrigVk > 0 ? MacroBindingConflict(curTrigVk, curTrigMod, editing) : "";
                conflict.Text = other.Length == 0 ? "" : "触发键已被" + other + "占用，请更换触发键。";
                conflict.ForeColor = ThemePalette.Danger;
            };
            txtTrig.TextChanged += delegate { showConflict(); };
            var btnOk = new Button();
            btnOk.Text = "保存";
            btnOk.Font = fBold;
            btnOk.BackColor = Color.FromArgb(232, 242, 255);
            btnOk.ForeColor = Color.FromArgb(20, 66, 136);
            btnOk.SetBounds(328, 362, 92, 32);
            btnOk.Click += delegate
            {
                string nm = (txtName.Text ?? "").Trim();
                if (nm.Length == 0)
                {
                    MessageBox.Show(f, "请输入规则名称。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    txtName.Focus();
                    return;
                }
                if (curTrigVk <= 0)
                {
                    MessageBox.Show(f, "请先捕获一个触发按键。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    btnCapTrig.Focus();
                    return;
                }
                if (chkEn.Checked && conflict.Text.Length > 0) { btnCapTrig.Focus(); return; }
                if (curTargets.Count == 0)
                {
                    MessageBox.Show(f, "请至少选择一个目标组合按键。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                int md = cmbMode.SelectedIndex;
                if (md < 0 || md > 2) md = KeyMacroItem.ModeToggleHold;
                if (md == KeyMacroItem.ModeToggleHold && curTargets.Contains(KeyMacroItem.NormalizeTargetVk(curTrigVk)))
                {
                    MessageBox.Show(f, "触发键也在按住的组合中，可能无法再次按下它来停止。请更换触发键。", "触发键冲突", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                result = new KeyMacroItem();
                result.Name = nm;
                result.Enabled = chkEn.Checked;
                result.TriggerVk = curTrigVk;
                result.TriggerMod = curTrigMod;
                result.Mode = md;
                result.TargetVks = new List<int>(curTargets);
                result.IntervalMs = (int)numIv.Value;
                result.StopOnOpposite = chkStopOpp.Checked;
                f.DialogResult = DialogResult.OK;
                f.Close();
            };
            f.Controls.Add(btnOk);

            var btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Font = fLbl;
            btnCancel.SetBounds(428, 362, 92, 32);
            btnCancel.DialogResult = DialogResult.Cancel;
            f.Controls.Add(btnCancel);

            f.AcceptButton = btnOk;
            f.CancelButton = btnCancel;
            syncComboUi();
            syncModeFields();
            ThemeDialog(f);
            showConflict();
            f.ShowDialog(this);
        }
        return result;
    }
}
