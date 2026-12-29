using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

internal sealed class OcrService
{
    string lastOcrCapMethod = "";

    OcrEngine cachedOcrEngine = null;
    bool ocrEngineInitTried = false;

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
            // OCR 引擎限制同时适用于全图和每个放大裁片。原图保留给局部复读。
            int limit = Math.Min(3200, (int)OcrEngine.MaxImageDimension);
            double ratio = Math.Min(Math.Max(1, scale), (double)limit / Math.Max(w, h));
            int nw = Math.Max(1, (int)Math.Round(w * ratio)), nh = Math.Max(1, (int)Math.Round(h * ratio));
            if (nw != w || nh != h)
            {
                scaledOwned = new Bitmap(nw, nh, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(scaledOwned))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.DrawImage(bmp, new Rectangle(0, 0, nw, nh), 0, 0, w, h, GraphicsUnit.Pixel);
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

        // ③ 标题通用于多种拒连原因，只作为居中复读线索。
        if (flat.IndexOf("人数已满", StringComparison.Ordinal) >= 0
            || flat.IndexOf("服务器已满", StringComparison.Ordinal) >= 0
            || flat.IndexOf("Serverisfull", StringComparison.OrdinalIgnoreCase) >= 0)
            return "modal_full";
        if (flat.IndexOf("CONNREJECT", StringComparison.OrdinalIgnoreCase) >= 0
            || flat.IndexOf("Disconnected", StringComparison.OrdinalIgnoreCase) >= 0)
            return "modal_unknown";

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

    static string DialogText(string text)
    {
        return Regex.Replace(text ?? "", @"[\s\p{P}\p{S}]", "").ToUpperInvariant();
    }

    const string CapacityHint = @"已满|人满|人数满|满员|满服|满人|空位|人数上限|人数已达|SERVER(?:IS)?FULL|NO(?:FREE|AVAILABLE|PLAYER|SLOTS)";

    internal static bool IsFullDialog(string text)
    {
        string flat = DialogText(text);
        if (Regex.IsMatch(flat, @"加载|连接中|正在连接|LOADING|CONNECTING|未满|没满|未达|尚未|并非|NOTFULL|封禁|密码|BANNED|PASSWORD|超时|TIMEOUT")) return false;
        // 标题与按钮限定弹窗范围。完整拒连码允许只辨认出一个按钮。
        Match header = Regex.Match(flat, @"^(?:DISCONNECTEDBY)?(?:S[2Z]C?)?CONN?REJ?ECT");
        bool strong = header.Success;
        if (!strong) header = Regex.Match(flat, @"^DISCONNECTED(?:BYS[2Z][C0ON]{1,5}REJ?EC?T)?");
        if (!header.Success) return false;
        Match buttons = Regex.Match(flat, @"(?:COPY(?:关闭|CLOSE)|关闭COPY|COPY|关闭|CLOSE)$");
        if (!buttons.Success || buttons.Index <= header.Length) return false;
        bool both = buttons.Value.Contains("COPY") && buttons.Value != "COPY";
        if (!strong && !both) return false;

        string reason = flat.Substring(header.Length, buttons.Index - header.Length);
        const string subject = @"^(?:当前|本)?(?:服务器|此服务器|本服)?(?:玩家)?";
        const string capacity = @"(?:人数?已满|人数满了?|已满员?|满员|满服|(?:没有|无)(?:可用的?)?空位|人数已达到?上限|已达到?人数上限)";
        const string later = @"(?:请?稍后(?:再试|重试))?$";
        if (Regex.IsMatch(reason, subject + capacity + later)) return true;
        // 1080p 缩放后「稍」可能漏掉禾旁。仅放宽这一整句，仍要求标题和两个按钮。
        if (both && reason == "服务器人数已满请肖后再试") return true;
        if (Regex.IsMatch(reason, @"^(?:THE)?(?:SERVER(?:IS)?FULL|NO(?:FREE|AVAILABLE)?(?:PLAYER)?SLOTS(?:AVAILABLE)?)(?:PLEASETRYAGAINLATER)?$")) return true;
        // 正文严重残缺或实拍中「满」误读为「腐」时，标题和两个按钮都必须可靠。
        return strong && both && Regex.IsMatch(reason, @"^(?:服务器人数?已腐请稍后再试|满人|人满|满了|满请稍后再试)$");
    }

    internal static string BlockedReason(string text)
    {
        string flat = DialogText(text);
        if (!Regex.IsMatch(flat, @"^(DISCONNECTED|S[2Z]C?CONNREJECT|CONNECTIONFAILED|连接失败|断开连接|已断开连接)")
            || !Regex.IsMatch(flat, @"(关闭|CLOSE|COPY)$")) return null;
        if (Regex.IsMatch(flat, "密码错误|密码不正确|密码无效|需要密码|BADPASSWORD|INVALIDPASSWORD|WRONGPASSWORD|PASSWORDREQUIRED"))
            return "服务器需要密码或密码错误";
        if (Regex.IsMatch(flat, "已被封禁|被封禁|被禁止进入|被封锁|YOU(?:ARE|HAVEBEEN)BANNED|BANNEDFROM|STEAMIDISBANNED"))
            return "服务器提示已封禁";
        if (Regex.IsMatch(flat, "版本不匹配|版本不一致|版本过旧|版本不兼容|VERSIONMISMATCH|DIFFERENTCLASS(TABLE|ES)|CLIENTOUTOFDATE|SERVERISOUTOFDATE|NEWERPROTOCOL|OLDERPROTOCOL"))
            return "游戏与服务器版本不兼容";
        return null;
    }

    // 必须有明确的断线、重启或超时正文，不能仅凭通用标题重试。
    internal static bool IsDisconnectDialog(string text)
    {
        string flat = DialogText(text);
        return Regex.IsMatch(flat, @"^(?:DISCONNECTED|连接断开|已断开连接|断开连接)(?:BY(?:SERVER|CONSOLE))?"
            + @"(?:DISCONNECTED|SERVER(?:IS)?(?:RESTARTING|SHUTDOWN|SHUTTINGDOWN)|TIMEDOUT|CONNECTIONTIMEDOUT|LOSTCONNECTIONTOSERVER|服务器(?:正在)?重启中?|连接超时|与服务器断开连接)"
            + @"(?:COPY关闭|COPYCLOSE|关闭COPY|关闭|CLOSE)$");
    }

    internal static bool IsRetryFailure(string text)
    {
        // 连接失败标题可能漏读。只有正文明确表示重试已结束，且能确认是弹窗才算。
        string flat = DialogText(text);
        const string reason = @"CONNECTIONFAILEDAFTER[1-9][0-9]?RETR(?:Y|IES)";
        return Regex.IsMatch(flat, "^CONNECTIONFAILED" + reason + "(?:COPY|关闭|CLOSE|COPY关闭|COPYCLOSE|关闭COPY)$")
            || Regex.IsMatch(flat, "^" + reason + "(?:COPY关闭|COPYCLOSE|关闭COPY)$");
    }

    internal static Rectangle DialogRegion(int w, int h, bool wide)
    {
        // Source 弹窗可能保持约 380×100 像素，也可能按游戏 UI 比例放大。
        // 同时考虑两种情况；超宽屏不随横向分辨率无限扩张。
        int basis = Math.Min(h, (int)Math.Round(w * .75));
        int width = Math.Min(w, Math.Max(wide ? 820 : 460, (int)Math.Round(basis * (wide ? .78 : .43))));
        int height = Math.Min(h, Math.Max(wide ? 224 : 130, (int)Math.Round(basis * (wide ? .22 : .12))));
        return new Rectangle((w-width)/2, (h-height)/2, width, height);
    }

    // 在标题和正文之间横向探测深色面板两边。只有左右对称、宽度合理时才按其尺寸归一化。
    static int PanelEdge(Bitmap bmp, int direction)
    {
        int x = bmp.Width / 2, y = bmp.Height / 2;
        if (y + 2 >= bmp.Height) return 0;
        int bg = bmp.GetPixel(x, y).G, outside = 0;
        for (int dx = 96; dx < Math.Min(x, 660); dx++)
        {
            int at = x + dx * direction;
            if (Math.Abs(bmp.GetPixel(at, y).G - bg) > 12 && Math.Abs(bmp.GetPixel(at, y+2).G - bg) > 12)
            {
                if (++outside >= 4) return dx - 3;
            }
            else outside = 0;
        }
        return 0;
    }

    internal static int PanelWidth(Bitmap bmp)
    {
        int l = PanelEdge(bmp, -1), r = PanelEdge(bmp, 1);
        return l > 0 && r > 0 && Math.Abs(l-r) <= 8 ? l+r-1 : 0;
    }

    string ReadDialog(Bitmap bmp, int width, bool retry, bool taller = false)
    {
        if (width == 0)
        {
            var region = DialogRegion(bmp.Width, bmp.Height, retry);
            using (var part = bmp.Clone(region, bmp.PixelFormat))
                return OcrBitmapText(part, retry ? 4 : 3);
        }
        int w = Math.Min(bmp.Width, width + width / 10), h = Math.Min(bmp.Height, (int)Math.Round(width * (taller ? .38 : .32)));
        var crop = new Rectangle((bmp.Width-w)/2, (bmp.Height-h)/2,w,h);
        int target = retry ? 4 : 3;
        using (var normalized = new Bitmap(418*target,(taller ? 144 : 122)*target,PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(normalized))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(bmp, new Rectangle(0,0,normalized.Width,normalized.Height), crop, GraphicsUnit.Pixel);
            }
            return OcrBitmapText(normalized, 1);
        }
    }

    internal static bool DarkDialogCenter(Bitmap bmp)
    {
        int dark = 0;
        for (int y = -3; y <= 3; y++)
            for (int x = -8; x <= 8; x++)
            {
                Color c = bmp.GetPixel(bmp.Width / 2 + x * Math.Min(16, bmp.Width / 100), bmp.Height / 2 + y * Math.Min(8, bmp.Height / 100));
                if (Math.Max(c.R, Math.Max(c.G, c.B)) <= 85) dark++;
            }
        return dark >= 85; // 17×7 个采样点，允许标题、按钮和亮字
    }

    // 深色 GMod 背景也可能没有文字。只认非黑、平坦且没有文字或面板边缘的中央区域。
    internal static bool EmptyDialogArea(Bitmap bmp)
    {
        int x = bmp.Width / 2, y = bmp.Height / 2;
        if (x < 180 || y < 48 || PanelWidth(bmp) != 0) return false;
        int background = bmp.GetPixel(x, y).G;
        if (background < 26) return false;
        for (int dy = -26; dy <= 26; dy += 2)
            for (int dx = -160; dx <= 160; dx += 3)
                if (Math.Abs(bmp.GetPixel(x + dx, y + dy).G - background) > 12) return false;
        return true;
    }

    // Source 的连接进度条位于面板左下方，满员弹窗的同一位置没有绿色进度块。
    internal static bool HasConnectProgress(Bitmap bmp, int panel)
    {
        if (panel < 240 || bmp.Height < panel * .32) return false;
        int left = (bmp.Width-panel)/2;
        int rows = 0;
        for (int y = bmp.Height/2 + panel*9/100; y <= bmp.Height/2 + panel*13/100; y++)
        {
            int green = 0;
            for (int x = left + panel*5/100; x <= left + panel*10/100; x++)
            {
                Color c = bmp.GetPixel(x,y);
                if (c.G >= 72 && c.G > c.R + 25 && c.G > c.B + 40) green++;
            }
            if (green >= panel/100 && ++rows >= panel/55) return true;
        }
        return false;
    }

    // Steam 刚收到请求时上一轮弹窗可能还在，下一次常规 OCR 时新弹窗又已出现。
    // 短时间只看连接条，不启动多个 OCR 任务，也不把旧满员框当作新请求的结果。
    internal static bool ProbeConnectProgress(long attempt)
    {
        IntPtr game = Native.FindGameWindow();
        if (game == IntPtr.Zero) return false;
        long until = attempt + System.Diagnostics.Stopwatch.Frequency * 4 / 10;
        for (int i = 0; i < 5 && System.Diagnostics.Stopwatch.GetTimestamp() < until; i++)
        {
            if (i > 0) System.Threading.Thread.Sleep(35);
            string method;
            using (Bitmap frame = Native.CaptureWindowBitmap(game, out method))
            {
                if (frame == null || method == "screen_hung_fg") return false;
                if (DarkDialogCenter(frame) && HasConnectProgress(frame, PanelWidth(frame))) return true;
            }
        }
        return false;
    }

    // 等空位时只检查中央是否已有面板，不做 OCR，不保存截图。
    internal static bool CaptureClearBaseline()
    {
        IntPtr game = Native.FindGameWindow();
        if (game == IntPtr.Zero) return false;
        string method;
        using (Bitmap frame = Native.CaptureWindowBitmap(game, out method))
        {
            if (frame == null || method == "screen_hung_fg") return false;
            return EmptyDialogArea(frame) || (!DarkDialogCenter(frame) && PanelWidth(frame) == 0);
        }
    }

    internal static bool NeedsDialogRetry(string scene, string center)
    {
        if (IsFullDialog(center) || IsRetryFailure(center)) return false;
        return scene == "modal_full" || scene == "modal_unknown" || Regex.IsMatch(DialogText(center), "DISCONNECTED|REJECT|CONNECTIONFAILED|RETRIES|稍后再试|" + CapacityHint);
    }

    internal string OcrScene(out string lastOcrRaw, out string dialog)
    {
        dialog = "unknown";
        lastOcrRaw = "";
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
                if (capMethod == "hung_bg") return "hung";
                if (capMethod == "pw_blank" || capMethod == "pw_fail") return "occluded_blank";
                return "fail";
            }

            string result = ReadFrame(fullBmp, out lastOcrRaw, out dialog);
            if (capMethod == "screen_hung_fg" && result != "loading_plugin")
            {
                dialog = "unknown";
                return "hung";
            }
            return result;
        }
    }

    internal string ReadFrame(Bitmap fullBmp, out string lastOcrRaw, out string dialog)
    {
            lastOcrRaw = "";
            dialog = "unknown";
            int scale = fullBmp.Width < 1280 ? 2 : 1;
            string text = OcrBitmapText(fullBmp, Math.Max(1, scale));
            if (text == null) return "fail";
            lastOcrRaw = text;

            string scene = ClassifyOcrText(text);
            string flat = Regex.Replace(text, @"\s+", "");
            // 背景列表可能含有 Loading 字样。明确的加载进度仍优先保护。
            bool busy = scene == "loading" || Regex.IsMatch(flat,
                "正在加载|加载中|加载插件|加载地图|Loading(map|addons)|Sendingclientinfo", RegexOptions.IgnoreCase);
            bool dark = DarkDialogCenter(fullBmp);
            if (!busy && !Regex.IsMatch(DialogText(text), "DISCONNECTED|REJECT|CONNECTIONFAILED|RETRIES|稍后再试|" + CapacityHint)
                && ((!dark && (scene == "menu" || scene == "list" || scene == "connecting" || scene == "other"))
                    || ((scene == "blank" || scene == "other" || scene == "connecting") && EmptyDialogArea(fullBmp))))
                dialog = "clear";
            if ((dark || scene == "modal_full" || scene == "modal_unknown") && !busy && scene != "console" && scene != "loading_plugin")
            {
                int panel = PanelWidth(fullBmp);
                string center = ReadDialog(fullBmp, panel, false);
                if (panel > 0 && (scene == "blank" || scene == "other" || scene == "connecting")
                    && !Regex.IsMatch(DialogText(center + text), "DISCONNECTED|REJECT|CONNECTIONFAILED|RETRIES|稍后再试|" + CapacityHint)
                    && (Regex.IsMatch(DialogText(center), "正在连接服务器|CONNECTINGTOSERVER")
                        || HasConnectProgress(fullBmp,panel)))
                {
                    dialog = "clear";
                    return "connecting";
                }
                // 同一帧只补读小区域，不能把两档倍率当成两帧确认。
                string reason = BlockedReason(center);
                if (reason == null && !IsDisconnectDialog(center) && NeedsDialogRetry(scene, center))
                {
                    center = ReadDialog(fullBmp, panel, true, Regex.IsMatch(DialogText(center), "CONNECTIONFAILED|RETRIES"));
                    reason = BlockedReason(center);
                }
                if (reason != null)
                {
                    lastOcrRaw = center;
                    dialog = "blocked:" + reason;
                    return "modal_blocked";
                }
                bool failed = IsRetryFailure(center);
                bool disconnected = IsDisconnectDialog(center);
                if (failed || disconnected || IsFullDialog(center))
                {
                    dialog = "unknown";
                    string bandText = OcrCroppedRegion(fullBmp, .02, .32, .46, .22, 3);
                    if (bandText == null) return scene;
                    string left = ClassifyOcrText(bandText);
                    if (left == "loading_plugin" || left == "loading" || left == "connecting") return left;
                    lastOcrRaw = center;
                    dialog = disconnected ? (Regex.IsMatch(DialogText(center),"重启|RESTARTING") ? "restart" : "disconnect")
                        : failed ? "failed" : "full";
                    if (disconnected) return "modal_disconnect";
                    return failed ? "modal_failed" : "modal_full";
                }
            }
            if (scene != "blank" && scene != "other" && scene != "connecting" && scene != "loading") return scene;

            // 读条界面左侧那行「正在加载插件中…」字小又灰，单独裁左中条带放大 3 倍再认
            string band = OcrCroppedRegion(fullBmp, 0.01, 0.29, 0.48, 0.28, fullBmp.Width <= 1280 ? 4 : 3);
            if (!string.IsNullOrEmpty(band))
            {
                string bs = ClassifyOcrText(band);
                if (bs == "loading_plugin" || bs == "loading" || bs == "connecting")
                {
                    lastOcrRaw = band;
                    return bs;
                }
            }

            if (scene == "loading" || scene == "connecting") return scene;
            // 宽区域只作原有冷却判断，不作为提前恢复依据。
            string mid = OcrCroppedRegion(fullBmp, 0.22, 0.28, 0.56, 0.44, 2);
            if (!string.IsNullOrEmpty(mid))
            {
                string ms = ClassifyOcrText(mid);
                if (ms == "modal_full" || ms == "modal_unknown" || ms == "menu")
                {
                    lastOcrRaw = mid;
                    return ms;
                }
            }
            return scene;
    }
}
