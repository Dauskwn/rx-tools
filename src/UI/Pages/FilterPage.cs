using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Drawing.Imaging;
using System.Windows.Forms;

public partial class MainForm
{
    FilterSettings filterSettings = new FilterSettings();
    RxSegmentedControl filterMode, filterPreset, filterScene;
    readonly Label[] filterLabels=new Label[5];
    readonly Label[] filterUnits=new Label[5];
    readonly Bitmap[] filterShots=new Bitmap[4];
    readonly int[][] filterSamples=new int[2][];
    Panel filterBody;
    CheckBox filterHud, filterHudPreview, filterHudFit;
    bool filterHudFitEnabled;
    bool PreviewHud { get { return Program.IsDev && filterHudEnabled && filterHudPreview!=null && filterHudPreview.Checked; } }
    bool filterHudEnabled;
    Label filterNote, filterNative;
    ToolActionButton filterKeyReset;
    Label filterStatus, filterHint, filterKeyHint;
    Panel filterPreview;
    ToolActionButton filterReset, filterToggle;
    readonly TrackBar[] filterBars = new TrackBar[FilterSettings.Min.Length];
    readonly NumericUpDown[] filterNumbers = new NumericUpDown[FilterSettings.Min.Length];
    readonly ToolActionButton[] filterRevert = new ToolActionButton[FilterSettings.Min.Length];
    readonly ToolActionButton[] filterKeyButtons = new ToolActionButton[2];
    Process filterWorker;
    EventWaitHandle filterStop;
    bool syncingFilter, filterInGame, filterPaused;
    long filterCheckAt, filterSaveAt, filterKeyRetryAt;
    string filterError = "";
    const int FilterKeyBase=0x3000;
    int[] filterKeys=DefaultFilterKeys();
    readonly bool[] filterRegistered=new bool[2];
    readonly bool[] filterUnavailable=new bool[2];

    static int[] DefaultFilterKeys()
    {
        return new int[]{(int)Keys.D1*16+1,(int)Keys.D2*16+1};
    }

    static bool ValidFilterKey(int key)
    {
        int vk=key/16, mod=key%16;
        return vk>=8 && vk!=(int)Keys.Tab && CustomStore.AllowedShortcut(key) && !IsReservedHotkey(vk,mod)
            && !(vk==(int)Keys.F4 && mod==1) && vk!=(int)Keys.F12
            && (mod!=0 || vk>=(int)Keys.F1 && vk<=(int)Keys.F24);
    }

    static int[] ReadFilterKeys(string text)
    {
        string[] parts=(text??"").Split(',');
        int a,b;
        if (parts.Length==2 && int.TryParse(parts[0],out a) && int.TryParse(parts[1],out b)
            && a!=b && ValidFilterKey(a) && ValidFilterKey(b)) return new int[]{a,b};
        return DefaultFilterKeys();
    }

    sealed class FilterStrip : Panel
    {
        internal FilterStrip() { DoubleBuffered=true; ResizeRedraw=true; }
    }

    Panel CreateFilterPage()
    {
        var page=new Panel { AutoScroll=true, BackColor=ThemePalette.Surface };
        var body=filterBody=new Panel { Width=510, Height=610, Left=16, Top=10 };
        page.Controls.Add(body);
        page.Resize+=delegate { body.Width=Math.Max(510,Math.Min(820,page.ClientSize.Width-40)); };
        const AnchorStyles wide=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
        const AnchorStyles right=AnchorStyles.Top|AnchorStyles.Right;
        var tip=new ToolTip(uiComponents);
        filterToggle=new ToolActionButton { Left=4,Top=2,Width=126,Height=32 };
        filterStatus=new Label { Left=140,Top=2,Width=364,Height=32,Anchor=wide,
            TextAlign=ContentAlignment.MiddleCenter,AutoEllipsis=true };
        filterMode=new RxSegmentedControl { Left=4,Top=40,Width=242,Height=34,Anchor=wide,
            Items=new string[]{"自动","手动"},AccessibleName="滤镜模式" };
        filterScene=new RxSegmentedControl { Left=258,Top=40,Width=246,Height=34,Anchor=right,
            Items=new string[]{"预览暗室","预览灯下"},AccessibleName="对比场景" };
        filterPreset=new RxSegmentedControl { Left=4,Width=500,Height=32,Anchor=wide,
            Items=FilterSettings.Names,AccessibleName="手动预设" };
        filterHint=new Label { Left=4,Width=390,Height=23,Anchor=wide,AutoEllipsis=true };
        filterReset=new ToolActionButton { Left=402,Width=102,Height=28,Anchor=right };
        filterPreview=new FilterStrip { Left=4,Top=81,Width=500,Height=114,Anchor=wide,Cursor=Cursors.Hand,
            AccessibleName="原画、工具箱模拟预览和 NVIDIA 实拍，点击放大对比" };
        filterPreview.Paint+=PaintFilterPreview;
        filterPreview.Click+=delegate { ShowFilterComparison(); };
        tip.SetToolTip(filterPreview,"点击放大，拖动分界线对比");
        filterScene.SelectedIndexChanged+=delegate { filterPreview.Invalidate(); };
        filterPreview.Disposed+=delegate { foreach(var image in filterShots) if(image!=null) image.Dispose(); };
        body.Controls.AddRange(new Control[]{filterToggle,filterStatus,filterMode,filterScene,filterPreset,filterHint,filterReset,filterPreview});
        string[] labels={"饱和度","对比度","亮度","冷暖","动态增强"};
        for (int i=0;i<labels.Length;i++)
        {
            int row=i,y=197+i*36;
            var label=filterLabels[i]=new Label { Text=labels[i],Left=4,Top=y+4,Width=68,Height=23 };
            var bar=filterBars[i]=new TrackBar { Minimum=FilterSettings.Min[i], Maximum=FilterSettings.Max[i],
                TickStyle=TickStyle.None,AutoSize=false,Height=30,Left=72,Top=y,Width=272,Anchor=wide,AccessibleName=labels[i] };
            var num=filterNumbers[i]=new NumericUpDown { Minimum=bar.Minimum,Maximum=bar.Maximum,Left=350,Top=y,
                Width=65,Anchor=right,TextAlign=HorizontalAlignment.Right,AccessibleName=labels[i]+"百分比" };
            var unit=filterUnits[i]=new Label { Left=417,Top=y+4,Width=22,Height=22,Text="%",Anchor=right };
            var undo=filterRevert[i]=new ToolActionButton { Left=444,Top=y-2,Width=60,Height=28,Text="还原",Anchor=right,
                AccessibleName="还原"+labels[i] };
            body.Controls.AddRange(new Control[]{label,bar,num,unit,undo});
            tip.SetToolTip(undo,"还原这一项的默认值");
            bar.ValueChanged+=delegate { EditFilterValue(row,bar.Value); };
            num.ValueChanged+=delegate { EditFilterValue(row,(int)num.Value); };
            undo.Click+=delegate { EditFilterValue(row,filterSettings.Defaults()[row]); };
        }
        filterHud=new CheckBox { Left=4,Height=28,Width=500,Anchor=wide,
            Text="Breach HUD 保护（实验） · 减轻左下角体力、角色名和血量过曝" };
        tip.SetToolTip(filterHud,"按游戏左下角固定像素定位，仅在提亮时生效。若界面错位或出现暗条，请关闭此选项。");
        filterHud.CheckedChanged+=delegate {
            if(syncingFilter) return;
            filterHudEnabled=filterHud.Checked;
            FilterChanged();
        };
        body.Controls.Add(filterHud);
        filterHudFit=new CheckBox { Left=22,Height=26,Width=482,Anchor=wide,
            Text="外部等比放大（小黄鸭 / Magpie） · 原生分辨率无需勾选" };
        tip.SetToolTip(filterHudFit,"仅用于将窗口等比放大到当前显示器并居中的情况。拉伸、裁剪或仅补帧时请关闭。");
        filterHudFit.CheckedChanged+=delegate {
            if(syncingFilter) return;
            filterHudFitEnabled=filterHudFit.Checked;
            FilterChanged();
        };
        body.Controls.Add(filterHudFit);
        if(Program.IsDev)
        {
            filterHudPreview=new CheckBox {Left=22,Width=482,Height=26,Anchor=wide,
                Text="显示保护区域（DEV） · 用绿色标记位置，暂时关闭调色"};
            tip.SetToolTip(filterHudPreview,"先勾选 Breach HUD 保护，启用滤镜后切回游戏。取消勾选恢复调色，重启自动关闭标记。");
            filterHudPreview.CheckedChanged+=delegate {
                if(syncingFilter) return;
                StopFilter(false);
                filterError="";
                UpdateFilterToggle();
                RefreshFilterKeyHint();
            };
            body.Controls.Add(filterHudPreview);
        }
        filterNote=new Label { Left=4,Width=500,Height=23,Anchor=wide };
        filterNative=new Label { Left=4,Width=500,Height=40,Anchor=wide,
            Text="若显卡支持，推荐使用 NVIDIA 原生「动态亮丽」以获得更好的效果。\n先暂停工具箱滤镜，再按 Alt+F3（默认）打开游戏滤镜菜单。" };
        body.Controls.AddRange(new Control[]{filterNote,filterNative});
        for (int i=0;i<2;i++)
        {
            int index=i;
            var key=filterKeyButtons[i]=new ToolActionButton { Left=4+195*i,Top=412,Width=188,Height=32 };
            key.Click+=delegate { EditFilterKey(index); };
            tip.SetToolTip(key,"点击录制新快捷键，仅在 GMod 前台生效");
            body.Controls.Add(key);
        }
        var resetKeys=filterKeyReset=new ToolActionButton { Left=398,Top=412,Width=106,Height=32,Text="默认按键",Anchor=right };
        body.Resize+=delegate { LayoutFilterPage(); };
        resetKeys.Click+=delegate { SetFilterKeys(DefaultFilterKeys()); };
        filterKeyHint=new Label { Left=4,Top=452,Width=500,Height=44,Anchor=wide };
        body.Controls.AddRange(new Control[]{resetKeys,filterKeyHint});
        filterToggle.Click+=delegate { ToggleFilter(); };
        var menu=new ContextMenuStrip(uiComponents);
        menu.Items.Add("停用滤镜并释放快捷键",null,delegate {
            filterSettings.Enabled=false;
            filterPaused=false;
            filterError="";
            ReleaseFilterKeys();
            FilterChanged();
        });
        menu.Opening+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
            e.Cancel=!filterSettings.Enabled;
        };
        filterToggle.ContextMenuStrip=menu;
        tip.SetToolTip(filterToggle,"每次启动工具箱时滤镜默认关闭。单击启用、暂停或恢复，右键停用并释放快捷键。");
        filterMode.SelectedIndexChanged+=delegate {
            filterSettings.Automatic=filterMode.SelectedIndex==0;
            FilterChanged();
        };
        filterPreset.SelectedIndexChanged+=delegate {
            filterSettings.Selected=filterPreset.SelectedIndex;
            FilterChanged();
        };
        filterReset.Click+=delegate {
            int i=filterSettings.Selected;
            if (MessageBox.Show(this,"将「"+filterSettings.ModeName+"」恢复为默认值？",
                "重置预设",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
            if(filterSettings.Automatic) filterSettings.AutoValues=FilterSettings.AutoDefaults();
            else filterSettings.Values[i]=FilterSettings.Default(i);
            FilterChanged();
        };
        filterTips=tip;
        page.VisibleChanged+=delegate { if (page.Visible) SyncFilterPage(); };
        SyncFilterPage();
        return page;
    }

    void EditFilterValue(int row,int value)
    {
        if (syncingFilter || row>=filterSettings.Active.Length || filterSettings.Active[row]==value) return;
        filterSettings.Active[row]=value;
        syncingFilter=true;
        filterBars[row].Value=value;
        filterNumbers[row].Value=value;
        syncingFilter=false;
        UpdateFilterReset();
        filterPreview.Invalidate();
        filterSaveAt=Stopwatch.GetTimestamp()+Stopwatch.Frequency/2;
    }

    void UpdateFilterReset()
    {
        int[] defaults=filterSettings.Defaults();
        bool modified=false;
        for(int i=0;i<defaults.Length;i++)
        {
            filterRevert[i].Enabled=filterSettings.Active[i]!=defaults[i];
            modified|=filterRevert[i].Enabled;
        }
        filterReset.Enabled=modified;
    }

    ToolTip filterTips;
    void LayoutFilterPage()
    {
        if(filterKeyHint==null) return;
        int w=filterBody.ClientSize.Width;
        int height=24+(w-22)/3*9/16;
        filterPreview.Height=height+20;
        int y=filterPreview.Bottom+8;
        filterPreset.Top=y;
        if(!filterSettings.Automatic) y+=38;
        filterHint.Top=y+4;
        filterReset.Top=y;
        y+=34;
        for(int i=0;i<filterSettings.Active.Length;i++,y+=34)
        {
            filterLabels[i].Top=filterUnits[i].Top=y+4;
            filterBars[i].Top=filterNumbers[i].Top=y;
            filterRevert[i].Top=y-2;
        }
        filterNote.Top=y;
        filterHud.Top=y+24;
        filterHudFit.Top=filterHud.Bottom;
        y+=28;
        if(filterHudPreview!=null)
        {
            filterHudPreview.Top=filterHudFit.Bottom;
            y+=28;
        }
        y+=32;
        filterNative.Top=y+24;
        int kw=(w-136)/2;
        filterKeyButtons[0].SetBounds(4,y+70,kw,32);
        filterKeyButtons[1].SetBounds(14+kw,y+70,kw,32);
        filterKeyReset.Top=y+70;
        filterKeyHint.Top=y+110;
        filterBody.Height=filterKeyHint.Bottom+4;
    }

    Bitmap FilterShot(int scene,bool native)
    {
        int id=scene*2+(native ? 1 : 0);
        if(filterShots[id]==null)
        {
            string name=new string[]{"room3-off","room3-nvrestored","lamp3-off","lamp3-nv"}[id];
            using(var stream=typeof(MainForm).Assembly.GetManifestResourceStream("filter-"+name+".jpg"))
            using(var img=Image.FromStream(stream))
                filterShots[id]=new Bitmap(img);
        }
        return filterShots[id];
    }

    void DrawFilterShot(Graphics g,Rectangle bounds,int kind)
    {
        int scene=filterScene.SelectedIndex;
        Bitmap source=FilterShot(scene,kind==2);
        if(kind!=1) { g.DrawImage(source,bounds); return; }
        if(filterSamples[scene]==null)
        {
            int[] pixels=filterSamples[scene]=new int[32*18];
            for(int y=0;y<18;y++)
                for(int x=0;x<32;x++)
                    pixels[y*32+x]=source.GetPixel((int)(source.Width*(0.1+(x+0.5)*0.8/32)),
                        (int)(source.Height*(0.1+(y+0.5)*0.8/18))).ToArgb();
        }
        float[] m=filterSettings.Evaluate(filterSamples[scene]);
        var matrix=new ColorMatrix();
        for(int i=0;i<25;i++) matrix[i/5,i%5]=m[i];
        using(var attr=new ImageAttributes())
        {
            attr.SetColorMatrix(matrix);
            g.DrawImage(source,bounds,0,0,source.Width,source.Height,GraphicsUnit.Pixel,attr);
        }
    }

    void PaintFilterPreview(object sender,PaintEventArgs e)
    {
        TextRenderer.DrawText(e.Graphics,"点击图片放大，拖动分界线对比",Font,
            new Rectangle(0,filterPreview.Height-20,filterPreview.Width,20),ThemePalette.TextSecondary,
            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        int w=(filterPreview.Width-12)/3;
        string[] names={"原画","工具箱 · 模拟","NVIDIA · 实拍"};
        for(int i=0;i<3;i++)
        {
            int x=i*(w+6);
            DrawFilterShot(e.Graphics,new Rectangle(x,0,w,w*9/16),i);
            TextRenderer.DrawText(e.Graphics,names[i],Font,new Rectangle(x,w*9/16,w,24),
                i==1 ? ThemePalette.Accent : ThemePalette.TextSecondary,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        }
    }

    void ShowFilterComparison()
    {
        using(var dialog=new Form { Text="拖动分界线对比 · "+filterScene.Items[filterScene.SelectedIndex],
            AutoScaleMode=AutoScaleMode.None,StartPosition=FormStartPosition.CenterParent,
            ClientSize=new Size(680,422),FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false,MinimizeBox=false,BackColor=ThemePalette.Surface })
        {
            var pair=new RxSegmentedControl { Left=8,Top=5,Width=664,Height=30,
                Items=new string[]{"原画 / 工具箱模拟","工具箱模拟 / NVIDIA 实拍","原画 / NVIDIA 实拍"} };
            var canvas=new FilterStrip { Left=8,Top=40,Width=664,Height=374,Cursor=Cursors.VSplit };
            int split=canvas.Width/2;
            pair.SelectedIndexChanged+=delegate { canvas.Invalidate(); };
            canvas.Paint+=delegate(object sender,PaintEventArgs e) {
                int i=pair.SelectedIndex;
                DrawFilterShot(e.Graphics,canvas.ClientRectangle,i==0 ? 1 : 2);
                var state=e.Graphics.Save();
                e.Graphics.SetClip(new Rectangle(0,0,split,canvas.Height));
                DrawFilterShot(e.Graphics,canvas.ClientRectangle,i==1 ? 1 : 0);
                e.Graphics.Restore(state);
                e.Graphics.DrawLine(Pens.White,split,0,split,canvas.Height);
            };
            MouseEventHandler drag=delegate(object sender,MouseEventArgs e) {
                if(e.Button!=MouseButtons.Left) return;
                split=Math.Max(0,Math.Min(canvas.Width,e.X));
                canvas.Invalidate();
            };
            canvas.MouseDown+=drag;
            canvas.MouseMove+=drag;
            dialog.Controls.AddRange(new Control[]{pair,canvas});
            dialog.ShowDialog(this);
        }
    }

    void SyncFilterPage()
    {
        if (filterToggle==null || filterKeyHint==null) return;
        syncingFilter=true;
        bool auto=filterSettings.Automatic;
        filterHud.Checked=filterHudEnabled;
        filterHudFit.Enabled=filterHudEnabled;
        filterHudFit.Checked=filterHudFitEnabled;
        if(filterHudPreview!=null)
        {
            filterHudPreview.Enabled=filterHudEnabled;
            if(!filterHudEnabled) filterHudPreview.Checked=false;
        }
        filterMode.SetSelectedSilent(auto ? 0 : 1);
        filterPreset.SetSelectedSilent(filterSettings.Selected);
        filterPreset.Visible=!auto;
        filterReset.Text=auto ? "重置自动" : "重置预设";
        filterNote.Text=auto ? "在「预览灯下」调节暗部优先。数值越高，阴影越亮，灯光细节可能减少。" :
            "动态增强设为 0% 可关闭采样。调整自动保存，切出游戏恢复原色。";
        string[] names=auto ? new string[]{"增强强度","鲜艳度","暗部优先"} :
            new string[]{"饱和度","对比度","亮度","冷暖","动态增强"};
        string[] hints=auto ? new string[]{"控制整体调节幅度，0% 保持原色","控制暗处增色，0% 保留原有饱和度","0% 优先保护高光，75% 推荐。向右调可保留更多暗处细节。"} :
            new string[]{"100% 为原始饱和度","提高对比度可减轻灰雾","暗处发灰时先降低亮度","向左偏冷，向右偏暖","根据画面明暗调节，0% 为固定调色"};
        LayoutFilterPage();
        for (int i=0;i<filterBars.Length;i++)
        {
            bool show=i<names.Length;
            filterLabels[i].Visible=filterUnits[i].Visible=filterBars[i].Visible=filterNumbers[i].Visible=filterRevert[i].Visible=show;
            if(!show) continue;
            var bar=filterBars[i];
            var num=filterNumbers[i];
            bar.Minimum=auto ? 0 : FilterSettings.Min[i];
            bar.Maximum=auto ? 100 : FilterSettings.Max[i];
            num.Minimum=bar.Minimum;
            num.Maximum=bar.Maximum;
            filterLabels[i].Text=bar.AccessibleName=num.AccessibleName=names[i];
            filterRevert[i].AccessibleName="还原"+names[i];
            filterTips.SetToolTip(filterLabels[i],hints[i]);
            filterTips.SetToolTip(bar,hints[i]);
            bar.Value=filterSettings.Active[i];
            num.Value=filterSettings.Active[i];
        }
        syncingFilter=false;
        UpdateFilterReset();
        filterPreview.Invalidate();
        filterHint.Text=auto ? "随场景调节亮度、对比度和色彩" : new string[]{"日常暗图 · 提亮阴影，保留亮区层次","深暗环境 · 加强暗处细节，适合地下走廊",
            "柔和亮度 · 默认固定调色，减少明暗波动","轻度增色 · 尽量保留原有光影"}[filterSettings.Selected];
        UpdateFilterToggle();
        RefreshFilterKeyHint();
    }

    void ToggleFilter()
    {
        bool enabling=!filterSettings.Enabled;
        filterPaused=!enabling && filterError.Length==0 && !filterPaused;
        filterSettings.Enabled=true;
        filterError="";
        filterCheckAt=0;
        if(enabling) FilterChanged();
        else
        {
            StopFilter(false);
            SyncFilterPage();
        }
    }

    void UpdateFilterToggle()
    {
        if(filterToggle==null || filterStatus==null) return;
        bool enabled=filterSettings.Enabled;
        bool failed=filterError.Length!=0;
        bool paused=enabled && filterPaused && !failed;
        filterToggle.Text=failed ? "重试滤镜" : !enabled ? "启用滤镜" : paused ? "恢复滤镜" : "暂停滤镜";
        StyleMainAction(filterToggle,enabled && !paused && !failed);
        filterStatus.Text=failed ? "调色异常 · 已暂停" : !enabled ? "未启用 · 仅预览" :
            paused ? "已暂停 · 保持原色" : PreviewHud ? "对齐模式 · 切回 GMod 查看绿色标记" : "已启用 · 切回 GMod 生效";
        filterStatus.BackColor=failed ? ThemePalette.DangerSoft : paused ? ThemePalette.WarningSoft : ThemePalette.Surface;
        filterStatus.ForeColor=failed ? ThemePalette.Danger : paused ?
            (IsDark ? ThemePalette.Warning : Color.FromArgb(146,64,14)) : ThemePalette.TextPrimary;
    }

    string FilterConflict(int key)
    {
        return BindingConflict(0,key/16,key%16);
    }

    void RefreshFilterKeyHint()
    {
        string issue="";
        for(int i=0;i<2;i++)
        {
            int key=filterKeys[i];
            string name=CardKeyName(key);
            filterKeyButtons[i].Text=(i==0 ? "暂停 / 恢复   " :  "切换模式   ")+name;
            string reason=FilterConflict(key);
            if (filterUnavailable[i]) reason="被其他程序占用";
            if (reason.Length>0) issue+=name+" "+reason+"  ";
        }
        filterKeyHint.Text=filterError.Length>0 ? filterError : issue.Length>0 ? issue :
            hotkeysOff ? (hkRegistered[HK_TOGGLE_ID] ? "热键总开关已暂停，按 Ctrl+F10 恢复。" : "热键已暂停，请从工具栏恢复。") :
            "点击按键可改绑，仅游戏前台生效。滤镜会影响所有显示器。";
    }

    void EditFilterKey(int index)
    {
        int vk,mod;
        if (!CaptureKey(out vk,out mod,this,index==0 ? "暂停 / 恢复滤镜" : "切换自动 / 手动")) return;
        int[] keys=(int[])filterKeys.Clone();
        keys[index]=vk*16+mod;
        SetFilterKeys(keys);
    }

    void SetFilterKeys(int[] keys)
    {
        if (keys[0]==keys[1]) { toast.ShowText("两个滤镜动作不能使用同一按键"); return; }
        for(int i=0;i<2;i++)
        {
            if (keys[i]==filterKeys[i]) continue;
            if (!ValidFilterKey(keys[i])) { toast.ShowText("请选择组合键或 F1 至 F11，避开系统保留键"); return; }
            string reason=FilterConflict(keys[i]);
            if (reason.Length>0) { toast.ShowText(CardKeyName(keys[i])+" "+reason); return; }
        }
        ReleaseFilterKeys();
        int[] old=filterKeys;
        filterKeys=keys;
        if (!TrySaveSettings()) { filterKeys=old; toast.ShowText("快捷键未保存，已恢复原按键"); }
        for(int i=0;i<2;i++) filterUnavailable[i]=false;
        filterKeyRetryAt=0;
        RefreshFilterKeyHint();
    }

    void ReleaseFilterKeys()
    {
        for(int i=0;i<2;i++)
        {
            if (filterRegistered[i] && IsHandleCreated) Native.UnregisterHotKey(Handle,FilterKeyBase+i);
            filterRegistered[i]=false;
        }
    }

    void SyncFilterKeys()
    {
        long now=Stopwatch.GetTimestamp();
        if (now<filterKeyRetryAt) return;
        filterKeyRetryAt=now+2*Stopwatch.Frequency;
        for(int i=0;i<2;i++)
        {
            int key=filterKeys[i];
            if (filterRegistered[i] || FilterConflict(key).Length>0) continue;
            bool ok=Native.RegisterHotKey(Handle,FilterKeyBase+i,(uint)(0x4000|key%16),(uint)(key/16));
            filterRegistered[i]=ok;
            if (!ok && !filterUnavailable[i]) toast.ShowText(CardKeyName(key)+" 被占用，请在画面滤镜页改键");
            if (filterUnavailable[i]==ok)
            {
                filterUnavailable[i]=!ok;
                RefreshFilterKeyHint();
            }
        }
    }

    void HandleFilterKey(int index,long data)
    {
        int key=filterKeys[index];
        bool magpie;
        if (!filterRegistered[index] || !filterSettings.Enabled || isClosing || !Enabled || capturingKey || hotkeysOff ||
            filterError.Length!=0 || ((data>>16)&65535)!=key/16 || (data&15)!=key%16 ||
            FilterConflict(key).Length!=0 || GameFilter.Game(out magpie)==0) return;
        if (index==0)
        {
            ToggleFilter();
        }
        else
        {
            filterSettings.Automatic=!filterSettings.Automatic;
            FilterChanged();
        }
        toast.ShowText((filterPaused ? "滤镜已暂停 · " : "滤镜 · ")+filterSettings.ModeName);
    }

    void FilterChanged()
    {
        StopFilter(false);
        filterSaveAt=0;
        SyncFilterPage();
        SaveSettings();
    }

    void StopFilter(bool closing)
    {
        if (filterStop==null) return;
        filterStop.Set();
        if (!closing) return;
        filterWorker.WaitForExit(800);
        filterWorker.Dispose();
        filterStop.Dispose();
        filterWorker=null;
        filterStop=null;
    }

    IntPtr filterForeground;
    void TickFilter()
    {
        if (isClosing || filterToggle==null) return;
        long now=Stopwatch.GetTimestamp();
        if (filterSaveAt!=0 && now>=filterSaveAt) FilterChanged();
        if (filterWorker!=null && filterWorker.HasExited)
        {
            int code=filterWorker.ExitCode;
            StopFilter(true);
            if (code!=0)
            {
                filterError=code==2 ? "检测到其他调色效果，已暂停。关闭冲突后请重新启用。" :
                    code==6 ? "HUD 保护显示失败，请关闭该选项后重试。" :
                    code==5 ? "画面采样失败或耗时过长，请切回游戏后重试。" :
                    code==4 ? "颜色恢复失败，请检查系统颜色设置。" : "Windows 滤镜不可用，请重新启用或查看日志。";
                Native.Log("filter worker exit="+code);
                SyncFilterPage();
            }
        }
        if (!filterSettings.Enabled || filterError.Length>0)
        {
            filterInGame=false;
            filterCheckAt=0;
            ReleaseFilterKeys();
            StopFilter(false);
            return;
        }
        IntPtr fg=Native.GetForegroundWindow();
        if (now>=filterCheckAt || fg!=filterForeground)
        {
            bool magpie;
            filterForeground=fg;
            filterInGame=GameFilter.Game(out magpie)!=0;
            filterCheckAt=now+Stopwatch.Frequency/8;
            if (filterInGame && !hotkeysOff && !capturingKey && Enabled) SyncFilterKeys();
            else { ReleaseFilterKeys(); filterKeyRetryAt=0; }
        }
        if (!filterInGame || filterPaused || filterWorker!=null || filterSaveAt!=0) return;
        int[] values=filterSettings.Current;
        if (!PreviewHud && (filterSettings.Automatic ? filterSettings.AutoValues[0]==0 : values[0]==100 && values[1]==100 && values[2]==0 && values[3]==0 && values[4]==0)) return;
        try
        {
            string key=Guid.NewGuid().ToString("N");
            filterStop=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\RXFilter_"+key);
            using (var self=Process.GetCurrentProcess())
                filterWorker=Process.Start(new ProcessStartInfo(Application.ExecutablePath,
                    "--rx-filter "+self.Id+" "+key+" "+filterSettings.Encode()+(PreviewHud ? " --hud-preview" : filterHudEnabled ? " --breach-hud" : "")+(filterHudEnabled && filterHudFitEnabled ? " --fit-screen" : "")) { UseShellExecute=false, CreateNoWindow=true });
        }
        catch (Exception ex)
        {
            if (filterStop!=null) filterStop.Dispose();
            filterStop=null;
            filterError="滤镜进程启动失败，请重新启用或查看日志。";
            Native.LogWarn("filter",ex);
            SyncFilterPage();
        }
    }
}
