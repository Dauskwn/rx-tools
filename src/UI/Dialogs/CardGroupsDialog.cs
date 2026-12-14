using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

internal static class CardGroupsDialog
{
    internal static bool Show(MainForm owner, CustomStore store, string currentGroup)
    {
        using (var dlg = new Form {
            Text = "批量移动卡片", Font = owner.Font, AutoScaleMode = AutoScaleMode.None,
            ClientSize = new Size(550, 444), StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, ShowInTaskbar = false,
            MinimizeBox = false, MaximizeBox = false })
        {
            var source = new ThemedComboBox { Left = 16, Top = 16, Width = 184, DropDownStyle = ComboBoxStyle.DropDownList };
            var search = new TextBox { Left = 278, Top = 16, Width = 256 };
            var cards = new CheckedListBox { Left = 16, Top = 54, Width = 518, Height = 222,
                CheckOnClick = true, IntegralHeight = false, HorizontalScrollbar = true };
            var count = new Label { Left = 16, Top = 290, AutoSize = true };
            var all = new Button { Text = "全选当前结果", Left = 308, Top = 284, Width = 116, Height = 30 };
            var clear = new Button { Text = "清空勾选", Left = 432, Top = 284, Width = 102, Height = 30 };
            var target = new ComboBox { Left = 92, Top = 350, Width = 442, DropDownStyle = ComboBoxStyle.DropDown };
            var save = new Button { Text = "确认移动", Left = 320, Top = 396, Width = 110, Height = 32 };
            var cancel = new Button { Text = "取消", Left = 438, Top = 396, Width = 96, Height = 32, DialogResult = DialogResult.Cancel };
            dlg.Controls.AddRange(new Control[] { source,
                new Label { Text = "搜标题", Left = 214, Top = 20, AutoSize = true }, search, cards,
                count, all, clear,
                new Label { Text = "选择已有分组或输入新名称（最多 32 个字符），选择「未分组」可移出分组。", Left = 16, Top = 322, AutoSize = true },
                new Label { Text = "移动到", Left = 16, Top = 354, AutoSize = true }, target, save, cancel });
            dlg.CancelButton = cancel;

            var names = new SortedSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < store.Count; i++)
                if (store[i].Group.Length > 0) names.Add(store[i].Group);
            source.Items.Add("全部分组");
            source.Items.Add("未分组");
            target.Items.Add("未分组");
            foreach (string name in names)
            {
                source.Items.Add(name);
                if (name != "全部分组" && name != "未分组") target.Items.Add(name);
            }
            source.SelectedIndex = currentGroup == null ? 0 : currentGroup == "" ? 1 :
                Math.Max(0, source.Items.IndexOf(currentGroup));

            // 筛选只改变可见行，勾选始终按卡片 ID 保留。
            var selected = new HashSet<string>(StringComparer.Ordinal);
            var visible = new List<string>();
            bool rebuilding = false;
            Action update = delegate
            {
                count.Text = "当前结果 " + visible.Count + " 张    共勾选 " + selected.Count + " 张";
                all.Enabled = visible.Count > 0;
                clear.Enabled = selected.Count > 0;
                save.Enabled = selected.Count > 0 && target.Text.Trim().Length > 0;
            };
            Action filter = delegate
            {
                string group = source.SelectedIndex == 0 ? null : source.SelectedIndex == 1 ? "" : source.Text;
                string keyword = search.Text.Trim();
                rebuilding = true;
                cards.BeginUpdate();
                try
                {
                    cards.Items.Clear();
                    visible.Clear();
                    for (int i = 0; i < store.Count; i++)
                    {
                        CustomEntry item = store[i];
                        if (group != null && item.Group != group) continue;
                        if (item.Title.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        visible.Add(item.Id);
                        cards.Items.Add("【" + (item.Group == "" ? "未分组" : item.Group) + "】 " + item.Title,
                            selected.Contains(item.Id));
                    }
                }
                finally { cards.EndUpdate(); rebuilding = false; }
                update();
            };
            cards.ItemCheck += delegate(object sender, ItemCheckEventArgs e)
            {
                if (rebuilding) return;
                if (e.NewValue == CheckState.Checked) selected.Add(visible[e.Index]);
                else selected.Remove(visible[e.Index]);
                update();
            };
            source.SelectedIndexChanged += delegate { filter(); };
            search.TextChanged += delegate { filter(); };
            all.Click += delegate { selected.UnionWith(visible); filter(); };
            clear.Click += delegate { selected.Clear(); filter(); };
            target.TextChanged += delegate { update(); };
            save.Click += delegate
            {
                string group = target.Text.Trim();
                if (target.SelectedIndex == 0 && group == "未分组") group = "";
                else if (group.Length == 0 || group.Length > 32 || group == "全部分组" || group == "未分组" ||
                    group.IndexOfAny(new char[] { '\t', '\r', '\n' }) >= 0)
                {
                    MessageBox.Show(dlg, "请输入 1 至 32 个字符，不能使用「全部分组」或「未分组」作为新名称。",
                        dlg.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    target.Focus();
                    return;
                }
                if (!store.AssignGroup(new List<string>(selected), group))
                {
                    MessageBox.Show(dlg, "分组保存失败，请检查目录写入权限后重试。", dlg.Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                dlg.DialogResult = DialogResult.OK;
            };
            filter();
            owner.ThemeDialog(dlg);
            target.BackColor = search.BackColor;
            target.ForeColor = search.ForeColor;
            return dlg.ShowDialog(owner) == DialogResult.OK;
        }
    }
}
