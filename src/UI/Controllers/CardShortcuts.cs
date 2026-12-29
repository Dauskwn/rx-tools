using System;
using System.Collections.Generic;
using System.Windows.Forms;

public partial class MainForm
{
    readonly HashSet<int> heldCardKeys = new HashSet<int>();
    IntPtr cardForeground;
    bool cardGameActive;
    DateTime cardCheckDue;
    CustomEntry pendingCardPaste;
    IntPtr pendingPasteWindow;
    long pendingPasteDeadline;
    uint pendingClipboard;
    const int CardIdBase = 0x4000;
    readonly Dictionary<int, CustomEntry> gameCardKeys = new Dictionary<int, CustomEntry>();
    readonly HashSet<int> unavailableCardKeys = new HashSet<int>();

    bool CardsEnabled()
    {
        return !isClosing && !capturingKey && !hotkeysOff && Enabled && !cardStore.ReadFailed && cardStore.Shortcuts.Count != 0;
    }

    // Keyboard shortcuts are reserved only while the game is foreground. Mouse
    // buttons still use polling. Do not register Ctrl+V (including synthetic paste).
    static bool ReserveCardKey(int key)
    {
        return key / 16 >= 8 && key != 0x56 * 16 + 2 && CustomStore.AllowedShortcut(key);
    }

    void ReleaseCardKeys()
    {
        pendingCardPaste = null;
        if (IsHandleCreated)
            foreach (int key in gameCardKeys.Keys) Native.UnregisterHotKey(Handle, CardIdBase + key);
        gameCardKeys.Clear();
        unavailableCardKeys.Clear();
        cardGameActive = false;
        cardForeground = IntPtr.Zero;
    }

    void SyncCardKeys()
    {
        unavailableCardKeys.Clear();
        List<int> obsolete = null;
        foreach (var pair in gameCardKeys)
            if (!cardStore.Shortcuts.Contains(pair.Value) || CardKeyConflict(pair.Value).Length != 0)
            {
                if (obsolete == null) obsolete = new List<int>();
                obsolete.Add(pair.Key);
            }
        if (obsolete != null) foreach (int key in obsolete)
        {
            Native.UnregisterHotKey(Handle, CardIdBase + key);
            gameCardKeys.Remove(key);
        }
        foreach (var entry in cardStore.Shortcuts)
        {
            int key = entry.Shortcut;
            if (!ReserveCardKey(key) || gameCardKeys.ContainsKey(key) || CardKeyConflict(entry).Length != 0) continue;
            if (Native.RegisterHotKey(Handle, CardIdBase + key, (uint)(0x4000 | key % 16), (uint)(key / 16)))
                gameCardKeys.Add(key, entry);
            else unavailableCardKeys.Add(key);
        }
    }

    void HandleCardMessage(int id, long data)
    {
        CustomEntry entry;
        int key = id - CardIdBase;
        if (!gameCardKeys.TryGetValue(key, out entry) || !CardsEnabled() || !cardStore.Shortcuts.Contains(entry)
            || ((data >> 16) & 0xffff) != key / 16 || (data & 15) != key % 16 || CardKeyConflict(entry).Length > 0) return;
        if (cardForeground != Native.GetForegroundWindow() || !IsGameForegroundProcess()) { ReleaseCardKeys(); return; }
        TriggerCard(entry, cardForeground);
    }

    void TriggerCard(CustomEntry entry, IntPtr foreground)
    {
        pendingCardPaste = null;
        if (!entry.Paste) { CopyCustomEntry(entry.Title,entry.Body,false,entry.Id); return; }
        pendingCardPaste = entry;
        pendingClipboard = Native.GetClipboardSequenceNumber();
        pendingPasteWindow = foreground;
        pendingPasteDeadline = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency;
    }

    static bool CanPasteCard(IntPtr expected, IntPtr current, long now, long deadline, uint expectedClipboard, uint currentClipboard)
    {
        return expected != IntPtr.Zero && expected == current && now <= deadline && expectedClipboard == currentClipboard;
    }

    internal static string CardKeyName(int key)
    {
        int vk = key / 16;
        return ((key & 2) != 0 ? "Ctrl+" : "") + ((key & 1) != 0 ? "Alt+" : "") + ((key & 4) != 0 ? "Shift+" : "")
            + (vk >= 48 && vk <= 57 ? ((char)vk).ToString() : VkName(vk));
    }

    string CardConflict(int vk, int mod, CustomEntry except)
    {
        foreach (var item in cardStore.Shortcuts)
            if (item != except && (item.Shortcut == vk * 16 + mod || item.Paste && vk == 0x56 && mod == 2))
                return "卡片「" + TextFile.Shorten(item.Title) + "」";
        return "";
    }

    string CardKeyConflict(CustomEntry entry)
    {
        return CheckCardKey(entry, entry.Shortcut, entry.Paste);
    }

    string CheckCardKey(CustomEntry entry, int key, bool paste)
    {
        int vk = key / 16, mod = key % 16;
        if (IsFilterBinding(vk, mod) || (paste && IsFilterBinding(0x56, 2))) return "画面滤镜快捷键";
        string conflict = TriggerConflict(vk, mod, keyMacros, -1, hkVk, hkMod);
        if (conflict.Length > 0) return conflict;
        if (!paste) return vk == 0x56 && mod == 2 ? CardConflict(vk, mod, entry) : "";
        if (vk == 0x56 && mod == 2) return "系统粘贴 Ctrl+V";
        if (vk == 0x0D) return "聊天发送键 Enter";
        conflict = TriggerConflict(0x56, 2, keyMacros, -1, hkVk, hkMod);
        if (conflict.Length == 0 && cardStore.Shortcuts.Exists(c => c != entry && c.Shortcut == 0x56 * 16 + 2)) conflict = "其他卡片";
        return conflict.Length == 0 ? "" : conflict + "（Ctrl+V）";
    }

    internal bool ChangeCardKey(CustomEntry entry, bool clear, Form owner = null, bool? pasteMode = null)
    {
        int key = 0;
        bool paste = pasteMode ?? entry.Paste;
        if (!clear)
        {
            if (pasteMode.HasValue && entry.Shortcut != 0) key = entry.Shortcut;
            else
            {
                int vk, mod;
                if (!CaptureKey(out vk, out mod, owner ?? this, paste ? "游戏内直接粘贴" : "仅游戏内复制卡片", true, paste)) return false;
                key = vk * 16 + mod;
            }
            if (!CustomStore.AllowedShortcut(key))
            { toast.ShowText("请换用键盘按键、鼠标中键或侧键"); return false; }
            string conflict = CheckCardKey(entry, key, paste);
            if (conflict.Length == 0) conflict = CardConflict(key / 16, key % 16, entry);
            if (conflict.Length > 0) { toast.ShowText("按键已被" + conflict + "占用"); return false; }
        }
        if (!cardStore.SetShortcut(entry, key, paste)) { toast.ShowText("未能保存卡片快捷键"); return false; }
        heldCardKeys.Remove(entry.Shortcut);
        if (key != 0) heldCardKeys.Add(key);
        RefreshMacroListUi();
        toast.ShowText(clear ? "已移除快捷键" : paste ? "先打开聊天框，按 " + CardKeyName(key) + " 粘贴，回车发送" : "GMod 前台按 " + CardKeyName(key) + " 复制，Ctrl+V 粘贴");
        return true;
    }

    bool TickCardShortcuts()
    {
        if (!CardsEnabled())
        { if (cardGameActive || pendingCardPaste != null) ReleaseCardKeys(); return false; }
        var foreground = Native.GetForegroundWindow();
        if (foreground != cardForeground || DateTime.UtcNow >= cardCheckDue)
        {
            if (foreground != cardForeground) ReleaseCardKeys();
            cardGameActive = foreground != IntPtr.Zero && IsGameForegroundProcess() && Native.GetForegroundWindow() == foreground;
            if (cardGameActive) SyncCardKeys();
            else if (gameCardKeys.Count != 0) ReleaseCardKeys();
            cardForeground = foreground;
            cardCheckDue = DateTime.UtcNow.AddSeconds(1);
        }
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        var pending = pendingCardPaste;
        if (pending != null)
        {
            if (!CanPasteCard(pendingPasteWindow, foreground, now, pendingPasteDeadline, pendingClipboard, Native.GetClipboardSequenceNumber()) || !cardStore.Shortcuts.Contains(pending)
                || Native.Down(0x1B) || Native.Down(0x0D) || Native.Down(0x5B) || Native.Down(0x5C)) pendingCardPaste = null;
            else if (!Native.Down(pending.Shortcut / 16) && !Native.Down(0x11) && !Native.Down(0x12) && !Native.Down(0x10) && !Native.Down(0x56))
            {
                pendingCardPaste = null;
                if (joinSession.Active && !joinSession.Watching || pasteBusy != 0) toast.ShowText("请先停止古法挤服再粘贴");
                else if (CardKeyConflict(pending).Length == 0 && IsGameForegroundProcess() && Native.GetForegroundWindow() == foreground
                    && CopyCustomEntry(pending.Title, pending.Body, false, pending.Id))
                {
                    if (Native.GetForegroundWindow() == foreground && IsGameForegroundProcess() && !Native.Down(0x1B) && !Native.Down(0x0D)
                        && !Native.Down(0x11) && !Native.Down(0x12) && !Native.Down(0x10) && !Native.Down(0x5B) && !Native.Down(0x5C)
                        && !Native.Down(0x56) && !hotkeysOff && !isClosing && System.Diagnostics.Stopwatch.GetTimestamp() <= pendingPasteDeadline)
                        Native.PressCtrlV();
                }
            }
        }
        foreach (var entry in cardStore.Shortcuts)
        {
            int key = entry.Shortcut, vk = key / 16, mod = key % 16;
            if (gameCardKeys.ContainsKey(key)) continue;
            if (!Native.Down(vk)) { heldCardKeys.Remove(key); continue; }
            if (!IsHotkeyDown(vk, mod)) { heldCardKeys.Add(key); continue; }
            if (!heldCardKeys.Add(key) || !cardGameActive || Native.Down(0x5B) || Native.Down(0x5C) || !IsGameForegroundProcess()) continue;
            if (CardKeyConflict(entry).Length > 0) continue;
            if (unavailableCardKeys.Contains(key))
            {
                toast.ShowText(CardKeyName(key) + " 被占用，请更换卡片快捷键");
                continue;
            }
            TriggerCard(entry, foreground);
            break;
        }
        return cardGameActive;
    }
}
