using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

public partial class MainForm
{
    sealed class Bulletin
    {
        internal string Key, Title, Body, Edition, Min, Max;
        internal int Priority;
        internal bool JoinF6;
        internal DateTime Start, End;

        internal bool Matches(DateTime utc, string edition, string version, int vk, int mods)
        {
            return Start <= utc && utc < End && (Edition == "all" || Edition == edition)
                && (Min == "" || CompareVersion(version, Min) >= 0)
                && (Max == "" || CompareVersion(version, Max) <= 0)
                && (!JoinF6 || (vk == (int)Keys.F6 && mods == 0));
        }

        static DateTime Time(string value, DateTime fallback)
        {
            return value == "" ? fallback : DateTimeOffset.ParseExact(value, "yyyy-MM-dd'T'HH:mm:ss'Z'",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).UtcDateTime;
        }

        internal static List<Bulletin> Parse(string json)
        {
            var rows = MiniJson.Parse(json) as List<object>;
            if (rows == null || rows.Count > 32) throw new FormatException();
            var result = new List<Bulletin>();
            var ids = new HashSet<string>();
            var fields = new HashSet<string> { "id","revision","level","edition","condition","title","body",
                "starts","expires","minVersion","maxVersion" };
            foreach (object row in rows)
            {
                var d = row as Dictionary<string, object>;
                if (d == null || !fields.IsSupersetOf(d.Keys)) throw new FormatException();
                Func<string,string> field = delegate(string key) {
                    object value;
                    if (!d.TryGetValue(key, out value)) return "";
                    if (!(value is string)) throw new FormatException();
                    return ((string)value).Trim();
                };
                string id = field("id"), rev = field("revision"), condition = field("condition");
                var b = new Bulletin {
                    Key = id + "." + rev, Title = field("title"), Body = field("body"),
                    Edition = field("edition"), Min = field("minVersion"), Max = field("maxVersion"),
                    Priority = Array.IndexOf(new [] {"normal","important","urgent"}, field("level")),
                    JoinF6 = condition == "join-f6", Start = Time(field("starts"), DateTime.MinValue),
                    End = Time(field("expires"), DateTime.MaxValue)
                };
                const string version = @"\A[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}\z";
                if (!Regex.IsMatch(id, @"\A[a-z0-9_-]{1,48}\z") || !ids.Add(id)
                    || !Regex.IsMatch(rev, @"\A[1-9][0-9]{0,7}\z") || b.Priority < 0
                    || (condition != "" && !b.JoinF6) || b.Start >= b.End
                    || (b.Edition != "all" && b.Edition != "admin" && b.Edition != "player")
                    || (b.Min != "" && !Regex.IsMatch(b.Min, version)) || (b.Max != "" && !Regex.IsMatch(b.Max, version))
                    || (b.Min != "" && b.Max != "" && CompareVersion(b.Min,b.Max)>0)
                    || b.Title.Length < 1 || b.Title.Length > 60 || b.Body.Length < 1 || b.Body.Length > 1500
                    || Regex.IsMatch(b.Title, @"[\r\n\t\x00]") || b.Body.Contains("\0")) throw new FormatException();
                result.Add(b);
            }
            return result;
        }
    }

    List<Bulletin> bulletins = new List<Bulletin>();
    readonly HashSet<string> bulletinFlags = new HashSet<string>();
    Panel bulletinBar;
    Label bulletinTitle;
    Button bulletinEdit;
    Bulletin highlighted;
    bool bulletinBusy, bulletinDialogOpen;
    string bulletinStatus = "点击「刷新」获取在线公告";
    string BulletinFile(string name) { return Path.Combine(paths.Root, "announcements." + name); }

    List<Bulletin> CurrentBulletins()
    {
        const string edition = "player";
        var list = new List<Bulletin>();
        DateTime now = DateTime.UtcNow;
        for (int priority = 2; priority >= 0; priority--)
            foreach (var b in bulletins)
                if (b.Priority == priority && b.Matches(now,edition,AppInfo.APP_VERSION_NUM,hkVk[1],hkMod[1]))
                    list.Add(b);
        return list;
    }

    void MarkBulletin(Bulletin b, bool read)
    {
        if (b == null) return;
        if (bulletinFlags.Add((read ? "read:" : "shown:") + b.Key))
        {
            if (!TextFile.AtomicWriteText(BulletinFile("state"),string.Join("\n",bulletinFlags)))
                Native.Log("announcement state save failed");
        }
        RenderBulletins();
    }

    void InitBulletins()
    {
        try
        {
            string state = BulletinFile("state"), cache = BulletinFile("cache");
            if (File.Exists(state) && new FileInfo(state).Length <= 65536)
                bulletinFlags.UnionWith(File.ReadAllLines(state));
            if (File.Exists(cache) && new FileInfo(cache).Length <= 65540)
            {
                bulletins = Bulletin.Parse(File.ReadAllText(cache));
                bulletinStatus = "上次同步 " + File.GetLastWriteTime(cache).ToString("MM-dd HH:mm");
            }
        }
        catch (Exception ex) { Native.Log("announcement cache: " + ex.GetType().Name); }
        RenderBulletins();
        var timer = new System.Windows.Forms.Timer { Interval = 30000 };
        timer.Tick += delegate {
            if (bulletins.Count == 0) return;
            RenderBulletins();
            TryUrgentBulletin();
        };
        Disposed += delegate { timer.Dispose(); };
        Activated += delegate { SafeBeginInvoke(TryUrgentBulletin); };
        timer.Start();
    }

    void FetchBulletins()
    {
        if (bulletinBusy || !IsAllowedUpdateUrl(updateUrl)) return;
        string url = new Uri(new Uri(updateUrl), "announcements.json").AbsoluteUri;
        bulletinBusy = true;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate {
            List<Bulletin> parsed = null;
            try
            {
                byte[] data = HttpGetBytesWithMirrors(url,5000,"RXToolbox/" + AppInfo.APP_VERSION_NUM,65536,false);
                string json = new UTF8Encoding(false,true).GetString(data);
                parsed = Bulletin.Parse(json);
                if (!TextFile.AtomicWriteText(BulletinFile("cache"),json.TrimStart('\uFEFF')))
                    Native.Log("announcement cache save failed");
            }
            catch (Exception ex) { Native.Log("announcements: " + ex.GetType().Name); }
            SafeBeginInvoke(delegate {
                bulletinBusy = false;
                if (parsed != null)
                {
                    bulletins = parsed;
                    // 保留近期修订的确认记录，双源短暂不同步时避免重复打扰。
                    if (bulletinFlags.Count > 512)
                        bulletinFlags.RemoveWhere(delegate(string flag) {
                            return !parsed.Exists(b => flag == "read:" + b.Key || flag == "shown:" + b.Key);
                        });
                    bulletinStatus = "已同步 " + DateTime.Now.ToString("HH:mm");
                }
                else bulletinStatus = "刷新失败，保留本地记录";
                RenderBulletins();
                if (refreshBulletinDialog != null) refreshBulletinDialog();
                TryUrgentBulletin();
            });
        });
    }

    void BuildBulletinBar(Control host)
    {
        bulletinBar = new Panel { Dock = DockStyle.Top, Height = 38, Visible = false, Padding = new Padding(12,4,10,4) };
        bulletinTitle = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Cursor = Cursors.Hand, UseMnemonic = false, AutoEllipsis = true };
        bulletinTitle.Click += delegate { OpenBulletins(); };
        bulletinEdit = new Button { Text = "修改热键", Dock = DockStyle.Right, Width = 94 };
        bulletinEdit.Click += delegate { ShowHotkeyDialog(2); };
        var ok = new Button { Text = "我知道了", Dock = DockStyle.Right, Width = 90 };
        ok.Click += delegate { MarkBulletin(highlighted,true); };
        bulletinBar.Controls.AddRange(new Control[] { bulletinTitle, bulletinEdit, ok });
        host.Controls.Add(bulletinBar);
    }

    void RenderBulletins()
    {
        if (bulletinBar == null || statusPillBar == null || isClosing) return;
        var pill = statusPillBar.Find("news");
        int unread = 0;
        highlighted = null;
        foreach (var b in CurrentBulletins())
            if (!bulletinFlags.Contains("read:" + b.Key))
            {
                unread++;
                if (highlighted == null && b.Priority > 0) highlighted = b;
            }
        pill.Text = unread == 0 ? "公告" : "公告 " + unread;
        pill.DotColor = unread == 0 ? ThemePalette.TextMuted : ThemePalette.Danger;
        statusPillBar.Invalidate();
        if (highlighted != null)
        {
            bool urgent = highlighted.Priority == 2;
            bulletinBar.BackColor = urgent ? ThemePalette.DangerSoft : ThemePalette.WarningSoft;
            bulletinTitle.BackColor = Color.Transparent;
            bulletinTitle.ForeColor = ThemePalette.TextPrimary;
            bulletinTitle.Text = (urgent ? "紧急  ·  " : "提醒  ·  ") + highlighted.Title + "    查看详情 ›";
            bulletinEdit.Visible = highlighted.JoinF6;
        }
        bulletinBar.Visible = highlighted != null;
    }

    void TryUrgentBulletin()
    {
        if (isClosing || bulletinDialogOpen || ActiveForm != this || !Enabled || WindowState == FormWindowState.Minimized
            || highlighted == null || highlighted.Priority != 2 || bulletinFlags.Contains("shown:" + highlighted.Key)) return;
        MarkBulletin(highlighted,false);
        OpenBulletins();
    }

    Action refreshBulletinDialog;
    void OpenBulletins()
    {
        if (bulletinDialogOpen) return;
        bulletinDialogOpen = true;
        bool edit = false;
        try
        {
            using (var form = AddonWindow("消息公告", 580, 408))
            {
                var list = new ListBox { HorizontalScrollbar = true, IntegralHeight = false };
                list.SetBounds(16,16,548,138);
                var body = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
                body.SetBounds(16,166,548,172);
                var status = new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
                status.SetBounds(16,354,178,36);
                var refresh = new Button { Text = "刷新", Left = 198, Top = 354, Width = 72, Height = 36 };
                var change = new Button { Text = "修改热键", Left = 278, Top = 354, Width = 98, Height = 36 };
                var read = new Button { Text = "我知道了", Left = 384, Top = 354, Width = 98, Height = 36 };
                var close = new Button { Text = "关闭", Left = 490, Top = 354, Width = 74, Height = 36, DialogResult = DialogResult.Cancel };
                form.Controls.AddRange(new Control[] { list,body,status,refresh,change,read,close });
                form.CancelButton = close;
                List<Bulletin> rows = null;
                Bulletin selected = null;
                list.SelectedIndexChanged += delegate {
                    selected = list.SelectedIndex < 0 ? null : rows[list.SelectedIndex];
                    body.Text = selected == null ? "暂无适用于当前版本和设置的公告。" :
                        selected.Body.Replace("\r\n","\n").Replace("\n","\r\n");
                    change.Visible = selected != null && selected.JoinF6;
                    read.Enabled = selected != null && !bulletinFlags.Contains("read:" + selected.Key);
                    read.Text = read.Enabled ? "我知道了" : "已读";
                };
                refreshBulletinDialog = delegate {
                    string previous = selected == null ? null : selected.Key;
                    rows = CurrentBulletins();
                    list.BeginUpdate();
                    list.Items.Clear();
                    int index = -1, firstUnread = -1;
                    foreach (var b in rows)
                    {
                        bool seen = bulletinFlags.Contains("read:" + b.Key);
                        if (b.Key == previous) index = list.Items.Count;
                        if (!seen && firstUnread < 0) firstUnread = list.Items.Count;
                        list.Items.Add((seen ? "已读" : "未读") + "   ·   " +
                            (b.Priority == 2 ? "紧急" : b.Priority == 1 ? "重要" : "公告") + "   " + b.Title);
                    }
                    list.SelectedIndex = rows.Count == 0 ? -1 : index >= 0 ? index : Math.Max(0,firstUnread);
                    list.EndUpdate();
                    if (rows.Count == 0)
                    {
                        selected = null;
                        body.Text = "暂无适用于当前版本和设置的公告。";
                        change.Visible = read.Enabled = false;
                    }
                    refresh.Enabled = !bulletinBusy && IsAllowedUpdateUrl(updateUrl);
                    status.Text = bulletinBusy ? "正在刷新…" : !IsAllowedUpdateUrl(updateUrl) ? "未配置有效更新源" : bulletinStatus;
                };
                read.Click += delegate { MarkBulletin(selected,true); refreshBulletinDialog(); };
                change.Click += delegate { edit = true; form.Close(); };
                refresh.Click += delegate { FetchBulletins(); refreshBulletinDialog(); };
                ThemeDialog(form);
                refreshBulletinDialog();
                form.ShowDialog(this);
            }
        }
        finally { refreshBulletinDialog = null; bulletinDialogOpen = false; }
        if (edit) ShowHotkeyDialog(2);
    }
}
