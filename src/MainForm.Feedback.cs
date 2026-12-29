using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    Button btnFeedback;

    internal static string SanitizeDiagnosticLine(string line)
    {
        if (string.IsNullOrEmpty(line)) return "";
        string s = line.Replace('\r', ' ').Replace('\n', ' ').Replace('\0', ' ').Trim();
        if (s.Length == 0) return "";
        s = Regex.Replace(s, @"(?:[A-Za-z]:)?[\\/]Users[\\/][^\\/""'<>\r\n]+(?=[\\/])", @"<USER>", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"(?:[A-Za-z]:)?[\\/]Users[\\/][^\\/\s""']+", @"<USER>", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"(?i)\b(HubKeyEnc|HubKey|delToken|token|X-Key|key|password|authorization)\b[""']?\s*[:=]\s*(?:Bearer\s+)?(?:""(?:\\.|[^""\\])*(""|$)|'[^']*('|$)|\S+)", "$1=***");
        s = Regex.Replace(s, @"\b\d{17}\b", "<ID>");
        if (s.Length > 100) s = s.Substring(0, 97) + "...";
        return s;
    }

    static bool IsDiagnosticErrorLine(string line)
    {
        if (string.IsNullOrEmpty(line)) return false;
        string low = line.ToLowerInvariant();
        return low.IndexOf("[warn]", StringComparison.Ordinal) >= 0
            || low.IndexOf("fail", StringComparison.Ordinal) >= 0
            || low.IndexOf("error", StringComparison.Ordinal) >= 0
            || low.IndexOf("hung", StringComparison.Ordinal) >= 0
            || low.IndexOf("ocr", StringComparison.Ordinal) >= 0;
    }

    internal static string FormatWindowsVersionLabel(string buildNumberRaw, bool is64Bit)
    {
        string arch = is64Bit ? "x64" : "x86";
        int build;
        if (!string.IsNullOrEmpty(buildNumberRaw) && int.TryParse(buildNumberRaw.Trim(), out build) && build > 0)
        {
            if (build >= 22000) return "Win11 (" + build + ") " + arch;
            if (build >= 10240) return "Win10 (" + build + ") " + arch;
            return "Win (" + build + ") " + arch;
        }
        return "";
    }

    static string GetWindowsVersionLabel()
    {
        try
        {
            object raw = Microsoft.Win32.Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion",
                "CurrentBuildNumber",
                null);
            string labeled = FormatWindowsVersionLabel(raw == null ? null : raw.ToString(), Environment.Is64BitOperatingSystem);
            if (!string.IsNullOrEmpty(labeled)) return labeled;
        }
        catch { }
        try
        {
            var os = Environment.OSVersion.Version;
            return os.Major + "." + os.Minor + "." + os.Build + (Environment.Is64BitOperatingSystem ? " x64" : " x86");
        }
        catch { return "unknown"; }
    }

    internal static string BuildFeedbackDiagnostics(string logPath, int dpiPct)
    {
        const string edition = "Player";
        var sb = new StringBuilder();
        sb.Append("OS=").Append(GetWindowsVersionLabel());
        sb.Append(" | DPI=").Append(dpiPct > 0 ? dpiPct : 100).Append("% | ")
          .Append(edition).Append(' ').Append(AppInfo.APP_VERSION_NUM);

        if (!string.IsNullOrEmpty(logPath) && File.Exists(logPath))
        {
            try
            {
                string tail = "";
                bool truncated = false;
                using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int take = (int)Math.Min(8192L, fs.Length);
                    truncated = fs.Length > take;
                    if (take > 0)
                    {
                        fs.Seek(-take, SeekOrigin.End);
                        byte[] buf = new byte[take];
                        int read = 0;
                        while (read < take)
                        {
                            int n = fs.Read(buf, read, take - read);
                            if (n <= 0) break;
                            read += n;
                        }
                        tail = Encoding.UTF8.GetString(buf, 0, read);
                    }
                }
                if (truncated && tail.Length > 0)
                {
                    int nl = tail.IndexOf('\n');
                    tail = (nl >= 0 && nl + 1 < tail.Length) ? tail.Substring(nl + 1) : "";
                }
                if (tail.Length > 0)
                {
                    string[] lines = tail.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    var picked = new List<string>();
                    for (int i = lines.Length - 1; i >= 0 && picked.Count < 4; i--)
                    {
                        if (!IsDiagnosticErrorLine(lines[i])) continue;
                        string clean = SanitizeDiagnosticLine(lines[i]);
                        if (clean.Length > 0) picked.Add(clean);
                    }
                    if (picked.Count > 0)
                    {
                        picked.Reverse();
                        for (int i = 0; i < picked.Count; i++)
                            sb.Append('\n').Append(picked[i]);
                    }
                }
            }
            catch { }
        }
        return sb.ToString();
    }

    internal static string AppendDiagnosticsToFeedback(string userMessage, string diagnostics, int maxTotalChars)
    {
        if (maxTotalChars <= 0) return "";
        string cleanMsg = (userMessage ?? "").Replace('\0', ' ').Trim();
        if (cleanMsg.Length > maxTotalChars) return cleanMsg.Substring(0, maxTotalChars);
        string cleanDiag = (diagnostics ?? "").Replace('\0', ' ').Trim();
        if (cleanDiag.Length == 0) return cleanMsg;

        const string header = "\n---\n[环境摘要]\n";
        int remain = maxTotalChars - cleanMsg.Length - header.Length;
        if (remain <= 0) return cleanMsg;
        if (cleanDiag.Length > remain) cleanDiag = cleanDiag.Substring(0, remain);
        return cleanMsg + header + cleanDiag;
    }

    int GetDpiScalePctSafe()
    {
        return Native.GetPrimaryDisplayScalePct();
    }

    internal sealed class FeedbackDraft
    {
        string body, receipt;
        internal string ReceiptFor(string next)
        {
            if (receipt == null || body != next)
            {
                body = next;
                receipt = Guid.NewGuid().ToString("N");
            }
            return receipt;
        }
    }

    static string FeedbackBody(string kind,string area,string message,string contact)
    {
        const string edition="玩家版";
        return "\"edition\":\""+edition+"\",\"version\":\""+AppInfo.APP_VERSION_NUM+"\",\"kind\":\""+MiniJson.JsonEsc(kind)+
            "\",\"area\":\""+MiniJson.JsonEsc(area)+"\",\"message\":\""+MiniJson.JsonEsc(message)+"\",\"contact\":\""+MiniJson.JsonEsc(contact)+"\"";
    }

    static string SendFeedback(string body,string receipt)
    {
        var data=Encoding.UTF8.GetBytes("{\"receipt\":\""+receipt+"\","+body+"}");
        for (int attempt=0;attempt<2;attempt++)
        {
            bool useProxy=attempt==0;
            var req=CreateHttpRequest("https://rx-tools.pages.dev/api/feedback",12000,"RXToolbox/"+AppInfo.APP_VERSION_NUM,useProxy);
            req.Method="POST"; req.ContentType="application/json; charset=utf-8"; req.ContentLength=data.Length;
            req.AllowAutoRedirect=false;
            try
            {
                using (var stream=req.GetRequestStream()) stream.Write(data,0,data.Length);
                using (var response=(HttpWebResponse)req.GetResponse())
                {
                    string respText=HttpResponseReader.ReadResponseTextBounded(response,65536);
                    var result=MiniJson.Parse(respText) as System.Collections.Generic.Dictionary<string,object>;
                    object ok;
                    if (response.StatusCode==HttpStatusCode.OK && result!=null && result.TryGetValue("ok",out ok) &&
                        Object.Equals(ok,true) && MiniJson.JsonDictStr(result,"receipt")==receipt) return null;
                }
                return "未收到提交确认，请稍后重试。";
            }
            catch (WebException ex)
            {
                if (ex.Response!=null)
                {
                    using (var response=ex.Response as HttpWebResponse)
                    {
                        if (response!=null && (int)response.StatusCode==429) return "提交较频繁，请稍后重试。";
                        if (response!=null && (int)response.StatusCode==400) return "请检查填写内容后重试。";
                    }
                    return "未收到提交确认，请稍后重试。";
                }
                if (useProxy) continue;
            }
        }
        return "未收到提交确认，请稍后重试。";
    }

    // RX 图床按内容摘要生成 PNG 直链。提交前可精确计算正文长度，重试复用已上传的图片。
    internal sealed class FeedbackShot
    {
        internal readonly byte[] Bytes;
        internal readonly string Url;
        internal bool Uploaded;
        internal string UnsavedToken;
        internal FeedbackShot(byte[] png)
        {
            Bytes = png;
            Url = "https://rx-tools.pages.dev/img/" + Sha256Bytes(png).Substring(0, 24).ToLowerInvariant() + ".png";
        }
    }

    internal static string FeedbackMessage(string text, List<FeedbackShot> shots, string diagnostics)
    {
        var message = new StringBuilder(text.Trim());
        foreach (var shot in shots)
        {
            if (message.Length != 0) message.Append('\n');
            message.Append("[截图] ").Append(shot.Url);
        }
        if (message.Length > 1000) return null;
        return AppendDiagnosticsToFeedback(message.ToString(), diagnostics, 1000);
    }

    internal static string UploadFeedbackShots(List<FeedbackShot> shots, Func<FeedbackShot, string> upload)
    {
        foreach (var shot in shots)
        {
            if (shot.Uploaded && string.IsNullOrEmpty(shot.UnsavedToken)) continue;
            string error = upload(shot);
            if (error != null) return error;
            shot.Uploaded = true;
        }
        return null;
    }

    string UploadFeedbackShot(FeedbackShot shot)
    {
        if (!shot.Uploaded)
        {
            long used, quota;
            bool dedup, pending;
            string token, error;
            string url = ImageHostingService.UploadImageBytesToCf(shot.Bytes, "feedback.png",
                out token, out used, out quota, out dedup, out pending, out error);
            if (string.IsNullOrEmpty(url)) return "截图上传失败：" + error;
            if (url != shot.Url) return "截图地址校验失败，反馈未提交。";
            shot.Uploaded = true;
            shot.UnsavedToken = token;
        }
        if (!string.IsNullOrEmpty(shot.UnsavedToken))
        {
            if (!imageStore.SaveDeleteToken(shot.Url, shot.UnsavedToken))
                return "截图已上传，但删除凭证保存失败。请检查本机目录后重试。";
            shot.UnsavedToken = null;
        }
        return null;
    }

    void ShowFeedback()
    {
        using (var dialog=AddonWindow("意见反馈",510,490))
        {
            var kind=new ThemedComboBox { DropDownStyle=ComboBoxStyle.DropDownList,Left=16,Top=44,Width=152,AccessibleName="反馈类型" };
            kind.Items.AddRange(new[]{"遇到故障","不好使用","功能建议","其他"}); kind.SelectedIndex=3;
            var area=new TextBox { Left=180,Top=44,Width=314,MaxLength=64,AccessibleName="相关功能",Text=lblHeaderTitle==null?"工具箱":lblHeaderTitle.Text };
            var message=new TextBox { Left=16,Top=108,Width=478,Height=145,MaxLength=1000,Multiline=true,ScrollBars=ScrollBars.Vertical,AccessibleName="反馈内容" };
            var contact=new TextBox { Left=16,Top=332,Width=478,MaxLength=100,AccessibleName="联系方式（可选）" };
            var chkDiag=new CheckBox { Left=16,Top=364,Width=386,Height=24,Text="附带脱敏环境与最近错误摘要（便于排查问题）",Checked=true };
            var lnkPreview=new LinkLabel { Left=410,Top=367,Width=84,Height=22,Text="预览摘要",TextAlign=System.Drawing.ContentAlignment.MiddleRight };
            var status=new Label { Left=16,Top=393,Width=478,Height=40,Text="截图仅在点击提交并确认后上传。" };
            var send=new Button { Text="提交反馈",Left=260,Top=442,Width=120,Height=34,Enabled=false };
            var cancel=new Button { Text="取消",Left=390,Top=442,Width=104,Height=34,DialogResult=DialogResult.Cancel };
            var shots=new List<FeedbackShot>();
            var picker=new ThemedComboBox { DropDownStyle=ComboBoxStyle.DropDownList,Left=16,Top=263,Width=292,AccessibleName="反馈截图" };
            var preview=new Button { Left=316,Top=260,Width=84,Height=32,Text="预览截图" };
            var remove=new Button { Left=410,Top=260,Width=84,Height=32,Text="移除" };
            dialog.Controls.AddRange(new Control[]{
                new Label { Text="反馈类型",Left=16,Top=14,Width=150 },new Label { Text="相关功能（可修改）",Left=180,Top=14,Width=300 },kind,area,
                new Label { Text="反馈内容（含截图链接最多 1000 字，Ctrl+V 粘贴截图）",Left=16,Top=80,Width=478 },message,
                picker,preview,remove,
                new Label { Text="联系方式（可选，仅用于跟进本次反馈）",Left=16,Top=304,Width=478 },contact,chkDiag,lnkPreview,status,send,cancel});
            // 同一反馈窗口的预览和重试使用同一份摘要，避免新日志改变提交回执。
            var diagnostics = new Lazy<string>(() => BuildFeedbackDiagnostics(Native.LogPath,GetDpiScalePctSafe()));
            lnkPreview.LinkClicked+=delegate {
                string diag=diagnostics.Value;
                using (var pv=AddonWindow("脱敏环境摘要预览",500,300))
                {
                    var box=new TextBox { Left=16,Top=16,Width=468,Height=224,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Text=diag.Replace("\n","\r\n") };
                    var copyBtn=new Button { Text="复制摘要",Left=272,Top=252,Width=100,Height=34 };
                    var closeBtn=new Button { Text="关闭",Left=384,Top=252,Width=100,Height=34,DialogResult=DialogResult.Cancel };
                    copyBtn.Click+=delegate { try { Clipboard.SetText(diag); status.Text="已复制脱敏摘要。"; } catch { } };
                    pv.CancelButton=closeBtn;
                    pv.Controls.AddRange(new Control[]{box,copyBtn,closeBtn});
                    ThemeDialog(pv);
                    pv.ShowDialog(dialog);
                }
            };
            dialog.CancelButton=cancel; dialog.ActiveControl=message;
            bool sending=false;
            EventHandler validate=delegate {
                send.Enabled=!sending && (message.Text.Trim().Length>0 || shots.Count>0) && area.Text.Trim().Length>0;
                preview.Enabled=remove.Enabled=picker.Enabled=!sending && shots.Count>0;
            };
            Action<int> refreshShots=delegate(int selected) {
                picker.Items.Clear();
                if (shots.Count==0) picker.Items.Add("暂无截图");
                for (int i=0;i<shots.Count;i++)
                    picker.Items.Add(string.Format("截图 {0} · {1:0.00} MB · {2}",i+1,shots[i].Bytes.Length/1048576.0,
                        shots[i].Uploaded?"已上传":"仅本机"));
                picker.SelectedIndex=Math.Max(0,Math.Min(selected,shots.Count-1));
                validate(null,EventArgs.Empty);
            };
            refreshShots(0);
            message.TextChanged+=validate; area.TextChanged+=validate;
            preview.Click+=delegate {
                using (var stream=new MemoryStream(shots[picker.SelectedIndex].Bytes))
                using (var image=System.Drawing.Image.FromStream(stream))
                using (var pv=AddonWindow("截图预览",Math.Min(860,Screen.FromControl(dialog).WorkingArea.Width-80),
                    Math.Min(560,Screen.FromControl(dialog).WorkingArea.Height-100)))
                {
                    var close=new Button { Text="关闭",Height=36,Dock=DockStyle.Bottom,DialogResult=DialogResult.Cancel };
                    pv.Controls.Add(new PictureBox { Image=image,SizeMode=PictureBoxSizeMode.Zoom,Dock=DockStyle.Fill });
                    pv.Controls.Add(close);
                    pv.CancelButton=close;
                    ThemeDialog(pv);
                    pv.ShowDialog(dialog);
                }
            };
            remove.Click+=delegate {
                int index=picker.SelectedIndex;
                status.Text=shots[index].Uploaded?"已从反馈移除。云端原图仍保留，可在图床配额管理中查看。":"已移除本地截图。";
                shots.RemoveAt(index);
                refreshShots(index);
            };
            message.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if (!(e.Control && e.KeyCode==Keys.V) || sending) return;
                bool hasImg=false;
                try { hasImg=Clipboard.ContainsImage(); } catch { hasImg=false; }
                if (!hasImg) return;
                e.SuppressKeyPress=true; e.Handled=true;
                byte[] pngBytes=null;
                try
                {
                    using (var clipImg=Clipboard.GetImage())
                    {
                        if (clipImg==null) return;
                        using (var bmp=new System.Drawing.Bitmap(clipImg))
                        using (var ms=new MemoryStream())
                        {
                            bmp.Save(ms,System.Drawing.Imaging.ImageFormat.Png);
                            pngBytes=ms.ToArray();
                        }
                    }
                }
                catch (Exception ex) { status.Text="读取剪贴板截图失败："+ex.Message; return; }
                if (pngBytes==null || pngBytes.Length==0) { status.Text="剪贴板截图为空。"; return; }
                if (pngBytes.Length>ImageHostingService.CF_IMG_MAX_BYTES) { status.Text="单张截图不能超过 10 MB。"; return; }
                var next=new FeedbackShot(pngBytes);
                int existing=shots.FindIndex(x=>x.Url==next.Url);
                if (existing>=0) { picker.SelectedIndex=existing; status.Text="这张截图已添加。"; return; }
                shots.Add(next);
                if (FeedbackMessage("",shots,"")==null)
                {
                    shots.RemoveAt(shots.Count-1);
                    status.Text="截图链接已达正文长度上限。";
                    return;
                }
                refreshShots(shots.Count-1);
                status.Text="截图仅保存在本机内存。请预览并确认没有隐私信息。";
            };
            var draft = new FeedbackDraft();
            dialog.FormClosing+=delegate(object sender,FormClosingEventArgs e) {
                if (sending && e.CloseReason==CloseReason.UserClosing) e.Cancel=true;
            };
            send.Click+=delegate {
                if (sending) return;
                string fullMsg=FeedbackMessage(message.Text,shots,
                    chkDiag.Checked?diagnostics.Value:"");
                if (fullMsg==null) { status.Text="正文和截图链接合计超过 1000 字，请缩短正文或移除截图。"; return; }
                int pending=shots.FindAll(x=>!x.Uploaded).Count;
                if (pending>0 && MessageBox.Show(dialog,
                    "将上传 "+pending+" 张截图到 RX 图床，再提交反馈。持有直链的人均可查看，请先遮挡隐私信息。\r\n\r\n若反馈提交失败，已上传的图片仍会保留。可在图床配额管理中删除有本机凭证的图片。",
                    "确认上传并提交",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,
                    MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
                string body=FeedbackBody(kind.Text,area.Text.Trim(),fullMsg,contact.Text.Trim());
                string receipt=draft.ReceiptFor(body);
                sending=true; status.Text=pending>0?"正在上传截图并提交反馈…":"正在提交…";
                validate(null,EventArgs.Empty);
                cancel.Enabled=kind.Enabled=area.Enabled=message.Enabled=contact.Enabled=chkDiag.Enabled=lnkPreview.Enabled=false;
                ThreadPool.QueueUserWorkItem(delegate {
                    string error;
                    try { error=UploadFeedbackShots(shots,UploadFeedbackShot) ?? SendFeedback(body,receipt); }
                    catch (Exception) { error="未收到提交确认，请稍后重试。"; }
                    SafeBeginInvoke(delegate {
                        if (dialog.IsDisposed) return;
                        sending=false;
                        if (error!=null)
                        {
                            cancel.Enabled=kind.Enabled=area.Enabled=message.Enabled=contact.Enabled=chkDiag.Enabled=lnkPreview.Enabled=true;
                            refreshShots(picker.SelectedIndex);
                            status.Text=error; return;
                        }
                        MessageBox.Show(dialog,"已收到反馈，感谢你的帮助！","意见反馈"); dialog.Close();
                    });
                });
            };
            ThemeDialog(dialog); dialog.ShowDialog(this);
        }
    }
}
