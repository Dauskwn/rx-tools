using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

public partial class MainForm
{
    bool addonDualView;

    void ShowAddonModel(Form owner,AddonLibrary.Pack pack,List<string> models)
    {
        using (var form=AddonWindow("模型预览 · "+pack.Name,672,502))
        using (var tip=new ToolTip())
        using (var timer=new System.Windows.Forms.Timer { Interval=42 })
        {
            var pick=new ThemedComboBox { Left=16, Top=14, Width=466, DropDownWidth=640, MaxDropDownItems=10, AccessibleName="预览模型" };
            var views=new RxSegmentedControl { Left=492, Top=11, Width=164, Height=32, Items=new[] { "单视角", "双视角" }, AccessibleName="预览视角" };
            views.SetSelectedSilent(addonDualView ? 1 : 0);
            var picture=new PictureBox { Left=16, Top=52, Width=640, Height=394, BackColor=Color.FromArgb(56,67,83), SizeMode=PictureBoxSizeMode.Zoom };
            var status=new Label { Left=16, Top=456, Width=430, Height=44, AutoEllipsis=true, UseMnemonic=false };
            var reset=new ToolActionButton { Left=452, Top=456, Width=104, Height=32, Text="重置视角", Enabled=false };
            tip.SetToolTip(picture,"左键旋转，右键平移，滚轮缩放，双击复位\r\nW/S 推近拉远，A/D 左右移动，空格上升，Ctrl 下降");
            picture.Cursor=Cursors.Hand;
            var close=new Button { Left=564, Top=456, Width=92, Height=32, Text="关闭", DialogResult=DialogResult.Cancel };
            form.Controls.AddRange(new Control[] { pick,views,picture,status,reset,close });
            form.CancelButton=close;
            pick.Items.AddRange(models.ToArray());
            AddonModel current=null;
            string caption="";
            double yaw=0,pitch=0;
            float zoom=1,panX=0,panY=0;
            bool moving=false,panning=false,drawing=false,dirty=false;
            Point previous=Point.Empty;
            Action<Bitmap> display=delegate(Bitmap next) {
                var old=picture.Image; picture.Image=next;
                if (old!=null) old.Dispose();
            };
            Action request=delegate { if (current!=null) { dirty=true; timer.Start(); } };
            var held=new HashSet<Keys>();
            var clock=new System.Diagnostics.Stopwatch();
            Action stopKeys=delegate {
                if (held.Count==0) return;
                held.Clear(); clock.Reset(); request();
            };
            Action<float,float> pan=delegate(float dx,float dy) {
                float limit=Math.Max(.49f,(zoom-1)*.5f);
                panX=Math.Max(-limit,Math.Min(limit,panX+dx/(addonDualView ? AddonModel.Width : 2*AddonModel.Width)));
                panY=Math.Max(-limit,Math.Min(limit,panY+dy/AddonModel.Height));
            };
            Action<double> zoomBy=delegate(double factor) {
                zoom=(float)Math.Max(.4,Math.Min(3,zoom*factor));
                pan(0,0);
            };
            Action<float> move=delegate(float seconds) {
                int forward=(held.Contains(Keys.W)?1:0)-(held.Contains(Keys.S)?1:0);
                int right=(held.Contains(Keys.D)?1:0)-(held.Contains(Keys.A)?1:0);
                int up=(held.Contains(Keys.Space)?1:0)-(held.Contains(Keys.ControlKey)?1:0);
                float oldZoom=zoom,oldX=panX,oldY=panY;
                if (forward!=0) zoomBy(Math.Pow(2,forward*seconds));
                // Camera translation moves the projected model in the opposite direction.
                float step=seconds*(right!=0 && up!=0 ? 170f : 240f);
                pan(-right*step,up*step);
                if (oldZoom!=zoom || oldX!=panX || oldY!=panY) request();
            };
            form.KeyPreview=true;
            form.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if (current==null || pick.DroppedDown || e.Alt) return;
                Keys key=e.KeyCode;
                if (key!=Keys.W && key!=Keys.A && key!=Keys.S && key!=Keys.D && key!=Keys.Space && key!=Keys.ControlKey) return;
                e.SuppressKeyPress=true;
                if (!held.Add(key)) return;
                if (held.Count==1) { clock.Restart(); move(.035f); timer.Start(); }
            };
            form.KeyUp+=delegate(object sender,KeyEventArgs e) {
                if (!held.Remove(e.KeyCode)) return;
                e.Handled=true;
                if (held.Count==0) { clock.Reset(); request(); }
            };
            pick.DropDown+=delegate { stopKeys(); };
            views.SelectedIndexChanged+=delegate {
                addonDualView=views.SelectedIndex==1;
                request(); SaveSettings();
            };
            timer.Tick+=delegate {
                if (held.Count!=0)
                {
                    float seconds=Math.Min(.1f,clock.ElapsedMilliseconds/1000f);
                    clock.Restart(); move(seconds);
                }
                if (drawing) return;
                if (held.Count==0) timer.Stop();
                if (!dirty || current==null) return;
                drawing=true; dirty=false;
                var renderer=current; double a=yaw,b=pitch; float scale=zoom; bool draft=moving || held.Count!=0;
                bool dual=addonDualView; float offsetX=panX,offsetY=panY;
                ThreadPool.QueueUserWorkItem(delegate {
                    Bitmap frame=null; string error=null;
                    try { lock (AddonModel.Gate) frame=renderer.Frame(a,b,scale,draft,dual,offsetX,offsetY); }
                    catch (Exception ex) { error=ex.Message; }
                    try { BeginInvoke((MethodInvoker)delegate {
                        drawing=false;
                        if (form.IsDisposed || current!=renderer || dual!=addonDualView) { if (frame!=null) frame.Dispose(); return; }
                        if (frame!=null) display(frame);
                        status.Text=error ?? (caption+" · "+(int)Math.Round(scale*100)+"%");
                    }); }
                    catch (InvalidOperationException) { if (frame!=null) frame.Dispose(); }
                });
            };
            picture.MouseDown+=delegate(object sender,MouseEventArgs e) {
                if (current==null || moving || (e.Button!=MouseButtons.Left && e.Button!=MouseButtons.Right)) return;
                panning=e.Button==MouseButtons.Right;
                picture.Cursor=panning ? Cursors.SizeAll : Cursors.Hand;
                previous=e.Location; moving=true; picture.Capture=true; picture.Focus();
            };
            picture.MouseMove+=delegate(object sender,MouseEventArgs e) {
                if (!moving) return;
                int dx=e.X-previous.X,dy=e.Y-previous.Y;
                if (panning) pan(dx,dy);
                else { yaw-=dx*.012; pitch+=dy*.012; }
                previous=e.Location; request();
            };
            Action finishDrag=delegate {
                if (!moving) return;
                moving=panning=false; picture.Capture=false; picture.Cursor=Cursors.Hand; request();
            };
            picture.MouseCaptureChanged+=delegate { if (!picture.Capture) finishDrag(); };
            picture.MouseUp+=delegate { finishDrag(); };
            form.Deactivate+=delegate { stopKeys(); finishDrag(); };
            picture.MouseWheel+=delegate(object sender,MouseEventArgs e) {
                zoomBy(Math.Pow(1.15,e.Delta/120.0)); request();
            };
            reset.Click+=delegate { stopKeys(); finishDrag(); yaw=pitch=0; panX=panY=0; zoom=1; request(); };
            picture.DoubleClick+=delegate { reset.PerformClick(); };
            CancellationTokenSource pending=null;
            bool selecting=false;
            Action<string> load=delegate(string requested) {
                if (pending!=null) { pending.Cancel(); pending.Dispose(); pending=null; }
                stopKeys(); finishDrag(); timer.Stop(); current=null; dirty=false; yaw=pitch=0; panX=panY=0; zoom=1; reset.Enabled=false;
                display(null);
                pending=new CancellationTokenSource();
                var token=pending.Token;
                bool dual=addonDualView;
                status.Text="正在生成模型预览…";
                ThreadPool.QueueUserWorkItem(delegate {
                    string key=requested, message;
                    Bitmap result=null; AddonModel model=null;
                    try
                    {
                        lock (AddonModel.Gate)
                        {
                            token.ThrowIfCancellationRequested();
                            model=new AddonModel(pack,token);
                            key=key ?? model.MainModel();
                            result=model.Render(key,dual);
                            string mode=model.Clustered ? "简化预览" : model.DetailLevel>0 ? "简化预览 · LOD "+model.DetailLevel : "默认外观";
                            message=mode+" · "+(model.Framing=="正反面" ? "平面" : model.Framing)+" · "+model.Triangles.ToString("N0")+" 个三角面"+
                                (model.Missing>0 ? " · "+model.Missing+" 个材质未读取，已用灰色代替" : "");
                        }
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception ex) { message="预览失败："+ex.Message; }
                    if (token.IsCancellationRequested) { if (result!=null) result.Dispose(); return; }
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate {
                            if (token.IsCancellationRequested || form.IsDisposed) { if (result!=null) result.Dispose(); return; }
                            selecting=true;
                            try { pick.SelectedItem=key; } finally { selecting=false; }
                            status.Text=message;
                            if (result==null) return;
                            caption=message; current=model; reset.Enabled=true;
                            if (dual==addonDualView) display(result);
                            else { result.Dispose(); request(); }
                        });
                    }
                    catch (InvalidOperationException) { if (result!=null) result.Dispose(); }
                });
            };
            pick.SelectedIndexChanged+=delegate { if (!selecting && pick.SelectedItem!=null) load((string)pick.SelectedItem); };
            form.Shown+=delegate { load(null); };
            try { ThemeDialog(form); form.ShowDialog(owner); }
            finally
            {
                if (pending!=null) { pending.Cancel(); pending.Dispose(); }
                timer.Stop(); current=null; display(null);
            }
        }
    }
}
