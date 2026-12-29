using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WSize = Windows.Foundation.Size;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

public partial class MainForm
{
    static void TestControlsAndMacros(Action<string, bool, string> chk)
    {
        chk("全局热键与暂停键注册保留修饰键并禁止长按重复",
            HotkeyRegistrationMods(0) == 0x4000 && HotkeyRegistrationMods(HK_TOGGLE_MOD) == 0x4002
            && HotkeyRegistrationMods(5) == 0x4005, "");
        var heldKeys = new HashSet<int> { 0xA0, 0x57 };
        AddTapTargets(heldKeys, new KeyMacroItem { TargetVks = new List<int> { 0x10, 0x41, 0x41 } });
        chk("点按与持续按住共享同一目标，不重复按下修饰键",
            heldKeys.SetEquals(new int[] { 0xA0, 0x57, 0x41 })
            && TapModifiersDown(3, false, true, false) && TapModifiersDown(6, true, false, false)
            && !TapModifiersDown(2, false, false, true), "");
        using (var wrap = new WrapList())
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var dragField = typeof(WrapList).GetField("barDragging", fields);
            var panField = typeof(WrapList).GetField("panning", fields);
            dragField.SetValue(wrap, true);
            panField.SetValue(wrap, true);
            wrap.Cursor = Cursors.SizeNS;
            typeof(WrapList).GetMethod("OnMouseCaptureChanged", fields).Invoke(wrap, new object[] { EventArgs.Empty });
            chk("列表失去鼠标捕获后结束滚动条拖动和中键平移",
                !(bool)dragField.GetValue(wrap) && !(bool)panField.GetValue(wrap) && wrap.Cursor == Cursors.Default, "");
        }
        bool themeMapOk = (ModeToSettingsThemeIndex(0) == 0 && ModeToSettingsThemeIndex(2) == 1 && ModeToSettingsThemeIndex(1) == 2
            && SettingsThemeIndexToMode(0) == 0 && SettingsThemeIndexToMode(1) == 2 && SettingsThemeIndexToMode(2) == 1);
        for (int tm = 0; tm <= 2; tm++)
        {
            if (SettingsThemeIndexToMode(ModeToSettingsThemeIndex(tm)) != tm) themeMapOk = false;
        }
        int segEvtCount = 0;
        using (var segT = new RxSegmentedControl())
        {
            segT.Items = new string[] { "跟随系统", "护眼浅色", "夜间深色" };
            segT.SelectedIndexChanged += delegate { segEvtCount++; };
            segT.SetSelectedSilent(2);
            segT.SetSelectedSilent(1);
            if (segT.SelectedIndex != 1 || segEvtCount != 0) themeMapOk = false;
        }
        chk("设置页主题分段索引与 themeMode 双向映射且静默同步不触发事件", themeMapOk, "");

        var parsedSrv = ServerListService.ParseRemoteServersText(
            "[{\"addr\":\"10.0.0.1:27015\",\"alias\":\"1服\"},"
            + "{\"addr\":\"10.0.0.1:27015\",\"alias\":\"重复\"},"
            + "{\"addr\":\"bad_addr\",\"alias\":\"x\"},"
            + "{\"addr\":\"10.0.0.2:70000\",\"alias\":\"badport\"},"
            + "{\"addr\":\"play.example.com:27016\",\"alias\":\"域名|含竖线\"}]");
        int addedSrv;
        string[] mergedSrv = ServerListService.MergeOnlineServers(
            new string[] { "10.0.0.1:27015|我的自建备注|旧真实服名", "10.0.0.9:27015" },
            parsedSrv, out addedSrv);
        chk("线上服务器解析与无损合并（保留玩家原有备注与已缓存名称）",
            parsedSrv.Count == 2
            && parsedSrv[0][0] == "10.0.0.1:27015" && parsedSrv[0][1] == "1服"
            && parsedSrv[1][0] == "play.example.com:27016" && parsedSrv[1][1] == "域名 含竖线"
            && addedSrv == 1 && mergedSrv.Length == 3
            && mergedSrv[0] == "10.0.0.1:27015|我的自建备注|旧真实服名"
            && mergedSrv[1] == "10.0.0.9:27015"
            && mergedSrv[2] == "play.example.com:27016|域名 含竖线", "");

        int countAfterIgnore;
        var ignoredAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PLAY.EXAMPLE.COM:27016" };
        var filtered = ServerListService.MergeOnlineServers(new string[0], parsedSrv, out countAfterIgnore, ignoredAddresses);
        chk("已删除地址自动跳过，手动恢复仍可合并", filtered.Length == 1 && countAfterIgnore == 1
            && ServerListService.MergeOnlineServers(filtered, parsedSrv, out countAfterIgnore).Length == 2 && countAfterIgnore == 1, "");
        chk("拒绝截断服务器列表并保留花括号备注", ServerListService.ParseRemoteServersText("[{\"addr\":\"test.local:1\"}").Count == 0
            && ServerListService.ParseRemoteServersText("[{\"addr\":\"test.local:1\",\"alias\":\"{demo}\"}]").Count == 1, "");

        // ---- 10. 自定义按键（按键宏）----
        var defMacros = KeyMacroItem.CreateDefaultMacros();
        chk("触发键区分自身、不同修饰键、其他规则和工具箱热键",
            TriggerConflict(0xBB, 0, defMacros, 0, HKDefVk, HKDefMod) == ""
            && TriggerConflict(0xBB, 2, defMacros, -1, HKDefVk, HKDefMod) == ""
            && TriggerConflict(0xBB, 0, defMacros, -1, HKDefVk, HKDefMod) != ""
            && TriggerConflict(0x74, 0, defMacros, -1, HKDefVk, HKDefMod) != ""
            && TriggerConflict(0x79, 2, defMacros, -1, HKDefVk, HKDefMod) != "", "");
        string serMacros = KeyMacroItem.SerializeList(defMacros);
        var roundMacros = KeyMacroItem.DeserializeList(serMacros);
        var customMacro = new KeyMacroItem();
        customMacro.Name = "测试;含|特殊,字符%";
        customMacro.Enabled = false;
        customMacro.TriggerVk = 0x74; // F5
        customMacro.TriggerMod = 0x0002; // Ctrl
        customMacro.Mode = KeyMacroItem.ModeToggleRepeat;
        customMacro.TargetVks.Add(0x10); // 通用 Shift -> 应规范为 LShift (0xA0)
        customMacro.TargetVks.Add(0x57); // W
        customMacro.TargetVks.Add(0x20); // Space
        customMacro.IntervalMs = 250;
        customMacro.StopOnOpposite = false;
        var customList = new List<KeyMacroItem>();
        customList.Add(customMacro);
        var roundCustom = KeyMacroItem.DeserializeList(KeyMacroItem.SerializeList(customList));
        chk("自定义按键默认预设与序列化往返（含特殊字符与修饰键规范化）",
            defMacros.Count >= 1
            && defMacros[0].Name == "自动奔跑"
            && defMacros[0].TriggerVk == 0xBB
            && defMacros[0].ContainsTargetVk(0x57)
            && defMacros[0].ContainsTargetVk(0xA0)
            && roundMacros.Count == defMacros.Count
            && roundMacros[0].Name == defMacros[0].Name
            && roundCustom.Count == 1
            && roundCustom[0].Name == customMacro.Name
            && !roundCustom[0].Enabled
            && roundCustom[0].TriggerVk == 0x74
            && roundCustom[0].TriggerMod == 0x0002
            && roundCustom[0].Mode == KeyMacroItem.ModeToggleRepeat
            && roundCustom[0].TargetVks.Count == 3
            && roundCustom[0].TargetVks[0] == 0xA0
            && roundCustom[0].IntervalMs == 250
            && !roundCustom[0].StopOnOpposite, "");

        chk("自定义按键触发匹配（含自身按住 Shift 时仍可按 = 关闭与防误触）",
            KeyMacroItem.MatchesTrigger(0xBB, 0, true, false, false, false, false, false, false)
            && KeyMacroItem.MatchesTrigger(0xBB, 0, true, false, false, true, false, false, true)
            && !KeyMacroItem.MatchesTrigger(0xBB, 0, true, false, false, true, false, false, false)
            && !KeyMacroItem.MatchesTrigger(0xBB, 0, true, true, false, true, false, false, true)
            && KeyMacroItem.MatchesTrigger(0x52, 0x0002, true, true, false, false, false, false, false)
            && KeyMacroItem.FormatTrigger(0xBB, 0) == "="
            && KeyMacroItem.FormatTrigger(0x52, 0x0006) == "Ctrl+Shift+R"
            && KeyMacroItem.FormatCombo(defMacros[0].TargetVks) == "W + Shift", "");

        // ---- 11. 自定义文案卡片左右键分离 & Toast 无焦点策略 ----
        int cardClicks = 0, cardRightClicks = 0;
        bool toastNoAct = false;
        using (var card = new CustomPhraseCard())
        {
            card.Size = new Size(200, 80);
            card.Click += delegate { cardClicks++; };
            card.CardRightClick += delegate { cardRightClicks++; };
            MethodInfo mDown = typeof(CustomPhraseCard).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo mUp = typeof(CustomPhraseCard).GetMethod("OnMouseUp", BindingFlags.Instance | BindingFlags.NonPublic);
            var rightEv = new MouseEventArgs(MouseButtons.Right, 1, 40, 40, 0);
            var leftEvIn = new MouseEventArgs(MouseButtons.Left, 1, 40, 40, 0);
            var leftEvOut = new MouseEventArgs(MouseButtons.Left, 1, 250, 40, 0);

            // 右键点击仅触发菜单事件，不误触发左键复制
            mDown.Invoke(card, new object[] { rightEv });
            mUp.Invoke(card, new object[] { rightEv });
            bool rightOnly = (cardClicks == 0 && cardRightClicks == 1);

            // 左键卡片外松开不触发复制
            mDown.Invoke(card, new object[] { leftEvIn });
            mUp.Invoke(card, new object[] { leftEvOut });
            bool outsideIgnored = (cardClicks == 0 && cardRightClicks == 1);

            // 左键卡片内按下并抬起触发一次复制
            mDown.Invoke(card, new object[] { leftEvIn });
            mUp.Invoke(card, new object[] { leftEvIn });
            bool leftWorks = (cardClicks == 1 && cardRightClicks == 1);

            using (var t = new Toast())
            {
                PropertyInfo pSwa = typeof(Toast).GetProperty("ShowWithoutActivation", BindingFlags.Instance | BindingFlags.NonPublic);
                if (pSwa != null) toastNoAct = (bool)pSwa.GetValue(t, null);
            }
            chk("自定义文案卡片右键不误触发复制且 Toast 启用无焦点显隐",
                rightOnly && outsideIgnored && leftWorks && toastNoAct,
                string.Format("right={0} out={1} left={2} noAct={3}", rightOnly, outsideIgnored, leftWorks, toastNoAct));
        }
    }
}
