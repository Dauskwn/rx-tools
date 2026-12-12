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
    static void TestCustomImages(Action<string, bool, string> chk, string tmpDir)
    {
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
            "{\"ok\":true,\"url\":\"https:\\/\\/rx-tools.pages.dev\\/img\\/a1.gif\",\"dedup\":true,\"ipUsedBytes\":5242880,\"ipQuotaBytes\":104857600}",
            out cfUsed2, out cfQuota2, out cfDedup2, out cfErr2);
        string cfUrl3 = ImageHostingService.ParseCfImageUploadResult(
            "{\"ok\":false,\"error\":\"当前 IP 存储配额已满（上限 100 MB）\"}",
            out cfUsed3, out cfQuota3, out cfDedup3, out cfErr3);
        string cfUrl4 = ImageHostingService.ParseCfImageUploadResult("bad json", out cfUsed4, out cfQuota4, out cfDedup4, out cfErr4);

        chk("CF R2 图床响应解析与 2MB/10MB 分流阈值常量检查",
            ImageHostingService.PICUI_GUEST_MAX_BYTES == 2 * 1024 * 1024
            && ImageHostingService.CF_IMG_MAX_BYTES == 10 * 1024 * 1024
            && cfUrl1 == "https://rx-tools.pages.dev/img/c0a3361240cd8b4baa163ae6.gif" && !cfDedup1 && cfUsed1 == 20949 && cfQuota1 == 104857600 && cfErr1 == ""
            && cfUrl2 == "https://rx-tools.pages.dev/img/a1.gif" && cfDedup2 && cfUsed2 == 5242880 && cfErr2 == ""
            && cfUrl3 == "" && cfErr3.IndexOf("上限 100 MB") >= 0
            && cfUrl4 == "" && cfErr4.Length > 0,
            string.Format("u1={0} u2={1} e3={2}", cfUrl1, cfUrl2, cfErr3));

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
        string tokUrl = CustomBody.BuildUrlImageBody("https://rx-tools.pages.dev/img/abc123.gif", "ee0c626b21d9633e9816228eaabb877e");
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
            "{\"ok\":true,\"url\":\"https://rx-tools.pages.dev/img/abc123.gif\",\"dedup\":false,\"delToken\":\"ee0c626b21d9633e9816228eaabb877e\",\"ipUsedBytes\":5000,\"ipQuotaBytes\":104857600}",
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
            tkIsImg && tkKind == 2 && tkUrlParsed == "https://rx-tools.pages.dev/img/abc123.gif"
            && tkVal == "ee0c626b21d9633e9816228eaabb877e"
            && tkEmptyVal == "" && tkPlainVal == ""
            && upParsedUrl == "https://rx-tools.pages.dev/img/abc123.gif" && upTok == "ee0c626b21d9633e9816228eaabb877e"
            && delOk1 && !delAlr1 && delRef1 == 20972 && delUsed1 == 20949 && delQuota1 == 104857600 && delErr1 == ""
            && delOk2 && delAlr2 && delRef2 == 0 && delErr2 == ""
            && !delOk3 && delErr3.IndexOf("凭证无效") >= 0,
            string.Format("tk={0} upTok={1} del1={2} del3={3}", tkVal, upTok, delOk1, delErr3));

        chk("删图不接受仅有 ok 的响应", !ImageHostingService.ParseCfImageDeleteResult("{\"ok\":true}",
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
