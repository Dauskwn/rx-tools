using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

public partial class MainForm
{
    Button advancedCross;

    sealed class OptionalCrossNumber : NumericUpDown
    {
        internal string DefaultLabel = "跟随";
        protected override void UpdateEditText()
        {
            base.UpdateEditText();
            if (Value == Minimum && !string.IsNullOrEmpty(DefaultLabel)) { ChangingText = true; Text = DefaultLabel; }
        }
        internal void ShowDefault() { UpdateEditText(); }
    }

    void EditCrossDetails()
    {
        if (overlay.CustomImage != null) return;
        var current = crossPresets[activeCrossPresetIdx];
        var original = current.Clone();
        var d = original.Details;
        using (var draft = new Overlay())
        using (var form = new Form { Text = "高级准星 · " + current.Name, ClientSize = new Size(600, 390), Font = Font,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, AutoScaleMode = AutoScaleMode.None, ShowInTaskbar = false })
        {
            original.ApplyScalarToOverlay(draft);
            var preview = new CrosshairPreview(draft) { Left = 14, Top = 16, Width = 190, Height = 140 };
            var zoom = new CrosshairPreview(draft) { Left = 14, Top = 162, Width = 190, Height = 162, Magnification = 5 };
            var ok = new Button { Text = "应用", Left = 404, Top = 343, Width = 88, Height = 32, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "取消", Left = 498, Top = 343, Width = 88, Height = 32, DialogResult = DialogResult.Cancel };
            var reset = new Button { Text = "清除高级参数", Left = 14, Top = 343, Width = 130, Height = 32 };
            var hint = new Label { Left = 218, Top = 298, Width = 368, Height = 42 };
            form.Controls.AddRange(new Control[] { preview, zoom, ok, cancel, reset, hint });
            form.AcceptButton = ok; form.CancelButton = cancel;
            Action refresh = delegate { };
            Func<string,int,int,int,bool,NumericUpDown> number = delegate(string title,int x,int y,int value,bool enabled) {
                var label = new Label { Text = title, Left = x, Top = y + 4, Width = 94, Enabled = enabled };
                var input = new OptionalCrossNumber { Left = x + 96, Top = y, Width = 64, Minimum = title == "纵向间距" ? -1 : 0,
                    DefaultLabel = title.Length == 0 ? "默认" : "跟随", Maximum = 100, Value = value, Enabled = enabled };
                input.ShowDefault();
                if (title.Length > 0) form.Controls.Add(label); else label.Dispose();
                form.Controls.Add(input);
                input.ValueChanged += delegate { refresh(); };
                return input;
            };
            Func<string,int,int,bool,TextBox> color = delegate(string title,int y,int rgb,bool enabled) {
                var label = new Label { Text = title, Left = 218, Top = y + 4, Width = 86, Enabled = enabled };
                var box = new TextBox { Left = 314, Top = y, Width = 86, MaxLength = 7, Enabled = enabled,
                    Text = rgb < 0 ? "" : "#" + rgb.ToString("X6") };
                var pick = new Button { Text = "选色", Left = 405, Top = y - 2, Width = 54, Height = 28, Enabled = enabled };
                form.Controls.AddRange(new Control[] { label, box, pick });
                box.TextChanged += delegate { refresh(); };
                pick.Click += delegate {
                    int existing;
                    using (var dialog = new ColorDialog { FullOpen = true, Color = int.TryParse(box.Text.TrimStart('#'), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out existing) ? Color.FromArgb(existing | unchecked((int)0xff000000)) : draft.HairColor })
                        if (dialog.ShowDialog(form) == DialogResult.OK) box.Text = "#" + (dialog.Color.ToArgb() & 0xffffff).ToString("X6");
                };
                return box;
            };
            int style = original.StyleIndex;
            bool arms = style == 0 || style == 1 || style == 5 || style == 8;
            bool ring = style == 7 || style == 8;
            bool dot = original.DotSize > 0 && style != 1 && style != 2 && style != 6;
            Color baseColor = draft.HairColor;
            var main = color("主色 HEX", 18, baseColor.ToArgb() & 0xffffff, true);
            string initial = main.Text;
            var center = color("中心点颜色", 54, d.DotColor - 1, dot);
            var edge = color("描边颜色", 90, d.EdgeColor - 1, original.OutlineWidth > 0);
            var pointOpacity = number("", 422, 54, d.DotOpacity, dot);
            var edgeOpacity = number("", 422, 90, d.EdgeOpacity, original.OutlineWidth > 0);
            form.Controls.Add(new Label { Text = "不透明度 %", Left = 504, Top = 21, Width = 90 });
            var shape = new ThemedComboBox { Left = 314, Top = 127, Width = 146, DropDownStyle = ComboBoxStyle.DropDownList, Enabled = dot };
            shape.Items.AddRange(new object[] { "跟随形状", "方形", "圆形" }); shape.SelectedIndex = d.DotShape;
            form.Controls.AddRange(new Control[] { new Label { Text = "中心点形状", Left = 218, Top = 131, Width = 90, Enabled = dot }, shape });
            shape.SelectedIndexChanged += delegate { refresh(); };
            var directions = new CheckBox[4];
            for (int i = 0; i < 4; i++)
            {
                directions[i] = new CheckBox { Text = "左右上下"[i].ToString(), Left = 219 + i * 86, Top = 166, Width = 70,
                    Checked = (d.HiddenArms & (1 << i)) == 0 && !(style == 5 && i == 2), Enabled = arms && !(style == 5 && i == 2) };
                form.Controls.Add(directions[i]); directions[i].CheckedChanged += delegate { refresh(); };
            }
            var vertical = number("纵向臂长", 218, 203, d.VerticalLength, arms); vertical.Maximum = 40;
            var gap = number("纵向间距", 422, 203, d.VerticalGap - 1, arms && style != 1); gap.Maximum = 30;
            var radius = number("圆环半径", 218, 241, d.Radius, ring); radius.Maximum = 70;
            var width = number("圆环线宽", 422, 241, d.RingWidth, ring); width.Maximum = 6;
            Func<TextBox,int> parse = delegate(TextBox box) {
                string text = box.Text.Trim();
                if (text == "") return 0;
                if (text.StartsWith("#")) text = text.Substring(1);
                int rgb;
                return text.Length == 6 && int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb) ? rgb + 1 : -1;
            };
            refresh = delegate {
                int rgb = parse(main), p = parse(center), e = parse(edge);
                int hidden = 0;
                for (int i = 0; i < 4; i++) if (!directions[i].Checked && directions[i].Enabled) hidden |= 1 << i;
                bool empty = arms && !ring && !dot && (hidden | (style == 5 ? 4 : 0)) == 15;
                ok.Enabled = rgb > 0 && p >= 0 && e >= 0 && !empty;
                hint.Text = empty ? "请至少保留一个方向。" : !ok.Enabled ? "颜色应为六位 HEX，例如 #00FF88。" :
                    "点色留空跟随主色，描边留空使用默认深色。\r\n数值调至最低可恢复默认。不透明度叠加于整体设置。";
                if (!ok.Enabled) return;
                draft.CustomRgb = rgb - 1;
                draft.ColorIndex = string.Equals(main.Text, initial, StringComparison.OrdinalIgnoreCase) ? original.ColorIndex : Overlay.Palette.Length;
                draft.Details = new CrossDetails { DotColor = p, DotOpacity = (int)pointOpacity.Value, DotShape = shape.SelectedIndex,
                    EdgeColor = e, EdgeOpacity = (int)edgeOpacity.Value, VerticalLength = (int)vertical.Value, VerticalGap = (int)gap.Value + 1,
                    HiddenArms = arms ? hidden : d.HiddenArms, Radius = (int)radius.Value, RingWidth = (int)width.Value };
                preview.Invalidate(); zoom.Invalidate();
            };
            reset.Click += delegate {
                main.Text = initial; center.Clear(); edge.Clear(); pointOpacity.Value = edgeOpacity.Value = 0;
                shape.SelectedIndex = 0; gap.Value = -1; vertical.Value = radius.Value = width.Value = 0;
                for (int i = 0; i < 4; i++) directions[i].Checked = !(style == 5 && i == 2);
                d = new CrossDetails(); refresh();
            };
            ThemeDialog(form); refresh();
            if (form.ShowDialog(this) != DialogResult.OK) return;
            if (current != crossPresets[activeCrossPresetIdx] || !original.MatchesOverlay(overlay))
            { toast.ShowText("当前方案已变化，请重新打开高级参数"); return; }
            if (draft.ColorIndex == Overlay.Palette.Length) overlay.CustomRgb = draft.CustomRgb;
            overlay.ColorIndex = draft.ColorIndex; overlay.Details = draft.Details;
            if (SaveCrossEdit()) ApplyCrossValues(current, null);
        }
    }
}
