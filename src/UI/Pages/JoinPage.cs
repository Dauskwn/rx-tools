using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    // 完整行集合的下标与查询数组一致。ListView 只承载排序、筛选后的视图。
    readonly List<ListViewItem> serverRows = new List<ListViewItem>();
    readonly HashSet<string> serverStars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    TextBox serverSearch;
    ComboBox serverFilter;
    Button btnJoinOptions, btnServerAdd;
    Label joinSummary;
    bool joinOptionsOpen, serverAddOpen = true;

    sealed class ServerView : BufferedListView
    {
        internal Action<string> StarClick;
        internal Func<string, bool> IsPinned;

        // 增强缩放下原生列表双缓冲会错行，直接绘制又会露出擦除后的空白帧。
        // 在同一个内存 DC 画完客户区再提交，表头仍由独立的原生子窗口绘制。
        BufferedGraphicsContext scaledBuffer;
        bool paintingList;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!DoubleBuffered) scaledBuffer = new BufferedGraphicsContext();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (scaledBuffer != null)
            {
                scaledBuffer.Dispose();
                scaledBuffer = null;
            }
            base.OnHandleDestroyed(e);
        }

        void PaintScaledList()
        {
            IntPtr hwnd = Handle;
            Native.PAINTSTRUCT ps;
            IntPtr dc = Native.BeginPaint(hwnd, out ps);
            try
            {
                if (dc == IntPtr.Zero || ps.rcPaint.R <= ps.rcPaint.L || ps.rcPaint.B <= ps.rcPaint.T) return;
                Rectangle area = ClientRectangle;
                if (area.Width <= 0 || area.Height <= 0) return;
                if (scaledBuffer.MaximumBuffer.Width < area.Width || scaledBuffer.MaximumBuffer.Height < area.Height)
                    scaledBuffer.MaximumBuffer = new Size(area.Width + 1, area.Height + 1);
                using (BufferedGraphics frame = scaledBuffer.Allocate(dc, area))
                {
                    frame.Graphics.Clear(BackColor);
                    IntPtr memory = frame.Graphics.GetHdc();
                    try
                    {
                        const int WM_PRINTCLIENT = 0x0318, PRF_CLIENT = 4;
                        Message print = Message.Create(hwnd, WM_PRINTCLIENT, memory, (IntPtr)PRF_CLIENT);
                        base.WndProc(ref print);
                    }
                    finally { frame.Graphics.ReleaseHdc(memory); }
                    frame.Render(dc);
                }
            }
            finally { Native.EndPaint(hwnd, ref ps); }
        }
        Rectangle StarBounds(Rectangle cell)
        {
            int offset = CheckBoxes ? 24 : 5;
            return new Rectangle(cell.Left + offset, cell.Top, Math.Max(0, Math.Min(24, Columns[0].Width - offset)), cell.Height);
        }

        protected override int DrawRowPrefix(Graphics g, ListViewItem item, Rectangle cell, int textLeft)
        {
            var hit = StarBounds(cell);
            if (hit.Width >= 16)
            {
                bool pinned = IsPinned((string)item.Tag);
                var icon = new Rectangle(hit.Left + (hit.Width - 16) / 2, hit.Top + (hit.Height - 16) / 2, 16, 16);
                Color outline = ThemePalette.Dark ? Color.FromArgb(135, 154, 179) : Color.FromArgb(151, 167, 187);
                UiIcons.Draw(g, NavIconKind.Star, icon, pinned ? ThemePalette.StarActive : outline, pinned);
            }
            return hit.Right + 3;
        }

        protected override string CellText(ListViewItem.ListViewSubItem item, int column, int width)
        {
            string name = item.Text ?? "";
            const string prefix = "[CN]Neo RXBreach ";
            if (column != 1 || !name.StartsWith(prefix + "mio", StringComparison.OrdinalIgnoreCase)) return name;
            // 不让重复前缀和群号挤掉服号、测试服名称或附属标记。底层仍保留全名。
            // 同宽列表采用一致的前缀，方便逐行比较服号。
            if (width < 200) name = name.Substring(prefix.Length);
            int group = name.IndexOf("Q群", StringComparison.OrdinalIgnoreCase);
            if (group > 0 && (width < 200 || TextRenderer.MeasureText(name, item.Font).Width > width))
                name = name.Substring(0, group).TrimEnd();
            return name;
        }

        protected override void WndProc(ref Message m)
        {
            if (scaledBuffer != null && m.Msg == 0x0014) { m.Result = (IntPtr)1; return; } // WM_ERASEBKGND
            // 原生热跟踪在鼠标消息内直接画单元格，绕过 WM_PAINT 的缓冲。
            // 本列表没有悬停样式，跳过正常绘制以外的直绘，保留提示、点击和嵌套的正常重绘。
            const int ReflectNotify = 0x204E, CustomDraw = -12, SkipDefault = 4;
            if (!paintingList && m.Msg == ReflectNotify && m.LParam != IntPtr.Zero
                && Marshal.ReadInt32(m.LParam, 2 * IntPtr.Size) == CustomDraw)
            {
                m.Result = (IntPtr)SkipDefault;
                return;
            }
            const int PaintMessage = 0x000F, PrintClient = 0x0318;
            if (m.Msg == PaintMessage || m.Msg == PrintClient)
            {
                bool previous = paintingList;
                paintingList = true;
                try
                {
                    if (scaledBuffer != null && m.Msg == PaintMessage && m.WParam == IntPtr.Zero) PaintScaledList();
                    else base.WndProc(ref m);
                }
                finally { paintingList = previous; }
                return;
            }
            if (m.Msg == 0x201 || m.Msg == 0x203)
            {
                int xy = (int)m.LParam;
                var pt = new Point((short)xy, (short)(xy >> 16));
                var hit = HitTest(pt);
                if (hit.Item != null && StarBounds(hit.Item.Bounds).Contains(pt))
                {
                    if (m.Msg == 0x201) StarClick((string)hit.Item.Tag);
                    return;
                }
                // 自绘框与原生 StateImage 的命中范围不同。普通左键只走一次切换，
                // 避免系统再切换选中项，或双击时把第一次勾选撤销。
                if (CheckBoxes && hit.Item != null && ModifierKeys == Keys.None)
                {
                    if (m.Msg == 0x201)
                    {
                        ListViewItem row = hit.Item;
                        Focus();
                        if (row.ListView != this) return;
                        if (!row.Selected || SelectedIndices.Count != 1)
                        {
                            SelectedItems.Clear();
                            row.Selected = true;
                        }
                        row.Focused = true;
                        row.Checked = !row.Checked;
                        if (row.ListView == this) Invalidate(row.Bounds);
                    }
                    return;
                }
            }
            base.WndProc(ref m);
        }
    }

    void ToggleServerStar(string addr)
    {
        if (string.IsNullOrEmpty(addr)) return;
        bool pinned = serverStars.Add(addr);
        if (!pinned) serverStars.Remove(addr);
        FilterServers();
        if (pinned)
            foreach (ListViewItem row in lvSrv.Items)
                if (string.Equals((string)row.Tag, addr, StringComparison.OrdinalIgnoreCase)) { row.EnsureVisible(); break; }
        lvSrv.Invalidate();
        SaveSettings();
    }
    string lastServerRefresh = "";

    void FilterServers()
    {
        if (lvSrv == null || serverFilter == null || suppressListCheck) return;
        string query = serverSearch.Text.Trim();
        int filter = serverFilter.SelectedIndex;
        var rows = new List<ListViewItem>();
        foreach (int i in ServerOrder())
        {
            var row = serverRows[i];
            if (filter == 5 && !IsLastRound((string)row.Tag)) continue;
            if (filter == 4 && HoldLastRound((string)row.Tag)) continue;
            if (filter == 1 && !row.Checked || filter == 2 && !serverStars.Contains((string)row.Tag)) continue;
            if (filter == 3 || filter == 4)
                if (!JoinSession.IsSlotAvailable(favCount[i], favMax[i], filter == 3 ? 1 : JoinSession.SlotMinFreeForVip(slotHasVip == 1))) continue;
            if (query.Length > 0 && (favList[i] + " " + favName[i] + " " + favMap[i]).IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
            rows.Add(row);
        }
        bool changed = rows.Count != lvSrv.Items.Count;
        for (int i = 0; !changed && i < rows.Count; i++) changed = rows[i] != lvSrv.Items[i];
        if (changed)
        {
            var selected = new HashSet<ListViewItem>();
            foreach (ListViewItem it in lvSrv.SelectedItems) selected.Add(it);
            var top = lvSrv.IsHandleCreated ? lvSrv.TopItem : null;
            if (top != null && top.Index == 0) top = null;
            var focus = lvSrv.FocusedItem;
            suppressListCheck = true;
            lvSrv.BeginUpdate();
            try
            {
                lvSrv.Items.Clear();
                foreach (var row in rows) row.Selected = selected.Contains(row);
                lvSrv.Items.AddRange(rows.ToArray());
            }
            finally { lvSrv.EndUpdate(); suppressListCheck = false; }
            if (focus != null && focus.ListView == lvSrv) focus.Focused = true;
            if (top != null && top.ListView == lvSrv) lvSrv.TopItem = top;
            if (JoinModeIdx == 1 && selected.Count != 0 && lvSrv.SelectedIndices.Count == 0 && joinSession.Active)
                StopActiveJoin("筛选隐藏了单服目标，已停止重连", "stop: filtered single target");
        }
        UpdateJoinHint();
    }

    void BuildServerTools(Panel page)
    {
        btnJoinOptions = new Button();
        btnJoinOptions.Click += delegate { joinOptionsOpen = !joinOptionsOpen; LayoutJoin(); };
        joinSummary = new Label { AutoEllipsis = true, ForeColor = ThemePalette.TextSecondary };
        btnServerAdd = new ToolActionButton();
        btnServerAdd.Click += delegate
        {
            serverAddOpen = !serverAddOpen;
            SaveSettings();
            LayoutJoin();
            UpdateJoinHint();
            if (txtNewIp.Visible) txtNewIp.Focus();
        };
        serverSearch = new TextBox();
        serverSearch.HandleCreated += delegate { Native.SetCueBanner(serverSearch.Handle, "搜索名称、地图或地址"); };
        serverFilter = new ThemedComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        serverFilter.Items.AddRange(new object[] { "全部服务器", "已勾选", "星标置顶", "有空位", "符合进服条件", "最后一局" });
        serverFilter.SelectedIndex = 0;
        serverFilter.SelectedIndexChanged += delegate { FilterServers(); };
        serverSearch.TextChanged += delegate { FilterServers(); };
        serverSearch.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { serverSearch.Clear(); serverFilter.SelectedIndex = 0; e.SuppressKeyPress = true; }
        };
        btnJoinAlerts = new Button { Text = "提醒与等待…" };
        btnJoinAlerts.Click += delegate { ShowJoinAlerts(); };
        page.Controls.AddRange(new Control[] { btnJoinAlerts, btnJoinOptions, joinSummary, btnServerAdd, serverSearch, serverFilter });
    }

    Panel CreateJoinPanel(Control page, int topY)
    {
        // ================= 挤服面板 =================
        var pJoin = new Panel();
        pJoin.SetBounds(8, topY, page.ClientSize.Width - 16, page.ClientSize.Height - topY - 8);
        pJoin.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        page.Controls.Add(pJoin);

        btnAuto = new ToolActionButton();
        btnAuto.Text = "▶ 开始自动进服 (" + KeyName(2) + ")";
        btnAuto.Font = TrackFont("Microsoft YaHei UI", 10f, FontStyle.Bold);
        btnAuto.BackColor = Color.FromArgb(224, 240, 255);
        btnAuto.ForeColor = Color.FromArgb(12, 62, 130);
        btnAuto.FlatStyle = FlatStyle.Flat;
        btnAuto.FlatAppearance.BorderColor = Color.FromArgb(140, 185, 240);
        btnAuto.Cursor = Cursors.Hand;
        btnAuto.SetBounds(8, 4, 156, 38);
        btnAuto.Click += delegate { ToggleStart(); };
        btnAuto.EnabledChanged += delegate { UpdateStartButton(); };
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
        chkOcr.Text = "加载时停止重连";
        chkOcr.Checked = true;
        chkOcr.SetBounds(596, 12, 152, 24);
        chkOcr.CheckedChanged += delegate
        {
            SaveSettings();
            if (!chkOcr.Checked && !joinSession.Watching)
            {
                joinSession.TapOcrFail = joinSession.OcrLoadingHits = 0;
                joinSession.OcrHoldSend = false;
            }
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
        cmbSlotVip.Items.AddRange(new object[] { "无 VIP（至少 9 个空位）", "有 VIP（至少 1 个空位）" });
        cmbSlotVip.SelectedIndex = 1;
        cmbSlotVip.SetBounds(66, 4, 172, 26);
        cmbSlotVip.SelectedIndexChanged += delegate
        {
            if (suppressSettingsSave) return;
            slotHasVip = cmbSlotVip.SelectedIndex;
            RefreshActiveTargetRowHighlight();
            FilterServers();
            SaveSettings();
            UpdateJoinHint();
            RefreshUi(true);
        };
        pnlSlotOpts.Controls.Add(cmbSlotVip);
        tipGuide.SetToolTip(cmbSlotVip, "服务器固定保留 8 个 VIP 预留位：无 VIP 需剩 >8 个空位才触发进服，避免误撞 30 秒挤服冷却");

        var lblSlotPoll = new Label();
        lblSlotPoll.Text = "查询间隔：";
        lblSlotPoll.UseMnemonic = false;
        lblSlotPoll.BackColor = Color.Transparent;
        lblSlotPoll.SetBounds(248, 8, 82, 20);
        pnlSlotOpts.Controls.Add(lblSlotPoll);

        cmbSlotPollSec = new ThemedComboBox();
        cmbSlotPollSec.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbSlotPollSec.Items.AddRange(new object[] { "1 秒", "2 秒", "3 秒", "0.5 秒" });
        cmbSlotPollSec.SelectedIndex = slotPollIdx;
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
        lblSlotAfter.Text = "请求连接后：";
        lblSlotAfter.UseMnemonic = false;
        lblSlotAfter.BackColor = Color.Transparent;
        lblSlotAfter.SetBounds(414, 8, 102, 20);
        pnlSlotOpts.Controls.Add(lblSlotAfter);

        cmbSlotAfter = new ThemedComboBox();
        cmbSlotAfter.DropDownStyle = ComboBoxStyle.DropDownList;
        cmbSlotAfter.Items.AddRange(new object[] { "停止监测", "失败后重试" });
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
        tipGuide.SetToolTip(cmbSlotAfter, "停止监测：只发送一次连接请求。失败后重试：优先识别游戏画面。若已填写准确的游戏昵称，识别不清时最多观察至连接后 3 分钟。连续三次满员、名单完整、无人加载且未找到自己，才恢复空位监测。");

        lblSlotMethod = new Label();
        lblSlotMethod.Text = "不要最小化 GMod。使用「失败后重试」前，请在设置中核对「我的游戏昵称」。";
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
        lblLegacyWarn.Text = "频繁重连可能触发服务器的冷却机制。建议使用「自动进服」，有足够空位时再连接。";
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
        btnCheckAll.Text = "选本页";
        tipGuide.SetToolTip(btnCheckAll, "勾选当前可见的服务器，保留隐藏的选择");
        btnCheckAll.SetBounds(680, 46, 64, 28);
        btnCheckAll.Click += delegate { SetAllChecks(true); };
        pJoin.Controls.Add(btnCheckAll);

        btnUncheckAll = new Button();
        btnUncheckAll.Text = "全部取消";
        tipGuide.SetToolTip(btnUncheckAll, "取消所有目标，包括被筛选隐藏的目标");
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
        btnSyncSrv.Text = "同步列表";
        btnSyncSrv.BackColor = Color.FromArgb(244, 248, 255);
        btnSyncSrv.ForeColor = Color.FromArgb(24, 64, 128);
        btnSyncSrv.FlatStyle = FlatStyle.Flat;
        btnSyncSrv.FlatAppearance.BorderColor = Color.FromArgb(180, 205, 238);
        btnSyncSrv.SetBounds(742, 46, 82, 28);
        btnSyncSrv.Click += delegate { TriggerManualServerSync(); };
        var tipSyncSrv = new ToolTip(uiComponents);
        tipSyncSrv.SetToolTip(btnSyncSrv, "同步新服务器、保留原备注，也可恢复先前删除的地址");
        pJoin.Controls.Add(btnSyncSrv);

        lvSrv = new ServerView { StarClick = ToggleServerStar, IsPinned = serverStars.Contains, ShowItemToolTips = true };
        // 仅用于设定原生列表行高。星标与侧栏使用同一套矢量图标，随主题绘制。
        lvSrv.SmallImageList = new ImageList(uiComponents) { ImageSize = new Size(24, 32) };
        lvSrv.View = View.Details;
        lvSrv.CheckBoxes = true;
        lvSrv.FullRowSelect = true;
        lvSrv.MultiSelect = true;
        lvSrv.HideSelection = false;
        lvSrv.HeaderStyle = ColumnHeaderStyle.Clickable;
        lvSrv.Columns.Add("备注名", 90);
        lvSrv.Columns.Add("服务器名称", 202);
        lvSrv.Columns.Add("地图", 104);
        lvSrv.Columns.Add("回合", 116);
        lvSrv.Columns.Add("延迟", 66, HorizontalAlignment.Right);
        lvSrv.Columns.Add("人数", 102, HorizontalAlignment.Right);
        lvSrv.Columns.Add("地址", 158);
        lvSrv.SetBounds(8, 80, 900, 290);
        lvSrv.ColumnClick += delegate(object snd, ColumnClickEventArgs ce) { SortSrvListByColumn(ce.Column); };
        lvSrv.SelectedIndexChanged += delegate
        {
            if (suppressListCheck) return;
            pendingSelAddr = "";
            // 单选切换会先取消旧行、再选中新行，等本轮消息处理完再读取最终目标。
            if (joinSession.Active && JoinModeIdx == 1)
                SafeBeginInvoke(delegate { if (JoinModeIdx == 1) SyncActiveTargets(); });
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
                    CaptureChkPref();
                    FilterServers();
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
        txtNewIp.TextChanged += delegate
        {
            if (JoinModeIdx != 1) return;
            if (txtNewIp.Focused && txtNewIp.TextLength > 0) lvSrv.SelectedIndices.Clear();
            if (joinSession.Active) StopActiveJoin("地址已更改，已停止进服任务", "stop: address edited");
            UpdateJoinHint();
        };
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
        btnAddFav.Text = "添加服务器";
        btnAddFav.BackColor = Color.FromArgb(236, 244, 255);
        btnAddFav.ForeColor = Color.FromArgb(24, 64, 128);
        btnAddFav.FlatStyle = FlatStyle.Flat;
        btnAddFav.FlatAppearance.BorderColor = Color.FromArgb(170, 200, 238);
        btnAddFav.SetBounds(394, 392, 104, 30);
        btnAddFav.Click += delegate { AddFavFromBox(); };
        pJoin.Controls.Add(btnAddFav);

        btnPasteFav = new Button();
        btnPasteFav.Text = "粘贴添加";
        btnPasteFav.SetBounds(504, 392, 84, 30);
        btnPasteFav.Click += delegate { PasteAndAddFav(); };
        pJoin.Controls.Add(btnPasteFav);

        btnEditFav = new ToolActionButton();
        btnEditFav.Text = "编辑…";
        btnEditFav.SetBounds(594, 392, 76, 30);
        btnEditFav.Click += delegate { EditSelectedFav(); };
        pJoin.Controls.Add(btnEditFav);

        btnDelFav = new ToolActionButton();
        btnDelFav.Text = "删除所选行";
        btnDelFav.SetBounds(676, 392, 88, 30);
        btnDelFav.Click += delegate { DeleteSelectedFav(); };
        pJoin.Controls.Add(btnDelFav);

        cmsSrv = new ContextMenuStrip(uiComponents);
        var pin = cmsSrv.Items.Add("星标置顶", null, delegate
        {
            ToggleServerStar(SelectedAddr());
        });
        cmsSrv.Opening += delegate { pin.Text = serverStars.Contains(SelectedAddr()) ? "取消置顶" : "星标置顶"; };
        cmsSrv.Items.Add("MIO 工坊资源检查…", null, delegate { ShowMioResources(null); });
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
        var checkSelection = cmsSrv.Items.Add("将所选行设为进服目标", null, delegate { SetChecksOnSelection(true); });
        var uncheckSelection = cmsSrv.Items.Add("从进服目标中移除所选行", null, delegate { SetChecksOnSelection(false); });
        cmsSrv.Opening += delegate { checkSelection.Visible = uncheckSelection.Visible = lvSrv.CheckBoxes; };
        cmsSrv.Items.Add("刷新选中行的人数", null, delegate { RefreshSelectedFavs(); });
        cmsSrv.Items.Add(new ToolStripSeparator());
        cmsSrv.Items.Add("删除所选行 (Delete)", null, delegate { DeleteSelectedFav(); });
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
        lvSrv.DoubleClick += delegate { if (!lvSrv.CheckBoxes) EditSelectedFav(); };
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

        BuildServerTools(pJoin);
        pJoinPanel = pJoin;
        pJoin.Resize += delegate { LayoutJoin(); };
        return pJoin;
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
            lvSrv.MultiSelect = multi;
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
            lblLegacyHintMini.Text = tap ? "保留游戏中的满员提示框" : "先在游戏中按 ~ 打开控制台";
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

    void OnModeChanged()
    {
        if (suppressModeEvent) return;
        Native.Log("mode changed -> " + JoinModeIdx);
        if (joinSession.Active || joinSession.Typing)
        {
            StopActiveJoin("已切换挤服模式，当前挤服已自动停止", "stop: mode changed");
        }
        ApplyModeUi();
        SaveSettings();
        RefreshUi(true);
    }

    void UpdateStartButton()
    {
        if (btnAuto == null) return;
        bool on = (joinSession.Active || joinSession.Typing);
        bool slot = (JoinModeIdx == 3) || joinSession.Watching;
        btnAuto.Text = (on ? "■ 停止" : "▶ 开始") + (slot ? "自动进服" : "古法挤服") + ActionKey(2);
        StyleMainAction(btnAuto, on);
    }
}
