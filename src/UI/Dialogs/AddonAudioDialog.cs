using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

public partial class MainForm
{
    sealed class AudioSeekBar : Control
    {
        internal event Action<TimeSpan> Seek, Preview;
        TimeSpan duration, position;
        bool dragging;
        const int Pad = 8;

        internal AudioSeekBar()
        {
            DoubleBuffered = true;
            AccessibleName = "播放进度，左右键跳转 5 秒";
            AccessibleRole = AccessibleRole.Slider;
            Cursor = Cursors.Hand;
            Enabled = false;
        }

        internal void UpdatePosition(AddonAudio.Progress progress)
        {
            if (!progress.CanSeek && dragging) { dragging = false; Capture = false; }
            Enabled = progress.CanSeek;
            if (dragging) return;
            duration = progress.Duration;
            ShowPosition(progress.Position);
        }

        void ShowPosition(TimeSpan value)
        {
            position = value;
            if (Preview != null) Preview(value);
            Invalidate();
        }

        TimeSpan At(int x)
        {
            double fraction = (x - Pad) / (double)(Width - 2 * Pad);
            return TimeSpan.FromTicks((long)(duration.Ticks * Math.Max(0, Math.Min(1, fraction))));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            Focus(); dragging = true; Capture = true;
            ShowPosition(At(e.X));
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) ShowPosition(At(e.X));
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false; Capture = false;
            ShowPosition(At(e.X));
            if (Seek != null) Seek(position);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) dragging = false;
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key != Keys.Left && key != Keys.Right && key != Keys.Home && key != Keys.End)
                return base.ProcessCmdKey(ref msg,key);
            if (!dragging && Seek != null)
            {
                var target = key == Keys.Home ? TimeSpan.Zero : key == Keys.End ? duration :
                    position + TimeSpan.FromSeconds(key == Keys.Left ? -5 : 5);
                ShowPosition(target < TimeSpan.Zero ? TimeSpan.Zero : target > duration ? duration : target);
                Seek(position);
            }
            return true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent.BackColor);
            int width = Width - 2 * Pad, y = Height / 2;
            int filled = duration.Ticks <= 0 ? 0 : (int)(width * Math.Min(1, Math.Max(0, position.Ticks / (double)duration.Ticks)));
            using (var track = new SolidBrush(ThemePalette.Border)) g.FillRectangle(track, Pad, y-2, width, 4);
            using (var accent = new SolidBrush(Enabled ? ThemePalette.Accent : ThemePalette.TextMuted))
            {
                g.FillRectangle(accent, Pad, y-2, filled, 4);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                if (Enabled) g.FillEllipse(accent, Pad+filled-6, y-6, 12, 12);
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle, ForeColor, Parent.BackColor);
        }
    }

    static string AudioTime(TimeSpan time)
    {
        return time < TimeSpan.Zero ? "--:--" : ((long)time.TotalMinutes).ToString("00") + ":" + time.Seconds.ToString("00");
    }

    void ShowAddonAudio(Form owner,AddonLibrary.Pack pack,List<string> tracks)
    {
        using (var form = AddonWindow("音频试听 · " + pack.Name,670,446))
        using (var clock = new Timer { Interval = 200 })
        {
            var search = new TextBox { Left = 68, Top = 14, Width = 414 };
            var count = new Label { Left = 492, Top = 16, Width = 162, Height = 24, TextAlign = System.Drawing.ContentAlignment.TopRight };
            var list = new BufferedListView { Left = 16, Top = 52, Width = 638, Height = 252, View = View.Details,
                FullRowSelect = true, MultiSelect = false, HideSelection = false, ShowItemToolTips = true, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            list.Columns.Add("场景",128); list.Columns.Add("文件名",232); list.Columns.Add("目录",252);
            var status = new Label { Left = 16, Top = 316, Width = 638, Height = 24, AutoEllipsis = true, UseMnemonic = false,
                Text = "双击音频开始试听，点击或拖动进度条可跳转。" };
            var elapsed = new Label { Left=16, Top=344, Width=60, Height=32, Text="00:00", TextAlign=ContentAlignment.MiddleLeft };
            var seek = new AudioSeekBar { Left=76, Top=344, Width=518, Height=32 };
            var total = new Label { Left=594, Top=344, Width=60, Height=32, Text="--:--", TextAlign=ContentAlignment.MiddleRight };
            var play = new ToolActionButton { Left = 16, Top = 396, Width = 90, Height = 32, Text = "播放" };
            var pause = new ToolActionButton { Left = 114, Top = 396, Width = 76, Height = 32, Text = "暂停", Enabled = false };
            var stop = new ToolActionButton { Left = 198, Top = 396, Width = 76, Height = 32, Text = "停止", Enabled = false };
            var volume = new TrackBar { Left = 340, Top = 396, Width = 150, Height = 32, AutoSize = false, TickStyle = TickStyle.None,
                Maximum = 100, SmallChange = 5, LargeChange = 10, Value = 30, AccessibleName = "试听音量" };
            var level = new Label { Left = 492, Top = 402, Width = 62, Height = 24, Text = "30%" };
            var close = new Button { Text = "关闭", Left = 564, Top = 396, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
            form.Controls.AddRange(new Control[] { search, new Label { Left=16, Top=17, Width=52, Text="搜索" }, count, list, status,
                elapsed, seek, total, play, pause, stop, new Label { Left=292, Top=402, Width=48, Text="音量" }, volume, level, close });
            form.CancelButton = close;
            string current = null;
            Action syncPlay = delegate {
                play.Enabled = list.SelectedItems.Count == 1;
                play.Text = play.Enabled && current == (string)list.SelectedItems[0].Tag ? "重新播放" : "播放";
            };
            seek.Preview += delegate(TimeSpan value) { elapsed.Text = AudioTime(value); };
            Action<string> done = delegate(string message) {
                clock.Stop(); current = null;
                if (form.IsDisposed) return;
                status.Text = message ?? "播放完毕";
                stop.Enabled = pause.Enabled = false;
                pause.Text = "暂停";
                total.Text = "--:--";
                seek.UpdatePosition(new AddonAudio.Progress());
                syncPlay();
            };
            using (var audio = new AddonAudio(done))
            {
                Action update = delegate {
                    var progress = audio.ReadProgress();
                    pause.Enabled = progress.CanPause || progress.Paused;
                    pause.Text = progress.Paused ? "继续" : "暂停";
                    total.Text = progress.Duration > TimeSpan.Zero ? AudioTime(progress.Duration) : "--:--";
                    seek.UpdatePosition(progress);
                    status.Text = (progress.Paused ? "已暂停：" : "正在试听：") + current.Substring(6);
                };
                Action<Action> run = delegate(Action command) {
                    try { command(); }
                    catch (Exception ex) { audio.Stop(); done("无法试听：" + ex.Message); }
                };
                clock.Tick += delegate { if (current != null) run(update); };
                pause.Click += delegate { run(delegate { audio.TogglePause(); update(); }); };
                seek.Seek += delegate(TimeSpan target) { run(delegate { audio.Seek(target); }); };
                Action filter = delegate {
                    string q = search.Text.Trim();
                    list.BeginUpdate();
                    try
                    {
                        list.Items.Clear();
                        foreach (string track in tracks)
                        {
                            string label = AddonAudio.Label(track);
                            if ((label + " " + track).IndexOf(q,StringComparison.OrdinalIgnoreCase) < 0) continue;
                            list.Items.Add(new ListViewItem(new[] { label,Path.GetFileName(track),Path.GetDirectoryName(track.Substring(6)) })
                                { Tag = track, ToolTipText = track });
                        }
                        count.Text = list.Items.Count + " / " + tracks.Count + " 段";
                        if (list.Items.Count > 0) list.Items[0].Selected = true;
                        syncPlay();
                    }
                    finally { list.EndUpdate(); }
                };
                search.TextChanged += delegate { filter(); };
                list.SelectedIndexChanged += delegate { syncPlay(); };
                play.Click += delegate {
                    if (list.SelectedItems.Count != 1) return;
                    string track = (string)list.SelectedItems[0].Tag;
                    run(delegate {
                        audio.Play(AddonAudio.LocalFile(pack,track),volume.Value/100.0);
                        current = track;
                        seek.UpdatePosition(new AddonAudio.Progress());
                        syncPlay(); update();
                        stop.Enabled = true;
                        clock.Start();
                    });
                };
                list.DoubleClick += delegate { play.PerformClick(); };
                stop.Click += delegate { audio.Stop(); done("已停止"); };
                volume.ValueChanged += delegate {
                    level.Text = volume.Value+"%";
                    run(delegate { audio.SetVolume(volume.Value/100.0); });
                };
                form.Shown += delegate { filter(); search.Focus(); };
                form.AcceptButton = play;
                ThemeDialog(form); form.ShowDialog(owner);
            }
        }
    }
}
