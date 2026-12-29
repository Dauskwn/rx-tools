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
    static void TestCardRecovery(Action<string, bool, string> chk, string tmpDir)
    {
        var paths = new AppPaths(Path.Combine(tmpDir, "card-recovery"));
        Directory.CreateDirectory(paths.Root);
        var cards = new CustomStore(paths);
        cards.Load();
        int key = 112 * 16;
        bool ready = cards.Append("甲", "正文") && cards.Append("乙", "内容")
            && cards.Organize(0, "常用", true, false) && cards.SetShortcut(cards[0], key);
        chk("卡片恢复准备", ready, "");
        if (!ready) return;
        string id = cards[0].Id;
        string meta = Path.Combine(paths.Root, CustomStore.MetaName);
        string valid = File.ReadAllText(meta);
        File.Copy(meta, meta + ".previous", true);
        File.WriteAllText(meta, "错配");
        cards.Load();
        bool failed = !CustomStore.SavePair(paths.Root, "未提交", delegate { return false; });
        chk("正文保存失败时回滚到匹配的副本", failed && File.ReadAllText(meta) == valid
            && File.ReadAllText(meta + ".previous") == valid, "");
        File.WriteAllText(meta, "错配");
        bool saved = cards.Update(0, "甲", "修改");
        cards.Load();
        chk("从副本恢复后保存仍保留原副本和卡片属性", saved && cards.Count == 2
            && File.ReadAllText(meta + ".previous") == valid && cards[0].Id == id
            && cards[0].Starred && cards[0].Group == "常用" && cards[0].Shortcut == key, "");
        if (cards.Count != 2) return;
        bool conflict = cards.RemoveAt(0, true) && cards.SetShortcut(cards[0], key);
        bool blocked;
        using (File.Open(meta, FileMode.Open, FileAccess.Read, FileShare.None)) blocked = !cards.UndoRemoval();
        chk("撤销写入失败后解除冲突重试保留原快捷键", conflict && blocked && cards.Count == 1
            && cards.SetShortcut(cards[0], 0) && cards.UndoRemoval() && cards[0].Id == id && cards[0].Shortcut == key, "");
        File.WriteAllText(paths.Custom, "外部\u0001编辑\u0002");
        cards.Load();
        chk("外部编辑不套用错配属性且仍能保存", !cards.ReadFailed && cards.Count == 1
            && cards[0].Body == "编辑" && cards.Shortcuts.Count == 0 && cards.Append("新增", "正文"), "");
    }

    static void TestCardBatchAndPack(Action<string, bool, string> chk, string tmpDir)
    {
        TestOfflineCopy(chk, tmpDir);
        TestCardRecovery(chk, tmpDir);
        var source = new AppPaths(Path.Combine(tmpDir, "m1-source"));
        var target = new AppPaths(Path.Combine(tmpDir, "m1-target"));
        Directory.CreateDirectory(source.Images);
        Directory.CreateDirectory(target.Root);
        string png = Path.Combine(source.Images, "sample.png");
        using (var bitmap = new Bitmap(4, 3))
        {
            bitmap.SetPixel(1, 2, Color.Blue);
            bitmap.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        }
        var store = new CustomStore(source);
        store.Load();
        var text = new CustomEntry("文字", "离线测试", null, "原组", true);
        var image = new CustomEntry("图片", CustomBody.BuildLocalImageBody(@"custom-images\sample.png"));
        bool added = store.AppendBatch(new List<CustomEntry> { text, image });
        chk("M1 批量追加文字和本地 PNG", added && store.Count == 2, "");
        if (!added || store.Count != 2) return;
        var ids = new List<string> { store[0].Id, store[1].Id };
        int shortcut = 0x31 * 16 + 1;
        chk("Alt+1 和字母键使用前台专用热键，不占用侧键或粘贴组合", ReserveCardKey(shortcut) && ReserveCardKey(0x41 * 16)
            && !ReserveCardKey(5 * 16) && !ReserveCardKey(0x56 * 16 + 2), "");
        chk("卡片单键和组合键可用，拒绝重复绑定", store.Organize(0,"原组",true,false) && store.SetShortcut(store[0],shortcut)
            && !store.SetShortcut(store[1],shortcut) && store.SetShortcut(store[1],0x41 * 16), "");
        bool savedButtons = true;
        foreach (int binding in new[] { 4 * 16, 5 * 16 + 2, 6 * 16, 0x2D * 16, 0xBA * 16, 0x6B * 16, 0x87 * 16 })
        {
            savedButtons &= store.SetShortcut(store[1], binding, true);
            store.Load();
            savedButtons &= store[1].Shortcut == binding && store[1].Paste && store[1].Id == ids[1];
        }
        chk("中键、侧键、Insert、标点、小键盘与 F24 绑定重载并可解绑", savedButtons && store.SetShortcut(store[1], 0)
            && !store[1].Paste && !store.SetShortcut(store[1], 0x11 * 16) && !store.SetShortcut(store[1], 0x1B * 16), "");
        store.Load();
        chk("原卡片快捷键只复制，直接粘贴按卡片启用", !store[0].Paste && store.SetShortcut(store[0], shortcut, true), "");
        bool moved = store.AssignGroup(ids, "新组");
        store.Load();
        chk("M1 批量移组重载后保留 ID 和星标", moved && store.Count == 2
            && store[0].Id == ids[0] && store[1].Id == ids[1] && ids[0] != ids[1]
            && store[0].Starred && store[0].Shortcut == shortcut && store[0].Paste && !store[1].Starred && store[0].Group == "新组" && store[1].Group == "新组", "");
        var window = new IntPtr(123);
        chk("直接粘贴松键前切窗、超时或剪贴板改变均取消", CanPasteCard(window,window,10,20,7,7)
            && !CanPasteCard(window,IntPtr.Zero,10,20,7,7) && !CanPasteCard(window,window,21,20,7,7)
            && !CanPasteCard(window,window,10,20,7,8), "");
        bool rejected = !store.AssignGroup(new List<string> { ids[0], Guid.NewGuid().ToString("N") }, "错误组");
        bool unchanged = store.Count == 2 && store[0].Group == "新组" && store[1].Group == "新组";
        store.Load();
        chk("M1 无效 ID 不部分移动内存或磁盘记录", rejected && unchanged && store.Count == 2
            && store[0].Group == "新组" && store[1].Group == "新组", "");
        if (store.Count != 2) return;

        string file = Path.Combine(tmpDir, "m1.rxpack");
        CardPack.Export(file, source, new List<CustomEntry> { store[0], store[1] });
        File.Delete(png);
        var dest = new CustomStore(target);
        dest.Load();
        var pack = CardPack.Read(file, target, dest);
        var subsetPaths = new AppPaths(Path.Combine(tmpDir, "pack-subset"));
        Directory.CreateDirectory(subsetPaths.Root);
        var subset = new CustomStore(subsetPaths);
        subset.Load();
        var selectable = CardPack.Read(file, subsetPaths, subset);
        using (var picture = CardPack.Preview(subsetPaths, selectable, selectable.Entries[1]))
            chk("素材包图片预览不写盘", picture != null && picture.Width == 4 && !Directory.Exists(subsetPaths.Images), "");
        chk("空选和外部卡片无法写入素材包目标目录", !selectable.Import(subset, new CustomEntry[0])
            && !selectable.Import(subset, new[] { store[0] }) && !File.Exists(subsetPaths.Custom), "");
        chk("只选文本时不释放包内图片", selectable.Import(subset, new[] { selectable.Entries[0] }) && subset.Count == 1
            && subset[0].Body == text.Body && !Directory.Exists(subsetPaths.Images), "");
        var remainder = CardPack.Read(file, subsetPaths, subset);
        chk("再次导入只列出此前未勾选的图片", remainder.Count == 1 && remainder.Duplicates == 1
            && remainder.Import(subset, remainder.Entries) && subset.Count == 2 && Directory.GetFiles(subsetPaths.Images).Length == 1, "");
        chk("M1 离线素材包预览", pack.Count == 2 && pack.Duplicates == 0 && pack.Links == 0 && dest.Count == 0, "");
        bool imported = pack.Import(dest);
        dest.Load();
        chk("M1 跨目录导入两条素材", imported && dest.Count == 2, "");
        if (dest.Count != 2) return;
        int t = dest[0].Title == text.Title ? 0 : 1;
        chk("M1 离线文字内容一致且不携带星标与热键", dest[t].Title == text.Title && dest[t].Body == text.Body && !dest[t].Starred && dest[t].Shortcut == 0, "");
        int kind;
        string path;
        bool valid = CustomBody.ParseCustomBody(dest[1 - t].Body, out kind, out path) && kind == 1;
        string local = valid ? target.ResolveLocalImagePath(path) : null;
        bool matches = false;
        if (File.Exists(local))
            using (var copy = new Bitmap(local))
                matches = copy.Width == 4 && copy.Height == 3 && copy.GetPixel(1, 2).ToArgb() == Color.Blue.ToArgb();
        chk("M1 删除源图后仍可从目标目录读取 PNG", matches, path);

        string id = dest[t].Id;
        bool edited = dest.Organize(t, "本地组", false, false);
        var repeat = CardPack.Read(file, target, dest);
        chk("M1 重复素材全部跳过", repeat.Duplicates == 2 && repeat.Count == 0, "");
        repeat.Import(dest);
        dest.Load();
        chk("M1 重复导入不覆盖本地分组", edited && dest.Count == 2 && dest[t].Id == id
            && dest[t].Group == "本地组" && dest[t].Body == text.Body, "");
        byte[] original = File.ReadAllBytes(file);
        bool blocked = false;
        try { CardPack.Export(file, source, new List<CustomEntry> { new CustomEntry("直链", CustomBody.BuildUrlImageBody("https://example.invalid/i.png","private-token")) }); }
        catch (InvalidDataException) { blocked = true; }
        chk("M1 拒绝携带图床凭证，保留已有包", blocked && Sha256File(file) == Sha256Bytes(original), "");
        original[12] ^= 1; File.WriteAllBytes(file, original); blocked = false;
        try { CardPack.Read(file, target, dest); } catch (InvalidDataException) { blocked = true; }
        chk("M1 拒绝被篡改的包，未改现有卡片", blocked && dest.Count == 2, "");
    }

    static void TestOfflineCopy(Action<string, bool, string> chk, string tmpDir)
    {
        var paths = new AppPaths(Path.Combine(tmpDir, "offline-copy"));
        Directory.CreateDirectory(paths.ImageCache);
        var images = new ImageStore(paths);
        var cards = new CustomStore(paths);
        cards.Load();
        const string url = "https://example.invalid/sample.gif";
        string body = CustomBody.BuildUrlImageBody(url, "test-private-token");
        byte[] gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");
        string cache = paths.GetRemoteCachePath(url);
        File.WriteAllText(cache, "broken");
        chk("损坏缓存不当作原图，可用完整图片重建", images.ReadCached(url) == null && images.CacheImage(url, gif)
            && Convert.ToBase64String(images.ReadCached(url)) == Convert.ToBase64String(gif), "");
        if (!cards.Append("动图", body, "示例组")) { chk("离线副本准备", false, ""); return; }
        var original = cards[0];
        chk("保留直链删除凭证，不允许直接替换或保存损坏副本", !cards.SaveOfflineCopy(original, gif, true)
            && !cards.SaveOfflineCopy(original, new byte[4], false) && cards.Count == 1 && cards[0] == original, "");
        using (File.Open(paths.Custom, FileMode.Open, FileAccess.Read, FileShare.None))
            chk("离线卡片保存失败回收新文件", !cards.SaveOfflineCopy(original, gif, false) && Directory.GetFiles(paths.Images).Length == 0, "");
        bool saved = cards.SaveOfflineCopy(original, gif, false);
        File.Delete(cache);
        cards.Load();
        int kind; string src;
        chk("删除缓存后离线 GIF 仍完整，原直链和凭证保留", saved && cards.Count == 2 && cards[0].Body == body && cards[1].Group == "示例组"
            && cards[1].Id != cards[0].Id && CustomBody.ParseCustomBody(cards[1].Body, out kind, out src) && kind == 1
            && src.EndsWith(".gif") && Convert.ToBase64String(File.ReadAllBytes(paths.ResolveLocalImagePath(src))) == Convert.ToBase64String(gif), "");
    }

    static void TestCustomImages(Action<string, bool, string> chk, string tmpDir)
    {
        TestCardBatchAndPack(chk, tmpDir);
        var tiffPaths = new AppPaths(Path.Combine(tmpDir,"card-tiff"));
        using (var tiff = new Bitmap(4,4))
        using (var encoded = new MemoryStream())
        {
            tiff.Save(encoded, System.Drawing.Imaging.ImageFormat.Tiff);
            string converted = new ImageStore(tiffPaths).SaveImageBytesToStore(encoded.ToArray(),"test.tiff");
            byte[] pngBytes = File.ReadAllBytes(tiffPaths.ResolveLocalImagePath(converted));
            chk("本地 TIFF 图片转成真实 PNG", converted.EndsWith(".png") && pngBytes[0]==137 && pngBytes[1]==80,"");
        }
        var viewportPaths = new AppPaths(Path.Combine(tmpDir, "card-viewport"));
        Directory.CreateDirectory(viewportPaths.Root);
        var records = new StringBuilder();
        for (int i = 0; i < 150; i++) records.Append("示例" + i + "\u0001文本\u0002");
        File.WriteAllText(viewportPaths.Custom, records.ToString());
        var viewportStore = new CustomStore(viewportPaths);
        viewportStore.Load();
        using (var view = new CardViewport(viewportStore))
        {
            view.Size = new Size(790, 500);
            int created = 0;
            view.CreateCard = delegate(int index) { created++; return new CustomPhraseCard { TitleText = viewportStore[index].Title }; };
            view.Filter("", 0, true);
            int initial = created;
            view.Filter("示例", 1, true);
            chk("150 张卡片只构建可见区域与缓冲行，等价筛选复用控件", initial > 0 && initial < 30 && initial == created, "");
            view.Filter("示例149", 1, true);
            viewportStore.Update(149, "修改后的标题", "示例149");
            view.Filter("示例149", 1, false);
            bool edited = false;
            foreach (Control child in view.Controls)
                if (child is CustomPhraseCard) edited = ((CustomPhraseCard)child).TitleText == "修改后的标题";
            chk("筛选结果中的同位置条目修改后刷新卡片", edited && view.Controls.Count == 3, "");
            viewportStore.Append("示例链接", CustomBody.BuildUrlImageBody("https://example.invalid/sample.png", "hidden-delete-key"), "演示分组");
            view.Filter("hidden-delete-key", 0, true);
            bool hiddenToken = view.Controls.Count == 2;
            view.Filter("演示分组", 2, true);
            chk("卡片筛选支持图片分组，排除删除凭证", hiddenToken && view.Controls.Count == 3, "");
            view.Filter("示例149", 1, true);
            var exportRows = view.MatchingCards();
            view.Filter("", 0, true);
            chk("导出快照仅含筛选命中项且不受后续筛选影响", exportRows.Count == 1 && exportRows[0] == viewportStore[149], "");
        }
        // ---- 12. 自定义文案图片 / GIF 协议与兼容截断解析 ----
        int pk0, pk1, pk2, pk3;
        string ps0, ps1, ps2, ps3;
        bool is0 = CustomBody.ParseCustomBody("普通广播内容", out pk0, out ps0);
        string locGif = CustomBody.BuildLocalImageBody("custom-images\\demo.gif");
        bool is1 = CustomBody.ParseCustomBody(locGif, out pk1, out ps1);
        string urlClean = CustomBody.BuildUrlImageBody("https://example.com/a.gif?v=1");
        bool is2 = CustomBody.ParseCustomBody(urlClean, out pk2, out ps2);
        bool is3 = CustomBody.ParseCustomBody(CustomBody.CUSTOM_IMG_URL_PREFIX + "https://example.com/b.png\n旧配文", out pk3, out ps3);
        chk("自定义图片/GIF编码解析、GIF后缀识别与旧行兼容截断",
            !is0 && pk0 == 0 && ps0 == ""
            && is1 && pk1 == 1 && ps1 == "custom-images\\demo.gif" && ImageService.IsGifSource(ps1)
            && is2 && pk2 == 2 && ps2 == "https://example.com/a.gif?v=1" && ImageService.IsGifSource(ps2)
            && is3 && pk3 == 2 && ps3 == "https://example.com/b.png" && !ImageService.IsGifSource(ps3), "");

        // ---- 13. PICUI 图床响应解析与图片格式识别 ----
        string picErrOk;
        string picOkJson = "{\"status\":true,\"message\":\"\\u4e0a\\u4f20\\u6210\\u529f\",\"data\":{\"links\":{\"url\":\"https:\\/\\/picui.ogmua.cn\\/s1\\/demo.gif\"}}}";
        string picOkUrl = ImageHostingService.ParsePicuiUploadUrl(picOkJson, out picErrOk);

        string picErrFail;
        string picFailJson = "{\"status\":false,\"message\":\"上传频率过快\"}";
        string picFailUrl = ImageHostingService.ParsePicuiUploadUrl(picFailJson, out picErrFail);

        string picErrBad;
        string picBadUrl = ImageHostingService.ParsePicuiUploadUrl("not json", out picErrBad);

        string safeGif, safePng, safeJpg, safeWebp;
        string mimeGif = ImageService.GuessImageMimeAndExt("a.dat", new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, out safeGif);
        string mimePng = ImageService.GuessImageMimeAndExt("b.dat", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A }, out safePng);
        string mimeJpg = ImageService.GuessImageMimeAndExt("c.dat", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, out safeJpg);
        string mimeWebp = ImageService.GuessImageMimeAndExt("test.webp", new byte[0], out safeWebp);

        chk("PICUI 图床响应解析与图片字节头 MIME 识别",
            picOkUrl == "https://picui.ogmua.cn/s1/demo.gif" && picErrOk == ""
            && picFailUrl == "" && picErrFail.IndexOf("上传频率过快") >= 0
            && picBadUrl == "" && picErrBad.Length > 0
            && mimeGif == "image/gif" && safeGif == "upload.gif"
            && mimePng == "image/png" && safePng == "upload.png"
            && mimeJpg == "image/jpeg" && safeJpg == "upload.jpg"
            && mimeWebp == "image/webp" && safeWebp == "upload.webp",
            string.Format("ok={0} errFail={1} mime={2},{3},{4},{5}", picOkUrl, picErrFail, mimeGif, mimePng, mimeJpg, mimeWebp));

        // ---- 14. CF R2 图床响应解析与 2MB/10MB 分流阈值常量 ----
        long cfUsed1, cfQuota1, cfUsed2, cfQuota2, cfUsed3, cfQuota3, cfUsed4, cfQuota4;
        bool cfDedup1, cfDedup2, cfDedup3, cfDedup4;
        string cfErr1, cfErr2, cfErr3, cfErr4;

        string cfUrl1 = ImageHostingService.ParseCfImageUploadResult(
            "{\"ok\":true,\"url\":\"https://rx-tools.pages.dev/img/c0a3361240cd8b4baa163ae6.gif\",\"dedup\":false,\"size\":20949,\"ipUsedBytes\":20949,\"ipQuotaBytes\":104857600}",
            out cfUsed1, out cfQuota1, out cfDedup1, out cfErr1);
        string cfUrl2 = ImageHostingService.ParseCfImageUploadResult(
            "{\"ok\":true,\"url\":\"https:\\/\\/rx-tools.pages.dev\\/img\\/a10000000000000000000000.gif\",\"dedup\":true,\"ipUsedBytes\":5242880,\"ipQuotaBytes\":104857600}",
            out cfUsed2, out cfQuota2, out cfDedup2, out cfErr2);
        string cfUrl3 = ImageHostingService.ParseCfImageUploadResult(
            "{\"ok\":false,\"error\":\"当前 IP 存储配额已满（上限 100 MB）\"}",
            out cfUsed3, out cfQuota3, out cfDedup3, out cfErr3);
        string cfUrl4 = ImageHostingService.ParseCfImageUploadResult("bad json", out cfUsed4, out cfQuota4, out cfDedup4, out cfErr4);

        chk("CF R2 图床响应解析与 2MB/10MB 分流阈值常量检查",
            ImageHostingService.PICUI_GUEST_MAX_BYTES == 2 * 1024 * 1024
            && ImageHostingService.CF_IMG_MAX_BYTES == 10 * 1024 * 1024
            && cfUrl1 == "https://rx-tools.pages.dev/img/c0a3361240cd8b4baa163ae6.gif" && !cfDedup1 && cfUsed1 == 20949 && cfQuota1 == 104857600 && cfErr1 == ""
            && cfUrl2 == "https://rx-tools.pages.dev/img/a10000000000000000000000.gif" && cfDedup2 && cfUsed2 == 5242880 && cfErr2 == ""
            && cfUrl3 == "" && cfErr3.IndexOf("上限 100 MB") >= 0
            && cfUrl4 == "" && cfErr4.Length > 0,
            string.Format("u1={0} u2={1} e3={2}", cfUrl1, cfUrl2, cfErr3));

        chk("RX 上传拒绝非本站直链及明文协议",
            ImageHostingService.ParseCfImageUploadResult(
                "{\"ok\":true,\"url\":\"https://example.invalid/img/aa0000000000000000000000.gif\"}",
                out cfUsed4,out cfQuota4,out cfDedup4,out cfErr4)=="" &&
            !ImageService.IsSafeRemoteImageUrl("http://rx-tools.pages.dev/img/aa0000000000000000000000.gif"),"");
        // ---- 15. 图片字节头 GIF 判定、智能存储推荐与短域名提取 ----
        bool gif89 = ImageService.IsGifBytes(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 });
        bool gif87 = ImageService.IsGifBytes(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x37, 0x61 });
        bool gifPng = ImageService.IsGifBytes(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A });
        bool gifEmpty = ImageService.IsGifBytes(new byte[0]);
        int recStatic = ImageService.RecommendImageStorageKind(false);
        int recGif = ImageService.RecommendImageStorageKind(true);
        string hostShort = CustomPage.ExtractUrlHostShort("https://rx-tools.pages.dev/img/a.gif");

        chk("图片 GIF 字节头判定、智能存储推荐与短域名提取",
            gif89 && gif87 && !gifPng && !gifEmpty
            && recStatic == 1 && recGif == 2
            && hostShort == "rx-tools.pages.dev",
            string.Format("rec={0},{1} host={2}", recStatic, recGif, hostShort));

        // ---- 16. CF R2 删除凭证编码提取与删除接口响应解析 ----
        string tokUrl = CustomBody.BuildUrlImageBody("https://rx-tools.pages.dev/img/abc123000000000000000000.gif", "ee0c626b21d9633e9816228eaabb877e");
        int tkKind;
        string tkUrlParsed;
        bool tkIsImg = CustomBody.ParseCustomBody(tokUrl, out tkKind, out tkUrlParsed);
        string tkVal = CustomBody.ExtractCustomDeleteToken(tokUrl);
        string tkEmptyVal = CustomBody.ExtractCustomDeleteToken(CustomBody.BuildUrlImageBody("https://picui.ogmua.cn/s1/a.gif"));
        string tkPlainVal = CustomBody.ExtractCustomDeleteToken("普通文本");

        string upTok;
        long upUsed, upQuota;
        bool upDedup;
        string upErr;
        string upParsedUrl = ImageHostingService.ParseCfImageUploadResult(
            "{\"ok\":true,\"url\":\"https://rx-tools.pages.dev/img/abc123000000000000000000.gif\",\"dedup\":false,\"delToken\":\"ee0c626b21d9633e9816228eaabb877e\",\"ipUsedBytes\":5000,\"ipQuotaBytes\":104857600}",
            out upTok, out upUsed, out upQuota, out upDedup, out upErr);

        long delRef1, delUsed1, delQuota1, delRef2, delUsed2, delQuota2, delRef3, delUsed3, delQuota3;
        bool delAlr1, delAlr2, delAlr3;
        string delErr1, delErr2, delErr3;
        bool delOk1 = ImageHostingService.ParseCfImageDeleteResult(
            "{\"ok\":true,\"deleted\":true,\"refundedBytes\":20972,\"ipUsedBytes\":20949,\"ipQuotaBytes\":104857600}",
            out delRef1, out delUsed1, out delQuota1, out delAlr1, out delErr1);
        bool delOk2 = ImageHostingService.ParseCfImageDeleteResult(
            "{\"ok\":true,\"alreadyDeleted\":true,\"refundedBytes\":0}",
            out delRef2, out delUsed2, out delQuota2, out delAlr2, out delErr2);
        bool delOk3 = ImageHostingService.ParseCfImageDeleteResult(
            "{\"ok\":false,\"error\":\"删除凭证无效，无权销毁该云端图片\"}",
            out delRef3, out delUsed3, out delQuota3, out delAlr3, out delErr3);

        chk("CF R2 删除凭证编码提取与删除接口响应解析",
            tkIsImg && tkKind == 2 && tkUrlParsed == "https://rx-tools.pages.dev/img/abc123000000000000000000.gif"
            && tkVal == "ee0c626b21d9633e9816228eaabb877e"
            && tkEmptyVal == "" && tkPlainVal == ""
            && upParsedUrl == "https://rx-tools.pages.dev/img/abc123000000000000000000.gif" && upTok == "ee0c626b21d9633e9816228eaabb877e"
            && delOk1 && !delAlr1 && delRef1 == 20972 && delUsed1 == 20949 && delQuota1 == 104857600 && delErr1 == ""
            && delOk2 && delAlr2 && delRef2 == 0 && delErr2 == ""
            && !delOk3 && delErr3.IndexOf("凭证无效") >= 0,
            string.Format("tk={0} upTok={1} del1={2} del3={3}", tkVal, upTok, delOk1, delErr3));

        chk("删图不接受仅有 ok 的响应", !ImageHostingService.ParseCfImageDeleteResult("{\"ok\":true}",
            out delRef3, out delUsed3, out delQuota3, out delAlr3, out delErr3), "");
        bool quotaPending;
        chk("额度待核对仍保留上传凭证", ImageHostingService.ParseCfImageUploadResult(
            "{\"ok\":true,\"url\":\"https://rx-tools.pages.dev/img/aa0000000000000000000000.gif\",\"delToken\":\"abc\",\"quotaPending\":true}",
            out upTok, out upUsed, out upQuota, out upDedup, out quotaPending, out upErr) != ""
            && quotaPending && upTok == "abc", upErr);
        chk("已删但额度待核对不是原图不存在", ImageHostingService.ParseCfImageDeleteResult(
            "{\"ok\":true,\"deleted\":true,\"quotaPending\":true,\"refundedBytes\":0}",
            out delRef3, out delUsed3, out delQuota3, out delAlr3, out quotaPending, out delErr3)
            && !delAlr3 && quotaPending, delErr3);
        chk("拒绝矛盾的删图状态", !ImageHostingService.ParseCfImageDeleteResult(
            "{\"ok\":true,\"deleted\":true,\"alreadyDeleted\":true}",
            out delRef3, out delUsed3, out delQuota3, out delAlr3, out delErr3), "");
        bool rejectedSize = false;
        try { ImageService.CheckImageDimensions(9000, 9000); } catch (InvalidDataException) { rejectedSize = true; }
        chk("过大图片拒绝创建位图", rejectedSize, "");
        // ---- 17. 内置样例图片资源解包与一次性注入（防重复、保留已有项、无 delToken） ----
        byte[] resBytes = null;
        using (var rs = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(CustomSamples.BUILTIN_SAMPLE_STATIC_RES))
        {
            if (rs != null)
            {
                using (var rms = new MemoryStream())
                {
                    rs.CopyTo(rms);
                    resBytes = rms.ToArray();
                }
            }
        }
        bool resJpegOk = resBytes != null && resBytes.Length > 10000
            && resBytes[0] == 0xFF && resBytes[1] == 0xD8 && resBytes[2] == 0xFF;

        string sampleDir = Path.Combine(tmpDir, "builtin_samples");
        Directory.CreateDirectory(sampleDir);
        string[] sampleTitles = new string[] { "已有文本" };
        string[] sampleTexts = new string[] { "hello" };
        bool ready1, ready2;
        bool added1 = CustomSamples.MergeBuiltinImageSamples(ref sampleTitles, ref sampleTexts, sampleDir, out ready1);

        int gKind = 0, sKind = 0;
        string gSrc = "", sSrc = "";
        bool gIsImg = sampleTexts.Length >= 2 && CustomBody.ParseCustomBody(sampleTexts[1], out gKind, out gSrc);
        bool sIsImg = sampleTexts.Length >= 3 && CustomBody.ParseCustomBody(sampleTexts[2], out sKind, out sSrc);
        string extractedPath = Path.Combine(sampleDir, CustomSamples.BUILTIN_SAMPLE_STATIC_REL);
        byte[] extractedBytes = File.Exists(extractedPath) ? File.ReadAllBytes(extractedPath) : null;
        bool extractedOk = extractedBytes != null && resBytes != null && extractedBytes.Length == resBytes.Length
            && extractedBytes[0] == 0xFF && extractedBytes[1] == 0xD8 && extractedBytes[2] == 0xFF;

        bool added2 = CustomSamples.MergeBuiltinImageSamples(ref sampleTitles, ref sampleTexts, sampleDir, out ready2);

        string sampleDirDev = Path.Combine(tmpDir, "builtin_samples_dev");
        Directory.CreateDirectory(sampleDirDev);
        string[] devTitles = new string[] { CustomSamples.BUILTIN_SAMPLE_GIF_TITLE, CustomSamples.BUILTIN_SAMPLE_STATIC_TITLE };
        string[] devTexts = new string[] { CustomBody.BuildUrlImageBody(CustomSamples.BUILTIN_SAMPLE_GIF_URL), CustomBody.BuildLocalImageBody(@"custom-images\img_20261208121805_f91c86.jpg") };
        bool readyDev;
        bool addedDev = CustomSamples.MergeBuiltinImageSamples(ref devTitles, ref devTexts, sampleDirDev, out readyDev);

        chk("内置样例图片资源解包与一次性注入去重",
            resJpegOk
            && added1 && ready1 && sampleTitles.Length == 3 && sampleTexts.Length == 3
            && sampleTitles[0] == "已有文本" && sampleTexts[0] == "hello"
            && sampleTitles[1] == CustomSamples.BUILTIN_SAMPLE_GIF_TITLE && gIsImg && gKind == 2 && gSrc == CustomSamples.BUILTIN_SAMPLE_GIF_URL
            && CustomBody.ExtractCustomDeleteToken(sampleTexts[1]) == ""
            && sampleTitles[2] == CustomSamples.BUILTIN_SAMPLE_STATIC_TITLE && sIsImg && sKind == 1 && sSrc == CustomSamples.BUILTIN_SAMPLE_STATIC_REL
            && extractedOk
            && !added2 && ready2 && sampleTitles.Length == 3
            && !addedDev && readyDev && devTitles.Length == 2,
            string.Format("res={0} len={1} added1={2} added2={3} addedDev={4}",
                resJpegOk, sampleTitles.Length, added1, added2, addedDev));

        // ---- 18. JSON 嵌套字段隔离 & 本地图片目录边界 & 远程图片 SSRF 防护 ----
        string nestedJson = "{\"nested\":{\"url\":\"https://evil.example/inner\"},\"version\":\"1.9.3\"}";
        string safeBaseDir = Path.Combine(tmpDir, "safe_img_root");
        string safeOkPath = AppPaths.ResolveLocalImagePathUnder(safeBaseDir, @"custom-images\ok.jpg");
        string safeBlockedUnc = AppPaths.ResolveLocalImagePathUnder(safeBaseDir, @"\\attacker\share\evil.png");
        string safeBlockedAbs = AppPaths.ResolveLocalImagePathUnder(safeBaseDir, @"C:\Windows\win.ini");
        string safeBlockedTrav = AppPaths.ResolveLocalImagePathUnder(safeBaseDir, @"..\outside.png");

        chk("JSON 嵌套字段不误匹配、本地路径禁止 UNC/越界及远程图 SSRF 拦截",
            MiniJson.JsonField(nestedJson, "url") == ""
            && MiniJson.JsonField(nestedJson, "version") == "1.9.3"
            && safeOkPath.StartsWith(Path.GetFullPath(Path.Combine(safeBaseDir, "custom-images")), StringComparison.OrdinalIgnoreCase)
            && safeBlockedUnc == "" && safeBlockedAbs == "" && safeBlockedTrav == ""
            && ImageService.IsSafeRemoteImageUrl("https://picui.ogmua.cn/s1/demo.gif")
            && !ImageService.IsSafeRemoteImageUrl("http://picui.ogmua.cn/s1/demo.gif")
            && !ImageService.IsSafeRemoteImageUrl("https://127.0.0.1/a.png")
            && !ImageService.IsSafeRemoteImageUrl("https://192.168.1.1/a.png")
            && !ImageService.IsSafeRemoteImageUrl("https://169.254.169.254/latest/meta-data")
            && !ImageService.IsSafeRemoteImageUrl("https://localhost/a.png")
            && !ImageService.IsSafeRemoteImageUrl("https://[::1]/a.png"),
            string.Format("ok={0} unc={1} abs={2} trav={3}", safeOkPath, safeBlockedUnc, safeBlockedAbs, safeBlockedTrav));

    }
}
