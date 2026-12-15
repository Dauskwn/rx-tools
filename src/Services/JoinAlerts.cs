using System;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Text.RegularExpressions;
using System.Threading;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;

internal sealed class JoinAlerts
{
    internal bool Start, End, Wait, Desktop;
    internal int Minutes = 1, WaitMinutes = 8, Scope;
    internal string ConnectSound = "system", RoundSound = "system";
    internal bool Enabled { get { return Start || End; } }

    internal void Save(SettingsStore ini)
    {
        ini.Set("LastRoundStart", Start ? 1 : 0);
        ini.Set("LastRoundEnd", End ? 1 : 0);
        ini.Set("LastRoundMinutes", Minutes);
        ini.Set("LastRoundScope", Scope);
        ini.Set("LastRoundDesktop", Desktop ? 1 : 0);
        ini.Set("LastRoundWait", Wait ? 1 : 0);
        ini.Set("LastRoundWaitMinutes", WaitMinutes);
        ini.Set("JoinConnectSound", ConnectSound);
        ini.Set("JoinRoundSound", RoundSound);
    }

    internal bool Read(string key, string value)
    {
        int n;
        int.TryParse(value, out n);
        switch (key)
        {
            case "LastRoundStart": Start = value == "1"; break;
            case "LastRoundEnd": End = value == "1"; break;
            case "LastRoundWait": Wait = value == "1"; break;
            case "LastRoundMinutes": if (n >= 1 && n <= 15) Minutes = n; break;
            case "LastRoundWaitMinutes": if (n >= 1 && n <= 18) WaitMinutes = n; break;
            case "LastRoundDesktop": Desktop = value == "1"; break;
            case "LastRoundScope": Scope = n == 1 || n == 3 ? n : 0; break;
            case "JoinConnectSound": ConnectSound = SoundKey(value); break;
            case "JoinRoundSound": RoundSound = SoundKey(value); break;
            default: return false;
        }
        return true;
    }

    internal static readonly string[] Presets = { "gura-a", "mc-levelup", "steel-pipe" };

    internal static string SoundKey(string key)
    {
        return key == "off" || Array.IndexOf(Presets,key)>=0 || Regex.IsMatch(key, @"\A[0-9a-f]{64}\z") ? key : "system";
    }

    internal static byte[] ReadWave(string path)
    {
        using (var file = File.OpenRead(path))
        using (var reader = new BinaryReader(file))
        {
            if (file.Length > 4 * 1024 * 1024) throw new InvalidDataException("提示音超过 4 MB。");
            byte[] bytes = reader.ReadBytes((int)file.Length);
            ValidateWave(bytes);
            return bytes;
        }
    }

    internal static void ValidateWave(byte[] bytes)
    {
        using (var file = new MemoryStream(bytes, false))
        using (var reader = new BinaryReader(file))
        {
            if (file.Length < 44 || file.Length > 4 * 1024 * 1024 || reader.ReadUInt32() != 0x46464952
                || reader.ReadUInt32() != file.Length - 8 || reader.ReadUInt32() != 0x45564157)
                throw new InvalidDataException("请选择不超过 4 MB 的 PCM WAV 文件。");
            int rate = 0, block = 0;
            bool found = false;
            while (file.Position + 8 <= file.Length)
            {
                uint tag = reader.ReadUInt32(), size = reader.ReadUInt32();
                long next = file.Position + size + size % 2;
                if (next > file.Length) break;
                if (tag == 0x20746d66)
                {
                    if (rate != 0 || size < 16 || reader.ReadUInt16() != 1) break;
                    int channels = reader.ReadUInt16(), hz = reader.ReadInt32();
                    rate = reader.ReadInt32();
                    block = reader.ReadUInt16();
                    int bits = reader.ReadUInt16();
                    if (channels < 1 || channels > 2 || hz < 8000 || hz > 192000 || (bits != 8 && bits != 16)
                        || block != channels * bits / 8 || rate != hz * block) break;
                }
                if (tag == 0x61746164)
                {
                    if (found || rate == 0 || size == 0 || size > 15 * rate || size % block != 0) break;
                    found = true;
                }
                file.Position = next;
                if (found && next == file.Length) return;
            }
            throw new InvalidDataException("请选择 15 秒以内的 8/16 位 PCM WAV 短音效。");
        }
    }

    internal static string ImportWave(string root, string source)
    {
        byte[] wave = ReadWave(source);
        return StoreWave(root, wave);
    }

    static void WaitForAudio(Windows.Foundation.IAsyncInfo operation)
    {
        var clock=Stopwatch.StartNew();
        while (operation.Status==Windows.Foundation.AsyncStatus.Started)
        {
            if (clock.ElapsedMilliseconds>15000) { operation.Cancel(); throw new OperationCanceledException(); }
            Thread.Sleep(10);
        }
    }

    internal static string ImportAudio(string root,string path)
    {
        string ext=Path.GetExtension(path).ToLowerInvariant();
        if (ext==".wav") return ImportWave(root,path);
        if (ext!=".mp3" && ext!=".m4a" && ext!=".flac") throw new InvalidDataException("请选择 PCM WAV、MP3、M4A 或 FLAC 文件。");
        if (new FileInfo(path).Length>4*1024*1024) throw new InvalidDataException("提示音超过 4 MB。");
        byte[] wave;
        try
        {
            var source=Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)); WaitForAudio(source);
            var open=source.GetResults().OpenReadAsync(); WaitForAudio(open);
            using (var input=open.GetResults())
            using (var output=new InMemoryRandomAccessStream())
            {
                var profile=MediaEncodingProfile.CreateWav(AudioEncodingQuality.Medium);
                profile.Audio=AudioEncodingProperties.CreatePcm(44100,1,16);
                // Decode one second beyond the limit so ValidateWave rejects long clips instead of silently trimming them.
                var converter=new MediaTranscoder { TrimStopTime=TimeSpan.FromSeconds(16) };
                var prepare=converter.PrepareStreamTranscodeAsync(input,output,profile); WaitForAudio(prepare);
                var job=prepare.GetResults();
                if (!job.CanTranscode) throw new NotSupportedException();
                var convert=job.TranscodeAsync(); WaitForAudio(convert); convert.GetResults();
                if (output.Size>4*1024*1024) throw new InvalidDataException("转换后的音效过大。");
                output.Seek(0);
                using (var reader=new DataReader(output))
                {
                    var read=reader.LoadAsync((uint)output.Size); WaitForAudio(read);
                    wave=new byte[read.GetResults()]; reader.ReadBytes(wave); reader.DetachStream();
                }
            }
        }
        catch (OperationCanceledException) { throw new IOException("音频转换超时，请换用较短的音频。"); }
        catch (Exception ex) { throw new IOException("Windows 无法转换此音频，请检查文件和系统解码支持，或改用 PCM WAV。",ex); }
        return StoreWave(root,wave);
    }

    static string WavePath(string root, string id, bool create)
    {
        if (!Regex.IsMatch(id, @"\A[0-9a-f]{64}\z")) throw new InvalidDataException("提示音编号无效。");
        string dir = Path.Combine(root, "sounds");
        if (create) Directory.CreateDirectory(dir);
        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new IOException("提示音目录不能为链接。");
        string path = Path.Combine(dir, id + ".wav");
        try
        {
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new IOException("提示音不能为链接或目录。");
        }
        catch (FileNotFoundException) { if (!create) throw; }
        return path;
    }

    internal static byte[] StoredWave(string root, string id)
    {
        byte[] wave = ReadWave(WavePath(root, id, false));
        if (MainForm.Sha256Bytes(wave) != id) throw new InvalidDataException("提示音校验失败。");
        return wave;
    }

    internal static string StoreWave(string root, byte[] wave)
    {
        ValidateWave(wave);
        string id = MainForm.Sha256Bytes(wave);
        string path = WavePath(root, id, true);
        if (File.Exists(path)) { StoredWave(root, id); return id; }
        if (!TextFile.AtomicWrite(path,
            delegate(Stream s) { s.Write(wave, 0, wave.Length); })) throw new IOException("无法保存提示音，请检查目录权限。");
        return id;
    }

    internal static Stream OpenSound(string root,string key)
    {
        if (Array.IndexOf(Presets,key)<0) return new MemoryStream(StoredWave(root,key),false);
        var stream=typeof(JoinAlerts).Assembly.GetManifestResourceStream(key+".wav");
        if (stream==null) throw new InvalidDataException("未找到内置提示音。");
        return stream;
    }

    internal static void Play(string root, string key, bool round)
    {
        if (key == "off") return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                if (SoundKey(key) != "system")
                {
                    using (var stream = OpenSound(root,key))
                    using (var player = new SoundPlayer(stream)) player.PlaySync();
                    return;
                }
            }
            catch (Exception ex) { Native.LogWarn("join sound fallback", ex); }
            try { (round ? SystemSounds.Exclamation : SystemSounds.Asterisk).Play(); } catch { }
        });
    }
}

// 每个地址各自记录提醒。超时、空闲、回放旧快照均不能代表新一轮。
internal sealed class LastRoundWatch
{
    bool started, ending;
    long failedSince, recoveredAt, recoveredUpdate;
    int failures;

    internal void ResetQueries() { failedSince = 0; failures = 0; }

    bool BeforeRecovery(ServerRoundState state)
    {
        return recoveredAt > 0 && (state.ReceivedTicks <= recoveredAt || (recoveredUpdate > 0 && state.UpdatedAt <= recoveredUpdate));
    }

    internal int Notice(ServerRoundState state, long now, JoinAlerts options, bool selected)
    {
        if (state == null || !state.Fresh(now) || state.RoundsLeft < 0) return 0;
        if (state.RoundsLeft > 0)
        {
            started = ending = false;
            ResetQueries();
            recoveredUpdate = recoveredAt = 0;
            return 0;
        }
        if (!selected || state.RoundPhase == "空闲" || BeforeRecovery(state)) return 0;
        if (state.RoundPhase == "准备阶段")
        {
            if (!options.Start || started) return 0;
            started = true;
            return 1;
        }
        int sec = state.GetLiveRemainSec(now);
        if (state.RoundPhase == "回合结束" || sec == 0) { started = ending = true; return 0; }
        if (sec < 0) return 0;
        if (options.End && sec <= options.Minutes * 60 && !ending)
        {
            started = ending = true;
            return 2;
        }
        if (options.Start && !started) { started = true; return 1; }
        return 0;
    }

    internal bool Hold(ServerRoundState state, long now, JoinAlerts options)
    {
        if (!options.Wait || state == null || !state.Fresh(now) || state.RoundsLeft != 0
            || state.RoundPhase == "空闲" || state.RoundPhase == "准备阶段") return false;
        if (BeforeRecovery(state)) return false;
        int sec = state.GetLiveRemainSec(now);
        return state.RoundPhase == "回合结束" || (sec >= 0 && sec < options.WaitMinutes * 60);
    }

    // 结束阶段的过渡计时走完后才可释放旧快照。5K 的回合中 00:00 不代表结束。
    internal void ObserveQuery(ServerRoundState state, long now, bool success)
    {
        if (state == null || state.RoundsLeft != 0 || !state.Fresh(now)
            || (state.RoundPhase != "回合结束" && (state.Is5KMode || state.GetLiveRemainSec(now) != 0)))
        { ResetQueries(); return; }
        if (!success) { if (failures++ == 0) failedSince = now; return; }
        if (failures >= 2 && now - failedSince >= 5L * Stopwatch.Frequency && state.GetLiveRemainSec(now) <= 0)
        { recoveredAt = now; recoveredUpdate = state.UpdatedAt; }
        ResetQueries();
    }
}
