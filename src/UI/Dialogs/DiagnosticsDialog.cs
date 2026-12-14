using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    // DEVMODEW 的显示字段。只查询当前模式，不改变进程的 DPI 感知设置。
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    struct DiagnosticDisplayMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
        [FieldOffset(184)] public uint Frequency;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplaySettings(string device, int mode, ref DiagnosticDisplayMode data);

    static string DisplaySummary()
    {
        var screen = Native.GetTargetScreenBounds();
        var mode = new DiagnosticDisplayMode { Size = (ushort)Marshal.SizeOf(typeof(DiagnosticDisplayMode)) };
        string logical = "逻辑尺寸 " + screen.Width + " × " + screen.Height;
        if (!EnumDisplaySettings(Screen.FromRectangle(screen).DeviceName, -1, ref mode)) return logical;
        return mode.Width + " × " + mode.Height + (mode.Frequency > 1 ? " @ " + mode.Frequency + " Hz" : "")
            + (mode.Width != screen.Width || mode.Height != screen.Height ? "（" + logical + "）" : "");
    }

    // 仅拼接固定文案和数值；不读取日志、窗口标题、服务器标识或用户自定义文本。
    string RuntimeSummary()
    {
        var s = new StringBuilder();
        s.Append("RX 工具箱 · 玩家版 ");
        s.Append(AppInfo.APP_VERSION).Append(Program.IsDev ? " DEV" : "").Append("   ").AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        s.AppendFormat("显示器：{0} 台   目标屏幕：{1}\r\n", Screen.AllScreens.Length, DisplaySummary());
        IntPtr game = Native.FindGameWindow();
        s.AppendLine("游戏窗口：" + (game == IntPtr.Zero ? "未识别到" : Native.IsIconic(game) ? "已最小化，可能无法识屏" : "已识别"));
        var missing = new List<string>();
        var duplicate = new List<string>();
        for (int id = 1; id <= HK_COUNT; id++)
        {
            if (DuplicateBinding(id)) duplicate.Add(HKFunc[id-1]);
            else if (!hotkeysOff && !hotkeysGameOnly && id < HK_OFFSET_DOWN && !hkRegistered[id]) missing.Add(HKFunc[id-1]);
        }
        s.AppendLine("热键：" + (hotkeysOff ? "已暂停" : hotkeysGameOnly ? "仅游戏前台" : missing.Count > 0 ? "部分转为轮询" : "全局注册正常")
            + "   总开关：" + (hkRegistered[HK_TOGGLE_ID] ? "已注册" : "未注册，请用工具栏暂停或恢复"));
        if (duplicate.Count > 0) s.AppendLine("重复已停用：" + string.Join("、", duplicate));
        if (missing.Count > 0) s.AppendLine("未注册：" + string.Join("、", missing));
        if (cardStore.Shortcuts.Count > 0)
        {
            int blocked = 0;
            foreach (var card in cardStore.Shortcuts) if (CardKeyConflict(card).Length > 0) blocked++;
            s.AppendFormat("卡片快捷键：{0} 个（{1}）   冲突停用：{2}\r\n", cardStore.Shortcuts.Count, hotkeysOff ? "已暂停" : "仅游戏前台", blocked);
        }
        s.AppendLine("自定义按键：" + (hotkeysOff ? "已暂停" : !macrosEnabled ? "关闭" : macrosGameOnly ? "仅游戏前台" : "已开启") + "   冲突：" + macroConflicts.Count);
        s.AppendLine("挤服：" + joinSession.Summary()
            + "   最后一局等待：" + (joinAlerts.Wait ? joinAlerts.WaitMinutes + " 分钟" : "关闭") + "   重启提醒：" + (joinAlerts.Enabled ? "开启" : "关闭"));
        if (joinSession.Active && joinSession.Watching) s.AppendFormat("本次人数查询：成功 {0} 次，失败 {1} 次\r\n", joinSession.OkCount, joinSession.FailCount);
        s.AppendLine("自动倒计时：" + (!timerAutoSync ? "关闭" : IsTimerAutoFollowMode() ? (string.IsNullOrWhiteSpace(mySteamName) ? "未设置昵称" : "自动跟服") : "手动选服") + "   校准：" + timerAutoOffsetSec + " 秒");
        var round = timerAutoSync ? GetTimerAutoRoundState() : null;
        if (!timerAutoSync)
            foreach (var item in srvRoundMap.Values)
                if (item != null && (round == null || round.ReceivedTicks < item.ReceivedTicks)) round = item;
        string source = timerAutoSync ? "目标服" : "最近回合样本";
        if (round == null) s.AppendLine(source + "：暂无数据");
        else
        {
            long now = Stopwatch.GetTimestamp();
            s.AppendLine(source + "：" + (round.Direct ? "直连" : "代理") + (round.IsCachedFallback ? "（缓存）" : "")
                + "   样本年龄 " + round.Age(now) + " 秒   请求耗时 " + round.RequestMs + " ms"
                + (round.Age(now) > round.ValidForSec ? "   已过期" : round.WaitingForOutcome(now) ? "   5K 等待结局" : ""));
        }
        if (srvStatusBackoffUntil > DateTime.Now) s.AppendLine("最近一次回合查询失败，等待重试");
        s.AppendLine("准星：" + (overlay.Visible ? "显示" : "隐藏") + "   " + (overlay.CustomImage == null ? Overlay.Styles[overlay.StyleIndex] + "   缩放 " + overlay.ScalePct + "%" : "图片") + "   共 " + crossPresets.Count + " 套");
        return s.ToString();
    }

    void ShowDiagnostics()
    {
        using (var form = new Form { Text = "运行诊断", ClientSize = new Size(570, 482), Font = Font,
            StartPosition = FormStartPosition.CenterParent, AutoScaleMode = AutoScaleMode.None, FormBorderStyle = FormBorderStyle.FixedDialog,
            ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false })
        {
            var report = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Left = 16, Top = 46,
                Width = 538, Height = 368, Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Regular) };
            var refresh = new Button { Text = "重新检查", Left = 16, Top = 430, Width = 104, Height = 34 };
            var copy = new Button { Text = "复制诊断信息", Left = 214, Top = 430, Width = 128, Height = 34 };
            var save = new Button { Text = "导出文本…", Left = 350, Top = 430, Width = 106, Height = 34 };
            var close = new Button { Text = "关闭", Left = 464, Top = 430, Width = 90, Height = 34, DialogResult = DialogResult.Cancel };
            form.Controls.AddRange(new Control[] { new Label { Left = 16, Top = 16, Width = 538, Text = "仅查看本机和已有同步状态，不联网。报告不含昵称、地址、文件路径或日志原文。" }, report, refresh, copy, save, close });
            form.CancelButton = close;
            Action check = delegate {
                refresh.Enabled = copy.Enabled = save.Enabled = false;
                report.Text = "正在检查本地资源…";
                string summary;
                try { summary = RuntimeSummary(); }
                catch { summary = "未能获取完整的运行状态，请重新检查。\r\n"; }
                string[] images = crossPresets.ConvertAll(delegate(CrosshairPreset p) { return p.CustomImagePath; }).ToArray();
                var snapshot = paths;
                ThreadPool.QueueUserWorkItem(delegate {
                    string local = LocalHealth.Inspect(snapshot, images);
                    SafeBeginInvoke(delegate {
                        if (form.IsDisposed || !form.Visible) return;
                        report.Text = summary + "\r\n" + local;
                        report.SelectionStart = 0; report.ScrollToCaret();
                        refresh.Enabled = copy.Enabled = save.Enabled = true;
                    });
                });
            };
            refresh.Click += delegate { check(); };
            copy.Click += delegate { CopyToClipboard("诊断信息", report.Text); };
            save.Click += delegate {
                using (var picker = new SaveFileDialog { Filter = "文本文件|*.txt", FileName = "RX运行诊断-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt" })
                {
                    if (picker.ShowDialog(form) != DialogResult.OK) return;
                    if (!TextFile.AtomicWriteText(picker.FileName, report.Text)) MessageBox.Show(form, "无法保存报告，请更换目录重试。", "运行诊断");
                    else toast.ShowText("已导出诊断报告");
                }
            };
            form.Shown += delegate { check(); };
            ThemeDialog(form); form.ShowDialog(this);
        }
    }
}
