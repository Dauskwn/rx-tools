using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

// 仅从标准输出读取字节。落盘路径和文件类型始终由 AddonLibrary 决定。
internal static class AddonArchive
{
    sealed class Entry
    {
        internal string Name;
        internal long Size = -1;
        internal uint Crc;
        internal bool HasCrc, Folder;
    }

    static string FindReader()
    {
        foreach (var location in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            string root = Environment.GetFolderPath(location);
            if (String.IsNullOrEmpty(root)) continue;
            string exe = Path.Combine(root,"7-Zip","7z.exe");
            if (File.Exists(exe)) return exe;
        }
        throw new IOException("读取 RAR、7Z 或旧版工坊文件需要安装 7-Zip。");
    }

    internal static void ValidateArchivePath(string file)
    {
        if (string.IsNullOrEmpty(file) || file.EndsWith("\\", StringComparison.Ordinal) || !File.Exists(file))
            throw new IOException("压缩包路径无效或文件不存在。");
    }

    static void Run(string exe, string args, string file, Action<Stream> consume, bool prefixOnly=false)
    {
        ValidateArchivePath(file);
        var info = new ProcessStartInfo(exe, args + " -p- -sccUTF-8 -bse0 -bsp0 -- \"" + file + "\"") {
            WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardInput = true };
        using (var proc = Process.Start(info))
        {
            TimerCallback stop = delegate { try { if (!proc.HasExited) proc.Kill(); } catch (InvalidOperationException) {} catch (System.ComponentModel.Win32Exception) {} };
            using (var timer = new Timer(stop,null,120000,Timeout.Infinite))
            try
            {
                proc.StandardInput.Close();
                consume(proc.StandardOutput.BaseStream);
                if (prefixOnly) return;
                if (!proc.WaitForExit(5000) || proc.ExitCode != 0) throw new IOException("7-Zip 读取失败，请检查压缩包是否完整或有密码。");
            }
            finally { stop(null); }
        }
    }

    // Steam legacy files use LZMA-Alone. Browsing needs only a bounded directory prefix.
    internal static long DecodeLegacy(string path,Stream compressed,Stream output,bool browse)
    {
        var header=new BinaryReader(compressed);
        if (header.ReadByte()!=0x5d || header.ReadUInt32()>64*1024*1024)
            throw new InvalidDataException("旧版工坊文件的 LZMA 参数不受支持。");
        long length=header.ReadInt64();
        if (length<32 || length>AddonLibrary.MaxPack || compressed.Length>AddonLibrary.MaxPack)
            throw new InvalidDataException("旧版工坊文件长度未知或超过 2 GB。");
        long limit=browse?Math.Min(length,16*1024*1024+4096):length;
        // Steam appends the unpacked length and 0xBEEFCACE. Keep 7-Zip's strict exit check.
        compressed.Position=compressed.Length-8;
        bool wrapped=header.ReadUInt32()==length && header.ReadUInt32()==0xBEEFCACEU;
        string exe=FindReader(), temp=null;
        try
        {
            if (wrapped)
            {
                string copy=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".lzma");
                using (var dst=new FileStream(copy,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    temp=copy;
                    compressed.Position=0;
                    compressed.CopyTo(dst);
                    dst.SetLength(compressed.Length-8);
                }
            }
            Run(exe,"x -so -tlzma",temp??path,delegate(Stream input) {
                CopyLegacy(input,output,limit,length);
            },limit<length);
        }
        finally { if (temp!=null) { try { File.Delete(temp); } catch {} } }
        output.Position=0;
        return length;
    }

    static void CopyLegacy(Stream input,Stream output,long limit,long length)
    {
            byte[] buffer=new byte[65536];
            while (output.Position<limit)
            {
                int n=input.Read(buffer,0,(int)Math.Min(buffer.Length,limit-output.Position));
                if (n==0) throw new InvalidDataException("旧版工坊文件解压不完整。");
                output.Write(buffer,0,n);
            }
            if (limit==length && input.ReadByte()!=-1) throw new InvalidDataException("旧版工坊文件长度不符。");
    }

    static List<Entry> ReadList(Stream stream)
    {
        var result = new List<Entry>();
        long total = 0;
        using (var text = new MemoryStream())
        {
            byte[] buf = new byte[8192]; int n;
            while ((n = stream.Read(buf,0,buf.Length)) > 0)
            {
                if (text.Length + n > 8*1024*1024) throw new IOException("压缩包目录过大。");
                text.Write(buf,0,n);
            }
            string listing = new UTF8Encoding(false,true).GetString(text.ToArray()).Replace("\r\n","\n");
            foreach (string block in listing.Split(new[]{"\n\n"},StringSplitOptions.RemoveEmptyEntries))
            {
                var e = new Entry();
                foreach (string line in block.Split('\n'))
                {
                    int k = line.IndexOf(" = ",StringComparison.Ordinal);
                    if (k < 0) continue;
                    string value = line.Substring(k+3);
                    switch (line.Substring(0,k))
                    {
                        case "Path": e.Name = value; break;
                        case "Size":
                        {
                            long sz;
                            e.Size = Int64.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out sz) ? sz : -1;
                            break;
                        }
                        case "CRC": e.HasCrc = UInt32.TryParse(value,System.Globalization.NumberStyles.HexNumber,null,out e.Crc); break;
                        case "Folder": e.Folder |= value == "+"; break;
                        case "Attributes": e.Folder |= value.StartsWith("D", StringComparison.OrdinalIgnoreCase); break;
                        case "Encrypted": if (value == "+") throw new IOException("请先解密压缩包。"); break;
                        case "Symbolic Link": case "Hard Link": if (value.Length > 0) throw new IOException("不支持链接文件。"); break;
                    }
                }
                if (e.Folder) continue;
                if (String.IsNullOrEmpty(e.Name) || e.Size < 0 || e.Size > AddonLibrary.MaxFile || (total += e.Size) > AddonLibrary.MaxPack || result.Count >= 10000)
                    throw new IOException("压缩包清单异常，或超过单文件 512 MB、单包 2 GB 的限制。");
                if (e.Size > 0 && !e.HasCrc) throw new IOException("缺少文件校验信息，请解压后导入文件夹。");
                result.Add(e);
            }
        }
        return result;
    }

    static readonly uint[] Table = MakeTable();
    static uint[] MakeTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint c = i;
            for (int j = 0; j < 8; j++) c = (c & 1) == 0 ? c >> 1 : (c >> 1) ^ 0xedb88320U;
            table[i] = c;
        }
        return table;
    }

    // Both solid 7-Zip streams and GMA payloads concatenate files without boundaries.
    internal sealed class Part : Stream
    {
        readonly Stream input;
        readonly long length;
        long consumed;
        uint crc = UInt32.MaxValue;
        internal Part(Stream source, long size) { input = source; length = size; }
        public override bool CanRead { get { return true; } }
        public override bool CanWrite { get { return false; } }
        public override bool CanSeek { get { return false; } }
        public override long Length { get { return length; } }
        public override long Position { get { return consumed; } set { throw new NotSupportedException(); } }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Flush() {}
        public override void Write(byte[] buffer,int offset,int count) { throw new NotSupportedException(); }
        public override int Read(byte[] buffer,int offset,int count)
        {
            if (consumed == length || count == 0) return 0;
            int n = input.Read(buffer,offset,(int)Math.Min(count,length-consumed));
            if (n <= 0) throw new InvalidDataException("资源不完整，请检查压缩包。");
            for (int i = offset; i < offset+n; i++) crc = (crc >> 8) ^ Table[(crc ^ buffer[i]) & 255];
            consumed += n;
            return n;
        }
        internal void Finish(byte[] scratch, uint expected)
        {
            while (consumed < length) Read(scratch,0,scratch.Length);
            if (~crc != expected) throw new InvalidDataException("资源校验不一致，请解压后导入文件夹。");
        }
    }

    internal static void Read(string file, Action<string,Stream,long> accept)
    {
        string exe = FindReader();
        using (var archive = File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            string type = " -t7z";
            if (Path.GetExtension(file).Equals(".rar",StringComparison.OrdinalIgnoreCase))
            {
                var header = new byte[8];
                if (archive.Read(header,0,8) != 8) throw new InvalidDataException("RAR 文件不完整。");
                type = header[6] == 1 ? " -trar5" : " -trar";
            }
            List<Entry> entries = null;
            Run(exe,"l -slt -ba"+type,file,delegate(Stream s) { entries = ReadList(s); });
            Run(exe,"x -so"+type,file,delegate(Stream s) {
                // 固实压缩包仅解码一次；逐项核对边界和 CRC，避免目录顺序差异导致错配。
                byte[] scratch = new byte[65536];
                foreach (Entry e in entries)
                {
                    using (var part = new Part(s,e.Size))
                    {
                        accept(e.Name,part,e.Size);
                        part.Finish(scratch,e.Crc);
                    }
                }
                if (s.ReadByte() != -1) throw new InvalidDataException("压缩包与清单不一致。");
            });
        }
    }
}
