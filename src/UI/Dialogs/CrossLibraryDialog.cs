using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

public partial class MainForm
{
    void ExportCrossPng(CrosshairPreset preset)
    {
        using (var dlg = new SaveFileDialog { Title = "导出透明 PNG（不含屏幕偏移）", Filter = "透明 PNG|*.png", DefaultExt = "png" })
        {
            string name = preset.Name;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            dlg.FileName = "RX-" + name.TrimEnd(' ', '.') + ".png";
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                if (!string.Equals(Path.GetExtension(dlg.FileName), ".png", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请选择 .png 文件名");
                if (crossPresets.Exists(delegate(CrosshairPreset p) { return string.Equals(p.CustomImagePath, dlg.FileName, StringComparison.OrdinalIgnoreCase); }))
                    throw new IOException("该图片正被准星方案使用，请另选文件名");
                using (var image = CrosshairShare.Render(preset))
                {
                    if (!TextFile.AtomicWrite(dlg.FileName, delegate(Stream s) { image.Save(s, ImageFormat.Png); }))
                        throw new IOException("无法保存图片，请检查目录权限");
                    toast.ShowText("已导出透明 PNG · " + image.Width + " × " + image.Height);
                }
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法导出准星"); }
        }
    }

    void ShowCrossLibrary()
    {
        var library = CrosshairCollection.Build();
        using (var form = new Form { Text = "精选准星库 · 离线静态预览", ClientSize = new Size(672, 487), AutoScaleMode = AutoScaleMode.None, Font = Font,
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false })
        using (var draft = new Overlay())
        {
            var actual = new CrosshairPreview(draft) { Left = 450, Top = 16, Width = 206, Height = 150 };
            var zoom = new CrosshairPreview(draft) { Left = 450, Top = 172, Width = 206, Height = 168, Magnification = 5 };
            var summary = new Label { Left = 450, Top = 349, Width = 206, Height = 44 };
            int[] levels = { 0, 100, 150, 200, 300 };
            var scale = new RxSegmentedControl { Left = 16, Top = 398, Width = 420, Height = 32,
                Items = new[] { "推荐大小", "100%", "150%", "200%", "300%" }, AccessibleName = "新方案缩放" };
            var credit = new Label { Left = 16, Top = 437, Width = 420, Height = 21, AutoEllipsis = true };
            var source = new TextBox { Left = 16, Top = 460, Width = 420, ReadOnly = true, BorderStyle = BorderStyle.None };
            var add = new Button { Text = "新建并使用", Left = 450, Top = 439, Width = 115, Height = 32, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "取消", Left = 571, Top = 439, Width = 85, Height = 32, DialogResult = DialogResult.Cancel };
            form.Controls.AddRange(new Control[] { actual, zoom, summary, add, cancel, credit, source, scale,
                new Label { Text = "缩略图仅供辨认，100% 为原尺寸", Left = 450, Top = 405, Width = 206, Height = 24 } });
            form.CancelButton = cancel;
            int selected = 0;
            var tiles = new Button[library.Count];
            var pictures = new Bitmap[library.Count];
            Action<int> select = delegate(int index) {
                selected = index;
                var entry = library[index];
                var preset = entry.ForDisplay(levels[scale.SelectedIndex]);
                credit.Text = entry.Credit + (entry.Source.Length == 0 ? "" : "  ·  ProSettings  ·  2026-12-14 查阅");
                source.Text = entry.Source;
                source.Visible = entry.Source.Length != 0;
                preset.ApplyScalarToOverlay(draft);
                for (int i=0; i<tiles.Length; i++)
                {
                    tiles[i].FlatAppearance.BorderSize = i == index ? 2 : 1;
                    tiles[i].FlatAppearance.BorderColor = i == index ? ThemePalette.Accent : ThemePalette.BorderSubtle;
                    tiles[i].BackColor = i == index ? ThemePalette.AccentSoft : ThemePalette.Surface;
                }
                Color color = draft.HairColor;
                summary.Text = preset.Name + " · " + Overlay.Styles[preset.StyleIndex] + "\r\n缩放 " + preset.ScalePct + "%  ·  #" + (color.ToArgb() & 0xffffff).ToString("X6");
                actual.Invalidate(); zoom.Invalidate();
            };
            scale.SelectedIndexChanged += delegate { select(selected); };
            try
            {
                for (int i=0; i<library.Count; i++)
                {
                    int index = i, top = 16 + i / 4 * 77;
                    if (i % 4 == 0) form.Controls.Add(new Label { Text = library[i].Group, Left = 8, Top = top + 24, Width = 43, Height = 22, TextAlign = ContentAlignment.MiddleCenter });
                    var p = library[i].Preset;
                    pictures[i] = new Bitmap(84, 38);
                    using (var g = Graphics.FromImage(pictures[i]))
                    using (var icon = CrosshairShare.Render(p))
                    {
                        g.Clear(Color.FromArgb(20,24,32));
                        int factor = Math.Max(1, Math.Min(6, 36 / icon.Width));
                        int side = icon.Width * factor;
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                        g.DrawImage(icon, new Rectangle((84-side)/2, (38-side)/2, side, side), 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel);
                    }
                    var tile = new Button { Text = p.Name, Image = pictures[i], Left = 51 + i%4*97, Top = top, Width = 94, Height = 70,
                        FlatStyle = FlatStyle.Flat, ImageAlign = ContentAlignment.TopCenter, TextAlign = ContentAlignment.BottomCenter,
                        Padding = new Padding(0,2,0,1), Font = TrackFont("Microsoft YaHei UI", 8.5f, FontStyle.Regular) };
                    tiles[i] = tile;
                    tile.Click += delegate { select(index); };
                    form.Controls.Add(tile);
                }
                ThemeDialog(form); select(0);
                if (form.ShowDialog(this) != DialogResult.OK) return;
                var chosen = library[selected].ForDisplay(levels[scale.SelectedIndex]);
                chosen.OffsetX = overlay.OffsetX; chosen.OffsetY = overlay.OffsetY;
                CreateCrossPreset(chosen);
            }
            finally { foreach (var image in pictures) if (image != null) image.Dispose(); }
        }
    }
}
