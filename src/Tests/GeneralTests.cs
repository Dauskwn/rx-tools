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
    static void TestSettingsLifecycle(Action<string, bool, string> chk, string tmpDir)
    {
        string dir = Path.Combine(tmpDir, "startup");
        Directory.CreateDirectory(dir);
        var local = new AppPaths(dir);
        string commitPath = Path.Combine(dir, "locked.txt");
        File.WriteAllText(commitPath, "original");
        int writes = 0;
        using (var lockedFile = File.Open(commitPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            bool ok = TextFile.AtomicWrite(commitPath, delegate(Stream stream) { writes++; stream.WriteByte(1); });
            chk("提交冲突不会重放写入委托或覆盖原文件", !ok && writes == 1 && File.ReadAllText(commitPath) == "original", "");
        }
        chk("解除占用后可以继续保存", TextFile.AtomicWriteText(commitPath,"ready") && File.ReadAllText(commitPath) == "ready", "");
        string wakeTitle = "RX 工具箱 " + AppInfo.APP_VERSION + AppInfo.APP_EDITION_SUFFIX;
        chk("托盘唤醒只匹配同版正式主窗口", Native.IsEditionMainTitle(wakeTitle)
            && !Native.IsEditionMainTitle(wakeTitle + " · DEV") && !Native.IsEditionMainTitle("倒计时")
            && !Native.IsEditionMainTitle(wakeTitle + "（玩家版）"), "");
        var ini = new SettingsStore();
        ini.Set("MySteamName","RX\r\nsecond line\0");
        ini.Set("AutoUpdate",0);
        chk("昵称不会在设置里另起一行",ini.Save(local.Settings) &&
            File.ReadAllLines(local.Settings).Length == 2 && !File.ReadAllText(local.Settings).Contains("\0"),"");
        const string address = "127.0.0.1:27015";
        string png = Path.Combine(dir, "sample.png");
        using (var image = new Bitmap(24,24))
        {
            using (var g = Graphics.FromImage(image)) g.Clear(Color.Green);
            image.Save(png,System.Drawing.Imaging.ImageFormat.Png);
        }
        File.WriteAllText(local.Favorites,address+"|Example|\r\n");
        ini.Set("NavCollapsed",1);
        ini.Set("Checked",address);
        ini.Set("CrossImg",png);
        ini.Save(local.Settings);
        using (var mf = new MainForm(null,new [] { "测试" }, new [] { new string[0] },dir))
        {
            var rule = mf.keyMacros[0];
            int oldTrigger = rule.TriggerVk, oldMod = rule.TriggerMod;
            rule.TriggerVk = mf.filterKeys[0] / 16;
            rule.TriggerMod = mf.filterKeys[0] % 16;
            bool filterConflict = mf.MacroConflictAt(0).Length > 0;
            rule.TriggerVk = rule.TargetVks[0]; rule.TriggerMod = 2;
            chk("按住宏识别滤镜快捷键和带修饰键的自触发",filterConflict && mf.MacroConflictAt(0).Length > 0,"");
            rule.TriggerVk = oldTrigger; rule.TriggerMod = oldMod;
            string disk = File.ReadAllText(local.Settings);
            chk("收起导航启动时保留准星图片和已选服务器", !mf.settingsReloadFailed &&
                mf.overlay.CustomImagePath == png && disk.Contains("CrossImg="+png) && disk.Contains("Checked="+address), "");
            int before = mf.origFore.Count;
            for (int i=0; i<10; i++)
                using (var dlg = new Form())
                {
                    dlg.Controls.Add(new Button());
                    mf.ThemeDialog(dlg);
                }
            chk("连续释放十个对话框后主题字典回到原大小",mf.origFore.Count == before, "");
        }
    }

    static void TestGeneral(Action<string, bool, string> chk)
    {

        // ---- 4. JSON 转义 ----
        string raw = "引号\"反斜杠\\换行\n制表\t控制\u000b\u000c中文";
        string esc = MiniJson.JsonEsc(raw);
        chk("JSON 往返", MiniJson.JsonUnesc(esc) == raw && esc.IndexOf("\\u000b", StringComparison.Ordinal) >= 0, "得到 " + Esc0(MiniJson.JsonUnesc(esc)));
        chk("JSON 字段读取", MiniJson.JsonField("{\"a\":\"x\\ny\",\"b\":2}", "a") == "x\ny", "");
        string pathSnap = "C:\\Games\\SteamLibrary\\steamapps\\common\\GarrysMod\\garrysmod\\addons\\sample\\file.txt";
        string pathJson = "{\"ok\":true,\"data\":\"" + MiniJson.JsonEsc(pathSnap) + "\"}";
        string pathRead = MiniJson.JsonField(pathJson, "data");
        chk("JSON 反斜杠路径不二次反转义", pathRead == pathSnap, "得到 " + Esc0(pathRead));

        // ---- 5. 版本比较 ----
        chk("版本 1.6.1 > 1.6.0", CompareVersion("1.6.1", "1.6.0") > 0, "");
        chk("版本 1.6.10 > 1.6.9", CompareVersion("1.6.10", "1.6.9") > 0, "");
        chk("版本 1.6.0 == 1.6.0", CompareVersion("1.6.0", "1.6.0") == 0, "");
        chk("版本 1.5.9 < 1.6.0", CompareVersion("1.5.9", "1.6.0") < 0, "");

    }
}
