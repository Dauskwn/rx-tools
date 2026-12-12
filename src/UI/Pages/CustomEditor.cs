using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal sealed class CustomEditor
{
    readonly MainForm hostForm;
    readonly CustomStore cardStore;
    readonly ImageDialog imageDialog;
    readonly Toast toast;
    readonly Action<Control, int, string, string, Action> deleteCloud;

    internal CustomEditor(MainForm hostForm, CustomStore cardStore, ImageDialog imageDialog, Toast toast,
        Action<Control, int, string, string, Action> deleteCloud)
    {
        this.hostForm = hostForm;
        this.cardStore = cardStore;
        this.imageDialog = imageDialog;
        this.toast = toast;
        this.deleteCloud = deleteCloud;
    }

    // 只向卡片页暴露打开操作；编辑器独占选择、待保存状态及控件。
    internal Action<int> Bind(Panel page, Panel pEdit, Font ui, Font mono, Font btnBold, Action back)
    {
        var bBack = new Button();
        bBack.Text = "← 返回卡片页";
        bBack.Font = btnBold;
        bBack.SetBounds(10, 6, 136, 34);
        pEdit.Controls.Add(bBack);

        var tip2 = new Label();
        tip2.Text = "切换条目或返回卡片页时自动保存。按 Ctrl+S 可立即保存。";
        tip2.ForeColor = Color.DimGray;
        tip2.SetBounds(156, 12, 680, 22);
        pEdit.Controls.Add(tip2);

        var gL = new GroupBox();
        gL.Text = "我的列表";
        gL.Font = ui;
        gL.SetBounds(10, 46, 380, pEdit.ClientSize.Height - 56);
        gL.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
        pEdit.Controls.Add(gL);

        var list = new BufferedListBox();
        list.Font = hostForm.TrackFont("Microsoft YaHei UI", 10f, FontStyle.Regular);
        list.BorderStyle = BorderStyle.FixedSingle;
        list.IntegralHeight = false;
        list.SetBounds(12, 24, 356, 200);
        gL.Controls.Add(list);

        var bAdd = new Button(); bAdd.Text = "＋文本";
        var bAddImgInEdit = new Button(); bAddImgInEdit.Text = "＋图片";
        bAdd.Font = bAddImgInEdit.Font = hostForm.TrackFont("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
        bAddImgInEdit.BackColor = Color.FromArgb(232, 242, 255);
        bAddImgInEdit.ForeColor = Color.FromArgb(20, 66, 136);
        var bDel = new Button(); bDel.Text = "删除";
        var bUp = new Button(); bUp.Text = "上移";
        var bDown = new Button(); bDown.Text = "下移";
        gL.Controls.Add(bAdd); gL.Controls.Add(bAddImgInEdit); gL.Controls.Add(bDel); gL.Controls.Add(bUp); gL.Controls.Add(bDown);

        var gR = new GroupBox();
        gR.Text = "编辑选中条目";
        gR.Font = ui;
        gR.SetBounds(400, 46, pEdit.ClientSize.Width - 410, pEdit.ClientSize.Height - 56);
        gR.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        pEdit.Controls.Add(gR);

        var lTitle = new Label(); lTitle.Text = "卡片标题"; lTitle.SetBounds(12, 26, 200, 22);
        var tTitle = new TextBox(); tTitle.Font = ui; tTitle.SetBounds(12, 50, gR.ClientSize.Width - 24, 26);
        tTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        var lText = new Label(); lText.Text = "内容（点击卡片实际复制的文本）："; lText.SetBounds(12, 86, 280, 22);
        var tText = new TextBox(); tText.Font = mono; tText.Multiline = true;
        tText.ScrollBars = ScrollBars.Vertical;
        tText.SetBounds(12, 110, 400, 200);

        var bSave = new Button(); bSave.Text = "保存修改 (Ctrl+S)";
        bSave.BackColor = Color.FromArgb(228, 242, 255);
        bSave.ForeColor = Color.FromArgb(24, 64, 128);
        bSave.FlatStyle = FlatStyle.Flat;
        bSave.FlatAppearance.BorderColor = Color.FromArgb(165, 198, 238);
        var bCopy = new Button(); bCopy.Text = "复制内容";
        var bEditImgRow = new Button(); bEditImgRow.Text = "编辑图片…";
        bEditImgRow.Visible = false;
        var lblPos = new Label(); lblPos.ForeColor = Color.Gray;
        gR.Controls.Add(lTitle); gR.Controls.Add(tTitle); gR.Controls.Add(lText);
        gR.Controls.Add(tText); gR.Controls.Add(bSave); gR.Controls.Add(bCopy); gR.Controls.Add(bEditImgRow); gR.Controls.Add(lblPos);

        // 统一排版：pEdit 在首次显示前 ClientSize 不可靠，
        // 之前用构造期高度算按钮位置，结果按钮被列表面板挡在底下
        Action layoutEdit = delegate
        {
            int sw = pEdit.ClientSize.Width, sh = pEdit.ClientSize.Height;
            if (sw <= 0 || sh <= 0) return;

            tip2.Width = Math.Max(0, sw - 166);
            int leftWidth = Math.Min(380, Math.Max(300, sw - 440));
            gL.SetBounds(10, 46, leftWidth, Math.Max(140, sh - 56));
            gR.SetBounds(leftWidth + 20, 46, Math.Max(240, sw - leftWidth - 30), Math.Max(140, sh - 56));

            int lh = Math.Max(60, gL.ClientSize.Height - 78);
            list.SetBounds(12, 24, Math.Max(80, gL.ClientSize.Width - 24), lh);

            int by = Math.Max(24 + lh + 8, gL.ClientSize.Height - 40);
            int pitch = (leftWidth - 20) / 5;
            bAdd.SetBounds(12, by, pitch - 4, 30);
            bAddImgInEdit.SetBounds(12 + pitch, by, pitch - 4, 30);
            bDel.SetBounds(12 + pitch * 2, by, pitch - 4, 30);
            bUp.SetBounds(12 + pitch * 3, by, pitch - 4, 30);
            bDown.SetBounds(12 + pitch * 4, by, pitch - 4, 30);

            tTitle.Width = Math.Max(80, gR.ClientSize.Width - 24);
            int th = Math.Max(60, gR.ClientSize.Height - 166);
            tText.SetBounds(12, 110, Math.Max(80, gR.ClientSize.Width - 24), th);

            int ry = Math.Max(110 + th + 8, gR.ClientSize.Height - 44);
            bSave.SetBounds(12, ry, 146, 32);
            bCopy.SetBounds(168, ry, 110, 32);
            bEditImgRow.SetBounds(286, ry, 106, 32);
            lblPos.SetBounds(gR.Width - 120, 24, 108, 22);
        };
        pEdit.Resize += delegate { layoutEdit(); };
        gL.Resize += delegate { layoutEdit(); };
        gR.Resize += delegate { layoutEdit(); };
        pEdit.HandleCreated += delegate { try { hostForm.BeginInvoke((MethodInvoker)delegate { layoutEdit(); }); } catch { } };

        int currentEditIdx = -1;
        bool suppressLoad = false;
        bool editingImageRow = false;

        Func<string, string> formatListRowPrefix = delegate(string body)
        {
            int ik;
            string isrc;
            if (!CustomBody.ParseCustomBody(body, out ik, out isrc)) return "";
            if (ik == 1) return ImageService.IsGifSource(isrc) ? "[本地 GIF] " : "[本地图片] ";
            return ImageService.IsGifSource(isrc) ? "[动图链] " : "[图片链] ";
        };

        Func<int, bool, bool> saveEditAt = delegate(int idx, bool syncTitleBox)
        {
            if (idx < 0 || idx >= cardStore.Count) return true;
            CustomEntry old = cardStore[idx];
            string title = tTitle.Text.Trim();
            string body = editingImageRow ? old.Body : tText.Text;
            if (title.Length == 0)
            {
                title = old.Title;
                if (syncTitleBox) tTitle.Text = title;
            }
            if (old.Title == title && old.Body == body) return true;
            if (!cardStore.Update(idx, title, body))
            {
                toast.ShowText("保存失败，请检查目录权限");
                return false;
            }
            if (idx < list.Items.Count)
            {
                suppressLoad = true;
                list.Items[idx] = formatListRowPrefix(body) + title;
                suppressLoad = false;
            }
            return true;
        };

        Func<bool> commitPendingEdit = delegate { return saveEditAt(currentEditIdx, true); };

        Action<int> loadInto = delegate(int i)
        {
            suppressLoad = true;
            currentEditIdx = i;
            if (i < 0 || i >= cardStore.Count)
            {
                editingImageRow = false;
                tTitle.Text = ""; tText.Text = ""; lblPos.Text = "";
                tTitle.Enabled = false; tText.Enabled = false; bSave.Enabled = false;
                tText.ReadOnly = false; bEditImgRow.Visible = false;
                suppressLoad = false;
                layoutEdit();
                return;
            }
            tTitle.Enabled = true; tText.Enabled = true; bSave.Enabled = true;
            tTitle.Text = cardStore[i].Title;
            int ik;
            string isrc;
            if (CustomBody.ParseCustomBody(cardStore[i].Body, out ik, out isrc))
            {
                editingImageRow = true;
                tText.ReadOnly = true;
                bEditImgRow.Visible = true;
                lText.Text = "图片信息（请点下方“编辑图片…”修改）：";
                tText.Text = (ik == 1)
                    ? ("类型：本地" + (ImageService.IsGifSource(isrc) ? " GIF 动图" : "图片") + "\r\n路径：" + isrc)
                    : ("类型：图床直链" + (ImageService.IsGifSource(isrc) ? " (GIF)" : "") + "\r\nURL：" + isrc
                        + (!string.IsNullOrEmpty(CustomBody.ExtractCustomDeleteToken(cardStore[i].Body)) ? "\r\n云端权限：支持删除时同步销毁云端原图并退还配额" : ""));
            }
            else
            {
                editingImageRow = false;
                tText.ReadOnly = false;
                bEditImgRow.Visible = false;
                lText.Text = "点击卡片时复制的文本";
                tText.Text = cardStore[i].Body;
            }
            lblPos.Text = "第 " + (i + 1) + " / " + cardStore.Count + " 条";
            suppressLoad = false;
            layoutEdit();
        };

        Action rebuildList = delegate
        {
            suppressLoad = true;
            list.BeginUpdate();
            list.Items.Clear();
            for (int i = 0; i < cardStore.Count; i++)
            {
                list.Items.Add(formatListRowPrefix(cardStore[i].Body) + cardStore[i].Title);
            }
            list.EndUpdate();
            suppressLoad = false;
            if (list.Items.Count > 0)
            {
                list.SelectedIndex = 0;
                loadInto(0);
            }
            else loadInto(-1);
        };

        list.SelectedIndexChanged += delegate
        {
            if (suppressLoad) return;
            if (currentEditIdx >= 0 && currentEditIdx != list.SelectedIndex && !saveEditAt(currentEditIdx, false))
            {
                suppressLoad = true;
                list.SelectedIndex = currentEditIdx;
                suppressLoad = false;
                return;
            }
            loadInto(list.SelectedIndex);
        };

        bAdd.Click += delegate
        {
            if (!commitPendingEdit()) return;
            if (!cardStore.Append("新条目 " + (cardStore.Count + 1), "")) { toast.ShowText("保存失败，请检查目录权限"); return; }
            rebuildList();
            list.SelectedIndex = list.Items.Count - 1;
            tTitle.Focus();
            tTitle.SelectAll();
            hostForm.UpdateNavBadges();
        };

        bAddImgInEdit.Click += delegate
        {
            if (!commitPendingEdit()) return;
            string nt, nb;
            if (imageDialog.ShowCustomImageDialog("", "", "", false, out nt, out nb))
            {
                if (!cardStore.Append(nt, nb)) { toast.ShowText("保存失败，请检查目录权限"); return; }
                rebuildList();
                list.SelectedIndex = list.Items.Count - 1;
                hostForm.UpdateNavBadges();
                if (toast != null) toast.ShowText("已添加图片卡片：" + nt);
            }
        };

        bDel.Click += delegate
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= cardStore.Count) return;
            string dTitle = cardStore[i].Title;
            string dBody = cardStore[i].Body;
            int dk;
            string dsrc;
            string delTok = CustomBody.ExtractCustomDeleteToken(dBody);
            bool syncCloud = false;
            if (CustomBody.ParseCustomBody(dBody, out dk, out dsrc) && dk == 2 && !string.IsNullOrEmpty(delTok))
            {
                DialogResult dr = MessageBox.Show(
                    hostForm,
                    "条目“" + dTitle + "”有云端原图，要一并销毁并退还配额吗？\r\n\r\n"
                    + "选“是”同步销毁云端原图，选“否”仅删本地卡片。",
                    "删除云端图片",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button3);
                if (dr == DialogResult.Cancel) return;
                syncCloud = (dr == DialogResult.Yes);
            }
            else if (MessageBox.Show(hostForm, "确定删除卡片「" + dTitle + "」？", "删除卡片",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            Action afterDelete = delegate
            {
                currentEditIdx = -1;
                rebuildList();
                if (list.Items.Count > 0) list.SelectedIndex = Math.Min(i, list.Items.Count - 1);
            };
            if (syncCloud) deleteCloud(page, i, dsrc, delTok, afterDelete);
            else if (cardStore.RemoveAt(i)) { afterDelete(); hostForm.UpdateNavBadges(); }
            else toast.ShowText("未能保存删除操作，卡片已保留");

        };

        Action<int> move = delegate(int dir)
        {
            if (!commitPendingEdit()) return;
            int i = list.SelectedIndex;
            int j = i + dir;
            if (i < 0 || j < 0 || j >= cardStore.Count) return;
            if (!cardStore.Swap(i, j)) { toast.ShowText("保存失败，请检查目录权限"); return; }
            currentEditIdx = -1;
            rebuildList();
            list.SelectedIndex = j;
        };
        bUp.Click += delegate { move(-1); };
        bDown.Click += delegate { move(1); };

        Action doSaveCurrent = delegate
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= cardStore.Count) return;
            string name = tTitle.Text.Trim();
            if (name.Length == 0) { toast.ShowText("名称不能为空"); return; }
            if (!cardStore.Update(i, name, editingImageRow ? cardStore[i].Body : tText.Text)) { toast.ShowText("保存失败，请检查目录权限"); return; }
            int keep = i;
            currentEditIdx = -1;
            rebuildList();
            list.SelectedIndex = keep;
            toast.ShowText("已保存：" + name);
        };

        bSave.Click += delegate { doSaveCurrent(); };

        bEditImgRow.Click += delegate
        {
            int i = list.SelectedIndex;
            if (i < 0 || i >= cardStore.Count) return;
            string nt, nb;
            if (imageDialog.ShowCustomImageDialog(tTitle.Text.Trim(), cardStore[i].Body, out nt, out nb))
            {
                if (!cardStore.Update(i, nt, nb)) { toast.ShowText("保存失败，请检查目录权限"); return; }
                currentEditIdx = -1;
                rebuildList();
                list.SelectedIndex = i;
                toast.ShowText("已保存图片卡片：" + nt);
            }
        };

        KeyEventHandler ctrlSHandler = delegate(object s, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.S)
            {
                doSaveCurrent();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        tTitle.KeyDown += ctrlSHandler;
        tText.KeyDown += ctrlSHandler;

        bCopy.Click += delegate
        {
            int i = list.SelectedIndex;
            if (editingImageRow && i >= 0 && i < cardStore.Count)
                hostForm.CopyCustomEntry(cardStore[i].Title, cardStore[i].Body, false);
            else
                hostForm.CopyToClipboard(tTitle.Text, tText.Text);
        };

        bBack.Click += delegate { if (commitPendingEdit()) back(); };
        return delegate(int index)
        {
            pEdit.Visible = true;
            layoutEdit();
            rebuildList();
            if (index >= 0 && index < list.Items.Count)
            {
                list.SelectedIndex = index;
                tText.Focus();
            }
        };
    }
}
