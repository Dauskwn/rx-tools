using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

internal sealed partial class AddonLibrary
{
    internal sealed class WorkshopItem
    {
        internal string FileName, Id, Title, Origin, Problem, Metadata;
        internal long Bytes;
        internal bool IndexReadable;
        internal int Models, Materials, Sounds, Other;
        internal readonly ImportReport Excluded=new ImportReport();
        internal int Count { get { return Models+Materials+Sounds; } }
        internal string Types
        {
            get
            {
                var kinds=new List<string>();
                if (Models>0) kinds.Add("模型");
                if (Materials>0) kinds.Add("材质");
                if (Sounds>0) kinds.Add("音频");
                return String.Join("、",kinds);
            }
        }
        internal bool Matches(string query)
        {
            var link=Regex.Match(query,@"[?&]id=([0-9]+)(?:[&#]|$)",RegexOptions.IgnoreCase);
            return link.Success ? Id==link.Groups[1].Value : Id.Contains(query) || Title.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
        }
    }

    sealed class GmaEntry
    {
        internal string Path;
        internal long Offset, Length;
        internal uint Crc;
    }

    static string GmaString(BinaryReader reader,int limit)
    {
        var data=new List<byte>();
        for (int i=0;i<=limit;i++)
        {
            byte b=reader.ReadByte();
            if (b==0) return Encoding.UTF8.GetString(data.ToArray());
            data.Add(b);
        }
        throw new InvalidDataException("GMA 字段过长。");
    }

    static string WorkshopId(string path)
    {
        var dir=new DirectoryInfo(Path.GetDirectoryName(path));
        if (dir.Parent!=null && dir.Parent.Name=="4000" && Regex.IsMatch(dir.Name,"^[0-9]{1,20}$")) return dir.Name;
        string name=Path.GetFileNameWithoutExtension(path);
        return dir.Name.Equals("workshop",StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(name,"^[0-9]{1,20}$") ? name : "";
    }

    // Metadata is advisory. Never probe a network/device path supplied by a sidecar.
    static void ReadSource(Pack pack,string file)
    {
        pack.SourceStatus="GMA 来源记录不可用";
        try
        {
            var parts=ReadSmall(file,8192).Split('\t');
            long length,ticks;
            if (parts.Length!=4 || !Int64.TryParse(parts[1],out length) || !Int64.TryParse(parts[2],out ticks) ||
                !Regex.IsMatch(parts[3],@"\A[0-9]{0,20}\z")) return;
            pack.WorkshopId=parts[3];
            string path=parts[0];
            if (!Regex.IsMatch(path,@"\A[A-Za-z]:\\[^:]+(?:\.gma|_legacy\.bin)\z",RegexOptions.IgnoreCase) ||
                new DriveInfo(path.Substring(0,1)).DriveType!=DriveType.Fixed || WorkshopId(path)!=parts[3]) return;
            pack.SourceStatus="GMA 源文件缺失或不可访问";
            var source=new FileInfo(path);
            for (var parent=source.Directory;parent!=null;parent=parent.Parent) Plain(parent.FullName);
            Plain(path);
            pack.SourceStatus=source.Length==length && source.LastWriteTimeUtc.Ticks==ticks ? null : "GMA 源文件有变化";
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
    }

    static bool LegacyGma(string file) { return file.EndsWith("_legacy.bin",StringComparison.OrdinalIgnoreCase); }

    static WorkshopItem ReadGma(string path,Batch batch,string stage)
    {
        Plain(path);
        var info=new WorkshopItem { FileName=path,Id=WorkshopId(path) };
        using (var file=File.OpenRead(path))
        {
            if (batch!=null) info.Metadata=path+"\t"+file.Length+"\t"+File.GetLastWriteTimeUtc(path).Ticks+"\t"+info.Id;
            if (!LegacyGma(path)) return ParseGma(info,file,file.Length,batch,stage);
            using (Stream decoded=batch==null ? (Stream)new MemoryStream() : new FileStream(Path.Combine(stage,"legacy.tmp"),
                FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose))
            {
                long size=AddonArchive.DecodeLegacy(path,file,decoded,batch==null);
                return ParseGma(info,decoded,size,batch,stage);
            }
        }
    }

    static WorkshopItem ParseGma(WorkshopItem info,Stream input,long sizeOnDisk,Batch batch,string stage)
    {
        using (var reader=new BinaryReader(input))
        {
            if (reader.ReadUInt32()!=0x44414d47 || reader.ReadByte()!=3) throw new InvalidDataException("不是支持的 GMA v3 文件。");
            input.Position=21;
            while (GmaString(reader,4096).Length!=0)
                if (input.Position>65536) throw new InvalidDataException("GMA 依赖清单过长。");
            string title=Regex.Replace(GmaString(reader,4096),@"[\p{C}\s]+"," ").Trim();
            if (title.Length==0) title=Path.GetFileNameWithoutExtension(info.FileName);
            info.Title=title.Length>180 ? title.Substring(0,180) : title;
            GmaString(reader,1024*1024); GmaString(reader,4096); reader.ReadUInt32();
            long total=0;
            var entries=new List<GmaEntry>();
            for (int i=1;;i++)
            {
                uint number=reader.ReadUInt32();
                if (number==0) break;
                if (number!=i || i>100000 || input.Position>16*1024*1024) throw new InvalidDataException("GMA 清单异常或过大。");
                string name=GmaString(reader,2048).Replace('\\','/');
                long size=reader.ReadInt64();
                uint crc=reader.ReadUInt32();
                if (size<0 || size>sizeOnDisk-total) throw new InvalidDataException("GMA 文件长度无效。");
                long offset=total;
                total+=size;
                if (!Resource.IsMatch(name))
                {
                    info.Other++;
                    (batch==null?info.Excluded:batch.Report).Ignore(name);
                    continue;
                }
                if (name.StartsWith("models/",StringComparison.OrdinalIgnoreCase)) info.Models++;
                else if (name.StartsWith("sound/",StringComparison.OrdinalIgnoreCase)) info.Sounds++;
                else info.Materials++;
                info.Bytes+=size;
                if (size>MaxFile) info.Problem="单文件超过 512 MB";
                if (batch!=null && info.Count<=10000) entries.Add(new GmaEntry { Path=name,Offset=offset,Length=size,Crc=crc });
            }
            long start=input.Position,tail=sizeOnDisk-start-total;
            // Some legacy game caches append a NUL after the four-byte archive checksum.
            if (tail==5)
            {
                input.Position=input.Length-1;
                if (input.Length<sizeOnDisk || input.ReadByte()==0) tail=4;
            }
            if (tail!=4 && tail!=0) throw new InvalidDataException("GMA 清单与文件长度不符。");
            info.IndexReadable = total > 0;
            if (info.Count==0) info.Problem="无可导入资源";
            else if (info.Bytes>MaxPack) info.Problem="静态资源超过 2 GB";
            else if (info.Count>10000) info.Problem="资源超过 1 万个";
            if (batch==null) return info;
            if (info.Problem!=null) throw new InvalidDataException(info.Problem);
            byte[] scratch=new byte[65536];
            foreach (var entry in entries)
            {
                if (input.Position!=start+entry.Offset) input.Position=start+entry.Offset;
                using (var part=new AddonArchive.Part(input,entry.Length))
                {
                    batch.Copy(entry.Path,part,entry.Length,stage);
                    part.Finish(scratch,entry.Crc);
                }
            }
            return info;
        }
    }

    static bool PlainFolder(string path)
    {
        return Directory.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
    }

    string WorkshopRoot()
    {
        var game=Directory.GetParent(live);
        var common=game.Parent==null ? null : game.Parent.Parent;
        var root=common==null ? null : common.Parent;
        if (root==null || !common.Name.Equals("common",StringComparison.OrdinalIgnoreCase)
            || !root.Name.Equals("steamapps",StringComparison.OrdinalIgnoreCase)) return null;
        string workshop=Path.Combine(root.FullName,"workshop");
        return PlainFolder(workshop) ? workshop : null;
    }

    internal string SteamWorkshopState()
    {
        try
        {
            string root=WorkshopRoot();
            if (root!=null) return ReadSmall(Path.Combine(root,"appworkshop_4000.acf"),4194304);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    internal List<WorkshopItem> Workshop(Func<bool> cancelled, HashSet<string> onlyIds=null)
    {
        var result=new List<WorkshopItem>();
        var found=new HashSet<string>();
        var game=Directory.GetParent(live);
        string workshop=WorkshopRoot();
        if (workshop!=null)
        {
            string content=Path.Combine(workshop,"content"),app=Path.Combine(content,"4000");
            if (PlainFolder(content) && PlainFolder(app))
                foreach (string dir in Directory.EnumerateDirectories(app))
                {
                    if (cancelled()) return result;
                    if (onlyIds!=null && !onlyIds.Contains(Path.GetFileName(dir))) continue;
                    if (!Regex.IsMatch(Path.GetFileName(dir),"^[0-9]{1,20}$") || !PlainFolder(dir)) continue;
                    foreach (string file in Directory.EnumerateFiles(dir))
                    {
                        if (cancelled()) return result;
                        if (!LegacyGma(file) && !file.EndsWith(".gma",StringComparison.OrdinalIgnoreCase)) continue;
                        var item=InspectGma(file,LegacyGma(file)?"旧版工坊":"工坊目录");
                        result.Add(item);
                        if (onlyIds!=null ? item.IndexReadable : item.Problem==null) found.Add(item.Id);
                    }
                }
        }
        if (onlyIds==null) foreach (string file in Directory.EnumerateFiles(live,"*.gma"))
        {
            if (cancelled()) return result;
            result.Add(InspectGma(file,"本地插件"));
        }
        string cache=Path.Combine(game.FullName,"cache"),legacy=Path.Combine(cache,"workshop");
        if (PlainFolder(cache) && PlainFolder(legacy))
            foreach (string file in Directory.EnumerateFiles(legacy,"*.gma"))
            {
                if (cancelled()) return result;
                string id=WorkshopId(file);
                if (id.Length>0 && (onlyIds==null || onlyIds.Contains(id)) && !found.Contains(id)) result.Add(InspectGma(file,"游戏缓存"));
            }
        return result.OrderBy(x=>x.Problem!=null).ThenBy(x=>x.Title,StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static WorkshopItem InspectGma(string file,string origin)
    {
        try
        {
            var item=ReadGma(file,null,null);
            item.Origin=origin;
            return item;
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)) throw;
            return new WorkshopItem { FileName=file,Title=Path.GetFileName(file),Id=WorkshopId(file),Origin=origin,Problem="读取失败："+ex.Message };
        }
    }
}
