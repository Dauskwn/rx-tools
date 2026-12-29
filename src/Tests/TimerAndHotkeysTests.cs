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
    static float SampleTimerChannel(Bitmap frame, Rectangle window, float previous, Color? preset = null)
    {
        float brightness = previous, mix = previous;
        CountdownOverlay.SampleBackground(frame, window, preset, ref brightness, ref mix);
        return preset.HasValue ? mix : brightness;
    }

    static void TestTimerAndHotkeys(Action<string, bool, string> chk)
    {
        {
            long tick = System.Diagnostics.Stopwatch.GetTimestamp();
            var info = new ServerRoundState { ReceivedTicks = tick, RoundsLeft = 3, RoundPhase = "回合中" };
            chk("倒计时只显示已识别的服务器，过期局数不沿用",
                ServerCaption("", info, tick) == "" && ServerCaption("白菜服", info, tick) == "白菜服 · 剩 3 局"
                && ServerCaption("白菜服", info, tick + 120L*System.Diagnostics.Stopwatch.Frequency).EndsWith("未知"), "");
            info.RoundsLeft = 0;
            chk("倒计时零剩余局为最后一局", ServerCaption("白菜服", info, tick).EndsWith("最后一局"), "");
            info.RoundPhase = "回合结束";
            chk("最后一局已结束", ServerCaption("白菜服", info, tick).EndsWith("已结束"), "");
            float level = 0;
            bool smooth = true;
            foreach (float target in new float[] { 1, 0 })
            {
                for (int step = 0; step < 30; step++)
                {
                    float next = CountdownOverlay.EaseLight(level, target);
                    smooth &= Math.Abs(next-level) < .19f && Math.Abs(target-next) <= Math.Abs(target-level);
                    level = next;
                }
                smooth &= level == target;
            }
            chk("倒计时背景调色双向平滑收敛", smooth, "");
            float fast = 0;
            for (int i = 0; i < 6; i++) fast = CountdownOverlay.EaseLight(fast, 1);
            chk("倒计时突变六帧跟进九成，小变化缓动", fast > .9f && CountdownOverlay.EaseLight(0, .1f) < .025f, "");
            using (var frame = new Bitmap(168, 68))
            {
                var window = new Rectangle(4, 4, 160, 60);
                using (var g = Graphics.FromImage(frame))
                {
                    g.Clear(Color.White);
                    g.FillRectangle(Brushes.Black, window);
                    chk("倒计时四周亮，忽略自身深色背板", SampleTimerChannel(frame, window, 0) == 1, "");
                    g.FillRectangle(Brushes.Black, 0, 0, 84, 68);
                    chk("倒计时黑白分区回到原色", SampleTimerChannel(frame, window, 1) == 0, "");
                    g.Clear(Color.Black);
                    g.FillRectangle(Brushes.White, 0, 0, 160, 60);
                    chk("倒计时贴左上角只采下边和右边", SampleTimerChannel(frame, new Rectangle(0,0,160,60), 1) == 0, "");
                    g.Clear(Color.FromArgb(149,149,149));
                    chk("倒计时微小亮度变化保持目标", SampleTimerChannel(frame, window, .5f) == .5f, "");
                    bool swaps = true;
                    foreach (Color preset in CountdownOverlay.TimerPalette)
                    {
                        g.Clear(preset);
                        swaps &= SampleTimerChannel(frame, window, 0, preset) == 1;
                        g.Clear(CountdownOverlay.AlternateColor(preset));
                        swaps &= SampleTimerChannel(frame, window, 1, preset) == 0;
                    }
                    chk("智能变色七种预设同色避让，遇备用色恢复", swaps, "");
                    g.Clear(Color.White);
                    float brightness = 0, mix = 1;
                    CountdownOverlay.SampleBackground(frame, window, Color.Lime, ref brightness, ref mix);
                    chk("智能调色白底恢复绿字并同步压暗辅助文字", brightness == 1 && mix == 0, "");
                    chk("白底保留荧光绿，仅白字换色", SampleTimerChannel(frame, window, 1, Color.Lime) == 0
                        && SampleTimerChannel(frame, window, 0, Color.White) == 1, "");
                    g.Clear(Color.FromArgb(0,145,0));
                    chk("深绿底已有亮度差，保留荧光绿", SampleTimerChannel(frame, window, 1, Color.Lime) == 0, "");
                    g.Clear(Color.FromArgb(255,175,175));
                    chk("粉底亮红换黄无对比收益，保留原色", SampleTimerChannel(frame, window, 0, CountdownOverlay.TimerPalette[5]) == 0, "");
                    g.Clear(Color.FromArgb(185,185,185));
                    chk("浅灰底白字亮度差不足时换色", SampleTimerChannel(frame, window, 0, Color.White) == 1, "");
                    g.Clear(Color.Black);
                    g.FillRectangle(Brushes.Lime, 0, 0, 40, 68);
                    chk("局部绿光占约三成时不反复切色", SampleTimerChannel(frame, window, 0, Color.Lime) == 0
                        && SampleTimerChannel(frame, window, 1, Color.Lime) == 1, "");
                    g.Clear(CountdownOverlay.AlternateColor(Color.Lime));
                    g.FillRectangle(Brushes.Lime, 0, 0, 84, 68);
                    chk("原色与备用色各半时保留原色", SampleTimerChannel(frame, window, 0, Color.Lime) == 0, "");
                }
            }
            double minimum = 21;
            foreach (Color preset in CountdownOverlay.TimerPalette)
                for (int i = 0; i <= 100; i++)
                {
                    Color text = CountdownOverlay.TimerTextColor(preset, false, i/100f);
                    double fg = CountdownOverlay.RelativeLight(text)+.05;
                    double bg = CountdownOverlay.RelativeLight(CountdownOverlay.ContrastOutline(text))+.05;
                    minimum = Math.Min(minimum, Math.Max(fg,bg)/Math.Min(fg,bg));
                }
            chk("倒计时各色渐变时字色与描边理论对比度至少 4.5", minimum >= 4.5, minimum.ToString("F2"));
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
        var due = TimerChainPreset.FindNextUpcomingNode(nStd, 700);
        TimerChainPreset.EvaluateTimeline(nStd, 690, 0, out tc, out tf, out tl);
        chk("同时触发的两条提醒在预告和当前标注中均可见",due != null && due.LabelText.Contains("事件②")
            && due.LabelText.Contains("刷支援") && tl.Contains("事件②") && tl.Contains("刷支援")
            && nStd.TrueForAll(n => !n.LabelText.Contains(" · ")), tl);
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
