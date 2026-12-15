using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    Button btnFeedback;

    static string FeedbackBody(string kind,string area,string message,string contact)
    {
        const string edition="玩家版";
        return "\"edition\":\""+edition+"\",\"version\":\""+AppInfo.APP_VERSION_NUM+"\",\"kind\":\""+MiniJson.JsonEsc(kind)+
            "\",\"area\":\""+MiniJson.JsonEsc(area)+"\",\"message\":\""+MiniJson.JsonEsc(message)+"\",\"contact\":\""+MiniJson.JsonEsc(contact)+"\"";
    }

    static string SendFeedback(string body,string receipt)
    {
        var data=Encoding.UTF8.GetBytes("{\"receipt\":\""+receipt+"\","+body+"}");
        var req=(HttpWebRequest)WebRequest.Create("https://rx-tools.pages.dev/api/feedback");
        req.Method="POST"; req.ContentType="application/json; charset=utf-8"; req.ContentLength=data.Length;
        req.AllowAutoRedirect=false; req.Timeout=12000; req.ReadWriteTimeout=12000;
        try
        {
            using (var stream=req.GetRequestStream()) stream.Write(data,0,data.Length);
            using (var response=(HttpWebResponse)req.GetResponse())
            using (var reader=new StreamReader(response.GetResponseStream()))
            {
                var result=MiniJson.Parse(reader.ReadToEnd()) as System.Collections.Generic.Dictionary<string,object>;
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
        using (var dialog=AddonWindow("意见反馈",510,402))
        {
            var kind=new ThemedComboBox { DropDownStyle=ComboBoxStyle.DropDownList,Left=16,Top=44,Width=152,AccessibleName="反馈类型" };
            kind.Items.AddRange(new[]{"遇到故障","不好使用","功能建议","其他"}); kind.SelectedIndex=3;
            var area=new TextBox { Left=180,Top=44,Width=314,MaxLength=64,AccessibleName="相关功能",Text=lblHeaderTitle==null?"工具箱":lblHeaderTitle.Text };
            var message=new TextBox { Left=16,Top=108,Width=478,Height=145,MaxLength=1000,Multiline=true,ScrollBars=ScrollBars.Vertical,AccessibleName="反馈内容" };
            var contact=new TextBox { Left=16,Top=286,Width=478,MaxLength=100,AccessibleName="联系方式（可选）" };
            var status=new Label { Left=16,Top=319,Width=478,Height=26,Text="协作者可见正文、版别和版本号。联系方式仅管理员可见。" };
            var send=new Button { Text="提交反馈",Left=260,Top=354,Width=120,Height=34,Enabled=false };
            var cancel=new Button { Text="取消",Left=390,Top=354,Width=104,Height=34,DialogResult=DialogResult.Cancel };
            dialog.Controls.AddRange(new Control[]{
                new Label { Text="反馈类型",Left=16,Top=14,Width=150 },new Label { Text="相关功能（可修改）",Left=180,Top=14,Width=300 },kind,area,
                new Label { Text="遇到了什么问题，或希望怎样改进？（最多 1000 字）",Left=16,Top=80,Width=478 },message,
                new Label { Text="联系方式（可选，仅用于跟进本次反馈）",Left=16,Top=260,Width=478 },contact,status,send,cancel});
            dialog.CancelButton=cancel; dialog.ActiveControl=message;
            EventHandler validate=delegate { send.Enabled=message.Text.Trim().Length>0 && area.Text.Trim().Length>0; };
            message.TextChanged+=validate; area.TextChanged+=validate;
            bool sending=false;
            string feedbackDraft=null, feedbackReceipt=null;
            dialog.FormClosing+=delegate(object sender,FormClosingEventArgs e) { if (sending && e.CloseReason==CloseReason.UserClosing) e.Cancel=true; };
            send.Click+=delegate {
                string body=FeedbackBody(kind.Text,area.Text.Trim(),message.Text.Trim(),contact.Text.Trim());
                if (feedbackDraft!=body) { feedbackDraft=body; feedbackReceipt=Guid.NewGuid().ToString("N"); }
                string receipt=feedbackReceipt;
                sending=true; status.Text="正在提交…";
                send.Enabled=cancel.Enabled=kind.Enabled=area.Enabled=message.Enabled=contact.Enabled=false;
                ThreadPool.QueueUserWorkItem(delegate {
                    string error;
                    try { error=SendFeedback(body,receipt); }
                    catch (Exception) { error="未收到提交确认，请稍后重试。"; }
                    SafeBeginInvoke(delegate {
                        if (dialog.IsDisposed) return;
                        sending=false;
                        if (error!=null)
                        {
                            send.Enabled=cancel.Enabled=kind.Enabled=area.Enabled=message.Enabled=contact.Enabled=true;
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
