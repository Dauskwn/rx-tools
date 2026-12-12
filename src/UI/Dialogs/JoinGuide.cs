using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

public partial class MainForm
{
    static Image guideImgL, guideImgR;

    static Image LoadGuideImg(string resName, ref Image slot)
    {
        if (slot != null) return slot;
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var st = asm.GetManifestResourceStream(resName))
            {
                if (st == null) return null;
                var ms = new MemoryStream();
                st.CopyTo(ms);
                ms.Position = 0;
                slot = Image.FromStream(ms);
            }
        }
        catch { slot = null; }
        return slot;
    }

    void ShowGuide()
    {
        int m = JoinModeIdx;
        string hkStart = KeyName(2);
        string title;
        string[] steps, flow;

        if (m == 0)
        {
            title = "古法挤服 · 连按回车";
            steps = new string[] {
                "1. 打开游戏：Play → 服务器列表，找到目标服务器。",
                "2. 选中服务器点击“连接”。若弹出“服务器人数已满”提示框，保持开启即可。",
                "3. 保持游戏窗口在前台，然后按下 " + hkStart + "。",
                "4. 工具会按设定的间隔连续按回车：自动关闭满员弹窗并重新连接。",
                "5. 再按 " + hkStart + " 停止。勾选“加载时停止重连”后，识别到加载画面也会停止。",
            };
            flow = new string[] {
                "1. 为什么建议改用新的“自动进服”？",
                "· 服务器近期新增了高频重连 30 秒冷却，古法挤服满员时反复撞门容易被冷却拦截。",
                "· “自动进服”在满员期间只后台查人数、不发连接请求，有空位再出手，推荐优先使用。",
                "",
                "2. 连按回车在做什么",
                "· 仅模拟按下回车键（关闭满员弹窗并再次尝试连接），不修改剪贴板。",
                "· 仅当游戏窗口处于前台时才会发送按键，切出游戏自动跳过。",
            };
        }
        else if (m == 1)
        {
            title = "古法挤服 · 单一 IP";
            steps = new string[] {
                "1. 启动游戏并停留在主菜单即可（无需打开游戏内服务器列表）。",
                "2. 在下方服务器列表中单击选中目标服务器。",
                "3. 如果列表中没有目标服务器，可输入“IP:端口”，或复制地址后点击“粘贴添加”。",
                "4. ★ 切回游戏后按 ~ 打开控制台（必须手动打开，否则无法写入连接指令）。",
                "5. 保持控制台打开，直接按 " + hkStart + " 开始粘贴并回车重连。",
                "6. 再按 " + hkStart + " 停止。勾选“加载时停止重连”后，识别到加载画面也会停止。",
            };
            flow = new string[] {
                "1. 为什么建议改用新的“自动进服”？",
                "· 服务器已加入高频重连冷却，满员期间持续发 connect 容易触发 30 秒惩罚。",
                "",
                "2. 工作方式",
                "· 自动把 \"connect IP:端口\" 写入剪贴板并在控制台粘贴回车，停止后自动恢复原剪贴板与输入法。",
                "· GMod 会拦截外部模拟打开控制台，因此需要手动按 ~ 打开控制台。",
            };
        }
        else if (m == 2)
        {
            title = "古法挤服 · 多服轮询";
            steps = new string[] {
                "1. 启动游戏并停留在主菜单。",
                "2. 在列表中勾选多个服务器（可用“全选 / 全不选”快速操作）。",
                "3. ★ 切回游戏后按 ~ 打开控制台（必须手动打开）。",
                "4. 保持控制台打开，直接按 " + hkStart + " 开始按顺序轮流发 connect。",
                "5. 再按 " + hkStart + " 停止。勾选“加载时停止重连”后，识别到加载画面也会停止。",
            };
            flow = new string[] {
                "1. 为什么建议改用新的“自动进服”？",
                "· 频繁重连可能触发服务器冷却。需要同时监测多台服务器时，建议使用“自动进服”。",
                "",
                "2. 多服轮询注意事项",
                "· 列表第一列带有 ▶ 标记的是当前正在尝试的目标；勾选越多，单服重试周期越长。",
            };
        }
        else
        {
            title = "自动进服 · 等待空位后通过 Steam 连接";
            steps = new string[] {
                "1. 勾选一台或多台服务器。工具箱会尝试连接最先满足空位条件的服务器。",
                "2. 选择「账号」身份：",
                "   · 无 VIP：至少有 9 个空位时才尝试连接，避开 8 个预留位。",
                "   · 有 VIP：有 1 个空位即可尝试连接。",
                "3. 设置查询间隔，并选择发出连接请求后停止监测，还是在连接失败后重试。",
                "4. 点击「开始自动进服」或按 " + hkStart + " 启动，再按一次即可停止。",
            };
            flow = new string[] {
                "1. 等待空位时会尝试连接吗？",
                "· 空位不足时只查询在线人数，不发送连接请求，也不使用键盘、鼠标或剪贴板。",
                "",
                "2. Steam 直连是如何工作的？",
                "· 空位足够时，工具箱会通过 Steam 请求连接。无需手动打开控制台。",
                "  如果空位已被其他玩家占用，这次连接仍可能失败。",
                "",
                "3. 如何判断是否需要重试？",
                "· 选择「失败后重试」后，工具箱会在冷却期间识别 GMod 画面。可切换到其他窗口，但请不要最小化游戏。",
                "  检测到加载画面后停止重试；确认服务器已满后，等待冷却结束再查找空位。",
            };
        }

        using (var f = new Form())
        {
            f.Text = "使用指南 · RX 工具箱";
            f.StartPosition = FormStartPosition.CenterParent;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ShowInTaskbar = false;
            f.BackColor = Color.White;
            f.ClientSize = new Size(784, 670);

            var lbTitle = new Label();
            lbTitle.Text = "当前模式：" + title;
            lbTitle.Font = TrackFont("Microsoft YaHei UI", 11f, FontStyle.Bold);
            lbTitle.ForeColor = Color.FromArgb(20, 60, 120);
            lbTitle.SetBounds(16, 10, 752, 26);
            f.Controls.Add(lbTitle);

            var tabsG = new ThemedTabControl();
            // 顶部警示条：控制台必须手动开 + 剪贴板会被刷屏
            var warn = new Label();
            warn.SetBounds(16, 40, 752, 40);
            warn.BackColor = Color.FromArgb(255, 240, 236);
            warn.ForeColor = Color.FromArgb(176, 40, 26);
            warn.Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Bold);
            warn.TextAlign = ContentAlignment.MiddleLeft;
            warn.Padding = new Padding(10, 0, 10, 0);
            if (m == 0)
            {
                warn.BackColor = Color.FromArgb(255, 249, 232);
                warn.ForeColor = Color.FromArgb(140, 90, 10);
                warn.Text = "⚠ 手动档无需控制台。请保持游戏窗口在前台，工具仅负责发送回车键。";
            }
            else if (m == 3)
            {
                warn.BackColor = Color.FromArgb(236, 245, 255);
                warn.ForeColor = Color.FromArgb(20, 68, 136);
                warn.Text = "💡 GMOD可挂后台，但建议不要最小化（无需打开控制台；选“失败后重试”时需靠未最小化窗口识屏）。";
            }
            else
            {
                warn.Text = "⚠ 开始前请先按 ~ 打开游戏控制台，外部工具无法代为呼出控制台";
            }
            f.Controls.Add(warn);

            tabsG.SetBounds(12, 88, 760, 524);
            tabsG.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            f.Controls.Add(tabsG);

            var p1 = new TabPage("① 按步骤操作");
            p1.BackColor = Color.White;
            p1.Padding = new Padding(10);
            var tbSteps = new TextBox();
            tbSteps.Multiline = true;
            tbSteps.ReadOnly = true;
            tbSteps.BorderStyle = BorderStyle.None;
            tbSteps.ScrollBars = ScrollBars.Vertical;
            tbSteps.BackColor = Color.White;
            tbSteps.Dock = DockStyle.Fill;
            tbSteps.Font = TrackFont("Microsoft YaHei UI", 10.5f, FontStyle.Regular);
            tbSteps.Text = string.Join(Environment.NewLine, steps);
            p1.Controls.Add(tbSteps);
            tabsG.TabPages.Add(p1);

            var p2 = new TabPage("② 原理与工作流");
            p2.BackColor = Color.FromArgb(253, 251, 245);
            p2.Padding = new Padding(10);
            var tbFlow = new TextBox();
            tbFlow.Multiline = true;
            tbFlow.ReadOnly = true;
            tbFlow.BorderStyle = BorderStyle.None;
            tbFlow.ScrollBars = ScrollBars.Vertical;
            tbFlow.BackColor = Color.FromArgb(253, 251, 245);
            tbFlow.Dock = DockStyle.Fill;
            tbFlow.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
            tbFlow.Text = string.Join(Environment.NewLine, flow);
            p2.Controls.Add(tbFlow);
            tabsG.TabPages.Add(p2);

            var p3 = new TabPage("③ 如何收藏服务器");
            p3.BackColor = Color.White;
            p3.Padding = new Padding(10);

            Image imgL = LoadGuideImg("guide_srv.jpg", ref guideImgL);
            Image imgR = LoadGuideImg("guide_ip.png", ref guideImgR);

            var lb31 = new Label();
            lb31.Text = (imgL != null)
                ? "① 在游戏内点击目标服务器，右上角会弹出该服信息栏（下图红框）"
                : "① 在游戏内服务器列表点击目标服务器，右上角会弹出该服信息栏";
            lb31.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            lb31.ForeColor = Color.FromArgb(20, 60, 120);
            lb31.SetBounds(10, 10, 720, 22);
            p3.Controls.Add(lb31);

            if (imgL != null)
            {
                var pbL = new PictureBox();
                pbL.SizeMode = PictureBoxSizeMode.Zoom;
                pbL.BorderStyle = BorderStyle.FixedSingle;
                pbL.Image = imgL;
                pbL.SetBounds(10, 38, 340, 191);
                p3.Controls.Add(pbL);
            }

            var lb32 = new Label();
            lb32.Text = (imgL != null)
                ? ("左侧：游戏内的服务器列表，单击任意一行\r\n"
                   + "右上角：对应的服务器详情窗口\r\n\r\n"
                   + "选中服务器后，右上角详情栏才会显示完整的服务器名称和 IP:端口。")
                : ("进入游戏 → Play → 服务器列表，单击选中你常去的服务器；\r\n"
                   + "选中后右侧/右上角详情栏就会显示完整的服务器名称和 IP:端口。");
            lb32.Font = TrackFont("Microsoft YaHei UI", 9f, FontStyle.Regular);
            lb32.ForeColor = Color.FromArgb(70, 80, 95);
            lb32.SetBounds(imgL != null ? 360 : 10, 40, imgL != null ? 380 : 720, imgL != null ? 100 : 54);
            p3.Controls.Add(lb32);

            var lb33 = new Label();
            lb33.Text = (imgR != null)
                ? "② 鼠标选中黄框内的 IP:端口，按 Ctrl+C 复制"
                : "② 鼠标拖选服务器详情栏里的 IP:端口（如 127.0.0.1:27015），按 Ctrl+C 复制";
            lb33.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            lb33.ForeColor = Color.FromArgb(20, 60, 120);
            lb33.SetBounds(10, (imgL != null || imgR != null) ? 236 : 114, 720, 22);
            p3.Controls.Add(lb33);

            if (imgR != null)
            {
                var pbR = new PictureBox();
                pbR.SizeMode = PictureBoxSizeMode.Zoom;
                pbR.BorderStyle = BorderStyle.FixedSingle;
                pbR.Image = imgR;
                pbR.SetBounds(10, 262, 720, 172);
                p3.Controls.Add(pbR);
            }

            var lb34 = new Label();
            lb34.Text = "③ 回到工具箱，点击“粘贴添加”，或在“IP:端口”中粘贴地址后点击“★ 加入收藏”。\r\n"
                + "    工具箱会尝试查询并保存服务器名称。如需删除，请选中该行，点击“删除所选行”。";
            lb34.Font = TrackFont("Microsoft YaHei UI", 9f, FontStyle.Regular);
            lb34.ForeColor = Color.FromArgb(70, 80, 95);
            lb34.SetBounds(10, (imgR != null) ? 440 : ((imgL != null) ? 300 : 148), 720, 56);
            p3.Controls.Add(lb34);

            tabsG.TabPages.Add(p3);

            var bOk = new Button();
            bOk.Text = "知道了";
            bOk.SetBounds(676, 622, 92, 32);
            bOk.DialogResult = DialogResult.OK;
            f.Controls.Add(bOk);
            f.AcceptButton = bOk;
            f.CancelButton = bOk;

            ThemeDialog(f);
            if (IsDark)
            {
                if (m == 0)
                {
                    warn.BackColor = Color.FromArgb(62, 50, 24);
                    warn.ForeColor = Color.FromArgb(245, 210, 120);
                }
                else if (m == 3)
                {
                    warn.BackColor = Color.FromArgb(24, 42, 68);
                    warn.ForeColor = Color.FromArgb(135, 195, 255);
                }
                else
                {
                    warn.BackColor = Color.FromArgb(68, 32, 28);
                    warn.ForeColor = Color.FromArgb(248, 160, 148);
                }
            }
            Native.Log("guide shown, mode=" + m);
            f.ShowDialog(this);
        }
    }
}
