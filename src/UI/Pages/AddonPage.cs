using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Pack = AddonLibrary.Pack;

public partial class MainForm
{
    sealed partial class AddonPage
    {
        readonly MainForm owner;
        readonly Panel host;
        readonly ComboBox plans=Combo("美化方案"), category=Combo("分类");
        readonly TextBox query=new TextBox { AccessibleName="搜索美化包库" }, filter=new TextBox { AccessibleName="搜索当前方案" };
        readonly PackList library=ListBox(false), selection=ListBox(true);
        readonly RxSegmentedControl tabs=new RxSegmentedControl { Items=new[]{"美化包库","当前方案"} };
        readonly Label leftTitle=LabelFor("美化包库"), rightTitle=LabelFor("当前方案"), status=LabelFor(""), totals=LabelFor("");
        readonly Panel divider=new Panel { Cursor=Cursors.VSplit };
        readonly Button options=ButtonFor("方案 ▾"), import=ButtonFor("导入 ▾"), more=ButtonFor("更多 ▾"), refresh=ButtonFor("刷新");
        readonly Button add=ButtonFor("加入方案"), remove=ButtonFor("移出"), enabled=ButtonFor("批量 ▾"), apply=ButtonFor("应用更改"), undo=ButtonFor("撤销");
        readonly Button details=ButtonFor("详情"), model=ButtonFor("模型预览"), texture=ButtonFor("贴图预览"), audio=ButtonFor("音频试听"), actions=ButtonFor("操作 ▾");
        readonly Button bin=ButtonFor("回收区");
        readonly ToolTip tips;
        string lastImport;
        string game;
        AddonLibrary store;
        AddonLibrary.Plans book;
        AddonPlan draft;
        List<Pack> rows=new List<Pack>();
        readonly Dictionary<string,Pack> managed=new Dictionary<string,Pack>();
        BufferedListView focus;
        bool busy,rendering,compact,statesQueued,inBin;
        int sortColumn;
        bool descending;
        readonly string dragFormat="RX.AddonMove."+Guid.NewGuid().ToString("N");
        BufferedListView dragSource;
        Pack[] dragged;
        float ratio=.52f;
        bool Dirty { get { return draft!=null && !draft.Same(book.Find(draft.Name)); } }

        static Button ButtonFor(string text) { return new ToolActionButton { Text=text }; }
        static Label LabelFor(string text) { return new Label { Text=text,AutoEllipsis=true,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft }; }
        static ComboBox Combo(string name) { return new ThemedComboBox { AccessibleName=name }; }
        // A separate, non-activating window keeps the hint out of ListView's hot-item paint cycle.
        sealed class RowHint : Form
        {
            const TextFormatFlags Format=TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak |
                TextFormatFlags.EndEllipsis | TextFormatFlags.TextBoxControl;
            string content;

            internal RowHint()
            {
                AutoScaleMode=AutoScaleMode.None;
                FormBorderStyle=FormBorderStyle.None;
                StartPosition=FormStartPosition.Manual;
                ShowInTaskbar=false;
                DoubleBuffered=true;
            }

            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    var cp=base.CreateParams;
                    cp.ExStyle|=0x08000000 | 0x80; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                    return cp;
                }
            }

            internal void Present(Control list,Rectangle row,Point mouse,string text)
            {
                var area=Screen.FromPoint(mouse).WorkingArea;
                int above=row.Top-area.Top-5, below=area.Bottom-row.Bottom-5;
                int maxHeight=Math.Max(above,below);
                if (maxHeight<36) return;
                Font=list.Font;
                content=text;
                int maxWidth=Math.Min(480,area.Width-24);
                Size size=TextRenderer.MeasureText(text,Font,new Size(maxWidth-16,Math.Min(maxHeight,220)),Format);
                int w=Math.Min(maxWidth,size.Width+16), h=Math.Min(Math.Min(maxHeight,220),size.Height+12);
                int left=Math.Max(area.Left,Math.Min(area.Right-w,mouse.X+12));
                int top=below>=h ? row.Bottom+5 : row.Top-h-5;
                Bounds=new Rectangle(left,top,w,h);
                Invalidate();
                Show(list.FindForm());
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(ThemePalette.SurfaceAlt);
                using (var border=new Pen(ThemePalette.Border)) e.Graphics.DrawRectangle(border,0,0,Width-1,Height-1);
                TextRenderer.DrawText(e.Graphics,content,Font,new Rectangle(8,6,Width-16,Height-12),ThemePalette.TextPrimary,Format);
            }
        }

        sealed class PackList : BufferedListView
        {
            protected override void OnBackColorChanged(EventArgs e)
            {
                base.OnBackColorChanged(e);
                foreach (ListViewItem row in Items)
                    if (row.SubItems.Count>1 && IsPending(row.SubItems[1].Text)) HighlightPending(row.SubItems[1]);
            }

            internal event Action<Pack> MoveRow;
            readonly System.Windows.Forms.Timer hoverDelay=new System.Windows.Forms.Timer { Interval=500 };
            RowHint rowTip;
            ListViewItem hoverRow;

            internal PackList()
            {
                hoverDelay.Tick+=ShowRowTip;
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                // ShowItemToolTips=false still allows the native control to unfold clipped labels.
                const int LVM_GETTOOLTIPS=0x104E, TTM_ACTIVATE=0x0401;
                IntPtr nativeTip=Native.SendMessage(Handle,LVM_GETTOOLTIPS,IntPtr.Zero,IntPtr.Zero);
                if (nativeTip!=IntPtr.Zero) Native.SendMessage(nativeTip,TTM_ACTIVATE,IntPtr.Zero,IntPtr.Zero);
            }

            void HideTip()
            {
                hoverDelay.Stop();
                if (rowTip!=null && !rowTip.IsDisposed && rowTip.Visible) rowTip.Hide();
            }

            internal void ClearRowTip()
            {
                HideTip();
                hoverRow=null;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                var row=e.Button==MouseButtons.None ? GetItemAt(e.X,e.Y) : null;
                if (row==hoverRow) return;
                ClearRowTip();
                if (row==null) return;
                hoverRow=row;
                hoverDelay.Interval=500;
                hoverDelay.Start();
            }

            void ShowRowTip(object sender,EventArgs args)
            {
                if (rowTip!=null && rowTip.Visible) { HideTip(); return; }
                hoverDelay.Stop();
                if (!Visible || !Enabled || MouseButtons!=MouseButtons.None || Form.ActiveForm!=FindForm()) { ClearRowTip(); return; }
                ShowTipAt(PointToClient(MousePosition));
            }

            void ShowTipAt(Point mouse)
            {
                var row=hoverRow;
                if (row==null || (rowTip!=null && rowTip.Visible)) return;
                if (!ClientRectangle.Contains(mouse) || GetItemAt(mouse.X,mouse.Y)!=row || String.IsNullOrEmpty(row.ToolTipText)) { hoverRow=null; return; }
                if (rowTip==null || rowTip.IsDisposed) rowTip=new RowHint();
                rowTip.Present(this,RectangleToScreen(row.Bounds),PointToScreen(mouse),row.ToolTipText);
                hoverDelay.Interval=6000;
                hoverDelay.Start();
            }

            protected override void OnMouseLeave(EventArgs e) { ClearRowTip(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e) { ClearRowTip(); base.OnMouseDown(e); }
            protected override void OnHandleDestroyed(EventArgs e)
            {
                if (!Disposing && !IsDisposed) ClearRowTip();
                base.OnHandleDestroyed(e);
            }
            protected override void OnVisibleChanged(EventArgs e) { if (!Visible && !Disposing && !IsDisposed) ClearRowTip(); base.OnVisibleChanged(e); }
            protected override void OnEnabledChanged(EventArgs e) { if (!Enabled) ClearRowTip(); base.OnEnabledChanged(e); }
            protected override void Dispose(bool disposing)
            {
                if (disposing && !IsDisposed) { ClearRowTip(); hoverDelay.Dispose(); if (rowTip!=null) rowTip.Dispose(); }
                base.Dispose(disposing);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg==0x020A || m.Msg==0x020E || m.Msg==0x0114 || m.Msg==0x0115 || m.Msg==0x0100) ClearRowTip();
                // WinForms also toggles the checkbox when a label is double-clicked.
                if (m.Msg==0x0203 && MoveRow!=null)
                {
                    var hit=HitTest(new Point(m.LParam.ToInt32()));
                    if (hit.Item!=null && (hit.Location & ListViewHitTestLocations.StateImage)==0)
                        MoveRow((Pack)hit.Item.Tag);
                    return;
                }
                base.WndProc(ref m);
            }
        }

        static PackList ListBox(bool right)
        {
            var list=new PackList { View=View.Details,FullRowSelect=true,HideSelection=false,MultiSelect=true,CheckBoxes=right,
                ShowItemToolTips=false,HeaderStyle=ColumnHeaderStyle.Nonclickable,AccessibleName=right?"当前方案":"美化包库",AllowDrop=true };
            list.Columns.Add("美化包",200); list.Columns.Add(right?"待应用":"状态",74); list.Columns.Add("大小",76,HorizontalAlignment.Right);
            return list;
        }

        internal AddonPage(MainForm owner,Panel host,string gameDirectory=null)
        {
            this.owner=owner; this.host=host; focus=library;
            game=gameDirectory;
            tips=new ToolTip(owner.uiComponents);
            apply.BackColor=Color.FromArgb(224,237,255);
            apply.ForeColor=Color.FromArgb(20,66,136);
            apply.FlatAppearance.BorderColor=Color.FromArgb(96,155,240);
            category.Items.AddRange(new string[]{"全部分类","模型","音频","材质与界面","其他","已收藏","近 7 天导入","GMA 副本","来源异常","组合包"}); category.SelectedIndex=0;
            host.Controls.AddRange(new Control[]{plans,options,import,refresh,more,bin,tabs,leftTitle,rightTitle,query,filter,category,library,selection,
                divider,add,remove,enabled,details,model,texture,audio,actions,totals,status,undo,apply});
            tips.SetToolTip(query,"搜索美化包库"); tips.SetToolTip(filter,"搜索当前方案"); tips.SetToolTip(divider,"拖动调整两栏宽度");
            tips.SetToolTip(remove,"从方案移出所选项，保留本地文件");
            tabs.SetSelectedSilent(0); tabs.SelectedIndexChanged+=delegate { Layout(); Sync(); };
            host.Resize+=delegate { Layout(); };
            host.VisibleChanged+=delegate { if (host.Visible) owner.SafeBeginInvoke(OfferAdoption); };
            owner.Deactivate+=delegate { library.ClearRowTip(); selection.ClearRowTip(); };
            divider.MouseDown+=delegate(object s,MouseEventArgs e) { if (e.Button==MouseButtons.Left) divider.Capture=true; };
            divider.MouseMove+=delegate(object s,MouseEventArgs e) {
                if (divider.Capture && e.Button==MouseButtons.Left) { ratio=(float)(divider.Left+e.X-16)/Math.Max(1,host.Width-44); Layout(false); }
            };
            divider.MouseUp+=delegate { divider.Capture=false; };
            divider.Paint+=delegate(object s,PaintEventArgs e) { using (var pen=new Pen(ThemePalette.Border,2)) e.Graphics.DrawLine(pen,5,6,5,divider.Height-6); };
            query.TextChanged+=delegate { if (!rendering) Render(true,false); };
            filter.TextChanged+=delegate { if (!rendering) Render(false,true); };
            category.SelectedIndexChanged+=delegate { if (!rendering) Render(true,false); };
            library.HeaderStyle=ColumnHeaderStyle.Clickable;
            library.Columns[0].Text="美化包 ↑";
            library.ColumnClick+=delegate(object sender,ColumnClickEventArgs e) {
                if (busy || draft==null) return;
                descending=sortColumn==e.Column ? !descending : e.Column==2;
                sortColumn=e.Column;
                var labels=new[]{"美化包","状态","大小"};
                for (int i=0;i<labels.Length;i++) library.Columns[i].Text=labels[i]+(sortColumn==i ? (descending?" ↓":" ↑") : "");
                var selected=new HashSet<string>(library.SelectedItems.Cast<ListViewItem>().Select(it=>((Pack)it.Tag).Id));
                rendering=true;
                library.BeginUpdate();
                try
                {
                    var ordered=SortLibrary(library.Items.Cast<ListViewItem>().Select(it=>(Pack)it.Tag));
                    var items=library.Items.Cast<ListViewItem>().ToDictionary(it=>((Pack)it.Tag).Id);
                    var sorted=ordered.Select(p=>items[p.Id]).ToArray();
                    library.Items.Clear();
                    library.Items.AddRange(sorted);
                    foreach (string id in selected) items[id].Selected=true;
                }
                finally { library.EndUpdate(); rendering=false; }
                if (library.SelectedItems.Count>0) library.SelectedItems[0].EnsureVisible();
                Sync();
            };
            plans.SelectionChangeCommitted+=delegate {
                if (busy || book==null || plans.SelectedItem==null) return;
                string name=((PlanChoice)plans.SelectedItem).Name;
                if (!Discard()) { FillPlans(); return; }
                Pick(name);
            };
            bin.Click+=delegate {
                if (!busy && !rendering && Discard()) LoadView(!inBin,null,null,null);
            };
            foreach (var list in new[]{library,selection})
            {
                list.Enter+=delegate { focus=list; Sync(); };
                list.SelectedIndexChanged+=delegate { if (!rendering) { focus=list; Sync(); } };
                list.MoveRow+=delegate(Pack pack) {
                    if (busy || rendering || draft==null) return;
                    if (inBin) { owner.ShowAddonDetails(store,pack); return; }
                    Transfer(list,new[]{pack});
                };
                list.ItemDrag+=delegate(object s,ItemDragEventArgs e) {
                    if (busy || inBin || e.Button!=MouseButtons.Left || list.SelectedItems.Count==0) return;
                    dragSource=list;
                    dragged=list.SelectedItems.Cast<ListViewItem>().Select(item=>(Pack)item.Tag).ToArray();
                    try { list.DoDragDrop(new DataObject(dragFormat,"move"),DragDropEffects.Move); }
                    finally { dragSource=null; dragged=null; }
                };
                list.KeyDown+=delegate(object s,KeyEventArgs e) {
                    if (list==selection && e.KeyData==Keys.Delete && !busy && !rendering && !inBin)
                    {
                        e.SuppressKeyPress=true;
                        TransferSelected(selection);
                        return;
                    }
                    if (e.Control && e.KeyCode==Keys.A && !busy && !rendering)
                    {
                        rendering=true; list.BeginUpdate();
                        try { foreach (ListViewItem item in list.Items) item.Selected=true; }
                        finally { list.EndUpdate(); rendering=false; }
                        focus=list; Sync(); e.SuppressKeyPress=true;
                    }
                };
                list.MouseUp+=delegate(object s,MouseEventArgs e) {
                    if (busy || e.Button!=MouseButtons.Right) return;
                    var hit=list.GetItemAt(e.X,e.Y);
                    if (hit==null) return;
                    focus=list;
                    if (!hit.Selected) { list.SelectedItems.Clear(); hit.Selected=true; }
                    Sync(); ResourceMenu(list,e.Location,(Pack)hit.Tag);
                };
                list.DragEnter+=DragEnter; list.DragDrop+=Drop;
            }
            host.AllowDrop=true; host.DragEnter+=DragEnter; host.DragDrop+=Drop;
            selection.ItemCheck+=delegate(object s,ItemCheckEventArgs e) {
                if (busy) { e.NewValue=e.CurrentValue; return; }
                if (rendering || draft==null || e.NewValue!=CheckState.Checked || e.Index<0 || e.Index>=selection.Items.Count) return;
                var p=selection.Items[e.Index].Tag as Pack;
                if (p==null || draft.Enabled.Contains(p.Id)) return;
                if (p.Managed && !p.Related.Any(other=>draft.Includes(other) && p.Clashes.ContainsKey(other.Id))) return;
                // Let the native checkbox finish before showing a modal window or changing rows.
                e.NewValue=e.CurrentValue;
                var original=draft;
                owner.SafeBeginInvoke(delegate {
                    if (!host.IsDisposed && host.Visible && !busy && !inBin && original==draft) StageEnable(new[]{p});
                });
            };
            selection.ItemChecked+=delegate(object s,ItemCheckedEventArgs e) {
                if (busy || rendering || draft==null || e.Item.Tag==null) return;
                var p=(Pack)e.Item.Tag;
                draft.Set(p.Id,e.Item.Checked);
                if (statesQueued) return;
                statesQueued=true;
                owner.SafeBeginInvoke(delegate { statesQueued=false; if (!host.IsDisposed && !busy) RefreshStates(); });
            };
            add.Click+=delegate { TransferSelected(library); };
            remove.Click+=delegate { TransferSelected(selection); };
            enabled.Click+=delegate { BatchMenu(); };
            apply.Click+=delegate { Apply(); };
            undo.Click+=delegate { Pick(book.Active); };
            options.Click+=delegate { PlanMenu(); };
            refresh.Click+=delegate { if (Discard()) Reload(null,null); };
            import.Click+=delegate {
                var menu=new ContextMenuStrip();
                menu.Items.Add("美化包文件…",null,delegate { Import(false); });
                menu.Items.Add("文件夹…",null,delegate { Import(true); });
                menu.Items.Add("创意工坊 · 本地文件…",null,delegate { BrowseWorkshop(); });
                menu.Items.Add("最近导入报告…",null,delegate { ShowImportReport(); }).Enabled=lastImport!=null;
                Popup(import,menu,new Point(0,import.Height));
            };
            more.Click+=delegate { MoreMenu(); };
            actions.Click+=delegate { ResourceMenu(actions,new Point(0,actions.Height),One()); };
            details.Click+=delegate { var p=One(); if (p!=null) owner.ShowAddonDetails(store,p); };
            model.Click+=delegate { var p=One(); if (p!=null) owner.ShowAddonModel(owner,p,new AddonModel(p,CancellationToken.None).Models); };
            texture.Click+=delegate { var p=One(); if (p!=null) owner.ShowAddonTextures(owner,p); };
            audio.Click+=delegate { var p=One(); if (p!=null) owner.ShowAddonAudio(owner,p,AddonAudio.Tracks(p)); };
            owner.FormClosing+=delegate(object s,FormClosingEventArgs e) {
                if (e.Cancel || e.CloseReason!=CloseReason.UserClosing) return;
                if (busy) { e.Cancel=true; owner.toast.ShowText("美化包处理完毕后再退出"); }
                else if (!Discard()) e.Cancel=true;
            };
            Layout(); Reload(null,null);
        }

        void Layout(bool sync=true)
        {
            int w=Math.Max(680,host.ClientSize.Width),h=Math.Max(340,host.ClientSize.Height);
            compact=w<794;
            bool left=inBin || !compact || tabs.SelectedIndex==0, right=!inBin && (!compact || tabs.SelectedIndex==1);
            int lw=left && right ? Math.Max(354,Math.Min(w-398,(int)((w-44)*ratio))) : w-32;
            int rx=left && right ? lw+28 : 16, rw=w-rx-16;
            plans.SetBounds(16,12,Math.Min(290,w-472),28); options.SetBounds(plans.Right+6,10,78,30);
            import.SetBounds(w-362,10,88,30); refresh.SetBounds(w-268,10,66,30); more.SetBounds(w-196,10,78,30); bin.SetBounds(w-112,10,96,30);
            tabs.Visible=compact && !inBin; tabs.SetBounds(16,48,208,30);
            leftTitle.Visible=left && (!compact || inBin); rightTitle.Visible=right && !compact;
            leftTitle.SetBounds(16,48,lw,28); rightTitle.SetBounds(rx,48,rw,28);
            query.Visible=category.Visible=library.Visible=left;
            filter.Visible=selection.Visible=right;
            add.Visible=left && !inBin; remove.Visible=enabled.Visible=right;
            int y=compact && !inBin?48:80, top=y+34;
            int start=compact && !inBin ? 234 : 16;
            query.SetBounds(start,y+2,lw+16-start-(inBin?114:206),26);
            category.SetBounds(query.Right+6,y+2,108,26); add.SetBounds(16+lw-86,y,86,29);
            int fs=compact && !inBin ? 234 : rx;
            filter.SetBounds(fs,y+2,w-16-fs-152,26); enabled.SetBounds(w-162,y,74,29); remove.SetBounds(w-82,y,66,29);
            library.SetBounds(16,top,lw,h-top-98); selection.SetBounds(rx,top,rw,h-top-98);
            divider.Visible=left && right; divider.SetBounds(lw+16,48,12,h-146);
            foreach (var box in new[]{library,selection})
                if (box.Columns[0].Width!=Math.Max(118,box.Width-176)) box.Columns[0].Width=Math.Max(118,box.Width-176);
            if (!right && focus==selection) focus=library; else if (!left && focus==library) focus=selection;
            model.SetBounds(16,h-90,88,30); texture.SetBounds(110,h-90,88,30); audio.SetBounds(204,h-90,88,30);
            details.SetBounds(298,h-90,64,30); actions.SetBounds(368,h-90,76,30); totals.SetBounds(454,h-90,w-470,30);
            status.SetBounds(16,h-50,w-228,40); undo.SetBounds(w-202,h-46,74,32); apply.SetBounds(w-122,h-46,106,32);
            totals.TextAlign=ContentAlignment.MiddleRight;
            if (sync) Sync();
        }

        static string SizeOf(long bytes)
        {
            return bytes>=1073741824 ? (bytes/1073741824.0).ToString("0.##")+" GB" : bytes>=1048576 ? (bytes/1048576.0).ToString("0.#")+" MB" : Math.Ceiling(bytes/1024.0)+" KB";
        }
        Pack One() { return focus.SelectedItems.Count==1 ? (Pack)focus.SelectedItems[0].Tag : null; }
        bool Confirm(string text) { return MessageBox.Show(owner,text,"美化管理",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes; }
        bool Discard() { return !Dirty || Confirm("放弃「"+draft.Name+"」尚未应用的编辑？"); }
        void Warn(string text) { MessageBox.Show(owner,text,"美化管理",MessageBoxButtons.OK,MessageBoxIcon.Information); }

        void Sync()
        {
            bool ready=!busy && book!=null, editing=ready && !inBin;
            var p=One();
            plans.Enabled=options.Enabled=import.Enabled=editing; refresh.Enabled=more.Enabled=!busy;
            bin.Enabled=ready || (inBin && !busy); query.Enabled=filter.Enabled=category.Enabled=tabs.Enabled=!busy;
            // Disabling a native ListView paints the empty area with the system face color.
            // Keep the current snapshot visible; editing and checkbox changes are gated by busy.
            library.UseWaitCursor=selection.UseWaitCursor=busy;
            model.Enabled=ready && p!=null && p.HasModel;
            audio.Enabled=ready && p!=null && AddonAudio.Tracks(p).Count>0;
            texture.Enabled=ready && p!=null && AddonTextures.HasImages(p);
            details.Enabled=ready && p!=null && p.Dir!=null;
            bool batch=focus.SelectedItems.Count>1;
            actions.Enabled=details.Enabled || (ready && (batch || (focus==selection && p!=null)));
            actions.Text=batch?"批量 ▾":"操作 ▾";
            add.Enabled=editing && library.SelectedItems.Count>0;
            remove.Enabled=editing && selection.SelectedItems.Count>0;
            enabled.Enabled=editing && selection.Items.Count>0;
            undo.Enabled=editing && (Dirty || draft.Name!=book.Active);
            apply.Enabled=editing && (undo.Enabled || draft.Pending(rows).Any());
        }

        static void UpdateRows(BufferedListView list,List<Pack> desired,AddonPlan plan)
        {
            string top=list.TopItem==null ? null : ((Pack)list.TopItem.Tag).Id;
            var keep=new HashSet<string>(desired.Select(p=>p.Id));
            for (int i=list.Items.Count-1;i>=0;i--)
                if (!keep.Contains(((Pack)list.Items[i].Tag).Id)) list.Items.RemoveAt(i);
            for (int i=0;i<desired.Count;i++)
            {
                var p=desired[i];
                var item=i<list.Items.Count ? list.Items[i] : null;
                if (item==null || ((Pack)item.Tag).Id!=p.Id)
                {
                    int oldIndex=-1;
                    for (int j=i+1;j<list.Items.Count;j++) if (((Pack)list.Items[j].Tag).Id==p.Id) { oldIndex=j; break; }
                    if (oldIndex>=0) list.Items.RemoveAt(oldIndex);
                    item=new ListViewItem(new[]{p.DisplayName,"",p.Dir==null?"—":SizeOf(p.Bytes)}) { Tag=p,ToolTipText=p.Summary };
                    if (plan!=null) item.Checked=plan.Enabled.Contains(p.Id);
                    list.Items.Insert(i,item);
                }
                else
                {
                    if (item.Text!=p.DisplayName) item.Text=p.DisplayName;
                    if (item.Tag!=p)
                    {
                        item.Tag=p;
                        string size=p.Dir==null?"—":SizeOf(p.Bytes);
                        if (item.SubItems[2].Text!=size) item.SubItems[2].Text=size;
                        item.ToolTipText=p.Summary;
                    }
                    if (plan!=null && item.Checked!=plan.Enabled.Contains(p.Id)) item.Checked=plan.Enabled.Contains(p.Id);
                }
            }
            if (top!=null && list.Visible)
            {
                int index=desired.FindIndex(p=>p.Id==top);
                if (index>=0 && list.TopItem!=list.Items[index]) list.TopItem=list.Items[index];
            }
        }

        static string LibraryState(Pack p)
        {
            return p.Removed?"已卸载":!p.Managed?"未托管":p.Active?"待禁用":"未启用";
        }

        IEnumerable<Pack> SortLibrary(IEnumerable<Pack> available)
        {
            var cmp=StringComparer.CurrentCultureIgnoreCase;
            var ordered=sortColumn==2 ? (descending?available.OrderByDescending(p=>p.Bytes):available.OrderBy(p=>p.Bytes)) :
                sortColumn==1 ? (descending?available.OrderByDescending(LibraryState,cmp):available.OrderBy(LibraryState,cmp)) :
                (descending?available.OrderByDescending(p=>p.Name,cmp):available.OrderBy(p=>p.Name,cmp));
            return ordered.ThenBy(p=>p.Name,cmp);
        }

        void Render(bool left=true,bool right=true)
        {
            if (busy || draft==null) return;
            rendering=true;
            if (left) { library.ClearRowTip(); library.BeginUpdate(); }
            if (right) { selection.ClearRowTip(); selection.BeginUpdate(); }
            try
            {
                if (left)
                {
                    var members=new HashSet<string>(draft.Items);
                    string term=query.Text.Trim();
                    string kind=category.Text;
                    DateTime recent=DateTime.UtcNow.AddDays(-7);
                    var available=rows.Where(p=>(inBin || !p.Managed || !members.Contains(p.Id)) &&
                        (p.Name.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0 || (p.WorkshopId??"").Contains(term)) &&
                        (kind=="全部分类" || (kind=="已收藏"?p.Favorite:kind=="近 7 天导入"?p.Managed && p.Original==null && p.ImportedUtc>=recent:
                         kind=="GMA 副本"?p.WorkshopId!=null:kind=="来源异常"?p.SourceStatus!=null:kind=="组合包"?p.HasRecipe:kind==p.Category)));
                    UpdateRows(library,SortLibrary(available).ToList(),null);
                }
                if (right)
                {
                    var chosen=new List<Pack>();
                    string term=filter.Text.Trim();
                    if (!inBin) foreach (string id in draft.Items)
                    {
                        Pack p;
                        if (!managed.TryGetValue(id,out p)) p=new Pack { Name="缺失 · "+id.Substring(3,8), MissingId=id };
                        if (p.DisplayName.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0 || (p.WorkshopId??"").Contains(term)) chosen.Add(p);
                    }
                    UpdateRows(selection,chosen,draft);
                }
                RefreshStates();
            }
            finally { if (left) library.EndUpdate(); if (right) selection.EndUpdate(); rendering=false; }
        }

        static bool IsPending(string state)
        {
            return state=="待启用" || state=="待禁用";
        }

        static void HighlightPending(ListViewItem.ListViewSubItem cell)
        {
            bool enable=cell.Text=="待启用";
            cell.BackColor=enable ? ThemePalette.HitHighlight : ThemePalette.DangerSoft;
            cell.ForeColor=enable ? ThemePalette.HitHighlightFg :
                (MainForm.IsDark ? Color.FromArgb(255,190,190) : Color.FromArgb(153,27,27));
        }

        static void SetPackState(ListViewItem.ListViewSubItem cell,string state)
        {
            if (cell.Text==state) return;
            bool wasPending=IsPending(cell.Text);
            cell.Text=state;
            if (IsPending(state)) HighlightPending(cell);
            else if (wasPending) { cell.BackColor=Color.Empty; cell.ForeColor=Color.Empty; }
        }

        void RefreshStates()
        {
            if (draft==null) { Sync(); return; }
            foreach (ListViewItem item in library.Items)
            {
                var p=(Pack)item.Tag;
                string state=LibraryState(p);
                SetPackState(item.SubItems[1],state);
            }
            foreach (ListViewItem item in selection.Items)
            {
                var p=(Pack)item.Tag;
                var clashes=p.Related.Where(q=>draft.Includes(q) && p.Clashes.ContainsKey(q.Id)).Select(q=>q.Name).ToArray();
                bool enabledNow=draft.Enabled.Contains(p.Id);
                string state=p.Dir==null?"缺失":enabledNow && clashes.Length!=0?"冲突 "+clashes.Length:
                    enabledNow!=p.Active?(enabledNow?"待启用":"待禁用"):p.Active?"已启用":"已禁用";
                SetPackState(item.SubItems[1],state);
                string tip=p.MissingId!=null?"原包已移出美化库。可从回收区恢复，或右键移出旧编号并重新加入新包。":
                    p.Summary+(clashes.Length>0?"\r\n冲突："+String.Join("、",clashes):"");
                if (state=="待启用") tip="已勾选，尚未启用。请点击右下角的「应用更改」使其生效。\r\n"+tip;
                if (state=="待禁用") tip="已取消勾选，当前仍在启用。请点击右下角的「应用更改」使其生效。\r\n"+tip;
                if (item.ToolTipText!=tip) item.ToolTipText=tip;
            }
            int available=inBin ? rows.Count : rows.Count-draft.Items.Count(managed.ContainsKey);
            leftTitle.Text=(inBin?"回收区":"美化包库")+"  "+library.Items.Count+" / "+available;
            rightTitle.Text="当前方案  "+selection.Items.Count+" / "+draft.Items.Count+"    勾选 "+draft.Enabled.Count;
            totals.Text=(inBin?"可回收 ":"资源占用 ")+SizeOf(rows.Sum(p=>p.Bytes));
            var problems=inBin ? new List<string>() : draft.Problems(rows);
            status.Text=inBin?(rows.Count==0?"回收区为空":"回收区 · "+rows.Count+" 个项目，右键可恢复或彻底删除"):problems.Count>0?problems[0]:PlanStatus();
            int missing=inBin?0:draft.Items.Count(id=>!managed.ContainsKey(id));
            if (missing>0) status.Text="方案中有 "+missing+" 个缺失项，可从回收区恢复，或在右栏「批量」中移出。\r\n重新导入的包需重新加入方案。";
            tips.SetToolTip(status,problems.Count>0 ? String.Join("\r\n",problems.Take(8)) : status.Text);
            Sync();
        }

        string PlanStatus()
        {
            int enable=0, disable=0;
            foreach (var p in draft.Pending(rows))
                if (p.Active) disable++; else enable++;
            if (enable+disable==0 && !Dirty && draft.Name==book.Active)
                return "生效方案："+book.Active+"    已勾选 "+draft.Enabled.Count;

            string name=draft.Name.Length<=16 ? "「"+draft.Name+"」" : "所选方案";
            string title=(Dirty ? name+"有未保存的编辑" : "已载入"+name)+"，尚未应用。";
            if (enable+disable==0) return title+"\r\n点击「应用更改」保存方案，已启用的美化包不变。";
            string changes=enable==0 ? "禁用 "+disable+" 个" : disable==0 ? "启用 "+enable+" 个" :
                "启用 "+enable+" 个、禁用 "+disable+" 个";
            return title+"\r\n点击「应用更改」并确认后，将自动"+changes+"美化包。";
        }

        void Pick(string name)
        {
            rendering=true;
            var plan=book.Find(name) ?? book.Find(book.Active);
            draft=plan.Copy(plan.Name);
            FillPlans(); filter.Clear(); rendering=false; Render();
        }

        void Reload(string[] input,Action<AddonLibrary> edit,AddonLibrary.Mix mix=null)
        {
            LoadView(inBin,input,edit,mix);
        }

        void LoadView(bool removed,string[] input,Action<AddonLibrary> edit,AddonLibrary.Mix mix,Pack[] adoption=null)
        {
            if (busy) return;
            var previous=rows;
            string selected=draft==null?null:draft.Name;
            var keep=(input!=null || mix!=null) && draft!=null ? draft.Copy(draft.Name) : null;
            string revision=book==null?null:book.Revision;
            var expected=book;
            busy=true; Sync();
            status.Text=adoption!=null?"正在核对并托管本地美化包…":removed?"正在读取回收区…":inBin?"正在返回美化库…":mix==null?"正在读取资源…":"正在生成组合包…";
            ThreadPool.QueueUserWorkItem(delegate {
                AddonLibrary lib=null; AddonLibrary.Plans next=null;
                var packs=new List<Pack>(); var errors=new List<string>();
                var reports=new List<string>();
                int added=0, skipped=0; bool recovered=false;
                string created=null;
                try
                {
                    if (game==null)
                    {
                        var games=AddonLibrary.FindGames();
                        if (games.Count>1)
                        {
                            owner.SafeBeginInvoke(delegate {
                                if (host.IsDisposed) return;
                                busy=false; Sync(); status.Text="发现多个 GMod 安装，请从「更多」中选择游戏目录。";
                                if (host.Visible) ChooseGameDirectory(games);
                            });
                            return;
                        }
                        if (games.Count==0) throw new IOException("没有找到 GMod。请在「更多」中重新扫描或手动选择游戏目录。");
                        game=games[0];
                    }
                    lib=new AddonLibrary(game);
                    using (lib.LockLibrary())
                    {
                        recovered=lib.Recover();
                        if (lib.HistoryWarning!=null) errors.Add(lib.HistoryWarning);
                        if (adoption!=null)
                        {
                            try { lib.AdoptBatch(adoption,expected); }
                            catch (Exception ex) { errors.Add(ex.Message); lib.Recover(); }
                        }
                        if (mix!=null)
                        {
                            try { created=lib.CreateMix(mix); }
                            catch (Exception ex) { errors.Add(ex.Message); }
                        }
                        if (edit!=null)
                        {
                            try { edit(lib); }
                            catch (Exception ex) { errors.Add(ex.Message); }
                        }
                        if (input!=null)
                        {
                            var known=lib.Inventory();
                            for (int i=0;i<input.Length;i++)
                            {
                                string file=input[i],progress="导入 "+(i+1)+" / "+input.Length+"   "+Path.GetFileName(file);
                                owner.SafeBeginInvoke(delegate { if (!host.IsDisposed) status.Text=progress; });
                                try { lib.ImportWithReport(file,known,ref added,ref skipped,reports); }
                                catch (Exception ex) { errors.Add(Path.GetFileName(file)+"："+ex.Message); }
                            }
                        }
                        packs=removed ? lib.Scan(true) : edit!=null || recovered ? lib.Scan() : lib.Browse(previous);
                        next=lib.LoadPlans(removed ? null : packs);
                    }
                }
                catch (Exception ex) { errors.Add(ex.Message); }
                owner.SafeBeginInvoke(delegate {
                    if (host.IsDisposed) return;
                    if (removed!=inBin)
                    {
                        if (next==null)
                        {
                            busy=false; Sync(); status.Text=removed?"无法打开回收区":"无法返回美化库";
                            Warn(String.Join("\r\n",errors.Take(8))); return;
                        }
                        inBin=removed;
                        bin.Text=inBin?"返回美化库":"回收区";
                        query.AccessibleName=inBin?"搜索回收区":"搜索美化包库";
                        library.AccessibleName=inBin?"回收区":"美化包库";
                        tips.SetToolTip(query,query.AccessibleName);
                        Layout();
                    }
                    busy=false; store=lib; book=next; rows=packs; draft=null; managed.Clear();
                    foreach (var p in rows) if (p.Managed) managed.Add(p.Id,p);
                    if (book!=null)
                    {
                        rendering=true; query.Clear(); category.SelectedIndex=0; rendering=false;
                        Pick(adoption!=null?book.Active:selected);
                        if (adoption!=null && errors.Count==0 && draft.Problems(rows).Count==0)
                            status.Text="已托管 "+adoption.Length+" 个美化包，当前搭配已保存为「"+book.Active+"」。";
                        if (keep!=null && book.Revision==revision && keep.Name==draft.Name) { draft=keep; Render(); }
                        else if (keep!=null) Warn("另一窗口更改了方案，已重新读取最新记录。");
                        if (recovered) Warn("上次应用被中断，已恢复之前的启用组合。");
                        if (input!=null)
                        {
                            string result="已导入 "+added+" 个组件，默认禁用。跳过重复 "+skipped+" 个。"+(errors.Count>0?"有未完成项，请查看报告。":"");
                            lastImport=result+"\r\n以下按源包统计，包含重复组件。\r\n\r\n"+String.Join("\r\n\r\n",reports)+
                                (errors.Count==0?"":"\r\n\r\n未完成：\r\n"+String.Join("\r\n",errors));
                            status.Text=result+"\r\n在「导入 → 最近导入报告」查看文件类型和跳过原因。";
                            tips.SetToolTip(status,status.Text);
                        }
                        if (created!=null)
                        {
                            if (compact) { tabs.SetSelectedSilent(0); Layout(); }
                            library.SelectedItems.Clear();
                            foreach (ListViewItem item in library.Items)
                                if (((Pack)item.Tag).Id==created) { item.Selected=true; item.Focused=true; item.EnsureVisible(); break; }
                            focus=library; Sync();
                            status.Text="已生成「"+mix.Name+"」，默认禁用。";
                        }
                    }
                    else { library.Items.Clear(); selection.Items.Clear(); status.Text="暂时无法读取美化库"; Sync(); }
                    if (errors.Count>0) Warn(String.Join("\r\n",errors.Take(8)));
                    else if (adoption==null && input==null && edit==null && mix==null) OfferAdoption();
                });
            });
        }

        bool Review(List<string> lines,bool problems)
        {
            using (var dialog=owner.AddonWindow(problems?"请先处理方案冲突或缺失项":"应用美化方案",530,352))
            {
                var title=LabelFor(draft.Name+"    "+lines.Count+(problems?" 个问题":" 项更改 · 重启游戏后生效"));
                title.SetBounds(16,10,498,30);
                var text=new TextBox { Left=16,Top=46,Width=498,Height=244,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Text=String.Join("\r\n",lines) };
                var ok=new Button { Left=296,Top=302,Width=116,Height=34,Text="确认应用",DialogResult=DialogResult.OK,Visible=!problems };
                var cancel=new Button { Left=420,Top=302,Width=94,Height=34,Text=problems?"返回":"取消",DialogResult=DialogResult.Cancel };
                dialog.Controls.AddRange(new Control[]{title,text,ok,cancel}); dialog.CancelButton=cancel;
                owner.ThemeDialog(dialog); return dialog.ShowDialog(owner)==DialogResult.OK;
            }
        }
        void Apply()
        {
            if (busy || draft==null) return;
            var problems=draft.Problems(rows);
            if (problems.Count>0) { Review(problems,true); return; }
            var changes=draft.Changes(rows);
            if (changes.Count>0 && !Review(changes,false)) return;
            var next=book.Copy(); next.All[next.All.IndexOf(next.Find(draft.Name))]=draft.Copy(draft.Name); next.Active=draft.Name;
            busy=true; Sync(); status.Text="正在应用方案…";
            ThreadPool.QueueUserWorkItem(delegate {
                string error=null;
                try { store.Apply(next,rows); } catch (Exception ex) { error=ex.Message; }
                owner.SafeBeginInvoke(delegate {
                    if (host.IsDisposed) return;
                    busy=false;
                    if (error!=null) { foreach (var p in rows) p.CanReuse=false; Sync(); status.Text="应用失败"; Warn(error); return; }
                    Reload(null,null);
                });
            });
        }

        void StageEnable(Pack[] items)
        {
            AddonPlan.SwitchPreview preview;
            try { preview=draft.PreviewEnable(items,rows); }
            catch (InvalidOperationException ex) { Warn(ex.Message); return; }
            bool blocked=preview.Blockers.Count>0;
            bool joining=items.Any(p=>!draft.Items.Contains(p.Id));
            var next=preview.UseNew;
            if (blocked || preview.Conflicts.Count>0)
            {
                using (var dialog=owner.AddonWindow("资源冲突 · "+draft.Name,546,336))
                {
                    var title=LabelFor(blocked ? "所选资源不能同时启用" : "切换后，原美化包将保留在方案中并取消勾选");
                    title.SetBounds(16,10,514,30);
                    var lines=preview.Blockers.Concat(preview.Conflicts.Select(x=>blocked ? "另有冲突："+x.Substring(x.IndexOf('「')) : x));
                    var text=new TextBox { Left=16,Top=46,Width=514,Height=186,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Text=String.Join("\r\n",lines) };
                    bool canMix=items.Length==1 && !blocked && preview.Pairs.Count==1;
                    var hint=LabelFor(preview.Lost.Count>0 ? "切换后，当前搭配将少提供 "+preview.Lost.Count+" 个文件。" : "只修改方案草稿，点击「应用更改」后生效。");
                    hint.SetBounds(16,240,canMix?368:514,30);
                    // Keep A (current) and B (incoming) consistent in both dialogs.
                    if (canMix) preview.Pairs[0]=new AddonLibrary.Comparison(preview.Pairs[0].Second,preview.Pairs[0].First);
                    var combine=new Button { Text="挑选部分替换…",Left=394,Top=238,Width=136,Height=32,Visible=canMix };
                    AddonLibrary.Mix mix=null;
                    combine.Click+=delegate {
                        mix=ChooseMix(dialog,preview.Pairs[0]);
                        if (mix!=null) dialog.DialogResult=DialogResult.Retry;
                    };
                    var compare=new Button { Text="文件明细…",Left=16,Top=286,Width=122,Height=34 };
                    compare.Click+=delegate { CompareFiles(dialog,preview.Pairs,preview.Lost); };
                    var use=new Button { Text="切换到新包",Left=156,Top=286,Width=122,Height=34,Visible=!blocked,DialogResult=DialogResult.OK };
                    var off=new Button { Text="仅加入，暂不启用",Left=286,Top=286,Width=144,Height=34,Visible=joining,DialogResult=DialogResult.No };
                    var cancel=new Button { Text="取消",Left=438,Top=286,Width=92,Height=34,DialogResult=DialogResult.Cancel };
                    dialog.Controls.AddRange(new Control[]{title,text,hint,combine,compare,use,off,cancel});
                    dialog.CancelButton=cancel; dialog.ActiveControl=cancel;
                    owner.ThemeDialog(dialog);
                    var answer=dialog.ShowDialog(owner);
                    if (answer==DialogResult.Retry && mix!=null) { Reload(null,null,mix); return; }
                    if (answer==DialogResult.No && joining) next=preview.AddDisabled;
                    else if (answer!=DialogResult.OK || blocked) return;
                }
            }
            draft=next;
            Render();
        }

        void TransferSelected(BufferedListView source)
        {
            Transfer(source,source.SelectedItems.Cast<ListViewItem>().Select(item=>(Pack)item.Tag).ToArray());
        }
        void Transfer(BufferedListView source,Pack[] items)
        {
            if (busy || inBin || draft==null || items.Length==0) return;
            bool into=source==library;
            if (into && items.Any(p=>!p.Managed)) { Warn("请在「操作」中先托管选中的本地美化包。"); return; }
            if (into) { StageEnable(items); return; }
            foreach (var p in items) draft.Remove(p.Id);
            Render();
        }
        bool InternalDrop(object target,DragEventArgs e)
        {
            return dragged!=null && e.Data.GetDataPresent(dragFormat,false) &&
                ((dragSource==library && target==selection) || (dragSource==selection && target==library));
        }
        void DragEnter(object sender,DragEventArgs e)
        {
            if (busy || book==null || inBin) return;
            if (InternalDrop(sender,e)) e.Effect=DragDropEffects.Move;
            else if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect=DragDropEffects.Copy;
            else e.Effect=DragDropEffects.None;
        }
        void Drop(object sender,DragEventArgs e)
        {
            if (busy || book==null || inBin) return;
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) Reload((string[])e.Data.GetData(DataFormats.FileDrop),null);
            else if (InternalDrop(sender,e)) Transfer(dragSource,dragged);
        }
        void ShowImportReport()
        {
            using (var dialog=owner.AddonWindow("最近导入报告",650,430))
            {
                var text=new TextBox { Left=16,Top=16,Width=618,Height=350,ReadOnly=true,Multiline=true,
                    ScrollBars=ScrollBars.Vertical,Text=lastImport,AccessibleName="源包分析与跳过原因" };
                var close=ButtonFor("关闭"); close.SetBounds(530,380,104,34); close.DialogResult=DialogResult.Cancel;
                dialog.Controls.AddRange(new Control[]{text,close}); dialog.CancelButton=close; dialog.ActiveControl=close;
                owner.ThemeDialog(dialog); dialog.ShowDialog(owner);
            }
        }

        void Import(bool folder)
        {
            if (busy) return;
            if (folder)
            {
                using (var f=new FolderBrowserDialog { Description="选择美化包目录",ShowNewFolderButton=false })
                    if (f.ShowDialog(owner)==DialogResult.OK) Reload(new[]{f.SelectedPath},null);
            }
            else using (var file=new OpenFileDialog { Multiselect=true, Filter="美化包（ZIP、RAR、7Z、GMA、旧版工坊）|*.zip;*.rar;*.7z;*.gma;*_legacy.bin" })
                if (file.ShowDialog(owner)==DialogResult.OK) Reload(file.FileNames,null);
        }

        static void Popup(Control button,ContextMenuStrip menu,Point at)
        {
            menu.Closed+=delegate { if (!button.IsDisposed) button.BeginInvoke((MethodInvoker)menu.Dispose); else menu.Dispose(); };
            menu.Show(button,at);
        }
        void ScanGameDirectories()
        {
            ReadInBackground<List<string>>("正在扫描 Steam 游戏库…",AddonLibrary.FindGames,ChooseGameDirectory);
        }

        void ChooseGameDirectory(List<string> games)
        {
                if (book==null) status.Text="请从「更多」中选择游戏目录。";
                if (games.Count==0) { Warn("没有找到 GMod，请用「手动选择游戏目录」选择含 addons 和 gameinfo.txt 的 garrysmod 文件夹。"); return; }
                int current=games.FindIndex(path=>String.Equals(path,game,StringComparison.OrdinalIgnoreCase));
                using (var dialog=owner.AddonWindow("自动扫描游戏目录",644,184))
                {
                    var label=LabelFor("找到 "+games.Count+" 个 GMod 游戏目录，请选择要管理的安装位置。");
                    label.SetBounds(16,12,612,26);
                    var pick=Combo("扫描到的游戏目录"); pick.SetBounds(16,46,612,28);
                    pick.Items.AddRange(games.ToArray()); pick.SelectedIndex=Math.Max(0,current);
                    var pathLabel=LabelFor(""); pathLabel.SetBounds(16,76,612,48);
                    var use=ButtonFor(""); use.SetBounds(394,134,124,34); use.DialogResult=DialogResult.OK;
                    var cancel=ButtonFor("取消"); cancel.SetBounds(528,134,100,34); cancel.DialogResult=DialogResult.Cancel;
                    Action sync=delegate {
                        bool same=pick.SelectedIndex==current && book!=null;
                        use.Text=same?"继续使用":"使用此目录";
                        pathLabel.Text=(same?"当前目录：":"所选目录：")+games[pick.SelectedIndex];
                    };
                    pick.SelectedIndexChanged+=delegate { sync(); }; sync();
                    dialog.Controls.AddRange(new Control[]{label,pick,pathLabel,use,cancel}); dialog.CancelButton=cancel;
                    owner.ThemeDialog(dialog);
                    if (dialog.ShowDialog(owner)!=DialogResult.OK || (pick.SelectedIndex==current && book!=null)) return;
                    if (Discard()) { game=games[pick.SelectedIndex]; Reload(null,null); }
                }
        }

        void MoreMenu()
        {
            var menu=new ContextMenuStrip();
            menu.Items.Add("托管已有美化包…",null,delegate { ChooseAdoption(false,null); }).Enabled=book!=null && !inBin;
            menu.Items.Add("使用须知",null,delegate { owner.ShowAddonNotice(owner,false); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("MIO 工坊资源检查…",null,delegate { owner.ShowMioResources(game); }).Enabled=!busy;
            menu.Items.Add("自动扫描游戏目录…",null,delegate { ScanGameDirectories(); });
            menu.Items.Add("手动选择游戏目录…",null,delegate {
                if (!Discard()) return;
                using (var f=new FolderBrowserDialog { Description="选择包含 addons 的 garrysmod 文件夹",ShowNewFolderButton=false })
                    if (f.ShowDialog(owner)==DialogResult.OK) { game=f.SelectedPath; Reload(null,null); }
            });
            if (game!=null) menu.Items.Add(game).Enabled=false;
            Popup(more,menu,new Point(0,more.Height));
        }
        void AddMissingAction(ContextMenuStrip menu,IEnumerable<Pack> target,string scope)
        {
            var missing=target.Where(p=>p.MissingId!=null).ToArray();
            if (missing.Length>0) menu.Items.Add("移出"+scope+"缺失项（"+missing.Length+"）",null,
                delegate { Transfer(selection,missing); });
        }

        void BatchMenu()
        {
            var menu=new ContextMenuStrip();
            bool subset=selection.SelectedItems.Count>0;
            var target=(subset ? selection.SelectedItems.Cast<ListViewItem>() : selection.Items.Cast<ListViewItem>()).Select(i=>(Pack)i.Tag).ToList();
            AddMissingAction(menu,target,subset?"选中的":filter.Text.Trim().Length>0?"筛选结果中的":"全部");
            foreach (var op in new[]{"启用","禁用","移出"})
                menu.Items.Add(op+(subset?"选中项":"筛选结果")+"（"+target.Count+"）",null,delegate {
                    if (op=="启用") { StageEnable(target.ToArray()); return; }
                    foreach (var p in target) { if (op=="移出") draft.Remove(p.Id); else draft.Set(p.Id,false); }
                    Render();
                });
            Popup(enabled,menu,new Point(0,enabled.Height));
        }
        void PlanMenu()
        {
            var menu=new ContextMenuStrip();
            menu.Items.Add("应用历史…",null,delegate { BrowsePlans(true); });
            menu.Items.Add("对比方案…",null,delegate { BrowsePlans(false); });
            menu.Items.Add(book.Favorites.Contains(draft.Name)?"取消收藏方案":"收藏当前方案",null,delegate {
                var next=book.Copy();
                if (!next.Favorites.Remove(draft.Name)) next.Favorites.Add(draft.Name);
                try { store.SavePlans(next); book=next; FillPlans(); RefreshStates(); } catch (Exception ex) { Warn(ex.Message); }
            });
            menu.Items.Add("导出草稿清单（不含资源）…",null,delegate { ExportPlan(); });
            menu.Items.Add("载入清单到草稿…",null,delegate { ImportPlan(); });
            menu.Items.Add(new ToolStripSeparator());
            foreach (var action in new[]{"新建方案","复制当前方案","保存实际启用组合","重命名方案","删除方案"})
                menu.Items.Add(action+"…",null,delegate {
                    if (action!="复制当前方案" && !Discard()) return;
                    var next=book.Copy(); string name=draft.Name;
                    if (action=="删除方案")
                    {
                        if (!Confirm("删除方案「"+name+"」？保留美化包文件。")) return;
                        next.Favorites.Remove(name); next.All.Remove(next.Find(name)); name=next.Active;
                    }
                    else
                    {
                        name=(owner.PromptText(action,"方案名称",action=="重命名方案"?name:action=="复制当前方案"?name+" 副本":"") ?? "").Trim();
                        if (name.Length==0) return;
                        if (action=="重命名方案")
                        {
                            if (next.Favorites.Remove(draft.Name)) next.Favorites.Add(name);
                            next.Find(draft.Name).Name=name; if (next.Active==draft.Name) next.Active=name;
                        }
                        else next.All.Add(action=="保存实际启用组合"?AddonPlan.Current(rows,name):action=="复制当前方案"?draft.Copy(name):new AddonPlan(name));
                    }
                    try { store.SavePlans(next); book=next; Pick(name); } catch (Exception ex) { Warn(ex.Message); }
                }).Enabled=action!="删除方案" || draft.Name!=book.Active;
            Popup(options,menu,new Point(0,options.Height));
        }
        enum BatchAction { Uninstall, Restore, Purge }

        void RecycleSelected(Pack[] packs,int skipped,BatchAction action)
        {
            bool purge=action==BatchAction.Purge, restore=action==BatchAction.Restore;
            if (busy || inBin!=(restore || purge) || packs.Length==0 || !Discard()) return;
            var confirmed=new Dictionary<Pack,string>();
            using (var dialog=owner.AddonWindow(purge?(packs.Length==1?"彻底删除":"批量彻底删除"):restore?"批量恢复":"批量卸载",530,360))
            {
                var title=LabelFor((purge?"永久删除所选文件":restore?"恢复到美化包库":"移至回收区")+"  ·  "+packs.Length+" 个  ·  "+SizeOf(packs.Sum(x=>x.Bytes))+
                    (inBin?"":"  ·  已启用 "+packs.Count(x=>x.Active)+" 个"));
                title.SetBounds(16,10,498,30);
                var list=new TextBox { Left=16,Top=46,Width=498,Height=190,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                    Text=String.Join("\r\n",packs.Select(x=>(x.Active?"[已启用] ":"")+x.Name)) };
                var hint=LabelFor((purge?"此操作无法撤销。删除后，旧方案将无法找回这些包。":restore?"恢复后默认禁用，原方案仍可识别这些包。":"可直接重新导入。旧方案保留原编号，恢复原包才能找回关联。")+
                    "\r\n"+(skipped>0?"已跳过 "+skipped+" 个本地原件。":inBin?"":"回收区仍占用磁盘空间。"));
                hint.SetBounds(16,240,498,58);
                var ok=new Button { Left=284,Top=310,Width=128,Height=34,Text=purge?"彻底删除":restore?"确认恢复":"移至回收区",DialogResult=DialogResult.OK };
                var cancel=new Button { Left=420,Top=310,Width=94,Height=34,Text="取消",DialogResult=DialogResult.Cancel };
                dialog.Controls.AddRange(new Control[]{title,list,hint,ok,cancel}); dialog.CancelButton=cancel;
                if (purge)
                {
                    dialog.ActiveControl=cancel;
                    ok.Enabled=false;
                    string warning=hint.Text;
                    hint.Text="正在校验所选文件，可随时取消…";
                    var source=store;
                    var stop=new CancellationTokenSource();
                    var token=stop.Token;
                    dialog.FormClosed+=delegate { stop.Cancel(); stop.Dispose(); };
                    dialog.Shown+=delegate {
                        ThreadPool.QueueUserWorkItem(delegate {
                            string error=null;
                            try
                            {
                                foreach (var pack in packs)
                                {
                                    if (token.IsCancellationRequested) return;
                                    confirmed.Add(pack,source.PreparePurge(pack));
                                }
                            }
                            catch (Exception ex) { error=ex.Message; }
                            if (token.IsCancellationRequested) return;
                            owner.SafeBeginInvoke(delegate {
                                if (token.IsCancellationRequested || dialog.IsDisposed) return;
                                hint.Text=error==null ? warning : "校验失败，已保留文件。"+error;
                                ok.Enabled=error==null;
                            });
                        });
                    };
                }
                owner.ThemeDialog(dialog);
                if (dialog.ShowDialog(owner)!=DialogResult.OK) return;
            }
            Reload(null,delegate(AddonLibrary lib) {
                var failures=new List<string>();
                foreach (var pack in packs)
                {
                    try { if (purge) lib.Purge(pack,confirmed[pack]); else lib.Recycle(pack); }
                    catch (Exception ex)
                    {
                        if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                        failures.Add(pack.Name+"："+ex.Message);
                    }
                }
                if (failures.Count>0) throw new IOException("成功 "+(packs.Length-failures.Count)+" 个，失败 "+failures.Count+" 个。\r\n"+String.Join("\r\n",failures.Take(6)));
            });
        }

        ContextMenuStrip MakeResourceMenu(Pack p)
        {
            var menu=new ContextMenuStrip();
            if (focus==selection && !inBin)
            {
                var selected=selection.SelectedItems.Cast<ListViewItem>().Select(i=>(Pack)i.Tag).ToArray();
                AddMissingAction(menu,selected,"选中的");
                if (selected.Any(x=>x.MissingId==null))
                    menu.Items.Add("从当前方案移出（"+selected.Length+"）",null,delegate { Transfer(selection,selected); });
                if (p==null || p.MissingId!=null) return menu;
                menu.Items.Add(new ToolStripSeparator());
            }
            if (focus==library && library.SelectedItems.Count>1)
            {
                bool restore=inBin;
                int count=library.SelectedItems.Count;
                var packs=library.SelectedItems.Cast<ListViewItem>().Select(i=>(Pack)i.Tag)
                    .Where(x=>x.Managed && x.Original==null && x.Removed==restore).ToArray();
                if (packs.Length==0) menu.Items.Add("本地原件不能批量卸载").Enabled=false;
                else menu.Items.Add((restore?"批量恢复到美化包库":"批量卸载到回收区")+"（"+packs.Length+" 个）…",null,
                    delegate { RecycleSelected(packs,count-packs.Length,restore?BatchAction.Restore:BatchAction.Uninstall); });
                if (restore && packs.Length>0)
                    menu.Items.Add("批量彻底删除（"+packs.Length+" 个）…",null,delegate { RecycleSelected(packs,count-packs.Length,BatchAction.Purge); });
                if (p==null) return menu;
                menu.Items.Add(new ToolStripSeparator());
            }
            if (p.HasModel)
                menu.Items.Add("模型预览",null,delegate { owner.ShowAddonModel(owner,p,new AddonModel(p,CancellationToken.None).Models); });
            if (AddonTextures.HasImages(p))
                menu.Items.Add("贴图预览",null,delegate { owner.ShowAddonTextures(owner,p); });
            var tracks=AddonAudio.Tracks(p);
            if (tracks.Count>0)
                menu.Items.Add("音频试听",null,delegate { owner.ShowAddonAudio(owner,p,tracks); });
            menu.Items.Add("详情与说明",null,delegate { owner.ShowAddonDetails(store,p); });
            if (p.Related.Count>0) menu.Items.Add("冲突与共享文件…",null,delegate {
                var pairs=p.Related.OrderByDescending(q=>p.Clashes.ContainsKey(q.Id)).ThenByDescending(draft.Includes)
                    .ThenBy(q=>q.Name,StringComparer.CurrentCultureIgnoreCase).Select(q=>new AddonLibrary.Comparison(p,q)).ToList();
                CompareFiles(owner,pairs,null);
            });
            if (focus.SelectedItems.Count>1) return menu;
            menu.Items.Add(new ToolStripSeparator());
            if (!p.Managed) menu.Items.Add("纳入托管…",null,delegate {
                ChooseAdoption(false,p);
            });
            else if (p.Removed)
            {
                menu.Items.Add("恢复到美化包库",null,delegate { Reload(null,x=>x.Recycle(p)); });
                menu.Items.Add("彻底删除…",null,delegate { RecycleSelected(new[]{p},0,BatchAction.Purge); });
            }
            else
            {
                menu.Items.Add(p.Favorite?"取消收藏":"收藏美化包",null,delegate {
                    try { store.SetFavorite(p,!p.Favorite); Render(); }
                    catch (Exception ex) { Warn(ex.Message); }
                });
                if (p.HasRecipe) menu.Items.Add("按原来源重新组合…",null,delegate { ReopenMix(p); });
                if (p.Original==null) menu.Items.Add("替换为新版本…",null,delegate {
                    if (!Discard()) return;
                    using (var picker=new OpenFileDialog { Filter="单组件美化包|*.zip;*.rar;*.7z;*.gma;*_legacy.bin" })
                    {
                        if (picker.ShowDialog(owner)!=DialogResult.OK) return;
                        string source=picker.FileName;
                        if (Confirm("以「"+Path.GetFileName(source)+"」替换「"+p.Name+"」？\r\n保留方案引用和启用状态，旧版本移到回收区。")) Reload(null,x=>x.UpdatePack(p,source));
                    }
                });
                menu.Items.Add("重命名…",null,delegate {
                    if (!Discard()) return;
                    string name=(owner.PromptText("重命名美化包","显示名称",p.Name) ?? "").Trim();
                    if (name.Length>0) Reload(null,x=>x.Rename(p,name));
                });
                bool release=p.Original!=null;
                menu.Items.Add(release?"解除托管…":"卸载到回收区…",null,delegate {
                    if (!Discard()) return;
                    var saved=book;
                    string message="移动至回收区？已保存方案将保留引用。";
                    if (release)
                    {
                        var names=saved.All.Where(plan=>plan.Items.Contains(p.Id)).Select(plan=>plan.Name).ToList();
                        message="恢复原目录名并重新启用？解除后，切换方案不会再禁用此包。";
                        if (names.Count>0) message+="\r\n将从以下方案移出："+String.Join("、",names.Take(5))+(names.Count>5?"等 "+names.Count+" 个方案":"");
                    }
                    if (Confirm(p.Name+"\r\n"+message))
                        Reload(null,delegate(AddonLibrary x) { if (release) x.Release(p,saved); else x.Recycle(p); });
                });
            }
            return menu;
        }

        void ResourceMenu(Control button,Point at,Pack p)
        {
            if (busy || book==null || focus.SelectedItems.Count==0) return;
            Popup(button,MakeResourceMenu(p),at);
        }
    }
}
