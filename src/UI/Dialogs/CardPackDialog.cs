using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

internal static class CardPackDialog
{
    internal static List<CustomEntry> Select(MainForm owner, AppPaths paths, IList<CustomEntry> entries, CardPack pack, int skipped)
    {
        bool exporting = pack == null;
        using (var form = new Form { Text = exporting ? "选择导出卡片" : "预览导入卡片", Font = owner.Font,
            ClientSize = new Size(660, 434), AutoScaleMode = AutoScaleMode.None, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent })
        {
            var hint = new Label { Left = 16, Top = 14, Width = 630, Height = 40, Text = exporting
                ? "仅列出当前筛选结果，已跳过 " + skipped + " 张直链卡片。\r\n导出含标题、分组、文本和本地图片原件，不含星标和快捷键。"
                : "已跳过 " + skipped + " 张重复卡片。勾选的卡片将按原分组追加。\r\n单击标题查看内容，勾选左侧方框选择卡片。" };
            var list = new BufferedListView { Left = 16, Top = 62, Width = 362, Height = 260, View = View.Details,
                CheckBoxes = true, FullRowSelect = true, HideSelection = false, MultiSelect = false, ShowItemToolTips = true,
                HeaderStyle = ColumnHeaderStyle.Nonclickable };
            list.Columns.Add("卡片标题", 174); list.Columns.Add("分组", 105); list.Columns.Add("类型", 56);
            var caption = new Label { Left = 392, Top = 64, Width = 252, Height = 41, UseMnemonic = false, AutoEllipsis = true };
            var preview = new TextBox { Left = 392, Top = 110, Width = 252, Height = 212, ReadOnly = true, Multiline = true,
                ScrollBars = ScrollBars.Vertical, TabStop = false };
            var image = new PictureBox { Bounds = preview.Bounds, Visible = false, SizeMode = PictureBoxSizeMode.CenterImage };
            var all = new ToolActionButton { Text = "全选", Left = 16, Top = 330, Width = 76, Height = 30 };
            var clear = new ToolActionButton { Text = "清空勾选", Left = 100, Top = 330, Width = 96, Height = 30 };
            var count = new Label { Left = 210, Top = 336, Width = 430, Height = 24 };
            var ok = new ToolActionButton { Text = exporting ? "下一步：保存…" : "确认导入", Left = 412, Top = 384,
                Width = 132, Height = 34, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "取消", Left = 552, Top = 384, Width = 92, Height = 34, DialogResult = DialogResult.Cancel };
            form.Controls.AddRange(new Control[] { hint, list, caption, preview, image, all, clear, count, ok, cancel });
            form.CancelButton = cancel;
            bool batch = false;
            Action update = delegate {
                int n = list.CheckedIndices.Count;
                count.Text = "已选 " + n + " / " + entries.Count + " 张" + (entries.Count > CardPack.MaxCards ? "，每包最多 " + CardPack.MaxCards + " 张" : "");
                ok.Enabled = n > 0 && n <= CardPack.MaxCards;
                clear.Enabled = n > 0; all.Enabled = n < entries.Count;
            };
            Action<bool> selectAll = delegate(bool value) {
                batch = true; list.BeginUpdate();
                try { foreach (ListViewItem row in list.Items) row.Checked = value; }
                finally { list.EndUpdate(); batch = false; }
                update();
            };
            all.Click += delegate { selectAll(true); };
            clear.Click += delegate { selectAll(false); };
            list.ItemChecked += delegate { if (!batch) update(); };
            Action release = delegate { var old = image.Image; image.Image = null; if (old != null) old.Dispose(); };
            list.SelectedIndexChanged += delegate {
                if (list.SelectedIndices.Count == 0) return;
                var entry = entries[list.SelectedIndices[0]];
                caption.Text = entry.Title;
                release();
                int kind; string source;
                bool isImage = CustomBody.ParseCustomBody(entry.Body, out kind, out source);
                if (isImage)
                {
                    try { image.Image = CardPack.Preview(paths, pack, entry); }
                    catch (Exception) { image.Image = null; }
                }
                image.Visible = image.Image != null;
                preview.Visible = !image.Visible;
                preview.Text = isImage ? "无法预览原图，请检查图片或取消勾选。" : entry.Body.Replace("\r\n", "\n").Replace("\n", "\r\n");
                preview.Select(0, 0);
            };
            owner.ThemeDialog(form);
            form.Shown += delegate {
                batch = true; list.BeginUpdate();
                try
                {
                    foreach (var entry in entries)
                    {
                        int kind; string source;
                        CustomBody.ParseCustomBody(entry.Body, out kind, out source);
                        string type = kind == 0 ? "文本" : ImageService.IsGifSource(source) ? "GIF" : "图片";
                        var row = new ListViewItem(new[] { entry.Title, entry.Group == "" ? "未分组" : entry.Group, type });
                        row.ToolTipText = entry.Title;
                        list.Items.Add(row);
                        row.Checked = entries.Count <= CardPack.MaxCards;
                    }
                }
                finally { list.EndUpdate(); batch = false; }
                if (list.Items.Count > 0) list.Items[0].Selected = true;
                update();
            };
            try
            {
                if (form.ShowDialog(owner) != DialogResult.OK) return null;
                var chosen = new List<CustomEntry>();
                foreach (int index in list.CheckedIndices) chosen.Add(entries[index]);
                return chosen.Count > 0 ? chosen : null;
            }
            finally { release(); }
        }
    }
}
