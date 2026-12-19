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
    bool favoritesReadFailed;
    void LoadFavs()
    {
        string[] loaded = ServerListService.LoadFavorites(paths.Favorites);
        favoritesReadFailed = loaded == null;
        if (!favoritesReadFailed) favList = loaded;
    }
    bool SaveFavs() { return !favoritesReadFailed && ServerListService.SaveFavorites(paths.Favorites, favList); }

    int laidW = -1, laidH = -1;

    void LayoutJoin()
    {
        if (pJoinPanel == null) return;
        int W = pJoinPanel.ClientSize.Width;
        int H = pJoinPanel.ClientSize.Height;
        laidW = W;
        laidH = H;
        if (W < 360) W = 360;
        if (H < 260) H = 260;

        int m = JoinModeIdx;
        if (btnAuto != null) btnAuto.SetBounds(8, 4, 156, 38);
        if (lblMode != null) lblMode.SetBounds(168, 13, 56, 22);
        if (segJoinMode != null) segJoinMode.SetBounds(226, 8, 168, 30);
        if (btnGuide != null) btnGuide.SetBounds(400, 10, 26, 26);
        int optW = Math.Max(200, W - 16);
        if (m == 3)
        {
            if (chkOcr != null) chkOcr.SetBounds(434, 12, Math.Max(120, Math.Min(164, W - 440)), 24);
            if (pnlSlotOpts != null)
            {
                pnlSlotOpts.SetBounds(8, 44, optW, 62);
                if (lblSlotMethod != null)
                {
                    lblSlotMethod.Visible = true;
                    lblSlotMethod.SetBounds(12, 36, Math.Max(160, optW - 24), 20);
                }
            }
        }
        else
        {
            if (lblSpeed != null) lblSpeed.SetBounds(432, 13, 80, 22);
            if (cmbSpeed != null) cmbSpeed.SetBounds(512, 10, 78, 26);
            if (chkOcr != null) chkOcr.SetBounds(596, 12, Math.Max(120, Math.Min(164, W - 600)), 24);
            if (pnlLegacyOpts != null)
            {
                pnlLegacyOpts.SetBounds(8, 44, optW, 62);
                if (lblLegacyHintMini != null)
                {
                    bool showMini = (optW >= 540);
                    lblLegacyHintMini.Visible = showMini;
                    if (showMini) lblLegacyHintMini.SetBounds(372, 8, optW - 380, 20);
                }
                if (lblLegacyWarn != null) lblLegacyWarn.SetBounds(12, 36, Math.Max(160, optW - 24), 20);
            }
        }

        bool expand = joinOptionsOpen || m != 3;
        pnlSlotOpts.Visible = m == 3 && expand;
        btnJoinOptions.Visible = m == 3;
        btnJoinOptions.Text = expand ? "收起设置  ▲" : "进服设置  ▼";
        btnJoinOptions.SetBounds(W - 116, 7, 108, 32);
        btnJoinAlerts.Visible = m == 3;
        btnJoinAlerts.SetBounds(W - 228, 7, 106, 32);
        joinSummary.Visible = m == 3 && !expand && W >= 756;
        joinSummary.SetBounds(435, 12, Math.Max(0, W - 670), 24);
        int bar2Y = expand ? 114 : 52;
        int listTop = bar2Y + 38;
        bool tap = m == 0;
        serverSearch.Visible = serverFilter.Visible = btnServerAdd.Visible = !tap;
        int bx = W - 8;
        btnRefreshFav.SetBounds(bx - 104, bar2Y, 104, 30);
        btnSyncSrv.SetBounds(bx - 198, bar2Y, 88, 30);
        btnUncheckAll.SetBounds(bx - 276, bar2Y, 72, 30);
        btnCheckAll.SetBounds(bx - 340, bar2Y, 58, 30);
        int filterRight = bx - (m == 1 ? 206 : 348);
        serverFilter.SetBounds(filterRight - 121, bar2Y + 3, 121, 26);
        serverSearch.SetBounds(8, bar2Y + 3, Math.Max(120, filterRight - 146), 26);
        bool add = !tap && serverAddOpen;
        btnServerAdd.Text = add ? "收起添加栏" : "＋ 添加服务器";
        lblNewIp.Visible = txtNewIp.Visible = lblNewAlias.Visible = txtNewAlias.Visible = btnAddFav.Visible = btnPasteFav.Visible = add;
        int hintY = H - 46;
        int ipY = hintY - 34;
        lblJoinHint.SetBounds(8, hintY + 2, W - 16, 42);
        lblListHint.SetBounds(8, ipY + 5, W - 306, 24);
        btnServerAdd.SetBounds(W - 290, ipY, 106, 30);
        btnEditFav.SetBounds(W - 178, ipY, 76, 30);
        btnDelFav.SetBounds(W - 96, ipY, 88, 30);
        if (add)
        {
            ipY -= 36;
            lblNewIp.SetBounds(8, ipY + 6, 54, 22);
            txtNewIp.SetBounds(64, ipY + 2, 204, 26);
            lblNewAlias.SetBounds(276, ipY + 6, 46, 22);
            txtNewAlias.SetBounds(322, ipY + 2, Math.Max(110, W - 554), 26);
            btnAddFav.SetBounds(W - 224, ipY, 104, 30);
            btnPasteFav.SetBounds(W - 114, ipY, 106, 30);
        }
        if (tap) listTop = 116;
        int listBottom = (m == 0) ? (hintY - 8) : (ipY - 10);
        int listH = Math.Max(80, listBottom - listTop);
        if (lblTapGuide != null) lblTapGuide.SetBounds(8, listTop, W - 16, listH);
        if (lvSrv != null) lvSrv.SetBounds(8, listTop, W - 16, listH);
        if (lvSrv != null && lvSrv.Columns.Count == 7)
        {
            // 先为服名留出辨识空间，剩余宽度再逐步还给地图、地址等列。
            int usable = W - 16 - SystemInformation.VerticalScrollBarWidth - 4;
            int extra = Math.Max(0, usable - 700);
            int wAlias = 102 + Math.Min(12, extra / 20);
            int wMap = 66 + Math.Min(48, extra / 10);
            int wRound = 136;
            int wPing = 54 + Math.Min(8, extra / 32);
            int wPl = 98 + Math.Min(24, extra / 16);
            int wAddr = 88 + Math.Min(76, extra / 3);
            int wReal = Math.Max(144, usable - wAlias - wMap - wRound - wPing - wPl - wAddr);
            lvSrv.Columns[0].Width = wAlias;
            lvSrv.Columns[1].Width = wReal;
            lvSrv.Columns[2].Width = wMap;
            lvSrv.Columns[3].Width = wRound;
            lvSrv.Columns[4].Width = wPing;
            lvSrv.Columns[5].Width = wPl;
            lvSrv.Columns[6].Width = wAddr;
        }
        else if (lvSrv != null && lvSrv.Columns.Count == 4)
        {
            int wAddr = 156, wPl = 104, wAlias = 106;
            int wReal = W - 16 - wAddr - wPl - wAlias - 26;
            if (wReal < 160) wReal = 160;
            lvSrv.Columns[0].Width = wAlias;
            lvSrv.Columns[1].Width = wReal;
            lvSrv.Columns[2].Width = wPl;
            lvSrv.Columns[3].Width = wAddr;
        }
    }

    int SelectedFavIndex()
    {
        if (lvSrv == null || lvSrv.SelectedIndices.Count == 0) return -1;
        if (lvSrv.FocusedItem != null && lvSrv.FocusedItem.Selected) return serverRows.IndexOf(lvSrv.FocusedItem);
        return serverRows.IndexOf(lvSrv.SelectedItems[0]);
    }

    List<int> SelectedIndexList()
    {
        var list = new List<int>();
        if (lvSrv == null) return list;
        foreach (ListViewItem it in lvSrv.SelectedItems) list.Add(serverRows.IndexOf(it));
        list.Sort();
        return list;
    }

    string SelectedAddr()
    {
        int i = SelectedFavIndex();
        if (i < 0 || i >= serverRows.Count) return "";
        return Convert.ToString(serverRows[i].Tag);
    }

    void FillSrvList() { FillSrvList(null); }

    void FillSrvList(string selectAddr)
    {
        if (lvSrv == null) return;

        Interlocked.Increment(ref favVersion);
        favPending = 0;
        favDirty = false;
        if (btnRefreshFav != null) { btnRefreshFav.Enabled = true; btnRefreshFav.Text = "↻ 刷新人数"; }

        var checks = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        string oldSel = SelectedAddr();
        foreach (var row in serverRows) checks[(string)row.Tag] = row.Checked;
        serverRows.Clear();
        if (retryTimer != null) retryTimer.Stop();
        retryList.Clear();
        if (string.IsNullOrEmpty(selectAddr)) selectAddr = oldSel;

        suppressListCheck = true;
        lvSrv.BeginUpdate();
        lvSrv.Items.Clear();
        favCount = new int[favList.Length];
        favMax = new int[favList.Length];
        favName = new string[favList.Length];
        favMap = new string[favList.Length];
        favPing = new int[favList.Length];
        for (int i = 0; i < favList.Length; i++)
        {
            favCount[i] = -2;      // -2 = 还没查过（显示 —），-1 = 查询失败
            favMax[i] = 0;
            favName[i] = "";
            favMap[i] = "";
            favPing[i] = -1;
            string addr = ServerListService.AddrOf(favList[i]);
            string[] parts = favList[i].Split('|');
            string nm = (parts.Length > 1) ? parts[1].Trim() : "";
            string cached = (parts.Length > 2) ? parts[2].Trim() : "";
            if (cached.Length > 0) favName[i] = cached;

            var it = new ListViewItem(nm);
            it.UseItemStyleForSubItems = false;
            it.SubItems.Add(cached.Length > 0 ? cached : "—");
            it.SubItems.Add("—");
            it.SubItems.Add("—");
            it.SubItems.Add("—");
            it.SubItems.Add("—");
            it.SubItems.Add(addr);
            it.Tag = addr;
            bool want;
            if (chkPrefAuthoritative) want = chkPref.Contains(addr);   // 刚读完 ini：以文件为准
            else if (checks.ContainsKey(addr)) want = checks[addr];    // 运行中重建：保持现状
            else if (chkPrefLoaded) want = chkPref.Contains(addr);
            else want = false;                                         // 新服务器需明确勾选
            it.Checked = want;
            serverRows.Add(it);
            lvSrv.Items.Add(it);
            UpdateSrvRow(i);
        }
        lvSrv.EndUpdate();
        suppressListCheck = false;
        chkPrefAuthoritative = false;

        int sel = -1;
        for (int i = 0; i < lvSrv.Items.Count; i++)
            if (string.Equals(Convert.ToString(lvSrv.Items[i].Tag), selectAddr, StringComparison.OrdinalIgnoreCase)) { sel = i; break; }
        pendingSelAddr = "";
        if (sel >= 0)
        {
            lvSrv.Items[sel].Selected = true;
            lvSrv.Items[sel].Focused = true;
            lvSrv.EnsureVisible(sel);
            pendingSelAddr = Convert.ToString(lvSrv.Items[sel].Tag);
        }
        FilterServers();
        SyncActiveTargets();
        UpdateJoinHint();
        RefreshTimerAutoServerCombo();
    }

    void UpdateSrvRow(int i)
    {
        if (lvSrv == null || i < 0 || i >= serverRows.Count || i >= favCount.Length || i >= favList.Length) return;
        ListViewItem it = serverRows[i];
        it.UseItemStyleForSubItems = false;

        string[] parts = favList[i].Split('|');
        string alias = (parts.Length > 1) ? parts[1].Trim() : "";
        string addr = parts[0].Trim();
        bool isCurrentTarget = (joinSession.Typing || joinSession.Watching) && joinSession.Active && !string.IsNullOrEmpty(joinSession.CurrentAddress)
            && string.Equals(addr, joinSession.CurrentAddress, StringComparison.OrdinalIgnoreCase);

        string col0 = isCurrentTarget ? ("▶ " + (alias.Length > 0 ? alias : "目标服")) : alias;
        if (it.SubItems[0].Text != col0) it.SubItems[0].Text = col0;
        Color rowBg = IsDark ? Color.FromArgb(13, 17, 23) : Color.White;
        it.BackColor = rowBg;
        it.SubItems[0].BackColor = rowBg;
        it.SubItems[1].BackColor = rowBg;
        it.SubItems[2].BackColor = rowBg;
        it.SubItems[4].BackColor = rowBg;
        it.SubItems[6].BackColor = rowBg;
        it.SubItems[0].ForeColor = isCurrentTarget
            ? (IsDark ? Color.FromArgb(88, 166, 255) : Color.FromArgb(24, 64, 128))
            : (IsDark ? Color.FromArgb(230, 237, 243) : Color.FromArgb(30, 41, 59));
        it.SubItems[0].Font = TrackFont("Microsoft YaHei UI", 9f, isCurrentTarget ? FontStyle.Bold : FontStyle.Regular);

        string rname = (i < favName.Length && favName[i] != null) ? favName[i].Trim() : "";
        if (rname.Length == 0) rname = "—";
        if (it.SubItems[1].Text != rname) it.SubItems[1].Text = rname;
        it.SubItems[1].ForeColor = IsDark ? Color.FromArgb(201, 209, 217) : Color.FromArgb(51, 65, 85);

        // 地图列
        string mp = (i < favMap.Length && !string.IsNullOrEmpty(favMap[i])) ? favMap[i] : "—";
        if (it.SubItems[2].Text != mp) it.SubItems[2].Text = mp;
        it.SubItems[2].ForeColor = ThemePalette.TextSecondary;
        string details = (rname == "—" ? "" : rname + "\r\n") + (mp == "—" ? "" : mp + "  ·  ") + addr;

        // 回合列（状态站中转缓存 + 本地秒推算）
        ApplySrvRoundSubItem(addr, it, rowBg, System.Diagnostics.Stopwatch.GetTimestamp());

        // 延迟列
        int ping = (i < favPing.Length) ? favPing[i] : -1;
        string pingTxt = (ping > 0) ? (ping + "ms") : "—";
        if (it.SubItems[4].Text != pingTxt) it.SubItems[4].Text = pingTxt;
        it.SubItems[4].ForeColor = (ping <= 0) ? ThemePalette.TextMuted
            : (ping < 65 ? ThemePalette.Success : (ping < 140 ? ThemePalette.Warning : ThemePalette.Danger));

        string txt;
        Color fg;
        Color bg = rowBg;
        bool boldCount = false;
        int[] capTag = null;
        if (favCount[i] == -3)
        {
            txt = "查询中…";
            fg = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(100, 116, 139);
        }
        else if (favCount[i] == -2)
        {
            txt = "—";
            fg = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(140, 148, 160);
        }
        else if (favCount[i] < 0)
        {
            txt = "超时/失败";
            fg = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(140, 148, 160);
        }
        else
        {
            bool full = favMax[i] > 0 && favCount[i] >= favMax[i];
            bool eligible = JoinSession.IsSlotAvailable(favCount[i], favMax[i], JoinSession.SlotMinFreeForVip(slotHasVip == 1));
            bool waiting = eligible && HoldLastRound(addr);
            txt = favCount[i] + "/" + favMax[i] + (full ? " 满员" : waiting ? " 暂缓" : eligible ? " 可进" : " 预留");
            capTag = new int[] { favCount[i], favMax[i] };
            if (IsDark)
            {
                fg = full ? Color.FromArgb(255, 161, 152) : Color.FromArgb(126, 231, 135);
                bg = full ? Color.FromArgb(68, 28, 34) : Color.FromArgb(22, 58, 38);
            }
            else
            {
                fg = full ? Color.FromArgb(185, 28, 28) : Color.FromArgb(21, 128, 61);
                bg = full ? Color.FromArgb(254, 226, 226) : Color.FromArgb(220, 252, 231);
            }
            if (waiting || (!full && !eligible)) { fg = ThemePalette.Warning; bg = ThemePalette.WarningSoft; }
            boldCount = true;
            details += "\r\n" + JoinSession.SlotHint(favCount[i], favMax[i], slotHasVip == 1, waiting);
        }
        if (it.ToolTipText != details) it.ToolTipText = details;
        if (it.SubItems[5].Text != txt) it.SubItems[5].Text = txt;
        it.SubItems[5].ForeColor = fg;
        it.SubItems[5].BackColor = bg;
        it.SubItems[5].Tag = capTag;
        it.SubItems[5].Font = TrackFont("Microsoft YaHei UI", 9f, boldCount ? FontStyle.Bold : FontStyle.Regular);

        it.SubItems[6].ForeColor = IsDark ? Color.FromArgb(139, 148, 158) : Color.FromArgb(100, 116, 139);
        if (lvSrv.IsHandleCreated && it.ListView == lvSrv) lvSrv.Invalidate(it.Bounds);
    }

    bool ApplySrvRoundSubItem(string addr, ListViewItem it, Color rowBg, long nowTicks)
    {
        if (it == null || it.SubItems.Count < 4) return false;
        ServerRoundState st = null;
        if (!string.IsNullOrEmpty(addr)) srvRoundMap.TryGetValue(addr, out st);
        int kind;
        string rtxt = ServerStatusService.FormatRoundCell(st, nowTicks, out kind);
        Color rfg = ThemePalette.TextMuted;
        Color rbg = rowBg;
        bool rbold = false;
        if (kind == 1)
        {
            rfg = IsDark ? Color.FromArgb(125, 190, 255) : Color.FromArgb(24, 78, 148);
        }
        else if (kind == 3)
        {
            rfg = IsDark ? Color.FromArgb(255, 209, 103) : Color.FromArgb(145, 85, 0);
            rbg = IsDark ? Color.FromArgb(60, 46, 20) : Color.FromArgb(255, 247, 215);
            rbold = true;
        }
        else if (kind == 2)
        {
            rfg = IsDark ? Color.FromArgb(253, 186, 116) : Color.FromArgb(194, 65, 12);
            rbg = IsDark ? Color.FromArgb(72, 34, 24) : Color.FromArgb(255, 237, 213);
            rbold = true;
        }

        var sub = it.SubItems[3];
        bool changed = (sub.Text != rtxt) || (sub.BackColor != rbg) || (sub.ForeColor != rfg);
        if (sub.Text != rtxt) sub.Text = rtxt;
        sub.ForeColor = rfg;
        sub.BackColor = rbg;
        sub.Font = TrackFont("Microsoft YaHei UI", 8.8f, rbold ? FontStyle.Bold : FontStyle.Regular);
        return changed;
    }

    void RefreshSrvRoundCells()
    {
        for (int i = 0; i < serverRows.Count; i++)
        {
            var item = serverRows[i];
            if (item.SubItems.Count < 6 || i >= favCount.Length || favCount[i] < 0) continue;
            bool waiting = JoinSession.IsSlotAvailable(favCount[i], favMax[i], JoinSession.SlotMinFreeForVip(slotHasVip == 1))
                && HoldLastRound((string)item.Tag);
            if (waiting != item.SubItems[5].Text.EndsWith(" 暂缓")) UpdateSrvRow(i);
        }
        if (lvSrv == null || lvSrv.Items.Count == 0) return;
        Color rowBg = IsDark ? Color.FromArgb(13, 17, 23) : Color.White;
        long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < lvSrv.Items.Count; i++)
        {
            ListViewItem it = lvSrv.Items[i];
            string addr = Convert.ToString(it.Tag) ?? "";
            if (ApplySrvRoundSubItem(addr, it, rowBg, nowTicks) && lvSrv.IsHandleCreated)
            {
                try
                {
                    if (it.SubItems.Count > 3) lvSrv.Invalidate(it.SubItems[3].Bounds);
                }
                catch { }
            }
        }
    }

    void RefreshServerStatusAsync(bool force)
    {
        DateTime now = DateTime.Now;
        if (!force && srvStatusBackoffUntil > now) return;
        if (force && lastSrvStatusAt != DateTime.MinValue && (now - lastSrvStatusAt).TotalSeconds < 5.0) return;
        double minIntervalSec = (srvStatusFallbackMode ? 30.0 : 20.0) + statusExtraSeconds;
        if (!force && lastSrvStatusAt != DateTime.MinValue && (now - lastSrvStatusAt).TotalSeconds < minIntervalSec) return;
        if (Interlocked.CompareExchange(ref srvStatusBusy, 1, 0) != 0) return;

        lastSrvStatusAt = now;
        statusExtraSeconds = statusJitter.NextDouble() * 3;
        ThreadPool.QueueUserWorkItem(delegate
        {
            Dictionary<string, ServerRoundState> parsed = null;
            bool usedFallback = false;
            string errMsg = null;
            try
            {
                long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                parsed = ServerStatusService.FetchServerStatusWithFallback(
                    delegate(string targetUrl) { return HttpGetStatusText(targetUrl, 8000); },
                    nowTicks, out usedFallback, out errMsg, srvStatusRoutes);
                if (parsed != null)
                {
                    long received = System.Diagnostics.Stopwatch.GetTimestamp();
                    foreach (ServerRoundState state in parsed.Values) state.ReceivedTicks = received;
                }
            }
            catch (Exception ex)
            {
                errMsg = ex.Message;
            }

            if (isClosing || IsDisposed)
            {
                Interlocked.Exchange(ref srvStatusBusy, 0);
                return;
            }

            SafeBeginInvoke(delegate
            {
                Interlocked.Exchange(ref srvStatusBusy, 0);
                if (parsed == null)
                {
                    srvStatusBackoffUntil = DateTime.Now.AddSeconds(30);
                    Native.Log("srv status failed: " + (errMsg ?? "empty"));
                    return;
                }
                srvStatusBackoffUntil = DateTime.MinValue;
                if (usedFallback && !srvStatusFallbackMode)
                    Native.Log("srv status fallback to direct (" + errMsg + ")");
                else if (!usedFallback && srvStatusFallbackMode)
                    Native.Log("srv status recovered to proxy");
                srvStatusFallbackMode = usedFallback;
                string target = timerAutoSync ? GetTimerAutoTargetAddr() : "";
                ServerStatusService.MergeServerRoundStates(srvRoundMap, parsed, delegate(ServerRoundState sample, string decision, int delta)
                {
                    if (!string.Equals(sample.Key, target, StringComparison.OrdinalIgnoreCase)) return;
                    Native.Log("timer sync " + decision + " delta=" + delta + " raw=" + sample.RoundTimeLeft
                        + " age=" + sample.CacheAgeSec + " offset=" + timerAutoOffsetSec
                        + " route=" + (sample.Direct ? "direct" : "proxy") + " ms=" + sample.RequestMs);
                });
                if (serverFilter.SelectedIndex >= 4) FilterServers();
                RefreshSrvRoundCells();
                if (timerAutoSync) SyncTimerFromServerStatus(false);
                UpdateJoinHint();
            });
        });
    }

    void RefreshActiveTargetRowHighlight()
    {
        if (lvSrv == null) return;
        for (int i = 0; i < serverRows.Count && i < favList.Length; i++)
            UpdateSrvRow(i);
    }

    void SortSrvListByColumn(int col)
    {
        if (srvSortCol == col) srvSortAsc = !srvSortAsc;
        else { srvSortCol = col; srvSortAsc = true; }
        FilterServers();
        SaveSettings();
    }

    int[] ServerOrder()
    {
        int col = srvSortCol, n = serverRows.Count;
        long sortTime = System.Diagnostics.Stopwatch.GetTimestamp();
        int[] order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;

        Array.Sort(order, delegate(int a, int b)
        {
            bool first = serverStars.Contains((string)serverRows[a].Tag), second = serverStars.Contains((string)serverRows[b].Tag);
            if (first != second) return first ? -1 : 1;
            if (col < 0) return a.CompareTo(b);
            int cmp = 0;
            if (col == 0)
            {
                string[] pa = favList[a].Split('|');
                string[] pb = favList[b].Split('|');
                string aa = pa.Length > 1 ? pa[1] : "";
                string ab = pb.Length > 1 ? pb[1] : "";
                cmp = string.Compare(aa, ab, StringComparison.CurrentCultureIgnoreCase);
            }
            else if (col == 1)
            {
                string na = a < favName.Length ? (favName[a] ?? "") : "";
                string nb = b < favName.Length ? (favName[b] ?? "") : "";
                cmp = string.Compare(na, nb, StringComparison.CurrentCultureIgnoreCase);
            }
            else if (col == 2)
            {
                string ma = a < favMap.Length ? (favMap[a] ?? "") : "";
                string mb = b < favMap.Length ? (favMap[b] ?? "") : "";
                cmp = string.Compare(ma, mb, StringComparison.OrdinalIgnoreCase);
            }
            else if (col == 3)
            {
                ServerRoundState sa = null, sb = null;
                srvRoundMap.TryGetValue(ServerListService.AddrOf(favList[a]), out sa);
                srvRoundMap.TryGetValue(ServerListService.AddrOf(favList[b]), out sb);
                long nowT = sortTime;
                int la = (sa != null) ? sa.GetLiveRemainSec(nowT) : -1;
                int lb = (sb != null) ? sb.GetLiveRemainSec(nowT) : -1;
                int ra = (la >= 0) ? 0 : (sa != null ? 1 : 2);
                int rb = (lb >= 0) ? 0 : (sb != null ? 1 : 2);
                if (ra != rb) cmp = ra - rb;
                else if (la != lb) cmp = la.CompareTo(lb);
                else cmp = ((sa != null && sa.RoundsLeft >= 0) ? sa.RoundsLeft : 999).CompareTo((sb != null && sb.RoundsLeft >= 0) ? sb.RoundsLeft : 999);
            }
            else if (col == 4)
            {
                int pa = (a < favPing.Length && favPing[a] > 0) ? favPing[a] : int.MaxValue;
                int pb = (b < favPing.Length && favPing[b] > 0) ? favPing[b] : int.MaxValue;
                cmp = pa.CompareTo(pb);
            }
            else if (col == 5)
            {
                // 按空位优先级排序：有空位(0) < 满员(1) < 未查/失败(2)
                int rankA = (favCount[a] >= 0 && favMax[a] > 0) ? (favCount[a] < favMax[a] ? 0 : 1) : 2;
                int rankB = (favCount[b] >= 0 && favMax[b] > 0) ? (favCount[b] < favMax[b] ? 0 : 1) : 2;
                if (rankA != rankB) cmp = rankA - rankB;
                else cmp = favCount[b] - favCount[a];
            }
            else
            {
                cmp = string.Compare(ServerListService.AddrOf(favList[a]), ServerListService.AddrOf(favList[b]), StringComparison.OrdinalIgnoreCase);
            }
            return cmp == 0 ? a.CompareTo(b) : srvSortAsc ? cmp : -cmp;
        });
        return order;
    }

    string JoinStopHint()
    {
        if (hotkeysOff || DuplicateBinding(2)) return trayIcon != null && trayIcon.Visible ? "在挤服助手或托盘中停止" : "在挤服助手中点击停止";
        return (hotkeysGameOnly ? "游戏内按 " : "按 ") + KeyName(2) + " 停止";
    }

    void UpdateJoinHint()
    {
        if (lblJoinHint == null) return;
        string a = JoinModeIdx == 1 ? SingleJoinTarget() : SelectedAddr();
        string selTxt = (a.Length == 0) ? "（未选中）" : a;
        int ix = SelectedFavIndex();
        if (ix >= 0 && ix < favCount.Length && favCount[ix] >= 0)
        {
            bool full = favMax[ix] > 0 && favCount[ix] >= favMax[ix];
            selTxt += string.Format("　在线 {0}/{1} {2}", favCount[ix], favMax[ix], full ? "[满员]" : "[有空位]");
        }
        ServerRoundState selRound = null;
        if (a.Length > 0 && srvRoundMap.TryGetValue(a, out selRound) && selRound != null)
        {
            int rk;
            string rs = ServerStatusService.FormatRoundCell(selRound, System.Diagnostics.Stopwatch.GetTimestamp(), out rk);
            if (!string.IsNullOrEmpty(rs) && rs != "—")
                selTxt += "　回合：" + rs;
        }
        int nchk = 0;
        foreach (var row in serverRows) if (row.Checked) nchk++;
        int total = (lvSrv == null) ? 0 : lvSrv.Items.Count;
        string mode;
        int m = JoinModeIdx;
        if (btnAuto != null) btnAuto.Enabled = joinSession.Active || joinSession.Typing || m == 0 || (m == 1 ? a.Length > 0 : nchk > 0);
        if (btnEditFav != null) btnEditFav.Enabled = ix >= 0;
        if (btnDelFav != null) btnDelFav.Enabled = ix >= 0;
        int hidden = 0;
        foreach (var row in serverRows) if (row.Checked && row.ListView == null) hidden++;
        if (lblListHint != null && m != 0)
        {
            string summary = m == 1 ? "单击选择目标，或输入地址" : "已勾选 " + nchk + " 台" + (hidden > 0 ? "（含隐藏 " + hidden + " 台）" : "");
            lblListHint.Text = serverRows.Count == 0 ? (serverAddOpen ? "暂无服务器。可同步列表或在上方添加地址。" : "暂无服务器。点击「同步列表」或「＋ 添加服务器」。") :
                (total == 0 ? "无匹配 · " : "显示 " + total + " / " + serverRows.Count + "  ·  ") + summary
                + (lastServerRefresh == "" ? "" : "  ·  更新于 " + lastServerRefresh);
        }
        if (m == 3)
        {
            string vipTxt = (slotHasVip == 1) ? "至少 1 个空位" : "至少 9 个空位（含 8 个预留位）";
            int pollMs = JoinSession.SlotPollMsFromIndex(slotPollIdx);
            string pollTxt = (pollMs < 1000 ? (pollMs / 1000.0).ToString("0.#") : (pollMs / 1000).ToString()) + " 秒查一次";
            string afterTxt = (slotAfterMode == 1) ? "连接失败后重试" : "发出连接请求后停止监测";
            joinSummary.Text = (slotHasVip == 1 ? "有 VIP" : "无 VIP") + " · " + pollTxt.Replace("查一次", "") + " · " + (slotAfterMode == 1 ? "失败重试" : "仅一次");
            if (joinSession.Active && joinSession.Watching)
            {
                long secElapsed = Math.Max(0, (long)((System.Diagnostics.Stopwatch.GetTimestamp() - joinSession.StartedTicks) / (double)System.Diagnostics.Stopwatch.Frequency));
                TimeSpan ts = TimeSpan.FromSeconds(secElapsed);
                string durStr = string.Format("{0:00}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
                int tCount = (joinSession.Targets == null) ? 0 : joinSession.Targets.Count;
                int remCd = joinSession.SlotWatchCooldownRemainSec();
                string stTxt = (remCd > 0)
                    ? ((joinSession.RosterGuard ? "核对名单 " : "冷却保护 ") + remCd + "s · " + joinSession.LastEvent)
                    : (string.IsNullOrEmpty(joinSession.LastEvent) ? "正在等待空位…" : joinSession.LastEvent);
                string hint = joinSession.PollHint(System.Diagnostics.Stopwatch.GetTimestamp());
                if (hint.Length>0 && joinSession.WaitingForProtection) stTxt = hint + " · " + stTxt;
                lblJoinHint.Text = string.Format(
                    "{0} · {1}\r\n已等待 {2} · 监测 {3} 台服务器 · 第 {4} 轮 · 查询成功 {5} 次 / 失败 {6} 次",
                    stTxt, JoinStopHint(), durStr, tCount, joinSession.Rounds, joinSession.OkCount, joinSession.FailCount);
                return;
            }
            string targetHint = nchk == 0 ? "先勾选至少一台服务器，再开始自动进服。" : "将通过 Steam 连接最先满足条件的服务器。";
            if (ix >= 0 && ix < favCount.Length && favCount[ix] >= 0 && !string.IsNullOrEmpty(a))
                targetHint = (serverRows[ix].Checked ? "已勾选 " : "未勾选 ") + GetTimerServerShortLabel(a)
                    + " · " + favCount[ix] + "/" + favMax[ix] + " · "
                    + JoinSession.SlotHint(favCount[ix], favMax[ix], slotHasVip == 1, HoldLastRound(a));
            lblJoinHint.Text = targetHint
                + "\r\n连接条件：" + vipTxt + " · 每 " + pollTxt + " · " + afterTxt
                + (joinAlerts.Wait ? " · 最后一局不足 " + joinAlerts.WaitMinutes + " 分钟暂缓" : "");
            return;
        }
        if (joinSession.Active) mode = joinSession.Summary() + " · " + JoinStopHint();
        else if (m == 0) mode = "此模式只模拟回车键，不使用服务器列表。";
        else if (ActionKey(2).Length == 0) mode = "在游戏中按 ~ 打开控制台，再点击上方开始按钮。";
        else mode = "在游戏中按 ~ 打开控制台，再按 " + KeyName(2) + (m == 2 ? " 依次连接勾选的服务器。" : " 重试连接目标服务器。");
        lblJoinHint.Text = m == 0 ? mode : (m == 1 ? "进服目标：" + selTxt : "轮询目标：已勾选 " + nchk + " 台服务器") + "\r\n" + mode;
    }

    void SetAllChecks(bool on)
    {
        if (lvSrv == null) return;
        suppressListCheck = true;
        lvSrv.BeginUpdate();
        foreach (var row in serverRows) if (!on || row.ListView == lvSrv) row.Checked = on;
        lvSrv.EndUpdate();
        suppressListCheck = false;
        CaptureChkPref();
        FilterServers();
        SyncActiveTargets();
        UpdateJoinHint();
        RefreshUi(false);
    }

    int favPending = 0;
    // 启动首刷的补查：只对失败的服再查一次，手动刷新不补
    bool bootRefresh = false;
    System.Windows.Forms.Timer retryTimer;
    System.Collections.Generic.List<int> retryList = new System.Collections.Generic.List<int>();
    int retryPos = 0;
    bool favDirty = false;

    void RefreshAllFavs()
    {
        if (lvSrv == null) return;
        if (favList.Length == 0)
        {
            toast.ShowText("列表是空的，先加一个服务器");
            return;
        }
        if (favPending > 0) return;

        RefreshServerStatusAsync(true);

        int myVer = Interlocked.Increment(ref favVersion);
        favPending = favList.Length;
        favDirty = false;
        if (btnRefreshFav != null) { btnRefreshFav.Enabled = false; btnRefreshFav.Text = "刷新中…"; }
        for (int i = 0; i < favList.Length && i < serverRows.Count; i++)
        {
            if (favCount[i] < 0) favCount[i] = -3;
            UpdateSrvRow(i);
        }
        UpdateJoinHint();

        for (int i = 0; i < favList.Length; i++)
        {
            int fi = i;
            string addrQ = ServerListService.AddrOf(favList[i]);
            int colon = addrQ.LastIndexOf(':');
            int pn2;
            if (colon <= 0 || !int.TryParse(addrQ.Substring(colon + 1), out pn2))
            {
                DoneOneFav(myVer, fi, addrQ, false, 0, 0, "", "", -1);
                continue;
            }
            string host2 = addrQ.Substring(0, colon).Trim();
            Task.Run(delegate
            {
                string nm2 = "", mp2 = "";
                int p3 = 0, m3 = 0, png2 = -1;
                bool ok2 = false;
                try { ok2 = ServerQueryService.A2SQuery(host2, pn2, 1400, out nm2, out mp2, out png2, out p3, out m3); }
                catch { ok2 = false; }
                int pv = ok2 ? p3 : 0, mv = ok2 ? m3 : 0, pgv = ok2 ? png2 : -1;
                bool okv = ok2;
                string nmv = ok2 ? nm2 : "";
                string mpv = ok2 ? mp2 : "";
                SafeBeginInvoke(delegate { DoneOneFav(myVer, fi, addrQ, okv, pv, mv, nmv, mpv, pgv); });
            });
        }
    }

    // 启动首刷后，把失败的服再串行补查一遍（间隔 350ms、超时 2.5s），避免并发丢包
    void StartRetryFailedFavs()
    {
        retryList.Clear();
        for (int i = 0; i < favCount.Length; i++)
            if (favCount[i] < 0) retryList.Add(i);
        if (retryList.Count == 0) return;
        Native.Log("startup retry: " + retryList.Count + " failed servers");
        retryPos = 0;
        if (retryTimer == null)
        {
            retryTimer = new System.Windows.Forms.Timer(uiComponents);
            retryTimer.Interval = 350;
            retryTimer.Tick += delegate { RetryNextFav(); };
        }
        retryTimer.Start();
    }

    void RetryNextFav()
    {
        if (isClosing || retryPos >= retryList.Count)
        {
            if (retryTimer != null) retryTimer.Stop();
            Native.Log("startup retry done");
            return;
        }
        int i = retryList[retryPos++];
        if (i < 0 || i >= favList.Length || i >= favCount.Length) return;
        string addrQ = ServerListService.AddrOf(favList[i]);
        int colon = addrQ.LastIndexOf(':');
        int pn2;
        if (colon <= 0 || !int.TryParse(addrQ.Substring(colon + 1), out pn2)) return;
        string host2 = addrQ.Substring(0, colon).Trim();
        int fi = i;
        int myVer = favVersion;
        Task.Run(delegate
        {
            string nm2 = "", mp2 = "";
            int p3 = 0, m3 = 0, png2 = -1;
            bool ok2 = false;
            try { ok2 = ServerQueryService.A2SQuery(host2, pn2, 2500, out nm2, out mp2, out png2, out p3, out m3); }
            catch { ok2 = false; }
            if (!ok2) return;                       // 还失败就保留「超时/失败」
            int pv = p3, mv = m3, pgv = png2;
            string nmv = nm2, mpv = mp2;
            SafeBeginInvoke(delegate
            {
                if (myVer != favVersion) return;
                if (fi < 0 || fi >= favCount.Length) return;
                favCount[fi] = pv;
                favMax[fi] = mv;
                if (fi < favMap.Length) favMap[fi] = mpv;
                if (fi < favPing.Length) favPing[fi] = pgv;
                if (!string.IsNullOrEmpty(nmv) && fi < favName.Length) favName[fi] = nmv;
                if (CacheSrvName(fi, nmv)) SaveFavs();
                UpdateSrvRow(fi);
                FilterServers();
                UpdateJoinHint();
                Native.Log("startup retry ok: " + addrQ + " " + pv + "/" + mv);
            });
        });
    }

    void QueryFavOne(int i)
    {
        if (i < 0 || i >= favList.Length || i >= favCount.Length) return;
        int myVer = favVersion;
        string addrQ = ServerListService.AddrOf(favList[i]);
        int colon = addrQ.LastIndexOf(':');
        int pn2;
        if (colon <= 0 || !int.TryParse(addrQ.Substring(colon + 1), out pn2))
        {
            favCount[i] = -1;
            UpdateSrvRow(i);
            return;
        }
        string host2 = addrQ.Substring(0, colon).Trim();
        int fi = i;
        if (favCount[fi] < 0) favCount[fi] = -3;
        UpdateSrvRow(fi);

        Task.Run(delegate
        {
            string nm2 = "", mp2 = "";
            int p3 = 0, m3 = 0, png2 = -1;
            bool ok2 = false;
            try { ok2 = ServerQueryService.A2SQuery(host2, pn2, 850, out nm2, out mp2, out png2, out p3, out m3); }
            catch { ok2 = false; }
            int pv = ok2 ? p3 : 0, mv = ok2 ? m3 : 0, pgv = ok2 ? png2 : -1;
            bool okv = ok2;
            SafeBeginInvoke(delegate
            {
                if (myVer != favVersion || fi >= favCount.Length || fi >= favList.Length) return;
                if (!string.Equals(ServerListService.AddrOf(favList[fi]), addrQ, StringComparison.OrdinalIgnoreCase)) return;
                favCount[fi] = okv ? pv : -1;
                favMax[fi] = okv ? mv : 0;
                if (fi < favMap.Length) favMap[fi] = okv ? mp2 : "";
                if (fi < favPing.Length) favPing[fi] = okv ? pgv : -1;
                if (okv && fi < favName.Length && !string.IsNullOrEmpty(nm2)) favName[fi] = nm2;
                if (okv && CacheSrvName(fi, nm2)) SaveFavs();
                UpdateSrvRow(fi);
                FilterServers();
            });
        });
    }

    bool CacheSrvName(int i, string name)
    {
        if (i < 0 || i >= favList.Length) return false;
        name = (name == null) ? "" : TextFile.CleanCtrl(name.Replace('|', ' ').Trim(), true);
        if (name.Length == 0) return false;
        string[] parts = favList[i].Split('|');
        string cur = (parts.Length > 2) ? parts[2].Trim() : "";
        if (cur == name) return false;
        string alias = (parts.Length > 1) ? parts[1].Trim() : "";
        string addr = parts[0].Trim();
        favList[i] = addr + "|" + alias + "|" + name;
        return true;
    }

    void DoneOneFav(int ver, int fi, string expectedAddr, bool ok, int players, int maxP, string srvName, string mapName, int pingMs)
    {
        if (ver != favVersion) return;
        if (fi >= 0 && fi < favCount.Length && fi < favList.Length
            && string.Equals(ServerListService.AddrOf(favList[fi]), expectedAddr, StringComparison.OrdinalIgnoreCase))
        {
            favCount[fi] = ok ? players : -1;
            favMax[fi] = ok ? maxP : 0;
            if (fi < favMap.Length) favMap[fi] = ok ? (mapName ?? "") : "";
            if (fi < favPing.Length) favPing[fi] = ok ? pingMs : -1;
            if (ok && fi < favName.Length && !string.IsNullOrEmpty(srvName)) favName[fi] = srvName;
            if (ok && CacheSrvName(fi, srvName)) favDirty = true;
            UpdateSrvRow(fi);
        }
        if (favPending > 0) favPending--;
        if (favPending <= 0)
        {
            favPending = 0;
            if (bootRefresh)
            {
                bootRefresh = false;
                StartRetryFailedFavs();
            }
            if (favDirty) { favDirty = false; SaveFavs(); }
            if (btnRefreshFav != null) { btnRefreshFav.Enabled = true; btnRefreshFav.Text = "↻ 刷新人数"; }
            int openSlots = 0, okTotal = 0;
            for (int k = 0; k < favCount.Length; k++)
            {
                if (favCount[k] >= 0)
                {
                    okTotal++;
                    if (favMax[k] > 0 && favCount[k] < favMax[k]) openSlots++;
                }
            }
            if (okTotal > 0) lastServerRefresh = DateTime.Now.ToString("HH:mm:ss");
            FilterServers();
            if (okTotal > 0)
                toast.ShowText("刷新完成：" + openSlots + " 个服有空位（共响应 " + okTotal + "/" + favCount.Length + "）");
            UpdateJoinHint();
            RefreshUi(true);
        }
    }

    readonly HashSet<string> ignoredOnlineServers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    bool AddFavEntry(string addr, string aliasInput, string srvRealName, bool selectNew)
    {
        addr = (addr == null) ? "" : addr.Trim();
        if (addr.Length == 0) return false;
        for (int i = 0; i < favList.Length; i++)
            if (string.Equals(ServerListService.AddrOf(favList[i]), addr, StringComparison.OrdinalIgnoreCase)) return false;

        string alias = (aliasInput == null) ? "" : TextFile.CleanCtrl(aliasInput.Replace('|', ' ').Trim(), true);
        string real = (srvRealName == null) ? "" : TextFile.CleanCtrl(srvRealName.Replace('|', ' ').Trim(), true);
        var nf = new string[favList.Length + 1];
        Array.Copy(favList, nf, favList.Length);
        nf[nf.Length - 1] = addr + "|" + alias + "|" + real;
        var previous = favList;
        favList = nf;
        if (!SaveFavs()) { favList = previous; toast.ShowText("无法保存收藏，请检查目录权限"); return false; }
        FillSrvList(selectNew ? addr : null);
        if (ignoredOnlineServers.Remove(addr)) SaveSettings();
        Native.Log("fav add: " + addr + " alias=" + alias + " real=" + real);
        toast.ShowText("已加入收藏：" + (alias.Length > 0 ? alias : (real.Length > 0 ? real : addr)));
        QueryFavOne(favList.Length - 1);
        return true;
    }

    void PasteAndAddFav()
    {
        try
        {
            string clip = Clipboard.ContainsText() ? (Clipboard.GetText() ?? "").Trim() : "";
            if (clip.Length == 0)
            {
                toast.ShowText("剪贴板为空，请先复制服务器 IP:端口");
                return;
            }
            // 支持从一段带字的群消息里提取 IP:端口
            Match m = Regex.Match(clip, @"([a-zA-Z0-9\.\-]+:\d{2,5})");
            string candidate = m.Success ? m.Groups[1].Value : clip;
            string host;
            int port;
            if (!ServerListService.ParseHostPort(candidate, out host, out port))
            {
                toast.ShowText("剪贴板里没找到有效的 IP:端口");
                return;
            }
            if (txtNewIp != null) txtNewIp.Text = host + ":" + port;
            AddFavFromBox();
        }
        catch (Exception ex)
        {
            toast.ShowText("读取剪贴板失败：" + ex.Message);
        }
    }

    void AddFavFromBox()
    {
        string ip = (txtNewIp == null) ? "" : txtNewIp.Text.Trim();
        string alias = (txtNewAlias == null) ? "" : txtNewAlias.Text.Trim();
        string host;
        int port;
        if (!ServerListService.ParseHostPort(ip, out host, out port))
        {
            toast.ShowText("格式写成 IP:端口，例如 127.0.0.1:27015");
            return;
        }
        string addr = host + ":" + port;
        for (int i = 0; i < favList.Length; i++)
            if (string.Equals(ServerListService.AddrOf(favList[i]), addr, StringComparison.OrdinalIgnoreCase))
            {
                toast.ShowText("这个地址已经在列表里了");
                return;
            }

        toast.ShowText("正在查询服务器信息…");
        string h = host;
        int p = port;
        string al = alias;
        string previousSelection = SelectedAddr();
        Task.Run(delegate
        {
            string nm = null;
            try
            {
                string n0;
                int pc, mc;
                if (ServerQueryService.A2SQuery(h, p, 900, out n0, out pc, out mc)) nm = n0;
            }
            catch { }
            SafeBeginInvoke(delegate
            {
                bool sameDraft = txtNewIp.Text.Trim() == ip && txtNewAlias.Text.Trim() == al;
                bool selectNew = sameDraft && !joinSession.Active && previousSelection == SelectedAddr();
                if (!AddFavEntry(h + ":" + p, al, nm, selectNew) || !sameDraft || joinSession.Active) return;
                txtNewIp.Clear();
                txtNewAlias.Clear();
            });
        });
    }

    void DeleteSelectedFav()
    {
        if (lvSrv == null) return;
        var idxs = SelectedIndexList();
        if (idxs.Count == 0)
        {
            toast.ShowText("先在列表里选中要删除的服务器");
            return;
        }
        string what = (idxs.Count == 1) ? ServerListService.AddrOf(favList[idxs[0]]) : (idxs.Count + " 个服务器");
        if (MessageBox.Show(this, "从收藏里删除 " + what + "？\r\n\r\n自动同步将跳过已删除的地址。需要恢复时点「同步列表」。",
                "RX 工具箱", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;

        var keep = new List<string>();
        for (int i = 0; i < favList.Length; i++)
            if (!idxs.Contains(i)) keep.Add(favList[i]);
        var previous = favList;
        favList = keep.ToArray();
        if (!SaveFavs()) { favList = previous; toast.ShowText("无法保存更改，已保留收藏"); return; }
        foreach (int idx in idxs)
        {
            string deleted = ServerListService.AddrOf(previous[idx]);
            ignoredOnlineServers.Add(deleted);
            serverStars.Remove(deleted);
            chkPref.Remove(deleted);
        }
        FillSrvList();
        SaveSettings();
        SyncActiveTargets();
        Native.Log("fav del " + idxs.Count + " rows");
        toast.ShowText("已删除 " + what);
    }

    void EditSelectedFav()
    {
        int ix = SelectedFavIndex();
        if (ix < 0 || ix >= favList.Length)
        {
            toast.ShowText("先在列表里选中要编辑的服务器");
            return;
        }
        ShowEditFav(ix);
    }

    void ShowEditFav(int ix)
    {
        if (ix < 0 || ix >= favList.Length) return;
        string[] parts = favList[ix].Split('|');
        string oldAddr = parts[0].Trim();
        string oldAlias = (parts.Length > 1) ? parts[1].Trim() : "";
        string oldName = (parts.Length > 2) ? parts[2].Trim() : "";

        DialogResult dr;
        string alias;
        string rawIp;
        using (var f = new Form())
        {
            f.Text = "编辑收藏 · " + oldAddr;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterParent;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ShowInTaskbar = false;
            f.ClientSize = new Size(470, 240);
            f.BackColor = Color.White;
            f.Font = TrackFont("Microsoft YaHei UI", 9.5f, FontStyle.Regular);

            var l1 = new Label();
            l1.Text = "备注名（列表里显示的短名字，留空则清空备注）";
            l1.ForeColor = Color.FromArgb(70, 80, 95);
            l1.SetBounds(14, 12, 440, 20);
            f.Controls.Add(l1);

            var tAlias = new TextBox();
            tAlias.SetBounds(14, 34, 440, 26);
            tAlias.Text = oldAlias;
            f.Controls.Add(tAlias);

            var l2 = new Label();
            l2.Text = "IP:端口（服务器换 IP 就改这里）";
            l2.ForeColor = Color.FromArgb(70, 80, 95);
            l2.SetBounds(14, 72, 440, 20);
            f.Controls.Add(l2);

            var tIp = new TextBox();
            tIp.SetBounds(14, 94, 440, 26);
            tIp.Text = oldAddr;
            f.Controls.Add(tIp);

            var hint = new Label();
            hint.Text = "改 IP 会自动重新探测真名和人数；备注名只影响显示，不影响连接。";
            hint.ForeColor = Color.FromArgb(120, 126, 136);
            hint.SetBounds(14, 128, 440, 40);
            f.Controls.Add(hint);

            var bOk = new Button();
            bOk.Text = "保存";
            bOk.SetBounds(262, 194, 92, 32);
            bOk.DialogResult = DialogResult.OK;
            f.Controls.Add(bOk);

            var bNo = new Button();
            bNo.Text = "取消";
            bNo.SetBounds(366, 194, 88, 32);
            bNo.DialogResult = DialogResult.Cancel;
            f.Controls.Add(bNo);

            f.AcceptButton = bOk;
            f.CancelButton = bNo;
            ThemeDialog(f);
            tAlias.SelectAll();
            tAlias.Focus();

            dr = f.ShowDialog(this);
            alias = TextFile.CleanCtrl(tAlias.Text.Replace('|', ' ').Trim(), true);
            rawIp = tIp.Text.Trim();
        }
        if (dr != DialogResult.OK) return;

        string newHost;
        int newPort;
        if (!ServerListService.ParseHostPort(rawIp, out newHost, out newPort))
        {
            toast.ShowText("IP 格式不对：写成 IP:端口，例如 1.2.3.4:27015");
            return;
        }
        string newAddr = newHost + ":" + newPort;
        bool addrChanged = !string.Equals(newAddr, oldAddr, StringComparison.OrdinalIgnoreCase);

        if (addrChanged)
        {
            for (int i = 0; i < favList.Length; i++)
            {
                if (i == ix) continue;
                if (string.Equals(ServerListService.AddrOf(favList[i]), newAddr, StringComparison.OrdinalIgnoreCase))
                {
                    toast.ShowText("列表里已经有 " + newAddr + " 了");
                    return;
                }
            }
        }

        string previous = favList[ix];
        favList[ix] = newAddr + "|" + alias + "|" + (addrChanged ? "" : oldName);
        if (!SaveFavs()) { favList[ix] = previous; toast.ShowText("无法保存更改，已保留原地址"); return; }
        if (addrChanged && serverStars.Remove(oldAddr)) serverStars.Add(newAddr);
        if (addrChanged) chkPref.Remove(oldAddr);
        FillSrvList(newAddr);
        if (addrChanged)
        {
            ignoredOnlineServers.Add(oldAddr);
            ignoredOnlineServers.Remove(newAddr);
            SaveSettings();
        }
        SyncActiveTargets();
        Native.Log("fav edit: " + oldAddr + " -> " + favList[ix]);
        if (!addrChanged)
        {
            toast.ShowText(alias.Length > 0 ? ("已保存备注名：" + alias) : "已清空备注名");
            return;
        }
        toast.ShowText("已改到 " + newAddr + "，正在重新探测");
        for (int i = 0; i < favList.Length; i++)
            if (string.Equals(ServerListService.AddrOf(favList[i]), newAddr, StringComparison.OrdinalIgnoreCase)) { QueryFavOne(i); break; }
    }

    void SetChecksOnSelection(bool on)
    {
        if (lvSrv == null) return;
        var idxs = SelectedIndexList();
        if (idxs.Count == 0)
        {
            toast.ShowText("先选中几行");
            return;
        }
        suppressListCheck = true;
        for (int k = 0; k < idxs.Count; k++)
            if (idxs[k] >= 0 && idxs[k] < serverRows.Count) serverRows[idxs[k]].Checked = on;
        suppressListCheck = false;
        CaptureChkPref();
        FilterServers();
        SyncActiveTargets();
        UpdateJoinHint();
        RefreshUi(false);
    }

    void RefreshSelectedFavs()
    {
        var idxs = SelectedIndexList();
        if (idxs.Count == 0)
        {
            toast.ShowText("先选中几行");
            return;
        }
        for (int k = 0; k < idxs.Count; k++) QueryFavOne(idxs[k]);
        toast.ShowText("正在刷新 " + idxs.Count + " 个服务器的人数…");
    }

    void TriggerManualServerSync()
    {
        // 手动同步总是取最新清单，避免拿旧哈希验证新名单。
        if (string.IsNullOrEmpty(updateUrl) || !IsAllowedUpdateUrl(updateUrl))
        {
            if (toast != null) toast.ShowText("未配置线上更新地址");
            return;
        }
        SyncOnlineServersAsync("", "", true);
    }

    void SyncOnlineServersAsync(string srvUrl, string srvSha, bool manual)
    {
        if (!string.IsNullOrEmpty(srvUrl) && !IsAllowedUpdateUrl(srvUrl))
        {
            if (manual && toast != null) toast.ShowText("线上服务器地址不符合安全策略");
            return;
        }
        if (srvSyncBusy)
        {
            if (manual && toast != null) toast.ShowText("正在同步线上列表，请稍候…");
            return;
        }
        srvSyncBusy = true;
        if (manual && btnSyncSrv != null)
        {
            btnSyncSrv.Enabled = false;
            btnSyncSrv.Text = "同步中…";
        }

        string initialUrl = srvUrl ?? "";
        string initialSha = srvSha ?? "";
        string updUrl = updateUrl;

        var th = new Thread(delegate()
        {
            string url = initialUrl;
            string sha = initialSha;
            string errMsg = null;
            bool emptyRemote = false;
            List<string[]> parsed = null;

            try
            {
                if (string.IsNullOrEmpty(url))
                {
                    if (string.IsNullOrEmpty(updUrl) || !IsAllowedUpdateUrl(updUrl))
                        throw new Exception("未配置线上更新地址");
                    string verJson = HttpGetTextWithMirrors(updUrl, 10000, false);
                    url = MiniJson.JsonField(verJson, "serversUrl");
                    sha = MiniJson.JsonField(verJson, "serversSha256");
                    if (string.IsNullOrEmpty(url)) emptyRemote = true;
                }
                if (!emptyRemote)
                {
                    if (!IsAllowedUpdateUrl(url))
                        throw new Exception("线上服务器地址不符合 HTTPS 安全策略");
                    byte[] rawBytes = HttpGetBytesWithMirrors(url, 10000, "RXToolbox/" + AppInfo.APP_VERSION_NUM, 256 * 1024, true);
                    if (!string.Equals(Sha256Bytes(rawBytes), sha, StringComparison.OrdinalIgnoreCase))
                        throw new Exception("服务器列表校验不一致");
                    parsed = ServerListService.ParseRemoteServersText(Encoding.UTF8.GetString(rawBytes));
                }
            }
            catch (Exception ex)
            {
                errMsg = ex.Message;
                Native.Log("server sync EX: " + ex.Message);
            }

            if (isClosing || IsDisposed)
            {
                srvSyncBusy = false;
                return;
            }

            SafeBeginInvoke(delegate
            {
                srvSyncBusy = false;
                if (btnSyncSrv != null)
                {
                    btnSyncSrv.Enabled = true;
                    btnSyncSrv.Text = "同步列表";
                }
                if (errMsg != null)
                {
                    if (manual && toast != null) toast.ShowText("同步线上列表失败：" + errMsg);
                    return;
                }
                if (emptyRemote || parsed == null || parsed.Count == 0)
                {
                    if (manual && toast != null) toast.ShowText("线上暂未发布服务器列表");
                    return;
                }

                int skipped = parsed.FindAll(delegate(string[] s) { return ignoredOnlineServers.Contains(s[0]); }).Count;
                bool recover = manual && skipped > 0 && MessageBox.Show(this,
                    "线上名单里有 " + skipped + " 个你曾删除的地址。恢复到收藏吗？\r\n选“否”只同步其他服务器。",
                    "同步列表", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                int added;
                string[] next = ServerListService.MergeOnlineServers(favList, parsed, out added, recover ? null : ignoredOnlineServers);
                if (added > 0)
                {
                    string keepSel = SelectedAddr();
                    var previous = favList;
                    favList = next;
                    if (!SaveFavs()) { favList = previous; toast.ShowText("同步未保存，请检查目录权限"); return; }
                    FillSrvList(keepSel);
                    RefreshAllFavs();
                    UpdateHeaderBar();
                    Native.Log("server sync: added " + added + " (total " + favList.Length + ")");
                    if (toast != null)
                    {
                        toast.ShowText(manual
                            ? ("已同步线上列表：新增 " + added + " 个（已有备注已保留）")
                            : ("已同步线上服务器列表：新增 " + added + " 个"));
                    }
                }
                else if (manual && toast != null)
                {
                    toast.ShowText(skipped > 0 && !recover ? "没有新增服务器，已跳过 " + skipped + " 个删除过的地址" : "服务器列表已是最新");
                }
                if (recover)
                {
                    foreach (string[] item in parsed) ignoredOnlineServers.Remove(item[0]);
                    SaveSettings();
                }
            });
        });
        th.IsBackground = true;
        th.Start();
    }
}
