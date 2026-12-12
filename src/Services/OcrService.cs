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

    internal string OcrScene(out string lastOcrRaw)
    {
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
}
