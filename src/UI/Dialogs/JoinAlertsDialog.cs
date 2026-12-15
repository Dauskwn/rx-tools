using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

public partial class MainForm
{
    Button btnJoinAlerts;

    RoundPopup roundPopup;
    sealed class RoundPopup : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000080; return p; }
        }
        readonly Label message = new Label { Left = 14, Top = 34, Width = 350, Height = 64,
            Cursor = Cursors.Hand, AutoEllipsis = true, UseMnemonic = false };
        readonly Timer timer = new Timer { Interval = 250 };
        int remaining;
        internal string Target;
        internal RoundPopup(Action<string> locate)
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(380, 106);
            BackColor = Color.FromArgb(33, 43, 58);
            ForeColor = Color.White;
            var title = new Label { Left = 14, Top = 8, Width = 318, Text = "RX 工具箱 · 重启提醒 · 点击定位服务器", Cursor = Cursors.Hand };
            var close = new Label { Left = 342, Top = 4, Width = 34, Height = 28, Text = "×", TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand };
            Controls.AddRange(new Control[] { title, close, message });
            close.Click += delegate { Close(); };
            EventHandler jump = delegate { Close(); locate(Target); };
            title.Click += jump; message.Click += jump;
            timer.Tick += delegate {
                if (!Bounds.Contains(Cursor.Position) && --remaining <= 0) Close();
            };
            Disposed += delegate { timer.Dispose(); };
        }
        internal void Notify(string text, string address)
        {
            Target = address;
            message.Text = text + (message.Text.Length == 0 ? "" : "\r\n" + message.Text.Split('\r')[0]);
            remaining = 32;
            if (!Visible) Show();
            timer.Start();
        }
    }

    void ShowRoundPopup(string text, string address)
    {
        if (roundPopup == null || roundPopup.IsDisposed)
        {
            roundPopup = new RoundPopup(LocateRoundServer) { Font = Font };
            uiComponents.Add(roundPopup);
        }
        Rectangle area = Screen.FromControl(this).WorkingArea;
        roundPopup.Location = new Point(area.Right - roundPopup.Width - 16, area.Bottom - roundPopup.Height - 16);
        roundPopup.Notify(text, address);
    }

    void LocateRoundServer(string address)
    {
        RestoreFromTray();
        SwitchNavPage("join");
        if (JoinModeIdx == 0 && !joinSession.Active && !joinSession.Typing) segJoinMode.SelectedIndex = 0;
        serverSearch.Clear();
        serverFilter.SelectedIndex = 0;
        foreach (ListViewItem row in serverRows)
        {
            if ((string)row.Tag != address || row.ListView == null) continue;
            lvSrv.SelectedItems.Clear();
            row.Selected = row.Focused = true;
            row.EnsureVisible();
            lvSrv.Focus();
            return;
        }
        toast.ShowText("服务器已不在列表中");
    }

    Func<string> AddJoinSound(Form form, int top, string caption, string initial, bool round)
    {
        var label = new Label { Text = caption, Left = 20, Top = top + 6, Width = 120 };
        var box = new ThemedComboBox { Left = 145, Top = top + 2, Width = 168, DropDownStyle = ComboBoxStyle.DropDownList };
        var browse = new Button { Left = 321, Top = top, Width = 92, Height = 30, Text = "选音频…" };
        var preview = new Button { Left = 419, Top = top, Width = 62, Height = 30, Text = "试听" };
        form.Controls.AddRange(new Control[] { label, box, browse, preview });
        string custom = initial.Length==64 ? initial : "";
        box.Items.AddRange(new object[] { round ? "仅屏幕提示" : "关闭", "系统提示音" });
        box.Items.AddRange(new object[] { "Gura_A", "MC升级", "钢管落地" });
        if (custom.Length > 0) box.Items.Insert(2,File.Exists(Path.Combine(paths.Root, "sounds", custom + ".wav")) ? "自定义音效" : "文件缺失 · 使用系统音");
        box.SelectedIndexChanged += delegate { preview.Enabled = box.SelectedIndex != 0; };
        int preset=Array.IndexOf(JoinAlerts.Presets,initial);
        box.SelectedIndex = initial=="off" ? 0 : custom.Length>0 ? 2 : preset>=0 ? preset+2 : 1;
        Func<string> get = delegate {
            int i=box.SelectedIndex;
            if (i<2) return i==0?"off":"system";
            if (custom.Length>0 && i==2) return custom;
            return JoinAlerts.Presets[i-(custom.Length>0?3:2)];
        };
        preview.Click += delegate { JoinAlerts.Play(paths.Root, get(), round); };
        browse.Click += delegate {
            using (var picker = new OpenFileDialog { Title = "选择提示音（15 秒以内，最大 4 MB）", Filter = "短音效（PCM WAV、MP3、M4A、FLAC）|*.wav;*.mp3;*.m4a;*.flac" })
            {
                if (picker.ShowDialog(form) != DialogResult.OK) return;
                string path=picker.FileName;
                browse.Text="导入中…";
                form.Enabled=false;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                    string imported=null, error=null;
                    try { imported=JoinAlerts.ImportAudio(paths.Root,path); }
                    catch (Exception ex) { error=ex.Message; }
                    SafeBeginInvoke(delegate {
                        if (form.IsDisposed) return;
                        form.Enabled=true; browse.Text="选音频…";
                        if (error!=null) { MessageBox.Show(form,error,"无法导入提示音"); return; }
                        if (custom.Length>0) box.Items.RemoveAt(2);
                        custom=imported;
                        box.Items.Insert(2,Path.GetFileName(path));
                        box.SelectedIndex=2;
                    });
                });
            }
        };
        return get;
    }

    void ShowJoinAlerts()
    {
        using (var form = new Form { Text = "提醒与等待", ClientSize = new Size(502, 406), StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
            AutoScaleMode = AutoScaleMode.None, Font = Font })
        {
            var heading = TrackFont("Microsoft YaHei UI", 10, FontStyle.Bold);
            var wait = new CheckBox { Text = "最后一局剩余不足", Left = 20, Top = 84, Width = 144, Checked = joinAlerts.Wait };
            var limit = new NumericUpDown { Left = 166, Top = 84, Width = 54, Minimum = 1, Maximum = 18, Value = joinAlerts.WaitMinutes };
            var start = new CheckBox { Text = "进入最后一局时提醒", Left = 20, Top = 184, Width = 320, Checked = joinAlerts.Start };
            var end = new CheckBox { Text = "最后一局剩余", Left = 20, Top = 214, Width = 144, Checked = joinAlerts.End };
            var minutes = new NumericUpDown { Left = 166, Top = 214, Width = 54, Minimum = 1, Maximum = 15, Value = joinAlerts.Minutes };
            var scope = new ThemedComboBox { Left = 145, Top = 251, Width = 336, DropDownStyle = ComboBoxStyle.DropDownList };
            scope.Items.AddRange(new object[] { "星标服务器", "已勾选的服务器", "列表中的全部服务器" });
            scope.SelectedIndex = joinAlerts.Scope == 3 ? 2 : joinAlerts.Scope;
            var desktop = new CheckBox { Text = "独立桌面提示", Left = 20, Top = 362, Width = 240, Checked = joinAlerts.Desktop };
            form.Controls.Add(desktop);
            var save = new Button { Text = "保存", Left = 295, Top = 359, Width = 90, Height = 32 };
            var cancel = new Button { Text = "取消", Left = 391, Top = 359, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            var reminderHint = new Label { Left = 20, Top = 325, Width = 462 };
            form.Controls.AddRange(new Control[] {
                new Label { Left = 18, Top = 14, Text = "自动进服", Font = heading, Width = 350 },
                wait, limit, new Label { Left = 228, Top = 88, Width = 252, Text = "分钟时，等待重启再进服" },
                new Label { Left = 20, Top = 116, Width = 462, Text = "只限制自动进服。回合数据不可用时，按空位条件正常尝试。" },
                new Label { Left = 18, Top = 154, Text = "重启提醒", Font = heading, Width = 350 },
                start, end, minutes, new Label { Left = 228, Top = 218, Width = 220, Text = "分钟时提醒" },
                new Label { Left = 20, Top = 255, Width = 120, Text = "关注范围" }, scope,
                reminderHint, save, cancel });
            var connectSound = AddJoinSound(form, 42, "发起连接后播放", joinAlerts.ConnectSound, false);
            var roundSound = AddJoinSound(form, 286, "重启提醒音", joinAlerts.RoundSound, true);
            EventHandler sync = delegate {
                minutes.Enabled = end.Checked;
                limit.Enabled = wait.Checked;
                desktop.Enabled = scope.Enabled = start.Checked || end.Checked;
                if (!scope.Enabled)
                    reminderHint.Text = "重启提醒已关闭。勾选上方任一提醒即可开启。";
                else if (scope.SelectedIndex == 0 && serverStars.Count == 0)
                    reminderHint.Text = "暂无星标服务器。点击服务器名前的空心星号即可置顶。";
                else if (scope.SelectedIndex == 1 && !HasCheckedAlertServer())
                    reminderHint.Text = "尚未勾选服务器。请在服务器列表中勾选要提醒的服务器。";
                else
                    reminderHint.Text = "无需启动自动进服。最小化后仍会提醒，不会自动换服。";
            };
            scope.SelectedIndexChanged += sync;
            wait.CheckedChanged += sync; start.CheckedChanged += sync; end.CheckedChanged += sync; sync(null, EventArgs.Empty);
            save.Click += delegate {
                var prior = joinAlerts;
                joinAlerts = new JoinAlerts { Wait = wait.Checked, WaitMinutes = (int)limit.Value, Start = start.Checked, End = end.Checked,
                    Minutes = (int)minutes.Value, Scope = scope.SelectedIndex == 2 ? 3 : scope.SelectedIndex, Desktop = desktop.Checked,
                    ConnectSound = connectSound(), RoundSound = roundSound() };
                if (!TrySaveSettings()) { joinAlerts = prior; MessageBox.Show(form, "保存失败，请检查目录权限。", "提醒与等待"); return; }
                form.DialogResult = DialogResult.OK;
            };
            form.AcceptButton = save; form.CancelButton = cancel;
            ThemeDialog(form);
            if (form.ShowDialog(this) == DialogResult.OK)
            {
                FilterServers();
                if (joinAlerts.Enabled && joinAlerts.Scope == 0 && serverStars.Count == 0) toast.ShowText("请先点击服务器名前的星号添加星标");
                if ((!joinAlerts.Enabled || !joinAlerts.Desktop) && roundPopup != null) roundPopup.Close();
            }
        }
    }

    bool HasCheckedAlertServer()
    {
        foreach (var row in serverRows) if (row.Checked) return true;
        return false;
    }
}
