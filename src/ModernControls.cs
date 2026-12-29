using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

public class NavItem
{
    public string Key;
    public string Text;
    public string Group;      // 分组标题（仅首位出现时画组头），"BOTTOM" 表示固定贴底
    public NavIconKind Icon;
    public int BadgeCount;
    public bool HasDot;
    public bool Visible = true;
}

// 过渡中工作区只平移，避免每一帧都重新测量指令行、排列卡片和调整列表列宽。
internal sealed class NavWorkspace : Panel
{
    readonly NavRail rail;
    internal NavWorkspace(NavRail rail) { this.rail = rail; }

    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        if (rail != null && rail.Sliding && Parent != null && Dock == DockStyle.Fill)
            width = Math.Max(width, Parent.ClientSize.Width - NavRail.CollapsedW);
        base.SetBoundsCore(x, y, width, height, specified);
    }
}

public class NavRail : Control
{
    public readonly List<NavItem> Items = new List<NavItem>();
    public string SelectedKey = "";
    public bool Collapsed = false;
    public event Action<string> SelectionChanged;
    public event EventHandler CollapseToggled;

    const int ExpandedW = 148;
    internal const int CollapsedW = 52;
    internal bool Sliding { get { return slide.Enabled; } }
    bool compact;
    bool userCollapsed;
    readonly Timer slide = new Timer { Interval = 15 };
    readonly System.Diagnostics.Stopwatch slideClock = new System.Diagnostics.Stopwatch();
    int slideFrom, slideDuration;
    Rectangle[] expandedRects = new Rectangle[0];
    const int ItemH = 34;
    const int GroupH = 24;
    const int ToggleBtnH = 34;
    int curGroupH = GroupH;
    int curCollapsedGroupGap = 8;
    int scrollY, scrollMax, wheelRest, grabOffset;
    Rectangle viewport, thumb, track;
    bool dragging, reveal = true;
    string lastLayout;

    int hoverIdx = -1;
    bool hoverToggle = false;
    Rectangle[] itemRects = new Rectangle[0];
    Rectangle toggleRect = Rectangle.Empty;
    ToolTip tip = new ToolTip();
    string lastTipText = "";

    Font fItem, fItemBold, fGroup, fBadge, fBrand;
    readonly Bitmap brandLogo;
    // 在品牌区展示更新，避免占用导航项高度或与进服浮窗轮播。
    readonly Panel updateNotice = new Panel { Visible = false };
    readonly Button viewUpdate = new UpdateButton { Dock = DockStyle.Fill };
    // 固定高度内逐行居中，避免默认按钮内边距把第二行或窄栏文字裁掉。
    sealed class UpdateButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            Color bg = ClientRectangle.Contains(PointToClient(MousePosition)) ? ControlPaint.Dark(BackColor, .12f) : BackColor;
            e.Graphics.Clear(bg);
            string[] lines = Text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int h = Height / lines.Length;
                TextRenderer.DrawText(e.Graphics, lines[i], Font, new Rectangle(0, i * h, Width, h), ForeColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                    | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -2, -2), ForeColor, bg);
        }
    }
    readonly Button dismissUpdate = new Button { Dock = DockStyle.Right, Width = 26, Text = "×", AccessibleName = "收起更新提醒" };
    string noticeVersion;
    bool noticeRequired;
    public event EventHandler UpdateRequested;

    public NavRail()
    {
        // RXSEND Breach Wiki, File:Site-logo.png (MrNeon), resized to 32px. See About for attribution.
        using (var stream=typeof(NavRail).Assembly.GetManifestResourceStream("rxsend-logo.png"))
        using (var image=Image.FromStream(stream)) brandLogo=new Bitmap(image);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Width = ExpandedW;
        slide.Tick += delegate
        {
            double t = Math.Min(1, slideClock.Elapsed.TotalMilliseconds / slideDuration);
            int next = PreferredWidth + (int)Math.Round((slideFrom - PreferredWidth) * (1 - t) * (1 - t));
            if (next == PreferredWidth) { slide.Stop(); slideClock.Stop(); }
            if (Width != next) Width = next;
            else if (!slide.Enabled && Parent != null) Parent.PerformLayout();
        };
        fItem = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Regular);
        fItemBold = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold);
        fGroup = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Bold);
        fBadge = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Regular);
        fBrand = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        tip.InitialDelay = 250;
        tip.AutoPopDelay = 8000;

        foreach (Button button in new[] { viewUpdate, dismissUpdate })
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.ForeColor = Color.White;
            button.Font = fItemBold;
            button.Cursor = Cursors.Hand;
            button.UseMnemonic = false;
            updateNotice.Controls.Add(button);
        }
        tip.SetToolTip(dismissUpdate, "本次启动不再提醒此版本");
        dismissUpdate.Click += delegate { updateNotice.Hide(); };
        viewUpdate.Click += delegate { if (UpdateRequested != null) UpdateRequested(this, EventArgs.Empty); };
        Controls.Add(updateNotice);
        SizeChanged += delegate { LayoutUpdateNotice(); };
    }

    public void SetUpdateNotice(string version, bool required)
    {
        if (version == noticeVersion && required == noticeRequired) return;
        noticeVersion = version;
        noticeRequired = required;
        if (string.IsNullOrEmpty(version) || SelectedKey == "about")
        {
            updateNotice.Hide();
            return;
        }
        viewUpdate.BackColor = dismissUpdate.BackColor = required ? Color.FromArgb(169, 63, 12) : Color.FromArgb(29, 78, 216);
        viewUpdate.AccessibleName = (required ? "查看必要更新 v" : "查看更新 v") + version;
        tip.SetToolTip(viewUpdate, viewUpdate.AccessibleName + "，前往「关于与更新」");
        LayoutUpdateNotice();
        updateNotice.Show();
    }

    void LayoutUpdateNotice()
    {
        if (string.IsNullOrEmpty(noticeVersion)) return;
        bool narrow = Width < ExpandedW;
        updateNotice.SetBounds(5, 4, Math.Max(1, Width - 10), 40);
        dismissUpdate.Visible = !narrow;
        viewUpdate.Text = narrow ? "更新" : (noticeRequired ? "必要更新" : "发现新版本") + "\n查看更新 v" + noticeVersion;
    }

    public int PreferredWidth { get { return Collapsed ? CollapsedW : ExpandedW; } }

    public void SetCollapsed(bool col)
    {
        if (userCollapsed == col) return;
        userCollapsed = col;
        ApplyWidth(true);
        if (CollapseToggled != null) CollapseToggled(this, EventArgs.Empty);
    }

    public bool UserCollapsed { get { return userCollapsed; } }

    public void FitWindow(int width)
    {
        compact = width < ExpandedW + 752;
        ApplyWidth(false);
    }

    void ApplyWidth(bool animate)
    {
        if (Collapsed == (compact || userCollapsed) && (animate || !slide.Enabled)) return;
        Collapsed = compact || userCollapsed;
        slide.Stop();
        lastTipText = "";
        tip.SetToolTip(this, "");
        if (animate && Visible && IsHandleCreated && Width != PreferredWidth && SystemInformation.IsMenuAnimationEnabled)
        {
            slideFrom = Width;
            slideDuration = Math.Max(45, 140 * Math.Abs(PreferredWidth - Width) / (ExpandedW - CollapsedW));
            slideClock.Restart();
            slide.Start();
        }
        else if (Width != PreferredWidth) Width = PreferredWidth;
        else if (Parent != null) Parent.PerformLayout();
        Invalidate();
    }

    public void SelectKey(string key, bool raiseEvent)
    {
        if (string.IsNullOrEmpty(key)) return;
        if (key == "about") updateNotice.Hide();
        reveal=true;
        if (SelectedKey == key) { Invalidate(); return; }
        SelectedKey = key;
        Invalidate();
        if (raiseEvent && SelectionChanged != null) SelectionChanged(key);
    }

    public NavItem FindItem(string key)
    {
        for (int i = 0; i < Items.Count; i++)
            if (Items[i].Key == key) return Items[i];
        return null;
    }

    int CalcNeededHeight(int topCount, int topGroups, int botCount, int itemH, int groupH, int toggleH, int rowGap, int groupGap, int colGap, bool collapsed)
    {
        int hTop = topCount * (itemH + rowGap);
        if (topGroups > 0)
        {
            if (!collapsed) hTop += topGroups * groupH + (topGroups - 1) * groupGap;
            else hTop += (topGroups - 1) * colGap;
        }
        int hBot = botCount * (itemH + rowGap) + toggleH + 14;
        return hTop + hBot;
    }

    void ComputeRects()
    {
        if (!slide.Enabled) LayoutItems(Collapsed);
        else SlideItems();
        int bottom=toggleRect.Top-6, end=48, selected=-1;
        for (int i=0;i<Items.Count;i++)
        {
            if (!Items[i].Visible) continue;
            if (Items[i].Group=="BOTTOM") bottom=Math.Min(bottom,itemRects[i].Top-4);
            else
            {
                end=Math.Max(end,itemRects[i].Bottom+2);
                if (Items[i].Key==SelectedKey) selected=i;
            }
        }
        viewport=new Rectangle(0,48,Width,Math.Max(1,bottom-48));
        scrollMax=Math.Max(0,end-viewport.Bottom);
        string layout=Height+":"+bottom+":"+end;
        if ((reveal || lastLayout!=layout) && selected>=0 && !dragging)
        {
            Rectangle rc=itemRects[selected];
            if (rc.Y-scrollY<48) scrollY=rc.Y-48-curGroupH;
            else if (rc.Bottom-scrollY>viewport.Bottom) scrollY=rc.Bottom-viewport.Bottom+2;
        }
        lastLayout=layout; reveal=false;
        scrollY=Math.Max(0,Math.Min(scrollY,scrollMax));
        for (int i=0;i<Items.Count;i++)
            if (Items[i].Visible && Items[i].Group!="BOTTOM") itemRects[i].Offset(0,-scrollY);
        thumb=track=Rectangle.Empty;
        if (scrollMax>0)
        {
            track=new Rectangle(Width-8,48,8,viewport.Height);
            int len=Math.Min(track.Height,Math.Max(22,track.Height*track.Height/(track.Height+scrollMax)));
            thumb=new Rectangle(track.X+1,48+scrollY*(track.Height-len)/scrollMax,5,len);
        }
    }

    void SlideItems()
    {
        // 绘制和命中测试共享当前位置，组标题收起时图标也随之平移。
        LayoutItems(false);
        if (expandedRects.Length != Items.Count) expandedRects = new Rectangle[Items.Count];
        Array.Copy(itemRects, expandedRects, Items.Count);
        int groupHeight = curGroupH;
        Rectangle toggle = toggleRect;
        LayoutItems(true);
        double progress = (Width - CollapsedW) / (double)(ExpandedW - CollapsedW);
        curGroupH = (int)Math.Round(groupHeight * progress);
        for (int i = 0; i < Items.Count; i++) itemRects[i] = SlideRect(itemRects[i], expandedRects[i], progress);
        toggleRect = SlideRect(toggleRect, toggle, progress);
    }

    static Rectangle SlideRect(Rectangle a, Rectangle b, double t)
    {
        return new Rectangle(a.X, a.Y + (int)Math.Round((b.Y - a.Y) * t), a.Width,
            a.Height + (int)Math.Round((b.Height - a.Height) * t));
    }

    void LayoutItems(bool collapsed)
    {
        int n = Items.Count;
        if (itemRects.Length != n) itemRects = new Rectangle[n];
        for (int i = 0; i < n; i++) itemRects[i] = Rectangle.Empty;

        int w = ClientSize.Width;
        int h = ClientSize.Height;
        int padX = collapsed ? 7 : 8;
        int rowW = Math.Max(20, w - padX * 2);

        int topCount = 0, topGroups = 0, botCount = 0;
        string cntGroup = null;
        for (int i = 0; i < n; i++)
        {
            NavItem it = Items[i];
            if (!it.Visible) continue;
            if (it.Group == "BOTTOM") { botCount++; continue; }
            topCount++;
            if (!string.IsNullOrEmpty(it.Group) && it.Group != cntGroup)
            {
                topGroups++;
                cntGroup = it.Group;
            }
        }

        int effItemH = ItemH;
        int effGroupH = GroupH;
        int effToggleH = ToggleBtnH;
        int effRowGap = 2;
        int effGroupGap = 6;
        int effColGap = 8;
        int avail = Math.Max(120, h - 48 - 6);
        if (CalcNeededHeight(topCount, topGroups, botCount, effItemH, effGroupH, effToggleH, effRowGap, effGroupGap, effColGap, collapsed) > avail)
        {
            effRowGap = 1;
            effGroupGap = 2;
            effColGap = 4;
            while (CalcNeededHeight(topCount, topGroups, botCount, effItemH, effGroupH, effToggleH, effRowGap, effGroupGap, effColGap, collapsed) > avail
                   && (effItemH > 30 || effGroupH > 20 || effToggleH > 30))
            {
                if (effItemH > 30) effItemH--;
                if (effGroupH > 20) effGroupH--;
                if (effToggleH > 30) effToggleH--;
            }
        }
        curGroupH = effGroupH;
        curCollapsedGroupGap = effColGap;

        // 顶部品牌区预留 48px
        int yTop = 48;
        string lastGroup = null;
        for (int i = 0; i < n; i++)
        {
            NavItem it = Items[i];
            if (!it.Visible || it.Group == "BOTTOM") continue;
            if (!string.IsNullOrEmpty(it.Group) && it.Group != lastGroup)
            {
                if (lastGroup != null) yTop += collapsed ? effColGap : effGroupGap;
                if (!collapsed) yTop += effGroupH;
                lastGroup = it.Group;
            }
            itemRects[i] = new Rectangle(padX, yTop, rowW, effItemH);
            yTop += effItemH + effRowGap;
        }

        // 底部固定：先留最底部的折叠按钮
        int yBot = h - effToggleH - 8;
        toggleRect = new Rectangle(padX, yBot, rowW, effToggleH);
        yBot -= 6;

        for (int i = n - 1; i >= 0; i--)
        {
            NavItem it = Items[i];
            if (!it.Visible || it.Group != "BOTTOM") continue;
            yBot -= effItemH;
            itemRects[i] = new Rectangle(padX, yBot, rowW, effItemH);
            yBot -= effRowGap;
        }
    }

    void DrawRailDivider(Graphics g,int left,int y)
    {
        int right=ClientSize.Width-12;
        if(right-left<12) return;
        using(var pen=new Pen(ThemePalette.Border,1f))
            g.DrawLine(pen,left,y,right,y);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ThemePalette.Rail);
        ComputeRects();

        int w = ClientSize.Width;
        int h = ClientSize.Height;

        // 右侧细分割线
        using (var sep = new Pen(ThemePalette.BorderSubtle, 1f))
            g.DrawLine(sep, w - 1, 0, w - 1, h);

        // 顶部品牌标记
        bool iconsOnly = w <= CollapsedW;
        g.DrawImageUnscaled(brandLogo,iconsOnly ? (w-brandLogo.Width)/2 : 9,8);

        if (w > 60)
        {
            string navBrandTitle = "RX工具箱";
            string navBrandSub = AppInfo.APP_VERSION + " 玩家版";
            TextRenderer.DrawText(g, navBrandTitle, fBrand, new Rectangle(44, 9, w - 52, 18), ThemePalette.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            TextRenderer.DrawText(g, navBrandSub, fBadge, new Rectangle(44, 25, w - 52, 14), ThemePalette.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        // 绘制顶部各分组及项
        GraphicsState clip=g.Save();
        g.SetClip(viewport,CombineMode.Intersect);
        bool inFooter=false;
        string lastGroup = null;
        for (int i = 0; i < Items.Count; i++)
        {
            NavItem it = Items[i];
            if (!it.Visible) continue;
            Rectangle rc = itemRects[i];
            if (rc.IsEmpty) continue;
            if (it.Group=="BOTTOM" && !inFooter)
            {
                g.Restore(clip);
                clip=g.Save();
                inFooter=true;
                // 只在固定区的第一项上方画线，滚动时保持原位。
                DrawRailDivider(g,12,rc.Top-3);
            }

            if (it.Group != "BOTTOM" && !string.IsNullOrEmpty(it.Group) && it.Group != lastGroup)
            {
                if (!iconsOnly && curGroupH >= 15)
                {
                    Rectangle gr = new Rectangle(14, rc.Y - curGroupH, w - 26, curGroupH);
                    int titleWidth=TextRenderer.MeasureText(g,it.Group,fGroup).Width;
                    DrawRailDivider(g,gr.Left+titleWidth+5,gr.Top+gr.Height/2);
                    TextRenderer.DrawText(g, it.Group, fGroup, gr, ThemePalette.TextMuted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping);
                }
                else if (lastGroup != null)
                {
                    int sepY = rc.Y - Math.Max(3, curCollapsedGroupGap / 2 + 1);
                    DrawRailDivider(g,12,sepY);
                }
                lastGroup = it.Group;
            }

            bool sel = (it.Key == SelectedKey);
            if (it.Group!="BOTTOM" && !rc.IntersectsWith(viewport)) continue;
            bool hov = (!sel && i == hoverIdx);

            if (sel)
            {
                using (var sb = new SolidBrush(ThemePalette.Selected))
                    Native.FillRoundedRect(g, sb, rc, 7);
                int indH = Math.Max(6, rc.Height - 12);
                int indY = rc.Y + (rc.Height - indH) / 2;
                using (var ab = new SolidBrush(ThemePalette.Accent))
                    Native.FillRoundedRect(g, ab, new Rectangle(rc.X + 1, indY, 3, indH), 2);
            }
            else if (hov)
            {
                using (var hb = new SolidBrush(ThemePalette.Hover))
                    Native.FillRoundedRect(g, hb, rc, 7);
            }

            Color iconCol = sel ? ThemePalette.Accent : (hov ? ThemePalette.TextPrimary : ThemePalette.TextSecondary);
            if (it.Icon == NavIconKind.Star && sel) iconCol = ThemePalette.StarActive;
            int iconX = rc.X + 11;
            Rectangle iconRc = new Rectangle(iconX, rc.Y + (rc.Height - 16) / 2, 16, 16);
            UiIcons.Draw(g, it.Icon, iconRc, iconCol, sel && it.Icon == NavIconKind.Star);

            if (w >= 74)
            {
                int rightKeep = 8;
                if (it.BadgeCount > 0 && TextRenderer.MeasureText(it.Text, fItemBold).Width + TextRenderer.MeasureText(it.BadgeCount.ToString(), fBadge).Width + 54 <= rc.Width)
                {
                    string cnt = it.BadgeCount.ToString();
                    Size csz = TextRenderer.MeasureText(cnt, fBadge);
                    int bw = Math.Max(22, csz.Width + 8);
                    int bh = 18;
                    Rectangle brc = new Rectangle(rc.Right - bw - 6, rc.Y + (rc.Height - bh) / 2, bw, bh);
                    using (var bb = new SolidBrush(sel ? ThemePalette.Accent : ThemePalette.SurfaceAlt))
                        Native.FillRoundedRect(g, bb, brc, 9);
                    TextRenderer.DrawText(g, cnt, fBadge, brc, sel ? Color.White : ThemePalette.TextMuted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping);
                    rightKeep = bw + 12;
                }
                else if (it.HasDot)
                {
                    using (var db = new SolidBrush(ThemePalette.Success))
                        g.FillEllipse(db, rc.Right - 14, rc.Y + (rc.Height - 7) / 2, 7, 7);
                    rightKeep = 18;
                }

                Color fg = sel ? ThemePalette.AccentSoftFg : (hov ? ThemePalette.TextPrimary : ThemePalette.TextSecondary);
                Rectangle tr = new Rectangle(rc.X + 34, rc.Y, Math.Max(20, (slide.Enabled ? ExpandedW - 16 : rc.Width) - 34 - rightKeep), rc.Height);
                TextRenderer.DrawText(g, it.Text ?? "", sel ? fItemBold : fItem, tr, fg,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping);
            }
            else if (it.HasDot)
            {
                using (var db = new SolidBrush(ThemePalette.Success))
                    g.FillEllipse(db, rc.Right - 10, rc.Y + 6, 6, 6);
            }
        }

        g.Restore(clip);
        if (!thumb.IsEmpty)
            using (var brush=new SolidBrush(dragging ? ThemePalette.Accent : ThemePalette.TextMuted))
                Native.FillRoundedRect(g,brush,thumb,2);
        // 底部分割线 + 折叠切换按钮
        if (!toggleRect.IsEmpty)
        {
            DrawRailDivider(g,12,toggleRect.Y-4);
            if (hoverToggle)
            {
                using (var hb = new SolidBrush(ThemePalette.Hover))
                    Native.FillRoundedRect(g, hb, toggleRect, 7);
            }
            int ix = toggleRect.X + 11;
            UiIcons.Draw(g, NavIconKind.SidebarToggle, new Rectangle(ix, toggleRect.Y + (toggleRect.Height - 16) / 2, 16, 16),
                hoverToggle ? ThemePalette.TextPrimary : ThemePalette.TextMuted, false);
            if (w > 60)
            {
                TextRenderer.DrawText(g, "收起导航栏", fItem,
                    new Rectangle(toggleRect.X + 34, toggleRect.Y, toggleRect.Width - 40, toggleRect.Height),
                    hoverToggle ? ThemePalette.TextPrimary : ThemePalette.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }
    }

    void ScrollTo(int y)
    {
        scrollY=Math.Max(0,Math.Min(scrollMax,y));
        hoverIdx=-1; hoverToggle=false; lastTipText=""; tip.SetToolTip(this,"");
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        ComputeRects();
        if (scrollMax==0) { base.OnMouseWheel(e); return; }
        wheelRest+=e.Delta;
        ScrollTo(scrollY-wheelRest/120*64); wheelRest%=120;
        var handled=e as HandledMouseEventArgs;
        if (handled!=null) handled.Handled=true;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) { dragging=false; Invalidate(); }
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (dragging) { dragging=false; Capture=false; Invalidate(); }
        base.OnMouseUp(e);
    }

    bool Hit(int i,Point point)
    {
        return Items[i].Visible && (Items[i].Group=="BOTTOM" || viewport.Contains(point)) && itemRects[i].Contains(point);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        ComputeRects();
        if (dragging) { ScrollTo((e.Y-track.Y-grabOffset)*scrollMax/Math.Max(1,track.Height-thumb.Height)); return; }
        int next = -1;
        for (int i = 0; i < Items.Count; i++)
        {
            if (Hit(i,e.Location)) { next = i; break; }
        }
        bool nextTog = toggleRect.Contains(e.Location);
        if (next != hoverIdx || nextTog != hoverToggle)
        {
            hoverIdx = next;
            hoverToggle = nextTog;
            Cursor = (next >= 0 || nextTog) ? Cursors.Hand : Cursors.Default;
            string wantTip = "";
            if (Collapsed && next >= 0)
            {
                NavItem it = Items[next];
                wantTip = it.Text + (it.BadgeCount > 0 ? " (" + it.BadgeCount + ")" : "");
            }
            else if (nextTog)
            {
                wantTip = compact ? "窗口较窄，点击查看所有页面" : Collapsed ? "展开导航栏" : "收起导航栏";
            }
            if (wantTip != lastTipText)
            {
                lastTipText = wantTip;
                tip.SetToolTip(this, wantTip);
            }
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hoverIdx != -1 || hoverToggle)
        {
            hoverIdx = -1;
            hoverToggle = false;
            Cursor = Cursors.Default;
            Invalidate();
        }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ComputeRects();
        if (track.Contains(e.Location))
        {
            if (e.Y>=thumb.Top && e.Y<thumb.Bottom) { dragging=true; grabOffset=e.Y-thumb.Y; Capture=true; Invalidate(); }
            else ScrollTo(scrollY+(e.Y<thumb.Top?-1:1)*Math.Max(32,viewport.Height-32));
            return;
        }
        if (toggleRect.Contains(e.Location))
        {
            if (compact)
            {
                var pages = new ContextMenuStrip();
                foreach (NavItem item in Items)
                {
                    if (!item.Visible) continue;
                    string key = item.Key;
                    pages.Items.Add(item.Text, null, delegate { SelectKey(key, true); });
                }
                pages.Closed += delegate { BeginInvoke((MethodInvoker)pages.Dispose); };
                pages.Show(this, e.Location);
                return;
            }
            SetCollapsed(!Collapsed);
            return;
        }
        for (int i = 0; i < Items.Count; i++)
        {
            if (Hit(i,e.Location))
            {
                SelectKey(Items[i].Key, true);
                return;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            slide.Dispose();
            if (fItem != null) { fItem.Dispose(); fItem = null; }
            if (fItemBold != null) { fItemBold.Dispose(); fItemBold = null; }
            if (fGroup != null) { fGroup.Dispose(); fGroup = null; }
            if (fBadge != null) { fBadge.Dispose(); fBadge = null; }
            if (fBrand != null) { fBrand.Dispose(); fBrand = null; }
            if (brandLogo != null) brandLogo.Dispose();
            if (tip != null) { tip.Dispose(); tip = null; }
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// 现代圆角分段胶囊切换器：取代杂乱的 RadioButton。
/// </summary>
public class RxSegmentedControl : Control
{
    string[] items = new string[0];
    int selectedIndex = 0;
    int hoverIndex = -1;
    Font fReg, fBold;

    public event EventHandler SelectedIndexChanged;

    public RxSegmentedControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Height = 30;
        fReg = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Regular);
        fBold = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold);
    }

    public string[] Items
    {
        get { return items; }
        set
        {
            items = value ?? new string[0];
            if (selectedIndex >= items.Length) selectedIndex = Math.Max(0, items.Length - 1);
            Invalidate();
        }
    }

    public int SelectedIndex
    {
        get { return selectedIndex; }
        set
        {
            if (items.Length == 0) return;
            int nv = Math.Max(0, Math.Min(items.Length - 1, value));
            if (nv == selectedIndex) return;
            selectedIndex = nv;
            Invalidate();
            if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }
    }

    public void SetSelectedSilent(int idx)
    {
        if (items.Length == 0) return;
        selectedIndex = Math.Max(0, Math.Min(items.Length - 1, idx));
        Invalidate();
    }

    int HitSegment(int x)
    {
        if (items.Length == 0 || ClientSize.Width <= 4) return -1;
        int n = items.Length;
        float sw = (float)(ClientSize.Width - 6) / n;
        int idx = (int)((x - 3) / sw);
        return (idx >= 0 && idx < n) ? idx : -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        int w = ClientSize.Width, h = ClientSize.Height;
        g.Clear(Parent != null ? Parent.BackColor : ThemePalette.SurfaceAlt);
        if (w <= 4 || h <= 4) return;

        Rectangle outer = new Rectangle(0, 0, w - 1, h - 1);
        Color track = ThemePalette.Dark ? Color.FromArgb(15, 19, 26) : Color.FromArgb(228, 234, 243);
        using (var tb = new SolidBrush(track))
            Native.FillRoundedRect(g, tb, outer, 7);
        using (var tp = new Pen(ThemePalette.BorderSubtle, 1f))
            Native.DrawRoundedRect(g, tp, outer, 7);

        int n = items.Length;
        if (n == 0) return;
        float sw = (float)(w - 6) / n;

        for (int i = 0; i < n; i++)
        {
            int sx = 3 + (int)Math.Round(i * sw);
            int ex = 3 + (int)Math.Round((i + 1) * sw);
            Rectangle seg = new Rectangle(sx, 3, Math.Max(8, ex - sx), Math.Max(8, h - 6));
            bool sel = (i == selectedIndex);
            bool hov = (!sel && i == hoverIndex);

            if (sel)
            {
                Color pillBg = ThemePalette.Dark ? Color.FromArgb(34, 52, 82) : Color.White;
                Color pillBorder = ThemePalette.Dark ? Color.FromArgb(72, 130, 210) : Color.FromArgb(196, 210, 230);
                using (var pb = new SolidBrush(pillBg))
                    Native.FillRoundedRect(g, pb, seg, 5);
                using (var pp = new Pen(pillBorder, 1f))
                    Native.DrawRoundedRect(g, pp, seg, 5);
            }
            else if (hov)
            {
                using (var hb = new SolidBrush(ThemePalette.Hover))
                    Native.FillRoundedRect(g, hb, seg, 5);
            }

            Color fg = sel ? ThemePalette.AccentSoftFg : (hov ? ThemePalette.TextPrimary : ThemePalette.TextSecondary);
            TextRenderer.DrawText(g, items[i] ?? "", sel ? fBold : fReg, seg, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int next = HitSegment(e.X);
        if (next != hoverIndex) { hoverIndex = next; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hoverIndex != -1) { hoverIndex = -1; Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        int hit = HitSegment(e.X);
        if (hit >= 0) SelectedIndex = hit;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (fReg != null) { fReg.Dispose(); fReg = null; }
            if (fBold != null) { fBold.Dispose(); fBold = null; }
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// 倒计时可视化时间轴（横向从 TotalSec -> 00:00 映射全部变色/闪烁区段与事件标钉，支持悬停与点击联动）。
/// </summary>
public class TimelineCanvas : Control
{
    public bool AutoSync;
    internal bool PreviewOnly;
    public int TotalSeconds = 1080;
    public int RemainingSeconds = 1080;
    public bool IsRunning = false;
    public List<TimerChainNode> Nodes = new List<TimerChainNode>();
    public int SelectedNodeIndex = -1;

    public event Action<int> NodeClicked;
    public event Action<int> SeekRequested;

    const int TrackPadL = 22, TrackPadR = 22, TrackY = 26, TrackH = 14;
    int hoverNodeIdx = -1;
    bool draggingTrack = false;
    Rectangle[] markerRects = new Rectangle[0];
    ToolTip tip = new ToolTip();
    string lastTip = "";
    Font fTick, fTag;

    public TimelineCanvas()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 64;
        fTick = new Font("Consolas", 7.8f, FontStyle.Regular);
        fTag = new Font("Microsoft YaHei UI", 7.6f, FontStyle.Regular);
        tip.InitialDelay = 120;
        tip.AutoPopDelay = 10000;
    }

    float SecToX(int sec, int trackLeft, int trackW)
    {
        int tot = Math.Max(1, TotalSeconds);
        float frac = Math.Max(0f, Math.Min(1f, 1f - (float)sec / tot));
        return trackLeft + frac * trackW;
    }

    int XToSec(int x, int trackLeft, int trackW)
    {
        int tot = Math.Max(1, TotalSeconds);
        float frac = Math.Max(0f, Math.Min(1f, (float)(x - trackLeft) / Math.Max(1, trackW)));
        return Math.Max(0, Math.Min(tot, (int)Math.Round((1f - frac) * tot)));
    }

    bool InTrackHitArea(Point pt)
    {
        return !AutoSync && pt.X >= TrackPadL - 10 && pt.X <= ClientSize.Width - TrackPadR + 10
            && pt.Y >= TrackY - 6 && pt.Y <= TrackY + TrackH + 14;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        int w = ClientSize.Width, h = ClientSize.Height;
        g.Clear(ThemePalette.Surface);
        if (w < 80 || h < 40) return;

        using (var border = new Pen(ThemePalette.BorderSubtle, 1f))
            Native.DrawRoundedRect(g, border, new Rectangle(0, 0, w - 1, h - 1), 7);

        int padL = TrackPadL, padR = TrackPadR;
        int trackW = Math.Max(40, w - padL - padR);
        int trackY = TrackY;
        int trackH = TrackH;
        Rectangle trackRect = new Rectangle(padL, trackY, trackW, trackH);

        // 轨道底槽
        using (var bg = new SolidBrush(ThemePalette.SurfaceAlt))
            Native.FillRoundedRect(g, bg, trackRect, 4);
        using (var tp = new Pen(ThemePalette.Border, 1f))
            Native.DrawRoundedRect(g, tp, trackRect, 4);

        // 1. 绘制时间链区段色带（变色与闪烁）
        int n = (Nodes != null) ? Nodes.Count : 0;
        if (markerRects.Length != n) markerRects = new Rectangle[n];
        for (int i = 0; i < n; i++) markerRects[i] = Rectangle.Empty;

        for (int i = 0; i < n; i++)
        {
            TimerChainNode nd = Nodes[i];
            if (nd == null) continue;
            int hi = nd.EffectiveStartSec();
            int lo = nd.EffectiveEndSec();
            float x1 = SecToX(hi, padL, trackW);
            float x2 = SecToX(lo, padL, trackW);
            int rx = (int)Math.Round(Math.Min(x1, x2));
            int rw = Math.Max(4, (int)Math.Round(Math.Abs(x2 - x1)));
            Color baseCol = (nd.ColorIdx >= 0 && nd.ColorIdx < CountdownOverlay.TimerPalette.Length)
                ? CountdownOverlay.TimerPalette[nd.ColorIdx]
                : ThemePalette.Accent;

            if (nd.TriggerMode == 1 || nd.TriggerMode == 2 || nd.ColorIdx >= 0 || nd.FlashMode > 0)
            {
                Rectangle seg = new Rectangle(rx, trackY + 2, rw, trackH - 4);
                if (nd.FlashMode > 0)
                {
                    HatchStyle hs = (nd.FlashMode == 3) ? HatchStyle.DarkUpwardDiagonal
                                  : (nd.FlashMode == 2 ? HatchStyle.ForwardDiagonal : HatchStyle.LightUpwardDiagonal);
                    using (var hb = new HatchBrush(hs, Color.FromArgb(215, baseCol.R, baseCol.G, baseCol.B), Color.FromArgb(75, baseCol.R, baseCol.G, baseCol.B)))
                        g.FillRectangle(hb, seg);
                }
                else
                {
                    using (var sb = new SolidBrush(Color.FromArgb(165, baseCol.R, baseCol.G, baseCol.B)))
                        g.FillRectangle(sb, seg);
                }
            }

            // 顶部事件标钉（点击命中区）
            int mx = (int)Math.Round(x1);
            bool hasLabel = !string.IsNullOrEmpty(nd.LabelText);
            bool sel = (i == SelectedNodeIndex);
            bool hov = (i == hoverNodeIdx);
            int dotR = (sel || hov) ? 5 : (hasLabel ? 4 : 3);
            int dotY = trackY - 9;
            markerRects[i] = new Rectangle(mx - 8, 2, 16, trackY + trackH);

            SmoothingMode oldSm = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var lp = new Pen(Color.FromArgb(180, baseCol.R, baseCol.G, baseCol.B), sel ? 2f : 1.2f))
                g.DrawLine(lp, mx, dotY + dotR, mx, trackY + 1);
            using (var db = new SolidBrush(sel ? ThemePalette.Warning : baseCol))
                g.FillEllipse(db, mx - dotR, dotY - dotR, dotR * 2, dotR * 2);
            if (sel || hov)
            {
                using (var ring = new Pen(ThemePalette.TextPrimary, 1.3f))
                    g.DrawEllipse(ring, mx - dotR - 2, dotY - dotR - 2, (dotR + 2) * 2, (dotR + 2) * 2);
            }
            g.SmoothingMode = oldSm;
        }

        // 2. 刻度尺（底行）
        int tot = Math.Max(60, TotalSeconds);
        int step = (tot >= 1500) ? 300 : ((tot >= 600) ? 180 : 60);
        for (int s = tot; s >= 0; s -= step)
        {
            DrawTickAt(g, s, padL, trackW, trackY + trackH);
        }
        if (tot % step != 0) DrawTickAt(g, 0, padL, trackW, trackY + trackH);

        // 3. 当前实时进度游标
        if (!AutoSync || IsRunning) DrawCursor(g, trackY, trackH, padL, trackW);
        string title = AutoSync ? (PreviewOnly ? "时间轴 · 仅预览" : IsRunning ? "时间轴 · 随服务器同步" : "时间轴 · 等待同步")
            : "拖动时间轴调整进度" + (n > 0 ? " · 点击标记查看事件" : "");
        TextRenderer.DrawText(g, title, fTag, new Rectangle(8, 2, w - 16, 14), ThemePalette.TextMuted,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    void DrawCursor(Graphics g, int trackY, int trackH, int padL, int trackW)
    {
        float curX = SecToX(RemainingSeconds, padL, trackW);
        int cx = (int)Math.Round(curX);
        Color curCol = IsRunning ? ThemePalette.Success : ThemePalette.Accent;
        using (var cp = new Pen(curCol, 2f))
            g.DrawLine(cp, cx, trackY - 4, cx, trackY + trackH + 3);
        Point[] tri = new Point[] { new Point(cx - 4, trackY - 5), new Point(cx + 4, trackY - 5), new Point(cx, trackY) };
        using (var tb = new SolidBrush(curCol))
            g.FillPolygon(tb, tri);

    }

    void DrawTickAt(Graphics g, int sec, int padL, int trackW, int yTop)
    {
        int x = (int)Math.Round(SecToX(sec, padL, trackW));
        using (var p = new Pen(ThemePalette.Border, 1f))
            g.DrawLine(p, x, yTop + 1, x, yTop + 5);
        string lb = CountdownOverlay.FormatMmSs(sec);
        TextRenderer.DrawText(g, lb, fTick, new Rectangle(x - 24, yTop + 5, 48, 14), ThemePalette.TextMuted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    int HitNode(Point pt)
    {
        if (Nodes == null || pt.Y > TrackY - 1) return -1;
        int best = -1;
        int bestDist = 14;
        for (int i = 0; i < Nodes.Count && i < markerRects.Length; i++)
        {
            if (!markerRects[i].Contains(pt)) continue;
            int midX = markerRects[i].X + markerRects[i].Width / 2;
            int d = Math.Abs(pt.X - midX);
            if (d < bestDist)
            {
                bestDist = d;
                best = i;
            }
        }
        return best;
    }

    void ClearTimelineTip()
    {
        if (lastTip.Length == 0) return;
        lastTip = "";
        if (IsHandleCreated) tip.Hide(this);
        tip.SetToolTip(this, "");
    }

    internal void ResetInteraction()
    {
        ClearTimelineTip();
        hoverNodeIdx = -1;
        markerRects = new Rectangle[0];
        if (draggingTrack) { draggingTrack = false; Capture = false; }
        Cursor = Cursors.Default;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (draggingTrack)
        {
            int trackW = Math.Max(40, ClientSize.Width - TrackPadL - TrackPadR);
            int sec = XToSec(e.X, TrackPadL, trackW);
            if (SeekRequested != null) SeekRequested(sec);
            string dragTip = "调整进度至 " + CountdownOverlay.FormatMmSs(sec);
            if (dragTip != lastTip) { lastTip = dragTip; tip.SetToolTip(this, dragTip); }
            base.OnMouseMove(e);
            return;
        }
        int hit = HitNode(e.Location);
        bool onTrack = (hit < 0 && InTrackHitArea(e.Location));
        Cursor wantCur = (hit >= 0) ? Cursors.Hand : (onTrack ? Cursors.SizeWE : Cursors.Default);
        if (Cursor != wantCur) Cursor = wantCur;
        if (hit != hoverNodeIdx)
        {
            hoverNodeIdx = hit;
            ClearTimelineTip();
            if (hit >= 0 && Nodes != null && hit < Nodes.Count)
            {
                TimerChainNode nd = Nodes[hit];
                lastTip = "时间链事件 #" + (hit + 1) + "  " + nd.FormatTimeRange() + "\r\n" + nd.FormatEffects();
                tip.SetToolTip(this, lastTip);
            }
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (!draggingTrack)
        {
            ClearTimelineTip();
            if (hoverNodeIdx != -1) { hoverNodeIdx = -1; Invalidate(); }
            if (Cursor != Cursors.Default) Cursor = Cursors.Default;
        }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        int hit = HitNode(e.Location);
        if (hit >= 0)
        {
            SelectedNodeIndex = hit;
            Invalidate();
            if (NodeClicked != null) NodeClicked(hit);
            return;
        }
        if (InTrackHitArea(e.Location))
        {
            draggingTrack = true;
            Capture = true;
            Cursor = Cursors.SizeWE;
            int trackW = Math.Max(40, ClientSize.Width - TrackPadL - TrackPadR);
            int sec = XToSec(e.X, TrackPadL, trackW);
            if (SeekRequested != null) SeekRequested(sec);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (draggingTrack && e.Button == MouseButtons.Left)
        {
            ClearTimelineTip();
            draggingTrack = false;
            Capture = false;
            int hit = HitNode(e.Location);
            Cursor = (hit >= 0) ? Cursors.Hand : (InTrackHitArea(e.Location) ? Cursors.SizeWE : Cursors.Default);
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture && draggingTrack)
        {
            draggingTrack = false;
            ClearTimelineTip();
            Cursor = Cursors.Default;
        }
        base.OnMouseCaptureChanged(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (fTick != null) { fTick.Dispose(); fTick = null; }
            if (fTag != null) { fTag.Dispose(); fTag = null; }
            if (tip != null) { tip.Dispose(); tip = null; }
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// 现代自定义短语卡片：左侧主题色条 + 粗体标题 + 两行淡灰正文预览 + 动态微标签。
/// </summary>
public class CustomPhraseCard : Control
{
    public string TitleText = "";
    public string BodyText = "";
    public Color StripeColor = Color.FromArgb(37, 99, 235);
    public bool HasTargetPlaceholder = false;
    public bool IsMultiLine = false;
    public Image ThumbImage = null;
    public string ThumbPlaceholder = "图";
    public string CustomBadgeText = "";
    public int CustomBadgeTone = 0; // 0=蓝(本地静图) 1=绿(直链) 2=琥珀(GIF动图)
    public event MouseEventHandler CardRightClick;
    internal bool Starred;
    internal event Action ToggleStar;
    internal event Action<CustomEntry> MoveHere;
    [ThreadStatic] static CustomEntry draggedCard;
    [ThreadStatic] static int draggedIndex;
    internal int StoreIndex;
    bool dropTarget;
    Point pressPoint;
    bool starPress;

    bool hovered = false;
    bool pressed = false;
    Font fTitle, fPreview, fTag;

    public CustomPhraseCard()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
        Size = new Size(276, 86);
        Margin = new Padding(0, 0, 10, 10);
        Cursor = Cursors.Hand;
        fTitle = new Font("Microsoft YaHei UI", 9.8f, FontStyle.Bold);
        fPreview = new Font("Consolas", 8.3f, FontStyle.Regular);
        fTag = new Font("Microsoft YaHei UI", 7.4f, FontStyle.Regular);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        int w = ClientSize.Width, h = ClientSize.Height;
        g.Clear(Parent != null ? Parent.BackColor : ThemePalette.Surface);

        Rectangle card = new Rectangle(0, 0, w - 1, h - 1);
        Color bg = pressed ? ThemePalette.Selected : (hovered ? ThemePalette.Hover : ThemePalette.Elevated);
        Color border = hovered ? ThemePalette.Accent : ThemePalette.BorderSubtle;
        using (var br = new SolidBrush(bg))
            Native.FillRoundedRect(g, br, card, 8);
        using (var pen = new Pen(border, hovered ? 1.2f : 1f))
            Native.DrawRoundedRect(g, pen, card, 8);
        if (dropTarget)
        {
            int y = draggedIndex < StoreIndex ? h - 2 : 2;
            using (var marker = new Pen(ThemePalette.Accent, 3)) g.DrawLine(marker, 8, y, w - 8, y);
        }

        // 左侧色条
        using (var sb = new SolidBrush(StripeColor))
            Native.FillRoundedRect(g, sb, new Rectangle(3, 10, 3, Math.Max(12, h - 20)), 2);

        bool isImgCard = (ThumbImage != null || !string.IsNullOrEmpty(CustomBadgeText));
        int textX = 14;
        if (isImgCard)
        {
            Rectangle thumbBox = new Rectangle(12, 9, 68, Math.Max(24, h - 18));
            using (var tbg = new SolidBrush(ThemePalette.SurfaceAlt))
                Native.FillRoundedRect(g, tbg, thumbBox, 6);
            using (var tpen = new Pen(ThemePalette.BorderSubtle, 1f))
                Native.DrawRoundedRect(g, tpen, thumbBox, 6);

            if (ThumbImage != null)
            {
                try
                {
                    int iw = Math.Max(1, ThumbImage.Width);
                    int ih = Math.Max(1, ThumbImage.Height);
                    float maxW = thumbBox.Width - 6f;
                    float maxH = thumbBox.Height - 6f;
                    float sc = Math.Min(maxW / iw, maxH / ih);
                    int dw = Math.Max(1, (int)Math.Round(iw * sc));
                    int dh = Math.Max(1, (int)Math.Round(ih * sc));
                    int dx = thumbBox.X + (thumbBox.Width - dw) / 2;
                    int dy = thumbBox.Y + (thumbBox.Height - dh) / 2;
                    var oldInterp = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(ThumbImage, new Rectangle(dx, dy, dw, dh));
                    g.InterpolationMode = oldInterp;
                }
                catch { }
            }
            else
            {
                TextRenderer.DrawText(g, string.IsNullOrEmpty(ThumbPlaceholder) ? "图" : ThumbPlaceholder, fTag,
                    thumbBox, ThemePalette.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
            textX = thumbBox.Right + 8;
        }

        string tagTxt = "";
        Color tagBg = ThemePalette.AccentSoft;
        Color tagFg = ThemePalette.AccentSoftFg;
        if (!string.IsNullOrEmpty(CustomBadgeText))
        {
            tagTxt = CustomBadgeText;
            if (CustomBadgeTone == 1) { tagBg = ThemePalette.SuccessSoft; tagFg = ThemePalette.Success; }
            else if (CustomBadgeTone == 2) { tagBg = ThemePalette.WarningSoft; tagFg = ThemePalette.Warning; }
        }
        else if (HasTargetPlaceholder || IsMultiLine)
        {
            tagTxt = HasTargetPlaceholder ? "目标联动" : "多行宏";
            if (!HasTargetPlaceholder) { tagBg = ThemePalette.SuccessSoft; tagFg = ThemePalette.Success; }
        }

        // 标题
        int tagReserve = (tagTxt.Length > 0) ? 94 : 32;
        if (ToggleStar != null) UiIcons.Draw(g, NavIconKind.Star, new Rectangle(w - 25, 11, 16, 16), Starred ? ThemePalette.StarActive : ThemePalette.TextMuted, Starred);
        TextRenderer.DrawText(g, TitleText ?? "", fTitle,
            new Rectangle(textX, 9, Math.Max(32, w - textX - 4 - tagReserve), 22), ThemePalette.TextPrimary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        // 右上角微标签
        if (tagTxt.Length > 0)
        {
            Rectangle trc = new Rectangle(w - 90, 10, 56, 18);
            using (var tb = new SolidBrush(tagBg))
                Native.FillRoundedRect(g, tb, trc, 4);
            TextRenderer.DrawText(g, tagTxt, fTag, trc, tagFg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        // 正文预览（最多 2 行）
        string prev = (BodyText ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Trim();
        if (prev.Length == 0) prev = "（空内容）";
        if (prev.Length > 140) prev = prev.Substring(0, 140) + "…";
        TextRenderer.DrawText(g, prev, fPreview,
            new Rectangle(textX, h < 64 ? 30 : 34, Math.Max(32, w - textX - 10), h < 64 ? 21 : h - 42), ThemePalette.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { pressPoint = e.Location; starPress = e.X >= Width - 32 && e.Y < 35; pressed = true; Invalidate(); }
        else if (pressed) { pressed = false; Invalidate(); }
        base.OnMouseDown(e);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        bool leftClick = pressed && (e.Button == MouseButtons.Left) && ClientRectangle.Contains(e.Location);
        if (pressed) { pressed = false; Invalidate(); }
        base.OnMouseUp(e);
        if (leftClick && starPress && ToggleStar != null) { if (e.X >= Width - 32 && e.Y < 35) ToggleStar(); }
        else if (leftClick) OnClick(e);
        if (e.Button == MouseButtons.Right && CardRightClick != null)
            CardRightClick(this, e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!pressed || starPress || !(Tag is CustomEntry) || MoveHere == null || e.Button != MouseButtons.Left) return;
        if (Math.Abs(e.X - pressPoint.X) + Math.Abs(e.Y - pressPoint.Y) < 8) return;
        pressed = false;
        draggedCard = (CustomEntry)Tag;
        draggedIndex = StoreIndex;
        try { DoDragDrop(new DataObject("RX.CardId", draggedCard.Id), DragDropEffects.Move); }
        finally { draggedCard = null; }
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        if (MoveHere != null && draggedCard != null && draggedCard != Tag && e.Data.GetDataPresent("RX.CardId", false))
        {
            e.Effect = DragDropEffects.Move; dropTarget = true; Invalidate();
        }
    }

    protected override void OnDragLeave(EventArgs e)
    {
        dropTarget = false; Invalidate(); base.OnDragLeave(e);
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        dropTarget = false; Invalidate();
        base.OnDragDrop(e);
        if (MoveHere != null && draggedCard != null && draggedCard != Tag && e.Data.GetDataPresent("RX.CardId", false)) MoveHere(draggedCard);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (ThumbImage != null) { ThumbImage.Dispose(); ThumbImage = null; }
            if (fTitle != null) { fTitle.Dispose(); fTitle = null; }
            if (fPreview != null) { fPreview.Dispose(); fPreview = null; }
            if (fTag != null) { fTag.Dispose(); fTag = null; }
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// 底部可交互状态胶囊栏：每个状态块均可直接点击触发对应快捷操作。
/// </summary>
public class StatusPillBar : Control
{
    public class Pill
    {
        public string Key;
        public string Text;
        public Color DotColor;
        public bool RightAlign;
        public Action OnClick;
        public Action OnRightClick;
        public string Tooltip;
        internal Rectangle Bounds;
    }

    public readonly List<Pill> Pills = new List<Pill>();
    int hoverIdx = -1;
    Font fPill;
    ToolTip tip = new ToolTip();
    string lastTip = "";

    public StatusPillBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 32;
        fPill = new Font("Microsoft YaHei UI", 8.3f, FontStyle.Regular);
        tip.InitialDelay = 250;
    }

    public Pill Find(string key)
    {
        for (int i = 0; i < Pills.Count; i++)
            if (Pills[i].Key == key) return Pills[i];
        return null;
    }

    void ComputeBounds(Graphics g)
    {
        int xLeft = 8;
        int xRight = ClientSize.Width - 8;
        int h = ClientSize.Height;
        int ph = Math.Max(20, h - 8);
        int py = (h - ph) / 2;

        for (int i = 0; i < Pills.Count; i++)
        {
            Pill p = Pills[i];
            if (p.RightAlign) continue;
            Size sz = TextRenderer.MeasureText(g, p.Text ?? "", fPill);
            int pw = sz.Width + 24;
            p.Bounds = new Rectangle(xLeft, py, pw, ph);
            xLeft += pw + 6;
        }
        for (int i = Pills.Count - 1; i >= 0; i--)
        {
            Pill p = Pills[i];
            if (!p.RightAlign) continue;
            Size sz = TextRenderer.MeasureText(g, p.Text ?? "", fPill);
            int pw = sz.Width + 24;
            xRight -= pw;
            p.Bounds = new Rectangle(xRight, py, pw, ph);
            xRight -= 6;
        }
        foreach (var pill in Pills)
            if (!pill.RightAlign && pill.Bounds.Right > xRight) pill.Bounds = Rectangle.Empty;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(ThemePalette.SurfaceAlt);
        using (var pen = new Pen(ThemePalette.BorderSubtle, 1f))
            g.DrawLine(pen, 0, 0, ClientSize.Width, 0);

        ComputeBounds(g);
        SmoothingMode oldSm = g.SmoothingMode;
        for (int i = 0; i < Pills.Count; i++)
        {
            Pill p = Pills[i];
            if (p.Bounds.IsEmpty || p.Bounds.Right < 0 || p.Bounds.Left > ClientSize.Width) continue;
            bool hov = (i == hoverIdx && p.OnClick != null);
            if (hov)
                using (var br = new SolidBrush(ThemePalette.Hover)) Native.FillRoundedRect(g, br, p.Bounds, 5);
            if (i > 0 && !p.RightAlign)
                using (var bp = new Pen(ThemePalette.Border, 1f))
                    g.DrawLine(bp, p.Bounds.Left - 3, p.Bounds.Top + 6, p.Bounds.Left - 3, p.Bounds.Bottom - 6);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var db = new SolidBrush(p.DotColor))
                g.FillEllipse(db, p.Bounds.X + 7, p.Bounds.Y + (p.Bounds.Height - 6) / 2, 6, 6);
            g.SmoothingMode = oldSm;

            TextRenderer.DrawText(g, p.Text ?? "", fPill,
                new Rectangle(p.Bounds.X + 16, p.Bounds.Y, p.Bounds.Width - 20, p.Bounds.Height),
                hov ? ThemePalette.TextPrimary : ThemePalette.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int next = -1;
        for (int i = 0; i < Pills.Count; i++)
        {
            if (Pills[i].Bounds.Contains(e.Location)) { next = i; break; }
        }
        if (next != hoverIdx)
        {
            hoverIdx = next;
            Cursor = (next >= 0 && Pills[next].OnClick != null) ? Cursors.Hand : Cursors.Default;
            string want = (next >= 0) ? (Pills[next].Tooltip ?? "") : "";
            if (want != lastTip) { lastTip = want; tip.SetToolTip(this, want); }
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hoverIdx != -1) { hoverIdx = -1; Cursor = Cursors.Default; Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return;
        for (int i = 0; i < Pills.Count; i++)
        {
            if (Pills[i].Bounds.Contains(e.Location))
            {
                var action = e.Button == MouseButtons.Right ? Pills[i].OnRightClick : Pills[i].OnClick;
                if (action != null) action();
                return;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (fPill != null) { fPill.Dispose(); fPill = null; }
            if (tip != null) { tip.Dispose(); tip = null; }
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// 方案按 3 列排布，每页显示 6 套。
/// </summary>
public class CrosshairPresetStrip : Control
{
    public List<CrosshairPreset> Presets = new List<CrosshairPreset>();
    public int ActiveIndex = -1;
    readonly VScrollBar scroll = new VScrollBar();
    int Rows { get { return Math.Max(1, (Height + GapY) / (CardH + GapY)); } }
    int LastTop { get { return Math.Max(0, (Presets.Count + Cols - 1) / Cols - Rows); } }
    public int FirstIndex { get { return scroll.Value * Cols; } }
    int Capacity { get { return Rows * Cols; } }

    public void RefreshRange(int reveal)
    {
        int top = Math.Min(scroll.Value, LastTop);
        scroll.Maximum = LastTop + Rows - 1;
        scroll.LargeChange = Rows;
        scroll.Visible = LastTop > 0;
        if (reveal >= 0 && reveal < Presets.Count)
            top = Math.Max(reveal / Cols - Rows + 1, Math.Min(top, reveal / Cols));
        scroll.Value = top;
        Invalidate();
    }

    void ScrollRows(int delta)
    {
        scroll.Value = Math.Max(0, Math.Min(LastTop, scroll.Value + delta));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        ScrollRows(-Math.Sign(e.Delta));
        var handled = e as HandledMouseEventArgs;
        if (handled != null) handled.Handled = true;
        base.OnMouseWheel(e);
    }

    public event Action<int> PresetClicked;
    public event Action<int, Point> PresetContextRequested;
    public event Action<int, int> PresetMoved;
    int pressed = -1, pageDirection;
    Point down;
    bool dragging;
    readonly System.Windows.Forms.Timer turn = new System.Windows.Forms.Timer { Interval = 550 };

    Font fTitle, fTitleBold;
    ToolTip tip;
    int hoverIdx = -1;
    string lastTip = "";

    const int Cols = 3;
    int CardH { get { return Height < 120 ? 34 : Height < 200 ? 50 : 60; } }
    const int GapX = 6;
    const int GapY = 6;

    public CrosshairPresetStrip()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        fTitle = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
        fTitleBold = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        tip = new ToolTip();
        tip.InitialDelay = 350;
        scroll.Dock = DockStyle.Right;
        Controls.Add(scroll);
        scroll.ValueChanged += delegate {
            hoverIdx = -1; lastTip = ""; tip.SetToolTip(this, ""); Invalidate();
        };
        Resize += delegate { RefreshRange(ActiveIndex); };
        turn.Tick += delegate {
            if (!dragging || pageDirection == 0) { turn.Stop(); return; }
            ScrollRows(pageDirection);
            hoverIdx = HitTest(PointToClient(MousePosition));
            Invalidate();
        };
    }

    public Rectangle GetCardRect(int idx)
    {
        idx -= FirstIndex;
        if (idx < 0 || idx >= Capacity) return Rectangle.Empty;
        int w = Math.Max(120, ClientSize.Width - (LastTop > 0 ? scroll.Width + 4 : 0));
        int cardW = Math.Max(48, (w - GapX * (Cols - 1)) / Cols);
        int row = idx / Cols;
        int col = idx % Cols;
        int x = col * (cardW + GapX);
        if (col == Cols - 1) cardW = Math.Max(cardW, w - x);
        int y = row * (CardH + GapY);
        return new Rectangle(x, y, cardW, CardH);
    }

    public int HitTest(Point pt)
    {
        int count = Presets != null ? Math.Min(FirstIndex + Capacity, Presets.Count) : 0;
        for (int i = FirstIndex; i < count; i++)
        {
            if (GetCardRect(i).Contains(pt)) return i;
        }
        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent != null ? Parent.BackColor : ThemePalette.SurfaceAlt);
        if (Presets == null || Presets.Count == 0) return;

        int count = Math.Min(FirstIndex + Capacity, Presets.Count);
        for (int i = FirstIndex; i < count; i++)
        {
            CrosshairPreset p = Presets[i];
            Rectangle rc = GetCardRect(i);
            bool active = (i == ActiveIndex);
            bool hover = (i == hoverIdx);

            Color bg = active ? ThemePalette.AccentSoft : (hover ? ThemePalette.Hover : ThemePalette.Surface);
            Color edge = dragging && hover ? ThemePalette.Warning : active ? ThemePalette.Accent : (hover ? ThemePalette.BorderFocus : ThemePalette.BorderSubtle);
            using (var br = new SolidBrush(bg))
                Native.FillRoundedRect(g, br, rc, 6);
            using (var pen = new Pen(edge, active ? 1.5f : 1f))
                Native.DrawRoundedRect(g, pen, new Rectangle(rc.X, rc.Y, rc.Width - 1, rc.Height - 1), 6);

            int side = Math.Min(rc.Height - 10, rc.Width < 145 ? 32 : 42);
            var iconBox = new Rectangle(rc.X + 6, rc.Y + (rc.Height - side) / 2, side, side);
            CrosshairPreset.DrawMiniIcon(g, p, iconBox);

            int rightReserve = p.Starred ? 22 : 6;
            if (p.Starred) TextRenderer.DrawText(g, "★", fTitleBold, new Rectangle(rc.Right - 23, rc.Y, 21, rc.Height), ThemePalette.Warning,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            var textRect = new Rectangle(iconBox.Right + 6, rc.Y, Math.Max(10, rc.Right - iconBox.Right - 6 - rightReserve), rc.Height);
            TextRenderer.DrawText(g, p.Name ?? "", active ? fTitleBold : fTitle, textRect,
                active ? ThemePalette.AccentSoftFg : ThemePalette.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        pressed = HitTest(e.Location); down = e.Location;
        if (pressed >= 0) Capture = true;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) { turn.Stop(); pressed = -1; dragging = false; pageDirection = 0; Invalidate(); }
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int next = HitTest(e.Location);
        if (pressed >= 0 && Capture)
        {
            if (Math.Abs(e.X - down.X) >= 5 || Math.Abs(e.Y - down.Y) >= 5) dragging = true;
            if (dragging)
            {
                pageDirection = e.Y < 14 && scroll.Value > 0 ? -1 : e.Y >= Height - 14 && scroll.Value < LastTop ? 1 : 0;
                turn.Enabled = pageDirection != 0 && ClientRectangle.Contains(e.Location);
                tip.SetToolTip(this, ""); lastTip = "";
                Cursor = Cursors.SizeAll; hoverIdx = next; Invalidate();
                base.OnMouseMove(e); return;
            }
        }
        if (next != hoverIdx)
        {
            hoverIdx = next;
            Cursor = (next >= 0) ? Cursors.Hand : Cursors.Default;
            string want = "";
            if (next >= 0 && Presets != null && next < Presets.Count)
                want = Presets[next].Name + "\n" + Presets[next].DescribeSummary() + "\n单击切换 · 右键星标或管理 · 拖动排序" + (LastTop > 0 ? "\n滚轮浏览 · 拖至上下边缘滚动" : "");
            if (want != lastTip) { lastTip = want; tip.SetToolTip(this, want); }
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hoverIdx != -1) { hoverIdx = -1; Cursor = Cursors.Default; Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        int idx = HitTest(e.Location);
        int from = pressed;
        bool moved = dragging;
        turn.Stop(); pressed = -1; dragging = false; pageDirection = 0;
        Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
        hoverIdx = -1; Invalidate();
        if (e.Button == MouseButtons.Left && moved && from >= 0 && PresetMoved != null)
        {
            if (idx < 0 && ClientRectangle.Contains(e.Location) && FirstIndex + Capacity > Presets.Count)
                for (int i = Presets.Count; i < FirstIndex + Capacity; i++)
                    if (GetCardRect(i).Contains(e.Location)) idx = Presets.Count - 1;
            if (idx >= 0 && idx != from) PresetMoved(from, idx);
        }
        else if (idx >= 0)
        {
            if (e.Button == MouseButtons.Left && from == idx && PresetClicked != null)
                PresetClicked(idx);
            else if (e.Button == MouseButtons.Right && PresetContextRequested != null)
                PresetContextRequested(idx, PointToScreen(e.Location));
        }
        base.OnMouseUp(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            turn.Dispose();
            if (fTitle != null) { fTitle.Dispose(); fTitle = null; }
            if (fTitleBold != null) { fTitleBold.Dispose(); fTitleBold = null; }
            if (tip != null) { tip.Dispose(); tip = null; }
        }
        base.Dispose(disposing);
    }
}
