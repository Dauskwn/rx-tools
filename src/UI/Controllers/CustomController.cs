using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

public partial class MainForm
{
    readonly CustomStore cardStore;
    readonly ImageStore imageStore;
    int customSampleVer;
    internal bool CardListMode;
    internal Action RefreshCardView;
    internal readonly List<string> RecentCards = new List<string>();
    internal bool RememberCards = true;
    internal event Action RecentCardsChanged;

    internal void RememberCardCopy(string id)
    {
        if (!RememberCards || string.IsNullOrEmpty(id)) return;
        RecentCards.Remove(id);
        RecentCards.Insert(0, id);
        if (RecentCards.Count > 50) RecentCards.RemoveAt(50);
        if (RecentCardsChanged != null) RecentCardsChanged();
    }

    internal void ClearRecentCards()
    {
        RecentCards.Clear();
        if (RecentCardsChanged != null) RecentCardsChanged();
    }
    internal void SetCardView(bool list)
    {
        CardListMode = list;
        SaveSettings();
    }

    Panel BuildCustomPage()
    {
        var dialog = new ImageDialog(this, paths, imageStore, TrackFont, ThemeDialog);
        var view = new CustomPage(this, paths, cardStore, imageStore, dialog, toast);
        return view.Build();
    }

    internal bool CopyCustomEntry(string title, string rawBody, bool forceStaticBitmap, string id)
    {
        int kind;
        string imgSrc;
        if (!CustomBody.ParseCustomBody(rawBody, out kind, out imgSrc))
        {
            if (!CopyToClipboard(title, rawBody)) return false;
            RememberCardCopy(id);
            return true;
        }

        if (kind == 1)
        {
            string fullPath = paths.ResolveLocalImagePath(imgSrc);
            if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
            {
                if (toast != null) toast.ShowText("找不到本地图片文件：" + imgSrc);
                return false;
            }
            if (ImageClipboard.CopyImageFile(fullPath))
            {
                if (toast != null)
                {
                    toast.ShowText(ImageService.IsGifSource(fullPath)
                        ? ("已复制静态首帧：" + title + "（发动图请改用图床直链）")
                        : ("已复制图片：" + title));
                }
            }
            else { toast.ShowText("复制图片失败，请检查文件格式或剪贴板占用"); return false; }
        }
        else if (kind == 2)
        {
            if (forceStaticBitmap)
            {
                string cp = paths.GetRemoteCachePath(imgSrc);
                if (!File.Exists(cp))
                {
                    if (toast != null) toast.ShowText("图片尚未缓存完成，请稍候重试");
                    return false;
                }
                if (ImageClipboard.CopyImageFile(cp))
                {
                    if (toast != null) toast.ShowText("已复制静态图片：" + title);
                    RememberCardCopy(id);
                    return true;
                }
                else if (toast != null) toast.ShowText("复制图片失败，请检查剪贴板占用");
                return false;
            }

            if (TrySetClipboardText(imgSrc))
            {
                bool gif = ImageService.IsGifSource(imgSrc);
                if (toast != null)
                {
                    toast.ShowText(gif
                        ? ("已复制动图直链：" + title)
                        : ("已复制图片直链：" + title));
                }
            }
            else { toast.ShowText("复制失败：剪贴板正被其它软件占用"); return false; }
        }
        RememberCardCopy(id);
        return true;
    }

    void EnsureBuiltinImageSamples()
    {
        try
        {
            if (customSampleVer >= CustomSamples.BUILTIN_IMAGE_SAMPLE_VER || string.IsNullOrEmpty(paths.Root))
                return;

            bool added, allReady;
            if (!cardStore.MergeSamples(out added, out allReady))
            {
                Native.Log("builtin image samples save failed; deferring CustomSampleVer bump");
                return;
            }
            if (added)
            {
                RebuildCustomPage();
                Native.Log("builtin image samples injected");
            }
            if (allReady)
            {
                customSampleVer = CustomSamples.BUILTIN_IMAGE_SAMPLE_VER;
                SaveSettings();
            }
        }
        catch (Exception ex)
        {
            Native.Log("ensure builtin image samples fail: " + ex.Message);
        }
    }

    void RebuildCustomPage()
    {
        try
        {
            bool wasActive = (activeNavKey == "custom");
            Control old;
            if (navPages.TryGetValue("custom", out old) && old != null)
            {
                if (old.Parent != null) old.Parent.Controls.Remove(old);
                ForgetOrigColors(old);
                old.Dispose();
            }
            customPage = BuildCustomPage();
            string navGroup = "文本工具";
            RegisterNavPage("custom", "自定义复制", navGroup, NavIconKind.Bookmark, cardStore.Count, customPage);
            ThemeControlTree(customPage);
            if (wasActive) SwitchNavPage("custom");
            UpdateNavBadges();
        }
        catch (Exception ex) { Native.Log("rebuild custom page fail: " + ex.Message); }
    }
}
