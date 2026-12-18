using System;

public partial class MainForm
{
    internal static void TestFullDialog(Action<string, bool, string> chk)
    {
        string title = "Disconnected by S2C_CONNREJECT\n";
        string body = "服 务 器 人 数 已 满,请稍后再试.";
        chk("满员弹窗需标题、正文和按钮", OcrService.IsFullDialog(title + body + "\nCopy 关闭")
            && !OcrService.IsFullDialog(title + body) && !OcrService.IsFullDialog(body + "关闭"), "");
        chk("实拍识别漏字仍可确认满员，其他拒连原因不提前重试",
            OcrService.IsFullDialog("Disconnected by S2 〔 CONNREJECT\n服 务 器 人 已 满 ， 请 稍 后 再 试 ，\ncopy\n关 闭")
            && !OcrService.IsFullDialog(title + "服务器连接失败，请稍后再试。Copy 关闭"), "");
        chk("只有疑似拒连且未确认时才补读", OcrService.NeedsDialogRetry("other", title + "服务器人已腐")
            && OcrService.NeedsDialogRetry("modal_full", "") && !OcrService.NeedsDialogRetry("blank", "")
            && !OcrService.NeedsDialogRetry("modal_full", title + body + "关闭"), "");
        foreach (string reason in new[] { "人数已满", "服务器满员", "当前服务器没有空位", "无可用空位", "已达到人数上限",
            "服务器玩家人数已达上限，请稍后重试", "Server is full", "No free slots available", "The server is full. Please try again later." })
            chk("拒连原因可简写：" + reason, OcrService.IsFullDialog(title + reason + "\n关闭"), "");
        chk("标题缺失部分时必须有两个按钮", OcrService.IsFullDialog("Disconnected\n人数已满\nCopy 关闭")
            && !OcrService.IsFullDialog("Disconnected\n人数已满\n关闭") && !OcrService.IsFullDialog("人数已满 Copy 关闭"), "");
        foreach (string reason in new[] { "", "请稍后再试", "服务器未满", "服务器正在连接", "服务器已满，正在加载地图", "密码错误",
            "服务器人数不足", "服务器已满？不是", "Server is not full", "Connection timed out", "Reserved slots only" })
            chk("拒绝不明确或矛盾的拒连提示：" + reason, !OcrService.IsFullDialog(title + reason + " Copy 关闭"), "");
        chk("保留实拍误读兼容和新短语补读", OcrService.IsFullDialog(title + "服务器人数已腐，请稍后再试 Copy 关闭")
            && !OcrService.IsFullDialog(title + "服务器人数已腐，请稍后再试 关闭")
            && OcrService.NeedsDialogRetry("other", "没有空位") && OcrService.NeedsDialogRetry("other", "Server is full"), "");
        foreach (string reason in new[] {"Bad password", "密码错误", "You have been banned", "你已被封禁", "Version mismatch", "版本不一致"})
            chk("拒连停止：" + reason, OcrService.BlockedReason(title + reason + " Copy 关闭") != null
                && !OcrService.IsDisconnectDialog(title + reason + " Copy 关闭"),"");
        foreach (string reason in new[] {"Disconnected Disconnected Copy 关闭", "Disconnected Server shutting down Close",
            "Disconnected 服务器正在重启 关闭", "Disconnected Connection timed out Copy Close"})
            chk("断线恢复监测：" + reason, OcrService.IsDisconnectDialog(reason)
                && OcrService.BlockedReason(reason)==null && !OcrService.IsFullDialog(reason),"");
        chk("通用标题不等于满员或重启",OcrService.ClassifyOcrText(title)=="modal_unknown"
            && !OcrService.IsDisconnectDialog("Disconnected Copy 关闭")
            && !OcrService.IsDisconnectDialog(title+" Copy 关闭")
            && OcrService.IsFullDialog(title+"服务器已满。 Copy 关闭"),"");
        chk("未知拒连、聊天及控制台不作重启判断",!OcrService.IsDisconnectDialog("Disconnected")
            && !OcrService.IsDisconnectDialog("Disconnected unknown Copy 关闭")
            && !OcrService.IsDisconnectDialog(title+body+" Copy 关闭")
            && OcrService.BlockedReason("聊天记录 Disconnected Bad password Copy 关闭")==null,"");
        var session = new JoinSession();
        string failed = "Connection failed\nConnection failed after 6 retries.\nCopy 关闭";
        chk("重试耗尽是连接失败，区别于满员", OcrService.IsRetryFailure(failed) && !OcrService.IsFullDialog(failed)
            && OcrService.IsRetryFailure("Connection failed after 4 retries. Copy Close"), "");
        chk("连接失败标题、聊天引用和重试中不提前恢复", !OcrService.IsRetryFailure("Connection failed Copy 关闭")
            && !OcrService.IsRetryFailure("聊天记录 " + failed) && !OcrService.IsRetryFailure("Connecting after 6 retries Copy 关闭"), "");
        string noisy = "Disconnected by S2 〔 〔 0 、 、 RE 〕 E 〔 T\n" + body;
        chk("缩放后残缺标题须同时确认满员正文及两个按钮", OcrService.IsFullDialog(noisy + "copy 关闭")
            && !OcrService.IsFullDialog(noisy + "关闭") && !OcrService.IsFullDialog(noisy.Replace("已 满", "不 足") + "copy 关闭")
            && !OcrService.IsFullDialog("聊天记录 " + noisy + "copy 关闭"), "");
        using (var frame = new System.Drawing.Bitmap(1280,720))
        {
            using (var g = System.Drawing.Graphics.FromImage(frame))
            {
                g.Clear(System.Drawing.Color.Gray);
                g.FillRectangle(System.Drawing.Brushes.Black,355,285,570,150);
            }
            chk("按画面实际边界定位居中弹窗", OcrService.DarkDialogCenter(frame) && OcrService.PanelWidth(frame) == 570, "");
        }
        chk("满员提示中稍误识为肖仍需两个按钮",OcrService.IsFullDialog(noisy.Replace("稍","肖")+"copy 关闭")
            && !OcrService.IsFullDialog(title+"服务器人数已满请肖后再试 关闭")
            && !OcrService.IsFullDialog(noisy.Replace("稍","肖").Replace("已 满","未 满")+"copy 关闭"),"");
        using (var background = new System.Drawing.Bitmap(1920,1080))
        using (var g = System.Drawing.Graphics.FromImage(background))
        {
            g.Clear(System.Drawing.Color.Black);
            bool black = OcrService.EmptyDialogArea(background);
            g.Clear(System.Drawing.Color.FromArgb(52,52,52));
            bool empty = OcrService.EmptyDialogArea(background);
            g.FillRectangle(System.Drawing.Brushes.Black,770,490,380,100);
            chk("深色无字背景可作基线，纯黑和残留弹窗不可",!black && empty && !OcrService.EmptyDialogArea(background),"");
        }
        string connectPath = Environment.GetEnvironmentVariable("RX_TEST_CONNECT_DIALOG");
        if (!string.IsNullOrEmpty(connectPath))
        using (var connecting = new System.Drawing.Bitmap(connectPath))
        {
            string raw, state;
            string kind = new OcrService().ReadFrame(connecting,out raw,out state);
            chk("实拍连接进度可作新一轮基线 " + kind + "/" + state,kind=="connecting" && state=="clear"
                && OcrService.HasConnectProgress(connecting,OcrService.PanelWidth(connecting)),"");
        }
        foreach (string samplePath in (Environment.GetEnvironmentVariable("RX_TEST_FULL_DIALOG") ?? "")
            .Split(new char[]{';'},StringSplitOptions.RemoveEmptyEntries))
        using (var source = new System.Drawing.Bitmap(samplePath))
        {
            var reader = new OcrService();
            foreach (int width in new[]{ source.Width, 1920 })
            using (var frame = new System.Drawing.Bitmap(source,width,width*source.Height/source.Width))
            {
                string raw, dialog;
                string scene = reader.ReadFrame(frame,out raw,out dialog);
                var replay = new JoinSession();
                replay.StartWatch();
                replay.BeginCooldown();
                long now = replay.AttemptTicks, hz = System.Diagnostics.Stopwatch.Frequency;
                using (var blank = new System.Drawing.Bitmap(frame.Width,frame.Height))
                {
                    using (var g = System.Drawing.Graphics.FromImage(blank))
                        g.Clear(System.Drawing.Color.FromArgb(52,52,52));
                    string baseline, ignored;
                    reader.ReadFrame(blank,out ignored,out baseline);
                    chk("深色基线后四秒确认新满员弹窗 " + width, baseline=="clear"
                        && !replay.ObserveDialog(baseline,now) && !replay.ObserveDialog(dialog,now+hz)
                        && replay.ObserveDialog(dialog,now+4*hz),"");
                }
                chk("实拍满员回放 " + width + " " + scene + "/" + dialog,
                    scene=="modal_full" && dialog=="full" && !OcrService.EmptyDialogArea(frame)
                    && !OcrService.HasConnectProgress(frame,OcrService.PanelWidth(frame)), "");
            }
        }
        using (var panorama = new System.Drawing.Bitmap(5120, 256))
        using (var scaled = OcrService.CreateSoftwareBitmapFromBitmap(panorama, 3))
            chk("超宽图等比限幅适配 OCR 引擎", scaled.PixelWidth <= 3200 && Math.Abs(scaled.PixelWidth - 20*scaled.PixelHeight) <= 10, "");
        session.StartWatch();
        session.CurrentAddress = "a";
        session.BeginCooldown();
        long t = session.AttemptTicks, f = System.Diagnostics.Stopwatch.Frequency;
        session.RecordScene("modal_full", t+31*f);
        session.RecordScene("modal_full", t+33*f);
        chk("只有断线关键字不计作冷却确认",session.EndOcrChecks==0,"");
        chk("首轮残留不可提前恢复", !session.ObserveDialog("full", t) && !session.ObserveDialog("full", t + 4*f), "");
        chk("新弹窗需连续两帧", !session.ObserveDialog("clear", t + 5*f)
            && !session.ObserveDialog("full", t + 7*f) && !session.ObserveDialog("unknown", t + 8*f)
            && !session.ObserveDialog("full", t + 9*f) && session.ObserveDialog("full", t + 11*f), "");
        session.ResumeWatch();
        chk("恢复后仅同服保留30秒保护", !session.CanLaunch("A", t + 29*f)
            && session.CanLaunch("b", t + 11*f) && session.CanLaunch("a", t + 30*f), "");
        session.BeginCooldown("", System.Diagnostics.Stopwatch.GetTimestamp()-7*f);
        t=session.AttemptTicks;
        chk("过期基线不解除旧弹窗保护",!session.ObserveDialog("disconnect",t+f) && !session.ObserveDialog("disconnect",t+4*f),"");
        session.BeginCooldown("", System.Diagnostics.Stopwatch.GetTimestamp());
        t=session.AttemptTicks;
        chk("有近期基线时断线弹窗仍需两次确认",!session.ObserveDialog("disconnect",t+f)
            && session.ObserveDialog("disconnect",t+4*f),"");
        session.BeginCooldown(); t=session.AttemptTicks;
        chk("不可重试原因需连续一致",!session.ObserveDialog("blocked:密码错误",t+f)
            && !session.ObserveDialog("blocked:版本不一致",t+4*f)
            && session.ObserveDialog("blocked:版本不一致",t+6*f),"");
        session.BeginCooldown(); t=session.AttemptTicks;
        session.CooldownExtended = true;
        chk("连接延长等待后仍可确认失败，旧弹窗和不同类型不能拼帧", !session.ObserveDialog("failed",t+2*f)
            && !session.ObserveDialog("failed",t+4*f) && !session.ObserveDialog("clear",t+6*f)
            && !session.ObserveDialog("full",t+36*f) && !session.ObserveDialog("failed",t+38*f)
            && session.ObserveDialog("failed",t+40*f), "");
    }
}
