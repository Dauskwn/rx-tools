using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

internal static class ImageHostingService
{
    internal const string PICUI_UPLOAD_API = "https://picui.cn/api/v1/upload";

    internal static string ParsePicuiUploadUrl(string json, out string errorMsg)
    {
        errorMsg = "";
        if (string.IsNullOrEmpty(json))
        {
            errorMsg = "图床返回空响应";
            return "";
        }
        string trimmed = json.Trim();
        if (!trimmed.StartsWith("{") || !trimmed.EndsWith("}"))
        {
            errorMsg = "图床响应格式异常";
            return "";
        }

        string msg = MiniJson.JsonField(trimmed, "message").Replace("\\/", "/");
        Match ms = Regex.Match(trimmed, "\"status\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
        bool ok = ms.Success && string.Equals(ms.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
        if (!ok)
        {
            errorMsg = !string.IsNullOrEmpty(msg) ? msg : "图床拒绝本次上传";
            return "";
        }

        string url = "";
        Match ml = Regex.Match(trimmed, "\"links\"\\s*:\\s*\\{[\\s\\S]*?\"url\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        if (ml.Success)
            url = MiniJson.JsonUnesc(ml.Groups[1].Value);
        else
            url = MiniJson.JsonField(trimmed, "url");
        url = (url ?? "").Replace("\\/", "/").Trim();

        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            errorMsg = "未从图床响应中找到有效直链";
            return "";
        }
        return url;
    }

    internal static string UploadImageBytesToPicui(byte[] raw, string fileName, out string errorMsg)
    {
        errorMsg = "";
        if (raw == null || raw.Length == 0)
        {
            errorMsg = "图片内容为空";
            return "";
        }
        if (raw.Length > 15 * 1024 * 1024)
        {
            errorMsg = "图片超过 15 MB 上限，无法上传";
            return "";
        }

        string safeName;
        string mime = ImageService.GuessImageMimeAndExt(fileName, raw, out safeName);
        string boundary = "----RXToolboxBoundary" + Guid.NewGuid().ToString("N");

        byte[] headerBytes = Encoding.UTF8.GetBytes(
            "--" + boundary + "\r\n"
            + "Content-Disposition: form-data; name=\"file\"; filename=\"" + safeName + "\"\r\n"
            + "Content-Type: " + mime + "\r\n\r\n");
        byte[] footerBytes = Encoding.UTF8.GetBytes("\r\n--" + boundary + "--\r\n");

        byte[] bodyBytes;
        using (var bodyMs = new MemoryStream(headerBytes.Length + raw.Length + footerBytes.Length))
        {
            bodyMs.Write(headerBytes, 0, headerBytes.Length);
            bodyMs.Write(raw, 0, raw.Length);
            bodyMs.Write(footerBytes, 0, footerBytes.Length);
            bodyBytes = bodyMs.ToArray();
        }

        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

        string respText = "";
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(PICUI_UPLOAD_API);
            req.AllowAutoRedirect = false;
            req.Method = "POST";
            req.ContentType = "multipart/form-data; boundary=" + boundary;
            req.Accept = "application/json";
            req.UserAgent = "Mozilla/5.0";
            req.Timeout = 25000;
            req.ReadWriteTimeout = 25000;
            req.ContentLength = bodyBytes.Length;

            using (var reqSt = req.GetRequestStream())
            {
                reqSt.Write(bodyBytes, 0, bodyBytes.Length);
            }
            using (var resp = (HttpWebResponse)req.GetResponse())
                respText = HttpResponseReader.ReadResponseTextBounded(resp, 65536);
        }
        catch (WebException wex)
        {
            if (wex.Response != null)
            {
                try
                {
                    using (var er = wex.Response)
                        respText = HttpResponseReader.ReadResponseTextBounded(er, 65536);
                }
                catch { }
            }
            if (string.IsNullOrEmpty(respText))
            {
                errorMsg = "网络请求失败：" + wex.Message;
                return "";
            }
        }
        catch (Exception ex)
        {
            errorMsg = "上传失败：" + ex.Message;
            return "";
        }

        return ParsePicuiUploadUrl(respText, out errorMsg);
    }

    internal const string CF_IMG_UPLOAD_API = "https://rx-tools.pages.dev/api/img/upload";
    internal const string CF_IMG_DELETE_API = "https://rx-tools.pages.dev/api/img/delete";
    internal const string CF_IMG_QUOTA_API = "https://rx-tools.pages.dev/api/img/quota";
    internal const int PICUI_GUEST_MAX_BYTES = 2 * 1024 * 1024;
    internal const int CF_IMG_MAX_BYTES = 10 * 1024 * 1024;

    internal sealed class CfImageQuotaItem
    {
        internal string Fingerprint;
        internal long SizeBytes;
        internal string Timestamp;
    }

    internal sealed class CfImageQuotaInfo
    {
        internal long IpUsedBytes;
        internal long IpQuotaBytes;
        internal int Count;
        internal string LastTimestamp;
        internal readonly List<CfImageQuotaItem> Recent = new List<CfImageQuotaItem>();
    }

    internal static string ImageQuotaFingerprint(string url)
    {
        if (!ImageStore.IsValidRxImageUrl(url)) return "";
        byte[] key = Encoding.UTF8.GetBytes("img/" + Path.GetFileName(url));
        using (var hash = System.Security.Cryptography.SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(key)).Replace("-", "").ToLowerInvariant();
    }

    internal static CfImageQuotaInfo ParseCfImageQuotaResult(string json, out string errorMsg)
    {
        errorMsg = "";
        if (string.IsNullOrEmpty(json))
        {
            errorMsg = "RX 图床返回空响应";
            return null;
        }
        string trimmed = json.Trim();
        Dictionary<string, object> root = null;
        try { root = MiniJson.Parse(trimmed) as Dictionary<string, object>; }
        catch (FormatException) { root = null; }
        if (root == null)
        {
            errorMsg = "RX 图床配额响应格式异常";
            return null;
        }
        object okVal;
        if (!root.TryGetValue("ok", out okVal) || !true.Equals(okVal))
        {
            string err = MiniJson.JsonDictStr(root, "error").Trim();
            errorMsg = !string.IsNullOrEmpty(err) ? err : "查询配额失败";
            return null;
        }
        var info = new CfImageQuotaInfo();
        info.IpUsedBytes = Math.Max(0L, MiniJson.JsonDictLong(root, "ipUsedBytes", 0L));
        info.IpQuotaBytes = Math.Max(0L, MiniJson.JsonDictLong(root, "ipQuotaBytes", 100L * 1024L * 1024L));
        info.Count = Math.Max(0, MiniJson.JsonDictInt(root, "count", 0));
        info.LastTimestamp = MiniJson.JsonDictStr(root, "last").Trim();

        object recObj;
        var recList = root.TryGetValue("recent", out recObj) ? (recObj as List<object>) : null;
        if (recList != null)
        {
            for (int i = 0; i < recList.Count; i++)
            {
                var item = recList[i] as Dictionary<string, object>;
                if (item == null) continue;
                string fingerprint = MiniJson.JsonDictStr(item, "fingerprint");
                if (!Regex.IsMatch(fingerprint ?? "", @"\A[0-9a-f]{64}\z")) continue;
                var entry = new CfImageQuotaItem();
                entry.Fingerprint = fingerprint;
                entry.SizeBytes = Math.Max(0L, MiniJson.JsonDictLong(item, "size", 0L));
                entry.Timestamp = MiniJson.JsonDictStr(item, "ts").Trim();
                info.Recent.Add(entry);
            }
        }
        return info;
    }

    internal static CfImageQuotaInfo FetchCfImageQuota(out string errorMsg)
    {
        errorMsg = "";
        string respText = "";
        for (int attempt = 0; attempt < 2; attempt++)
        {
            bool useProxy = attempt == 0;
            try
            {
                var req = MainForm.CreateHttpRequest(CF_IMG_QUOTA_API, 15000, "RXToolbox/" + AppInfo.APP_VERSION_NUM, useProxy);
                req.AllowAutoRedirect = false;
                req.Method = "GET";
                req.Accept = "application/json";
                using (var resp = (HttpWebResponse)req.GetResponse())
                    respText = HttpResponseReader.ReadResponseTextBounded(resp, 262144);
                return ParseCfImageQuotaResult(respText, out errorMsg);
            }
            catch (WebException wex)
            {
                if (wex.Response != null)
                {
                    try
                    {
                        using (var er = wex.Response)
                            respText = HttpResponseReader.ReadResponseTextBounded(er, 65536);
                    }
                    catch { }
                    string srvErr = MiniJson.JsonField(respText, "error");
                    errorMsg = !string.IsNullOrEmpty(srvErr) ? srvErr : ("网络请求失败：" + wex.Message);
                    return null;
                }
                if (useProxy) continue;
                errorMsg = "网络请求失败：" + wex.Message;
                return null;
            }
            catch (Exception ex)
            {
                errorMsg = "查询失败：" + ex.Message;
                return null;
            }
        }
        return null;
    }

    internal static string ParseCfImageUploadResult(
        string json,
        out long ipUsedBytes,
        out long ipQuotaBytes,
        out bool dedup,
        out string errorMsg)
    {
        string ignoredToken;
        return ParseCfImageUploadResult(json, out ignoredToken, out ipUsedBytes, out ipQuotaBytes, out dedup, out errorMsg);
    }

    internal static string ParseCfImageUploadResult(
        string json,
        out string delToken,
        out long ipUsedBytes,
        out long ipQuotaBytes,
        out bool dedup,
        out string errorMsg)
    {
        bool pending;
        return ParseCfImageUploadResult(json, out delToken, out ipUsedBytes, out ipQuotaBytes, out dedup, out pending, out errorMsg);
    }

    internal static string ParseCfImageUploadResult(string json, out string delToken, out long ipUsedBytes,
        out long ipQuotaBytes, out bool dedup, out bool quotaPending, out string errorMsg)
    {
        quotaPending = false;
        delToken = "";
        ipUsedBytes = 0;
        ipQuotaBytes = 0;
        dedup = false;
        errorMsg = "";

        if (string.IsNullOrEmpty(json))
        {
            errorMsg = "RX 图床返回空响应";
            return "";
        }
        string trimmed = json.Trim();
        if (!trimmed.StartsWith("{") || !trimmed.EndsWith("}"))
        {
            errorMsg = "RX 图床响应格式异常";
            return "";
        }

        Match mUsed = Regex.Match(trimmed, "\"ipUsedBytes\"\\s*:\\s*(\\d+)");
        if (mUsed.Success) long.TryParse(mUsed.Groups[1].Value, out ipUsedBytes);

        Match mQuota = Regex.Match(trimmed, "\"ipQuotaBytes\"\\s*:\\s*(\\d+)");
        if (mQuota.Success) long.TryParse(mQuota.Groups[1].Value, out ipQuotaBytes);

        Match mDedup = Regex.Match(trimmed, "\"dedup\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
        dedup = mDedup.Success && string.Equals(mDedup.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);

        Match mOk = Regex.Match(trimmed, "\"ok\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
        bool ok = mOk.Success && string.Equals(mOk.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
        if (!ok)
        {
            string err = MiniJson.JsonField(trimmed, "error").Replace("\\/", "/").Trim();
            errorMsg = !string.IsNullOrEmpty(err) ? err : "RX 图床拒绝本次上传";
            return "";
        }

        string url = MiniJson.JsonField(trimmed, "url").Replace("\\/", "/").Trim();
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            errorMsg = "未从 RX 图床响应中找到有效直链";
            return "";
        }
        delToken = MiniJson.JsonField(trimmed, "delToken").Trim();
        quotaPending = Regex.IsMatch(trimmed, "\"quotaPending\"\\s*:\\s*true\\b");
        return url;
    }

    internal static bool ParseCfImageDeleteResult(string json, out long refundedBytes, out long ipUsedBytes,
        out long ipQuotaBytes, out bool alreadyDeleted, out string errorMsg)
    {
        bool pending;
        return ParseCfImageDeleteResult(json, out refundedBytes, out ipUsedBytes, out ipQuotaBytes, out alreadyDeleted, out pending, out errorMsg);
    }

    internal static bool ParseCfImageDeleteResult(
        string json,
        out long refundedBytes,
        out long ipUsedBytes,
        out long ipQuotaBytes,
        out bool alreadyDeleted,
        out bool quotaPending,
        out string errorMsg)
    {
        refundedBytes = 0;
        ipUsedBytes = 0;
        ipQuotaBytes = 0;
        alreadyDeleted = false;
        quotaPending = false;
        errorMsg = "";

        if (string.IsNullOrEmpty(json))
        {
            errorMsg = "RX 图床返回空响应";
            return false;
        }
        string trimmed = json.Trim();
        if (!trimmed.StartsWith("{") || !trimmed.EndsWith("}"))
        {
            errorMsg = "RX 图床响应格式异常";
            return false;
        }

        Match mRef = Regex.Match(trimmed, "\"refundedBytes\"\\s*:\\s*(\\d+)");
        if (mRef.Success) long.TryParse(mRef.Groups[1].Value, out refundedBytes);

        Match mUsed = Regex.Match(trimmed, "\"ipUsedBytes\"\\s*:\\s*(\\d+)");
        if (mUsed.Success) long.TryParse(mUsed.Groups[1].Value, out ipUsedBytes);

        Match mQuota = Regex.Match(trimmed, "\"ipQuotaBytes\"\\s*:\\s*(\\d+)");
        if (mQuota.Success) long.TryParse(mQuota.Groups[1].Value, out ipQuotaBytes);

        Dictionary<string, object> response = null;
        try { response = MiniJson.Parse(trimmed) as Dictionary<string, object>; } catch (FormatException) { }
        object flag;
        alreadyDeleted = response != null && response.TryGetValue("alreadyDeleted", out flag) && true.Equals(flag);
        bool deleted = response != null && response.TryGetValue("deleted", out flag) && true.Equals(flag);
        if (response == null || !response.TryGetValue("ok", out flag) || !true.Equals(flag)
            || alreadyDeleted == deleted)
        {
            string err = MiniJson.JsonField(trimmed, "error").Replace("\\/", "/").Trim();
            errorMsg = !string.IsNullOrEmpty(err) ? err : "云端删除失败";
            return false;
        }
        quotaPending = response.TryGetValue("quotaPending", out flag) && true.Equals(flag);
        return true;
    }

    internal static bool DeleteCfImageRemote(
        string url,
        string delToken,
        out long refundedBytes,
        out long ipUsedBytes,
        out long ipQuotaBytes,
        out bool alreadyDeleted,
        out bool quotaPending,
        out string errorMsg)
    {
        alreadyDeleted = quotaPending = false;
        refundedBytes = 0;
        ipUsedBytes = 0;
        ipQuotaBytes = 0;
        errorMsg = "";

        if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(delToken))
        {
            errorMsg = "缺少直链地址或删除凭证";
            return false;
        }

        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

        string bodyJson = "{\"url\":\"" + MiniJson.JsonEsc(url.Trim()) + "\",\"delToken\":\"" + MiniJson.JsonEsc(delToken.Trim()) + "\"}";
        byte[] bodyBytes = Encoding.UTF8.GetBytes(bodyJson);
        string respText = "";
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(CF_IMG_DELETE_API);
            req.AllowAutoRedirect = false;
            req.Method = "POST";
            req.ContentType = "application/json; charset=utf-8";
            req.Accept = "application/json";
            req.UserAgent = "RXToolbox/" + AppInfo.APP_VERSION_NUM;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            req.ContentLength = bodyBytes.Length;

            using (var reqSt = req.GetRequestStream())
            {
                reqSt.Write(bodyBytes, 0, bodyBytes.Length);
            }
            using (var resp = (HttpWebResponse)req.GetResponse())
                respText = HttpResponseReader.ReadResponseTextBounded(resp, 65536);
        }
        catch (WebException wex)
        {
            if (wex.Response != null)
            {
                try
                {
                    using (var er = wex.Response)
                        respText = HttpResponseReader.ReadResponseTextBounded(er, 65536);
                }
                catch { }
            }
            errorMsg = MiniJson.JsonField(respText, "error");
            if (string.IsNullOrEmpty(errorMsg)) errorMsg = "网络请求失败：" + wex.Message;
            return false;
        }
        catch (Exception ex)
        {
            errorMsg = "请求失败：" + ex.Message;
            return false;
        }

        return ParseCfImageDeleteResult(respText, out refundedBytes, out ipUsedBytes, out ipQuotaBytes, out alreadyDeleted, out quotaPending, out errorMsg);
    }

    internal static string UploadImageBytesToCf(
        byte[] raw,
        string fileName,
        out string delToken,
        out long ipUsedBytes,
        out long ipQuotaBytes,
        out bool dedup,
        out bool quotaPending,
        out string errorMsg)
    {
        quotaPending = false;
        delToken = "";
        ipUsedBytes = 0;
        ipQuotaBytes = 0;
        dedup = false;
        errorMsg = "";

        if (raw == null || raw.Length == 0)
        {
            errorMsg = "图片内容为空";
            return "";
        }
        if (raw.Length > CF_IMG_MAX_BYTES)
        {
            errorMsg = "图片超过 10 MB 单张上限，无法上传";
            return "";
        }

        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

        string respText = "";
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(CF_IMG_UPLOAD_API);
            req.AllowAutoRedirect = false;
            req.Method = "POST";
            req.ContentType = "application/octet-stream";
            req.Accept = "application/json";
            req.UserAgent = "RXToolbox/" + AppInfo.APP_VERSION_NUM;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.ContentLength = raw.Length;

            using (var reqSt = req.GetRequestStream())
            {
                reqSt.Write(raw, 0, raw.Length);
            }
            using (var resp = (HttpWebResponse)req.GetResponse())
                respText = HttpResponseReader.ReadResponseTextBounded(resp, 65536);
        }
        catch (WebException wex)
        {
            if (wex.Response != null)
            {
                try
                {
                    using (var er = wex.Response)
                        respText = HttpResponseReader.ReadResponseTextBounded(er, 65536);
                }
                catch { }
            }
            if (string.IsNullOrEmpty(respText))
            {
                errorMsg = "网络请求失败：" + wex.Message;
                return "";
            }
        }
        catch (Exception ex)
        {
            errorMsg = "上传失败：" + ex.Message;
            return "";
        }

        return ParseCfImageUploadResult(respText, out delToken, out ipUsedBytes, out ipQuotaBytes, out dedup, out quotaPending, out errorMsg);
    }

    internal static string UploadImageBytesAuto(
        byte[] raw,
        string fileName,
        out string hostLabel,
        out string quotaNote,
        out string delToken,
        out string errorMsg)
    {
        hostLabel = "";
        quotaNote = "";
        delToken = "";
        errorMsg = "";

        if (raw == null || raw.Length == 0)
        {
            errorMsg = "图片内容为空";
            return "";
        }
        if (raw.Length > CF_IMG_MAX_BYTES)
        {
            errorMsg = string.Format("图片体积 {0:0.0} MB 超过 10 MB 单张上限，请压缩后再试",
                raw.Length / (1024.0 * 1024.0));
            return "";
        }

        if (raw.Length <= PICUI_GUEST_MAX_BYTES)
        {
            hostLabel = "PICUI 免费图床";
            return UploadImageBytesToPicui(raw, fileName, out errorMsg);
        }

        hostLabel = "RX 专属图床 (CF R2)";
        long used, quota;
        bool dedup;
        bool quotaPending;
        string url = UploadImageBytesToCf(raw, fileName, out delToken, out used, out quota, out dedup, out quotaPending, out errorMsg);
        if (!string.IsNullOrEmpty(url) && quotaPending) quotaNote = "\r\n上传成功，额度待核对";
        else if (!string.IsNullOrEmpty(url) && quota > 0)
        {
            quotaNote = string.Format("\r\n当前 IP 配额：{0:0.0} / {1:0} MB{2}",
                used / (1024.0 * 1024.0),
                quota / (1024.0 * 1024.0),
                dedup ? "（秒传去重）" : "");
        }
        return url;
    }
}
