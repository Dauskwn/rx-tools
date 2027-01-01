using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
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

public static class Native
{
    internal static bool IsGmodProcess(string name)
    {
        return string.Equals(name, "gmod", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "gmod_win64", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "gmod_x64", StringComparison.OrdinalIgnoreCase);
    }
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern void keybd_event(byte b, byte s, uint f, UIntPtr e);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr h, uint acc, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetTokenInformation(IntPtr token, int cls, out uint info, int len, out int ret);
    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);

    // 当前进程是否以管理员身份运行
    public static bool IsElevated()
    {
        IntPtr token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), 0x0008 /*TOKEN_QUERY*/, out token)) return false;
            uint elev;
            int ret;
            if (!GetTokenInformation(token, 20 /*TokenElevation*/, out elev, 4, out ret)) return false;
            return elev != 0;
        }
        catch { return false; }
        finally { if (token != IntPtr.Zero) CloseHandle(token); }
    }

    [DllImport("kernel32.dll")] static extern void Sleep(uint ms);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint mapType);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode);

    [StructLayout(LayoutKind.Explicit, Size = 220, CharSet = CharSet.Unicode)]
    struct DEVMODEW
    {
        [FieldOffset(68)] public short dmSize;
        [FieldOffset(172)] public int dmPelsWidth;
        [FieldOffset(176)] public int dmPelsHeight;
    }

    public static int GetPrimaryDisplayScalePct()
    {
        try
        {
            var primary = Screen.PrimaryScreen;
            int logicalW = (primary != null) ? primary.Bounds.Width : GetSystemMetrics(0);
            if (logicalW <= 0) return 100;
            string devName = (primary != null && !string.IsNullOrEmpty(primary.DeviceName)) ? primary.DeviceName : null;
            var dm = new DEVMODEW();
            dm.dmSize = 220;
            if (!EnumDisplaySettingsW(devName, -1 /* ENUM_CURRENT_SETTINGS */, ref dm))
                return 100;
            if (dm.dmPelsWidth <= 0) return 100;
            int pct = (int)Math.Round(dm.dmPelsWidth * 100.0 / logicalW);
            if (pct < 50 || pct > 500) return 100;
            return pct;
        }
        catch { return 100; }
    }

    internal static bool IsWindowResponsive(IntPtr hwnd, int timeoutMs)
    {
        if (hwnd == IntPtr.Zero) return false;
        UIntPtr res;
        return SendMessageTimeout(hwnd, 0, UIntPtr.Zero, IntPtr.Zero, 0x0002 /* SMTO_ABORTIFHUNG */, (uint)Math.Max(50, timeoutMs), out res) != IntPtr.Zero;
    }

    // ===== 输入法切换（避免中文输入法吞键）=====
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint idThread);
    [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[] lpList);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadKeyboardLayoutW(string id, uint flags);
    [DllImport("user32.dll")] static extern bool UnloadKeyboardLayout(IntPtr hkl);

    const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;

    static IntPtr FindInstalledEnglishLayout()
    {
        try
        {
            int n = GetKeyboardLayoutList(0, null);
            if (n <= 0 || n > 64) return IntPtr.Zero;
            var list = new IntPtr[n];
            int got = GetKeyboardLayoutList(n, list);
            for (int i = 0; i < got; i++)
            {
                uint langId = unchecked((uint)list[i].ToInt64()) & 0xFFFFu;
                if (langId == 0x0409u) return list[i];
            }
        }
        catch { }
        return IntPtr.Zero;
    }

    public static IntPtr SwitchToEnglish(IntPtr hwnd)
    {
        IntPtr dummy;
        return SwitchToEnglish(hwnd, out dummy);
    }

    public static IntPtr SwitchToEnglish(IntPtr hwnd, out IntPtr tempLoaded)
    {
        IntPtr old = IntPtr.Zero;
        tempLoaded = IntPtr.Zero;
        try
        {
            uint pid;
            uint tid = GetWindowThreadProcessId(hwnd, out pid);
            old = GetKeyboardLayout(tid);
            IntPtr en = FindInstalledEnglishLayout();
            if (en == IntPtr.Zero)
            {
                en = LoadKeyboardLayoutW("04090409", 0x00000001);
                if (en != IntPtr.Zero && en != old) tempLoaded = en;
            }
            if (en != IntPtr.Zero) PostMessage(hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, en);
        }
        catch { }
        return old;
    }

    public static void RestoreLayout(IntPtr hwnd, IntPtr layout)
    {
        RestoreLayout(hwnd, layout, IntPtr.Zero);
    }

    public static void RestoreLayout(IntPtr hwnd, IntPtr layout, IntPtr tempLoaded)
    {
        if (hwnd != IntPtr.Zero && layout != IntPtr.Zero)
        {
            try { PostMessage(hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, layout); }
            catch { }
        }
        if (tempLoaded != IntPtr.Zero && tempLoaded != layout)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    System.Threading.Thread.Sleep(120);
                    UnloadKeyboardLayout(tempLoaded);
                }
                catch { }
            });
        }
    }

    public static void PressCtrlV()
    {
        byte ctrl = (byte)(MapVirtualKeyW(0x11, 0) & 0xFF);
        byte v = (byte)(MapVirtualKeyW(0x56, 0) & 0xFF);
        keybd_event(0x11, ctrl, 0, UIntPtr.Zero);
        Sleep(4);
        keybd_event(0x56, v, 0, UIntPtr.Zero);
        Sleep(4);
        keybd_event(0x56, v, 2, UIntPtr.Zero);
        Sleep(4);
        keybd_event(0x11, ctrl, 2, UIntPtr.Zero);
    }

    public delegate bool EnumWndProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr h, EnumWndProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, StringBuilder l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageW(IntPtr h, uint msg, IntPtr w, string l);
    public static void SetCueBanner(IntPtr h, string text)
    {
        try { SendMessageW(h, 0x1501, (IntPtr)1, text); } catch { }   // EM_SETCUEBANNER
    }
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
    public delegate bool EnumProc(IntPtr h, IntPtr p);

    public struct RECT { public int L, T, R, B; }

    public const int WM_RX_WAKE = 0x8001;
    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    static readonly object logLock = new object();

    public static void MakeTopmost(IntPtr h)
    {
        SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    public static void ForceForegroundWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        IntPtr fg = GetForegroundWindow();
        uint curTid = GetCurrentThreadId();
        uint fgPid;
        uint fgTid = (fg != IntPtr.Zero) ? GetWindowThreadProcessId(fg, out fgPid) : 0;
        bool attached = false;
        try
        {
            if (fgTid != 0 && fgTid != curTid)
                attached = AttachThreadInput(curTid, fgTid, true);
            ShowWindow(hwnd, 5); // SW_SHOW
            MakeTopmost(hwnd);
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        catch { }
        finally
        {
            if (attached)
            {
                try { AttachThreadInput(curTid, fgTid, false); } catch { }
            }
        }
    }

    public static Rectangle GetTargetScreenBounds()
    {
        try
        {
            IntPtr gw = FindGameWindow();
            if (gw != IntPtr.Zero) return Screen.FromHandle(gw).Bounds;
        }
        catch { }
        try { return Screen.PrimaryScreen.Bounds; }
        catch { return new Rectangle(0, 0, GetSystemMetrics(0), GetSystemMetrics(1)); }
    }

    public static void CenterPhysical(IntPtr h)
    {
        RECT r;
        if (!GetWindowRect(h, out r)) return;
        int w = r.R - r.L, ht = r.B - r.T;
        Rectangle scr = GetTargetScreenBounds();
        SetWindowPos(h, IntPtr.Zero, scr.X + (scr.Width - w) / 2, scr.Y + (scr.Height - ht) / 2, 0, 0, 0x0001 | 0x0004 | 0x0010);
    }

    public static string LogPath = "";

    static readonly Dictionary<string, long> warnTicks = new Dictionary<string, long>();

    public static void LogWarn(string tag, Exception ex)
    {
        if (ex == null || string.IsNullOrEmpty(LogPath)) return;
        string msg = (ex.Message ?? "").Replace('\r', ' ').Replace('\n', ' ');
        if (msg.Length > 200) msg = msg.Substring(0, 200);
        string t = string.IsNullOrEmpty(tag) ? "app" : tag;
        string key = t + "|" + ex.GetType().Name + "|" + msg;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        long window = System.Diagnostics.Stopwatch.Frequency * 5L;
        lock (logLock)
        {
            long prev;
            if (warnTicks.TryGetValue(key, out prev) && (now - prev) < window) return;
            if (warnTicks.Count >= 64) warnTicks.Clear();
            warnTicks[key] = now;
        }
        Log("[WARN] " + t + ": " + ex.GetType().Name + " - " + msg);
    }

    public static void Log(string s)
    {
        if (string.IsNullOrEmpty(LogPath)) return;
        try
        {
            lock (logLock)
            {
                try
                {
                    var fi = new FileInfo(LogPath);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        string bak = LogPath + ".old";
                        if (File.Exists(bak)) File.Delete(bak);
                        File.Move(LogPath, bak);
                    }
                }
                catch { }
                File.AppendAllText(LogPath, DateTime.Now.ToString("MM-dd HH:mm:ss.fff") + "  " + s + "\r\n", Encoding.UTF8);
            }
        }
        catch { }
    }

    public static long GetLogSizeBytes()
    {
        if (string.IsNullOrEmpty(LogPath)) return 0;
        try
        {
            lock (logLock)
            {
                long total = 0;
                var fi = new FileInfo(LogPath);
                if (fi.Exists) total += fi.Length;
                var fiOld = new FileInfo(LogPath + ".old");
                if (fiOld.Exists) total += fiOld.Length;
                return total;
            }
        }
        catch { return 0; }
    }

    public static bool ClearLog()
    {
        if (string.IsNullOrEmpty(LogPath)) return false;
        try
        {
            lock (logLock)
            {
                if (File.Exists(LogPath)) File.Delete(LogPath);
                string bak = LogPath + ".old";
                if (File.Exists(bak)) File.Delete(bak);
                return true;
            }
        }
        catch { return false; }
    }

    public static int PidOf(IntPtr h)
    {
        uint pid;
        GetWindowThreadProcessId(h, out pid);
        return (int)pid;
    }

    public static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

    static bool IsExtendedVk(int vk)
    {
        return (vk >= 0x21 && vk <= 0x28)
            || vk == 0x2D || vk == 0x2E
            || vk == 0x5B || vk == 0x5C || vk == 0x5D
            || vk == 0x6F || vk == 0xA3 || vk == 0xA5;
    }

    public static void KeyDown(int vk)
    {
        if (vk <= 0 || vk > 255) return;
        byte sc = (byte)(MapVirtualKeyW((uint)vk, 0) & 0xFF);
        uint flags = IsExtendedVk(vk) ? 0x0001u : 0u;
        keybd_event((byte)vk, sc, flags, UIntPtr.Zero);
    }

    public static void KeyUp(int vk)
    {
        if (vk <= 0 || vk > 255) return;
        byte sc = (byte)(MapVirtualKeyW((uint)vk, 0) & 0xFF);
        uint flags = 0x0002u | (IsExtendedVk(vk) ? 0x0001u : 0u);
        keybd_event((byte)vk, sc, flags, UIntPtr.Zero);
    }

    public static void TapKeyCombo(int[] vks)
    {
        if (vks == null || vks.Length == 0) return;
        for (int i = 0; i < vks.Length; i++) KeyDown(vks[i]);
        Sleep(25);
        for (int i = vks.Length - 1; i >= 0; i--) KeyUp(vks[i]);
    }

    public static void PressEnter()
    {
        byte sc = (byte)(MapVirtualKeyW(0x0D, 0) & 0xFF);
        keybd_event(0x0D, sc, 0, UIntPtr.Zero);
        Sleep(6);
        keybd_event(0x0D, sc, 2, UIntPtr.Zero);
    }

    // 找 Garry's Mod 主窗口（class Valve001）
    public static IntPtr FindGameWindow()
    {
        IntPtr found = IntPtr.Zero;
        try
        {
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h)) return true;
                var cls = new StringBuilder(64);
                GetClassNameW(h, cls, 64);
                if (cls.ToString() != "Valve001") return true;
                RECT r;
                if (GetWindowRect(h, out r) && (r.R - r.L) > 400) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return found;
    }

    [DllImport("kernel32.dll")]
    static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);

    [ThreadStatic] static IntPtr lastForeground;
    [ThreadStatic] static uint lastForegroundPid;
    [ThreadStatic] static int lastForegroundTick;
    [ThreadStatic] static string lastForegroundName;

    public static string ForegroundProcess()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return "";
        uint pid;
        GetWindowThreadProcessId(fg, out pid);
        if (pid == 0) return "";
        // 每次都核对前台窗口及进程，只短暂复用同一窗口的文件名。
        int now = Environment.TickCount;
        if (fg == lastForeground && pid == lastForegroundPid && unchecked((uint)(now-lastForegroundTick)) < 200)
            return lastForegroundName;
        string name = ProcessImageName(pid);
        lastForeground = fg;
        lastForegroundPid = pid;
        lastForegroundTick = now;
        lastForegroundName = name;
        return name;
    }

    static string ProcessImageName(uint pid)
    {
        IntPtr process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process != IntPtr.Zero)
        {
            try
            {
                int size = 1024;
                var path = new StringBuilder(size);
                if (QueryFullProcessImageName(process, 0, path, ref size))
                    return Path.GetFileNameWithoutExtension(path.ToString());
            }
            catch (ArgumentException) { /* 路径无法解析时沿用进程名查询 */ }
            finally { CloseHandle(process); }
        }
        try
        {
            using (var proc = System.Diagnostics.Process.GetProcessById((int)pid))
            {
                return proc.ProcessName ?? "";
            }
        }
        catch { return ""; }
    }

    internal static bool IsEditionMainTitle(string title)
    {
        return System.Text.RegularExpressions.Regex.IsMatch(title ?? "",
            @"\ARX 工具箱 V[0-9]+\.[0-9]+\.[0-9]+" + AppInfo.APP_EDITION_SUFFIX + @"\z");
    }

    public static bool ActivateExistingInstance()
    {
        try
        {
            int selfPid;
            string selfName;
            using (var cur = System.Diagnostics.Process.GetCurrentProcess())
            {
                selfPid = cur.Id;
                selfName = cur.ProcessName;
            }
            System.Diagnostics.Process[] list = System.Diagnostics.Process.GetProcessesByName(selfName);
            bool activated = false;
            for (int i = 0; i < list.Length; i++)
            {
                using (System.Diagnostics.Process p = list[i])
                {
                    if (!activated && p.Id != selfPid)
                    {
                        // 托盘状态下可见窗口可能只是准星或倒计时。
                        int targetPid = p.Id;
                        IntPtr targetHwnd = IntPtr.Zero;
                        EnumWindows(delegate(IntPtr h, IntPtr l)
                        {
                            uint wpid;
                            GetWindowThreadProcessId(h, out wpid);
                            if ((int)wpid != targetPid) return true;
                            var title = new StringBuilder(128);
                            GetWindowTextW(h, title, title.Capacity);
                            if (!IsEditionMainTitle(title.ToString())) return true;
                            targetHwnd = h;
                            return false;
                        }, IntPtr.Zero);
                        if (targetHwnd != IntPtr.Zero)
                        {
                            PostMessage(targetHwnd, (uint)WM_RX_WAKE, IntPtr.Zero, IntPtr.Zero);
                            if (IsWindowVisible(targetHwnd))
                            {
                                if (IsIconic(targetHwnd)) ShowWindow(targetHwnd, 9);
                                else ShowWindow(targetHwnd, 5);
                                SetForegroundWindow(targetHwnd);
                            }
                            activated = true;
                        }
                    }
                }
            }
            return activated;
        }
        catch { return false; }
    }

    // ===== 主题与圆角绘制辅助 =====
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObj);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool ValidateRect(IntPtr hWnd, IntPtr lpRect);
    [DllImport("user32.dll")] public static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);
    [DllImport("user32.dll")] public static extern IntPtr GetWindowDC(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [StructLayout(LayoutKind.Sequential)]
    public struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public bool fErase;
        public RECT rcPaint;
        public bool fRestore;
        public bool fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }

    [DllImport("user32.dll")] public static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT ps);
    [DllImport("user32.dll")] public static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT ps);

    public static void ApplyDarkScrollBar(IntPtr hwnd, bool dark)
    {
        if (hwnd == IntPtr.Zero) return;
        try { SetWindowTheme(hwnd, dark ? "DarkMode_Explorer" : "Explorer", null); }
        catch { }
    }

    public static bool IsSystemDarkMode()
    {
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (key != null)
                {
                    object val = key.GetValue("AppsUseLightTheme");
                    if (val != null) return Convert.ToInt32(val) == 0;
                }
            }
        }
        catch { }
        return false;
    }

    public static void SetDarkTitleBar(IntPtr hwnd, bool dark)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            int useDark = dark ? 1 : 0;
            // DWMWA_USE_IMMERSIVE_DARK_MODE: 20 (Win10 2004+ / Win11), 19 (旧版 Win10)
            if (DwmSetWindowAttribute(hwnd, 20, ref useDark, 4) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref useDark, 4);
        }
        catch { }
    }

    public static bool TrySetDwmRoundedCorners(IntPtr hwnd, Color borderColor)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            int pref = 2; // DWMWCP_ROUND (Win11 原生 8px 抗锯齿圆角与阴影)
            if (DwmSetWindowAttribute(hwnd, 33, ref pref, 4) != 0)
                return false;
            int colorRef = (borderColor.B << 16) | (borderColor.G << 8) | borderColor.R;
            DwmSetWindowAttribute(hwnd, 34, ref colorRef, 4); // DWMWA_BORDER_COLOR
            return true;
        }
        catch { return false; }
    }

    public static void ApplyRoundRegion(Control c, int radius)
    {
        if (c == null || c.IsDisposed || c.Width <= 0 || c.Height <= 0) return;
        IntPtr hrgn = IntPtr.Zero;
        try
        {
            int d = radius * 2;
            hrgn = CreateRoundRectRgn(0, 0, c.Width + 1, c.Height + 1, d, d);
            if (hrgn != IntPtr.Zero)
            {
                Region old = c.Region;
                c.Region = Region.FromHrgn(hrgn);
                if (old != null) old.Dispose();
            }
        }
        catch { }
        finally
        {
            if (hrgn != IntPtr.Zero) DeleteObject(hrgn);
        }
    }

    public static GraphicsPath RoundedPath(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0) return path;
        int rad = Math.Max(0, Math.Min(radius, Math.Min(r.Width, r.Height) / 2));
        if (rad <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        int d = rad * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRoundedRect(Graphics g, Brush b, Rectangle r, int radius)
    {
        if (g == null || b == null || r.Width <= 0 || r.Height <= 0) return;
        SmoothingMode old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = RoundedPath(r, radius))
            g.FillPath(b, path);
        g.SmoothingMode = old;
    }

    public static void DrawRoundedRect(Graphics g, Pen p, Rectangle r, int radius)
    {
        if (g == null || p == null || r.Width <= 0 || r.Height <= 0) return;
        SmoothingMode old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = RoundedPath(r, radius))
            g.DrawPath(p, path);
        g.SmoothingMode = old;
    }

    // ===== 32-bit Per-Pixel Alpha 分层窗口（UpdateLayeredWindow）=====
    [StructLayout(LayoutKind.Sequential)]
    struct POINT_API { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    struct SIZE_API { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("gdi32.dll", SetLastError = true)]
    static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll", SetLastError = true)]
    static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll", SetLastError = true)]
    static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(
        IntPtr hwnd, IntPtr hdcDst, ref POINT_API pptDst, ref SIZE_API psize,
        IntPtr hdcSrc, ref POINT_API pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

    const int ULW_ALPHA = 0x00000002;
    const byte AC_SRC_OVER = 0x00;
    const byte AC_SRC_ALPHA = 0x01;

    /// <summary>
    /// 把 32bpp Premultiplied ARGB 位图一次性提交到 WS_EX_LAYERED 窗口（每像素真 Alpha，零紫边、抗锯齿）。
    /// </summary>
    public static bool PushLayeredBitmap(IntPtr hwnd, Bitmap bmp, int left, int top, byte masterAlpha)
    {
        if (hwnd == IntPtr.Zero || bmp == null || bmp.Width <= 0 || bmp.Height <= 0) return false;
        IntPtr screenDc = IntPtr.Zero;
        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBmp = IntPtr.Zero;
        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return false;
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return false;
            hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
            if (hBitmap == IntPtr.Zero) return false;
            oldBmp = SelectObject(memDc, hBitmap);

            var size = new SIZE_API { cx = bmp.Width, cy = bmp.Height };
            var srcPt = new POINT_API { x = 0, y = 0 };
            var dstPt = new POINT_API { x = left, y = top };
            var blend = new BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = masterAlpha,
                AlphaFormat = AC_SRC_ALPHA
            };
            return UpdateLayeredWindow(hwnd, screenDc, ref dstPt, ref size, memDc, ref srcPt, 0, ref blend, ULW_ALPHA);
        }
        catch { return false; }
        finally
        {
            if (oldBmp != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, oldBmp);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
    public static extern void CopyMemory(IntPtr dest, IntPtr src, UIntPtr count);

    static bool HasNonBlackPixel(Bitmap bmp)
    {
        if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0) return false;
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var bd = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            int cols = 16, rows = 12;
            for (int ry = 1; ry < rows; ry++)
            {
                int y = bmp.Height * ry / rows;
                IntPtr rowPtr = new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride);
                for (int rx = 1; rx < cols; rx++)
                {
                    int x = bmp.Width * rx / cols;
                    int argb = Marshal.ReadInt32(rowPtr, x * 4);
                    int r = (argb >> 16) & 0xFF;
                    int g = (argb >> 8) & 0xFF;
                    int b = argb & 0xFF;
                    if (r > 6 || g > 6 || b > 6) return true;
                }
            }
            return false;
        }
        finally
        {
            bmp.UnlockBits(bd);
        }
    }

    [DllImport("user32.dll")] internal static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool IsValidDpiAwarenessContext(IntPtr context);
    internal static readonly IntPtr GdiScaled = new IntPtr(-5);
    [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr first, IntPtr second);
    internal static bool UsesGdiScaling(IntPtr hwnd)
    {
        try { return AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(hwnd), GdiScaled); }
        catch (EntryPointNotFoundException) { return false; }
    }
    internal static bool SupportsGdiScaling()
    {
        try { return IsValidDpiAwarenessContext(GdiScaled); }
        catch (EntryPointNotFoundException) { return false; }
    }
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT_API point);

    public static Bitmap CaptureWindowBitmap(IntPtr hwnd, out string method)
    {
        // PrintWindow 输出物理像素。仅在 OCR 采集期间以相同单位读取窗口矩形。
        IntPtr previous = IntPtr.Zero;
        try
        {
            try { previous = SetThreadDpiAwarenessContext(new IntPtr(-3)); }
            catch (EntryPointNotFoundException) { }
            return CaptureWindowPixels(hwnd, out method);
        }
        finally { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }

    static Bitmap CaptureWindowPixels(IntPtr hwnd, out string method)
    {
        method = "none";
        if (hwnd == IntPtr.Zero) return null;
        if (IsIconic(hwnd)) { method = "minimized"; return null; }

        // 排除标题栏和边框，避免小窗口或跨屏后中心点偏移。
        RECT r;
        var origin = new POINT_API();
        if (!GetClientRect(hwnd, out r) || !ClientToScreen(hwnd, ref origin)) { method = "rect_fail"; return null; }
        int w = r.R - r.L, h = r.B - r.T;
        if (w < 400 || h < 300) { method = "too_small"; return null; }
        if ((long)w * h > 34000000) { method = "too_large"; return null; }

        bool isFg = (GetForegroundWindow() == hwnd);
        bool responsive = IsWindowResponsive(hwnd, 500);
        Bitmap bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            if (!responsive)
            {
                if (isFg && GetForegroundWindow() == hwnd)
                {
                    using (var g = Graphics.FromImage(bmp))
                        g.CopyFromScreen(origin.x, origin.y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                    method = "screen_hung_fg";
                    return bmp;
                }
                method = "hung_bg";
                bmp.Dispose();
                return null;
            }
            bool pwOk = false;
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Black);
                IntPtr hdc = g.GetHdc();
                try
                {
                    pwOk = PrintWindow(hwnd, hdc, 3 /* PW_CLIENTONLY | PW_RENDERFULLCONTENT */);
                }
                finally
                {
                    g.ReleaseHdc(hdc);
                }
            }
            if (pwOk && HasNonBlackPixel(bmp))
            {
                method = isFg ? "printwindow_fg" : "printwindow_bg";
                return bmp;
            }
            if (isFg && GetForegroundWindow() == hwnd)
            {
                using (var g = Graphics.FromImage(bmp))
                    g.CopyFromScreen(origin.x, origin.y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                method = "screen_fallback";
                return bmp;
            }
            method = pwOk ? "pw_blank" : "pw_fail";
            bmp.Dispose();
            return null;
        }
        catch
        {
            bmp.Dispose();
            method = "exception";
            return null;
        }
    }
}

[ComImport]
[Guid("5b0d3235-4dba-4d44-865e-8f1d0e4fd04d")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMemoryBufferByteAccess
{
    void GetBuffer(out IntPtr buffer, out uint capacity);
}
