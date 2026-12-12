using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Exercise services without a window, game, clipboard or network.
internal static class ServiceTests
{
    internal static void Run(Action<string, bool, string> check, string tmpDir)
    {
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
        bool rotation = session.NextTarget() == "first" && session.NextTarget() == "second";
        session.SetTargets(new List<string> { "other" });
        check("轮询与替换目标", rotation && session.NextTarget() == "other", "");
        session.Stop();
        session.StartWatch();
        session.BeginCooldown();
        int generation = session.Generation;
        session.OcrHoldSend = true;
        session.Stop();
        session.StartTap();
        check("重启进服后旧 OCR 结果失效，冷却及暂停状态清零", generation != session.Generation
            && session.Active && !session.Typing && !session.Watching && !session.OcrHoldSend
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
        // A directory at the staging path makes the write fail deterministically, even as administrator.
        Directory.CreateDirectory(paths.Custom + ".tmp");
        try
        {
            check("保存失败保留原图及卡片", !cards.Update(2, "changed", "text") && !cards.RemoveAt(2)
                && cards[2].Body == imageBody && File.Exists(path), "");
        }
        finally { Directory.Delete(paths.Custom + ".tmp"); }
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
    }
}
