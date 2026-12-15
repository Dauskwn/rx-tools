using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Windows.Media.Core;
using Windows.Media.Playback;

internal sealed class AddonAudio : IDisposable
{
    // 同一美化包可能有多个同名广播，始终按相对路径定位。
    internal static List<string> Tracks(AddonLibrary.Pack pack)
    {
        var tracks = new List<string>();
        foreach (string path in pack.Files)
        {
            if (!path.StartsWith(@"sound\",StringComparison.OrdinalIgnoreCase)) continue;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".ogg" || ext == ".mp3" || ext == ".wav") tracks.Add(path);
        }
        tracks.Sort(StringComparer.OrdinalIgnoreCase);
        return tracks;
    }

    internal static string Label(string path)
    {
        string key = path.ToLowerInvariant();
        string name = Path.GetFileNameWithoutExtension(key);
        if (key.Contains(@"\scp_contained\")) return "SCP-" + name.ToUpperInvariant() + " 收容";
        if (key.Contains(@"\generators\")) return "发电机 " + name.Replace("of", "/");
        if (key.Contains(@"\a_5k\")) return "5K 广播";
        if (key.Contains(@"\lhz_decont\")) return "轻收容清洗";
        if (key.Contains("nuke") || key.Contains("warhead")) return "核弹";
        if (key.Contains("decont") || key.Contains("decon_")) return "设施清洗";
        if (key.Contains("ntf")) return "九尾狐";
        if (key.Contains("nu7") || name == "hammer_down") return "落锤";
        if (key.Contains("goc")) return "GOC";
        if (key.Contains("gru")) return "GRU";
        if (key.Contains(@"\scaner\")) return "设施扫描";
        if (key.Contains(@"\intercom\")) return "广播";
        return "音频";
    }

    internal static string LocalFile(AddonLibrary.Pack pack,string path)
    {
        if (!pack.Files.Contains(path) || Path.IsPathRooted(path) || path.Contains(":") ||
            !path.StartsWith(@"sound\",StringComparison.OrdinalIgnoreCase)) throw new IOException("无效的音频路径。");
        string dir = Path.GetFullPath(pack.Dir);
        string file = Path.GetFullPath(Path.Combine(dir,path));
        if (!file.StartsWith(dir+"\\",StringComparison.OrdinalIgnoreCase) || new Uri(file).IsUnc)
            throw new IOException("仅支持本地美化包内的音频。");
        for (string item = file; item != null; item = Path.GetDirectoryName(item))
            if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0) throw new IOException("无法试听链接文件。");
        return file;
    }

    readonly SynchronizationContext ui;
    readonly Action<string> finished;
    MediaPlayer player;
    MediaSource source;
    bool disposed;

    internal AddonAudio(Action<string> finished)
    {
        this.finished = finished;
        ui = SynchronizationContext.Current ?? new System.Windows.Forms.WindowsFormsSynchronizationContext();
    }

    internal void Play(string file,double volume)
    {
        if (disposed) throw new ObjectDisposedException("AddonAudio");
        Stop();
        try
        {
            player = new MediaPlayer();
            player.AutoPlay = false;
            player.Volume = volume;
            player.IsMuted = volume == 0;
            player.CommandManager.IsEnabled = false;
            player.MediaEnded += Ended;
            player.MediaFailed += Failed;
            source = MediaSource.CreateFromUri(new Uri(file));
            player.Source = source;
            player.Play();
        }
        catch { Stop(); throw; }
    }

    internal void SetVolume(double volume)
    {
        if (player == null) return;
        player.Volume = volume;
        player.IsMuted = volume == 0;
    }

    internal struct Progress
    {
        internal TimeSpan Position, Duration;
        internal bool CanPause, CanSeek, Paused;
    }

    internal Progress ReadProgress()
    {
        if (player == null) return new Progress();
        var session = player.PlaybackSession;
        var state = session.PlaybackState;
        var duration = session.NaturalDuration;
        return new Progress {
            Duration = duration, Position = session.Position,
            Paused = state == MediaPlaybackState.Paused,
            CanPause = state == MediaPlaybackState.Playing && session.CanPause,
            CanSeek = duration > TimeSpan.Zero && session.CanSeek
        };
    }

    internal void TogglePause()
    {
        var progress = ReadProgress();
        if (progress.Paused) player.Play();
        else if (progress.CanPause) player.Pause();
    }

    internal void Seek(TimeSpan position)
    {
        var progress = ReadProgress();
        if (!progress.CanSeek) return;
        player.PlaybackSession.Position = position < TimeSpan.Zero ? TimeSpan.Zero :
            position > progress.Duration ? progress.Duration : position;
    }

    void Ended(MediaPlayer sender,object args) { Complete(sender,null); }
    void Failed(MediaPlayer sender,MediaPlayerFailedEventArgs args) { Complete(sender,"播放失败，请检查音频文件及系统解码支持。"); }
    void Complete(MediaPlayer sender,string error)
    {
        // 关闭、切歌后，旧播放器的异步回调不得影响当前曲目。
        try
        {
            ui.Post(delegate {
                if (disposed || !Object.ReferenceEquals(player,sender)) return;
                Stop(); finished(error);
            },null);
        }
        catch (InvalidOperationException) { /* 主窗口已退出 */ }
    }

    internal void Stop()
    {
        var old = player;
        var media = source;
        player = null; source = null;
        try
        {
            if (old != null) using (old)
            {
                old.MediaEnded -= Ended;
                old.MediaFailed -= Failed;
            }
        }
        catch (Exception ex) { Native.LogWarn("AddonAudio.Stop",ex); }
        finally { if (media != null) media.Dispose(); }
    }

    public void Dispose() { disposed = true; Stop(); }
}
