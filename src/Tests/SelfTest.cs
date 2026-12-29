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
    void DumpUi()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("RX 工具箱 UI dump  " + AppInfo.APP_VERSION + "  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("title " + Text);
            sb.AppendLine("form " + ClientSize.Width + "x" + ClientSize.Height);
            foreach (var kv in navPages)
            {
                Control pg = kv.Value;
                if (pg == null) continue;
                sb.AppendLine();
                sb.AppendLine("[nav " + kv.Key + "] " + pg.Text + "  (" + pg.Controls.Count + " 个直接子控件)");
                DumpControls(sb, pg, "  ", 0);
            }
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            if (!AppPaths.CanWriteDir(dir))
            {
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RXToolbox");
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(Path.Combine(dir, "dump-ui.log"), sb.ToString(), new UTF8Encoding(true));
        }
        catch { }
    }

    static void DumpControls(StringBuilder sb, Control parent, string indent, int depth)
    {
        if (depth > 3) return;
        foreach (Control c in parent.Controls)
        {
            string text = c.Text ?? "";
            if (text.Length > 40) text = text.Substring(0, 40) + "…";
            text = text.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
            sb.Append(indent).Append(c.GetType().Name).Append(" \"").Append(text).Append("\"");
            sb.Append("  x=").Append(c.Left).Append(" y=").Append(c.Top);
            sb.Append(" w=").Append(c.Width).Append(" h=").Append(c.Height);
            sb.Append(" vis=").Append(c.Visible ? 1 : 0);
            if (!c.Enabled) sb.Append(" disabled");
            sb.AppendLine();
            if (c.Controls.Count > 0) DumpControls(sb, c, indent + "  ", depth + 1);
        }
    }

    public static int SelfTest()
    {
        int pass = 0, fail = 0;
        var sb = new StringBuilder();
        sb.AppendLine("RX 工具箱自检 " + AppInfo.APP_VERSION + " " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine();

        Action<string, bool, string> chk = delegate(string name, bool ok, string detail)
        {
            if (ok) { pass++; sb.AppendLine("  PASS  " + name); }
            else { fail++; sb.AppendLine("  FAIL  " + name + "    " + detail); }
        };

        string tmpDir = Path.Combine(Path.GetTempPath(), "rx_selftest_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmpDir);
            TestGeneral(chk);
            TestSettingsLifecycle(chk, tmpDir);
            TestDownloadAndRuntime(chk, tmpDir);
            TestTimerAndHotkeys(chk);
            TestUpdate(chk, tmpDir);
            TestHudAndNavigation(chk, tmpDir);
            TestControlsAndMacros(chk);
            TestCustomImages(chk, tmpDir);
            TestJoinAndStatus(chk, tmpDir);
            TestFullDialog(chk);
            AddonTests.Run(chk, tmpDir);
            ServiceTests.Run(chk, tmpDir);
        }
        catch (Exception ex)
        {
            chk("自检异常", false, ex.ToString());
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
        sb.AppendLine();
        sb.AppendLine(string.Format("结果：{0} 通过，{1} 失败", pass, fail));

        try
        {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            if (!AppPaths.CanWriteDir(dir))
            {
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RXToolbox");
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(Path.Combine(dir, "selftest.log"), sb.ToString(), new UTF8Encoding(true));
        }
        catch { }
        Console.WriteLine(sb.ToString());
        return fail;
    }
}
