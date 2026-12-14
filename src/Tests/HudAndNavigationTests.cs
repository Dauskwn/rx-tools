using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WSize = Windows.Foundation.Size;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

public partial class MainForm
{
    static void TestHudAndNavigation(Action<string, bool, string> chk, string tmpDir)
    {
        var display = new Rectangle(-1280, 0, 1280, 720);
        var message = new Rectangle(-800, 56, 320, 44);
        var timerBox = new Rectangle(-730, 44, 180, 84);
        var movedToast = new Rectangle(Toast.AvoidTimer(display, message, timerBox), message.Size);
        chk("副屏提示框避让计时与事件，隐藏倒计时恢复原位", !movedToast.IntersectsWith(timerBox) && display.Contains(movedToast)
            && Toast.AvoidTimer(display, message, Rectangle.Empty) == message.Location, "");
        var nStd = TimerChainPreset.CreateDefaultPresets()[1].Nodes;
        // ---- V1.9.0 HUD 渲染与下一事件预告 ----
        var next1 = TimerChainPreset.FindNextUpcomingNode(nStd, 960);
        var next2 = TimerChainPreset.FindNextUpcomingNode(nStd, 920);
        var nextNone = TimerChainPreset.FindNextUpcomingNode(nStd, 10);
        chk("倒计时下一事件预告 FindNextUpcomingNode",
            next1 != null && next1.LabelText == "15:00 轻收开门"
            && next2 != null && next2.LabelText == "14:30到13:30间 刷支援"
            && nextNone == null, "");

        string pngPath = Path.Combine(tmpDir, "alpha_cross.png");
        using (var srcPng = new Bitmap(16, 16, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        {
            for (int py = 0; py < 16; py++)
                for (int px = 0; px < 16; px++)
                    srcPng.SetPixel(px, py, Color.FromArgb(0, 0, 0, 0));
            srcPng.SetPixel(8, 8, Color.FromArgb(120, 0, 255, 0));
            srcPng.Save(pngPath, System.Drawing.Imaging.ImageFormat.Png);
        }
        using (Bitmap outPng = Overlay.PrepareCrosshairImage(pngPath))
        {
            chk("32-bit 准星 PrepareCrosshairImage 保留 PNG 半透明 Alpha",
                outPng != null && outPng.GetPixel(0, 0).A == 0 && outPng.GetPixel(8, 8).A == 120,
                outPng == null ? "null" : ("a=" + outPng.GetPixel(8, 8).A));
        }

        string bmpPath = Path.Combine(tmpDir, "opaque_cross.bmp");
        string managed = CrosshairImages.Store(tmpDir, CrosshairImages.Snapshot(pngPath));
        string duplicate = CrosshairImages.Store(tmpDir, CrosshairImages.Snapshot(pngPath));
        File.Delete(pngPath);
        using (var saved = Overlay.PrepareCrosshairImage(managed))
            chk("托管准星去重且删除原件后仍保留透明度", managed == duplicate && saved != null && saved.GetPixel(8, 8).A == 120, "");
        using (var srcBmp = new Bitmap(16, 16, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
        {
            for (int py = 0; py < 16; py++)
                for (int px = 0; px < 16; px++)
                    srcBmp.SetPixel(px, py, Color.Black);
            srcBmp.SetPixel(8, 8, Color.White);
            srcBmp.Save(bmpPath, System.Drawing.Imaging.ImageFormat.Bmp);
        }
        using (Bitmap outBmp = Overlay.PrepareCrosshairImage(bmpPath))
        {
            chk("32-bit 准星 PrepareCrosshairImage 不透明图自动抠底",
                outBmp != null && outBmp.GetPixel(0, 0).A == 0 && outBmp.GetPixel(8, 8).A == 255,
                outBmp == null ? "null" : ("corner=" + outBmp.GetPixel(0, 0).A + " center=" + outBmp.GetPixel(8, 8).A));
        }

        var secondary = new Rectangle(-1280,-200,1280,720);
        bool fits = true;
        for (int anchor = 0; anchor < CountdownOverlay.AnchorNames.Length; anchor++)
            foreach (int x in new[] { -1000, 0, 1000 })
                foreach (int y in new[] { -1000, 0, 1000 })
                    fits &= secondary.Contains(new Rectangle(CountdownOverlay.AnchorLocation(secondary,180,72,anchor,x,y),new Size(180,72)));
        chk("倒计时负坐标副屏和极端偏移均在屏内", fits && CountdownOverlay.AnchorLocation(secondary,180,72,1,0,24) == new Point(-730,-156), "");
        using (var ovDef = new Overlay())
        using (var cdDef = new CountdownOverlay())
        {
            chk("HUD 默认外观与语义色板检查",
                ovDef.OutlineWidth == 1 && ovDef.OpacityPct == 100
                && !cdDef.UseCardStyle
                && !ThemePalette.Accent.IsEmpty
                && !ThemePalette.Success.IsEmpty
                && !ThemePalette.Danger.IsEmpty
                && ThemePalette.Success.ToArgb() != ThemePalette.Danger.ToArgb(), "");
        }

    }
}
