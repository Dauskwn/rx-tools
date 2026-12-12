using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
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
    void CreateToolUtilityButtons(Control host)
    {
        bLog = new Button();
        bLog.Text = "查看日志";
        bLog.SetBounds(624, 10, 96, 36);
        bLog.Click += delegate
        {
            try
            {
                if (!string.IsNullOrEmpty(Native.LogPath) && File.Exists(Native.LogPath))
                {
                    using (var proc = System.Diagnostics.Process.Start(Native.LogPath)) { }
                }
                else
                {
                    toast.ShowText("还没有日志文件");
                }
            }
            catch (Exception ex) { toast.ShowText("打不开日志：" + ex.Message); }
        };
        host.Controls.Add(bLog);

        // 关闭热键：把 F5/F6… 还给系统（按钮本身也有 Ctrl+F10 开关）
        btnHotkeyOff = new Button();
        btnHotkeyOff.Text = "关闭热键 (" + ToggleKeyName() + ")";
        btnHotkeyOff.FlatStyle = FlatStyle.Flat;
        btnHotkeyOff.SetBounds(440, 10, 176, 36);
        btnHotkeyOff.ForeColor = Color.FromArgb(60, 90, 140);
        btnHotkeyOff.FlatAppearance.BorderColor = Color.FromArgb(180, 205, 238);
        btnHotkeyOff.Click += delegate { ToggleHotkeys(); };
        var tipHotkeyOff = new ToolTip(uiComponents);
        tipHotkeyOff.ToolTipIcon = ToolTipIcon.Warning;
        tipHotkeyOff.ToolTipTitle = "注意：关闭热键将交还按键给游戏";
        tipHotkeyOff.InitialDelay = 200;
        tipHotkeyOff.AutoPopDelay = 12000;
        tipHotkeyOff.ShowAlways = true;
        tipHotkeyOff.SetToolTip(btnHotkeyOff,
            "关闭热键后，F5~F8 等按键将恢复由 GMod 自身快捷键接管。\r\n请小心误触重新进服等较危险的游戏快捷键/组合键！");
        host.Controls.Add(btnHotkeyOff);

        btnHotkey = new Button();
        btnHotkey.Text = "热键设置";
        btnHotkey.SetBounds(728, 10, 104, 36);
        btnHotkey.Click += delegate { ShowHotkeyDialog(); };
        host.Controls.Add(btnHotkey);
    }


    Panel CreateJoinPanel(Control page, int topY)
    {
        // ================= 挤服面板 =================
        var pJoin = new Panel();
        pJoin.SetBounds(8, topY, page.ClientSize.Width - 16, page.ClientSize.Height - topY - 8);
        pJoin.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        page.Controls.Add(pJoin);

        btnAuto = new Button();
        btnAuto.Text = "▶ 开始自动进服 (" + KeyName(2) + ")";
        btnAuto.Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Bold);
        btnAuto.BackColor = Color.FromArgb(224, 240, 255);
        btnAuto.ForeColor = Color.FromArgb(12, 62, 130);
        btnAuto.FlatStyle = FlatStyle.Flat;
        btnAuto.FlatAppearance.BorderColor = Color.FromArgb(140, 185, 240);
        btnAuto.Cursor = Cursors.Hand;
        btnAuto.SetBounds(8, 4, 156, 38);
        btnAuto.Click += delegate { ToggleStart(); };
        pJoin.Controls.Add(btnAuto);

        lblMode = new Label();
        lblMode.Text = "模式：";
        lblMode.UseMnemonic = false;
        lblMode.SetBounds(168, 13, 56, 22);
        pJoin.Controls.Add(lblMode);

        rbTapMode = new RadioButton(); rbTapMode.Visible = false;
        rbOneIp = new RadioButton(); rbOneIp.Checked = true; rbOneIp.Visible = false;
        rbPollMode = new RadioButton(); rbPollMode.Visible = false;
        rbSlotMode = new RadioButton(); rbSlotMode.Checked = true; rbSlotMode.Visible = false;
        pJoin.Controls.Add(rbTapMode);
        pJoin.Controls.Add(rbOneIp);
        pJoin.Controls.Add(rbPollMode);
        pJoin.Controls.Add(rbSlotMode);

        segJoinMode = new RxSegmentedControl();
        segJoinMode.Items = new string[] { "自动进服", "古法挤服" };
        segJoinMode.SetBounds(226, 8, 168, 30);
        segJoinMode.SelectedIndexChanged += delegate
        {
            suppressModeEvent = true;
            bool wantSlot = (segJoinMode.SelectedIndex == 0);
            rbSlotMode.Checked = wantSlot;
            if (!wantSlot && segLegacyMode != null)
            {
                int legIdx = segLegacyMode.SelectedIndex;
                rbTapMode.Checked = (legIdx == 0);
                rbOneIp.Checked = (legIdx == 1);
                rbPollMode.Checked = (legIdx == 2);
            }
            suppressModeEvent = false;
            OnModeChanged();
        };
        pJoin.Controls.Add(segJoinMode);

        btnGuide = new Button();
        btnGuide.Text = "?";
        btnGuide.Font = TrackFont("Microsoft YaHei UI", 9f, FontStyle.Bold);
        btnGuide.SetBounds(400, 10, 26, 26);
        btnGuide.Click += delegate { ShowGuide(); };
        pJoin.Controls.Add(btnGuide);

        var tipGuide = new ToolTip(uiComponents);
        tipGuide.InitialDelay = 300;
        tipGuide.SetToolTip(btnGuide, "使用指南：查看当前模式的具体操作步骤与原理说明");

        lblSpeed = new Label();
        lblSpeed.Text = "重连间隔：";
        lblSpeed.UseMnemonic = false;
        lblSpeed.SetBounds(432, 13, 80, 22);
        pJoin.Controls.Add(lblSpeed);

        cmbSpeed = new ThemedComboBox();
        cmbSpeed.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbSpeed.Items.AddRange(TapIntervals);
        cmbSpeed.SelectedIndex = 1;
        cmbSpeed.SetBounds(512, 10, 78, 26);
        cmbSpeed.SelectedIndexChanged += delegate { SaveSettings(); RefreshUi(true); };
        pJoin.Controls.Add(cmbSpeed);
        tipGuide.SetToolTip(cmbSpeed, "古法挤服每隔多少毫秒重试发一次连接/回车（推荐 200ms）");

        chkOcr = new CheckBox();
        chkOcr.Text = "进服后自动停";
        chkOcr.Checked = true;
        chkOcr.SetBounds(596, 12, 152, 24);
        chkOcr.CheckedChanged += delegate
        {
            SaveSettings();
            if (!chkOcr.Checked) tapOcrFail = 0;
            RefreshUi(true);
        };
        pJoin.Controls.Add(chkOcr);
        tipGuide.SetToolTip(chkOcr, "自动识别游戏“正在加载插件”画面：确认已连上服务器后立刻停止，防止误踢回主菜单");

        pnlSlotOpts = new Panel();
        pnlSlotOpts.Tag = "rx-surface-card";
        pnlSlotOpts.BackColor = ThemePalette.SurfaceAlt;
        pnlSlotOpts.SetBounds(8, 44, 760, 62);
        pnlSlotOpts.Visible = false;
        pnlSlotOpts.Paint += delegate(object snd, PaintEventArgs pe)
        {
            var pnl = snd as Panel;
            if (pnl == null || pnl.Width < 4 || pnl.Height < 4) return;
            pe.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var pen = new Pen(ThemePalette.BorderSubtle, 1f))
                Native.DrawRoundedRect(pe.Graphics, pen, new Rectangle(0, 0, pnl.Width - 1, pnl.Height - 1), 6);
            using (var barBrush = new SolidBrush(ThemePalette.Accent))
                pe.Graphics.FillRectangle(barBrush, 1, 5, 3, pnl.Height - 10);
        };
        pJoin.Controls.Add(pnlSlotOpts);

        var lblSlotVip = new Label();
        lblSlotVip.Text = "账号：";
        lblSlotVip.UseMnemonic = false;
        lblSlotVip.BackColor = Color.Transparent;
        lblSlotVip.SetBounds(12, 8, 54, 20);
        pnlSlotOpts.Controls.Add(lblSlotVip);

        cmbSlotVip = new ThemedComboBox();
        cmbSlotVip.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbSlotVip.Items.AddRange(new object[] { "无 VIP（避开8预留位）", "有 VIP（有空位即进）" });
        cmbSlotVip.SelectedIndex = 1;
        cmbSlotVip.SetBounds(66, 4, 172, 26);
        cmbSlotVip.SelectedIndexChanged += delegate
        {
            if (suppressSettingsSave) return;
            slotHasVip = cmbSlotVip.SelectedIndex;
            SaveSettings();
            UpdateJoinHint();
            RefreshUi(true);
        };
        pnlSlotOpts.Controls.Add(cmbSlotVip);
        tipGuide.SetToolTip(cmbSlotVip, "服务器固定保留 8 个 VIP 预留位：无 VIP 需剩 >8 个空位才触发进服，避免误撞 30 秒挤服冷却");

        var lblSlotPoll = new Label();
        lblSlotPoll.Text = "检测频率：";
        lblSlotPoll.UseMnemonic = false;
        lblSlotPoll.BackColor = Color.Transparent;
        lblSlotPoll.SetBounds(248, 8, 82, 20);
        pnlSlotOpts.Controls.Add(lblSlotPoll);

        cmbSlotPollSec = new ThemedComboBox();
        cmbSlotPollSec.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbSlotPollSec.Items.AddRange(new object[] { "1 秒", "2 秒", "3 秒", "0.5 秒" });
        cmbSlotPollSec.SelectedIndex = 0;
        cmbSlotPollSec.SetBounds(330, 4, 74, 26);
        cmbSlotPollSec.SelectedIndexChanged += delegate
        {
            if (suppressSettingsSave) return;
            slotPollIdx = cmbSlotPollSec.SelectedIndex;
            SaveSettings();
            UpdateJoinHint();
            RefreshUi(true);
        };
        pnlSlotOpts.Controls.Add(cmbSlotPollSec);
        tipGuide.SetToolTip(cmbSlotPollSec, "后台每隔几秒查一次在线人数（仅查询人数、不向游戏发连接请求，不会触发 30 秒冷却）");

        var lblSlotAfter = new Label();
        lblSlotAfter.Text = "触发进服后：";
        lblSlotAfter.UseMnemonic = false;
        lblSlotAfter.BackColor = Color.Transparent;
        lblSlotAfter.SetBounds(414, 8, 102, 20);
        pnlSlotOpts.Controls.Add(lblSlotAfter);

        cmbSlotAfter = new ThemedComboBox();
        cmbSlotAfter.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbSlotAfter.Items.AddRange(new object[] { "停止", "失败后重试" });
        cmbSlotAfter.SelectedIndex = 0;
        cmbSlotAfter.SetBounds(516, 4, 132, 26);
        cmbSlotAfter.SelectedIndexChanged += delegate
        {
            if (suppressSettingsSave) return;
            slotAfterMode = cmbSlotAfter.SelectedIndex;
            SaveSettings();
            ApplyModeUi();
            UpdateJoinHint();
            RefreshUi(true);
        };
        pnlSlotOpts.Controls.Add(cmbSlotAfter);
        tipGuide.SetToolTip(cmbSlotAfter, "失败后重试：触发进服后停等 35 秒避开冷却，由后台识屏确认是否成功加载，未进服则继续自动蹲下一波空位");

        lblSlotMethod = new Label();
        lblSlotMethod.Text = "💡 提示：GMOD可挂后台，但建议不要最小化（选“失败后重试”时需保持未最小化以便后台识屏）";
        lblSlotMethod.UseMnemonic = false;
        lblSlotMethod.AutoEllipsis = true;
        lblSlotMethod.Font = TrackFont("Microsoft YaHei UI", 8.8f, FontStyle.Bold);
        lblSlotMethod.ForeColor = Color.FromArgb(24, 78, 148);
        lblSlotMethod.BackColor = Color.Transparent;
        lblSlotMethod.TextAlign = ContentAlignment.MiddleLeft;
        lblSlotMethod.SetBounds(12, 36, 736, 20);
        pnlSlotOpts.Controls.Add(lblSlotMethod);

        pnlLegacyOpts = new Panel();
        pnlLegacyOpts.Tag = "rx-surface-card";
        pnlLegacyOpts.BackColor = ThemePalette.SurfaceAlt;
        pnlLegacyOpts.SetBounds(8, 44, 760, 62);
        pnlLegacyOpts.Visible = false;
        pnlLegacyOpts.Paint += delegate(object snd, PaintEventArgs pe)
        {
            var pnl = snd as Panel;
            if (pnl == null || pnl.Width < 4 || pnl.Height < 4) return;
            pe.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var pen = new Pen(ThemePalette.BorderSubtle, 1f))
                Native.DrawRoundedRect(pe.Graphics, pen, new Rectangle(0, 0, pnl.Width - 1, pnl.Height - 1), 6);
            using (var barBrush = new SolidBrush(IsDark ? Color.FromArgb(240, 173, 78) : Color.FromArgb(217, 119, 6)))
                pe.Graphics.FillRectangle(barBrush, 1, 5, 3, pnl.Height - 10);
        };
        pJoin.Controls.Add(pnlLegacyOpts);

        var lblLegacyWay = new Label();
        lblLegacyWay.Text = "重连方式：";
        lblLegacyWay.UseMnemonic = false;
        lblLegacyWay.BackColor = Color.Transparent;
        lblLegacyWay.SetBounds(12, 8, 82, 20);
        pnlLegacyOpts.Controls.Add(lblLegacyWay);

        segLegacyMode = new RxSegmentedControl();
        segLegacyMode.Items = new string[] { "连按回车", "单一 IP", "多服轮询" };
        segLegacyMode.SetSelectedSilent(1);
        segLegacyMode.SetBounds(96, 4, 264, 28);
        segLegacyMode.SelectedIndexChanged += delegate
        {
            suppressModeEvent = true;
            int legIdx = segLegacyMode.SelectedIndex;
            rbSlotMode.Checked = false;
            rbTapMode.Checked = (legIdx == 0);
            rbOneIp.Checked = (legIdx == 1);
            rbPollMode.Checked = (legIdx == 2);
            suppressModeEvent = false;
            OnModeChanged();
        };
        pnlLegacyOpts.Controls.Add(segLegacyMode);

        lblLegacyHintMini = new Label();
        lblLegacyHintMini.Text = "需先按 ~ 打开游戏控制台";
        lblLegacyHintMini.UseMnemonic = false;
        lblLegacyHintMini.AutoEllipsis = true;
        lblLegacyHintMini.ForeColor = Color.FromArgb(95, 110, 128);
        lblLegacyHintMini.BackColor = Color.Transparent;
        lblLegacyHintMini.SetBounds(372, 8, 376, 20);
        pnlLegacyOpts.Controls.Add(lblLegacyHintMini);

        lblLegacyWarn = new Label();
        lblLegacyWarn.Text = "⚠ 由于服务器对高频重连行为增加了冷却机制，建议改用新的自动进服功能";
        lblLegacyWarn.UseMnemonic = false;
        lblLegacyWarn.AutoEllipsis = true;
        lblLegacyWarn.Font = TrackFont("Microsoft YaHei UI", 8.8f, FontStyle.Bold);
        lblLegacyWarn.ForeColor = Color.FromArgb(166, 72, 14);
        lblLegacyWarn.BackColor = Color.Transparent;
        lblLegacyWarn.SetBounds(12, 36, 736, 20);
        pnlLegacyOpts.Controls.Add(lblLegacyWarn);

        lblListHint = new Label();
        lblListHint.Text = "单击选中目标服务器，点表头可排序";
        lblListHint.AutoEllipsis = true;
        lblListHint.UseMnemonic = false;
        lblListHint.ForeColor = Color.FromArgb(70, 90, 110);
        lblListHint.SetBounds(8, 52, 540, 22);
        pJoin.Controls.Add(lblListHint);

        btnCheckAll = new Button();
        btnCheckAll.Text = "全选";
        btnCheckAll.SetBounds(680, 46, 64, 28);
        btnCheckAll.Click += delegate { SetAllChecks(true); };
        pJoin.Controls.Add(btnCheckAll);

        btnUncheckAll = new Button();
        btnUncheckAll.Text = "全不选";
        btnUncheckAll.SetBounds(750, 46, 74, 28);
        btnUncheckAll.Click += delegate { SetAllChecks(false); };
        pJoin.Controls.Add(btnUncheckAll);

        btnRefreshFav = new Button();
        btnRefreshFav.Text = "↻ 刷新人数";
        btnRefreshFav.BackColor = Color.FromArgb(236, 244, 255);
        btnRefreshFav.ForeColor = Color.FromArgb(24, 64, 128);
        btnRefreshFav.FlatStyle = FlatStyle.Flat;
        btnRefreshFav.FlatAppearance.BorderColor = Color.FromArgb(170, 200, 238);
        btnRefreshFav.SetBounds(832, 46, 104, 28);
        btnRefreshFav.Click += delegate { RefreshAllFavs(); };
        pJoin.Controls.Add(btnRefreshFav);

        btnSyncSrv = new Button();
        btnSyncSrv.Text = "同步线上";
        btnSyncSrv.BackColor = Color.FromArgb(244, 248, 255);
        btnSyncSrv.ForeColor = Color.FromArgb(24, 64, 128);
        btnSyncSrv.FlatStyle = FlatStyle.Flat;
        btnSyncSrv.FlatAppearance.BorderColor = Color.FromArgb(180, 205, 238);
        btnSyncSrv.SetBounds(742, 46, 82, 28);
        btnSyncSrv.Click += delegate { TriggerManualServerSync(); };
        var tipSyncSrv = new ToolTip(uiComponents);
        tipSyncSrv.SetToolTip(btnSyncSrv, "从线上同步最新服务器列表并合并（已有 IP 保留你的备注）");
        pJoin.Controls.Add(btnSyncSrv);

        lvSrv = new BufferedListView();
        lvSrv.View = View.Details;
        lvSrv.CheckBoxes = true;
        lvSrv.FullRowSelect = true;
        lvSrv.MultiSelect = true;
        lvSrv.HideSelection = false;
        lvSrv.HeaderStyle = ColumnHeaderStyle.Clickable;
        lvSrv.Columns.Add("备注名", 90);
        lvSrv.Columns.Add("真实服务器名（A2S 探测）", 202);
        lvSrv.Columns.Add("地图", 104);
        lvSrv.Columns.Add("回合", 116);
        lvSrv.Columns.Add("延迟", 66, HorizontalAlignment.Right);
        lvSrv.Columns.Add("人数", 102, HorizontalAlignment.Right);
        lvSrv.Columns.Add("地址", 158);
        lvSrv.SetBounds(8, 80, 900, 290);
        lvSrv.ColumnClick += delegate(object snd, ColumnClickEventArgs ce) { SortSrvListByColumn(ce.Column); };
        lvSrv.SelectedIndexChanged += delegate
        {
            SyncActiveTargets();
            UpdateJoinHint();
            RefreshUi(false);
        };
        lvSrv.ItemCheck += delegate
        {
            if (suppressListCheck) return;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    SyncActiveTargets();
                    UpdateJoinHint();
                    RefreshUi(false);
                }));
            }
            catch { }
        };
        pJoin.Controls.Add(lvSrv);

        lblTapGuide = new Label();
        lblTapGuide.BackColor = Color.FromArgb(255, 252, 244);
        lblTapGuide.ForeColor = Color.FromArgb(120, 80, 10);
        lblTapGuide.BorderStyle = BorderStyle.FixedSingle;
        lblTapGuide.Padding = new Padding(14, 12, 14, 12);
        lblTapGuide.Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Regular);
        lblTapGuide.SetBounds(8, 80, 900, 300);
        lblTapGuide.Visible = false;
        pJoin.Controls.Add(lblTapGuide);

        lblNewIp = new Label();
        lblNewIp.Text = "IP:端口";
        lblNewIp.SetBounds(8, 396, 54, 22);
        pJoin.Controls.Add(lblNewIp);

        txtNewIp = new TextBox();
        txtNewIp.SetBounds(64, 394, 176, 26);
        txtNewIp.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { AddFavFromBox(); e.Handled = true; e.SuppressKeyPress = true; }
        };
        pJoin.Controls.Add(txtNewIp);

        lblNewAlias = new Label();
        lblNewAlias.Text = "备注:";
        lblNewAlias.SetBounds(248, 396, 40, 22);
        pJoin.Controls.Add(lblNewAlias);

        txtNewAlias = new TextBox();
        txtNewAlias.SetBounds(290, 394, 96, 26);
        txtNewAlias.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { AddFavFromBox(); e.Handled = true; e.SuppressKeyPress = true; }
        };
        pJoin.Controls.Add(txtNewAlias);

        btnAddFav = new Button();
        btnAddFav.Text = "★ 加入收藏";
        btnAddFav.BackColor = Color.FromArgb(236, 244, 255);
        btnAddFav.ForeColor = Color.FromArgb(24, 64, 128);
        btnAddFav.FlatStyle = FlatStyle.Flat;
        btnAddFav.FlatAppearance.BorderColor = Color.FromArgb(170, 200, 238);
        btnAddFav.SetBounds(394, 392, 104, 30);
        btnAddFav.Click += delegate { AddFavFromBox(); };
        pJoin.Controls.Add(btnAddFav);

        btnPasteFav = new Button();
        btnPasteFav.Text = "粘贴加服";
        btnPasteFav.SetBounds(504, 392, 84, 30);
        btnPasteFav.Click += delegate { PasteAndAddFav(); };
        pJoin.Controls.Add(btnPasteFav);

        btnEditFav = new Button();
        btnEditFav.Text = "编辑…";
        btnEditFav.SetBounds(594, 392, 76, 30);
        btnEditFav.Click += delegate { EditSelectedFav(); };
        pJoin.Controls.Add(btnEditFav);

        btnDelFav = new Button();
        btnDelFav.Text = "删除选中";
        btnDelFav.SetBounds(676, 392, 88, 30);
        btnDelFav.Click += delegate { DeleteSelectedFav(); };
        pJoin.Controls.Add(btnDelFav);

        cmsSrv = new ContextMenuStrip(uiComponents);
        cmsSrv.Items.Add("复制选中服务器 IP:端口", null, delegate
        {
            string a = SelectedAddr();
            if (a.Length > 0) CopyToClipboard("服务器地址", a);
        });
        cmsSrv.Items.Add("复制 connect 连接命令", null, delegate
        {
            string a = SelectedAddr();
            if (a.Length > 0) CopyToClipboard("连接命令", "connect " + a);
        });
        cmsSrv.Items.Add(new ToolStripSeparator());
        cmsSrv.Items.Add("编辑备注名 / IP… (F2)", null, delegate { EditSelectedFav(); });
        cmsSrv.Items.Add("勾选选中行", null, delegate { SetChecksOnSelection(true); });
        cmsSrv.Items.Add("取消勾选选中行", null, delegate { SetChecksOnSelection(false); });
        cmsSrv.Items.Add("刷新选中行的人数", null, delegate { RefreshSelectedFavs(); });
        cmsSrv.Items.Add(new ToolStripSeparator());
        cmsSrv.Items.Add("删除选中 (Delete)", null, delegate { DeleteSelectedFav(); });
        lvSrv.ContextMenuStrip = cmsSrv;
        lvSrv.MouseDown += delegate(object snd, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            ListViewItem it = lvSrv.GetItemAt(e.X, e.Y);
            if (it != null && !it.Selected)
            {
                lvSrv.SelectedItems.Clear();
                it.Selected = true;
                it.Focused = true;
            }
        };
        lvSrv.DoubleClick += delegate { EditSelectedFav(); };
        lvSrv.KeyDown += delegate(object snd, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete) { e.Handled = true; DeleteSelectedFav(); }
            else if (e.KeyCode == Keys.F2) { e.Handled = true; EditSelectedFav(); }
            else if (e.Control && e.KeyCode == Keys.C)
            {
                string a = SelectedAddr();
                if (a.Length > 0) CopyToClipboard("服务器地址", a);
                e.Handled = true;
            }
        };

        lblJoinHint = new Label();
        lblJoinHint.ForeColor = Color.FromArgb(40, 70, 110);
        lblJoinHint.SetBounds(8, 428, 900, 44);
        pJoin.Controls.Add(lblJoinHint);

        pJoinPanel = pJoin;
        pJoin.Resize += delegate { LayoutJoin(); };
        return pJoin;
    }

    Panel CreateCrossPanel(Control page, int topY)
    {
        // ================= 准星面板 =================
        var pCross = new Panel();
        pCross.SetBounds(8, topY, page.ClientSize.Width - 16, page.ClientSize.Height - topY - 8);
        pCross.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        page.Controls.Add(pCross);
        pCrossPanel = pCross;
        pCross.Resize += delegate { LayoutCrossPanel(); };

        btnCross = new Button();
        btnCross.Text = "准星开关 (" + KeyName(4) + ")";
        btnCross.Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Bold);
        btnCross.BackColor = Color.FromArgb(228, 242, 255);
        btnCross.ForeColor = Color.FromArgb(24, 64, 128);
        btnCross.FlatStyle = FlatStyle.Flat;
        btnCross.FlatAppearance.BorderColor = Color.FromArgb(140, 185, 240);
        btnCross.SetBounds(8, 4, 170, 36);
        btnCross.Click += delegate { ToggleCross(); };
        pCross.Controls.Add(btnCross);

        btnColor = new Button();
        btnColor.Text = "换颜色 (" + KeyName(3) + ")";
        btnColor.SetBounds(186, 4, 120, 36);
        btnColor.Click += delegate
        {
            overlay.CycleColor();
            suppressSettingsSave = true;
            if (cmbColor != null) cmbColor.SelectedIndex = overlay.ColorIndex;
            suppressSettingsSave = false;
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
            RefreshUi(true);
        };
        pCross.Controls.Add(btnColor);

        var lblColorPick = new Label();
        lblColorPick.Text = "颜色：";
        lblColorPick.SetBounds(322, 12, 48, 22);
        pCross.Controls.Add(lblColorPick);

        cmbColor = new ThemedComboBox();
        cmbColor.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbColor.Items.AddRange(Overlay.ColorNames);
        cmbColor.SelectedIndex = 0;
        cmbColor.SetBounds(372, 9, 110, 26);
        cmbColor.SelectedIndexChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.ColorIndex = cmbColor.SelectedIndex;
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
            RefreshUi(true);
        };
        pCross.Controls.Add(cmbColor);

        var lblOutline = new Label();
        lblOutline.Text = "黑描边：";
        lblOutline.SetBounds(496, 12, 58, 22);
        pCross.Controls.Add(lblOutline);

        nCrossOutline = new NumericUpDown();
        nCrossOutline.Minimum = 0; nCrossOutline.Maximum = 2;
        nCrossOutline.Value = overlay.OutlineWidth;
        nCrossOutline.SetBounds(556, 9, 50, 26);
        nCrossOutline.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.OutlineWidth = (int)nCrossOutline.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
        };
        pCross.Controls.Add(nCrossOutline);

        var lblOpacity = new Label();
        lblOpacity.Text = "透明度%：";
        lblOpacity.SetBounds(618, 12, 66, 22);
        pCross.Controls.Add(lblOpacity);

        nCrossOpacity = new NumericUpDown();
        nCrossOpacity.Minimum = 20; nCrossOpacity.Maximum = 100;
        nCrossOpacity.Increment = 5;
        nCrossOpacity.Value = overlay.OpacityPct;
        nCrossOpacity.SetBounds(686, 9, 58, 26);
        nCrossOpacity.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.OpacityPct = (int)nCrossOpacity.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
        };
        pCross.Controls.Add(nCrossOpacity);

        var lblStyle = new Label();
        lblStyle.Text = "样式：";
        lblStyle.SetBounds(8, 56, 48, 22);
        pCross.Controls.Add(lblStyle);

        cmbStyle = new ThemedComboBox();
        cmbStyle.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbStyle.Items.AddRange(Overlay.Styles);
        cmbStyle.SelectedIndex = 0;
        cmbStyle.SetBounds(58, 54, 180, 26);
        cmbStyle.SelectedIndexChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.StyleIndex = cmbStyle.SelectedIndex;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            toast.ShowText("准星样式：" + cmbStyle.Text);
            SyncCrossPresetUiState();
            SaveSettings();
            RefreshUi(true);
        };
        pCross.Controls.Add(cmbStyle);

        var lblThick = new Label();
        lblThick.Text = "线宽：";
        lblThick.SetBounds(256, 56, 48, 22);
        pCross.Controls.Add(lblThick);

        nThick = new NumericUpDown();
        nThick.Minimum = 1; nThick.Maximum = 6;
        nThick.Value = overlay.Thickness;
        nThick.SetBounds(306, 54, 56, 26);
        nThick.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.Thickness = (int)nThick.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
        };
        pCross.Controls.Add(nThick);

        var lblLen = new Label();
        lblLen.Text = "臂长：";
        lblLen.SetBounds(378, 56, 48, 22);
        pCross.Controls.Add(lblLen);

        nLen = new NumericUpDown();
        nLen.Minimum = 3; nLen.Maximum = 40;
        nLen.Value = overlay.Length;
        nLen.SetBounds(428, 54, 56, 26);
        nLen.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.Length = (int)nLen.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
        };
        pCross.Controls.Add(nLen);

        var lblGap = new Label();
        lblGap.Text = "间隙：";
        lblGap.SetBounds(500, 56, 48, 22);
        pCross.Controls.Add(lblGap);

        nGap = new NumericUpDown();
        nGap.Minimum = 0; nGap.Maximum = 30;
        nGap.Value = overlay.Gap;
        nGap.SetBounds(550, 54, 56, 26);
        nGap.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.Gap = (int)nGap.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
        };
        pCross.Controls.Add(nGap);

        var lblDot = new Label();
        lblDot.Text = "中心点：";
        lblDot.SetBounds(622, 56, 58, 22);
        pCross.Controls.Add(lblDot);

        nDot = new NumericUpDown();
        nDot.Minimum = 0; nDot.Maximum = 8;
        nDot.Value = overlay.DotSize;
        nDot.SetBounds(682, 54, 56, 26);
        nDot.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.DotSize = (int)nDot.Value;
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
        };
        pCross.Controls.Add(nDot);

        crossPreview = new CrosshairPreview(overlay);
        crossPreview.SetBounds(8, 96, 210, 210);
        crossPreview.Cursor = Cursors.Hand;
        crossPreview.Click += delegate
        {
            overlay.CycleColor();
            suppressSettingsSave = true;
            if (cmbColor != null) cmbColor.SelectedIndex = overlay.ColorIndex;
            suppressSettingsSave = false;
            crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
            RefreshUi(true);
        };
        pCross.Controls.Add(crossPreview);

        PaintEventHandler drawCardBorder = delegate(object snd, PaintEventArgs pe)
        {
            var pnl = (Panel)snd;
            pe.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var pen = new Pen(ThemePalette.BorderSubtle, 1f))
                Native.DrawRoundedRect(pe.Graphics, pen, new Rectangle(0, 0, pnl.Width - 1, pnl.Height - 1), 8);
        };

        // 卡片 1：准星多方案预设卡片条
        var cardPreset = new Panel();
        cardPreset.Tag = "rx-surface-card";
        cardPreset.BackColor = ThemePalette.SurfaceAlt;
        cardPreset.SetBounds(230, 96, 514, 112);
        cardPreset.Paint += drawCardBorder;
        pCross.Controls.Add(cardPreset);
        cardCrossPreset = cardPreset;

        var lblPresetHead = new Label();
        lblPresetHead.Text = "准星方案";
        lblPresetHead.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        lblPresetHead.SetBounds(10, 6, 68, 20);
        cardPreset.Controls.Add(lblPresetHead);

        var lblPresetSub = new Label();
        lblPresetSub.Text = "单击切换 · 右键管理";
        lblPresetSub.Font = TrackFont("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
        lblPresetSub.ForeColor = Color.Gray;
        lblPresetSub.SetBounds(80, 8, 140, 18);
        cardPreset.Controls.Add(lblPresetSub);

        btnCrossPresetSave = new Button();
        btnCrossPresetSave.Text = "保存覆盖";
        btnCrossPresetSave.Font = TrackFont("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
        btnCrossPresetSave.SetBounds(354, 4, 78, 24);
        btnCrossPresetSave.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnCrossPresetSave.Click += delegate { SaveCurrentToActiveCrossPreset(); };
        cardPreset.Controls.Add(btnCrossPresetSave);

        btnCrossPresetAdd = new Button();
        btnCrossPresetAdd.Text = "＋ 新建";
        btnCrossPresetAdd.Font = TrackFont("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        btnCrossPresetAdd.BackColor = Color.FromArgb(228, 242, 255);
        btnCrossPresetAdd.ForeColor = Color.FromArgb(24, 64, 128);
        btnCrossPresetAdd.SetBounds(438, 4, 66, 24);
        btnCrossPresetAdd.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnCrossPresetAdd.Click += delegate { AddCrossPresetFromCurrent(); };
        cardPreset.Controls.Add(btnCrossPresetAdd);

        crossPresetStrip = new CrosshairPresetStrip();
        crossPresetStrip.Presets = crossPresets;
        crossPresetStrip.ActiveIndex = activeCrossPresetIdx;
        crossPresetStrip.SetBounds(8, 32, 498, 74);
        crossPresetStrip.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        crossPresetStrip.PresetClicked += delegate(int idx) { ApplyCrossPreset(idx, false); };
        crossPresetStrip.PresetContextRequested += delegate(int idx, Point pt) { ShowCrossPresetContextMenu(idx, pt); };
        cardPreset.Controls.Add(crossPresetStrip);

        // 卡片 2：中心位置微调
        var cardOffset = new Panel();
        cardOffset.Tag = "rx-surface-card";
        cardOffset.BackColor = ThemePalette.SurfaceAlt;
        cardOffset.SetBounds(230, 216, 514, 90);
        cardOffset.Paint += drawCardBorder;
        pCross.Controls.Add(cardOffset);
        cardCrossOffset = cardOffset;

        var lblOffHead = new Label();
        lblOffHead.Text = "中心位置微调";
        lblOffHead.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        lblOffHead.SetBounds(10, 6, 108, 20);
        cardOffset.Controls.Add(lblOffHead);

        lblCrossOffBadge = new Label();
        lblCrossOffBadge.Text = "已居中 (0, 0)";
        lblCrossOffBadge.Font = TrackFont("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
        lblCrossOffBadge.ForeColor = Color.Gray;
        lblCrossOffBadge.TextAlign = ContentAlignment.MiddleRight;
        lblCrossOffBadge.SetBounds(340, 7, 164, 18);
        lblCrossOffBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        cardOffset.Controls.Add(lblCrossOffBadge);

        var tipOff = new ToolTip(uiComponents);
        tipOff.InitialDelay = 300;
        string[] stepLbls = { "←", "↑", "•", "↓", "→" };
        int[] stepDx = { -1, 0, 0, 0, 1 };
        int[] stepDy = { 0, -1, 0, 1, 0 };
        string[] stepTips = { "向左微调 1px", "向上微调 1px", "水平/垂直偏移归零", "向下微调 1px", "向右微调 1px" };
        for (int si = 0; si < stepLbls.Length; si++)
        {
            int dx = stepDx[si], dy = stepDy[si];
            bool isCenterBtn = (dx == 0 && dy == 0);
            var sb = new Button();
            sb.Text = stepLbls[si];
            sb.Font = TrackFont("Microsoft YaHei UI", 9f, isCenterBtn ? FontStyle.Bold : FontStyle.Regular);
            sb.SetBounds(10 + si * 29, 32, 26, 26);
            sb.Click += delegate
            {
                if (isCenterBtn) ResetCrossOffset();
                else AdjustCrossOffset(dx, dy);
            };
            tipOff.SetToolTip(sb, stepTips[si]);
            cardOffset.Controls.Add(sb);
        }

        var lblOffX = new Label();
        lblOffX.Text = "X:";
        lblOffX.SetBounds(166, 35, 18, 20);
        cardOffset.Controls.Add(lblOffX);

        nCrossOffX = new NumericUpDown();
        nCrossOffX.Minimum = Overlay.OffsetMin; nCrossOffX.Maximum = Overlay.OffsetMax;
        nCrossOffX.Value = Overlay.ClampOffset(overlay.OffsetX);
        nCrossOffX.SetBounds(186, 33, 52, 26);
        nCrossOffX.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.OffsetX = Overlay.ClampOffset((int)nCrossOffX.Value);
            overlay.CenterAndRedraw();
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
        };
        cardOffset.Controls.Add(nCrossOffX);

        var lblOffY = new Label();
        lblOffY.Text = "Y:";
        lblOffY.SetBounds(248, 35, 18, 20);
        cardOffset.Controls.Add(lblOffY);

        nCrossOffY = new NumericUpDown();
        nCrossOffY.Minimum = Overlay.OffsetMin; nCrossOffY.Maximum = Overlay.OffsetMax;
        nCrossOffY.Value = Overlay.ClampOffset(overlay.OffsetY);
        nCrossOffY.SetBounds(268, 33, 52, 26);
        nCrossOffY.ValueChanged += delegate
        {
            if (suppressSettingsSave) return;
            overlay.OffsetY = Overlay.ClampOffset((int)nCrossOffY.Value);
            overlay.CenterAndRedraw();
            if (crossPreview != null) crossPreview.Invalidate();
            SyncCrossPresetUiState();
            SaveSettings();
        };
        cardOffset.Controls.Add(nCrossOffY);

        var btnCrossOffReset = new Button();
        btnCrossOffReset.Text = "归零";
        btnCrossOffReset.SetBounds(330, 32, 58, 26);
        btnCrossOffReset.Click += delegate { ResetCrossOffset(); };
        cardOffset.Controls.Add(btnCrossOffReset);

        var lblOffHint = new Label();
        lblOffHint.Text = "适配不同游戏或分辨率下的 1~2px 中心偏差，调整后屏幕准星实时移动";
        lblOffHint.Font = TrackFont("Microsoft YaHei UI", 8.2f, FontStyle.Regular);
        lblOffHint.ForeColor = Color.Gray;
        lblOffHint.AutoEllipsis = true;
        lblOffHint.SetBounds(10, 65, 494, 18);
        lblOffHint.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        cardOffset.Controls.Add(lblOffHint);

        btnCrossImg = new Button();
        btnCrossImg.Text = "导入准星图片…";
        btnCrossImg.SetBounds(8, 318, 132, 30);
        btnCrossImg.Click += delegate { ImportCrosshairImage(); };
        pCross.Controls.Add(btnCrossImg);

        btnCrossImgPaste = new Button();
        btnCrossImgPaste.Text = "粘贴图片";
        btnCrossImgPaste.SetBounds(148, 318, 96, 30);
        btnCrossImgPaste.Click += delegate { PasteCrosshairImage(); };
        pCross.Controls.Add(btnCrossImgPaste);

        btnCrossImgClear = new Button();
        btnCrossImgClear.Text = "清除图片";
        btnCrossImgClear.SetBounds(252, 318, 88, 30);
        btnCrossImgClear.Click += delegate { ClearCrosshairImage(); };
        pCross.Controls.Add(btnCrossImgClear);

        lblCrossImg = new Label();
        lblCrossImg.Text = "当前用内置 32-bit 矢量样式（导入 PNG 将完整保留透明羽化与光晕）";
        lblCrossImg.ForeColor = Color.FromArgb(90, 100, 114);
        lblCrossImg.AutoEllipsis = true;
        lblCrossImg.SetBounds(352, 324, 480, 22);
        pCross.Controls.Add(lblCrossImg);

        lblCrossHint = new Label();
        lblCrossHint.ForeColor = Color.FromArgb(80, 90, 102);
        lblCrossHint.SetBounds(8, 358, 736, 48);
        pCross.Controls.Add(lblCrossHint);
        SyncCrossPresetUiState();
        return pCross;
    }

    void LayoutCrossPanel()
    {
        if (pCrossPanel == null || pCrossPanel.IsDisposed) return;
        int W = pCrossPanel.ClientSize.Width;
        if (W < 300) return;
        int cw = Math.Max(416, Math.Min(600, W - 238));
        if (cardCrossPreset != null) cardCrossPreset.SetBounds(230, 96, cw, 112);
        if (cardCrossOffset != null) cardCrossOffset.SetBounds(230, 216, cw, 90);
        if (lblCrossImg != null) lblCrossImg.Width = Math.Max(200, W - 360);
        if (lblCrossHint != null) lblCrossHint.SetBounds(8, 358, Math.Max(360, W - 16), 48);
    }

    void AdjustCrossOffset(int dx, int dy)
    {
        int nx = Overlay.ClampOffset(overlay.OffsetX + dx);
        int ny = Overlay.ClampOffset(overlay.OffsetY + dy);
        ApplyCrossOffsetValues(nx, ny);
    }

    void ResetCrossOffset()
    {
        if (overlay.OffsetX == 0 && overlay.OffsetY == 0)
        {
            toast.ShowText("准星已处于中心 (0, 0)");
            return;
        }
        ApplyCrossOffsetValues(0, 0);
        toast.ShowText("准星偏移已归零 (0, 0)");
    }

    void ApplyCrossOffsetValues(int ox, int oy)
    {
        suppressSettingsSave = true;
        try
        {
            overlay.OffsetX = Overlay.ClampOffset(ox);
            overlay.OffsetY = Overlay.ClampOffset(oy);
            if (nCrossOffX != null) nCrossOffX.Value = overlay.OffsetX;
            if (nCrossOffY != null) nCrossOffY.Value = overlay.OffsetY;
        }
        finally { suppressSettingsSave = false; }
        overlay.CenterAndRedraw();
        if (crossPreview != null) crossPreview.Invalidate();
        SyncCrossPresetUiState();
        SaveSettings();
    }

    void SyncCrossPresetUiState()
    {
        if (overlay == null) return;
        int ox = Overlay.ClampOffset(overlay.OffsetX);
        int oy = Overlay.ClampOffset(overlay.OffsetY);
        if (lblCrossOffBadge != null)
        {
            bool zero = (ox == 0 && oy == 0);
            lblCrossOffBadge.Text = zero
                ? "已居中 (0, 0)"
                : ("偏移 " + (ox >= 0 ? "+" : "") + ox + ", " + (oy >= 0 ? "+" : "") + oy + " px");
            SetDynamicLabelColor(lblCrossOffBadge, zero
                ? Color.FromArgb(110, 122, 138)
                : Color.FromArgb(37, 99, 235));
        }

        if (crossPresets == null || crossPresets.Count == 0)
            crossPresets = CrosshairPreset.CreateDefaultPresets();
        if (activeCrossPresetIdx < 0 || activeCrossPresetIdx >= crossPresets.Count)
            activeCrossPresetIdx = 0;

        bool exactMatch = (activeCrossPresetIdx >= 0 && activeCrossPresetIdx < crossPresets.Count)
            && crossPresets[activeCrossPresetIdx].MatchesOverlay(overlay);
        if (crossPresetStrip != null)
        {
            crossPresetStrip.Presets = crossPresets;
            crossPresetStrip.ActiveIndex = activeCrossPresetIdx;
            crossPresetStrip.IsActiveModified = !exactMatch;
            crossPresetStrip.Invalidate();
        }
        if (btnCrossPresetSave != null)
        {
            btnCrossPresetSave.Text = exactMatch ? "已同步" : "保存覆盖*";
            btnCrossPresetSave.Enabled = (crossPresets.Count > 0);
        }
        if (btnCrossPresetAdd != null)
        {
            btnCrossPresetAdd.Enabled = (crossPresets.Count < 6);
        }
    }

    void ApplyCrossPreset(int idx, bool silent)
    {
        if (crossPresets == null || idx < 0 || idx >= crossPresets.Count) return;
        CrosshairPreset p = crossPresets[idx];
        activeCrossPresetIdx = idx;

        suppressSettingsSave = true;
        try
        {
            p.ApplyScalarToOverlay(overlay);
            if (cmbStyle != null) cmbStyle.SelectedIndex = overlay.StyleIndex;
            if (cmbColor != null) cmbColor.SelectedIndex = overlay.ColorIndex;
            if (nThick != null) nThick.Value = overlay.Thickness;
            if (nLen != null) nLen.Value = overlay.Length;
            if (nGap != null) nGap.Value = overlay.Gap;
            if (nDot != null) nDot.Value = overlay.DotSize;
            if (nCrossOutline != null) nCrossOutline.Value = overlay.OutlineWidth;
            if (nCrossOpacity != null) nCrossOpacity.Value = overlay.OpacityPct;
            if (nCrossOffX != null) nCrossOffX.Value = overlay.OffsetX;
            if (nCrossOffY != null) nCrossOffY.Value = overlay.OffsetY;

            string wantImg = p.CustomImagePath ?? "";
            if (string.IsNullOrEmpty(wantImg))
            {
                if (overlay.CustomImage != null) { try { overlay.CustomImage.Dispose(); } catch { } }
                overlay.CustomImage = null;
                overlay.CustomImagePath = "";
                if (lblCrossImg != null) lblCrossImg.Text = "当前用内置矢量样式（可导入 PNG 做自定义准星）";
            }
            else if (!string.Equals(wantImg, overlay.CustomImagePath, StringComparison.OrdinalIgnoreCase)
                || overlay.CustomImage == null)
            {
                Bitmap loaded = File.Exists(wantImg) ? Overlay.PrepareCrosshairImage(wantImg) : null;
                if (overlay.CustomImage != null) { try { overlay.CustomImage.Dispose(); } catch { } }
                if (loaded != null)
                {
                    overlay.CustomImage = loaded;
                    overlay.CustomImagePath = wantImg;
                    if (lblCrossImg != null)
                        lblCrossImg.Text = "自定义准星：" + Path.GetFileName(wantImg)
                            + "（原图 " + loaded.Width + "×" + loaded.Height + "，可通过“臂长+间隙”调整大小）";
                }
                else
                {
                    overlay.CustomImage = null;
                    overlay.CustomImagePath = "";
                    if (lblCrossImg != null) lblCrossImg.Text = "当前用内置矢量样式（可导入 PNG 做自定义准星）";
                    if (!silent) toast.ShowText("方案内图片不存在，已切回内置矢量样式");
                }
            }
        }
        finally { suppressSettingsSave = false; }

        overlay.CenterAndRedraw();
        if (crossPreview != null) crossPreview.Invalidate();
        SyncCrossPresetUiState();
        if (!silent)
        {
            SaveSettings();
            toast.ShowText("已切换准星方案：" + p.Name);
        }
        RefreshUi(true);
    }

    void SaveCurrentToActiveCrossPreset()
    {
        if (crossPresets == null || crossPresets.Count == 0) return;
        if (activeCrossPresetIdx < 0 || activeCrossPresetIdx >= crossPresets.Count) activeCrossPresetIdx = 0;
        string keepName = crossPresets[activeCrossPresetIdx].Name;
        crossPresets[activeCrossPresetIdx] = CrosshairPreset.FromOverlay(keepName, overlay);
        SyncCrossPresetUiState();
        SaveSettings();
        toast.ShowText("已更新准星方案：" + keepName);
    }

    void AddCrossPresetFromCurrent()
    {
        if (crossPresets == null) crossPresets = CrosshairPreset.CreateDefaultPresets();
        if (crossPresets.Count >= 6)
        {
            toast.ShowText("最多保存 6 套准星方案（可右键旧方案覆盖或删除）");
            return;
        }
        string defName = string.IsNullOrEmpty(overlay.CustomImagePath)
            ? Overlay.Styles[overlay.StyleIndex]
            : Path.GetFileNameWithoutExtension(overlay.CustomImagePath);
        string nm = PromptText("新建准星方案", "输入方案名称（将保存当前准星与微调偏移）：", defName);
        if (nm == null) return;
        nm = nm.Trim();
        if (nm.Length == 0) return;
        crossPresets.Add(CrosshairPreset.FromOverlay(nm, overlay));
        activeCrossPresetIdx = crossPresets.Count - 1;
        SyncCrossPresetUiState();
        SaveSettings();
        toast.ShowText("已新建准星方案：" + nm);
    }

    void ShowCrossPresetContextMenu(int idx, Point screenPt)
    {
        if (crossPresets == null || idx < 0 || idx >= crossPresets.Count) return;
        var cms = new ContextMenuStrip();
        cms.Items.Add("切换到该方案", null, delegate { ApplyCrossPreset(idx, false); });
        cms.Items.Add("用当前配置覆盖保存", null, delegate
        {
            string nm = crossPresets[idx].Name;
            crossPresets[idx] = CrosshairPreset.FromOverlay(nm, overlay);
            activeCrossPresetIdx = idx;
            SyncCrossPresetUiState();
            SaveSettings();
            toast.ShowText("已覆盖准星方案：" + nm);
        });
        cms.Items.Add("重命名…", null, delegate
        {
            string nm = PromptText("重命名准星方案", "输入新方案名称：", crossPresets[idx].Name);
            if (nm == null) return;
            nm = nm.Trim();
            if (nm.Length == 0) return;
            crossPresets[idx].Name = nm;
            SyncCrossPresetUiState();
            SaveSettings();
        });
        cms.Items.Add(new ToolStripSeparator());
        var miDel = new ToolStripMenuItem("删除该方案", null, delegate
        {
            if (crossPresets.Count <= 1)
            {
                toast.ShowText("至少保留 1 套准星方案");
                return;
            }
            string oldName = crossPresets[idx].Name;
            crossPresets.RemoveAt(idx);
            if (activeCrossPresetIdx == idx)
                ApplyCrossPreset(Math.Min(idx, crossPresets.Count - 1), true);
            else if (activeCrossPresetIdx > idx)
                activeCrossPresetIdx--;
            SyncCrossPresetUiState();
            SaveSettings();
            toast.ShowText("已删除准星方案：" + oldName);
        });
        miDel.Enabled = (crossPresets.Count > 1);
        cms.Items.Add(miDel);
        cms.Items.Add("恢复默认 4 套方案", null, delegate
        {
            if (MessageBox.Show("将重置准星方案列表为默认的 4 套样式，确定吗？", "恢复默认方案",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            crossPresets = CrosshairPreset.CreateDefaultPresets();
            ApplyCrossPreset(0, false);
        });
        cms.Closed += delegate
        {
            SafeBeginInvoke(delegate { try { cms.Dispose(); } catch { } });
        };
        cms.Show(screenPt);
    }

    Panel CreateTimerPanel(Control page, int topY)
    {
        // ================= 倒计时（时间链）面板 =================
        var pTimer = new Panel();
        pTimer.SetBounds(8, topY, page.ClientSize.Width - 16, page.ClientSize.Height - topY - 8);
        pTimer.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        page.Controls.Add(pTimer);
        pTimerPanel = pTimer;

        btnTimerStart = new Button();
        btnTimerStart.Text = "▶ 开始 / 重置 (" + KeyName(6) + ")";
        btnTimerStart.Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Bold);
        btnTimerStart.FlatStyle = FlatStyle.Flat;
        btnTimerStart.Cursor = Cursors.Hand;
        btnTimerStart.SetBounds(8, 6, 180, 38);
        btnTimerStart.Click += delegate { StartOrResetCountdown(); };
        pTimer.Controls.Add(btnTimerStart);

        btnTimerPause = new Button();
        btnTimerPause.Text = "⏸ 暂停 (" + KeyName(8) + ")";
        btnTimerPause.Enabled = false;
        btnTimerPause.SetBounds(196, 6, 152, 38);
        btnTimerPause.Click += delegate { PauseOrResumeCountdown(); };
        pTimer.Controls.Add(btnTimerPause);

        btnTimerVis = new Button();
        btnTimerVis.Text = "显示悬浮窗 (" + KeyName(7) + ")";
        btnTimerVis.FlatStyle = FlatStyle.Flat;
        btnTimerVis.Cursor = Cursors.Hand;
        btnTimerVis.SetBounds(356, 6, 162, 38);
        btnTimerVis.Click += delegate { ToggleCountdownOverlay(); };
        pTimer.Controls.Add(btnTimerVis);

        lblTimerBig = new Label();
        lblTimerBig.Text = "18:00";
        lblTimerBig.Font = TrackFont("Consolas", 21f, FontStyle.Bold);
        lblTimerBig.TextAlign = ContentAlignment.MiddleCenter;
        lblTimerBig.ForeColor = Color.FromArgb(24, 64, 128);
        lblTimerBig.SetBounds(524, 2, 130, 46);
        pTimer.Controls.Add(lblTimerBig);

        lblTimerState = new Label();
        lblTimerState.Text = "待命中";
        lblTimerState.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        lblTimerState.ForeColor = Color.FromArgb(90, 100, 114);
        lblTimerState.TextAlign = ContentAlignment.MiddleLeft;
        lblTimerState.AutoEllipsis = true;
        lblTimerState.SetBounds(660, 6, 140, 38);
        pTimer.Controls.Add(lblTimerState);

        timerPresetTip = new ToolTip(uiComponents);
        timerPresetTip.InitialDelay = 300;

        var lblPresetTitle = new Label();
        lblPresetTitle.Text = "预设方案：";
        lblPresetTitle.SetBounds(8, 57, 74, 22);
        pTimer.Controls.Add(lblPresetTitle);

        flpTimerPresets = new FlowLayoutPanel();
        flpTimerPresets.SetBounds(84, 51, 360, 36);
        flpTimerPresets.AutoScroll = true;
        flpTimerPresets.WrapContents = true;
        flpTimerPresets.Padding = new Padding(0, 2, 0, 0);
        pTimer.Controls.Add(flpTimerPresets);

        var lblDurTitle = new Label();
        lblDurTitle.Name = "lblDurTitle";
        lblDurTitle.Text = "总时长：";
        lblDurTitle.SetBounds(468, 57, 58, 22);
        pTimer.Controls.Add(lblDurTitle);

        nTimerMin = new NumericUpDown();
        nTimerMin.Minimum = 0; nTimerMin.Maximum = 180;
        nTimerMin.Value = 18;
        nTimerMin.SetBounds(528, 55, 54, 26);
        nTimerMin.ValueChanged += delegate { OnTimerDurationEdited(); };
        pTimer.Controls.Add(nTimerMin);

        var lblDurMin = new Label();
        lblDurMin.Name = "lblDurMin";
        lblDurMin.Text = "分";
        lblDurMin.SetBounds(584, 57, 20, 22);
        pTimer.Controls.Add(lblDurMin);

        nTimerSec = new NumericUpDown();
        nTimerSec.Minimum = 0; nTimerSec.Maximum = 59;
        nTimerSec.Value = 0;
        nTimerSec.SetBounds(606, 55, 50, 26);
        nTimerSec.ValueChanged += delegate { OnTimerDurationEdited(); };
        pTimer.Controls.Add(nTimerSec);

        var lblDurSec = new Label();
        lblDurSec.Name = "lblDurSec";
        lblDurSec.Text = "秒";
        lblDurSec.SetBounds(658, 57, 20, 22);
        pTimer.Controls.Add(lblDurSec);

        btnTimerAddPreset = new Button();
        btnTimerAddPreset.Text = "＋ 新建方案";
        btnTimerAddPreset.BackColor = Color.FromArgb(236, 244, 255);
        btnTimerAddPreset.ForeColor = Color.FromArgb(24, 64, 128);
        btnTimerAddPreset.FlatStyle = FlatStyle.Flat;
        btnTimerAddPreset.FlatAppearance.BorderColor = Color.FromArgb(170, 200, 238);
        btnTimerAddPreset.SetBounds(686, 53, 102, 30);
        btnTimerAddPreset.Click += delegate { CreateCleanTimerPreset(); };
        pTimer.Controls.Add(btnTimerAddPreset);

        pTimerDiv1 = new Panel();
        pTimerDiv1.SetBounds(8, 91, pTimer.ClientSize.Width - 16, 1);
        pTimerDiv1.BackColor = Color.FromArgb(226, 232, 240);
        pTimer.Controls.Add(pTimerDiv1);

        lblTimerAutoSrv = new Label();
        lblTimerAutoSrv.Text = "目标服:";
        lblTimerAutoSrv.SetBounds(8, 102, 52, 22);
        pTimer.Controls.Add(lblTimerAutoSrv);

        cmbTimerAutoSrv = new ThemedComboBox();
        cmbTimerAutoSrv.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbTimerAutoSrv.SetBounds(62, 99, 240, 26);
        cmbTimerAutoSrv.SelectedIndexChanged += delegate
        {
            if (suppressTimerCtrl) return;
            int idx = cmbTimerAutoSrv.SelectedIndex;
            if (idx >= 0 && idx < timerAutoServerAddrs.Count)
                timerAutoServerAddr = timerAutoServerAddrs[idx];
            if (timerAutoSync)
            {
                if (IsTimerAutoFollowMode() && !string.IsNullOrWhiteSpace(mySteamName))
                    RefreshTimerAutoFollowServerAsync(true);
                SyncTimerFromServerStatus(true);
                RefreshServerStatusAsync(false);
            }
            SaveSettings();
        };
        pTimer.Controls.Add(cmbTimerAutoSrv);

        lblTimerAutoOffset = new Label();
        lblTimerAutoOffset.Text = "校准:";
        lblTimerAutoOffset.SetBounds(312, 102, 38, 22);
        pTimer.Controls.Add(lblTimerAutoOffset);

        nTimerAutoOffset = new NumericUpDown();
        nTimerAutoOffset.Minimum = -120;
        nTimerAutoOffset.Maximum = 120;
        nTimerAutoOffset.Value = timerAutoOffsetSec;
        nTimerAutoOffset.SetBounds(352, 99, 56, 26);
        timerPresetTip.SetToolTip(nTimerAutoOffset, "自动倒计时微调（秒）：状态站通常比游戏慢约 10 秒，默认 -10 秒对齐游戏内显示");
        nTimerAutoOffset.ValueChanged += delegate
        {
            if (suppressTimerCtrl) return;
            timerAutoOffsetSec = (int)nTimerAutoOffset.Value;
            if (timerAutoSync) SyncTimerFromServerStatus(true);
            SaveSettings();
        };
        pTimer.Controls.Add(nTimerAutoOffset);

        lblTimerAutoOffsetUnit = new Label();
        lblTimerAutoOffsetUnit.Text = "秒";
        lblTimerAutoOffsetUnit.SetBounds(410, 102, 22, 22);
        pTimer.Controls.Add(lblTimerAutoOffsetUnit);

        chkTimerEventPreview = new CheckBox();
        chkTimerEventPreview.Text = "显示事件预告";
        chkTimerEventPreview.Checked = timerShowEventPreview;
        chkTimerEventPreview.SetBounds(440, 100, 118, 24);
        timerPresetTip.SetToolTip(chkTimerEventPreview, "开启后显示后续事件预告文字");
        chkTimerEventPreview.CheckedChanged += delegate { OnTimerEventPreviewToggled(); };
        pTimer.Controls.Add(chkTimerEventPreview);

        btnTimerAppearance = new Button();
        btnTimerAppearance.Text = "⚙ 悬浮窗设置…";
        btnTimerAppearance.FlatStyle = FlatStyle.Flat;
        btnTimerAppearance.Cursor = Cursors.Hand;
        btnTimerAppearance.SetBounds(pTimer.ClientSize.Width - 130, 98, 122, 28);
        timerPresetTip.SetToolTip(btnTimerAppearance, "设置悬浮窗字号、默认颜色、屏幕位置、偏移与胶囊背板");
        btnTimerAppearance.Click += delegate { ShowTimerAppearanceDialog(); };
        pTimer.Controls.Add(btnTimerAppearance);

        pTimerDiv2 = new Panel();
        pTimerDiv2.SetBounds(8, 132, pTimer.ClientSize.Width - 16, 1);
        pTimerDiv2.BackColor = Color.FromArgb(226, 232, 240);
        pTimer.Controls.Add(pTimerDiv2);

        timerTimeline = new TimelineCanvas();
        timerTimeline.SetBounds(8, 140, Math.Max(400, pTimer.ClientSize.Width - 16), 64);
        timerTimeline.NodeClicked += delegate(int nodeIdx)
        {
            if (lvTimerChain != null && nodeIdx >= 0 && nodeIdx < lvTimerChain.Items.Count)
            {
                lvTimerChain.SelectedItems.Clear();
                lvTimerChain.Items[nodeIdx].Selected = true;
                lvTimerChain.Items[nodeIdx].Focused = true;
                lvTimerChain.EnsureVisible(nodeIdx);
            }
        };
        timerTimeline.SeekRequested += SeekCountdownTo;
        pTimer.Controls.Add(timerTimeline);

        lblTimerChainTitle = new Label();
        lblTimerChainTitle.Text = "时间链事件（双击编辑，多条命中按顺序叠加 · 右键预设可复制/重命名/删除）：";
        lblTimerChainTitle.ForeColor = Color.FromArgb(70, 90, 110);
        lblTimerChainTitle.AutoEllipsis = true;
        lblTimerChainTitle.SetBounds(8, 216, 420, 22);
        pTimer.Controls.Add(lblTimerChainTitle);

        btnChainAdd = new Button();
        btnChainAdd.Text = "＋ 添加事件…";
        btnChainAdd.BackColor = Color.FromArgb(236, 244, 255);
        btnChainAdd.ForeColor = Color.FromArgb(24, 64, 128);
        btnChainAdd.FlatStyle = FlatStyle.Flat;
        btnChainAdd.FlatAppearance.BorderColor = Color.FromArgb(170, 200, 238);
        btnChainAdd.SetBounds(440, 212, 112, 28);
        btnChainAdd.Click += delegate { AddTimerChainNode(); };
        pTimer.Controls.Add(btnChainAdd);

        btnChainEdit = new Button();
        btnChainEdit.Text = "编辑…";
        btnChainEdit.SetBounds(558, 212, 74, 28);
        btnChainEdit.Click += delegate { EditSelectedTimerChainNode(); };
        pTimer.Controls.Add(btnChainEdit);

        btnChainDel = new Button();
        btnChainDel.Text = "删除";
        btnChainDel.SetBounds(638, 212, 64, 28);
        btnChainDel.Click += delegate { DeleteSelectedTimerChainNode(); };
        pTimer.Controls.Add(btnChainDel);

        btnChainClear = new Button();
        btnChainClear.Text = "清空";
        btnChainClear.SetBounds(708, 212, 64, 28);
        btnChainClear.Click += delegate { ClearTimerChainNodes(); };
        pTimer.Controls.Add(btnChainClear);

        lvTimerChain = new BufferedListView();
        lvTimerChain.View = View.Details;
        lvTimerChain.FullRowSelect = true;
        lvTimerChain.MultiSelect = false;
        lvTimerChain.HideSelection = false;
        lvTimerChain.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        lvTimerChain.Columns.Add("#", 44);
        lvTimerChain.Columns.Add("触发时间", 196);
        lvTimerChain.Columns.Add("事件效果（变色 / 闪烁 / 文字标注）", 380);
        lvTimerChain.Columns.Add("状态", 104);
        lvTimerChain.SetBounds(8, 246, Math.Max(400, pTimer.ClientSize.Width - 16), 160);
        lvTimerChain.SelectedIndexChanged += delegate
        {
            if (timerTimeline != null)
            {
                timerTimeline.SelectedNodeIndex = lvTimerChain.SelectedIndices.Count > 0 ? lvTimerChain.SelectedIndices[0] : -1;
                timerTimeline.Invalidate();
            }
        };
        lvTimerChain.DoubleClick += delegate { EditSelectedTimerChainNode(); };
        lvTimerChain.KeyDown += delegate(object snd, KeyEventArgs ke)
        {
            if (ke.KeyCode == Keys.Delete) { ke.Handled = true; DeleteSelectedTimerChainNode(); }
            else if (ke.KeyCode == Keys.F2) { ke.Handled = true; EditSelectedTimerChainNode(); }
        };
        var cmsChain = new ContextMenuStrip(uiComponents);
        cmsChain.Items.Add("＋ 添加事件…", null, delegate { AddTimerChainNode(); });
        cmsChain.Items.Add("编辑选中事件… (F2)", null, delegate { EditSelectedTimerChainNode(); });
        cmsChain.Items.Add("删除选中事件 (Delete)", null, delegate { DeleteSelectedTimerChainNode(); });
        cmsChain.Items.Add(new ToolStripSeparator());
        cmsChain.Items.Add("清空全部事件", null, delegate { ClearTimerChainNodes(); });
        lvTimerChain.ContextMenuStrip = cmsChain;
        pTimer.Controls.Add(lvTimerChain);

        lblTimerHint = new Label();
        lblTimerHint.ForeColor = Color.FromArgb(95, 105, 118);
        lblTimerHint.AutoEllipsis = true;
        lblTimerHint.SetBounds(8, 382, Math.Max(300, pTimer.ClientSize.Width - 16), 22);
        pTimer.Controls.Add(lblTimerHint);

        pTimer.Resize += delegate { LayoutTimer(); };

        // 默认装入第 1 个方案（标准对局 18分）
        ApplyTimerPresetIndex(0, true);
        LayoutTimer();
        return pTimer;
    }

    void LayoutToolBar()
    {
        if (btnHotkey == null || btnHotkey.Parent == null) return;
        int pageW = btnHotkey.Parent.ClientSize.Width;
        if (pageW < 400) pageW = 400;
        int ty = 6;
        if (btnHotkey != null) btnHotkey.SetBounds(pageW - 8 - 104, ty, 104, 34);
        if (bLog != null) bLog.SetBounds(pageW - 8 - 104 - 8 - 96, ty, 96, 34);
        if (btnHotkeyOff != null) btnHotkeyOff.SetBounds(pageW - 8 - 104 - 8 - 96 - 8 - 176, ty, 176, 34);
        if (lblToolPageTip != null && btnHotkeyOff != null)
            lblToolPageTip.SetBounds(12, ty + 6, Math.Max(120, btnHotkeyOff.Left - 24), 22);
    }

    void LayoutTimer()
    {
        if (pTimerPanel == null) return;
        int W = pTimerPanel.ClientSize.Width;
        int H = pTimerPanel.ClientSize.Height;
        if (W < 600) W = 600;
        if (H < 300) H = 300;

        if (lblTimerState != null) lblTimerState.SetBounds(660, 6, Math.Max(120, W - 668), 38);

        if (btnTimerAddPreset != null) btnTimerAddPreset.SetBounds(W - 112, 53, 104, 30);
        Control cDurSec = pTimerPanel.Controls["lblDurSec"];
        if (cDurSec != null) cDurSec.SetBounds(W - 134, 57, 20, 22);
        if (nTimerSec != null) nTimerSec.SetBounds(W - 188, 55, 50, 26);
        Control cDurMin = pTimerPanel.Controls["lblDurMin"];
        if (cDurMin != null) cDurMin.SetBounds(W - 210, 57, 20, 22);
        if (nTimerMin != null) nTimerMin.SetBounds(W - 268, 55, 54, 26);
        Control cDurTitle = pTimerPanel.Controls["lblDurTitle"];
        if (cDurTitle != null) cDurTitle.SetBounds(W - 328, 57, 58, 22);
        if (flpTimerPresets != null) flpTimerPresets.SetBounds(84, 51, Math.Max(140, W - 336 - 84), 36);

        if (pTimerDiv1 != null) pTimerDiv1.SetBounds(8, 91, W - 16, 1);
        if (btnTimerAppearance != null) btnTimerAppearance.SetBounds(W - 130, 98, 122, 28);
        if (lblTimerAutoSrv != null) lblTimerAutoSrv.SetBounds(8, 102, 52, 22);
        if (cmbTimerAutoSrv != null)
        {
            int cw = Math.Max(150, Math.Min(260, W - 62 - 396));
            cmbTimerAutoSrv.SetBounds(62, 99, cw, 26);
        }
        int offX = (cmbTimerAutoSrv != null) ? (cmbTimerAutoSrv.Right + 10) : 312;
        if (lblTimerAutoOffset != null) lblTimerAutoOffset.SetBounds(offX, 102, 38, 22);
        if (nTimerAutoOffset != null) nTimerAutoOffset.SetBounds(offX + 40, 99, 56, 26);
        if (lblTimerAutoOffsetUnit != null) lblTimerAutoOffsetUnit.SetBounds(offX + 98, 102, 22, 22);
        if (chkTimerEventPreview != null)
        {
            int px = offX + 126;
            chkTimerEventPreview.SetBounds(px, 100, 118, 24);
        }
        if (pTimerDiv2 != null) pTimerDiv2.SetBounds(8, 132, W - 16, 1);

        int chainBarY = 212;
        if (timerTimeline != null)
        {
            timerTimeline.SetBounds(8, 140, W - 16, 64);
        }
        else
        {
            chainBarY = 139;
        }

        if (btnChainClear != null) btnChainClear.SetBounds(W - 72, chainBarY, 64, 28);
        if (btnChainDel != null) btnChainDel.SetBounds(W - 142, chainBarY, 64, 28);
        if (btnChainEdit != null) btnChainEdit.SetBounds(W - 222, chainBarY, 74, 28);
        if (btnChainAdd != null) btnChainAdd.SetBounds(W - 340, chainBarY, 112, 28);
        if (lblTimerChainTitle != null) lblTimerChainTitle.SetBounds(8, chainBarY + 4, Math.Max(180, W - 356), 22);

        int lvTop = chainBarY + 34;
        int hintH = 22;
        int hintY = H - 6 - hintH;
        int lvH = Math.Max(80, hintY - 6 - lvTop);
        if (lvTimerChain != null)
        {
            lvTimerChain.SetBounds(8, lvTop, W - 16, lvH);
            if (lvTimerChain.Columns.Count == 4)
            {
                int cw0 = 44, cw1 = 196, cw3 = 104;
                int cw2 = Math.Max(180, W - 16 - cw0 - cw1 - cw3 - 24);
                lvTimerChain.Columns[0].Width = cw0;
                lvTimerChain.Columns[1].Width = cw1;
                lvTimerChain.Columns[2].Width = cw2;
                lvTimerChain.Columns[3].Width = cw3;
            }
        }
        if (lblTimerHint != null) lblTimerHint.SetBounds(8, hintY, W - 16, hintH);
    }

    // ---------- 倒计时与「时间链」核心控制 ----------
    readonly List<string> timerAutoServerAddrs = new List<string>();

    void RefreshTimerAutoServerCombo()
    {
        if (cmbTimerAutoSrv == null) return;
        bool prevSupp = suppressTimerCtrl;
        suppressTimerCtrl = true;
        try
        {
            timerAutoServerAddrs.Clear();
            cmbTimerAutoSrv.Items.Clear();

            timerAutoServerAddrs.Add(TIMER_AUTO_FOLLOW_SENTINEL);
            cmbTimerAutoSrv.Items.Add("🔍 自动跟随我所在服");

            if (string.IsNullOrEmpty(timerAutoServerAddr))
                timerAutoServerAddr = TIMER_AUTO_FOLLOW_SENTINEL;

            int selIdx = string.Equals(timerAutoServerAddr, TIMER_AUTO_FOLLOW_SENTINEL, StringComparison.OrdinalIgnoreCase) ? 0 : -1;
            for (int i = 0; i < favList.Length; i++)
            {
                string[] parts = favList[i].Split('|');
                string addr = parts[0].Trim();
                if (addr.Length == 0) continue;
                string alias = (parts.Length > 1) ? parts[1].Trim() : "";
                string srvName = (i < favName.Length && !string.IsNullOrEmpty(favName[i])) ? favName[i].Trim() : "";
                string disp = alias.Length > 0 ? (alias + " (" + addr + ")") : (srvName.Length > 0 ? (srvName + " (" + addr + ")") : addr);
                timerAutoServerAddrs.Add(addr);
                cmbTimerAutoSrv.Items.Add(disp);
                if (selIdx < 0 && !string.IsNullOrEmpty(timerAutoServerAddr)
                    && string.Equals(addr, timerAutoServerAddr, StringComparison.OrdinalIgnoreCase))
                {
                    selIdx = timerAutoServerAddrs.Count - 1;
                }
            }
            if (selIdx < 0)
            {
                selIdx = 0;
                timerAutoServerAddr = TIMER_AUTO_FOLLOW_SENTINEL;
            }
            if (selIdx >= 0 && selIdx < cmbTimerAutoSrv.Items.Count)
                cmbTimerAutoSrv.SelectedIndex = selIdx;
            cmbTimerAutoSrv.Enabled = (cmbTimerAutoSrv.Items.Count > 0);
        }
        finally
        {
            suppressTimerCtrl = prevSupp;
        }
    }

    bool IsTimerAutoFollowMode()
    {
        return string.IsNullOrEmpty(timerAutoServerAddr)
            || string.Equals(timerAutoServerAddr, TIMER_AUTO_FOLLOW_SENTINEL, StringComparison.OrdinalIgnoreCase);
    }

    string GetTimerAutoTargetAddr()
    {
        if (IsTimerAutoFollowMode())
        {
            if (!string.IsNullOrEmpty(timerResolvedAutoAddr)) return timerResolvedAutoAddr;
            if (!string.IsNullOrEmpty(currentTargetAddr)) return currentTargetAddr;
            return "";
        }
        if (!string.IsNullOrEmpty(timerAutoServerAddr)) return timerAutoServerAddr;
        return timerAutoServerAddrs.Count > 1 ? timerAutoServerAddrs[1] : "";
    }

    string GetTimerServerShortLabel(string addr)
    {
        if (string.IsNullOrEmpty(addr)) return "";
        for (int i = 0; i < favList.Length; i++)
        {
            string[] parts = favList[i].Split('|');
            if (parts.Length == 0) continue;
            if (!string.Equals(parts[0].Trim(), addr, StringComparison.OrdinalIgnoreCase)) continue;
            string alias = (parts.Length > 1) ? parts[1].Trim() : "";
            if (alias.Length > 0) return alias;
            if (i < favName.Length && !string.IsNullOrEmpty(favName[i])) return Shorten(favName[i].Trim());
            return addr;
        }
        return addr;
    }

    internal static string FindServerContainingPlayerName(string myName, string[] favSnapshot, Func<string, int, List<string>> queryPlayers)
    {
        string needle = (myName ?? "").Trim();
        if (needle.Length == 0 || favSnapshot == null || favSnapshot.Length == 0 || queryPlayers == null) return "";

        var addrs = new List<string>();
        for (int i = 0; i < favSnapshot.Length; i++)
        {
            string raw = favSnapshot[i] ?? "";
            int bar = raw.IndexOf('|');
            string addr = (bar >= 0 ? raw.Substring(0, bar) : raw).Trim();
            if (addr.Length > 0) addrs.Add(addr);
        }
        if (addrs.Count == 0) return "";

        var exactHits = new string[addrs.Count];
        var partialHits = new string[addrs.Count];
        int remaining = addrs.Count;
        using (var done = new ManualResetEvent(false))
        {
            for (int idx = 0; idx < addrs.Count; idx++)
            {
                int slot = idx;
                string addr = addrs[slot];
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        string host;
                        int port;
                        if (ParseHostPort(addr, out host, out port))
                        {
                            List<string> names = queryPlayers(host, port);
                            if (names != null)
                            {
                                for (int k = 0; k < names.Count; k++)
                                {
                                    string pn = (names[k] ?? "").Trim();
                                    if (pn.Length == 0) continue;
                                    if (string.Equals(pn, needle, StringComparison.OrdinalIgnoreCase))
                                    {
                                        exactHits[slot] = addr;
                                        break;
                                    }
                                    if (partialHits[slot] == null && pn.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                                        partialHits[slot] = addr;
                                }
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        if (Interlocked.Decrement(ref remaining) == 0)
                            done.Set();
                    }
                });
            }
            done.WaitOne(4000);
        }

        for (int i = 0; i < exactHits.Length; i++)
            if (!string.IsNullOrEmpty(exactHits[i])) return exactHits[i];
        for (int i = 0; i < partialHits.Length; i++)
            if (!string.IsNullOrEmpty(partialHits[i])) return partialHits[i];
        return "";
    }

    void RefreshTimerAutoFollowServerAsync(bool force)
    {
        if (!timerAutoSync || !IsTimerAutoFollowMode()) return;
        string needle = (mySteamName ?? "").Trim();
        if (needle.Length == 0)
        {
            timerAutoScanNote = "请在设置填写游戏昵称";
            if (timerAutoSync) UpdateTimerUi();
            return;
        }
        DateTime now = DateTime.Now;
        if (!force && lastTimerAutoScanAt != DateTime.MinValue && (now - lastTimerAutoScanAt).TotalSeconds < 30.0) return;
        if (force && lastTimerAutoScanAt != DateTime.MinValue && (now - lastTimerAutoScanAt).TotalSeconds < 4.0) return;
        if (Interlocked.CompareExchange(ref timerAutoScanBusy, 1, 0) != 0) return;

        lastTimerAutoScanAt = now;
        string[] favSnap = (string[])favList.Clone();
        ThreadPool.QueueUserWorkItem(delegate
        {
            string foundAddr = "";
            try
            {
                foundAddr = FindServerContainingPlayerName(needle, favSnap, delegate(string host, int port)
                {
                    List<string> names;
                    return A2SQueryPlayerNames(host, port, 1500, out names) ? names : null;
                });
            }
            catch { }

            if (isClosing || IsDisposed)
            {
                Interlocked.Exchange(ref timerAutoScanBusy, 0);
                return;
            }

            SafeBeginInvoke(delegate
            {
                Interlocked.Exchange(ref timerAutoScanBusy, 0);
                if (!string.IsNullOrEmpty(foundAddr))
                {
                    bool changed = !string.Equals(timerResolvedAutoAddr, foundAddr, StringComparison.OrdinalIgnoreCase);
                    timerResolvedAutoAddr = foundAddr;
                    timerAutoScanNote = "";
                    if (changed) Native.Log("timer auto-follow matched: " + needle + " -> " + foundAddr);
                    if (timerAutoSync) SyncTimerFromServerStatus(changed);
                }
                else
                {
                    timerAutoScanNote = "未在收藏服检测到「" + Shorten(needle) + "」";
                    if (timerAutoSync) UpdateTimerUi();
                }
            });
        });
    }

    ServerRoundState GetTimerAutoRoundState()
    {
        string addr = GetTimerAutoTargetAddr();
        if (string.IsNullOrEmpty(addr)) return null;
        ServerRoundState st;
        if (srvRoundMap != null && srvRoundMap.TryGetValue(addr, out st)) return st;
        return null;
    }

    static string FormatEventCountdownTip(int diffSec, string label)
    {
        if (diffSec <= 0) return "即将触发" + label;
        if (diffSec <= 90) return "约" + diffSec + "s后触发" + label;
        int m = diffSec / 60;
        int s = diffSec % 60;
        return s == 0 ? ("约" + m + "分钟后触发" + label) : ("约" + m + "分" + s + "秒后触发" + label);
    }

    internal static string GetTimerEventPreviewText(int remainSec, ServerRoundState roundState)
    {
        if (remainSec <= 0) return "";
        if (roundState != null && !string.IsNullOrEmpty(roundState.RoundPhase))
        {
            string ph = roundState.RoundPhase;
            if (ph.IndexOf("核弹", StringComparison.Ordinal) >= 0
                || ph.IndexOf("准备", StringComparison.Ordinal) >= 0
                || ph.IndexOf("结束", StringComparison.Ordinal) >= 0
                || ph.IndexOf("空闲", StringComparison.Ordinal) >= 0
                || ph.IndexOf("等待", StringComparison.Ordinal) >= 0)
            {
                return "";
            }
        }

        bool is5k = (roundState != null && roundState.Is5KMode);
        int[] secs = is5k ? new int[] { 720, 480, 360 } : new int[] { 675, 480, 260 };
        string[] labels = new string[] { "事件2", "事件3", "事件4" };

        for (int i = 0; i < secs.Length; i++)
        {
            int diff = remainSec - secs[i];
            if (diff >= 36 && diff <= 45)
                return FormatEventCountdownTip(diff, labels[i]);
        }
        return "";
    }

    void LoadTimerNodesForAutoMode()
    {
        timerNodes.Clear();
        if (timerAutoNodes != null)
        {
            for (int i = 0; i < timerAutoNodes.Count; i++)
                timerNodes.Add(timerAutoNodes[i].Clone());
        }
        timerNodes.Sort(TimerChainNode.CompareNodes);
    }

    void SyncTimerFromServerStatus(bool forceUi)
    {
        if (!timerAutoSync) return;
        ServerRoundState st = GetTimerAutoRoundState();
        int autoBaseTotal = (st != null && st.Is5KMode) ? 1080 : 1020;
        if (timerTotalSec != autoBaseTotal)
        {
            timerTotalSec = autoBaseTotal;
            suppressTimerCtrl = true;
            if (nTimerMin != null) nTimerMin.Value = Math.Max(nTimerMin.Minimum, Math.Min(nTimerMin.Maximum, timerTotalSec / 60));
            if (nTimerSec != null) nTimerSec.Value = Math.Max(nTimerSec.Minimum, Math.Min(nTimerSec.Maximum, timerTotalSec % 60));
            suppressTimerCtrl = false;
            forceUi = true;
        }
        long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        int liveSec = (st != null) ? st.GetLiveRemainSec(nowTicks) : -1;
        if (liveSec >= 0)
        {
            timerRemainSec = Math.Max(0, liveSec + timerAutoOffsetSec);
            EvaluateCurrentTimeline();
            if (timerActiveFlash == 0)
            {
                timerFlashDim = false;
                timerPulseAlpha = 1.0f;
            }
        }
        else
        {
            timerActiveColorIdx = timerColorIdx;
            timerActiveFlash = 0;
            timerActiveLabel = (st != null && !string.IsNullOrEmpty(st.RoundPhase)) ? st.RoundPhase : "";
            timerFlashDim = false;
            timerPulseAlpha = 1.0f;
        }
        SyncTimerOverlay(forceUi);
        UpdateTimerUi();
    }

    void SelectAutoTimerPreset(bool initQuiet)
    {
        timerAutoSync = true;
        timerRunning = false;
        timerPaused = false;
        lastTimerAutoUiSec = -1;
        timerAutoPulseEpoch = DateTime.Now;
        LoadTimerNodesForAutoMode();
        RefillTimerChainList();
        if (string.IsNullOrEmpty(timerAutoServerAddr))
            timerAutoServerAddr = TIMER_AUTO_FOLLOW_SENTINEL;
        if (IsTimerAutoFollowMode())
            RefreshTimerAutoFollowServerAsync(true);
        SyncTimerFromServerStatus(true);
        RefreshServerStatusAsync(false);
        UpdateTimerButtonsStyle();
        if (!initQuiet) SaveSettings();
    }

    void OnTimerEventPreviewToggled()
    {
        if (suppressTimerCtrl || chkTimerEventPreview == null) return;
        timerShowEventPreview = chkTimerEventPreview.Checked;
        SyncTimerOverlay(true);
        UpdateTimerUi();
        SaveSettings();
    }

    void EvaluateCurrentTimeline()
    {
        TimerChainPreset.EvaluateTimeline(timerNodes, timerRemainSec, timerColorIdx,
            out timerActiveColorIdx, out timerActiveFlash, out timerActiveLabel);
    }

    void SeekCountdownTo(int targetSec)
    {
        if (timerAutoSync)
        {
            toast.ShowText("自动倒计时模式下时间由状态站实时同步");
            return;
        }
        int tot = Math.Max(1, timerTotalSec);
        int clamped = Math.Max(0, Math.Min(tot, targetSec));
        if (clamped == timerRemainSec) return;
        timerRemainSec = clamped;
        if (timerRunning)
        {
            if (!timerPaused)
            {
                DateTime now = DateTime.Now;
                timerEndAt = now.AddSeconds(clamped);
                timerStartedAt = now.AddSeconds(-(tot - clamped));
            }
            else
            {
                timerPausedRemainMs = clamped * 1000.0;
                timerPausedElapsedMs = Math.Max(0L, (long)(tot - clamped) * 1000L);
            }
        }
        if (clamped == 0) timerFlashDim = false;
        EvaluateCurrentTimeline();
        SyncTimerOverlay(false);
        UpdateTimerUi();
    }

    void StartOrResetCountdown()
    {
        if (timerAutoSync)
        {
            if (IsTimerAutoFollowMode())
                RefreshTimerAutoFollowServerAsync(true);
            RefreshServerStatusAsync(true);
            SyncTimerFromServerStatus(true);
            if (timerOverlay != null && !timerOverlay.Visible)
            {
                timerOverlay.Visible = true;
                timerOverlay.ApplyBoundsAndTopmost();
            }
            if (timerOverlay != null && timerOverlay.Visible)
                Native.MakeTopmost(timerOverlay.Handle);
            UpdateTimerButtonsStyle();
            toast.ShowText("已触发状态站倒计时同步");
            return;
        }
        if (timerTotalSec <= 0)
        {
            toast.ShowText("请先设置大于 0 秒的倒计时时长");
            return;
        }
        timerRemainSec = timerTotalSec;
        timerRunning = true;
        timerPaused = false;
        timerFlashDim = false;
        timerPausedRemainMs = timerTotalSec * 1000.0;
        timerPausedElapsedMs = 0;
        timerStartedAt = DateTime.Now;
        timerEndAt = timerStartedAt.AddSeconds(timerTotalSec);
        EvaluateCurrentTimeline();
        if (timerOverlay != null)
        {
            SyncTimerOverlay(true);
            if (!timerOverlay.Visible)
            {
                timerOverlay.Visible = true;
                timerOverlay.ApplyBoundsAndTopmost();
            }
            Native.MakeTopmost(timerOverlay.Handle);
        }
        UpdateTimerButtonsStyle();
        UpdateTimerUi();
        Native.Log("timer start: " + timerTotalSec + "s, nodes=" + timerNodes.Count);
    }

    void PauseOrResumeCountdown()
    {
        if (!timerRunning) return;
        if (!timerPaused)
        {
            double remMs = Math.Max(0.0, (timerEndAt - DateTime.Now).TotalMilliseconds);
            timerPausedRemainMs = remMs;
            timerPausedElapsedMs = Math.Max(0L, (long)(DateTime.Now - timerStartedAt).TotalMilliseconds);
            timerRemainSec = Math.Max(0, (int)Math.Ceiling(remMs / 1000.0));
            timerPaused = true;
            timerFlashDim = false;
        }
        else
        {
            double useMs = timerPausedRemainMs > 0 ? timerPausedRemainMs : (timerRemainSec * 1000.0);
            DateTime now = DateTime.Now;
            timerStartedAt = now.AddMilliseconds(-timerPausedElapsedMs);
            timerEndAt = now.AddMilliseconds(useMs);
            timerPaused = false;
        }
        EvaluateCurrentTimeline();
        SyncTimerOverlay(false);
        UpdateTimerButtonsStyle();
        UpdateTimerUi();
    }

    void ToggleCountdownOverlay()
    {
        if (timerOverlay == null) return;
        try
        {
            if (timerOverlay.Visible)
            {
                timerOverlay.Visible = false;
                Native.Log("timer overlay hide");
            }
            else
            {
                if (timerAutoSync)
                {
                    if (IsTimerAutoFollowMode())
                        RefreshTimerAutoFollowServerAsync(true);
                    RefreshServerStatusAsync(true);
                    SyncTimerFromServerStatus(true);
                }
                else
                {
                    EvaluateCurrentTimeline();
                    SyncTimerOverlay(true);
                }
                timerOverlay.Visible = true;
                timerOverlay.ApplyBoundsAndTopmost();
                Native.MakeTopmost(timerOverlay.Handle);
                Native.Log("timer overlay show");
            }
        }
        catch (Exception ex) { Native.Log("timer overlay EX: " + ex.Message); }
        UpdateTimerButtonsStyle();
        UpdateTimerUi();
    }

    void SyncTimerOverlay(bool layoutChanged)
    {
        if (timerOverlay == null) return;
        int digits = (timerRemainSec >= 6000) ? 6 : 5;
        if (digits != lastTimerDigits)
        {
            lastTimerDigits = digits;
            layoutChanged = true;
        }
        string lbl = timerActiveLabel ?? "";
        if (lbl != lastTimerOverlayLabel)
        {
            lastTimerOverlayLabel = lbl;
            layoutChanged = true;
        }
        string prevTxt = timerShowEventPreview ? GetTimerEventPreviewText(timerRemainSec, GetTimerAutoRoundState()) : "";
        if (prevTxt != lastTimerPreviewText)
        {
            lastTimerPreviewText = prevTxt;
            layoutChanged = true;
        }
        int effectiveTotal = Math.Max(1, timerTotalSec);
        if (timerAutoSync && timerRemainSec > effectiveTotal) effectiveTotal = timerRemainSec;
        timerOverlay.TotalSeconds = effectiveTotal;
        timerOverlay.RemainingSeconds = timerRemainSec;
        timerOverlay.ActiveColorIndex = timerActiveColorIdx;
        timerOverlay.FlashDim = timerFlashDim;
        timerOverlay.PulseAlpha = timerPulseAlpha;
        timerOverlay.UseCardStyle = timerUseCard;
        timerOverlay.ActiveLabel = lbl;
        timerOverlay.ShowEventPreview = timerShowEventPreview;
        timerOverlay.EventPreviewText = prevTxt;
        timerOverlay.FontSize = timerFontSize;
        timerOverlay.AnchorIndex = timerAnchorIdx;
        timerOverlay.OffsetX = timerOffX;
        timerOverlay.OffsetY = timerOffY;
        if (layoutChanged) timerOverlay.ApplyBoundsAndTopmost();
        timerOverlay.Invalidate();
    }

    void SyncCurrentNodesToActivePreset()
    {
        if (timerAutoSync)
        {
            timerAutoNodes.Clear();
            for (int i = 0; i < timerNodes.Count; i++)
                timerAutoNodes.Add(timerNodes[i].Clone());
            return;
        }
        if (activePresetIdx >= 0 && activePresetIdx < timerPresets.Count)
        {
            timerPresets[activePresetIdx].TotalSec = Math.Max(1, timerTotalSec);
            timerPresets[activePresetIdx].Nodes.Clear();
            for (int i = 0; i < timerNodes.Count; i++)
                timerPresets[activePresetIdx].Nodes.Add(timerNodes[i].Clone());
        }
    }

    void OnTimerDurationEdited()
    {
        if (suppressTimerCtrl || nTimerMin == null || nTimerSec == null) return;
        timerTotalSec = (int)nTimerMin.Value * 60 + (int)nTimerSec.Value;
        SyncCurrentNodesToActivePreset();
        if (!timerRunning)
        {
            timerRemainSec = timerTotalSec;
            timerPausedRemainMs = timerTotalSec * 1000.0;
            timerPausedElapsedMs = 0;
            timerFlashDim = false;
            EvaluateCurrentTimeline();
            SyncTimerOverlay(true);
        }
        UpdateTimerButtonsStyle();
        UpdateTimerUi();
        SaveSettings();
    }

    void ShowTimerAppearanceDialog()
    {
        using (var dlg = new Form())
        {
            dlg.Text = "倒计时悬浮窗外观设置";
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.MaximizeBox = false;
            dlg.MinimizeBox = false;
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.ClientSize = new Size(376, 250);
            dlg.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);

            var lbFont = new Label { Text = "字号：", AutoSize = false };
            lbFont.SetBounds(18, 20, 68, 22);
            dlg.Controls.Add(lbFont);

            var nFont = new NumericUpDown { Minimum = 12, Maximum = 72, Value = Math.Max(12, Math.Min(72, timerFontSize)) };
            nFont.SetBounds(90, 17, 74, 26);
            dlg.Controls.Add(nFont);

            var lbCol = new Label { Text = "默认色：", AutoSize = false };
            lbCol.SetBounds(182, 20, 62, 22);
            dlg.Controls.Add(lbCol);

            var cmbCol = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cmbCol.Items.AddRange(CountdownOverlay.TimerColorNames);
            cmbCol.SelectedIndex = Math.Max(0, Math.Min(CountdownOverlay.TimerColorNames.Length - 1, timerColorIdx));
            cmbCol.SetBounds(246, 17, 110, 26);
            dlg.Controls.Add(cmbCol);

            var lbAnc = new Label { Text = "屏幕位置：", AutoSize = false };
            lbAnc.SetBounds(18, 60, 72, 22);
            dlg.Controls.Add(lbAnc);

            var cmbAnc = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cmbAnc.Items.AddRange(CountdownOverlay.AnchorNames);
            cmbAnc.SelectedIndex = Math.Max(0, Math.Min(CountdownOverlay.AnchorNames.Length - 1, timerAnchorIdx));
            cmbAnc.SetBounds(90, 57, 266, 26);
            dlg.Controls.Add(cmbAnc);

            var lbX = new Label { Text = "X 偏移：", AutoSize = false };
            lbX.SetBounds(18, 100, 68, 22);
            dlg.Controls.Add(lbX);

            var nX = new NumericUpDown { Minimum = -1000, Maximum = 1000, Value = Math.Max(-1000, Math.Min(1000, timerOffX)) };
            nX.SetBounds(90, 97, 84, 26);
            dlg.Controls.Add(nX);

            var lbY = new Label { Text = "Y 偏移：", AutoSize = false };
            lbY.SetBounds(190, 100, 60, 22);
            dlg.Controls.Add(lbY);

            var nY = new NumericUpDown { Minimum = -1000, Maximum = 1000, Value = Math.Max(-1000, Math.Min(1000, timerOffY)) };
            nY.SetBounds(254, 97, 102, 26);
            dlg.Controls.Add(nY);

            var chkCard = new CheckBox { Text = "开启胶囊背板（半透明深色底 + 底部进度条）", Checked = timerUseCard };
            chkCard.SetBounds(18, 140, 340, 24);
            dlg.Controls.Add(chkCard);

            var btnReset = new Button { Text = "重置位置", FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnReset.SetBounds(18, 194, 96, 32);
            dlg.Controls.Add(btnReset);

            var btnOk = new Button { Text = "完成", DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            btnOk.SetBounds(268, 194, 88, 32);
            dlg.Controls.Add(btnOk);
            dlg.AcceptButton = btnOk;

            bool init = true;
            Action<bool> applyLive = delegate(bool layoutChanged)
            {
                if (init) return;
                timerFontSize = (int)nFont.Value;
                if (cmbCol.SelectedIndex >= 0) timerColorIdx = cmbCol.SelectedIndex;
                if (cmbAnc.SelectedIndex >= 0) timerAnchorIdx = cmbAnc.SelectedIndex;
                timerOffX = (int)nX.Value;
                timerOffY = (int)nY.Value;
                timerUseCard = chkCard.Checked;
                EvaluateCurrentTimeline();
                SyncTimerOverlay(layoutChanged);
                UpdateTimerUi();
                SaveSettings();
            };

            nFont.ValueChanged += delegate { applyLive(true); };
            cmbCol.SelectedIndexChanged += delegate { applyLive(false); };
            cmbAnc.SelectedIndexChanged += delegate { applyLive(true); };
            nX.ValueChanged += delegate { applyLive(true); };
            nY.ValueChanged += delegate { applyLive(true); };
            chkCard.CheckedChanged += delegate { applyLive(true); };
            btnReset.Click += delegate
            {
                init = true;
                cmbAnc.SelectedIndex = 1;
                nX.Value = 0;
                nY.Value = 24;
                init = false;
                applyLive(true);
            };

            init = false;
            ApplyThemeToNode(dlg);
            try { Native.SetDarkTitleBar(dlg.Handle, IsDark); } catch { }
            dlg.ShowDialog(this);
        }
    }

    void ApplyTimerPresetIndex(int idx, bool initQuiet)
    {
        if (!initQuiet) timerAutoSync = false;
        if (timerPresets.Count == 0)
        {
            activePresetIdx = -1;
            RebuildTimerPresetButtons();
            RefillTimerChainList();
            return;
        }
        if (idx < 0 || idx >= timerPresets.Count) idx = 0;
        activePresetIdx = idx;
        TimerChainPreset p = timerPresets[idx];
        timerTotalSec = Math.Max(1, p.TotalSec);

        suppressTimerCtrl = true;
        if (nTimerMin != null) nTimerMin.Value = Math.Max(nTimerMin.Minimum, Math.Min(nTimerMin.Maximum, timerTotalSec / 60));
        if (nTimerSec != null) nTimerSec.Value = Math.Max(nTimerSec.Minimum, Math.Min(nTimerSec.Maximum, timerTotalSec % 60));
        suppressTimerCtrl = false;

        timerNodes.Clear();
        for (int i = 0; i < p.Nodes.Count; i++) timerNodes.Add(p.Nodes[i].Clone());
        timerNodes.Sort(TimerChainNode.CompareNodes);

        if (timerRunning && !initQuiet)
        {
            timerRemainSec = timerTotalSec;
            timerPaused = false;
            timerFlashDim = false;
            timerPausedRemainMs = timerTotalSec * 1000.0;
            timerPausedElapsedMs = 0;
            timerStartedAt = DateTime.Now;
            timerEndAt = timerStartedAt.AddSeconds(timerTotalSec);
        }
        else
        {
            timerRemainSec = timerTotalSec;
            timerPaused = false;
            timerFlashDim = false;
            timerPausedRemainMs = timerTotalSec * 1000.0;
            timerPausedElapsedMs = 0;
        }

        EvaluateCurrentTimeline();
        RebuildTimerPresetButtons();
        RefillTimerChainList();
        SyncTimerOverlay(true);
        UpdateTimerButtonsStyle();
        UpdateTimerUi();
        if (!initQuiet) SaveSettings();
    }

    void CreateCleanTimerPreset()
    {
        string nm = PromptText("新建方案", "输入新时间链方案名称：", "新方案");
        if (nm == null) return;
        nm = nm.Trim();
        if (nm.Length == 0) nm = "新方案";

        var p = new TimerChainPreset();
        p.Name = nm;
        p.TotalSec = 1080;
        timerPresets.Add(p);
        ApplyTimerPresetIndex(timerPresets.Count - 1, false);
        toast.ShowText("已新建空方案：" + nm);
    }

    void DuplicateTimerPreset(int idx)
    {
        if (idx < 0 || idx >= timerPresets.Count) return;
        TimerChainPreset copy = timerPresets[idx].Clone();
        copy.Name = timerPresets[idx].Name + "（复制）";
        timerPresets.Add(copy);
        ApplyTimerPresetIndex(timerPresets.Count - 1, false);
        toast.ShowText("已复制方案：" + copy.Name);
    }

    void RenameTimerPreset(int idx)
    {
        if (idx < 0 || idx >= timerPresets.Count) return;
        string nm = PromptText("重命名方案", "输入新的方案名称：", timerPresets[idx].Name);
        if (nm == null) return;
        nm = nm.Trim();
        if (nm.Length == 0) return;
        timerPresets[idx].Name = nm;
        RebuildTimerPresetButtons();
        UpdateTimerUi();
        SaveSettings();
    }

    void DeleteTimerPreset(int idx)
    {
        if (idx < 0 || idx >= timerPresets.Count) return;
        string nm = timerPresets[idx].Name;
        timerPresets.RemoveAt(idx);
        if (timerPresets.Count == 0)
        {
            activePresetIdx = -1;
            RebuildTimerPresetButtons();
            UpdateTimerUi();
        }
        else if (activePresetIdx == idx)
        {
            ApplyTimerPresetIndex(Math.Min(idx, timerPresets.Count - 1), true);
        }
        else
        {
            if (activePresetIdx > idx) activePresetIdx--;
            RebuildTimerPresetButtons();
            UpdateTimerUi();
        }
        SaveSettings();
        toast.ShowText("已删除方案：" + nm);
    }

    void RebuildTimerPresetButtons()
    {
        if (flpTimerPresets == null) return;
        ClearAndDisposeControls(flpTimerPresets);

        var bAuto = new Button();
        bAuto.Text = "自动倒计时";
        bAuto.Tag = -1;
        bAuto.AutoSize = true;
        bAuto.MinimumSize = new Size(76, 30);
        bAuto.MaximumSize = new Size(200, 30);
        bAuto.Margin = new Padding(0, 0, 6, 4);
        bAuto.Padding = new Padding(8, 0, 8, 0);
        bAuto.FlatStyle = FlatStyle.Flat;
        bAuto.Cursor = Cursors.Hand;
        bAuto.Click += delegate { SelectAutoTimerPreset(false); };
        if (timerPresetTip != null) timerPresetTip.SetToolTip(bAuto, "置顶固定方案 · 自动同步状态站实时回合倒计时（不可删除）");
        flpTimerPresets.Controls.Add(bAuto);

        for (int i = 0; i < timerPresets.Count; i++)
        {
            int idx = i;
            TimerChainPreset p = timerPresets[i];
            var b = new Button();
            b.Text = p.Name;
            b.Tag = idx;
            b.AutoSize = true;
            b.MinimumSize = new Size(68, 30);
            b.MaximumSize = new Size(200, 30);
            b.Margin = new Padding(0, 0, 6, 4);
            b.Padding = new Padding(8, 0, 8, 0);
            b.FlatStyle = FlatStyle.Flat;
            b.Cursor = Cursors.Hand;
            b.Click += delegate { ApplyTimerPresetIndex(idx, false); };
            if (timerPresetTip != null) timerPresetTip.SetToolTip(b, "左键切换方案 · 右键可复制、重命名或删除");
            var cms = new ContextMenuStrip(uiComponents);
            cms.Items.Add("复制预设", null, delegate { DuplicateTimerPreset(idx); });
            cms.Items.Add("重命名方案…", null, delegate { RenameTimerPreset(idx); });
            cms.Items.Add("删除此方案", null, delegate { DeleteTimerPreset(idx); });
            b.ContextMenuStrip = cms;
            flpTimerPresets.Controls.Add(b);
        }
        UpdateTimerButtonsStyle();
    }

    void AddTimerChainNode()
    {
        TimerChainNode created = PromptTimerChainNode(null);
        if (created == null) return;
        lastAddedTriggerMode = created.TriggerMode;
        timerNodes.Add(created);
        timerNodes.Sort(TimerChainNode.CompareNodes);
        SyncCurrentNodesToActivePreset();
        EvaluateCurrentTimeline();
        RefillTimerChainList();
        SyncTimerOverlay(true);
        UpdateTimerUi();
        SaveSettings();
    }

    void EditSelectedTimerChainNode()
    {
        if (lvTimerChain == null || lvTimerChain.SelectedIndices.Count == 0)
        {
            toast.ShowText("请先在下方列表选中一条事件");
            return;
        }
        int idx = lvTimerChain.SelectedIndices[0];
        if (idx < 0 || idx >= timerNodes.Count) return;
        TimerChainNode edited = PromptTimerChainNode(timerNodes[idx]);
        if (edited == null) return;
        timerNodes[idx] = edited;
        timerNodes.Sort(TimerChainNode.CompareNodes);
        SyncCurrentNodesToActivePreset();
        EvaluateCurrentTimeline();
        RefillTimerChainList();
        SyncTimerOverlay(true);
        UpdateTimerUi();
        SaveSettings();
    }

    void DeleteSelectedTimerChainNode()
    {
        if (lvTimerChain == null || lvTimerChain.SelectedIndices.Count == 0)
        {
            toast.ShowText("请先选中要删除的事件");
            return;
        }
        int idx = lvTimerChain.SelectedIndices[0];
        if (idx < 0 || idx >= timerNodes.Count) return;
        timerNodes.RemoveAt(idx);
        SyncCurrentNodesToActivePreset();
        EvaluateCurrentTimeline();
        RefillTimerChainList();
        SyncTimerOverlay(true);
        UpdateTimerUi();
        SaveSettings();
    }

    void ClearTimerChainNodes()
    {
        if (timerNodes.Count == 0) return;
        if (MessageBox.Show(this, "确定清空当前时间链中的所有事件？",
                "RX 工具箱", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;
        timerNodes.Clear();
        SyncCurrentNodesToActivePreset();
        EvaluateCurrentTimeline();
        RefillTimerChainList();
        SyncTimerOverlay(true);
        UpdateTimerUi();
        SaveSettings();
    }

    void RefillTimerChainList()
    {
        if (lvTimerChain == null) return;
        int selIdx = (lvTimerChain.SelectedIndices.Count > 0) ? lvTimerChain.SelectedIndices[0] : -1;
        lvTimerChain.BeginUpdate();
        lvTimerChain.Items.Clear();
        for (int i = 0; i < timerNodes.Count; i++)
        {
            TimerChainNode n = timerNodes[i];
            var it = new ListViewItem((i + 1).ToString());
            it.UseItemStyleForSubItems = false;
            it.SubItems.Add(n.FormatTimeRange());
            it.SubItems.Add(n.FormatEffects());
            it.SubItems.Add("待触发");
            lvTimerChain.Items.Add(it);
        }
        if (selIdx >= 0 && selIdx < lvTimerChain.Items.Count)
            lvTimerChain.Items[selIdx].Selected = true;
        lvTimerChain.EndUpdate();
        UpdateTimerChainRowsState();
        if (timerTimeline != null)
        {
            int effTot = Math.Max(1, timerTotalSec);
            if (timerAutoSync && timerRemainSec > effTot) effTot = timerRemainSec;
            timerTimeline.TotalSeconds = effTot;
            timerTimeline.RemainingSeconds = timerRemainSec;
            timerTimeline.IsRunning = timerAutoSync || (timerRunning && !timerPaused);
            timerTimeline.Nodes = timerNodes;
            timerTimeline.Invalidate();
        }
    }

    void UpdateTimerChainRowsState()
    {
        if (lvTimerChain == null) return;
        bool activeClock = (timerRunning || timerRemainSec != timerTotalSec);
        Color rowBg = IsDark ? Color.FromArgb(13, 17, 23) : Color.White;
        Color txtNormal = IsDark ? Color.FromArgb(230, 237, 243) : Color.FromArgb(30, 41, 59);
        Color txtMuted = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(110, 120, 134);

        for (int i = 0; i < lvTimerChain.Items.Count && i < timerNodes.Count; i++)
        {
            ListViewItem it = lvTimerChain.Items[i];
            TimerChainNode n = timerNodes[i];
            it.BackColor = rowBg;
            for (int c = 0; c < 3; c++)
            {
                it.SubItems[c].BackColor = rowBg;
                it.SubItems[c].ForeColor = txtNormal;
            }
            string stTxt = "待触发";
            Color stFg = txtMuted;
            Color stBg = rowBg;
            bool boldSt = false;

            if (activeClock)
            {
                if (n.IsActiveAt(timerRemainSec))
                {
                    stTxt = "● 生效中";
                    boldSt = true;
                    bool isRed = (n.ColorIdx == 5);
                    if (IsDark)
                    {
                        stFg = isRed ? Color.FromArgb(255, 161, 152) : Color.FromArgb(126, 231, 135);
                        stBg = isRed ? Color.FromArgb(68, 28, 34) : Color.FromArgb(22, 58, 38);
                    }
                    else
                    {
                        stFg = isRed ? Color.FromArgb(185, 28, 28) : Color.FromArgb(21, 128, 61);
                        stBg = isRed ? Color.FromArgb(254, 226, 226) : Color.FromArgb(220, 252, 231);
                    }
                }
                else if (timerRemainSec < n.EffectiveEndSec())
                {
                    stTxt = "已过";
                }
            }

            if (it.SubItems[3].Text != stTxt) it.SubItems[3].Text = stTxt;
            it.SubItems[3].ForeColor = stFg;
            it.SubItems[3].BackColor = stBg;
            it.SubItems[3].Font = TrackFont("Microsoft YaHei UI", 8.5f, boldSt ? FontStyle.Bold : FontStyle.Regular);
        }
        if (lvTimerChain.IsHandleCreated) lvTimerChain.Invalidate();
    }

    TimerChainNode PromptTimerChainNode(TimerChainNode existing)
    {
        TimerChainNode src = existing != null ? existing.Clone() : new TimerChainNode();
        if (existing == null)
        {
            src.TriggerMode = Math.Max(0, Math.Min(2, lastAddedTriggerMode));
            src.StartSec = Math.Min(90, Math.Max(0, timerTotalSec));
            src.EndSec = 0;
            src.DurationSec = 5;
            src.ColorIdx = (timerColorIdx >= 0 && timerColorIdx < CountdownOverlay.TimerPalette.Length) ? timerColorIdx : 0;
            src.FlashMode = 0;
            src.LabelText = "";
        }

        using (var f = new Form())
        {
            f.Text = existing == null ? "添加时间链事件 · RX 工具箱" : "编辑时间链事件 · RX 工具箱";
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterParent;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ShowInTaskbar = false;
            f.BackColor = Color.White;
            f.ClientSize = new Size(492, 356);

            var lbTrig = new Label();
            lbTrig.Text = "1. 触发时机（按倒计时剩余时间计算）";
            lbTrig.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            lbTrig.SetBounds(16, 12, 460, 22);
            f.Controls.Add(lbTrig);

            var rbM0 = new RadioButton();
            rbM0.Text = "持续数秒";
            rbM0.SetBounds(16, 40, 100, 24);
            rbM0.Checked = (src.TriggerMode == 0);
            f.Controls.Add(rbM0);

            var rbM1 = new RadioButton();
            rbM1.Text = "时间区间";
            rbM1.SetBounds(126, 40, 100, 24);
            rbM1.Checked = (src.TriggerMode == 1);
            f.Controls.Add(rbM1);

            var rbM2 = new RadioButton();
            rbM2.Text = "此后一直生效（至 00:00）";
            rbM2.SetBounds(236, 40, 230, 24);
            rbM2.Checked = (src.TriggerMode == 2);
            f.Controls.Add(rbM2);

            var lbSt = new Label();
            lbSt.Text = "起始时刻：";
            lbSt.SetBounds(16, 74, 78, 22);
            f.Controls.Add(lbSt);

            var nStM = new NumericUpDown();
            nStM.Minimum = 0; nStM.Maximum = 180;
            nStM.Value = Math.Max(0, Math.Min(180, src.StartSec / 60));
            nStM.SetBounds(98, 72, 58, 26);
            f.Controls.Add(nStM);

            var lbStM = new Label();
            lbStM.Text = "分";
            lbStM.SetBounds(160, 74, 20, 22);
            f.Controls.Add(lbStM);

            var nStS = new NumericUpDown();
            nStS.Minimum = 0; nStS.Maximum = 59;
            nStS.Value = Math.Max(0, Math.Min(59, src.StartSec % 60));
            nStS.SetBounds(184, 72, 54, 26);
            f.Controls.Add(nStS);

            var lbStS = new Label();
            lbStS.Text = "秒";
            lbStS.SetBounds(242, 74, 22, 22);
            f.Controls.Add(lbStS);

            var lbDur = new Label();
            lbDur.Text = "持续时长：";
            lbDur.SetBounds(16, 108, 78, 22);
            f.Controls.Add(lbDur);

            var nDur = new NumericUpDown();
            nDur.Minimum = 1; nDur.Maximum = 3600;
            nDur.Value = Math.Max(1, Math.Min(3600, src.DurationSec));
            nDur.SetBounds(98, 106, 66, 26);
            f.Controls.Add(nDur);

            var lbDurU = new Label();
            lbDurU.Text = "秒";
            lbDurU.SetBounds(168, 108, 28, 22);
            f.Controls.Add(lbDurU);

            var lbEn = new Label();
            lbEn.Text = "结束时刻：";
            lbEn.SetBounds(16, 108, 78, 22);
            f.Controls.Add(lbEn);

            var nEnM = new NumericUpDown();
            nEnM.Minimum = 0; nEnM.Maximum = 180;
            nEnM.Value = Math.Max(0, Math.Min(180, src.EndSec / 60));
            nEnM.SetBounds(98, 106, 58, 26);
            f.Controls.Add(nEnM);

            var lbEnM = new Label();
            lbEnM.Text = "分";
            lbEnM.SetBounds(160, 108, 20, 22);
            f.Controls.Add(lbEnM);

            var nEnS = new NumericUpDown();
            nEnS.Minimum = 0; nEnS.Maximum = 59;
            nEnS.Value = Math.Max(0, Math.Min(59, src.EndSec % 60));
            nEnS.SetBounds(184, 106, 54, 26);
            f.Controls.Add(nEnS);

            var lbEnS = new Label();
            lbEnS.Text = "秒";
            lbEnS.SetBounds(242, 108, 22, 22);
            f.Controls.Add(lbEnS);

            var divA = new Panel();
            divA.SetBounds(16, 144, 460, 1);
            divA.BackColor = Color.FromArgb(226, 232, 240);
            f.Controls.Add(divA);

            var lbEff = new Label();
            lbEff.Text = "2. 触发效果（可自由组合叠加）";
            lbEff.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            lbEff.SetBounds(16, 154, 460, 22);
            f.Controls.Add(lbEff);

            var lbCol = new Label();
            lbCol.Text = "数字变色：";
            lbCol.SetBounds(16, 184, 78, 22);
            f.Controls.Add(lbCol);

            var cmbCol = new ThemedComboBox();
            cmbCol.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbCol.Items.Add("保持不变");
            cmbCol.Items.AddRange(CountdownOverlay.TimerColorNames);
            cmbCol.SelectedIndex = (src.ColorIdx >= 0 && src.ColorIdx < CountdownOverlay.TimerColorNames.Length)
                ? (src.ColorIdx + 1) : 0;
            cmbCol.SetBounds(98, 182, 130, 26);
            f.Controls.Add(cmbCol);

            var lbFl = new Label();
            lbFl.Text = "闪烁频率：";
            lbFl.SetBounds(244, 184, 78, 22);
            f.Controls.Add(lbFl);

            var cmbFl = new ThemedComboBox();
            cmbFl.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbFl.Items.AddRange(new object[] { "不闪烁", "低频闪烁 (2秒/次)", "中频闪烁 (1秒/次)", "高频闪烁 (快闪)" });
            cmbFl.SelectedIndex = Math.Max(0, Math.Min(3, src.FlashMode));
            cmbFl.SetBounds(324, 182, 152, 26);
            f.Controls.Add(cmbFl);

            var lbTxt = new Label();
            lbTxt.Text = "文字标注：";
            lbTxt.SetBounds(16, 220, 78, 22);
            f.Controls.Add(lbTxt);

            var txtLbl = new TextBox();
            txtLbl.Text = src.LabelText ?? "";
            txtLbl.MaxLength = 32;
            txtLbl.SetBounds(98, 218, 210, 26);
            f.Controls.Add(txtLbl);

            var lbTxtTip = new Label();
            lbTxtTip.Text = "可留空；如填“刷支援”";
            lbTxtTip.ForeColor = Color.FromArgb(95, 105, 118);
            lbTxtTip.SetBounds(314, 220, 162, 22);
            f.Controls.Add(lbTxtTip);

            var lbPreview = new Label();
            lbPreview.ForeColor = Color.FromArgb(24, 64, 128);
            lbPreview.SetBounds(16, 258, 460, 40);
            f.Controls.Add(lbPreview);

            Func<TimerChainNode> collect = delegate
            {
                var n = new TimerChainNode();
                n.TriggerMode = rbM0.Checked ? 0 : (rbM1.Checked ? 1 : 2);
                n.StartSec = (int)nStM.Value * 60 + (int)nStS.Value;
                n.EndSec = (int)nEnM.Value * 60 + (int)nEnS.Value;
                n.DurationSec = (int)nDur.Value;
                n.ColorIdx = cmbCol.SelectedIndex > 0 ? (cmbCol.SelectedIndex - 1) : -1;
                n.FlashMode = cmbFl.SelectedIndex;
                n.LabelText = (txtLbl.Text ?? "").Trim();
                return n;
            };

            Action refreshDlg = delegate
            {
                bool m0 = rbM0.Checked, m1 = rbM1.Checked;
                lbDur.Visible = m0; nDur.Visible = m0; lbDurU.Visible = m0;
                lbEn.Visible = m1; nEnM.Visible = m1; lbEnM.Visible = m1; nEnS.Visible = m1; lbEnS.Visible = m1;
                TimerChainNode cur = collect();
                lbPreview.Text = "规则预览：" + cur.FormatTimeRange() + " → " + cur.FormatEffects();
            };

            rbM0.CheckedChanged += delegate { refreshDlg(); };
            rbM1.CheckedChanged += delegate { refreshDlg(); };
            rbM2.CheckedChanged += delegate { refreshDlg(); };
            nStM.ValueChanged += delegate { refreshDlg(); };
            nStS.ValueChanged += delegate { refreshDlg(); };
            nDur.ValueChanged += delegate { refreshDlg(); };
            nEnM.ValueChanged += delegate { refreshDlg(); };
            nEnS.ValueChanged += delegate { refreshDlg(); };
            cmbCol.SelectedIndexChanged += delegate { refreshDlg(); };
            cmbFl.SelectedIndexChanged += delegate { refreshDlg(); };
            txtLbl.TextChanged += delegate { refreshDlg(); };
            refreshDlg();

            var bOk = new Button();
            bOk.Text = "确定";
            bOk.SetBounds(304, 310, 82, 32);
            bOk.Click += delegate
            {
                TimerChainNode cur = collect();
                if (cur.ColorIdx < 0 && cur.FlashMode == 0 && string.IsNullOrEmpty(cur.LabelText))
                {
                    toast.ShowText("请至少设置变色、闪烁或文字标注中的一项");
                    return;
                }
                f.DialogResult = DialogResult.OK;
                f.Close();
            };
            f.Controls.Add(bOk);

            var bNo = new Button();
            bNo.Text = "取消";
            bNo.SetBounds(394, 310, 82, 32);
            bNo.DialogResult = DialogResult.Cancel;
            f.Controls.Add(bNo);

            f.AcceptButton = bOk;
            f.CancelButton = bNo;
            ThemeDialog(f);
            if (f.ShowDialog(this) != DialogResult.OK) return null;
            return collect();
        }
    }

    void UpdateTimerButtonsStyle()
    {
        if (btnTimerStart != null)
        {
            btnTimerStart.Text = timerAutoSync
                ? ("↻ 立即同步 (" + KeyName(6) + ")")
                : ("▶ 开始 / 重置 (" + KeyName(6) + ")");
            btnTimerStart.FlatStyle = FlatStyle.Flat;
            if (IsDark)
            {
                btnTimerStart.BackColor = timerAutoSync ? Color.FromArgb(22, 58, 38) : Color.FromArgb(27, 47, 74);
                btnTimerStart.ForeColor = timerAutoSync ? Color.FromArgb(126, 231, 135) : Color.FromArgb(121, 192, 255);
                btnTimerStart.FlatAppearance.BorderColor = timerAutoSync ? Color.FromArgb(46, 160, 67) : Color.FromArgb(56, 139, 253);
                btnTimerStart.FlatAppearance.MouseOverBackColor = timerAutoSync ? Color.FromArgb(28, 74, 48) : Color.FromArgb(35, 60, 94);
            }
            else
            {
                btnTimerStart.BackColor = timerAutoSync ? Color.FromArgb(220, 252, 231) : Color.FromArgb(224, 240, 255);
                btnTimerStart.ForeColor = timerAutoSync ? Color.FromArgb(21, 128, 61) : Color.FromArgb(12, 62, 130);
                btnTimerStart.FlatAppearance.BorderColor = timerAutoSync ? Color.FromArgb(134, 239, 172) : Color.FromArgb(140, 185, 240);
                btnTimerStart.FlatAppearance.MouseOverBackColor = timerAutoSync ? Color.FromArgb(187, 247, 208) : Color.FromArgb(210, 232, 255);
            }
        }
        if (btnTimerPause != null)
        {
            btnTimerPause.Enabled = !timerAutoSync && timerRunning;
            btnTimerPause.Text = (timerPaused ? "▶ 继续 (" : "⏸ 暂停 (") + KeyName(8) + ")";
        }
        if (nTimerMin != null) nTimerMin.Enabled = !timerAutoSync;
        if (nTimerSec != null) nTimerSec.Enabled = !timerAutoSync;
        if (btnTimerVis != null)
        {
            bool shown = (timerOverlay != null && timerOverlay.Visible);
            btnTimerVis.Text = (shown ? "隐藏悬浮窗 (" : "显示悬浮窗 (") + KeyName(7) + ")";
            btnTimerVis.FlatStyle = FlatStyle.Flat;
            if (IsDark)
            {
                btnTimerVis.BackColor = shown ? Color.FromArgb(22, 58, 38) : Color.FromArgb(33, 38, 45);
                btnTimerVis.ForeColor = shown ? Color.FromArgb(126, 231, 135) : Color.FromArgb(230, 237, 243);
                btnTimerVis.FlatAppearance.BorderColor = shown ? Color.FromArgb(46, 160, 67) : Color.FromArgb(54, 59, 66);
                btnTimerVis.FlatAppearance.MouseOverBackColor = shown ? Color.FromArgb(28, 74, 48) : Color.FromArgb(44, 52, 63);
            }
            else
            {
                btnTimerVis.BackColor = shown ? Color.FromArgb(220, 252, 231) : Color.FromArgb(248, 250, 252);
                btnTimerVis.ForeColor = shown ? Color.FromArgb(21, 128, 61) : Color.FromArgb(30, 41, 59);
                btnTimerVis.FlatAppearance.BorderColor = shown ? Color.FromArgb(134, 239, 172) : Color.FromArgb(203, 213, 225);
                btnTimerVis.FlatAppearance.MouseOverBackColor = shown ? Color.FromArgb(187, 247, 208) : Color.FromArgb(238, 242, 248);
            }
        }
        if (flpTimerPresets != null)
        {
            for (int i = 0; i < flpTimerPresets.Controls.Count; i++)
            {
                var b = flpTimerPresets.Controls[i] as Button;
                if (b == null) continue;
                int pidx = (b.Tag is int) ? (int)b.Tag : -99;
                bool active = timerAutoSync ? (pidx == -1) : (pidx == activePresetIdx);
                b.FlatStyle = FlatStyle.Flat;
                if (IsDark)
                {
                    b.BackColor = active ? Color.FromArgb(27, 47, 74) : Color.FromArgb(33, 38, 45);
                    b.ForeColor = active ? Color.FromArgb(121, 192, 255) : Color.FromArgb(230, 237, 243);
                    b.FlatAppearance.BorderColor = active ? Color.FromArgb(56, 139, 253) : Color.FromArgb(54, 59, 66);
                    b.FlatAppearance.MouseOverBackColor = active ? Color.FromArgb(35, 60, 94) : Color.FromArgb(44, 52, 63);
                }
                else
                {
                    b.BackColor = active ? Color.FromArgb(219, 234, 254) : Color.FromArgb(248, 250, 252);
                    b.ForeColor = active ? Color.FromArgb(24, 64, 128) : Color.FromArgb(30, 41, 59);
                    b.FlatAppearance.BorderColor = active ? Color.FromArgb(147, 197, 253) : Color.FromArgb(203, 213, 225);
                    b.FlatAppearance.MouseOverBackColor = active ? Color.FromArgb(191, 219, 254) : Color.FromArgb(238, 242, 248);
                }
            }
        }
    }

    void UpdateTimerFlashPreview()
    {
        if (lblTimerBig == null) return;
        int cidx = ((timerActiveColorIdx % CountdownOverlay.TimerPalette.Length) + CountdownOverlay.TimerPalette.Length) % CountdownOverlay.TimerPalette.Length;
        Color c = CountdownOverlay.TimerPalette[cidx];
        // 白天背景白底下的浅亮色稍微压暗一档保证界面里也看清
        if (!IsDark)
        {
            if (cidx == 0) c = Color.FromArgb(21, 128, 61);
            else if (cidx == 1) c = Color.FromArgb(8, 145, 178);
            else if (cidx == 2) c = Color.FromArgb(37, 99, 235);
            else if (cidx == 3) c = Color.FromArgb(180, 110, 0);
            else if (cidx == 4) c = Color.FromArgb(217, 119, 6);
            else if (cidx == 5) c = Color.FromArgb(220, 38, 38);
            else if (cidx == 6) c = Color.FromArgb(30, 41, 59);
        }
        if (timerFlashDim)
            c = IsDark ? Color.FromArgb(72, 82, 96) : Color.FromArgb(185, 195, 208);
        if (lblTimerBig.ForeColor != c) lblTimerBig.ForeColor = c;
    }

    void UpdateTimerUi()
    {
        if (lblTimerBig != null)
        {
            string txt = CountdownOverlay.FormatMmSs(timerRemainSec);
            if (lblTimerBig.Text != txt) lblTimerBig.Text = txt;
            UpdateTimerFlashPreview();
        }
        if (lblTimerState != null)
        {
            string st;
            Color sc;
            if (timerAutoSync)
            {
                string followAddr = GetTimerAutoTargetAddr();
                string srvTag = IsTimerAutoFollowMode()
                    ? (followAddr.Length > 0 ? ("(" + GetTimerServerShortLabel(followAddr) + ")") : "")
                    : "";
                ServerRoundState stRound = GetTimerAutoRoundState();
                long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                int liveSec = (stRound != null) ? stRound.GetLiveRemainSec(nowTicks) : -1;
                if (liveSec >= 0)
                {
                    string modeTag = stRound.Is5KMode ? " [5K]" : "";
                    string rStr = (stRound.RoundsLeft >= 0) ? (" 剩" + stRound.RoundsLeft + "局") : "";
                    string prevHint = timerShowEventPreview ? GetTimerEventPreviewText(timerRemainSec, stRound) : "";
                    st = "自动同步" + srvTag + modeTag + rStr
                        + (string.IsNullOrEmpty(timerActiveLabel) ? "" : (" · " + timerActiveLabel))
                        + (string.IsNullOrEmpty(prevHint) ? "" : (" · " + prevHint));
                    if (timerActiveColorIdx == 5)
                        sc = Color.FromArgb(239, 68, 68);
                    else if (timerActiveColorIdx == 4)
                        sc = IsDark ? Color.FromArgb(251, 191, 36) : Color.FromArgb(217, 119, 6);
                    else
                        sc = IsDark ? Color.FromArgb(126, 231, 135) : Color.FromArgb(21, 128, 61);
                }
                else
                {
                    string phase;
                    if (IsTimerAutoFollowMode() && followAddr.Length == 0)
                    {
                        if (string.IsNullOrWhiteSpace(mySteamName))
                            phase = "请在设置填写游戏昵称";
                        else if (!string.IsNullOrEmpty(timerAutoScanNote))
                            phase = timerAutoScanNote;
                        else
                            phase = "正在扫描所在服...";
                    }
                    else
                    {
                        phase = (stRound != null && !string.IsNullOrEmpty(stRound.RoundPhase)) ? stRound.RoundPhase : "等待状态站数据...";
                    }
                    st = "自动同步" + srvTag + " · " + phase;
                    sc = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(90, 100, 114);
                }
            }
            else if (timerRunning && !timerPaused)
            {
                st = string.IsNullOrEmpty(timerActiveLabel) ? "倒计时中" : ("倒计时中 · " + timerActiveLabel);
                if (timerActiveColorIdx == 5)
                    sc = Color.FromArgb(239, 68, 68);
                else if (timerActiveColorIdx == 4)
                    sc = IsDark ? Color.FromArgb(251, 191, 36) : Color.FromArgb(217, 119, 6);
                else
                    sc = IsDark ? Color.FromArgb(126, 231, 135) : Color.FromArgb(21, 128, 61);
            }
            else if (timerRunning && timerPaused)
            {
                st = string.IsNullOrEmpty(timerActiveLabel) ? "已暂停" : ("已暂停 · " + timerActiveLabel);
                sc = IsDark ? Color.FromArgb(227, 179, 65) : Color.FromArgb(180, 83, 9);
            }
            else if (timerRemainSec == 0)
            {
                st = string.IsNullOrEmpty(timerActiveLabel) ? "已到点 00:00" : ("已到点 · " + timerActiveLabel);
                sc = Color.FromArgb(239, 68, 68);
            }
            else
            {
                string pn = (activePresetIdx >= 0 && activePresetIdx < timerPresets.Count) ? timerPresets[activePresetIdx].Name : "";
                st = pn.Length > 0 ? ("待命中 · " + pn) : "待命中";
                sc = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(90, 100, 114);
            }
            if (lblTimerState.Text != st) lblTimerState.Text = st;
            if (lblTimerState.ForeColor != sc) lblTimerState.ForeColor = sc;
        }
        UpdateTimerChainRowsState();
        if (timerTimeline != null)
        {
            int effTot = Math.Max(1, timerTotalSec);
            if (timerAutoSync && timerRemainSec > effTot) effTot = timerRemainSec;
            timerTimeline.TotalSeconds = effTot;
            timerTimeline.RemainingSeconds = timerRemainSec;
            timerTimeline.IsRunning = timerAutoSync || (timerRunning && !timerPaused);
            timerTimeline.Nodes = timerNodes;
            timerTimeline.Invalidate();
        }
    }

    // ---------- 配置持久化 ----------
    void LoadSettings()
    {
        bool migratedTimerPreset = false;
        try
        {
            if (string.IsNullOrEmpty(settingsPath) || !File.Exists(settingsPath)) return;
            suppressSettingsSave = true;
            suppressTimerCtrl = true;
            closeToTrayOn = false;
            customSampleVer = 0;
            overlay.OffsetX = 0;
            overlay.OffsetY = 0;
            activeCrossPresetIdx = 0;
            mySteamName = "";
            bool hasTimerChains = false;
            bool hasCustomChain = false;
            bool hasHotkey8 = false;
            int loadedPresetIdx = activePresetIdx;
            int legacyWarnSec = -1;
            List<TimerChainNode> loadedCustomNodes = null;
            string[] lines = File.ReadAllLines(settingsPath, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim();
                string v = line.Substring(eq + 1).Trim();
                if (k.Length > 6 && k.StartsWith("Hotkey", StringComparison.Ordinal))
                {
                    int hi, hv;
                    if (int.TryParse(k.Substring(6), out hi) && hi >= 1 && hi <= HK_COUNT && int.TryParse(v, out hv))
                    {
                        if (hi == 8) hasHotkey8 = true;
                        int nvk = hv / 16, nmod = hv % 16;
                        if (nvk >= 8 && nvk <= 255)
                        {
                            hkVk[hi - 1] = nvk;
                            hkMod[hi - 1] = nmod & 0x000F;
                        }
                    }
                    continue;
                }
                if (k == "MySteamName")
                {
                    mySteamName = v;
                    continue;
                }
                if (k == "TimerChains")
                {
                    hasTimerChains = true;
                    timerPresets = TimerChainPreset.DeserializePresets(v);
                    continue;
                }
                if (k == "TimerCustomChain")
                {
                    hasCustomChain = (v.Length > 0);
                    loadedCustomNodes = TimerChainPreset.DeserializeNodes(v);
                    continue;
                }
                if (k == "TimerAutoChain")
                {
                    timerAutoNodes = TimerChainPreset.DeserializeNodes(v);
                    continue;
                }
                if (k == "TimerPresets") continue;
                if (k == "TimerAutoServer") { timerAutoServerAddr = v; continue; }
                if (k == "UpdateUrl") { updateUrl = v; continue; }
                if (k == "AutoUpdate") { autoUpdateOn = (v == "1"); continue; }
                if (k == "CrossPresets")
                {
                    crossPresets = CrosshairPreset.DeserializePresets(v);
                    continue;
                }
                if (k == "KeyMacros")
                {
                    keyMacros = KeyMacroItem.DeserializeList(v);
                    continue;
                }
                if (k == "CrossImg")
                {
                    crossImgToLoad = v;
                    continue;
                }
                if (k == "Checked")
                {
                    chkPref.Clear();
                    if (v.Length > 0)
                        foreach (string one in v.Split('|'))
                        {
                            string a = one.Trim();
                            if (a.Length > 0) chkPref.Add(a);
                        }
                    chkPrefLoaded = true;
                    chkPrefAuthoritative = true;
                    continue;
                }
                int iv;
                if (!int.TryParse(v, out iv)) continue;

                if (k == "StyleIndex" && iv >= 0 && iv < Overlay.Styles.Length)
                {
                    overlay.StyleIndex = iv;
                    if (cmbStyle != null) cmbStyle.SelectedIndex = iv;
                }
                else if (k == "ColorIndex" && iv >= 0 && iv < Overlay.Palette.Length)
                {
                    overlay.ColorIndex = iv;
                    if (cmbColor != null) cmbColor.SelectedIndex = iv;
                }
                else if (k == "Thickness" && iv >= 1 && iv <= 6)
                {
                    overlay.Thickness = iv;
                    if (nThick != null) nThick.Value = iv;
                }
                else if (k == "Length" && iv >= 3 && iv <= 40)
                {
                    overlay.Length = iv;
                    if (nLen != null) nLen.Value = iv;
                }
                else if (k == "Gap" && iv >= 0 && iv <= 30)
                {
                    overlay.Gap = iv;
                    if (nGap != null) nGap.Value = iv;
                }
                else if (k == "DotSize" && iv >= 0 && iv <= 8)
                {
                    overlay.DotSize = iv;
                    if (nDot != null) nDot.Value = iv;
                }
                else if (k == "CrossOutline" && iv >= 0 && iv <= 2)
                {
                    overlay.OutlineWidth = iv;
                    if (nCrossOutline != null) nCrossOutline.Value = iv;
                }
                else if (k == "CrossOpacity" && iv >= 20 && iv <= 100)
                {
                    overlay.OpacityPct = iv;
                    if (nCrossOpacity != null) nCrossOpacity.Value = iv;
                }
                else if (k == "CrossOffsetX")
                {
                    overlay.OffsetX = Overlay.ClampOffset(iv);
                    if (nCrossOffX != null) nCrossOffX.Value = overlay.OffsetX;
                }
                else if (k == "CrossOffsetY")
                {
                    overlay.OffsetY = Overlay.ClampOffset(iv);
                    if (nCrossOffY != null) nCrossOffY.Value = overlay.OffsetY;
                }
                else if (k == "CrossPresetIdx" && iv >= 0)
                {
                    activeCrossPresetIdx = iv;
                }
                else if (k == "CloseToTray")
                {
                    closeToTrayOn = (iv != 0);
                    if (chkCloseToTray != null) chkCloseToTray.Checked = closeToTrayOn;
                }
                else if (k == "TimerUseCard")
                {
                    timerUseCard = (iv != 0);
                }
                else if (k == "TimerAutoSync")
                {
                    timerAutoSync = (iv != 0);
                }
                else if (k == "TimerAutoOffsetSec")
                {
                    timerAutoOffsetSec = Math.Max(-120, Math.Min(120, iv));
                    if (nTimerAutoOffset != null) nTimerAutoOffset.Value = timerAutoOffsetSec;
                }
                else if (k == "TimerEventPreview")
                {
                    timerShowEventPreview = (iv != 0);
                    if (chkTimerEventPreview != null) chkTimerEventPreview.Checked = timerShowEventPreview;
                }
                else if (k == "NavCollapsed")
                {
                    navRailCollapsed = (iv != 0);
                }
                else if (k == "KeyMacrosEnabled")
                {
                    macrosEnabled = (iv != 0);
                }
                else if (k == "KeyMacrosGameOnly")
                {
                    macrosGameOnly = (iv != 0);
                }
                else if (k == "TimerPresetIdx")
                {
                    loadedPresetIdx = iv;
                }
                else if (k == "TimerSec" && iv >= 1 && iv <= 10859)
                {
                    timerTotalSec = iv;
                    timerRemainSec = iv;
                    if (nTimerMin != null) nTimerMin.Value = Math.Max(nTimerMin.Minimum, Math.Min(nTimerMin.Maximum, iv / 60));
                    if (nTimerSec != null) nTimerSec.Value = Math.Max(nTimerSec.Minimum, Math.Min(nTimerSec.Maximum, iv % 60));
                }
                else if (k == "TimerWarnSec" && iv >= 0 && iv <= 10859)
                {
                    legacyWarnSec = iv;
                }
                else if (k == "TimerFont" && iv >= 12 && iv <= 72)
                {
                    timerFontSize = iv;
                }
                else if (k == "TimerColor" && iv >= 0 && iv < CountdownOverlay.TimerPalette.Length)
                {
                    timerColorIdx = iv;
                }
                else if (k == "TimerAnchor" && iv >= 0 && iv < CountdownOverlay.AnchorNames.Length)
                {
                    timerAnchorIdx = iv;
                }
                else if (k == "TimerOffX" && iv >= -1000 && iv <= 1000)
                {
                    timerOffX = iv;
                }
                else if (k == "TimerOffY" && iv >= -1000 && iv <= 1000)
                {
                    timerOffY = iv;
                }
                else if (k == "TimerLastMode" && iv >= 0 && iv <= 2)
                {
                    lastAddedTriggerMode = iv;
                }
                else if (k == "SpeedIndex" && cmbSpeed != null && iv >= 0 && iv < cmbSpeed.Items.Count)
                {
                    cmbSpeed.SelectedIndex = iv;
                }
                else if (k == "OcrOn" && chkOcr != null)
                {
                    chkOcr.Checked = (v == "1");
                }
                else if (k == "ThemeMode" && iv >= 0 && iv <= 2)
                {
                    themeMode = iv;
                }
                else if (k == "CustomSampleVer" && iv >= 0 && iv <= 1000)
                {
                    customSampleVer = iv;
                }
                else if (k == "JMode" && rbTapMode != null && iv >= 0 && iv <= 3)
                {
                    suppressModeEvent = true;
                    rbTapMode.Checked = (iv == 0);
                    rbOneIp.Checked = (iv == 1);
                    rbPollMode.Checked = (iv == 2);
                    if (rbSlotMode != null) rbSlotMode.Checked = (iv == 3);
                    if (segJoinMode != null) segJoinMode.SetSelectedSilent(iv == 3 ? 0 : 1);
                    if (iv != 3 && segLegacyMode != null) segLegacyMode.SetSelectedSilent(iv);
                    suppressModeEvent = false;
                }
                else if (k == "SlotVip" && iv >= 0 && iv <= 1)
                {
                    slotHasVip = iv;
                    if (cmbSlotVip != null) cmbSlotVip.SelectedIndex = iv;
                }
                else if (k == "SlotPollIdx" && iv >= 0 && iv <= 3)
                {
                    slotPollIdx = iv;
                    if (cmbSlotPollSec != null) cmbSlotPollSec.SelectedIndex = iv;
                }
                else if (k == "SlotAfterMode" && iv >= 0 && iv <= 1)
                {
                    slotAfterMode = iv;
                    if (cmbSlotAfter != null) cmbSlotAfter.SelectedIndex = iv;
                }
            }
            if (!hasHotkey8 && hkVk[4] == 0x78 && hkMod[4] == 0x0002)
            {
                hkVk[4] = 0x7A;
                hkMod[4] = 0x0002;
            }
            if (hasTimerChains)
            {
                migratedTimerPreset = TimerChainPreset.MigrateLegacyDefaultAnnotatedPreset(timerPresets, loadedCustomNodes);
                if (migratedTimerPreset)
                    Native.Log("timer preset migrated: removed legacy 17:00 事件①");
                activePresetIdx = (loadedPresetIdx >= 0 && loadedPresetIdx < timerPresets.Count)
                    ? loadedPresetIdx : (timerPresets.Count > 0 && loadedPresetIdx >= 0 ? 0 : -1);
                if (hasCustomChain && loadedCustomNodes != null)
                {
                    timerNodes = loadedCustomNodes;
                }
                else if (activePresetIdx >= 0 && activePresetIdx < timerPresets.Count)
                {
                    timerNodes.Clear();
                    for (int i = 0; i < timerPresets[activePresetIdx].Nodes.Count; i++)
                        timerNodes.Add(timerPresets[activePresetIdx].Nodes[i].Clone());
                }
                else
                {
                    activePresetIdx = -1;
                    timerNodes = loadedCustomNodes != null ? loadedCustomNodes : new List<TimerChainNode>();
                }
            }
            else if (legacyWarnSec >= 0 && timerNodes.Count > 0)
            {
                timerNodes[0] = TimerChainPreset.MakeNode(2, legacyWarnSec, 0, 5, 5, 0, "");
                SyncCurrentNodesToActivePreset();
            }
            if (timerAutoSync)
            {
                timerTotalSec = 1020;
                if (nTimerMin != null) nTimerMin.Value = 17;
                if (nTimerSec != null) nTimerSec.Value = 0;
                LoadTimerNodesForAutoMode();
            }
            EvaluateCurrentTimeline();
            RebuildTimerPresetButtons();
            RefillTimerChainList();
            SyncTimerOverlay(true);
            UpdateTimerButtonsStyle();
            UpdateTimerUi();
            if (crossPresets == null || crossPresets.Count == 0)
                crossPresets = CrosshairPreset.CreateDefaultPresets();
            if (activeCrossPresetIdx < 0 || activeCrossPresetIdx >= crossPresets.Count)
                activeCrossPresetIdx = 0;
            if (nCrossOffX != null) nCrossOffX.Value = Overlay.ClampOffset(overlay.OffsetX);
            if (nCrossOffY != null) nCrossOffY.Value = Overlay.ClampOffset(overlay.OffsetY);
            if (chkCloseToTray != null) chkCloseToTray.Checked = closeToTrayOn;
            UpdateTrayIconVisibility();
            SyncCrossPresetUiState();
            overlay.Invalidate();
            if (crossPreview != null) crossPreview.Invalidate();
            SyncSettingsPageUi();
            RefreshMacroListUi();
        }
        catch (Exception ex) { Native.Log("settings load: " + ex.Message); }
        finally { suppressTimerCtrl = false; suppressSettingsSave = false; }
        if (migratedTimerPreset) SaveSettings();
    }

    // 把当前列表的勾选状态记到偏好集合里（用户手动勾选时调用）
    void CaptureChkPref()
    {
        if (lvSrv == null) return;
        chkPref.Clear();
        for (int i = 0; i < lvSrv.Items.Count; i++)
            if (lvSrv.Items[i].Checked)
            {
                string a = Convert.ToString(lvSrv.Items[i].Tag);
                if (!string.IsNullOrEmpty(a)) chkPref.Add(a);
            }
        chkPrefLoaded = true;
        SaveSettings();
    }

    void SaveSettings()
    {
        if (suppressSettingsSave || string.IsNullOrEmpty(settingsPath)) return;
        try
        {
            var sb = new StringBuilder();
            sb.Append("StyleIndex=").Append(overlay.StyleIndex).Append("\r\n");
            sb.Append("ColorIndex=").Append(overlay.ColorIndex).Append("\r\n");
            sb.Append("Thickness=").Append(overlay.Thickness).Append("\r\n");
            sb.Append("Length=").Append(overlay.Length).Append("\r\n");
            sb.Append("Gap=").Append(overlay.Gap).Append("\r\n");
            sb.Append("DotSize=").Append(overlay.DotSize).Append("\r\n");
            sb.Append("CrossOutline=").Append(overlay.OutlineWidth).Append("\r\n");
            sb.Append("CrossOpacity=").Append(overlay.OpacityPct).Append("\r\n");
            sb.Append("CrossOffsetX=").Append(Overlay.ClampOffset(overlay.OffsetX)).Append("\r\n");
            sb.Append("CrossOffsetY=").Append(Overlay.ClampOffset(overlay.OffsetY)).Append("\r\n");
            sb.Append("CrossPresetIdx=").Append(activeCrossPresetIdx).Append("\r\n");
            sb.Append("CrossPresets=").Append(CrosshairPreset.SerializePresets(crossPresets)).Append("\r\n");
            sb.Append("CloseToTray=").Append(closeToTrayOn ? 1 : 0).Append("\r\n");
            if (cmbSpeed != null) sb.Append("SpeedIndex=").Append(cmbSpeed.SelectedIndex).Append("\r\n");
            if (chkOcr != null) sb.Append("OcrOn=").Append(chkOcr.Checked ? 1 : 0).Append("\r\n");
            if (overlay != null && !string.IsNullOrEmpty(overlay.CustomImagePath))
                sb.Append("CrossImg=").Append(overlay.CustomImagePath).Append("\r\n");
            for (int hi = 0; hi < HK_COUNT; hi++)
                sb.Append("Hotkey").Append(hi + 1).Append("=").Append(hkVk[hi] * 16 + hkMod[hi]).Append("\r\n");
            sb.Append("TimerPresetIdx=").Append(activePresetIdx).Append("\r\n");
            sb.Append("TimerLastMode=").Append(lastAddedTriggerMode).Append("\r\n");
            sb.Append("TimerSec=").Append(timerTotalSec).Append("\r\n");
            sb.Append("TimerFont=").Append(timerFontSize).Append("\r\n");
            sb.Append("TimerColor=").Append(timerColorIdx).Append("\r\n");
            sb.Append("TimerAnchor=").Append(timerAnchorIdx).Append("\r\n");
            sb.Append("TimerOffX=").Append(timerOffX).Append("\r\n");
            sb.Append("TimerOffY=").Append(timerOffY).Append("\r\n");
            sb.Append("TimerUseCard=").Append(timerUseCard ? 1 : 0).Append("\r\n");
            sb.Append("TimerAutoSync=").Append(timerAutoSync ? 1 : 0).Append("\r\n");
            sb.Append("TimerAutoOffsetSec=").Append(timerAutoOffsetSec).Append("\r\n");
            if (!string.IsNullOrEmpty(timerAutoServerAddr))
                sb.Append("TimerAutoServer=").Append(timerAutoServerAddr).Append("\r\n");
            sb.Append("TimerEventPreview=").Append(timerShowEventPreview ? 1 : 0).Append("\r\n");
            sb.Append("TimerChains=").Append(TimerChainPreset.SerializePresets(timerPresets)).Append("\r\n");
            sb.Append("TimerAutoChain=").Append(TimerChainPreset.SerializeNodes(timerAutoNodes)).Append("\r\n");
            sb.Append("TimerCustomChain=").Append(TimerChainPreset.SerializeNodes(timerNodes)).Append("\r\n");
            sb.Append("JMode=").Append(JoinModeIdx).Append("\r\n");
            sb.Append("SlotVip=").Append(slotHasVip).Append("\r\n");
            sb.Append("SlotPollIdx=").Append(slotPollIdx).Append("\r\n");
            sb.Append("SlotAfterMode=").Append(slotAfterMode).Append("\r\n");
            sb.Append("AutoUpdate=").Append(autoUpdateOn ? 1 : 0).Append("\r\n");
            sb.Append("NavCollapsed=").Append(navRailCollapsed ? 1 : 0).Append("\r\n");
            sb.Append("KeyMacrosEnabled=").Append(macrosEnabled ? 1 : 0).Append("\r\n");
            sb.Append("KeyMacrosGameOnly=").Append(macrosGameOnly ? 1 : 0).Append("\r\n");
            sb.Append("KeyMacros=").Append(KeyMacroItem.SerializeList(keyMacros)).Append("\r\n");
            if (!string.IsNullOrEmpty(mySteamName))
                sb.Append("MySteamName=").Append(mySteamName).Append("\r\n");
            sb.Append("ThemeMode=").Append(themeMode).Append("\r\n");
            sb.Append("CustomSampleVer=").Append(customSampleVer).Append("\r\n");
            if (!string.IsNullOrEmpty(updateUrl)) sb.Append("UpdateUrl=").Append(updateUrl).Append("\r\n");
            // 收藏轮询的勾选偏好；一个都没勾也要写（表示"用户就是要全不选"）
            sb.Append("Checked=");
            if (lvSrv != null)
            {
                var picked = new System.Collections.Generic.List<string>();
                for (int i = 0; i < lvSrv.Items.Count; i++)
                    if (lvSrv.Items[i].Checked) picked.Add(Convert.ToString(lvSrv.Items[i].Tag));
                sb.Append(string.Join("|", picked.ToArray()));
            }
            sb.Append("\r\n");
            AtomicWriteText(settingsPath, sb.ToString());
        }
        catch (Exception ex) { Native.LogWarn("SaveSettings", ex); }
    }

    // ---------- 收藏夹 ----------
    void LoadFavs()
    {
        try
        {
            if (File.Exists(favPath))
            {
                string[] lines = File.ReadAllLines(favPath, Encoding.UTF8);
                int n = 0;
                for (int i = 0; i < lines.Length; i++) if (lines[i].Trim().Length > 0) n++;
                favList = new string[n];
                int k = 0;
                for (int i = 0; i < lines.Length; i++)
                    if (lines[i].Trim().Length > 0) favList[k++] = lines[i].Trim();
            }
        }
        catch (Exception ex) { Native.Log("favs load: " + ex.Message); }
    }

    bool SaveFavs()
    {
        try { return AtomicWriteText(favPath, string.Join(Environment.NewLine, favList)); }
        catch (Exception ex) { Native.Log("favs save: " + ex.Message); return false; }
    }

    int JoinModeIdx
    {
        get
        {
            if (rbSlotMode != null && rbSlotMode.Checked) return 3;
            if (rbTapMode != null && rbTapMode.Checked) return 0;
            if (rbPollMode != null && rbPollMode.Checked) return 2;
            return 1;
        }
    }

    void ApplyModeUi()
    {
        int m = JoinModeIdx;
        bool tap = (m == 0);
        bool poll = (m == 2);
        bool slot = (m == 3);
        bool multi = (poll || slot);

        if (segJoinMode != null) segJoinMode.SetSelectedSilent(slot ? 0 : 1);
        if (!slot && segLegacyMode != null) segLegacyMode.SetSelectedSilent(m);

        if (lvSrv != null)
        {
            lvSrv.Visible = !tap;
            if (lvSrv.CheckBoxes != multi) lvSrv.CheckBoxes = multi;
        }
        if (lblListHint != null)
        {
            lblListHint.Visible = !tap;
            lblListHint.Text = tap
                ? "无需在列表选服：在游戏内点一次“连接”保持满员弹窗，再按热键即可"
                : (slot
                    ? "勾选想进的服务器（可多选，谁先出达标空位就自动连谁）"
                    : (poll ? "勾选要轮流连接的服务器（建议 2~5 个），点表头可排序"
                            : "单击选中目标服务器，点表头可排序"));
        }
        if (lblSpeed != null) lblSpeed.Visible = !slot;
        if (cmbSpeed != null) cmbSpeed.Visible = !slot;
        if (pnlSlotOpts != null) pnlSlotOpts.Visible = slot;
        if (pnlLegacyOpts != null) pnlLegacyOpts.Visible = !slot;
        if (lblLegacyHintMini != null)
        {
            lblLegacyHintMini.Text = tap
                ? "需在游戏内先点一次“连接”保持弹窗"
                : (poll ? "需先按 ~ 打开控制台再开始" : "需先按 ~ 打开控制台再开始");
        }
        if (chkOcr != null) chkOcr.Visible = !slot;

        if (btnCheckAll != null) btnCheckAll.Visible = multi;
        if (btnUncheckAll != null) btnUncheckAll.Visible = multi;
        if (btnSyncSrv != null) btnSyncSrv.Visible = !tap;
        if (btnRefreshFav != null) btnRefreshFav.Visible = !tap;
        if (lblTapGuide != null) lblTapGuide.Visible = tap;

        if (lblNewIp != null) lblNewIp.Visible = !tap;
        if (txtNewIp != null) txtNewIp.Visible = !tap;
        if (lblNewAlias != null) lblNewAlias.Visible = !tap;
        if (txtNewAlias != null) txtNewAlias.Visible = !tap;
        if (btnAddFav != null) btnAddFav.Visible = !tap;
        if (btnPasteFav != null) btnPasteFav.Visible = !tap;
        if (btnDelFav != null) btnDelFav.Visible = !tap;
        if (btnEditFav != null) btnEditFav.Visible = !tap;

        UpdateStartButton();
        LayoutJoin();
        UpdateJoinHint();
        if (pJoinPanel != null)
        {
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (pJoinPanel == null || isClosing) return;
                    pJoinPanel.Invalidate(true);
                }));
            }
            catch { }
        }
    }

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
                "5. 进入游戏后按 " + hkStart + " 停止（开启“进服后自动停”时检测到加载画面会自动停）。",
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
                "3. 若列表中没有该服，可在下方填写“IP:端口”加入收藏，或复制地址后点“粘贴加服”。",
                "4. ★ 切回游戏后按 ~ 打开控制台（必须手动打开，否则无法写入连接指令）。",
                "5. 保持控制台打开，直接按 " + hkStart + " 开始粘贴并回车重连。",
                "6. 进服后按 " + hkStart + " 停止（开启“进服后自动停”时会自动停止）。",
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
                "5. 进服后按 " + hkStart + " 停止（开启“进服后自动停”时会自动停止）。",
            };
            flow = new string[] {
                "1. 为什么建议改用新的“自动进服”？",
                "· 服务器已加入高频重连冷却；若只是想同时蹲多个服等空位，用“自动进服”更稳也不打扰操作。",
                "",
                "2. 多服轮询注意事项",
                "· 列表第一列带有 ▶ 标记的是当前正在尝试的目标；勾选越多，单服重试周期越长。",
            };
        }
        else
        {
            title = "自动进服（推荐 · 后台监听空位，防 30s 挤服冷却）";
            steps = new string[] {
                "1. 在下方列表勾选 1 个或多个目标服务器（谁先出现达标空位就自动连谁）。",
                "2. 选择「账号」身份：",
                "   · 「无 VIP（避开8预留位）」：服务器固定保留 8 个 VIP 位，工具等空位 >8 才出手，不撞预留位；",
                "   · 「有 VIP（有空位即进）」：只要剩 ≥1 个空位就立刻进服。",
                "3. 选择「检测频率」与「触发进服后」策略（推荐“停止”；挂机可用“失败后重试”）。",
                "4. 点「▶ 开始自动进服」或按 " + hkStart + " 开始，切出去看视频或挂后台都能用（GMOD可挂后台，但建议不要最小化）。",
            };
            flow = new string[] {
                "1. 为什么不会触发服务器 30 秒挤服冷却？",
                "· 在勾选的服务器满员（或仅剩 VIP 预留位）期间，工具只在后台定时查在线人数，",
                "  绝不向游戏发任何 connect 请求，不占键鼠也不改剪贴板。",
                "",
                "2. Steam 直连是如何工作的？",
                "· 检测到空位达标时，通过 steam://rungame/4000/76561202255233023/+connect <IP:端口> 直接连服：",
                "  无需先开游戏，无需打开 ~ 控制台，也没有 Steam 确认弹窗，还能直接顶掉游戏内“服务器已满”提示框。",
                "",
                "3. “失败后重试”与后台识屏防误踢",
                "· 选用“失败后重试”即自动开启后台识屏，冷却期间每 2 秒后台抓图检查 GMod 状态；",
                "  GMOD可挂后台，但建议不要最小化（可切到别的窗口挡住）：识别到“正在加载插件”立即停止，识别到满人弹窗则等满 35 秒自动继续蹲。",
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
            lb34.Text = "③ 回到工具点击“粘贴加服”（或粘贴到“IP:端口”输入框后点击“★ 加入收藏”）。\r\n"
                + "    程序会自动探测真实服务器名称并保存；如需删除，选中该行点击“删除选中”即可。";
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

    void OnModeChanged()
    {
        if (suppressModeEvent) return;
        Native.Log("mode changed -> " + JoinModeIdx);
        if (autoOn || typingOn)
        {
            StopActiveJoin("已切换挤服模式，当前挤服已自动停止", "stop: mode changed");
        }
        ApplyModeUi();
        SaveSettings();
        RefreshUi(true);
    }

    bool BuildTargets(int mode, bool quiet)
    {
        var nextTargets = new List<string>();
        if (mode == 2 || mode == 3)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (lvSrv != null)
                for (int i = 0; i < lvSrv.Items.Count; i++)
                    if (lvSrv.Items[i].Checked)
                    {
                        string a = Convert.ToString(lvSrv.Items[i].Tag);
                        string h; int p;
                        if (!string.IsNullOrEmpty(a) && ParseHostPort(a, out h, out p))
                        {
                            string norm = h + ":" + p;
                            if (seen.Add(norm)) nextTargets.Add(norm);
                        }
                    }
            if (nextTargets.Count == 0)
            {
                if (!quiet)
                {
                    toast.ShowText(mode == 3
                        ? "自动进服：先在列表里勾选至少一个服务器"
                        : "多服轮询：先在列表里勾选至少一个服务器");
                    Native.Log("start: " + (mode == 3 ? "slotwatch" : "poll") + " but nothing checked");
                }
                return false;
            }
        }
        else
        {
            string a = SelectedAddr();
            if (a.Length == 0)
            {
                string typed = (txtNewIp == null) ? "" : txtNewIp.Text.Trim();
                string h; int p;
                if (ParseHostPort(typed, out h, out p)) a = h + ":" + p;
            }
            if (a.Length == 0 && favList.Length > 0) a = AddrOf(favList[0]);
            if (a.Length == 0)
            {
                if (!quiet) toast.ShowText("单一 IP：先在列表里点选一个服务器，或填 IP:端口");
                return false;
            }
            nextTargets.Add(a);
        }
        targets = nextTargets;
        if (multiIdx >= targets.Count) multiIdx = 0;
        if (!quiet)
        {
            string mname = (mode == 3) ? "slotwatch" : (mode == 2 ? "poll" : "one");
            Native.Log("start: mode=" + mname + " targets=" + targets.Count + " first=" + targets[0]);
        }
        return true;
    }

    void SyncActiveTargets()
    {
        if (!autoOn || (!typingOn && !slotWatchOn)) return;
        int m = JoinModeIdx;
        if (m == 1 || m == 2 || m == 3)
        {
            if (!BuildTargets(m, true))
            {
                StopActiveJoin("目标服务器已全部取消，挤服自动停止", "stop: targets empty");
            }
            else if (slotWatchOn)
            {
                UpdateJoinHint();
                RefreshUi(false);
            }
        }
    }

    void UpdateStartButton()
    {
        if (btnAuto == null) return;
        bool on = (autoOn || typingOn);
        bool slot = (JoinModeIdx == 3) || slotWatchOn;
        if (slot)
            btnAuto.Text = on ? ("■ 停止自动进服 (" + KeyName(2) + ")") : ("▶ 开始自动进服 (" + KeyName(2) + ")");
        else
            btnAuto.Text = on ? ("■ 停止古法挤服 (" + KeyName(2) + ")") : ("▶ 开始古法挤服 (" + KeyName(2) + ")");
        if (IsDark)
        {
            btnAuto.BackColor = on ? Color.FromArgb(68, 28, 34) : Color.FromArgb(27, 47, 74);
            btnAuto.ForeColor = on ? Color.FromArgb(255, 161, 152) : Color.FromArgb(121, 192, 255);
            btnAuto.FlatAppearance.BorderColor = on ? Color.FromArgb(185, 68, 72) : Color.FromArgb(56, 139, 253);
            btnAuto.FlatAppearance.MouseOverBackColor = on ? Color.FromArgb(88, 34, 42) : Color.FromArgb(35, 60, 94);
        }
        else
        {
            btnAuto.BackColor = on ? Color.FromArgb(254, 215, 215) : Color.FromArgb(224, 240, 255);
            btnAuto.ForeColor = on ? Color.FromArgb(153, 27, 27) : Color.FromArgb(12, 62, 130);
            btnAuto.FlatAppearance.BorderColor = on ? Color.FromArgb(248, 150, 150) : Color.FromArgb(140, 185, 240);
            btnAuto.FlatAppearance.MouseOverBackColor = Color.Empty;
        }
    }

    // 统一权威停止入口：确保任何原因停止时都还原输入法、还原剪贴板、复位全部状态
    void StopActiveJoin(string toastMsg, string logReason)
    {
        bool wasTyping = typingOn;
        Interlocked.Increment(ref slotWatchGen);
        slotWatchOn = false;
        slotWatchSawConfirmFail = false;
        slotWatchCooldownExtended = false;
        slotWatchEndOcrChecks = 0;
        slotWatchOcrBlockedReason = "";
        Interlocked.Exchange(ref slotWatchInFlight, 0);
        Interlocked.Exchange(ref slotWatchClaimed, 0);
        slotWatchCooldownUntilTicks = 0;

        ocrHoldSend = false;
        ocrLoadingHits = 0;
        autoOn = false;
        typingOn = false;
        currentTargetAddr = "";

        if (wasTyping)
        {
            if (savedLayout != IntPtr.Zero || savedTempLayout != IntPtr.Zero)
            {
                IntPtr gameBack = Native.FindGameWindow();
                Native.RestoreLayout(gameBack, savedLayout, savedTempLayout);
                if (gameBack != IntPtr.Zero && savedLayout != IntPtr.Zero)
                    Native.Log("ime: restored");
                savedLayout = IntPtr.Zero;
                savedTempLayout = IntPtr.Zero;
            }
            RestoreClipboardAfterStop();
        }

        RefreshActiveTargetRowHighlight();
        UpdateJoinHint();
        UpdateStartButton();
        if (!string.IsNullOrEmpty(logReason)) Native.Log(logReason);
        if (!string.IsNullOrEmpty(toastMsg)) toast.ShowText(toastMsg);
        RefreshUi(true);
    }

    // 停止挤服后收尾：剪贴板里如果还是我们写的 connect，就还原成玩家原来的内容（没有就清空）
    void RestoreClipboardAfterStop()
    {
        try
        {
            string cur = "";
            try { if (Clipboard.ContainsText()) cur = Clipboard.GetText(); } catch { }
            bool ours = cur != null && cur.StartsWith("connect ", StringComparison.OrdinalIgnoreCase) && cur.Length < 120;
            if (!ours)
            {
                // 玩家自己复制了新内容，不动它
                return;
            }
            if (!string.IsNullOrEmpty(savedClipboardText))
            {
                if (TrySetClipboardText(savedClipboardText)) Native.Log("clipboard: restored original");
                else { try { Clipboard.Clear(); } catch { } }
            }
            else
            {
                try { Clipboard.Clear(); Native.Log("clipboard: cleared connect residue"); } catch { }
            }
            savedClipboardText = null;
        }
        catch (Exception ex) { Native.Log("clipboard restore EX: " + ex.Message); }
    }

    void ToggleStart()
    {
        if (autoOn || typingOn)
        {
            StopActiveJoin(slotWatchOn ? "已停止自动进服" : "已停止古法挤服", "stop: user toggle");
            return;
        }

        int m = JoinModeIdx;
        tapOcrFail = 0;
        tapOcrAt = DateTime.MinValue;
        lastEnter = DateTime.MinValue;

        if (m == 0)
        {
            typingOn = false;
            slotWatchOn = false;
            autoOn = true;
            currentTargetAddr = "";
            UpdateStartButton();
            toast.ShowText("已开启连按回车：请保持游戏在前台并保留满员弹窗，按 " + KeyName(2) + " 可随时停止");
            Native.Log("start: mode=tap");
            RefreshUi(true);
            return;
        }

        if (!BuildTargets(m, false)) return;

        if (m == 3)
        {
            Interlocked.Increment(ref slotWatchGen);
            Interlocked.Exchange(ref slotWatchInFlight, 0);
            Interlocked.Exchange(ref slotWatchClaimed, 0);
            slotWatchStartedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            slotWatchNextPollTicks = 0;
            slotWatchCooldownUntilTicks = 0;
            slotWatchCooldownUiTicks = 0;
            slotWatchRounds = 0;
            slotWatchOkCount = 0;
            slotWatchFailCount = 0;
            slotWatchLastEvent = "";
            slotWatchSawConfirmFail = false;
            slotWatchCooldownExtended = false;
            slotWatchEndOcrChecks = 0;
            slotWatchOcrBlockedReason = "";
            typingOn = false;
            slotWatchOn = true;
            autoOn = true;
            currentTargetAddr = "";
            savedClipboardText = null;

            RefreshActiveTargetRowHighlight();
            UpdateJoinHint();
            UpdateStartButton();
            toast.ShowText("已开启自动进服：后台监测 " + targets.Count + " 个服（满员不发连接，有空位即走 Steam 进服）");
            RefreshUi(true);
            TickSlotWatch();
            return;
        }

        savedClipboardText = null;
        try
        {
            if (Clipboard.ContainsText())
            {
                string curClip = Clipboard.GetText();
                if (!string.IsNullOrEmpty(curClip) && !curClip.StartsWith("connect ", StringComparison.OrdinalIgnoreCase))
                    savedClipboardText = curClip;
            }
        }
        catch { }

        typingOn = true;
        autoOn = true;
        multiIdx = 0;
        currentTargetAddr = targets[0];
        timerResolvedAutoAddr = currentTargetAddr;
        if (timerAutoSync && IsTimerAutoFollowMode()) SyncTimerFromServerStatus(true);

        IntPtr gw = Native.FindGameWindow();
        if (gw != IntPtr.Zero)
        {
            if (Native.GetForegroundWindow() != gw)
            {
                try
                {
                    if (Native.IsIconic(gw)) Native.ShowWindow(gw, 9);
                    else Native.ShowWindow(gw, 5);
                    Native.SetForegroundWindow(gw);
                }
                catch { }
            }
            savedLayout = Native.SwitchToEnglish(gw, out savedTempLayout);
            Native.Log("ime: switched to english, old=" + savedLayout.ToInt64());
        }
        else
        {
            Native.Log("paste: game window not found at start");
        }

        RefreshActiveTargetRowHighlight();
        UpdateStartButton();
        string what = (targets.Count > 1)
            ? ("正在轮询 " + targets.Count + " 个服")
            : ("正在挤 " + targets[0]);
        toast.ShowText("已开启（打开游戏控制台 ~ 即可自动粘贴），" + what);
        RefreshUi(true);
    }

    int IntervalMs
    {
        get
        {
            if (cmbSpeed == null) return 200;
            switch (cmbSpeed.SelectedIndex)
            {
                case 0: return 100;
                case 1: return 200;
                case 2: return 300;
                case 3: return 500;
                default: return 900;
            }
        }
    }

    // ===== 自动进服（满员零发包防 30s 冷却 + 并行 A2S 查空位 + VIP=8 预留位过滤 + Steam 后台直连）=====
    internal const int VIP_RESERVED_SLOTS = 8;

    internal static int SlotMinFreeForVip(bool hasVip)
    {
        return hasVip ? 1 : (VIP_RESERVED_SLOTS + 1);
    }

    internal static int SlotPollMsFromIndex(int idx)
    {
        switch (idx)
        {
            case 0: return 1000;
            case 1: return 2000;
            case 2: return 3000;
            case 3: return 500;
            default: return 1000;
        }
    }

    internal static bool IsSlotAvailable(int players, int maxPlayers, int minFreeSlots)
    {
        if (maxPlayers <= 0 || players < 0 || players > maxPlayers) return false;
        int need = (minFreeSlots < 1) ? 1 : minFreeSlots;
        return (maxPlayers - players) >= need;
    }

    internal static string BuildSteamGmodConnectUri(string addr)
    {
        if (string.IsNullOrWhiteSpace(addr)) return "";
        string raw = addr.Trim();
        if (raw.IndexOfAny(new char[] { ' ', '\t', '\r', '\n', '"', '\'', '\\', '/', '?', '#', '&' }) >= 0)
            return "";

        string target = "";
        if (raw.StartsWith("[", StringComparison.Ordinal))
        {
            int close = raw.IndexOf(']');
            if (close <= 1) return "";
            string ipStr = raw.Substring(1, close - 1);
            IPAddress ip6;
            if (!IPAddress.TryParse(ipStr, out ip6) || ip6.AddressFamily != AddressFamily.InterNetworkV6)
                return "";
            int port = 27015;
            if (close + 1 < raw.Length)
            {
                if (raw[close + 1] != ':') return "";
                string pt = raw.Substring(close + 2);
                if (!int.TryParse(pt, out port) || port <= 0 || port > 65535) return "";
            }
            target = "[" + ip6.ToString() + "]:" + port;
        }
        else
        {
            string h;
            int p;
            if (!ParseHostPort(raw, out h, out p)) return "";
            if (h.StartsWith(".", StringComparison.Ordinal) || h.EndsWith(".", StringComparison.Ordinal)
                || h.IndexOf("..", StringComparison.Ordinal) >= 0)
                return "";
            target = h + ":" + p;
        }
        return "steam://rungame/4000/76561202255233023/" + Uri.EscapeDataString("+connect " + target);
    }

    int SlotWatchCooldownRemainSec()
    {
        if (slotWatchCooldownUntilTicks <= 0) return 0;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (now >= slotWatchCooldownUntilTicks) return 0;
        return (int)Math.Ceiling((double)(slotWatchCooldownUntilTicks - now) / System.Diagnostics.Stopwatch.Frequency);
    }

    void TickSlotWatch()
    {
        if (!autoOn || !slotWatchOn) return;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        long freq = System.Diagnostics.Stopwatch.Frequency;

        if (slotWatchCooldownUntilTicks > 0)
        {
            if (now >= slotWatchCooldownUntilTicks)
            {
                if (ocrHoldSend)
                {
                    if (!slotWatchCooldownExtended)
                    {
                        slotWatchCooldownExtended = true;
                        slotWatchCooldownUntilTicks = now + 20L * freq;
                        slotWatchCooldownUiTicks = now + freq;
                        slotWatchLastEvent = "检测到正在加载/连接，延迟确认中…";
                        Native.Log("slotwatch: holding cooldown +20s during load/connect (scene=" + lastOcrScene + ")");
                        UpdateJoinHint();
                        RefreshUi(true);
                        return;
                    }
                    StopActiveJoin("检测到游戏仍在连接/加载，为防误踢已停止续蹲", "slotwatch: still loading after cooldown extension -> stop");
                    return;
                }
                if (!slotWatchSawConfirmFail && !string.IsNullOrEmpty(slotWatchOcrBlockedReason))
                {
                    StopActiveJoin(slotWatchOcrBlockedReason + "，为防误踢已停止续蹲（未进服请恢复游戏窗口后重试）",
                        "slotwatch: stopped safely at cooldown end (" + slotWatchOcrBlockedReason + ")");
                    return;
                }
                if (slotWatchEndOcrChecks < 2)
                {
                    if (!slotWatchCooldownExtended)
                    {
                        slotWatchCooldownExtended = true;
                        slotWatchCooldownUntilTicks = now + 5L * freq;
                        slotWatchCooldownUiTicks = now + freq;
                        slotWatchLastEvent = "冷却结束前最终识屏确认中 (" + slotWatchEndOcrChecks + "/2)…";
                        Native.Log("slotwatch: waiting for 2 end-of-cooldown OCR checks (" + slotWatchEndOcrChecks + "/2)");
                        UpdateJoinHint();
                        RefreshUi(true);
                        return;
                    }
                    // 即使超 5 秒兜底，若连最后一次有效检查都没做完且未确认失败，宁可停下也不误踢
                    if (!slotWatchSawConfirmFail)
                    {
                        StopActiveJoin("冷却末期识屏未确认已弹回，为防误踢已停止续蹲", "slotwatch: end-of-cooldown OCR incomplete -> stop safely");
                        return;
                    }
                }

                slotWatchCooldownUntilTicks = 0;
                slotWatchCooldownExtended = false;
                slotWatchEndOcrChecks = 0;
                slotWatchSawConfirmFail = false;
                slotWatchOcrBlockedReason = "";
                currentTargetAddr = "";
                Interlocked.Exchange(ref slotWatchClaimed, 0);
                slotWatchNextPollTicks = 0;
                slotWatchLastEvent = "冷却结束，恢复监听";
                Native.Log("slotwatch: cooldown finished, resume polling");
                RefreshActiveTargetRowHighlight();
                UpdateJoinHint();
                RefreshUi(true);
            }
            else if (now >= slotWatchCooldownUiTicks)
            {
                slotWatchCooldownUiTicks = now + freq;
                UpdateJoinHint();
                RefreshUi(true);
            }
            return;
        }

        if (now >= slotWatchCooldownUiTicks)
        {
            slotWatchCooldownUiTicks = now + freq;
            UpdateJoinHint();
        }

        if (Interlocked.CompareExchange(ref slotWatchInFlight, 0, 0) == 0 && now >= slotWatchNextPollTicks)
        {
            StartSlotWatchRound();
        }
    }

    void StartSlotWatchRound()
    {
        if (!autoOn || !slotWatchOn || isClosing) return;
        if (targets == null || targets.Count == 0)
        {
            StopActiveJoin("目标服务器已全部取消，空位蹲服已停止", "slotwatch: targets empty");
            return;
        }

        string[] snap = targets.ToArray();
        int myGen = Interlocked.CompareExchange(ref slotWatchGen, 0, 0);
        int minFree = SlotMinFreeForVip(slotHasVip == 1);
        int pollMs = SlotPollMsFromIndex(slotPollIdx);
        long freq = System.Diagnostics.Stopwatch.Frequency;

        slotWatchRounds++;
        slotWatchNextPollTicks = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(pollMs * (freq / 1000.0));
        Interlocked.Exchange(ref slotWatchInFlight, snap.Length);

        for (int i = 0; i < snap.Length; i++)
        {
            string addr = snap[i];
            string host;
            int port;
            if (!ParseHostPort(addr, out host, out port))
            {
                Interlocked.Decrement(ref slotWatchInFlight);
                continue;
            }

            string alias = "";
            for (int k = 0; k < favList.Length; k++)
            {
                if (string.Equals(AddrOf(favList[k]), addr, StringComparison.OrdinalIgnoreCase))
                {
                    string[] ps = favList[k].Split('|');
                    if (ps.Length > 1) alias = ps[1].Trim();
                    break;
                }
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                string srvName = "", mapName = "";
                int pingMs = -1, players = 0, maxPlayers = 0;
                bool ok = false;
                try
                {
                    ok = A2SQuery(host, port, 1600, out srvName, out mapName, out pingMs, out players, out maxPlayers);
                }
                catch { ok = false; }
                finally
                {
                    Interlocked.Decrement(ref slotWatchInFlight);
                }

                SafeBeginInvoke(delegate
                {
                    if (isClosing || IsDisposed || !autoOn || !slotWatchOn) return;
                    if (myGen != Interlocked.CompareExchange(ref slotWatchGen, 0, 0)) return;

                    if (ok) slotWatchOkCount++;
                    else slotWatchFailCount++;

                    int fi = -1;
                    for (int k = 0; k < favList.Length; k++)
                    {
                        if (string.Equals(AddrOf(favList[k]), addr, StringComparison.OrdinalIgnoreCase))
                        {
                            fi = k;
                            break;
                        }
                    }
                    if (fi >= 0 && fi < favCount.Length)
                    {
                        favCount[fi] = ok ? players : -1;
                        favMax[fi] = ok ? maxPlayers : 0;
                        if (fi < favMap.Length) favMap[fi] = ok ? (mapName ?? "") : "";
                        if (fi < favPing.Length) favPing[fi] = ok ? pingMs : -1;
                        if (ok && fi < favName.Length && !string.IsNullOrEmpty(srvName)) favName[fi] = srvName;
                        if (ok && CacheSrvName(fi, srvName)) SaveFavs();
                        UpdateSrvRow(fi);
                    }

                    if (ok && IsSlotAvailable(players, maxPlayers, minFree) && slotWatchCooldownUntilTicks <= 0)
                    {
                        if (Interlocked.CompareExchange(ref slotWatchClaimed, 1, 0) == 0)
                        {
                            ExecuteSlotTrigger(addr, alias, players, maxPlayers);
                            return;
                        }
                    }

                    if (Interlocked.CompareExchange(ref slotWatchInFlight, 0, 0) == 0)
                    {
                        UpdateJoinHint();
                    }
                });
            });
        }
    }

    void ExecuteSlotTrigger(string addr, string alias, int players, int maxPlayers)
    {
        string label = string.IsNullOrEmpty(alias) ? addr : (alias + " (" + addr + ")");
        currentTargetAddr = addr;
        timerResolvedAutoAddr = addr;
        if (timerAutoSync && IsTimerAutoFollowMode()) SyncTimerFromServerStatus(true);
        RefreshActiveTargetRowHighlight();
        try { System.Media.SystemSounds.Asterisk.Play(); } catch { }

        bool launched = false;
        string uri = BuildSteamGmodConnectUri(addr);
        if (!string.IsNullOrEmpty(uri))
        {
            try
            {
                using (var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true })) { }
                launched = true;
                Native.Log("slotwatch steam connect -> " + addr + " (" + players + "/" + maxPlayers + ")");
            }
            catch (Exception ex)
            {
                Native.Log("slotwatch steam connect EX: " + ex.Message);
                slotWatchLastEvent = "Steam 拉起失败：" + ex.Message;
                toast.ShowText("无法唤起 Steam 进服：" + ex.Message);
            }
        }

        if (!launched)
        {
            Interlocked.Exchange(ref slotWatchClaimed, 0);
            currentTargetAddr = "";
            RefreshActiveTargetRowHighlight();
            UpdateJoinHint();
            return;
        }

        string hitSummary = label + " " + players + "/" + maxPlayers + " [Steam]";
        slotWatchLastEvent = "已触发 " + hitSummary;

        if (slotAfterMode == 0)
        {
            StopActiveJoin("发现空位，已发起进服：" + hitSummary, "slotwatch: triggered once -> " + addr);
        }
        else
        {
            slotWatchCooldownUntilTicks = System.Diagnostics.Stopwatch.GetTimestamp() + 35L * System.Diagnostics.Stopwatch.Frequency;
            slotWatchCooldownUiTicks = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency;
            slotWatchCooldownExtended = false;
            slotWatchEndOcrChecks = 0;
            slotWatchSawConfirmFail = false;
            slotWatchOcrBlockedReason = "";
            tapOcrAt = DateTime.Now;
            ocrLoadingHits = 0;
            ocrHoldSend = false;
            Native.Log("slotwatch: triggered + 35s cooldown -> " + addr);
            toast.ShowText("已触发进服：" + hitSummary + "（进入 35 秒防冷却保护）");
            UpdateJoinHint();
            RefreshUi(true);
        }
    }

    // ===== Windows 自带 OCR（后台非阻塞 + 引擎缓存 + 无竞态 TaskCompletionSource 等待 + 零 PNG 直传）=====
    static T WaitOp<T>(Windows.Foundation.IAsyncOperation<T> op, int timeoutMs)
    {
        if (op == null) return default(T);
        var tcs = new TaskCompletionSource<T>();
        op.Completed = delegate(Windows.Foundation.IAsyncOperation<T> o, Windows.Foundation.AsyncStatus s)
        {
            try
            {
                if (s == Windows.Foundation.AsyncStatus.Completed)
                {
                    T r = o.GetResults();
                    if (!tcs.TrySetResult(r))
                    {
                        var disp = r as IDisposable;
                        if (disp != null) { try { disp.Dispose(); } catch { } }
                    }
                }
                else
                {
                    tcs.TrySetResult(default(T));
                }
            }
            catch (Exception ex)
            {
                Native.LogWarn("WaitOp", ex);
                tcs.TrySetResult(default(T));
            }
        };
        try
        {
            if (!tcs.Task.Wait(timeoutMs))
            {
                tcs.TrySetCanceled();
                try { op.Cancel(); } catch { }
                return default(T);
            }
            return tcs.Task.Result;
        }
        catch (Exception ex)
        {
            Native.LogWarn("WaitOpWait", ex);
            return default(T);
        }
    }

    // 位图 → WinRT SoftwareBitmap（LockBits + IMemoryBufferByteAccess 零 PNG、零托管数组直接写入原生缓冲区）
    internal static SoftwareBitmap CreateSoftwareBitmapFromBitmap(Bitmap bmp, int scale)
    {
        if (bmp == null) return null;
        int w = bmp.Width;
        int h = bmp.Height;
        if (w <= 0 || h <= 0) return null;

        Bitmap scaledOwned = null;
        Bitmap target = bmp;
        try
        {
            int nw = w, nh = h;
            if (scale > 1)
            {
                nw = Math.Max(1, w * scale);
                nh = Math.Max(1, h * nw / w);
                scaledOwned = new Bitmap(nw, nh, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(scaledOwned))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.DrawImage(bmp, 0, 0, nw, nh);
                }
                target = scaledOwned;
            }

            SoftwareBitmap sb = new SoftwareBitmap(BitmapPixelFormat.Bgra8, nw, nh, BitmapAlphaMode.Ignore);
            try
            {
                using (BitmapBuffer buffer = sb.LockBuffer(BitmapBufferAccessMode.Write))
                using (Windows.Foundation.IMemoryBufferReference memRef = buffer.CreateReference())
                {
                    BitmapPlaneDescription desc = buffer.GetPlaneDescription(0);
                    IntPtr dstPtr;
                    uint cap;
                    ((IMemoryBufferByteAccess)memRef).GetBuffer(out dstPtr, out cap);

                    int rowBytes = nw * 4;
                    if (dstPtr == IntPtr.Zero || desc.StartIndex < 0 || desc.Stride < rowBytes
                        || (long)desc.StartIndex + (long)(nh - 1) * desc.Stride + rowBytes > (long)cap)
                    {
                        throw new InvalidOperationException("SoftwareBitmap buffer out of range");
                    }

                    var rect = new Rectangle(0, 0, nw, nh);
                    BitmapData bd = target.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        if (bd.Stride == rowBytes && desc.Stride == rowBytes && desc.StartIndex == 0)
                        {
                            Native.CopyMemory(dstPtr, bd.Scan0, new UIntPtr((ulong)((long)rowBytes * nh)));
                        }
                        else
                        {
                            for (int y = 0; y < nh; y++)
                            {
                                IntPtr srcRow = new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride);
                                IntPtr dstRow = new IntPtr(dstPtr.ToInt64() + desc.StartIndex + (long)y * desc.Stride);
                                Native.CopyMemory(dstRow, srcRow, new UIntPtr((ulong)rowBytes));
                            }
                        }
                    }
                    finally
                    {
                        target.UnlockBits(bd);
                    }
                }
                return sb;
            }
            catch
            {
                try { sb.Dispose(); } catch { }
                throw;
            }
        }
        finally
        {
            if (scaledOwned != null) { try { scaledOwned.Dispose(); } catch { } }
        }
    }

    // 位图 → OCR 文本（scale>1 时放大，小字更易识别）
    string OcrBitmapText(Bitmap bmp, int scale)
    {
        if (bmp == null) return null;
        if (!ocrEngineInitTried)
        {
            ocrEngineInitTried = true;
            try { cachedOcrEngine = OcrEngine.TryCreateFromUserProfileLanguages(); }
            catch (Exception ex) { cachedOcrEngine = null; Native.LogWarn("OcrInit", ex); }
        }
        if (cachedOcrEngine == null) return null;

        using (var sb = CreateSoftwareBitmapFromBitmap(bmp, scale))
        {
            if (sb == null) return null;
            var res = WaitOp(cachedOcrEngine.RecognizeAsync(sb), 3000);
            if (res == null) return null;

            var sbText = new StringBuilder();
            foreach (var line in res.Lines) { sbText.Append(line.Text); sbText.Append('\n'); }
            return sbText.ToString();
        }
    }

    internal static string ClassifyOcrText(string text)
    {
        // OCR 结果里中文字之间常带空格（"服 务 器 列 表"），先去掉空白再匹配
        string flat = Regex.Replace(text ?? "", "\\s+", "");

        // ⓪ 主菜单（开始新游戏/寻找多人游戏/插件/副本/存档/回放/选项/退出）
        //    满员被踢回来就是这个画面，绝对不能当成"已进服"
        if (flat.IndexOf("开始新游戏", StringComparison.Ordinal) >= 0
            || flat.IndexOf("寻找多人游戏", StringComparison.Ordinal) >= 0
            || flat.IndexOf("寻找服务器", StringComparison.Ordinal) >= 0
            || flat.IndexOf("开始游戏", StringComparison.Ordinal) >= 0
            || flat.IndexOf("创意工坊", StringComparison.Ordinal) >= 0)
            return "menu";

        // ① 服务器列表 / 收藏夹：只要还看得见列表页，就绝不算"进服"。
        //    挤服时屏上同时有列表 + 控制台，这一条是防误判的第一道闸。
        if (flat.IndexOf("服务器列表", StringComparison.Ordinal) >= 0
            || flat.IndexOf("当服务器有空位", StringComparison.Ordinal) >= 0
            || flat.IndexOf("加入游戏", StringComparison.Ordinal) >= 0
            || flat.IndexOf("服务器名称", StringComparison.Ordinal) >= 0
            || flat.IndexOf("收藏夹", StringComparison.Ordinal) >= 0
            || flat.IndexOf("历史记录", StringComparison.Ordinal) >= 0)
            return "list";

        // ② 强进服信号：加载画面上的"加载插件/加载地图"（容忍单字 OCR 误识如"加载届件中"）。
        //    这两句只在读条时出现，控制台日志里没有，所以放在控制台判断之前。
        if (flat.IndexOf("加载插件", StringComparison.Ordinal) >= 0
            || flat.IndexOf("加载地图", StringComparison.Ordinal) >= 0
            || flat.IndexOf("正在加载插件", StringComparison.Ordinal) >= 0
            || flat.IndexOf("正在加载地图", StringComparison.Ordinal) >= 0
            || (flat.IndexOf("加载", StringComparison.Ordinal) >= 0 && flat.IndexOf("件中", StringComparison.Ordinal) >= 0)
            || (flat.IndexOf("在加载", StringComparison.Ordinal) >= 0 && flat.IndexOf("site19", StringComparison.OrdinalIgnoreCase) >= 0))
            return "loading_plugin";

        // ③ 满员/断连弹窗：明确说明被服务器拒连，可安全结束冷却后继续蹲位
        if (flat.IndexOf("CONNREJECT", StringComparison.OrdinalIgnoreCase) >= 0
            || flat.IndexOf("Disconnected", StringComparison.OrdinalIgnoreCase) >= 0
            || flat.IndexOf("人数已满", StringComparison.Ordinal) >= 0
            || flat.IndexOf("服务器已满", StringComparison.Ordinal) >= 0
            || flat.IndexOf("Serverisfull", StringComparison.OrdinalIgnoreCase) >= 0)
            return "modal_full";

        // ④ 控制台日志
        if (flat.IndexOf("Connectingto", StringComparison.OrdinalIgnoreCase) >= 0
            || flat.IndexOf("Attemptedtoprecache", StringComparison.OrdinalIgnoreCase) >= 0
            || flat.IndexOf("WorkshopID", StringComparison.OrdinalIgnoreCase) >= 0)
            return "console";

        // ⑤ 弱信号：只有读条界面才有的词，同样排除控制台干扰
        if (flat.IndexOf("加载中", StringComparison.Ordinal) >= 0
            || flat.IndexOf("正在加载", StringComparison.Ordinal) >= 0
            || flat.IndexOf("Loadingmap", StringComparison.OrdinalIgnoreCase) >= 0
            || flat.IndexOf("Loadingaddons", StringComparison.OrdinalIgnoreCase) >= 0
            || flat.IndexOf("Sendingclientinfo", StringComparison.OrdinalIgnoreCase) >= 0)
            return "loading";

        if (flat.IndexOf("连接服务器", StringComparison.Ordinal) >= 0
            || flat.IndexOf("Connecting", StringComparison.OrdinalIgnoreCase) >= 0)
            return "connecting";

        if (flat.Length < 8) return "blank";
        return "other";
    }

    string OcrCroppedRegion(Bitmap fullBmp, double xFrac, double yFrac, double wFrac, double hFrac, int scale)
    {
        if (fullBmp == null) return null;
        try
        {
            int w = fullBmp.Width, h = fullBmp.Height;
            int bx = Math.Max(0, Math.Min(w - 1, (int)(w * xFrac)));
            int by = Math.Max(0, Math.Min(h - 1, (int)(h * yFrac)));
            int bw = Math.Max(1, Math.Min(w - bx, (int)(w * wFrac)));
            int bh = Math.Max(1, Math.Min(h - by, (int)(h * hFrac)));
            if (bw < 60 || bh < 40) return null;
            using (var sub = fullBmp.Clone(new Rectangle(bx, by, bw, bh), fullBmp.PixelFormat))
                return OcrBitmapText(sub, scale);
        }
        catch (Exception ex) { Native.LogWarn("OcrCroppedRegion", ex); return null; }
    }

    string lastOcrRaw = "";          // 最近一次 OCR 原文（RX_OCR_DUMP=1 时写日志）
    string lastOcrRawScene = "";

    string OcrScene()
    {
        IntPtr gw = Native.FindGameWindow();
        if (gw == IntPtr.Zero) return "nogame";

        string capMethod;
        using (Bitmap fullBmp = Native.CaptureWindowBitmap(gw, out capMethod))
        {
            if (capMethod != lastOcrCapMethod)
            {
                lastOcrCapMethod = capMethod;
                Native.Log("ocr capture=" + capMethod
                    + (fullBmp != null ? (" (" + fullBmp.Width + "x" + fullBmp.Height + ")") : ""));
            }
            if (fullBmp == null)
            {
                if (capMethod == "minimized") return "minimized";
                if (capMethod == "pw_blank" || capMethod == "pw_fail") return "occluded_blank";
                return "fail";
            }

            // 以前统一缩到 1280 宽，1080p 下左侧那行灰字会被缩糊
            int scale = fullBmp.Width >= 1280 ? 1 : 1280 / Math.Max(1, fullBmp.Width);
            string text = OcrBitmapText(fullBmp, Math.Max(1, scale));
            if (text == null) return "fail";
            lastOcrRaw = text;

            string scene = ClassifyOcrText(text);
            if (scene != "blank" && scene != "other" && scene != "connecting") return scene;

            // 读条界面左侧那行「正在加载插件中…」字小又灰，单独裁左中条带放大 3 倍再认
            string band = OcrCroppedRegion(fullBmp, 0.02, 0.32, 0.46, 0.22, 3);
            if (!string.IsNullOrEmpty(band))
            {
                string bs = ClassifyOcrText(band);
                if (bs == "loading_plugin" || bs == "loading")
                {
                    lastOcrRaw = band;
                    return bs;
                }
            }

            // 中央「Disconnected by SRC_CONREJECT / 服务器已满」小弹窗单独裁 2 倍放大识别
            string mid = OcrCroppedRegion(fullBmp, 0.22, 0.28, 0.56, 0.44, 2);
            if (!string.IsNullOrEmpty(mid))
            {
                string ms = ClassifyOcrText(mid);
                if (ms == "modal_full" || ms == "menu")
                {
                    lastOcrRaw = mid;
                    return ms;
                }
            }
            return scene;
        }
    }

    void TriggerOcrCheckAsync()
    {
        if (Interlocked.CompareExchange(ref ocrBusy, 1, 0) != 0) return;
        tapOcrAt = DateTime.Now;
        Task.Run(delegate
        {
            string scene = "fail";
            try { scene = OcrScene(); }
            catch (Exception ex) { Native.LogWarn("OcrScene", ex); scene = "fail"; }
            finally { Interlocked.Exchange(ref ocrBusy, 0); }

            SafeBeginInvoke(delegate
            {
                if (!autoOn) return;
                if (scene != lastOcrScene) { lastOcrScene = scene; Native.Log("enter-mode: ocr scene=" + scene); }
                if (scene != lastOcrRawScene)
                {
                    lastOcrRawScene = scene;
                    string dump = (lastOcrRaw ?? "").Replace("\r", " ").Replace("\n", " | ");
                    if (dump.Length > 300) dump = dump.Substring(0, 300);
                    Native.Log("ocr dump [" + scene + "] " + dump);
                }
                if (slotWatchOn && slotWatchCooldownUntilTicks > 0 && SlotWatchCooldownRemainSec() <= 6)
                    slotWatchEndOcrChecks++;

                if (scene == "loading_plugin")
                {
                    if (slotWatchOn)
                    {
                        ocrLoadingHits = 0;
                        ocrHoldSend = true;
                        slotWatchOcrBlockedReason = "";
                        StopActiveJoin("已进服（加载插件画面），已自动停止", "slotwatch: ocr 加载插件 x1 -> joined, stop");
                        return;
                    }
                    // 古法挤服：连续两帧读到才认进服；第一帧就先停止发 Enter，避免误踢。
                    ocrLoadingHits++;
                    ocrHoldSend = true;
                    slotWatchOcrBlockedReason = "";
                    Native.Log("enter-mode: ocr 加载插件 hit " + ocrLoadingHits + "/2 (暂停发送)");
                    if (ocrLoadingHits < 2) return;
                    ocrLoadingHits = 0;
                    StopActiveJoin("已进服（加载插件画面），已自动停止", "enter-mode: ocr 加载插件 x2 -> joined, stop");
                    return;
                }
                if (scene == "loading" || scene == "connecting")
                {
                    ocrLoadingHits = 0;
                    if (slotWatchOn)
                    {
                        ocrHoldSend = true;
                        slotWatchOcrBlockedReason = "";
                        slotWatchSawConfirmFail = false;
                        Native.Log("slotwatch: ocr hold cooldown (" + scene + ")");
                    }
                    else
                    {
                        // 弱信号（加载中/Loadingmap…）对暴力挤服不常驻，单帧不暂停
                        Native.Log("enter-mode: ocr weak loading ignored");
                        ocrHoldSend = false;
                    }
                    return;
                }
                ocrLoadingHits = 0;
                ocrHoldSend = false;

                if (slotWatchOn && (scene == "modal_full" || scene == "menu" || scene == "list"))
                {
                    slotWatchSawConfirmFail = true;
                    slotWatchOcrBlockedReason = "";
                }
                else if (slotWatchOn && scene == "minimized")
                {
                    slotWatchOcrBlockedReason = "GMod 已最小化，无法后台识屏确认";
                    return;
                }
                else if (slotWatchOn && scene == "occluded_blank")
                {
                    slotWatchOcrBlockedReason = "GMod 后台被遮挡时系统返回黑帧";
                    return;
                }

                // menu / list / console / modal_full / other 一律视为"还没进服"，什么都不做
                if (scene == "fail")
                {
                    tapOcrFail++;
                    Native.Log("enter-mode: ocr fail " + tapOcrFail + "/3");
                    if (tapOcrFail >= 3)
                    {
                        tapOcrFail = 0;
                        if (slotWatchOn)
                        {
                            StopActiveJoin("当前系统不支持后台识屏，为防误踢已停止续蹲", "slotwatch: ocr unavailable -> stop safely");
                            return;
                        }
                        if (chkOcr != null) chkOcr.Checked = false;
                        SaveSettings();
                        Native.Log("enter-mode: ocr disabled automatically");
                        toast.ShowText("当前系统不支持 OCR，已自动关闭进服识别（按 " + KeyName(2) + " 手动停）");
                    }
                }
                else tapOcrFail = 0;
            });
        });
    }
}
