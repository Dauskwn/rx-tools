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
    static void TestUpdate(Action<string, bool, string> chk, string tmpDir)
    {
        // ---- 纯 C# 自更新（参数解析 / 同目录替换 / 回滚 / 清理 .old） ----
        chk("命令行 --after-update 解析",
            Program.ParseAfterUpdatePid(new string[] { "rx.exe", "--after-update", "4321", "--dev" }) == 4321
            && Program.ParseAfterUpdatePid(new string[] { "rx.exe", "--dev" }) == 0
            && Program.ParseAfterUpdatePid(new string[] { "rx.exe", "--after-update", "bad" }) == 0, "");

        string updDir = Path.Combine(tmpDir, "upd_case");
        Directory.CreateDirectory(updDir);
        string exeF = Path.Combine(updDir, "RXToolbox.exe");
        string updExeF = exeF + ".upd";
        File.WriteAllText(exeF, "OLD_EXE");
        File.WriteAllText(updExeF, "NEW_EXE_12345");
        string oldExeU, oldDataU, swapErr;
        bool swapOk = ApplySelfUpdateFiles(
            exeF, updExeF, new FileInfo(updExeF).Length,
            "", "", 0,
            out oldExeU, out oldDataU, out swapErr);
        chk("自更新原地替换成功",
            swapOk
            && File.ReadAllText(exeF) == "NEW_EXE_12345"
            && File.ReadAllText(oldExeU) == "OLD_EXE"
            && !File.Exists(updExeF), swapErr);

        RollbackSelfUpdateFiles(exeF, oldExeU, updExeF, "", "", "");
        chk("自更新启动失败回滚成功",
            File.ReadAllText(exeF) == "OLD_EXE"
            && File.Exists(updExeF), "");

        File.WriteAllText(exeF + ".old.999", "STALE");
        CleanupUpdateArtifacts(exeF, "", false);
        chk("自更新残留 .old/.upd 清理",
            !File.Exists(exeF + ".old")
            && !File.Exists(exeF + ".old.999")
            && !File.Exists(updExeF), "");

        File.WriteAllText(updExeF, "NEW_EXE_SIZE_TEST");
        string dummyOldE, dummyOldD, badErr;
        bool badSwap = ApplySelfUpdateFiles(exeF, updExeF, 999999L, "", "", 0, out dummyOldE, out dummyOldD, out badErr);
        chk("自更新大小校验不符自动拒绝并保留旧版",
            !badSwap && File.ReadAllText(exeF) == "OLD_EXE", badErr);

        bool sawWarnLine;
        string strippedWarn = StripWarnChangelogLine("!!【重要提醒】测试", out sawWarnLine);
        chk("公开版更新日志、无管理后缀与独立更新源配置检查",
            CHANGELOG.Length >= 7
            && CHANGELOG[0].StartsWith(AppInfo.APP_VERSION_NUM + "|", StringComparison.Ordinal)
            && AppInfo.APP_EDITION_SUFFIX == ""
            && AppInfo.UPDATE_URL_DEFAULT == "https://rx-tools.pages.dev/version.json"
            && sawWarnLine && strippedWarn.StartsWith("【重要提醒】", StringComparison.Ordinal)
            && !string.Join("\n", CHANGELOG).Contains("!!"), "");

        string selfExe = typeof(MainForm).Assembly.Location;
        string updCopy = Path.Combine(tmpDir, "self_upd_check.exe.upd");
        string fakeUpd = Path.Combine(tmpDir, "fake_upd_check.exe.upd");
        File.Copy(selfExe, updCopy, true);
        File.WriteAllText(fakeUpd, new string('X', 128));
        string valReason;
        bool valPass = ValidateUpdateExecutable(updCopy, AppInfo.APP_VERSION_NUM, out valReason);
        string verReason;
        bool verReject = !ValidateUpdateExecutable(updCopy, "9.9.9", out verReason);
        string fakeReason;
        bool fakeReject = !ValidateUpdateExecutable(fakeUpd, AppInfo.APP_VERSION_NUM, out fakeReason);
        bool unlockedDelete = false;
        try { File.Delete(updCopy); unlockedDelete = !File.Exists(updCopy); } catch { }
        chk("更新包 PE 魔数与 AssemblyName/版别校验且不锁文件句柄",
            valPass && verReject && fakeReject && unlockedDelete, valReason + " | " + verReason + " | " + fakeReason);
    }
}
