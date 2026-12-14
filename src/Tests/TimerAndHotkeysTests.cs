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
    static void TestTimerAndHotkeys(Action<string, bool, string> chk)
    {
        {
            long tick = System.Diagnostics.Stopwatch.GetTimestamp();
            var cal = new TimerAutoSync.Calibration();
            var sample = new ServerRoundState { ReceivedTicks = tick, RoundTimeLeft = 500, RoundPhase = "回合中", RoundsLeft = 1 };
            cal.Observe("a", sample, tick);
            for (int i = 0; i < 10; i++) cal.Adjust(0, -1, tick);
            chk("第一局临时减十秒", cal.Offset(0) == -10, "");
            sample.RoundsLeft = 0;
            cal.Observe("a", sample, tick);
            chk("下一局恢复长期基线", cal.Offset(0) == 0, "");
            sample.RoundPhase = "核弹倒计时";
            chk("核弹允许独立调整", cal.Observe("a", sample, tick) && cal.Offset(-10) == 0, "");
            cal.Adjust(-10, 1, tick);
            chk("核弹调整有效", cal.Offset(-10) == 1, "");
            sample.RoundPhase = "准备阶段";
            chk("准备不提示校准", !cal.Observe("a", sample, tick) && cal.HintUntil == 0, "");
            sample.RoundPhase = "回合结束";
            cal.Observe("a", sample, tick);
            chk("重启判断限近期同服", cal.PossibleRestart(tick) && !cal.PossibleRestart(tick + 181L * System.Diagnostics.Stopwatch.Frequency)
                && !cal.Observe("b", null, tick) && !cal.PossibleRestart(tick), "");
        }
        chk("倒计时格式化 MM:SS",
            CountdownOverlay.FormatMmSs(900) == "15:00"
            && CountdownOverlay.FormatMmSs(1020) == "17:00"
            && CountdownOverlay.FormatMmSs(6000) == "100:00"
            && CountdownOverlay.FormatMmSs(90) == "01:30"
            && CountdownOverlay.FormatMmSs(0) == "00:00"
            && CountdownOverlay.FormatMmSs(-5) == "00:00", "");
        chk("时间链空字符串反序列化为空列表",
            TimerChainPreset.DeserializeNodes("").Count == 0, "");
        var sampleNode = TimerChainPreset.MakeNode(1, 870, 810, 0, 2, 1, "刷支援");
        var sampleList = new List<TimerChainNode>();
        sampleList.Add(sampleNode);
        var deSampleList = TimerChainPreset.DeserializeNodes(TimerChainPreset.SerializeNodes(sampleList));
        chk("时间链单条节点序列化往返",
            deSampleList.Count == 1 && deSampleList[0].TriggerMode == 1
            && deSampleList[0].StartSec == 870 && deSampleList[0].EndSec == 810
            && deSampleList[0].FlashMode == 1 && deSampleList[0].LabelText == "刷支援", "");
        chk("玩家版追加两个校准快捷键", HK_COUNT == 10, "");
        var shortcuts = new HashSet<int>();
        shortcuts.Add(HK_TOGGLE_VK * 16 + HK_TOGGLE_MOD);
        for (int i = 0; i < HK_COUNT; ++i) shortcuts.Add(HKDefVk[i] * 16 + HKDefMod[i]);
        chk("校准快捷键与热键总开关的编号及默认组合互不冲突", HK_TOGGLE_ID > HK_COUNT && shortcuts.Count == HK_COUNT + 1
            && HKDefVk.Length == HK_COUNT && HKDefMod.Length == HK_COUNT && HKFunc.Length == HK_COUNT && HKTip.Length == HK_COUNT, "");

        var defPresets = TimerChainPreset.CreateDefaultPresets();
        string serChains = TimerChainPreset.SerializePresets(defPresets);
        var dePresets = TimerChainPreset.DeserializePresets(serChains);
        chk("时间链预设序列化往返",
            dePresets.Count == 2
            && dePresets[0].Name == "标准对局" && dePresets[0].TotalSec == 1080 && dePresets[0].Nodes.Count == 0
            && dePresets[1].Name == "标准对局(带标注)" && dePresets[1].TotalSec == 1080
            && dePresets[1].Nodes.Count == 13 && dePresets[1].Nodes[0].LabelText == "15:00 轻收开门", "");

        var nStd = dePresets[1].Nodes;
        int tc; int tf; string tl;
        TimerChainPreset.EvaluateTimeline(nStd, 930, 0, out tc, out tf, out tl);
        chk("时间链 15:30 轻收开门标注", tc == 0 && tf == 0 && tl == "15:00 轻收开门", "");
        TimerChainPreset.EvaluateTimeline(nStd, 920, 0, out tc, out tf, out tl);
        chk("时间链 15:20 恢复常态", tc == 0 && tf == 0 && tl == "", "");

        // 旧版默认带标注预设（含 17:00 事件①）自动迁移；玩家自行改过的保留不覆盖
        var legPresets = TimerChainPreset.CreateDefaultPresets();
        legPresets[1].Nodes.Insert(0, TimerChainPreset.MakeNode(0, 1050, 0, 5, -1, 0, "17:00 事件①"));
        var legCustom = new List<TimerChainNode>();
        for (int li = 0; li < legPresets[1].Nodes.Count; li++) legCustom.Add(legPresets[1].Nodes[li].Clone());
        bool migOk1 = TimerChainPreset.MigrateLegacyDefaultAnnotatedPreset(legPresets, legCustom);

        var editedPresets = TimerChainPreset.CreateDefaultPresets();
        editedPresets[1].Nodes.Insert(0, TimerChainPreset.MakeNode(0, 1050, 0, 5, -1, 0, "17:00 事件①"));
        editedPresets[1].Nodes[1].LabelText = "玩家自定义备注";
        bool migOk2 = TimerChainPreset.MigrateLegacyDefaultAnnotatedPreset(editedPresets, null);
        chk("倒计时旧版默认带标注预设自动迁移（未改动自动删事件①，用户改过则保留）",
            migOk1 && legPresets[1].Nodes.Count == 13 && legPresets[1].Nodes[0].LabelText == "15:00 轻收开门"
            && legCustom.Count == 13 && legCustom[0].LabelText == "15:00 轻收开门"
            && !migOk2 && editedPresets[1].Nodes.Count == 14 && editedPresets[1].Nodes[1].LabelText == "玩家自定义备注", "");
        TimerChainPreset.EvaluateTimeline(nStd, 620, 0, out tc, out tf, out tl);
        chk("时间链 10:20 低频闪烁", tc == 0 && tf == 1 && tl == "", "");
        TimerChainPreset.EvaluateTimeline(nStd, 150, 0, out tc, out tf, out tl);
        chk("时间链 02:30 亮红+低频闪烁+核弹标注叠加", tc == 5 && tf == 1 && tl == "2:00 核弹激活倒计时", "");
        TimerChainPreset.EvaluateTimeline(nStd, 60, 0, out tc, out tf, out tl);
        chk("时间链 01:00 亮红+中频闪烁", tc == 5 && tf == 2 && tl == "", "");
        TimerChainPreset.EvaluateTimeline(nStd, 10, 0, out tc, out tf, out tl);
        chk("时间链 00:10 亮红+高频闪烁", tc == 5 && tf == 3 && tl == "", "");
    }
}
