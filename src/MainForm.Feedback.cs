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
        s = Regex.Replace(s, @"[A-Za-z]:\\Users\\[^\\/\s""']+", @"<USER>", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"(?i)\b(HubKeyEnc|HubKey|token|key|password)\s*=\s*\S+", "$1=***");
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

    internal static string BuildFeedbackDiagnostics(string logPath, int dpiPct)
    {
        const string edition = "Player";
        var sb = new StringBuilder();
        try
        {
            var os = Environment.OSVersion.Version;
            sb.Append("OS=").Append(os.Major).Append('.').Append(os.Minor).Append('.').Append(os.Build)
              .Append(Environment.Is64BitOperatingSystem ? " x64" : " x86");
        }
        catch { sb.Append("OS=unknown"); }
        sb.Append(" | DPI=").Append(dpiPct > 0 ? dpiPct : 100).Append("% | ")
          .Append(edition).Append(' ').Append(AppInfo.APP_VERSION_NUM);

        if (!string.IsNullOrEmpty(logPath) && File.Exists(logPath))
        {
            try
            {
                string tail = "";
                using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int take = (int)Math.Min(8192L, fs.Length);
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
        try
        {
            using (var g = CreateGraphics())
                return (int)Math.Round(g.DpiX * 100f / 96f);
        }
        catch { return 100; }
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
        var req=CreateHttpRequest("https://rx-tools.pages.dev/api/feedback",12000,"RXToolbox/"+AppInfo.APP_VERSION_NUM,true);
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
        }
        catch (WebException ex)
        {
            using (var response=ex.Response as HttpWebResponse)
            {
                if (response!=null && (int)response.StatusCode==429) return "提交较频繁，请稍后重试。";
                if (response!=null && (int)response.StatusCode==400) return "请检查填写内容后重试。";
            }
        }
        return "未收到提交确认，请稍后重试。";
    }

    void ShowFeedback()
    {
        using (var dialog=AddonWindow("意见反馈",510,432))
        {
            var kind=new ThemedComboBox { DropDownStyle=ComboBoxStyle.DropDownList,Left=16,Top=44,Width=152,AccessibleName="反馈类型" };
            kind.Items.AddRange(new[]{"遇到故障","不好使用","功能建议","其他"}); kind.SelectedIndex=3;
            var area=new TextBox { Left=180,Top=44,Width=314,MaxLength=64,AccessibleName="相关功能",Text=lblHeaderTitle==null?"工具箱":lblHeaderTitle.Text };
            var message=new TextBox { Left=16,Top=108,Width=478,Height=145,MaxLength=1000,Multiline=true,ScrollBars=ScrollBars.Vertical,AccessibleName="反馈内容" };
            var contact=new TextBox { Left=16,Top=286,Width=478,MaxLength=100,AccessibleName="联系方式（可选）" };
            var chkDiag=new CheckBox { Left=16,Top=316,Width=478,Height=24,Text="附带基础环境与最近错误摘要（已自动脱敏，便于排查问题）",Checked=true };
            var status=new Label { Left=16,Top=349,Width=478,Height=26,Text="" };
            var send=new Button { Text="提交反馈",Left=260,Top=384,Width=120,Height=34,Enabled=false };
            var cancel=new Button { Text="取消",Left=390,Top=384,Width=104,Height=34,DialogResult=DialogResult.Cancel };
            dialog.Controls.AddRange(new Control[]{
                new Label { Text="反馈类型",Left=16,Top=14,Width=150 },new Label { Text="相关功能（可修改）",Left=180,Top=14,Width=300 },kind,area,
                new Label { Text="遇到了什么问题，或希望怎样改进？（最多 1000 字）",Left=16,Top=80,Width=478 },message,
                new Label { Text="联系方式（可选，仅用于跟进本次反馈）",Left=16,Top=260,Width=478 },contact,chkDiag,status,send,cancel});
            dialog.CancelButton=cancel; dialog.ActiveControl=message;
            EventHandler validate=delegate { send.Enabled=message.Text.Trim().Length>0 && area.Text.Trim().Length>0; };
            message.TextChanged+=validate; area.TextChanged+=validate;
            bool sending=false;
            string feedbackDraft=null, feedbackReceipt=null;
            dialog.FormClosing+=delegate(object sender,FormClosingEventArgs e) { if (sending && e.CloseReason==CloseReason.UserClosing) e.Cancel=true; };
            send.Click+=delegate {
                string fullMsg=message.Text.Trim();
                if (chkDiag.Checked)
                    fullMsg=AppendDiagnosticsToFeedback(fullMsg,BuildFeedbackDiagnostics(Native.LogPath,GetDpiScalePctSafe()),1000);
                string body=FeedbackBody(kind.Text,area.Text.Trim(),fullMsg,contact.Text.Trim());
                if (feedbackDraft!=body) { feedbackDraft=body; feedbackReceipt=Guid.NewGuid().ToString("N"); }
                string receipt=feedbackReceipt;
                sending=true; status.Text="正在提交…";
                send.Enabled=cancel.Enabled=kind.Enabled=area.Enabled=message.Enabled=contact.Enabled=chkDiag.Enabled=false;
                ThreadPool.QueueUserWorkItem(delegate {
                    string error;
                    try { error=SendFeedback(body,receipt); }
                    catch (Exception) { error="未收到提交确认，请稍后重试。"; }
                    SafeBeginInvoke(delegate {
                        if (dialog.IsDisposed) return;
                        sending=false;
                        if (error!=null)
                        {
                            send.Enabled=cancel.Enabled=kind.Enabled=area.Enabled=message.Enabled=contact.Enabled=chkDiag.Enabled=true;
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
