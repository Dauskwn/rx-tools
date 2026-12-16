using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Exercise services without a window, game, clipboard or network.
internal static class ServiceTests
{
    internal static void Run(Action<string, bool, string> check, string tmpDir)
    {
        string detail;
        var health = new AppPaths(Path.Combine(tmpDir, "health-private-dir"));
        Directory.CreateDirectory(health.Root);
        File.WriteAllText(health.Settings, "MySteamName=private-nickname\nHubKey=private-token\n");
        File.WriteAllText(health.Custom, "private-title\u0001[RXIMG:LOCAL]custom-images\\private-card.png\u0002");
        string summary = LocalHealth.Inspect(health, new string[] { "crosshairs\\private-missing.png", @"\\example.invalid\private\test.png" });
        check("本地诊断只统计缺图，跳过外部引用并隐藏个人信息", summary.Contains("引用 2，缺失 1，未检查 1")
            && summary.Contains("本地卡片图片：引用 1，缺失 1") && !summary.Contains("private") && !summary.Contains("example.invalid"), "");
        var featured = CrosshairCollection.Build();
        bool featuredOk = featured.Count == 20;
        var featuredNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var featuredImages = new HashSet<string>();
        int sourced = 0;
        foreach (var entry in featured)
        {
            var p = entry.Preset;
            featuredOk &= featuredNames.Add(p.Name);
            if (entry.Source.StartsWith("https://prosettings.net/blog/", StringComparison.Ordinal)) sourced++;
            else featuredOk &= entry.Group == "原创" || entry.Group == "醒目";
            string code = CrosshairShare.Encode(p);
            var restored = CrosshairCode.Parse("分享：" + code, out detail);
            featuredOk &= restored != null && CrosshairShare.Encode(restored) == code;
            using (var tile = CrosshairShare.Render(p))
            using (var stream = new MemoryStream())
            {
                tile.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                featuredOk &= tile.Height <= 38 && featuredImages.Add(Convert.ToBase64String(stream.ToArray()));
            }
        }
        check("精选库 12 套有出处，名称和渲染结果无重复", sourced == 12 && featuredNames.Count == 20 && featuredImages.Count == 20, "");
        var small = featured[0];
        var enlarged = small.ForDisplay(0);
        check("推荐大小放大小准星，手选倍率可分享且原始参数不变", enlarged.ScalePct > 100 && small.ForDisplay(100).ScalePct == 100
            && CrosshairCode.Parse(CrosshairShare.Encode(small.ForDisplay(300)), out detail).ScalePct == 300
            && small.Preset.ScalePct == 100 && enlarged.Length == small.Preset.Length, "");
        check("精选库 20 套均可完整绘制、分享并重新导入", featuredOk, "");
        var rxSource = new CrosshairPreset { Name = "本地方案", Starred = true, OffsetX = 12, OffsetY = -7,
            ColorIndex = Overlay.Palette.Length, Rgb = 0x12abcd, ScalePct = 325, ScaleStroke = false, OpacityPct = 73,
            Details = new CrossDetails { DotColor = 0x123457, DotOpacity = 61, DotShape = 2, EdgeColor = 0xabcdef,
                EdgeOpacity = 47, VerticalLength = 13, VerticalGap = 3, HiddenArms = 5, Radius = 17, RingWidth = 3 } };
        string rxCode = CrosshairShare.Encode(rxSource);
        var rxBack = CrosshairShare.Decode("队友：试试这个「" + rxCode + "」！");
        check("C3 聊天提取与高级参数往返", rxBack.Details.Encode() == rxSource.Details.Encode()
            && rxBack.ScalePct == 325 && !rxBack.ScaleStroke && rxBack.Rgb == rxSource.Rgb && rxBack.OpacityPct == 73, "");
        check("C3 不分享名称、偏移和星标", rxBack.Name != rxSource.Name && !rxBack.Starred
            && rxBack.OffsetX == 0 && rxBack.OffsetY == 0 && CrosshairShare.Encode(rxBack) == rxCode, "");
        foreach (string invalidRx in new[] { rxCode.Substring(0, rxCode.Length - 2) + (rxCode[rxCode.Length - 2] == 'A' ? "B" : "A")
            + rxCode[rxCode.Length - 1], rxCode + "\n" + rxCode })
        {
            bool rxRejected = false;
            try { CrosshairShare.Decode(invalidRx); } catch (FormatException) { rxRejected = true; }
            check(invalidRx.Length == rxCode.Length ? "C3 拒绝校验错码" : "C3 拒绝多码", rxRejected, "");
        }
        rxSource.CustomImagePath = "local.png";
        bool rxImageRejected = false;
        try { CrosshairShare.Encode(rxSource); } catch (InvalidOperationException) { rxImageRejected = true; }
        check("C3 图片方案拒绝生成分享码", rxImageRejected, "");
        var rxArm = new CrosshairPreset { Thickness = 1, DotSize = 0, OutlineWidth = 0, Gap = 3, Length = 8,
            OpacityPct = 50, Details = new CrossDetails { HiddenArms = 13 } };
        using (var rxLayer = CrosshairShare.Render(rxArm))
        using (var rxStream = new MemoryStream())
        {
            rxLayer.Save(rxStream, System.Drawing.Imaging.ImageFormat.Png);
            rxStream.Position = 0;
            using (var rxPng = new System.Drawing.Bitmap(rxStream))
            {
                int rxCenter = rxPng.Width / 2;
                check("C3 透明 PNG 单右臂保留原中心及全局透明度", rxPng.Width == rxPng.Height && rxPng.Width % 2 == 1
                    && rxCenter >= 11 && rxPng.GetPixel(rxCenter - 4, rxCenter).A == 0
                    && rxPng.GetPixel(rxCenter + 3, rxCenter).A == 0 && rxPng.GetPixel(rxCenter + 4, rxCenter).A == 128
                    && rxPng.GetPixel(rxCenter + 11, rxCenter).A == 128, "");
            }
        }
        var ringCross = CrosshairCode.Parse(CrosshairCode.OwExample, out detail);
        var circle = CrosshairCode.Parse("Type\tCircle\r\nColor: Cyan\r\nCenter Gap: 12\r\nDot Size: 3\r\nDot Opacity: 0%", out detail);
        check("守望中英文圆环与圆环十字", ringCross != null && ringCross.StyleIndex == 8 && ringCross.Gap == 6 && ringCross.DotSize == 2
            && circle != null && circle.StyleIndex == 7 && circle.Length == 12 && circle.DotSize == 0 && circle.Rgb == 0xffff, detail);
        var owDot = CrosshairCode.Parse("类型：点，准点大小：3，准点不透明度：80%，不透明度：0%", out detail);
        check("守望独立点透明度与无效输入", owDot != null && owDot.StyleIndex == 6 && owDot.OpacityPct == 80
            && CrosshairCode.Parse("Type: Dot; Dot Opacity: 0", out detail) == null && CrosshairCode.Parse("类型：十字；长度：-5", out detail) == null, "");
        check("CS 整段示例可用，单行线宽引导粘贴整套参数", CrosshairCode.Parse(CrosshairCode.CsExample, out detail) != null
            && CrosshairCode.Parse("cl_crosshairthickness 0.5", out detail) == null && detail.Contains("线宽") && detail.Contains("CS 示例"), "");
        var cfg = CrosshairCode.Parse("cl_crosshairsize 2; cl_crosshairgap \"-2\"; cl_crosshaircolor 5; cl_crosshaircolor_r 123; cl_crosshair_t true", out detail);
        check("CS 配置文本解析及混杂指令拒绝", cfg != null && cfg.StyleIndex == 5 && cfg.Gap == 2 && cfg.Rgb == 0x7bff00
            && CrosshairCode.Parse("cl_crosshairsize 3; echo test", out detail) == null, "");
        var thin = CrosshairCode.Parse("0;P;c;1;h;0;0t;1;0l;5;0o;2;0a;1;1b;0", out detail);
        using (var cross = new Overlay())
        using (var bitmap = new System.Drawing.Bitmap(100, 100))
        using (var g = System.Drawing.Graphics.FromImage(bitmap))
        {
            ringCross.ApplyScalarToOverlay(cross);
            bool centered = true;
            foreach (int width in new int[] { 1, 2 })
            foreach (int size in new int[] { 1, 2, 3, 4 })
            {
                cross.Thickness = width; cross.DotSize = size;
                g.Clear(System.Drawing.Color.Transparent);
                cross.DrawCrosshair(g, 50, 50);
                int area = 0, mx = 0, my = 0;
                for (int i = 47; i <= 52; i++)
                for (int j = 47; j <= 52; j++)
                {
                    int a = bitmap.GetPixel(i, j).A;
                    area += a; mx += i * a; my += j * a;
                }
                int axis = 100 - (width == 2 ? 1 : 0);
                centered &= 2 * mx == axis * area && 2 * my == axis * area && Math.Abs(area - 255 * size * size) < 10;
            }
            check("圆环十字不同奇偶线宽和点径共用中心且保持覆盖面积", centered, "");
            var custom = thin.Clone();
            custom.Starred = true; custom.DotSize = 1;
            custom.Details = new CrossDetails { DotColor = 0xff0001, DotOpacity = 50, VerticalLength = 9, VerticalGap = 5, HiddenArms = 1 };
            var customBack = CrosshairPreset.DeserializePresets(CrosshairPreset.SerializePresets(new List<CrosshairPreset> { custom }))[0];
            customBack.ApplyScalarToOverlay(cross);
            g.Clear(System.Drawing.Color.Transparent); cross.DrawCrosshair(g, 50, 50);
            var middle = bitmap.GetPixel(50, 50);
            check("高级准星独立点色和透明度、纵臂、隐藏左臂及星标往返", customBack.Starred && custom.MatchesOverlay(cross)
                && middle.R == 255 && middle.A == 128 && bitmap.GetPixel(45,50).A == 0 && bitmap.GetPixel(55,50).G == 255
                && bitmap.GetPixel(50,63).G == 255 && bitmap.GetPixel(50,54).A == 0, "");
            thin.ApplyScalarToOverlay(cross);
            bool symmetric = true;
            foreach (int pct in new int[] { 50, 100, 133, 150, 200, 300, 500 })
            {
                cross.ScalePct = pct;
                g.Clear(System.Drawing.Color.Transparent);
                cross.DrawCrosshair(g, 50, 50);
                int axis = pct == 150 || pct == 200 ? 99 : 100;
                for (int i = 1; i < 99; i++)
                {
                    int alpha = bitmap.GetPixel(i, 50).A;
                    symmetric &= alpha == bitmap.GetPixel(axis - i, 50).A && alpha == bitmap.GetPixel(50, i).A;
                    if (pct == 100) symmetric &= (alpha != 0) == (Math.Abs(i - 50) >= 3 && Math.Abs(i - 50) <= 7);
                }
            }
            check("绿色细十字四臂对称、间隙与臂长正确", symmetric, "");
            cross.ScaleStroke = false;
            var savedScale = CrosshairPreset.FromOverlay("放大", cross);
            var loadedScale = CrosshairPreset.DeserializePresets(CrosshairPreset.SerializePresets(new List<CrosshairPreset> { savedScale }))[0];
            check("准星缩放随方案往返，基础线宽不变", loadedScale.ScalePct == 500 && !loadedScale.ScaleStroke && loadedScale.MatchesOverlay(cross), "");
        }
        var cs = CrosshairCode.Parse("CSGO-wAD3c-ykt5L-zvZ98-vBisR-6sWPA", out detail);
        check("CS 短码：青色、负间距与无描边", cs != null && cs.Rgb == 65535 && cs.Gap == 0 && cs.OutlineWidth == 0, detail);
        var modern = CrosshairCode.Parse("CSvbPubOq37zTGqtsPTP5QTrp5CB4xFXiKRLfzJsm49ZRe", out detail);
        check("CS2 长码：红色中心点", modern != null && modern.Rgb == 0xff0000 && modern.Length == 5 && modern.DotSize == 1, detail);
        var val = CrosshairCode.Parse("0;s;1;P;c;8;u;1234ABFF;h;0;0l;4;0o;2;1b;0;A;c;2;S;c;3", out detail);
        check("无畏契约仅取主准星，方案保留 RGB", val != null && val.Length == 4 && val.Gap == 2
            && CrosshairPreset.DeserializePresets(CrosshairPreset.SerializePresets(new List<CrosshairPreset> { val }))[0].Rgb == 0x1234ab, detail);
        var point = CrosshairCode.Parse("0;P;d;1;z;3;0b;0;1b;0", out detail);
        check("无畏契约单点", point != null && point.StyleIndex == 6 && point.DotSize == 3, detail);
        check("拒绝错码、不可见主准星和截断输入", CrosshairCode.Parse("CSGO-wAD3c-ykt5L-zvZ98-vBisR-6sWPB", out detail) == null
            && CrosshairCode.Parse("0;P;0b;0;1b;0", out detail) == null && CrosshairCode.Parse("0;P;c", out detail) == null
            && CrosshairCode.Parse("0;P;c;8;u;123", out detail) == null && CrosshairCode.Parse("0;P;q;1", out detail) == null, "");
        var paths = new AppPaths(Path.Combine(tmpDir, "services"));
        Directory.CreateDirectory(paths.Images);
        var ini = new SettingsStore();
        ini.Set("Checked", "");
        ini.Set("IgnoredServer", "one");
        ini.Set("IgnoredServer", "two");
        ini.Set("Value", "a=b=c");
        bool saved = ini.Save(paths.Settings);
        var settings = new List<KeyValuePair<string, string>>(SettingsStore.Read(paths.Settings));
        check("配置往返：空值、重复键和等号", saved && settings.Count == 4 && settings[0].Value == ""
            && settings[1].Value == "one" && settings[2].Value == "two" && settings[3].Value == "a=b=c", "");

        var session = new JoinSession();
        session.SetTargets(new List<string> { "first", "second" });
        session.StartTyping();
        IntPtr game = new IntPtr(42);
        int pasteGeneration = session.Generation;
        check("粘贴前检查前台，切窗后不补发回车", session.CanSend(pasteGeneration, game, game)
            && !session.CanSend(pasteGeneration, game, new IntPtr(43)) && !session.CanSend(pasteGeneration, IntPtr.Zero, IntPtr.Zero), "");
        check("只还原本次写入的命令，保留玩家另行复制的相同文本", JoinSession.OwnsPaste("connect a", 7, "connect a", 7)
            && !JoinSession.OwnsPaste("connect a", 7, "connect a", 8) && !JoinSession.OwnsPaste("connect a", 7, "connect b", 7)
            && !JoinSession.OwnsPaste(null, 0, null, 0), "");
        bool rotation = session.NextTarget() == "first" && session.NextTarget() == "second";
        session.SetTargets(new List<string> { "other" });
        check("轮询与替换目标", rotation && session.NextTarget() == "other", "");
        session.Stop();
        session.StartWatch();
        session.SetWatchResult(2, 1, 1, 0, 0);
        bool partial = session.Summary() == "等待空位";
        session.SetWatchResult(2, 2, 2, 0, 0);
        bool overtime = session.Summary() == "5K 等待结局";
        session.SetWatchResult(2, 2, 0, 0, 0);
        check("仅全部目标暂缓才提示等待重启或 5K 结局", partial && overtime && session.Summary() == "等待重启", "");
        session.BeginCooldown();
        check("已发出请求后冷却覆盖上一轮监测状态", session.Summary() == "冷却中", "");
        int generation = session.Generation;
        session.OcrHoldSend = true;
        session.Stop();
        session.StartTap();
        bool clearedHold = !session.OcrHoldSend;
        bool staleSend = session.CanSend(pasteGeneration, game, game);
        session.OcrHoldSend = true;
        check("旧任务和加载待确认期间不发送按键", !staleSend && !session.CanSend(session.Generation, game, game), "");
        session.OcrHoldSend = false;
        check("重启进服后旧 OCR 结果失效，冷却及暂停状态清零", generation != session.Generation
            && session.Active && !session.Typing && !session.Watching && clearedHold
            && session.SlotWatchCooldownRemainSec() == 0, "");

        var clock = new TimerService { TotalSeconds = 60 };
        var start = new DateTime(2026, 1, 1);
        clock.Reset(true, start);
        clock.TogglePause(start.AddMilliseconds(1250));
        bool paused = clock.RemainingSeconds == 59 && !clock.Advance(start.AddSeconds(75));
        clock.Seek(12, start.AddSeconds(76));
        clock.TogglePause(start.AddSeconds(90));
        clock.Advance(start.AddSeconds(95));
        check("倒计时暂停、跳转、恢复", paused && clock.RemainingSeconds == 7 && clock.Running && !clock.Paused, "");
        clock.Advance(start.AddSeconds(105));
        check("倒计时结束归零", !clock.Running && clock.RemainingSeconds == 0, "");
        var sample = new ServerRoundState { ModeName = "5K", RoundTimeLeft = 8 };
        check("自动计时模式与负校准下限", TimerAutoSync.DurationSeconds(sample) == 1080
            && TimerAutoSync.DurationSeconds(null) == 1020 && TimerAutoSync.RemainingSeconds(sample, 1, -10) == 0
            && TimerAutoSync.RemainingSeconds(null, 1, 0) == -1, "");

        var cards = new CustomStore(paths);
        File.WriteAllText(paths.Custom, "旧标题\u0002多行\u0001一\r\n二\u0002", Encoding.UTF8);
        cards.Load();
        bool moved = cards.Swap(0, 1);
        cards.Load();
        check("旧格式卡片、换行和排序往返", moved && cards.Count == 2 && cards[0].Title == "多行"
            && cards[0].Body == "一\r\n二" && cards[1].Title == "旧标题" && cards[1].Body == "", "");
        string rel = Path.Combine("custom-images", "test.png");
        string path = paths.ResolveLocalImagePath(rel);
        File.WriteAllBytes(path, new byte[] { 1 });
        string imageBody = CustomBody.BuildLocalImageBody(rel);
        cards.Append("A", imageBody);
        cards.Append("B", imageBody);
        string imageId = cards[2].Id;
        check("连续删除共享图片时保留撤销所需文件", cards.RemoveAt(2, true) && cards.RemoveAt(2, true)
            && File.Exists(path) && cards.UndoRemoval() && File.Exists(path) && cards[2].Title == "B" && cards[2].Id != imageId, "");
        cards.Append("A", imageBody);
        cards.Swap(2, 3);
        bool retained = cards.RemoveAt(2) && File.Exists(path);
        check("共享图片保留至最后一个引用删除", retained && cards[2].Title == "B", "");
        // 允许读取和普通写入，但禁止替换：错误地降级成直接覆盖时此测试会失败。
        using (File.Open(paths.Custom, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            check("保存失败保留原图及卡片", !cards.Update(2, "changed", "text") && !cards.RemoveAt(2)
                && cards[2].Body == imageBody && File.Exists(path), "");
        }
        cards.Load();
        check("成功替换卡片后才清理原图", cards[2].Body == imageBody && cards.Update(2, "changed", "text")
            && !File.Exists(path), "");
        string stable = cards[2].Id;
        bool organized = cards.Organize(2, "常用", true, false) && cards.Update(2, "多行", "一\r\n二") && cards.Move(2, 0);
        cards.Load();
        check("同名同内容卡片移动后，星标和分组随稳定 ID 保留", organized && cards[0].Id == stable && cards[0].Starred
            && cards[0].Group == "常用" && !cards[1].Starred && cards[1].Id != stable, "");
        check("移除分组保留卡片", cards.Organize(0, "", false, true) && cards.Count == 3 && cards[0].Starred, "");
        var locked = new CustomStore(paths);
        using (File.Open(paths.Custom, FileMode.Open, FileAccess.Read, FileShare.None)) locked.Load();
        check("正文读取失败后，即使解除锁定也不允许空列表覆盖旧卡片", locked.ReadFailed && !locked.Append("sample", "example"), "");
        using (File.Open(Path.Combine(paths.Root, CustomStore.MetaName), FileMode.Open, FileAccess.Read, FileShare.None)) locked.Load();
        check("分组文件暂时不可读时保留正文并阻止写入", locked.ReadFailed && locked.Count == 3 && !locked.RemoveAt(0), "");
        locked.Load();
        check("重新加载后恢复稳定 ID 及迁移备份", !locked.ReadFailed && locked[0].Id == stable && locked[0].Starred
            && File.ReadAllText(paths.Custom + ".pre-ux3").StartsWith("旧标题\u0002"), "");
        var uploads = new ImageStore(paths);
        string url = "https://rx-tools.pages.dev/img/0123456789abcdef01234567.gif";
        string token = Guid.NewGuid().ToString("N");
        string body = CustomBody.BuildUrlImageBody(url, token);
        check("暂存凭证只对原 RX 直链有效", uploads.RememberUpload(url, token)
            && !uploads.RememberUpload(url + "?x", token) && uploads.RecoverUpload(url + "?x") == ""
            && new ImageStore(paths).RecoverUpload(url) == token, "");
        using (File.Open(paths.Custom, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            check("卡片写入失败仍可恢复上传凭证", !locked.Append("图片", body) && uploads.RecoverUpload(url) == token, "");
        check("成功保存卡片才清理暂存凭证", locked.Append("图片", body) && uploads.RecoverUpload(url) == "", "");
        int last = locked.Count - 1;
        check("编辑同一直链保留凭证，换图后可通过原链接恢复删除权限",
            locked.Update(last, "改名", CustomBody.BuildUrlImageBody(url)) && locked[last].Body == body
            && locked.Update(last, "新图", CustomBody.BuildUrlImageBody("https://example.invalid/new.png"))
            && uploads.RecoverUpload(url) == token, "");

        string dirtyLine = @"C:\Users\Alice\Desktop\test.txt C:/Users/Bob/a.log /Users/Carol/b HubKey=secret123 76561198012345678 [WARN] fail";
        string cleanLine = MainForm.SanitizeDiagnosticLine(dirtyLine);
        check("反馈诊断行脱敏（正反斜杠用户目录、密钥与 SteamID64）",
            !cleanLine.Contains("Alice") && !cleanLine.Contains("Bob") && !cleanLine.Contains("Carol")
            && !cleanLine.Contains("secret123") && !cleanLine.Contains("76561198012345678")
            && cleanLine.Contains("<USER>") && cleanLine.Contains("HubKey=***") && cleanLine.Contains("<ID>"), cleanLine);

        check("Windows 版本号标签识别 Win10 与 Win11 Build",
            MainForm.FormatWindowsVersionLabel("26100", true) == "Win11 (26100) x64"
            && MainForm.FormatWindowsVersionLabel("19045", true) == "Win10 (19045) x64"
            && MainForm.FormatWindowsVersionLabel("bad", true) == "", "");

        int realDpi = Native.GetPrimaryDisplayScalePct();
        check("真实主屏缩放百分比位于合理区间", realDpi >= 50 && realDpi <= 500, realDpi.ToString());

        string diagLog = Path.Combine(tmpDir, "feedback_diag.log");
        File.WriteAllLines(diagLog, new[]
        {
            "12:00:00 normal startup",
            @"12:00:01 [WARN] C:\Users\Bob\App\ocr.png OCR hung_bg token=abc999"
        }, Encoding.UTF8);
        string diagText = MainForm.BuildFeedbackDiagnostics(diagLog, 125);
        string combined = MainForm.AppendDiagnosticsToFeedback(new string('A', 970), diagText, 1000);
        check("反馈环境摘要抽取最近异常并严格限长 1000",
            diagText.Contains("DPI=125%") && diagText.Contains("OCR hung_bg")
            && !diagText.Contains("Bob") && !diagText.Contains("abc999")
            && combined.Length <= 1000 && combined.StartsWith(new string('A', 970), StringComparison.Ordinal), "");

        string bigLog = Path.Combine(tmpDir, "feedback_diag_big.log");
        var bigSb = new StringBuilder();
        while (Encoding.UTF8.GetByteCount(bigSb.ToString()) < 8188)
            bigSb.Append("12:00:00 normal filler line for padding\r\n");
        bigSb.Append("12:00:01 [WARN] 中文截断边界测试行 truncated_head_error\r\n");
        bigSb.Append(new string('x', 8200)).Append("\r\n");
        bigSb.Append("12:00:02 [WARN] 尾部完整错误 tail_valid_error\r\n");
        File.WriteAllText(bigLog, bigSb.ToString(), new UTF8Encoding(false));
        string bigDiag = MainForm.BuildFeedbackDiagnostics(bigLog, 150);
        check("大日志尾部截断丢弃残缺首行且无乱码",
            bigDiag.Contains("tail_valid_error") && !bigDiag.Contains("truncated_head_error")
            && bigDiag.IndexOf('\uFFFD') < 0, bigDiag);
    }
}
