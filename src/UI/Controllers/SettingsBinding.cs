using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    // ---------- 配置持久化 ----------
    bool settingsReloadFailed = false;
    bool initializingSettings = true, deferredSettingsSave;
    bool LoadSettings()
    {
        bool migratedTimerPreset = false;
        try
        {
            if (string.IsNullOrEmpty(paths.Settings)) return false;
            try { File.GetAttributes(paths.Settings); }
            catch (FileNotFoundException) { return false; }
            suppressSettingsSave = true;
            suppressTimerCtrl = true;
            // 备份可能来自较早的版本。未出现的选项不能沿用还原前的热键和外观。
            Array.Copy(HKDefVk, hkVk, HK_COUNT);
            Array.Copy(HKDefMod, hkMod, HK_COUNT);
            if (!initializingSettings)
            {
                ReleaseAllActiveMacros("reload");
                ReleaseCardKeys();
            }
            keyMacros = KeyMacroItem.CreateDefaultMacros();
            macrosEnabled = macrosGameOnly = true;
            themeMode = 2;
            autoUpdateOn = true;
            navRailCollapsed = false;
            chkPref.Clear();
            chkPrefLoaded = false;
            chkPrefAuthoritative = false;
            crossImgToLoad = "";
            if (!initializingSettings)
            {
                crossPresets = CrosshairPreset.CreateDefaultPresets();
                new CrosshairPreset().ApplyScalarToOverlay(overlay);
                overlay.CustomRgb = 0xff0088;
                timerPresets = TimerChainPreset.CreateDefaultPresets();
                activePresetIdx = 0;
                timerNodes = timerPresets[0].Nodes.ConvertAll(n => n.Clone());
                timerFontSize = 28; timerColorIdx = 0; timerAnchorIdx = 1; timerOffX = 0; timerOffY = 24;
                timerAutoOffsetSec = 0;
            }
            closeToTrayOn = false;
            startupKey = "";
            CardListMode = false;
            toast.PositionIndex = 0; toast.SizeIndex = 1; toast.DurationIndex = 1; toast.OpacityIndex = 2;
            customSampleVer = 0;
            overlay.OffsetX = 0;
            overlay.Details = new CrossDetails();
            overlay.OffsetY = 0;
            activeCrossPresetIdx = 0;
            mySteamName = "";
            ResetTimerFollow("");
            timerAutoServerAddr = "";
            timerScreen = "";
            timerServerInfo = timerAdaptiveColor = timerShowEventPreview = timerUseCard = false;
            timerAutoSync = false;
            ignoredOnlineServers.Clear();
            serverStars.Clear();
            serverAddOpen = true;
            joinAlerts = new JoinAlerts();
            hotkeysGameOnly = false;
            lastRoundWatches.Clear();
            srvSortCol = -1;
            srvSortAsc = true;
            bool hasTimerChains = false;
            bool hasCustomChain = false;
            bool hasFiveKChain = false;
            timerAutoNodes = new List<TimerChainNode>();
            bool hasHotkey8 = false;
            int loadedPresetIdx = activePresetIdx;
            int legacyWarnSec = -1;
            List<TimerChainNode> loadedCustomNodes = null;
            filterSettings = new FilterSettings();
            filterHudEnabled = filterHudFitEnabled = false;
            filterKeys = DefaultFilterKeys();
            filterPaused = false;
            filterError = "";
            ReleaseFilterKeys();
            StopFilter(false);
            enhancedScaling = false;
            foreach (var entry in SettingsStore.Read(paths.Settings))
            {
                string k = entry.Key;
                string v = entry.Value;
                if (k == "FilterV1") { filterSettings = FilterSettings.Decode(v,forStorage:true); continue; }
                if (k == "FilterHudFit") { filterHudFitEnabled = v == "1"; continue; }
                if (k == "FilterHud") { filterHudEnabled = v == "1"; continue; }
                if (k == "FilterKeys") { filterKeys = ReadFilterKeys(v); continue; }
                if (k == "HotkeysGameOnly") { hotkeysGameOnly = v == "1"; continue; }
                if (k == "CrossDetails") { overlay.Details = CrossDetails.Decode(v); continue; }
                if ((k.StartsWith("LastRound") || k.StartsWith("Join")) && joinAlerts.Read(k, v)) continue;
                if (k == "EnhancedScaling") { enhancedScaling = v == "1"; continue; }
                if (k == "StartupPage" && startupKeys.Contains(v)) { startupKey = v; continue; }
                if (k == "AddonDualView") { addonDualView = v == "1"; continue; }

                if (k.Length > 6 && k.StartsWith("Hotkey", StringComparison.Ordinal))
                {
                    int hi, hv;
                    // 两版的数字槽位 9 含义不同，校准键用独立名称，兼容跨版本配置。
                    if (k == "HotkeyOffsetDown") hi = HK_OFFSET_DOWN;
                    else if (k == "HotkeyOffsetUp") hi = HK_OFFSET_UP;
                    else if (!int.TryParse(k.Substring(6), out hi) || hi < 1 || hi >= HK_OFFSET_DOWN) continue;
                    if (int.TryParse(v, out hv))
                    {
                        if (hi == 8) hasHotkey8 = true;
                        int nvk = hv / 16, nmod = hv % 16;
                        if (nvk >= 8 && nvk <= 255 && nmod <= 7 && !IsReservedHotkey(nvk, nmod))
                        {
                            hkVk[hi - 1] = nvk;
                            hkMod[hi - 1] = nmod;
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
                if (k == "TimerAutoChain5K")
                {
                    hasFiveKChain = true;
                    timerFiveKNodes = TimerChainPreset.DeserializeNodes(v);
                    continue;
                }
                if (k == "TimerPresets") continue;
                if (k == "TimerAutoServer") { timerAutoServerAddr = v; continue; }
                if (k == "TimerScreen") { timerScreen = v.Length <= 64 ? v : ""; continue; }
                if (k == "TimerServerInfo") { timerServerInfo = v == "1"; continue; }
                // 旧版两个互斥选项可能以任意顺序出现。
                if (k == "TimerSmartColor" || k == "TimerAdaptiveColor") { timerAdaptiveColor |= v == "1"; continue; }
                if (k == "UpdateUrl") { updateUrl = v; continue; }
                if (k == "IgnoredServer")
                {
                    string ignoredHost;
                    int ignoredPort;
                    if (ServerListService.ParseHostPort(v, out ignoredHost, out ignoredPort)) ignoredOnlineServers.Add(ignoredHost + ":" + ignoredPort);
                    continue;
                }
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
                if (k == "ServerAddOpen") { serverAddOpen = v != "0"; continue; }
                if (k == "ServerStar") { if (v.Length > 0) serverStars.Add(v); continue; }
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
                if (iv >= 0 && iv <= 2)
                {
                    if (k == "ToastPosition") toast.PositionIndex = iv;
                    if (k == "ToastSize") toast.SizeIndex = iv;
                    if (k == "ToastDuration") toast.DurationIndex = iv;
                    if (k == "ToastOpacity") toast.OpacityIndex = iv;
                }
                if (k == "ServerSort" && iv >= -1 && iv <= 6) srvSortCol = iv;
                if (k == "ServerAsc") srvSortAsc = iv != 0;
                if (k == "CardListMode") CardListMode = iv == 1;

                if (k == "StyleIndex" && iv >= 0 && iv < Overlay.Styles.Length)
                {
                    overlay.StyleIndex = iv;
                    if (cmbStyle != null) cmbStyle.SelectedIndex = iv;
                }
                else if (k == "CrossScale" && iv >= 50 && iv <= 500) overlay.ScalePct = iv;
                else if (k == "CrossScaleStroke") overlay.ScaleStroke = iv != 0;
                else if (k == "CrossRgb" && iv >= 0 && iv <= 0xffffff)
                {
                    overlay.CustomRgb = iv;
                    if (overlay.ColorIndex == Overlay.Palette.Length) overlay.ColorIndex = Overlay.Palette.Length;
                }
                else if (k == "ColorIndex" && iv >= 0 && iv <= Overlay.Palette.Length)
                {
                    overlay.ColorIndex = iv;
                    if (cmbColor != null) cmbColor.SelectedIndex = iv;
                }
                else if (k == "Thickness" && iv >= 1 && iv <= 6)
                {
                    overlay.Thickness = iv;
                    if (nThick != null) nThick.Value = iv;
                }
                else if (k == "Length" && iv >= 1 && iv <= 40)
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
                    countdown.TotalSeconds = iv;
                    countdown.RemainingSeconds = iv;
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
                else if (k == "TimerOffX" && Math.Abs((long)iv) <= CountdownOverlay.OffsetLimit)
                {
                    timerOffX = iv;
                }
                else if (k == "TimerOffY" && Math.Abs((long)iv) <= CountdownOverlay.OffsetLimit)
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
            // 旧版两种模式共用同一条链。仅首次升级复制，之后允许任一链单独清空。
            if (!hasFiveKChain) timerFiveKNodes = timerAutoNodes.ConvertAll(n => n.Clone());
            if (hasTimerChains)
            {
                migratedTimerPreset = TimerChainPreset.MigrateLegacyDefaultAnnotatedPreset(timerPresets, loadedCustomNodes);
                if (migratedTimerPreset)
                    Native.Log("timer preset migrated: removed legacy 17:00 事件①");
                activePresetIdx = (loadedPresetIdx >= 0 && loadedPresetIdx < timerPresets.Count)
                    ? loadedPresetIdx : (timerPresets.Count > 0 && loadedPresetIdx >= 0 ? 0 : -1);
                if (hasCustomChain && loadedCustomNodes != null && (!timerAutoSync || hasFiveKChain))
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
                countdown.TotalSeconds = TimerAutoSync.NormalSeconds;
                if (nTimerMin != null) nTimerMin.Value = 17;
                if (nTimerSec != null) nTimerSec.Value = 0;
                chainMode.SetSelectedSilent(0);
                var current = GetTimerAutoRoundState();
                editingFiveK = current != null && current.Is5KMode;
            }
            chkTimerEventPreview.Checked = timerShowEventPreview;
            chkTimerServerInfo.Checked = timerServerInfo;
            chkTimerAdaptiveColor.Checked = timerAdaptiveColor;
            chkTimerCard.Checked = timerUseCard;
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
            if (RefreshCardView != null) RefreshCardView();
            RefreshMacroListUi();
        }
        catch (Exception ex) { settingsReloadFailed = true; Native.Log("settings load: " + ex.Message); return false; }
        finally { suppressTimerCtrl = false; suppressSettingsSave = false; }
        SyncFilterPage();
        if (migratedTimerPreset) SaveSettings();
        return true;
    }

    // 把当前列表的勾选状态记到偏好集合里（用户手动勾选时调用）
    void CaptureChkPref()
    {
        if (lvSrv == null) return;
        chkPref.Clear();
        for (int i = 0; i < serverRows.Count; i++)
            if (serverRows[i].Checked)
            {
                string a = Convert.ToString(serverRows[i].Tag);
                if (!string.IsNullOrEmpty(a)) chkPref.Add(a);
            }
        chkPrefLoaded = true;
        SaveSettings();
    }

    void SaveSettings()
    {
        if (suppressSettingsSave || settingsReloadFailed || string.IsNullOrEmpty(paths.Settings)) return;
        if (initializingSettings) { deferredSettingsSave = true; return; }
        if (!TrySaveSettings() && toast != null && !IsDisposed && !Disposing)
            toast.ShowText("设置未保存。请检查文件权限和磁盘空间。");
    }

    bool TrySaveSettings()
    {
        if (initializingSettings || settingsReloadFailed || suppressSettingsSave || string.IsNullOrEmpty(paths.Settings)) return false;
        try
        {
            var ini = new SettingsStore();
            ini.Set("FilterV1", filterSettings.Encode(forStorage:true));
            ini.Set("FilterHudFit",filterHudFitEnabled ? 1 : 0);
            ini.Set("FilterHud",filterHudEnabled ? 1 : 0);
            ini.Set("FilterKeys", string.Join(",", filterKeys));
            ini.Set("StyleIndex", overlay.StyleIndex);
            ini.Set("CrossRgb", overlay.CustomRgb);
            CrossDetails details = overlay.Details;
            ini.Set("CrossDetails", details.Encode());
            ini.Set("CrossScale", overlay.ScalePct);
            ini.Set("CrossScaleStroke", overlay.ScaleStroke ? 1 : 0);
            ini.Set("ColorIndex", overlay.ColorIndex);
            ini.Set("Thickness", overlay.Thickness);
            ini.Set("Length", overlay.Length);
            ini.Set("Gap", overlay.Gap);
            ini.Set("DotSize", overlay.DotSize);
            ini.Set("CrossOutline", overlay.OutlineWidth);
            ini.Set("CrossOpacity", overlay.OpacityPct);
            ini.Set("CrossOffsetX", Overlay.ClampOffset(overlay.OffsetX));
            ini.Set("CrossOffsetY", Overlay.ClampOffset(overlay.OffsetY));
            ini.Set("CrossPresetIdx", activeCrossPresetIdx);
            ini.Set("CrossPresets", CrosshairPreset.SerializePresets(crossPresets));
            ini.Set("CloseToTray", closeToTrayOn ? 1 : 0);
            ini.Set("StartupPage", startupKey);
            ini.Set("AddonDualView", addonDualView ? 1 : 0);
            ini.Set("CardListMode", CardListMode ? 1 : 0);
            ini.Set("ToastPosition", toast.PositionIndex);
            ini.Set("ToastSize", toast.SizeIndex);
            ini.Set("ToastDuration", toast.DurationIndex);
            ini.Set("ToastOpacity", toast.OpacityIndex);
            if (cmbSpeed != null) ini.Set("SpeedIndex", cmbSpeed.SelectedIndex);
            if (chkOcr != null) ini.Set("OcrOn", chkOcr.Checked ? 1 : 0);
            if (overlay != null && !string.IsNullOrEmpty(overlay.CustomImagePath))
                ini.Set("CrossImg", overlay.CustomImagePath);
            for (int hi = 0; hi < HK_COUNT; hi++)
                ini.Set(hi + 1 == HK_OFFSET_DOWN ? "HotkeyOffsetDown" : hi + 1 == HK_OFFSET_UP ? "HotkeyOffsetUp" : "Hotkey" + (hi + 1), hkVk[hi] * 16 + hkMod[hi]);
            ini.Set("TimerPresetIdx", activePresetIdx);
            ini.Set("TimerLastMode", lastAddedTriggerMode);
            ini.Set("TimerSec", countdown.TotalSeconds);
            ini.Set("TimerFont", timerFontSize);
            ini.Set("TimerColor", timerColorIdx);
            ini.Set("TimerAnchor", timerAnchorIdx);
            ini.Set("TimerScreen", timerScreen);
            ini.Set("TimerServerInfo", timerServerInfo ? 1 : 0);
            ini.Set("TimerAdaptiveColor", timerAdaptiveColor ? 1 : 0);
            ini.Set("TimerOffX", timerOffX);
            ini.Set("TimerOffY", timerOffY);
            ini.Set("TimerUseCard", timerUseCard ? 1 : 0);
            ini.Set("TimerAutoSync", timerAutoSync ? 1 : 0);
            ini.Set("TimerAutoOffsetSec", timerAutoOffsetSec);
            if (!string.IsNullOrEmpty(timerAutoServerAddr))
                ini.Set("TimerAutoServer", timerAutoServerAddr);
            ini.Set("TimerEventPreview", timerShowEventPreview ? 1 : 0);
            ini.Set("TimerChains", TimerChainPreset.SerializePresets(timerPresets));
            ini.Set("TimerAutoChain", TimerChainPreset.SerializeNodes(timerAutoNodes));
            ini.Set("TimerAutoChain5K", TimerChainPreset.SerializeNodes(timerFiveKNodes));
            ini.Set("TimerCustomChain", TimerChainPreset.SerializeNodes(timerNodes));
            ini.Set("JMode", JoinModeIdx);
            ini.Set("ServerSort", srvSortCol);
            ini.Set("ServerAsc", srvSortAsc ? 1 : 0);
            foreach (string addr in serverStars) ini.Set("ServerStar", addr);
            ini.Set("ServerAddOpen", serverAddOpen ? 1 : 0);
            ini.Set("SlotVip", slotHasVip);
            ini.Set("SlotPollIdx", slotPollIdx);
            ini.Set("SlotAfterMode", slotAfterMode);
            joinAlerts.Save(ini);
            ini.Set("HotkeysGameOnly", hotkeysGameOnly ? 1 : 0);
            ini.Set("AutoUpdate", autoUpdateOn ? 1 : 0);
            foreach (string ignored in ignoredOnlineServers) ini.Set("IgnoredServer", ignored);
            ini.Set("NavCollapsed", navRailCollapsed ? 1 : 0);
            ini.Set("KeyMacrosEnabled", macrosEnabled ? 1 : 0);
            ini.Set("KeyMacrosGameOnly", macrosGameOnly ? 1 : 0);
            ini.Set("KeyMacros", KeyMacroItem.SerializeList(keyMacros));
            if (!string.IsNullOrEmpty(mySteamName))
                ini.Set("MySteamName", mySteamName);
            ini.Set("ThemeMode", themeMode);
            ini.Set("EnhancedScaling", enhancedScaling ? 1 : 0);
            ini.Set("CustomSampleVer", customSampleVer);
            if (!string.IsNullOrEmpty(updateUrl)) ini.Set("UpdateUrl", updateUrl);
            // 收藏轮询的勾选偏好；一个都没勾也要写（表示"用户就是要全不选"）
            var picked = new List<string>();
            if (lvSrv != null)
                for (int i = 0; i < serverRows.Count; i++)
                    if (serverRows[i].Checked) picked.Add(Convert.ToString(serverRows[i].Tag));
            ini.Set("Checked", string.Join("|", picked.ToArray()));
            return ini.Save(paths.Settings);

        }
        catch (Exception ex) { Native.LogWarn("SaveSettings", ex); return false; }
    }
}
