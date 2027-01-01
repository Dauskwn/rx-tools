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
    // ---------------- 更新日志 ----------------
    const string FeedbackDiagFix205Changes =
        "意见反馈新增「预览摘要」入口，提交前可直观查看并复制本次附带的脱敏环境与错误摘要~" +
        "修复高分屏缩放下环境摘要 DPI 误报 100% 以及 Win10/Win11 系统版本误报为 6.2.9200 的问题~" +
        "改进反馈日志尾部截取与路径脱敏，兼容正反斜杠路径并避免大日志截断产生首行残缺或乱码";

    const string HardeningAndFeedback204Changes =
        "意见反馈支持默认勾选附带脱敏环境与最近错误摘要，遇到挤服、美化包或更新异常时更方便快速定位问题~" +
        "自动更新新增安装包结构、版别与版本号防错包校验，避免下载异常或误替换~" +
        "加固外部链接打开、压缩包路径与远程图片地址校验，提升日常使用安全性";

    const string NetworkAndStability203Changes =
        "新增国内状态中转线路，服务器回合数与自动倒计时加载更快、连接更稳~" +
        "在线更新与服务器列表接入国内加速源，与原有线路自动互备，改善晚高峰下载慢或断流的问题~" +
        "修复 GMod 进服加载插件或读图无响应时，自动进服的后台画面识别可能一并卡住的问题~" +
        "美化管理自动跳过含异常软链接或受限目录的第三方插件，不再因单个无关插件打不开美化库~" +
        "改善部分压缩包路径、异常文件头与组合暂存清理的兼容性，减少导入报错和残留临时文件~" +
        "加固自定义卡片与配置保存的落盘保护，提升意见反馈在旧系统网络环境下的提交成功率";

    const string AddonReleaseChanges =
        "新增美化管理，拖入 ZIP、RAR、7Z、GMA 或文件夹，也能从本地创意工坊导入~" +
        "可托管已有美化包，将常用搭配保存为方案，点击「应用更改」切换~" +
        "应用前可查看启停清单和资源冲突，支持从最近 20 次应用历史找回搭配~" +
        "两套广播可按场景挑选、对比试听，生成独立组合包，原包保留~" +
        "支持预览模型和贴图，试听音乐可暂停、拖动进度和调整音量~" +
        "支持批量卸载、从回收区恢复或彻底删除，方案中的缺失项可单独清理~" +
        "挤服助手新增 Gura_A、MC升级和钢管落地，支持导入 MP3、M4A 和 FLAC 短音效~" +
        "可在工具箱内提交问题和建议，无需登录，联系方式选填";

    const string December15Changes =
        "挤服可设置最后一局还剩几分钟时等下一轮，重启提醒可单独开启~" +
        "开启失败重试后，确认满员或连接重试耗尽时可提前恢复空位监测~" +
        "修复部分系统缩放下识别不到满员弹窗的问题，改善小窗口和超宽屏识别~" +
        "优化自动倒计时跟服和同步，减少切服后仍显示上一服时间的情况~" +
        "Page Up / Page Down 只微调当前阶段，核弹单独校准，换局自动重置~" +
        "准星新增 20 套精选方案，支持 RX 码和 PNG 分享，导入默认保留原方案~" +
        "卡片快捷键可只复制，也可先打开游戏聊天框，松键粘贴、手动发送~" +
        "可勾选文本和图片卡片，打包成 .rxpack 分享或批量导入~" +
        "优化深色主题和小窗口布局，右下角左键切换深浅色，右键选择跟随系统~" +
        "修复多处卡片保存、图片管理和备份恢复问题，减少异常时的数据丢失";

    const string December13Changes =
        "服务器列表支持筛选和置顶，筛选后已勾选的服务器仍会参与监测~" +
        "优化进服画面识别，减少游戏正在加载时重复发起连接的情况~" +
        "自动倒计时跟服更准，在游戏或倒计时页可用 Page Up 加 1 秒、Page Down 减 1 秒~" +
        "误删卡片后 10 秒内可按 Ctrl+Z 撤销，分组和星标一并恢复~" +
        "改进卡片拖动排序，重启工具箱后记住上次的卡片视图~" +
        "设置中可选择启动页，调整屏幕提示的位置、字号、时长和透明度~" +
        "改善小窗口下的导航和卡片布局，加快设置页和关于页首次打开速度~" +
        "修复切出游戏或关闭热键后，按键宏可能仍按住目标键的问题";

    const string Common208 =
        "新增消息公告，可查看服务器按键变动提醒，点「我知道了」后同一条不再重复提醒~" +
        "美化管理用黄色标出待启用的包，用红色标出待禁用的包，应用前更容易核对~" +
        "减少挤服助手从任务栏还原时的卡顿和画面撕裂~" +
        "改善连续识屏时对短暂加载进度条的识别，降低重复连接的可能~" +
        "自定义按键与滤镜快捷键冲突时会提示，避免两个功能一起触发~" +
        "修复长按热键时可能连续触发的问题~" +
        "倒计时有多条事件同时触发时，预告和当前提醒都能看到完整列表";

    const string Admin208 =
        "指令表从 122 条扩充到 238 条，按用途分组，常用反向指令紧跟在对应指令后~" +
        "指令备注补充聊天别名和未测试提示，移除开发者专属指令~" +
        "修正 19 条 SCP 聊天刷新指令的大小写，解决部分角色刷不出来的问题~" +
        "Alt+K 支持用全角 ＠ 选人，韩文昵称更容易搜到，复制时保留原名";

    const string Timer207Changes =
        "自动倒计时支持分别编辑常规 17 分钟和 5K 18 分钟时间链，实战提醒跟随服务器模式切换~" +
        "倒计时悬浮窗可拖动定位，自动倒计时可显示服务器和剩余局数~" +
        "新增智能调色，数字与背景撞色时平滑换色，辅助文字随明暗调整~" +
        "调整倒计时按钮位置，切换计时模式后悬浮窗开关仍在原处~" +
        "新增 MIO 工坊资源检查，可筛选缺失或待更新的资源并打开对应工坊页面~" +
        "加快美化包较多时打开回收区的速度~" +
        "挤服助手显示重试保护等待状态，减少无效查询~" +
        "新版本提醒移到侧栏，避免与进服提示轮播~" +
        "高分屏可在设置中开启「增强界面清晰度」，重启后生效~" +
        "关于与更新页支持按本机程序哈希查询卡巴斯基检测报告";

    const string Filter206Changes =
        "新增「画面滤镜」功能，支持自动提亮暗处场景、手动切换多套预设并对比效果；同步提供 Breach HUD 保护（实验），减轻体力条、角色名与血量过曝，并兼容 Magpie 等比放大~" +
        "自动进服查询间隔默认升级为 0.5 秒，更快识别满员弹窗并继续找空位（同服保留 30 秒冷却保护）；识屏不清时可结合游戏昵称核对在线名单防止加载期间重复连入，遇到密码错误、封禁或版本不兼容时自动停止并提示原因，同时禁止多开重复挤服~" +
        "自定义复制新增「RX 图床配额管理」，可随时查看当前 IP 已用额度与云端图片列表，并支持一键销毁闲置云图退还配额~" +
        "意见反馈支持直接按 Ctrl+V 粘贴截图（自动上传并插入直链），并优化无代理直连兜底与含空格用户名路径脱敏~" +
        "优化左侧导航分组与窄窗口布局体验，并修复配置、收藏与自定义卡片读取异常时可能被空内容覆盖的问题";

    // 格式：版本|日期|第一条~第二条~…（用 ~ 分行）
    static readonly string[] CHANGELOG = new string[]
    {
        "1.9.11|2027-01-01|修复挤服助手刷新服务器信息时，列表短暂闪白的问题。~修复鼠标划过服务器列表时，勾选框、星标和文字偶尔闪烁的问题。",
        "1.9.10|2027-01-01|修复开启增强缩放后，鼠标划过挤服助手时勾选框、星标和人数色块消失或错行的问题。",
        "1.9.9|2027-01-01|修复挤服助手中勾选框、星标偶尔消失的问题。点击勾选框或服务器行均可切换勾选，双击只切换一次。",
        "1.9.8|2026-12-29|" + Common208,
        "1.9.7|2026-12-20|" + Timer207Changes,
        "1.9.6|2026-12-18|" + Filter206Changes,
        "1.9.5|2026-12-16|" + FeedbackDiagFix205Changes,
        "1.9.4|2026-12-16|" + HardeningAndFeedback204Changes,
        "1.9.3|2026-12-15|" + NetworkAndStability203Changes,
        "1.9.2|2026-12-15|" + AddonReleaseChanges,
        "1.9.1|2026-12-15|" + December15Changes,
        "1.9.0|2026-12-13|" + December13Changes,
        "1.8.4|2026-12-11|" +
            "倒计时新增置顶固定预设「自动倒计时」：在设置页填好你的游戏昵称后，开启即可自动跟随所在服务器并实时同步回合倒计时，支持 5K（18 分钟）与常规模式（17 分钟）自动切换、±秒校准微调（默认 -10 秒对齐游戏显示）以及「显示事件预告」提醒~" +
            "倒计时面板将字号、颜色、屏幕位置、偏移与胶囊背板收纳进「⚙ 悬浮窗设置…」弹窗，让下方时间轴与事件列表更宽敞~" +
            "自动进服新增「0.5 秒」极速检测档位；优化加载画面识屏容错与 35 秒冷却末期双次确认，避免进服读条期间被误踢回主菜单",
        "1.8.3|2026-12-10|" +
            "新增「自动进服（默认）」模式，防服务器 30 秒挤服冷却：满员期间只在后台查人数不发连接指令，有空位再通过 Steam 自动进服；支持设置有没有 VIP（默认有 VIP 有空位即进，无 VIP 自动避开 8 个预留位）、1~3 秒检测频率，以及触发后直接停止或失败后重试（选“失败后重试”时只要游戏别最小化，切到后台也能自动判断是否进服）~" +
            "原本的连按回车、单一 IP、多服轮询收进「古法挤服」里，方便需要时切换~" +
            "服务器列表新增「回合」一列，一眼看清各服剩余局数和本局倒计时，支持点表头排序；地址列也拉宽了，端口号能完整显示~" +
            "提升了在线更新与图床传图的安全性，减少异常链接或坏图带来的风险",
        "1.8.2|2026-12-08|" +
            "新增「自定义按键」功能：可自由组合触发键与目标按键，内置按 = 自动奔跑等预设，按 S、切出游戏或退出时自动松键防卡键~" +
            "「自定义文案」升级为「自定义复制」，新增图片和动图（GIF）快捷发送：支持选文件、窗内 Ctrl+V 粘贴或拖入建卡，静态图存本地随时复制进游戏粘贴，动图自动上传生成直链且支持删图退回额度，并附带两张样例图片~" +
            "更新倒计时默认标注预设，优化挤服页高缩放下的排版，并修复卡片右键误触发复制及文本框冗余右键菜单问题",
        "1.8.1|2026-11-23|" +
            "界面升级为可收起的左侧导航栏和独立「设置」页：支持点底部状态栏快捷切换准星/主题/热键，新增关闭窗口时最小化到托盘~" +
            "屏幕准星新增多套方案卡片（支持保存/新建/改名）和位置微调；挤服列表新增「同步线上」按钮，自动合并最新服务器（重复 IP 会保留你自己的备注）~" +
            "优化了进服识别流畅度，提升了自动更新与自定义卡片的使用体验",
        "1.8.0|2026-11-17|" +
            "调整主界面结构，「挤服助手」「屏幕准星」「倒计时」「自定义」「关于」平铺直达，右上角常驻关闭热键、查看日志和热键设置按钮~" +
            "自定义页支持按标题与内容关键词实时筛选卡片；完善软件内检查更新与失败回滚保护",
        "1.7.5|2026-11-17|" +
            "新增「倒计时」桌面悬浮窗功能：支持多套预设方案，可自定义变色、闪烁频率与文字提醒，新增 F9 / Ctrl+F9 / F10 热键控制~" +
            "新增三档界面主题（护眼浅色 / 跟随系统 / 夜间深色），修复切换分辨率时的列表黑块并精简底栏",
        "1.7.3|2026-11-15|" +
            "提高了挤服识别游戏加载画面的准确度，并在日志中记录识别过程方便排查",
        "1.7.1|2026-11-15|" +
            "新增「关闭热键 (Ctrl+F10)」功能，临时将热键让给其他软件，下次打开自动恢复",
        "1.5.0|2026-11-15|" +
            "挤服助手支持三种模式与实时人数查询；后台识别进服不卡界面；支持导入自定义准星图片",
    };

    static string StripWarnChangelogLine(string raw, out bool isWarn)
    {
        string s = (raw ?? "").TrimStart();
        if (s.StartsWith("!!", StringComparison.Ordinal))
        {
            isWarn = true;
            return s.Substring(2).TrimStart();
        }
        isWarn = s.StartsWith("【重要提醒", StringComparison.Ordinal) || s.StartsWith("⚠", StringComparison.Ordinal);
        return raw ?? "";
    }

    // 一块滚动面板绘制全部日志，避免首次打开时逐行创建窗口。
    sealed class LogView : Panel
    {
        internal readonly List<LogLine> Lines = new List<LogLine>();
        internal string Version, Notes;
        internal int LayoutWidth;
        internal LogView() { DoubleBuffered = true; ResizeRedraw = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int offset = AutoScrollPosition.Y;
            foreach (LogLine line in Lines)
            {
                Rectangle r = line.Bounds;
                r.Offset(0, offset);
                if (r.Bottom < e.ClipRectangle.Top) continue;
                if (r.Top > e.ClipRectangle.Bottom) break;
                if (line.Warning)
                {
                    using (var b = new SolidBrush(ThemePalette.WarningSoft)) e.Graphics.FillRectangle(b, r);
                    using (var b = new SolidBrush(ThemePalette.Warning)) e.Graphics.FillRectangle(b, r.X, r.Y, 4, r.Height);
                    r.Inflate(-10, -5);
                }
                var color = line.Warning ? (IsDark ? ThemePalette.Warning : Color.FromArgb(166, 56, 12))
                    : line.Highlight ? ThemePalette.Success : line.Heading ? ThemePalette.AccentSoftFg : ThemePalette.TextSecondary;
                TextRenderer.DrawText(e.Graphics, line.Text, line.Font, r, color, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
        }
    }

    sealed class LogLine
    {
        internal Rectangle Bounds;
        internal string Text;
        internal Font Font;
        internal bool Heading, Highlight, Warning;
    }

    int AddLogBlock(LogView host, int y, string ver, string date, string[] lines, bool highlight, int w)
    {
        Font fVer = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Bold);
        Font fLine = TrackFont("Microsoft YaHei UI", 9f, FontStyle.Regular);
        Font fWarn = TrackFont("Microsoft YaHei UI", 9f, FontStyle.Bold);

        host.Lines.Add(new LogLine { Text = ver + "    " + date, Font = fVer, Bounds = new Rectangle(10, y, w - 20, 22), Heading = true, Highlight = highlight });
        y += 24;

        for (int i = 0; i < lines.Length; i++)
        {
            if (string.IsNullOrEmpty(lines[i])) continue;
            bool isWarn;
            string lineText = StripWarnChangelogLine(lines[i], out isWarn);
            if (isWarn)
            {
                int cardW = Math.Max(260, w - 28);
                int textW = Math.Max(200, cardW - 22);
                Size sz = TextRenderer.MeasureText(lineText, fWarn, new Size(textW, 4000),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                int cardH = Math.Max(30, sz.Height + 12);

                host.Lines.Add(new LogLine { Text = lineText, Font = fWarn, Warning = true, Bounds = new Rectangle(12, y, cardW, cardH) });
                y += cardH + 6;
                continue;
            }

            string text = "· " + lineText;
            Size nsz = TextRenderer.MeasureText(text, fLine, new Size(w - 34, 4000),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int height = Math.Max(20, nsz.Height + 4);
            host.Lines.Add(new LogLine { Text = text, Font = fLine, Bounds = new Rectangle(14, y, w - 34, height), Highlight = highlight });
            y += height + 2;
        }
        y += 8;
        return y;
    }

    void RenderChangelog()
    {
        if (changelogHost == null || changelogHost.IsDisposed) return;
        int w = Math.Max(320, changelogHost.Width - SystemInformation.VerticalScrollBarWidth - 4);
        if (changelogHost.LayoutWidth == w && changelogHost.Version == updLatestVersion && changelogHost.Notes == updLatestNotes)
        {
            changelogHost.Invalidate();
            return;
        }
        changelogHost.SuspendLayout();
        try
        {
            changelogHost.Lines.Clear();
            int y = 8;

            // 远端有更新时，把它的说明放在最上面
            if (!string.IsNullOrEmpty(updLatestVersion) && CompareVersion(updLatestVersion, AppInfo.APP_VERSION_NUM) > 0)
            {
                string[] nl = string.IsNullOrEmpty(updLatestNotes)
                    ? new string[] { "（对方没写更新说明）" }
                    : updLatestNotes.Replace("\r\n", "\n").Split('\n');
                y = AddLogBlock(changelogHost, y, "v" + updLatestVersion, "新版本，可下载", nl, true, w);
            }

            for (int i = 0; i < CHANGELOG.Length; i++)
            {
                string[] parts = CHANGELOG[i].Split('|');
                if (parts.Length < 3) continue;
                string ver = parts[0], date = parts[1];
                string[] lines = parts[2].Split('~');
                bool cur = (CompareVersion(ver, AppInfo.APP_VERSION_NUM) == 0);
                y = AddLogBlock(changelogHost, y, "v" + ver, date + (cur ? "    当前版本" : ""), lines, false, w);
            }

            bool newVersion = changelogHost.Version != updLatestVersion;
            changelogHost.Version = updLatestVersion;
            changelogHost.Notes = updLatestNotes;
            changelogHost.LayoutWidth = w;
            changelogHost.AutoScrollMinSize = new Size(0, y + 8);
            if (newVersion) changelogHost.AutoScrollPosition = Point.Empty;
            changelogHost.Invalidate();
        }
        catch (Exception ex) { Native.LogWarn("RenderChangelog", ex); }
        finally { changelogHost.ResumeLayout(); }
    }

    // ---------------- 关于 / 更新 ----------------
    int AddAboutSection(Panel host, string text, int x, int y, int w)
    {
        var lbl = new Label();
        lbl.Text = text;
        lbl.Font = TrackFont("Microsoft YaHei UI", 11f, FontStyle.Bold);
        lbl.ForeColor = Color.FromArgb(28, 60, 110);
        lbl.SetBounds(x, y, w, 26);
        lbl.UseMnemonic = false;
        host.Controls.Add(lbl);

        var line = new Panel();
        line.BackColor = Color.FromArgb(226, 234, 245);
        line.SetBounds(x, y + 27, w, 1);
        host.Controls.Add(line);
        return y + 38;
    }

    Label AddAboutText(Panel host, string text, int x, int y, int w, Font f, Color c, int h)
    {
        var lbl = new Label();
        lbl.Text = text;
        lbl.Font = f;
        lbl.ForeColor = c;
        lbl.SetBounds(x, y, w, h);
        lbl.UseMnemonic = false;
        host.Controls.Add(lbl);
        return lbl;
    }

    int AddAboutPara(Panel host, string text, int x, int y, int w, Font f, Color c)
    {
        Size sz = TextRenderer.MeasureText(text, f, new Size(w, 4000),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        var lbl = new Label();
        lbl.Text = text;
        lbl.Font = f;
        lbl.ForeColor = c;
        lbl.SetBounds(x, y, w, Math.Max(22, sz.Height + 8));
        lbl.UseMnemonic = false;
        host.Controls.Add(lbl);
        return y + lbl.Height + 4;
    }

    Panel BuildAboutPage()
    {
        var page = new Panel();
        page.Text = "关于";
        page.BackColor = Color.White;

        var host = new Panel();
        host.Dock = DockStyle.Fill;
        host.AutoScroll = true;
        host.BackColor = Color.White;
        page.Controls.Add(host);
        navRail.UpdateRequested += delegate
        {
            SwitchNavPage("about");
            host.AutoScrollPosition = Point.Empty;
        };

        Font fBody = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
        Font fSmall = TrackFont("Microsoft YaHei UI", 9f, FontStyle.Regular);
        Font fHint = TrackFont("Microsoft YaHei UI", 9f, FontStyle.Italic);
        Color cBody = Color.FromArgb(58, 68, 84);
        Color cHint = Color.FromArgb(150, 158, 170);

        int x = 20, w = 700, y = 16;

        var t1 = new Label();
        t1.Text = "RX 工具箱" + AppInfo.APP_EDITION_SUFFIX;
        t1.Font = TrackFont("Microsoft YaHei UI", 17f, FontStyle.Bold);
        t1.ForeColor = Color.FromArgb(26, 58, 104);
        t1.SetBounds(x, y, w, 38);
        t1.UseMnemonic = false;
        host.Controls.Add(t1);
        y += 42;

        var t2 = new Label();
        t2.Text = AppInfo.APP_VERSION + " · 构建 " + AppInfo.APP_BUILD_DATE + " · 单文件绿色版，免安装";
        t2.Font = fBody;
        t2.ForeColor = Color.FromArgb(112, 124, 142);
        t2.SetBounds(x, y, w, 24);
        t2.UseMnemonic = false;
        host.Controls.Add(t2);
        y += 34;

        // ---------- 程序更新 ----------
        y = AddAboutSection(host, "程序更新", x, y, w);

        lblUpdState = AddAboutText(host, "尚未检查", x + 2, y, w - 4, fBody, cBody, 24);
        y += 30;

        btnUpdCheck = new Button();
        btnUpdCheck.Text = "检查更新";
        btnUpdCheck.FlatStyle = FlatStyle.Flat;
        btnUpdCheck.FlatAppearance.BorderColor = Color.FromArgb(180, 205, 238);
        btnUpdCheck.SetBounds(x + 2, y, 128, 34);
        btnUpdCheck.Click += delegate { CheckUpdate(true); };
        host.Controls.Add(btnUpdCheck);

        btnUpdOpen = new ToolActionButton();
        btnUpdOpen.Text = "立即更新";
        btnUpdOpen.FlatStyle = FlatStyle.Flat;
        btnUpdOpen.FlatAppearance.BorderColor = Color.FromArgb(180, 205, 238);
        btnUpdOpen.SetBounds(x + 140, y, 128, 34);
        btnUpdOpen.Enabled = false;
        btnUpdOpen.Click += delegate { StartSelfUpdate(); };
        host.Controls.Add(btnUpdOpen);

        var btnUpdHelp = new Button();
        btnUpdHelp.Text = "?";
        btnUpdHelp.Font = TrackFont("Microsoft YaHei UI", 11f, FontStyle.Bold);
        btnUpdHelp.FlatStyle = FlatStyle.Flat;
        btnUpdHelp.FlatAppearance.BorderColor = Color.FromArgb(180, 205, 238);
        btnUpdHelp.SetBounds(x + 274, y, 32, 34);
        btnUpdHelp.Click += delegate { ShowUpdateHelp(); };
        var tipHelp = new ToolTip(uiComponents);
        tipHelp.SetToolTip(btnUpdHelp, "更新下载不保证稳定，点这里看说明");
        host.Controls.Add(btnUpdHelp);

        var btnMoreSettings = new Button();
        btnMoreSettings.Text = "更多设置…";
        btnMoreSettings.FlatStyle = FlatStyle.Flat;
        btnMoreSettings.FlatAppearance.BorderColor = Color.FromArgb(180, 205, 238);
        btnMoreSettings.SetBounds(x + 318, y, 128, 34);
        btnMoreSettings.Click += delegate { SwitchNavPage("settings"); };
        host.Controls.Add(btnMoreSettings);
        var btnReleases = new Button();
        btnReleases.Text = "GitHub 发布页";
        btnReleases.FlatStyle = FlatStyle.Flat;
        btnReleases.FlatAppearance.BorderColor = Color.FromArgb(180, 205, 238);
        btnReleases.SetBounds(x + 456, y, 168, 34);
        btnReleases.Click += delegate { TryOpenHttpUrl("https://github.com/Dauskwn/rx-tools/releases"); };
        host.Controls.Add(btnReleases);
        y += 42;

        var btnReport = new Button { Text = "卡巴斯基查验", FlatStyle = FlatStyle.Flat };
        btnReport.FlatAppearance.BorderColor = Color.FromArgb(180, 205, 238);
        btnReport.SetBounds(x + 2, y, 128, 34);
        btnReport.Click += delegate { ShowOpenTip(); };
        host.Controls.Add(btnReport);
        AddAboutText(host, "查看本机程序的 SHA-256，可按哈希查询 OpenTip 报告。", x + 140, y + 6,
            w - 144, fSmall, cBody, 24);
        y += 42;

        AddAboutText(host, "更新日志", x + 2, y, 120, fSmall, Color.FromArgb(110, 122, 140), 22);
        y += 24;

        changelogHost = new LogView();
        changelogHost.BackColor = Color.FromArgb(248, 250, 253);
        changelogHost.BorderStyle = BorderStyle.FixedSingle;
        changelogHost.AutoScroll = true;
        changelogHost.SetBounds(x + 2, y, w - 10, 196);
        changelogHost.Resize += delegate { RenderChangelog(); };
        host.Controls.Add(changelogHost);
        RenderChangelog();
        y += 208;      // 与面板高度 196 对齐，别把下方标题压住

        // ---------- 声明 ----------
        y = AddAboutSection(host, "声明", x, y, w);

        AddAboutText(host, "使用范围", x + 2, y, w - 4, fSmall, Color.FromArgb(110, 122, 140), 20);
        y += 22;
        y = AddAboutPara(host, "适用于 Garry's Mod 玩家日常游玩与对局辅助（倒计时内置标准预设适配 Breach 玩法，可自由修改新建）。",
            x + 2, y, w - 14, fBody, cBody);

        AddAboutText(host, "用途", x + 2, y, w - 4, fSmall, Color.FromArgb(110, 122, 140), 20);
        y += 22;
        y = AddAboutPara(host, "提供服务器 A2S 状态探测与自动挤服（支持系统 OCR 识别进服）、桌面置顶透明准星、点击穿透对局倒计时与自定义常用文本快捷复制等功能。",
            x + 2, y, w - 14, fBody, cBody);

        AddAboutText(host, "授权", x + 2, y, w - 4, fSmall, Color.FromArgb(110, 122, 140), 20);
        y += 22;
        y = AddAboutPara(host, "本程序代码按 MIT License 开源免费发布，允许自由使用、修改与再分发（需保留原作者版权及许可声明）。\n官方从未授权任何收费版本，请勿从付费或倒卖渠道购买。",
            x + 2, y, w - 14, fBody, cBody);

        AddAboutText(host, "开源", x + 2, y, w - 4, fSmall, Color.FromArgb(110, 122, 140), 20);
        y += 22;
        y = AddAboutPara(host, "源码完全公开于 GitHub，可自行编译核对，也欢迎提问题、提改进：",
            x + 2, y, w - 14, fBody, cBody);

        var lnkRepo = new LinkLabel();
        const string RepoUrl = "https://github.com/Dauskwn/rx-tools";
        lnkRepo.Text = RepoUrl;
        lnkRepo.Font = fBody;
        lnkRepo.LinkColor = Color.FromArgb(38, 100, 190);
        lnkRepo.ActiveLinkColor = Color.FromArgb(20, 70, 150);
        lnkRepo.VisitedLinkColor = Color.FromArgb(38, 100, 190);
        lnkRepo.LinkBehavior = LinkBehavior.HoverUnderline;
        lnkRepo.AutoSize = true;
        lnkRepo.SetBounds(x + 2, y + 4, 460, 22);
        lnkRepo.LinkClicked += delegate
        {
            try { using (var p = System.Diagnostics.Process.Start(RepoUrl)) { } }
            catch (Exception ex) { Native.LogWarn("OpenRepoUrl", ex); }
        };
        host.Controls.Add(lnkRepo);
        y += 30;

        AddAboutText(host, "免责", x + 2, y, w - 4, fSmall, Color.FromArgb(110, 122, 140), 20);
        y += 22;
        y = AddAboutPara(host, "因使用本工具产生的任何直接或间接后果，作者不承担任何责任。游戏内行为请遵守各服务器规则。\n若本工具存在侵权、违反服务器规则的行为，请联系作者进行修改或删除处理。",
            x + 2, y, w - 14, fBody, cBody);
        y += 10;
        // ---------- 署名与鸣谢 ----------
        y = AddAboutSection(host, "署名与鸣谢", x, y, w);
        AddAboutText(host, "作者：暮嵐拂晓", x + 2, y, w - 4, fBody, cBody, 22);
        y += 24;
        AddAboutText(host, "感谢所有参与测试并提出改进建议的玩家朋友", x + 2, y, w - 4, fHint, cHint, 22);
        y += 26;


        // ---------- 反馈 ----------
        y = AddAboutSection(host, "反馈", x, y, w);
        var feedback = new Button { Text="提交意见反馈", FlatStyle=FlatStyle.Flat };
        feedback.SetBounds(x+2,y,132,34);
        feedback.Click+=delegate { ShowFeedback(); };
        host.Controls.Add(feedback);
        y+=42;
        AddAboutText(host, "遇到问题或想提新功能建议，欢迎前往 GitHub 提交 Issue：", x + 2, y, w - 4, fBody, cBody, 24);
        y += 24;

        var lnkIssue = new LinkLabel();
        const string IssueUrl = "https://github.com/Dauskwn/rx-tools/issues";
        lnkIssue.Text = IssueUrl;
        lnkIssue.Font = fBody;
        lnkIssue.LinkColor = Color.FromArgb(38, 100, 190);
        lnkIssue.ActiveLinkColor = Color.FromArgb(20, 70, 150);
        lnkIssue.VisitedLinkColor = Color.FromArgb(38, 100, 190);
        lnkIssue.LinkBehavior = LinkBehavior.HoverUnderline;
        lnkIssue.AutoSize = true;
        lnkIssue.SetBounds(x + 2, y, 460, 22);
        lnkIssue.LinkClicked += delegate
        {
            try { using (var p = System.Diagnostics.Process.Start(IssueUrl)) { } }
            catch (Exception ex) { Native.LogWarn("OpenIssueUrl", ex); }
        };
        host.Controls.Add(lnkIssue);
        y += 40;

        var logoCredit = new LinkLabel { Text="侧栏图标：RXSEND Breach Wiki · MrNeon 上传（缩放） · CC BY-SA 4.0",
            Font=fBody, AutoSize=true, Left=x+2, Top=y, LinkColor=lnkIssue.LinkColor };
        logoCredit.Links.Clear();
        logoCredit.Links.Add(5,19,"https://rxsendbreach.wiki.gg/wiki/File:Site-logo.png");
        logoCredit.Links.Add(logoCredit.Text.IndexOf("CC BY-SA",StringComparison.Ordinal),-1,"https://creativecommons.org/licenses/by-sa/4.0/");
        logoCredit.LinkClicked+=delegate(object sender,LinkLabelLinkClickedEventArgs e) {
            try { using (var p=System.Diagnostics.Process.Start((string)e.Link.LinkData)) { } }
            catch (Exception ex) { Native.LogWarn("OpenLogoCredit",ex); }
        };
        host.Controls.Add(logoCredit);
        y+=28;

        host.AutoScrollMinSize = new Size(w + 40, y + 20);
        return page;
    }

    static string OpenTipUrl(string hash)
    {
        if (!Regex.IsMatch(hash ?? "", @"\A[0-9a-fA-F]{64}\z")) return "";
        return "https://opentip.kaspersky.com/" + hash.ToUpperInvariant() + "/results";
    }

    void ShowOpenTip()
    {
        string hash;
        try { hash = Sha256File(Application.ExecutablePath); }
        catch (Exception ex)
        {
            Native.LogWarn("OpenTip", ex);
            MessageBox.Show(this, "无法读取当前程序，请稍后重试。", "卡巴斯基查验");
            return;
        }
        using (var f = new Form { Text = "卡巴斯基查验", ClientSize = new Size(620, 192),
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, AutoScaleMode = AutoScaleMode.None, Font = Font })
        {
            var title = new Label { Text = "当前 EXE 的 SHA-256" };
            title.SetBounds(16, 14, 586, 24);
            var box = new TextBox { ReadOnly = true, Text = hash,
                Font = TrackFont("Consolas", 10f, FontStyle.Regular) };
            box.SetBounds(16, 40, 588, 28);
            var note = new Label { Text = "点击查询后，浏览器会把上方哈希发给卡巴斯基 OpenTip，工具箱不会上传文件。\r\n报告仅供参考。若查不到报告，说明暂时没有可用的检测结果。" };
            note.SetBounds(16, 76, 588, 58);
            var copy = new Button { Text = "复制哈希" };
            copy.SetBounds(16, 142, 110, 34);
            copy.Click += delegate {
                try { Clipboard.SetText(hash); copy.Text = "已复制"; }
                catch (ExternalException) { box.Focus(); box.SelectAll(); copy.Text = "请按 Ctrl+C"; }
            };
            var query = new Button { Text = "在浏览器中查询" };
            query.SetBounds(322, 142, 164, 34);
            query.Click += delegate {
                if (!TryOpenHttpUrl(OpenTipUrl(hash)))
                    MessageBox.Show(f, "无法打开浏览器，请复制哈希到 opentip.kaspersky.com 查询。", f.Text);
            };
            var close = new Button { Text = "关闭", DialogResult = DialogResult.Cancel };
            close.SetBounds(494, 142, 110, 34);
            f.Controls.AddRange(new Control[] { title, box, note, copy, query, close });
            f.CancelButton = close;
            ThemeDialog(f);
            f.ShowDialog(this);
        }
    }

    void ShowUpdateHelp()
    {
        string linkUrl = "https://github.com/Dauskwn/rx-tools/releases";
        string linkInfo = updateUrl;
        var f = new Form();
        try
        {
            f.Text = "关于自动更新";
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterParent;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ClientSize = new Size(560, 340);
            f.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);

            var tip = new Label();
            tip.SetBounds(14, 12, 532, 120);
            tip.ForeColor = Color.FromArgb(70, 80, 96);
            tip.Text = "更新源为个人自建的 Cloudflare 地址，部分地区或时段可能无法访问。\r\n\r\n" +
                       "自动更新流程：下载 → 校验 → 替换 → 重启。若替换失败会自动保留旧版本，\r\n" +
                       "不会导致程序无法启动。\r\n\r\n" +
                       "如多次尝试仍失败，可使用下方地址手动下载，或前往 GitHub Releases 获取最新版。";
            f.Controls.Add(tip);

            var lab1 = new Label();
            lab1.Text = "手动下载地址（可复制）：";
            lab1.SetBounds(14, 140, 300, 20);
            lab1.ForeColor = Color.FromArgb(110, 122, 140);
            f.Controls.Add(lab1);

            var box = new TextBox();
            box.Multiline = true;
            box.ReadOnly = true;
            box.ScrollBars = ScrollBars.Vertical;
            box.SetBounds(14, 162, 532, 76);
            box.Text = linkUrl + "\r\n\r\n更新信息：" + linkInfo;
            f.Controls.Add(box);

            var lab2 = new Label();
            lab2.Text = "当前版本：" + AppInfo.APP_VERSION + "（" + AppInfo.APP_VERSION_NUM + "）　　开源发布页：github.com/Dauskwn/rx-tools/releases";
            lab2.SetBounds(14, 246, 520, 20);
            lab2.ForeColor = Color.FromArgb(110, 122, 140);
            f.Controls.Add(lab2);

            var bOpen = new Button();
            bOpen.Text = "打开链接";
            bOpen.SetBounds(14, 282, 110, 32);
            bOpen.Click += delegate
            {
                TryOpenHttpUrl(linkUrl);
            };
            f.Controls.Add(bOpen);

            var bCopy = new Button();
            bCopy.Text = "复制地址";
            bCopy.SetBounds(132, 282, 110, 32);
            bCopy.Click += delegate
            {
                try { Clipboard.SetText(linkUrl); }
                catch { }
            };
            f.Controls.Add(bCopy);

            var bClose = new Button();
            bClose.Text = "关闭";
            bClose.SetBounds(432, 282, 110, 32);
            bClose.DialogResult = DialogResult.OK;
            f.Controls.Add(bClose);

            f.AcceptButton = bClose;
            f.CancelButton = bClose;
            ThemeDialog(f);
            f.ShowDialog(this);
        }
        finally
        {
            try { f.Dispose(); } catch { }
        }
    }

    void SetUpdState(string text, Color c)
    {
        if (lblUpdState == null) return;
        lblUpdState.Text = text;
        SetDynamicLabelColor(lblUpdState, c);
    }

    internal static HttpWebRequest CreateHttpRequest(string url, int timeoutMs, string ua, bool useProxy)
    {
        try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)12288; } catch { }
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.Timeout = timeoutMs;
        req.ReadWriteTimeout = Math.Max(timeoutMs, 15000);
        req.UserAgent = string.IsNullOrEmpty(ua) ? ("RXToolbox/" + AppInfo.APP_VERSION_NUM) : ua;
        if (!useProxy) req.Proxy = null;
        return req;
    }

    const long MAX_UPDATE_BYTES = 32L * 1024 * 1024;
    const int MAX_TEXT_BYTES = 4 * 1024 * 1024;
    const int MAX_UPDATE_REDIRECTS = 5;

    static byte[] StreamHttpBytes(string url, int timeoutMs, string ua, bool useProxy, int maxBytes)
    {
        return StreamHttpBytesCore(url, timeoutMs, ua, useProxy, maxBytes, null);
    }

    static byte[] StreamHttpBytesCore(string url, int timeoutMs, string ua, bool useProxy, int maxBytes,
        Func<string, string, bool> targetValidator)
    {
        string currentUrl = url;
        for (int hop = 0; hop <= MAX_UPDATE_REDIRECTS; hop++)
        {
            bool allowed = (targetValidator != null)
                ? targetValidator(url, currentUrl)
                : IsAllowedRedirectTarget(url, currentUrl);
            if (!allowed)
                throw new InvalidOperationException("请求跳转目标不符合 HTTPS 安全策略");

            var req = CreateHttpRequest(currentUrl, timeoutMs, ua, useProxy);
            req.AllowAutoRedirect = false;

            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                int code = (int)resp.StatusCode;
                if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                {
                    string loc = resp.Headers["Location"];
                    if (string.IsNullOrEmpty(loc))
                        throw new InvalidOperationException("重定向缺少 Location 头");
                    Uri nextUri;
                    if (!Uri.TryCreate(new Uri(currentUrl), loc, out nextUri))
                        throw new InvalidOperationException("重定向地址格式无效");
                    currentUrl = nextUri.AbsoluteUri;
                    continue;
                }

                long total = resp.ContentLength;
                if (total > maxBytes)
                    throw new IOException("响应文本超过大小上限");

                using (var st = resp.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    byte[] buf = new byte[16384];
                    int n;
                    while ((n = st.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (ms.Length + n > maxBytes)
                            throw new IOException("响应文本流超过大小上限");
                        ms.Write(buf, 0, n);
                    }
                    return ms.ToArray();
                }
            }
        }
        throw new InvalidOperationException("HTTP 跳转次数过多");
    }

    internal static string HttpGetStatusText(string url, int timeoutMs)
    {
        string ua = "RXToolbox/" + AppInfo.APP_VERSION_NUM;
        byte[] raw;
        try
        {
            raw = StreamHttpBytesCore(url, timeoutMs, ua, true, 512 * 1024, IsAllowedServerStatusUrl);
        }
        catch (WebException we)
        {
            if (we.Status == WebExceptionStatus.ProtocolError) throw;
            raw = StreamHttpBytesCore(url, timeoutMs, ua, false, 512 * 1024, IsAllowedServerStatusUrl);
        }
        using (var ms = new MemoryStream(raw))
        using (var sr = new StreamReader(ms, Encoding.UTF8, true))
            return sr.ReadToEnd();
    }

    internal static byte[] HttpGetBytesWithFallback(string url, int timeoutMs, string ua, int maxBytes)
    {
        try
        {
            return StreamHttpBytes(url, timeoutMs, ua, true, maxBytes);
        }
        catch (WebException we)
        {
            if (we.Status == WebExceptionStatus.ProtocolError) throw;
            return StreamHttpBytes(url, timeoutMs, ua, false, maxBytes);
        }
    }

    internal static byte[] HttpGetBytesWithMirrors(string url, int timeoutMs, string ua, int maxBytes, bool preferOss)
    {
        string[] candidates = BuildUpdateCandidateUrls(url, preferOss);
        Exception last = null;
        for (int i = 0; i < candidates.Length; i++)
        {
            try
            {
                return HttpGetBytesWithFallback(candidates[i], timeoutMs, ua, maxBytes);
            }
            catch (Exception ex)
            {
                last = ex;
                if (i + 1 < candidates.Length)
                    Native.Log("http mirror fallback: " + candidates[i] + " -> " + ex.Message);
            }
        }
        if (last != null) throw last;
        throw new InvalidOperationException("未提供有效下载地址");
    }

    internal static string HttpGetTextWithMirrors(string url, int timeoutMs, bool preferOss)
    {
        byte[] raw = HttpGetBytesWithMirrors(url, timeoutMs, "RXToolbox/" + AppInfo.APP_VERSION_NUM, MAX_TEXT_BYTES, preferOss);
        using (var ms = new MemoryStream(raw))
        using (var sr = new StreamReader(ms, Encoding.UTF8, true))
            return sr.ReadToEnd();
    }

    internal static string HttpGetTextWithFallback(string url, int timeoutMs, string ua)
    {
        byte[] raw = HttpGetBytesWithFallback(url, timeoutMs, ua, MAX_TEXT_BYTES);
        using (var ms = new MemoryStream(raw))
        using (var sr = new StreamReader(ms, Encoding.UTF8, true))
            return sr.ReadToEnd();
    }

    internal static string HttpGetText(string url, int timeoutMs)
    {
        return HttpGetTextWithFallback(url, timeoutMs, "RXToolbox/" + AppInfo.APP_VERSION_NUM);
    }

    internal static int CompareVersion(string a, string b)
    {
        string[] pa = (a ?? "").Split('.');
        string[] pb = (b ?? "").Split('.');
        for (int i = 0; i < 3; i++)
        {
            int va = 0, vb = 0;
            if (i < pa.Length) int.TryParse(Regex.Replace(pa[i], "[^0-9]", ""), out va);
            if (i < pb.Length) int.TryParse(Regex.Replace(pb[i], "[^0-9]", ""), out vb);
            if (va != vb) return va > vb ? 1 : -1;
        }
        return 0;
    }

    // ================= 自动更新（同目录下载 → 校验 → 原地改名替换 → 重启握手） =================
    // 不经过 %TEMP% 与 PowerShell 脚本，直接同目录 .upd 下载校验并原地改名替换
    // 同目录的 settings.ini / servers.txt / custom.txt / data-custom.txt 原样保留
    internal static bool IsHttpUrl(string u)
    {
        if (string.IsNullOrEmpty(u)) return false;
        for (int i = 0; i < u.Length; i++)
            if (char.IsControl(u[i])) return false;
        Uri uri;
        if (!Uri.TryCreate(u.Trim(), UriKind.Absolute, out uri)) return false;
        if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            return false;
        return !string.IsNullOrEmpty(uri.Host);
    }

    internal static bool IsHttpsUrl(string u)
    {
        if (string.IsNullOrEmpty(u)) return false;
        return u.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }

    // 允许白名单内的 https:// 官方域名；仅在 --dev 调试模式（或显式 allowLoopback=true）时放行本机回环 http://
    internal static bool IsAllowedUpdateUrl(string u)
    {
        return IsAllowedUpdateUrl(u, Program.IsDev);
    }

    internal const string OSS_UPDATE_HOST = "rx-toolbox-updates.oss-cn-hangzhou.aliyuncs.com";
    internal const string OSS_ADMIN_BASE = "https://rx-toolbox-updates.oss-cn-hangzhou.aliyuncs.com/admin/";
    internal const string OSS_PLAYER_BASE = "https://rx-toolbox-updates.oss-cn-hangzhou.aliyuncs.com/player/";

    internal static string[] BuildUpdateCandidateUrls(string url, bool preferOss)
    {
        if (string.IsNullOrEmpty(url)) return new string[0];
        string trimmed = url.Trim();
        Uri uri;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out uri)) return new string[] { trimmed };
        if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)
            || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo))
            return new string[] { trimmed };

        string h = (uri.Host ?? "").ToLowerInvariant();
        string pq = uri.PathAndQuery ?? "/";
        string cfUrl = null;
        string ossUrl = null;

        if (h == "rx-toolbox.pages.dev" || h == "rx-tools.pages.dev")
        {
            string rel = pq.StartsWith("/") ? pq.Substring(1) : pq;
            if (string.IsNullOrEmpty(rel)
                || rel.StartsWith("api/", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rel, "api", StringComparison.OrdinalIgnoreCase))
                return new string[] { trimmed };
            cfUrl = trimmed;
            ossUrl = (h == "rx-toolbox.pages.dev" ? OSS_ADMIN_BASE : OSS_PLAYER_BASE) + rel;
        }
        else if (h == OSS_UPDATE_HOST)
        {
            if (pq.StartsWith("/admin/", StringComparison.OrdinalIgnoreCase))
            {
                string rel = pq.Substring("/admin/".Length);
                if (string.IsNullOrEmpty(rel)) return new string[] { trimmed };
                ossUrl = trimmed;
                cfUrl = "https://rx-toolbox.pages.dev/" + rel;
            }
            else if (pq.StartsWith("/player/", StringComparison.OrdinalIgnoreCase))
            {
                string rel = pq.Substring("/player/".Length);
                if (string.IsNullOrEmpty(rel)) return new string[] { trimmed };
                ossUrl = trimmed;
                cfUrl = "https://rx-tools.pages.dev/" + rel;
            }
        }

        if (cfUrl != null && ossUrl != null)
            return preferOss ? new string[] { ossUrl, cfUrl } : new string[] { cfUrl, ossUrl };
        return new string[] { trimmed };
    }

    internal static bool IsAllowedUpdateUrl(string u, bool allowLoopback)
    {
        if (string.IsNullOrEmpty(u)) return false;
        Uri uri;
        if (!Uri.TryCreate(u.Trim(), UriKind.Absolute, out uri)) return false;
        if (string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
        {
            string h = (uri.Host ?? "").ToLowerInvariant();
            if (!uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)) return false;
            if (h == "github.com")
            {
                string path = uri.AbsolutePath.TrimEnd('/') + "/";
                return path.StartsWith("/Dauskwn/rx-tools/releases/", StringComparison.OrdinalIgnoreCase);
            }
            if (h == OSS_UPDATE_HOST)
            {
                string path = uri.AbsolutePath ?? "";
                return path.StartsWith("/player/", StringComparison.OrdinalIgnoreCase);
            }
            return h == "rx-tools.pages.dev"
                || h == "objects.githubusercontent.com"
                || h == "release-assets.githubusercontent.com";
        }
        if (allowLoopback && string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
            return uri.IsLoopback;
        return false;
    }

    internal static bool IsAllowedRedirectTarget(string initialUrl, string targetUrl)
    {
        return IsAllowedRedirectTarget(initialUrl, targetUrl, Program.IsDev);
    }

    internal static bool IsAllowedRedirectTarget(string initialUrl, string targetUrl, bool allowLoopback)
    {
        if (IsHttpsUrl(initialUrl)) return IsHttpsUrl(targetUrl) && IsAllowedUpdateUrl(targetUrl, false);
        return IsAllowedUpdateUrl(targetUrl, allowLoopback);
    }

    internal static bool IsAllowedServerStatusUrl(string initialUrl, string targetUrl)
    {
        Uri uInit, uTarget;
        if (!Uri.TryCreate((initialUrl ?? "").Trim(), UriKind.Absolute, out uInit)) return false;
        if (!Uri.TryCreate((targetUrl ?? "").Trim(), UriKind.Absolute, out uTarget)) return false;
        if (!string.Equals(uInit.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(uTarget.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;

        string hInit = (uInit.Host ?? "").ToLowerInvariant();
        string hTarget = (uTarget.Host ?? "").ToLowerInvariant();
        if (hInit != hTarget) return false;
        if (!uTarget.IsDefaultPort || !string.IsNullOrEmpty(uTarget.UserInfo)) return false;

        string pTarget = uTarget.AbsolutePath ?? "";
        if (hTarget == "rx-status-proxy-pcqdkjlaby.cn-hangzhou.fcapp.run")
            return string.Equals(pTarget, "/", StringComparison.OrdinalIgnoreCase);
        if (hTarget == "neomio.nigigasaki.live")
            return string.Equals(pTarget, "/status.php", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    static void StreamHttpDownload(string url, string dest, bool useProxy, Action<int> onPercent)
    {
        string currentUrl = url;
        for (int hop = 0; hop <= MAX_UPDATE_REDIRECTS; hop++)
        {
            if (!IsAllowedRedirectTarget(url, currentUrl))
                throw new InvalidOperationException("更新下载跳转目标不符合 HTTPS 安全策略");

            var req = CreateHttpRequest(currentUrl, 15000, "RXToolbox-Updater", useProxy);
            req.ReadWriteTimeout = 30000;
            req.AllowAutoRedirect = false;

            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                int code = (int)resp.StatusCode;
                if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                {
                    string loc = resp.Headers["Location"];
                    if (string.IsNullOrEmpty(loc))
                        throw new InvalidOperationException("重定向缺少 Location 头");
                    Uri nextUri;
                    if (!Uri.TryCreate(new Uri(currentUrl), loc, out nextUri))
                        throw new InvalidOperationException("重定向地址格式无效");
                    currentUrl = nextUri.AbsoluteUri;
                    continue;
                }

                long total = resp.ContentLength;
                if (total > MAX_UPDATE_BYTES)
                    throw new IOException("下载文件超过 32MB 安全上限");

                long done = 0;
                int lastPct = -1;
                byte[] buf = new byte[65536];
                using (var st = resp.GetResponseStream())
                using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    int n;
                    while ((n = st.Read(buf, 0, buf.Length)) > 0)
                    {
                        done += n;
                        if (done > MAX_UPDATE_BYTES)
                            throw new IOException("下载流超过 32MB 安全上限");
                        fs.Write(buf, 0, n);
                        if (onPercent != null && total > 0)
                        {
                            int pct = (int)Math.Min(100L, done * 100L / total);
                            if (pct >= lastPct + 5 || pct == 100)
                            {
                                lastPct = pct;
                                onPercent(pct);
                            }
                        }
                    }
                }
                return;
            }
        }
        throw new InvalidOperationException("更新下载重定向次数过多");
    }

    internal static bool DownloadAndVerifyWithMirrors(string url, string sha, string dest, Action<int> onPercent, bool preferOss)
    {
        string[] candidates = BuildUpdateCandidateUrls(url, preferOss);
        for (int i = 0; i < candidates.Length; i++)
        {
            if (DownloadAndVerify(candidates[i], sha, dest, onPercent, false))
                return true;
            if (i + 1 < candidates.Length)
            {
                if (onPercent != null) onPercent(0);
                Native.Log("download mirror fallback: " + candidates[i] + " -> " + candidates[i + 1]);
            }
        }
        return false;
    }

    internal static bool DownloadAndVerify(string url, string sha, string dest)
    {
        return DownloadAndVerify(url, sha, dest, null, false);
    }

    internal static bool DownloadAndVerify(string url, string sha, string dest, Action<int> onPercent)
    {
        return DownloadAndVerify(url, sha, dest, onPercent, false);
    }

    internal static bool DownloadAndVerify(string url, string sha, string dest, Action<int> onPercent, bool allowLocalFile)
    {
        if (string.IsNullOrEmpty(sha) || sha.Length != 64) return false;
        string localFilePath = "";
        bool isLocalFile = false;
        if (allowLocalFile && !string.IsNullOrEmpty(url) && url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            Uri localUri;
            if (Uri.TryCreate(url, UriKind.Absolute, out localUri) && localUri.IsFile && !localUri.IsUnc)
            {
                localFilePath = localUri.LocalPath;
                isLocalFile = true;
            }
            else
            {
                return false;
            }
        }
        if (!isLocalFile && !IsAllowedUpdateUrl(url)) return false;

        try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)12288; } catch { }
        try
        {
            if (isLocalFile)
            {
                var fi = new FileInfo(localFilePath);
                if (!fi.Exists || fi.Length > MAX_UPDATE_BYTES)
                    throw new IOException("本地更新包不存在或超过 32MB 安全上限");
                File.Copy(fi.FullName, dest, true);
            }
            else
            {
                try
                {
                    StreamHttpDownload(url, dest, true, onPercent);
                }
                catch (WebException we)
                {
                    if (we.Status == WebExceptionStatus.ProtocolError) throw;
                    TryDeleteFile(dest, 1);
                    if (onPercent != null) onPercent(0);
                    StreamHttpDownload(url, dest, false, onPercent);
                }
                catch (IOException ioe)
                {
                    if (ioe.Message != null && ioe.Message.Contains("安全上限")) throw;
                    TryDeleteFile(dest, 1);
                    if (onPercent != null) onPercent(0);
                    StreamHttpDownload(url, dest, false, onPercent);
                }
            }
            string got = Sha256File(dest);
            if (string.Equals(got, sha, StringComparison.OrdinalIgnoreCase)) return true;
            Native.Log("download verify sha256 mismatch: expected=" + sha + " got=" + got);
        }
        catch (Exception ex)
        {
            Native.Log("download verify fail: " + ex.Message);
        }
        TryDeleteFile(dest, 1);
        return false;
    }

    internal static bool ValidateUpdateExecutable(string path, string expectedVersion, out string reason)
    {
        reason = "";
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                reason = "更新文件不存在";
                return false;
            }
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length < 64)
                {
                    reason = "文件长度不足";
                    return false;
                }
                using (var br = new BinaryReader(fs, Encoding.ASCII, true))
                {
                    if (br.ReadByte() != 0x4D || br.ReadByte() != 0x5A)
                    {
                        reason = "非有效的 Windows 可执行文件（缺少 MZ 头）";
                        return false;
                    }
                    fs.Position = 0x3C;
                    int peOffset = br.ReadInt32();
                    if (peOffset < 64 || (long)peOffset + 4 > fs.Length)
                    {
                        reason = "PE 头偏移无效";
                        return false;
                    }
                    fs.Position = peOffset;
                    if (br.ReadByte() != 0x50 || br.ReadByte() != 0x45 || br.ReadByte() != 0x00 || br.ReadByte() != 0x00)
                    {
                        reason = "缺少有效的 PE 签名";
                        return false;
                    }
                }
            }
            var asm = System.Reflection.AssemblyName.GetAssemblyName(path);
            if (asm == null || asm.Version == null)
            {
                reason = "缺少程序集版本信息";
                return false;
            }
            var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            if (!string.Equals((fvi.CompanyName ?? "").Trim(), "RXToolbox", StringComparison.Ordinal))
            {
                reason = "程序集厂商信息不匹配";
                return false;
            }
            const string expectedProduct = "RX 工具箱";
            if (!string.Equals((fvi.ProductName ?? "").Trim(), expectedProduct, StringComparison.Ordinal))
            {
                reason = "更新包版别与当前程序不一致";
                return false;
            }
            if (!string.IsNullOrEmpty(expectedVersion))
            {
                string actualVer = asm.Version.Major + "." + asm.Version.Minor + "." + asm.Version.Build;
                if (CompareVersion(actualVer, expectedVersion) != 0)
                {
                    reason = "更新包版本号与声明不一致（" + actualVer + " != " + expectedVersion + "）";
                    return false;
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            reason = ex.Message;
            return false;
        }
    }

    static bool TryOpenHttpUrl(string u)
    {
        if (!IsHttpUrl(u)) return false;
        Uri uri;
        if (!Uri.TryCreate(u.Trim(), UriKind.Absolute, out uri)) return false;
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri);
            psi.UseShellExecute = true;
            using (var p = System.Diagnostics.Process.Start(psi)) { }
            return true;
        }
        catch (Exception ex)
        {
            Native.LogWarn("TryOpenHttpUrl", ex);
            return false;
        }
    }

    static string FormatSha256Hex(byte[] hash)
    {
        var sb = new StringBuilder(hash.Length * 2);
        for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
        return sb.ToString();
    }

    internal static string Sha256Bytes(byte[] data)
    {
        using (var sha = new System.Security.Cryptography.SHA256Managed())
            return FormatSha256Hex(sha.ComputeHash(data ?? new byte[0]));
    }

    internal static string Sha256File(string path)
    {
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var sha = new System.Security.Cryptography.SHA256Managed())
            return FormatSha256Hex(sha.ComputeHash(fs));
    }

    static bool TryDeleteFile(string path, int retries)
    {
        if (string.IsNullOrEmpty(path)) return true;
        for (int i = 0; i < retries; i++)
        {
            try
            {
                if (!File.Exists(path)) return true;
                File.Delete(path);
                if (!File.Exists(path)) return true;
            }
            catch { }
            if (i + 1 < retries) Thread.Sleep(80);
        }
        return !File.Exists(path);
    }

    public static void MoveWithRetry(string src, string dst, int retries)
    {
        Exception last = null;
        for (int i = 0; i < retries; i++)
        {
            try
            {
                File.Move(src, dst);
                return;
            }
            catch (Exception ex) { last = ex; }
            if (i + 1 < retries) Thread.Sleep(100);
        }
        if (last != null) throw last;
    }

    public static string PickBackupPath(string target)
    {
        string baseOld = target + ".old";
        if (TryDeleteFile(baseOld, 3)) return baseOld;
        return baseOld + "." + DateTime.UtcNow.Ticks;
    }

    public static void CleanupUpdateArtifacts(string targetExe, string targetData, bool retryOld)
    {
        int oldTries = retryOld ? 12 : 1;
        bool anyCleaned = false;
        if (!string.IsNullOrEmpty(targetExe))
        {
            if (File.Exists(targetExe + ".old") && TryDeleteFile(targetExe + ".old", oldTries))
                anyCleaned = true;
            TryDeleteFile(targetExe + ".upd", 1);
            try
            {
                string dir = Path.GetDirectoryName(targetExe);
                string pat = Path.GetFileName(targetExe) + ".old.*";
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    foreach (string f in Directory.GetFiles(dir, pat))
                    {
                        if (TryDeleteFile(f, retryOld ? 3 : 1)) anyCleaned = true;
                    }
                }
            }
            catch { }
        }
        if (!string.IsNullOrEmpty(targetData))
        {
            if (File.Exists(targetData + ".old") && TryDeleteFile(targetData + ".old", retryOld ? 6 : 1))
                anyCleaned = true;
            TryDeleteFile(targetData + ".upd", 1);
            try
            {
                string ddir = Path.GetDirectoryName(targetData);
                string dpat = Path.GetFileName(targetData) + ".old.*";
                if (!string.IsNullOrEmpty(ddir) && Directory.Exists(ddir))
                {
                    foreach (string f in Directory.GetFiles(ddir, dpat))
                    {
                        if (TryDeleteFile(f, 1)) anyCleaned = true;
                    }
                }
            }
            catch { }
        }
        if (retryOld)
            Native.Log("update: restarted cleanly after self-update" + (anyCleaned ? " (.old cleaned)" : ""));
    }

    public static void RollbackSelfUpdateFiles(
        string targetExe, string oldExe, string updExe,
        string targetData, string oldData, string updData)
    {
        RollbackSelfUpdateFiles(targetExe, oldExe, updExe, targetData, oldData, updData, "", "");
    }

    public static void RollbackSelfUpdateFiles(
        string targetExe, string oldExe, string updExe,
        string targetData, string oldData, string updData,
        string overridePath, string oldOverride)
    {
        if (!string.IsNullOrEmpty(oldExe) && File.Exists(oldExe))
        {
            try
            {
                if (File.Exists(targetExe))
                {
                    if (!string.IsNullOrEmpty(updExe))
                    {
                        TryDeleteFile(updExe, 2);
                        try { MoveWithRetry(targetExe, updExe, 3); } catch { TryDeleteFile(targetExe, 3); }
                    }
                    else
                    {
                        TryDeleteFile(targetExe, 3);
                    }
                }
                if (!File.Exists(targetExe)) MoveWithRetry(oldExe, targetExe, 4);
            }
            catch (Exception ex) { Native.Log("update rollback exe fail: " + ex.Message); }
        }
        // 首次安装底表没有旧文件可移回。仅撤回本次放置且未被修改的数据。
        if (oldData != null && oldData.StartsWith("new:", StringComparison.Ordinal))
        {
            try
            {
                if (File.Exists(targetData) && !File.Exists(updData) && Sha256File(targetData)==oldData.Substring(4))
                    MoveWithRetry(targetData, updData, 3);
            }
            catch (Exception ex) { Native.Log("rollback new data: "+ex.Message); }
        }
        else if (!string.IsNullOrEmpty(oldData) && File.Exists(oldData))
        {
            try
            {
                if (File.Exists(targetData))
                {
                    if (!string.IsNullOrEmpty(updData))
                    {
                        TryDeleteFile(updData, 2);
                        try { MoveWithRetry(targetData, updData, 3); } catch { TryDeleteFile(targetData, 3); }
                    }
                    else
                    {
                        TryDeleteFile(targetData, 3);
                    }
                }
                if (!File.Exists(targetData)) MoveWithRetry(oldData, targetData, 4);
            }
            catch (Exception ex) { Native.Log("update rollback data fail: " + ex.Message); }
        }
        if (!string.IsNullOrEmpty(overridePath) && !string.IsNullOrEmpty(oldOverride) && File.Exists(oldOverride))
        {
            try
            {
                TryDeleteFile(overridePath, 2);
                if (!File.Exists(overridePath)) MoveWithRetry(oldOverride, overridePath, 3);
            }
            catch (Exception ex) { Native.Log("update rollback override fail: " + ex.Message); }
        }
    }

    public static bool ApplySelfUpdateFiles(
        string targetExe, string updExe, long expectExeSize,
        string targetData, string updData, long expectDataSize,
        out string oldExeUsed, out string oldDataUsed, out string err)
    {
        string dummyOv;
        return ApplySelfUpdateFiles(
            targetExe, updExe, expectExeSize,
            targetData, updData, expectDataSize,
            "", false,
            out oldExeUsed, out oldDataUsed, out dummyOv, out err);
    }

    public static bool ApplySelfUpdateFiles(
        string targetExe, string updExe, long expectExeSize,
        string targetData, string updData, long expectDataSize,
        string overridePath, bool clearOverrides,
        out string oldExeUsed, out string oldDataUsed, out string oldOverrideUsed, out string err)
    {
        oldExeUsed = "";
        oldDataUsed = "";
        oldOverrideUsed = "";
        err = "";
        bool hasData = !string.IsNullOrEmpty(updData);
        bool movedDataOld = false, placedData = false;
        bool movedOvOld = false;
        bool movedExeOld = false, placedExe = false;
        try
        {
            if (string.IsNullOrEmpty(targetExe) || string.IsNullOrEmpty(updExe) || !File.Exists(updExe))
                throw new Exception("找不到新版本程序缓存");
            if (expectExeSize <= 0 || new FileInfo(updExe).Length != expectExeSize)
                throw new Exception("程序文件大小校验不一致");

            if (hasData)
            {
                if (string.IsNullOrEmpty(targetData) || !File.Exists(updData))
                    throw new Exception("找不到新版本数据缓存");
                if (expectDataSize <= 0 || new FileInfo(updData).Length != expectDataSize)
                    throw new Exception("数据文件大小校验不一致");

                oldDataUsed = PickBackupPath(targetData);
                if (File.Exists(targetData))
                {
                    MoveWithRetry(targetData, oldDataUsed, 3);
                    movedDataOld = true;
                }
                else oldDataUsed = "new:" + Sha256File(updData);
                MoveWithRetry(updData, targetData, 3);
                placedData = true;
                if (!File.Exists(targetData) || new FileInfo(targetData).Length != expectDataSize)
                    throw new Exception("数据文件替换后大小校验失败");
            }

            if (clearOverrides && !string.IsNullOrEmpty(overridePath) && File.Exists(overridePath))
            {
                oldOverrideUsed = PickBackupPath(overridePath);
                MoveWithRetry(overridePath, oldOverrideUsed, 3);
                movedOvOld = true;
            }

            oldExeUsed = PickBackupPath(targetExe);
            if (File.Exists(targetExe))
            {
                MoveWithRetry(targetExe, oldExeUsed, 4);
                movedExeOld = true;
            }
            MoveWithRetry(updExe, targetExe, 4);
            placedExe = true;
            if (!File.Exists(targetExe) || new FileInfo(targetExe).Length != expectExeSize)
                throw new Exception("程序文件替换后大小校验失败");

            return true;
        }
        catch (Exception ex)
        {
            err = ex.Message;
            RollbackSelfUpdateFiles(
                targetExe, movedExeOld ? oldExeUsed : "", placedExe ? updExe : "",
                targetData, movedDataOld || placedData ? oldDataUsed : "", placedData ? updData : "",
                overridePath, movedOvOld ? oldOverrideUsed : "");
            return false;
        }
    }

    void StartSelfUpdate()
    {
        // 确认框有自己的消息循环，开始前固定同一份清单。
        string u = updLatestUrl, sha = updLatestSha, targetVersion = updLatestVersion;
        if (!IsAllowedUpdateUrl(u))
        {
            if (IsHttpUrl(u))
                SetUpdState("仅支持 https:// 安全更新地址（或本机回环调试端口），请检查配置或手动下载", Color.FromArgb(184, 88, 44));
            ShowUpdateHelp();
            return;
        }

        string exePath = Application.ExecutablePath;
        string dir = Path.GetDirectoryName(exePath);

        // 手动下载必须由用户主动选择，不能绕过校验打开原始 exe 链接。
        if (string.IsNullOrEmpty(dir) || !AppPaths.CanWriteDir(dir))
        {
            SetUpdState("程序目录不可写，请移到可写目录或从帮助页手动下载", Color.FromArgb(184, 88, 44));
            ShowUpdateHelp();
            return;
        }

        if (updBusy) return;


        if (updBusy) return;
        updBusy = true;
        SetUpdState("正在下载新版本…", Color.FromArgb(60, 90, 140));
        if (btnUpdOpen != null) btnUpdOpen.Enabled = false;

        string updExe = exePath + ".upd";
        int pid = System.Diagnostics.Process.GetCurrentProcess().Id;

        TryDeleteFile(updExe, 1);

        var th = new Thread(delegate()
        {
            string err = null;
            try
            {
                if (!DownloadAndVerifyWithMirrors(u, sha, updExe, delegate(int pct)
                {
                    SafeBeginInvoke(delegate
                    {
                        if (updBusy) SetUpdState("正在下载新版本… " + pct + "%", Color.FromArgb(60, 90, 140));
                    });
                }, true))
                    throw new Exception("程序文件校验不一致（可能下载不完整）");
                string exeReason;
                if (!ValidateUpdateExecutable(updExe, targetVersion, out exeReason))
                    throw new Exception("程序包校验未通过：" + exeReason);
            }
            catch (Exception ex) { err = ex.Message; }

            if (isClosing)
            {
                TryDeleteFile(updExe, 1);
                return;
            }

            SafeBeginInvoke(delegate
            {
                updBusy = false;
                if (err != null)
                {
                    TryDeleteFile(updExe, 1);
                    SetUpdState("自动更新失败：" + err + "，请重试或查看更新帮助", Color.FromArgb(184, 88, 44));
                    if (btnUpdOpen != null) btnUpdOpen.Enabled = true;
                    return;
                }

                long expect = 0;
                try { expect = new FileInfo(updExe).Length; } catch { }
                string oldExeUsed, oldDataUsed, swapErr;
                if (!ApplySelfUpdateFiles(exePath, updExe, expect, "", "", 0, out oldExeUsed, out oldDataUsed, out swapErr))
                {
                    TryDeleteFile(updExe, 1);
                    SetUpdState("原地替换失败：" + swapErr + "，请检查目录权限后重试", Color.FromArgb(184, 88, 44));
                    if (btnUpdOpen != null) btnUpdOpen.Enabled = true;
                    return;
                }

                string placedExeSha = "";
                try { placedExeSha = Sha256File(exePath); } catch { placedExeSha = ""; }
                bool placedIntegrityOk = !string.IsNullOrEmpty(sha)
                    && string.Equals(placedExeSha, sha, StringComparison.OrdinalIgnoreCase);
                if (!placedIntegrityOk)
                {
                    RollbackSelfUpdateFiles(exePath, oldExeUsed, updExe, "", "", "");
                    TryDeleteFile(updExe, 1);
                    SetUpdState("启动前校验失败（文件可能已被外部修改），已恢复旧版本", Color.FromArgb(184, 88, 44));
                    if (btnUpdOpen != null) btnUpdOpen.Enabled = true;
                    return;
                }

                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo();
                    psi.FileName = exePath;
                    psi.Arguments = "--after-update " + pid + (Program.IsDev ? " --dev" : "");
                    psi.WorkingDirectory = dir;
                    psi.UseShellExecute = false;
                    using (var launched = System.Diagnostics.Process.Start(psi))
                        if (launched == null) throw new InvalidOperationException("未创建更新进程");
                }
                catch (Exception ex2)
                {
                    RollbackSelfUpdateFiles(exePath, oldExeUsed, updExe, "", "", "");
                    TryDeleteFile(updExe, 1);
                    SetUpdState("启动新版本失败：" + ex2.Message + "，已尝试恢复旧版本", Color.FromArgb(184, 88, 44));
                    if (btnUpdOpen != null) btnUpdOpen.Enabled = true;
                    return;
                }

                SetUpdState("下载并替换完成，正在重启…", Color.FromArgb(20, 130, 70));
                Native.Log("update: launched new instance --after-update " + pid);
                allowRealExit = true;
                Application.Exit();
            });
        });
        th.IsBackground = true;
        th.Start();
    }

    void CheckUpdate(bool manual)
    {
        if (updBusy) return;
        if (string.IsNullOrEmpty(updateUrl))
        {
            SetUpdState("未配置更新地址（当前版本不会联网）", Color.FromArgb(120, 128, 140));
            return;
        }
        if (!IsAllowedUpdateUrl(updateUrl))
        {
            if (manual) SetUpdState("更新地址必须以 https:// 开头（或为本机回环调试端口），请检查 settings.ini", Color.FromArgb(184, 88, 44));
            return;
        }
        FetchBulletins();
        updBusy = true;
        if (manual)
        {
            SetUpdState("正在检查…", Color.FromArgb(60, 90, 140));
            if (btnUpdCheck != null) btnUpdCheck.Enabled = false;
        }
        string url = updateUrl;
        updThread = new Thread(delegate()
        {
            string json = null, err = null;
            // 优先走 CF Pages（保留活跃统计），超时或异常时自动兜底 OSS；重试时直接 OSS 优先
            try { json = HttpGetTextWithMirrors(url, 8000, false); }
            catch (Exception)
            {
                try
                {
                    System.Threading.Thread.Sleep(600);
                    json = HttpGetTextWithMirrors(url, 5000, true);
                }
                catch (Exception ex2) { err = ex2.GetType().Name; }
            }

            string ver = MiniJson.JsonField(json, "version");
            string minVer = MiniJson.JsonField(json, "minVersion");
            string dl = MiniJson.JsonField(json, "url");
            string notes = MiniJson.JsonField(json, "notes");
            string sha = MiniJson.JsonField(json, "sha256");
            string srvUrl = MiniJson.JsonField(json, "serversUrl");
            string srvSha = MiniJson.JsonField(json, "serversSha256");
            // MiniJson.JsonField 已把 \n 还原成真换行，这里不再处理

            SafeBeginInvoke(delegate
            {
                updBusy = false;
                if (btnUpdCheck != null) btnUpdCheck.Enabled = true;

                if (err != null)
                {
                    if (manual) SetUpdState("检查失败（" + err + "）：网络异常或服务器无响应，请稍后重试“检查更新”", Color.FromArgb(184, 88, 44));
                    return;
                }
                if (string.IsNullOrEmpty(ver))
                {
                    if (manual) SetUpdState("更新信息格式不对，稍后再试", Color.FromArgb(184, 88, 44));
                    return;
                }

                updLatestVersion = ver;
                updLatestUrl = dl;
                updLatestSha = sha;
                if (!string.IsNullOrEmpty(srvUrl))
                    SyncOnlineServersAsync(srvUrl, srvSha, false);

                if (CompareVersion(ver, AppInfo.APP_VERSION_NUM) > 0)
                {
                    bool belowMin = !string.IsNullOrEmpty(minVer) && CompareVersion(AppInfo.APP_VERSION_NUM, minVer) < 0;
                    if (belowMin)
                        SetUpdState("⚠ 发现必要兼容更新 v" + ver + "（当前低于最低兼容版本 " + minVer + "），请立即更新", Color.FromArgb(184, 88, 44));
                    else
                        SetUpdState("发现新版本 v" + ver + "（当前 " + AppInfo.APP_VERSION_NUM + "）", Color.FromArgb(20, 130, 70));
                    if (btnUpdOpen != null) btnUpdOpen.Enabled = true;
                    SetNavActivity("about", true);
                    navRail.SetUpdateNotice(ver, belowMin);
                }
                else
                {
                    SetUpdState("已是最新版本（" + AppInfo.APP_VERSION_NUM + "）", Color.FromArgb(60, 110, 90));
                    if (btnUpdOpen != null) btnUpdOpen.Enabled = false;
                    SetNavActivity("about", false);
                    navRail.SetUpdateNotice(null, false);
                }
                updLatestNotes = notes;
                RenderChangelog();
            });
        });
        updThread.IsBackground = true;
        updThread.Start();
    }


}
