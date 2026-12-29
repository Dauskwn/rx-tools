using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

internal sealed partial class AddonLibrary
{
    internal const long MaxFile = 512L*1024*1024, MaxPack = 2L*1024*1024*1024;
    internal const string Notice = "Mio 美化使用须知 · 2";
    internal static bool Accepted(string file)
    {
        try { return File.Exists(file) && new FileInfo(file).Length < 128 && File.ReadAllText(file) == Notice; }
        catch { return false; }
    }

    internal static List<string> FindGames()
    {
        var roots=new List<string>();
        foreach (string key in new[]{@"HKEY_CURRENT_USER\Software\Valve\Steam",@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam",@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam"})
        {
            try { roots.Add(Registry.GetValue(key,key.StartsWith("HKEY_CURRENT_USER")?"SteamPath":"InstallPath",null) as string); }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
        foreach (var drive in DriveInfo.GetDrives())
            if (drive.DriveType==DriveType.Fixed)
                foreach (string path in new[]{"SteamLibrary","Steam",@"Program Files (x86)\Steam",@"Program Files\Steam"})
                    roots.Add(Path.Combine(drive.Name,path));
        return FindGamesIn(roots);
    }

    internal static List<string> FindGamesIn(IEnumerable<string> roots)
    {
        var games=new List<string>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in roots) AddSteamLibrary(root,true,seen,games);
        return games;
    }

    static void AddSteamLibrary(string root,bool readConfig,HashSet<string> seen,List<string> games)
    {
        if (String.IsNullOrWhiteSpace(root) || !Regex.IsMatch(root,@"^[A-Za-z]:[\\/]")) return;
        try
        {
            string apps=Path.GetFullPath(Path.Combine(root,"steamapps"));
            if (seen.Add(apps))
            {
                string game=Path.Combine(apps,@"common\GarrysMod\garrysmod");
                if (Directory.Exists(Path.Combine(game,"addons")) && File.Exists(Path.Combine(game,"gameinfo.txt")))
                {
                    Plain(game); Plain(Path.Combine(game,"addons")); games.Add(game);
                }
            }
            string vdf=Path.Combine(apps,"libraryfolders.vdf");
            if (!readConfig || !seen.Add(vdf) || !File.Exists(vdf)) return;
            foreach (Match m in Regex.Matches(ReadSmall(vdf,2097152),"\"(?:path|[0-9]+)\"\\s*\"([^\"]+)\"",RegexOptions.IgnoreCase))
                AddSteamLibrary(m.Groups[1].Value.Replace(@"\\",@"\"),false,seen,games);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
    }

    internal sealed class Pack
    {
        internal string Name, Dir, Original;
        internal string WorkshopId,SourceStatus;
        internal bool Favorite,HasRecipe;
        internal bool CanReuse=true;
        internal string Summary
        {
            get
            {
                string source=HasRecipe?"组合副本":WorkshopId==null?"":WorkshopId.Length==0?"GMA 副本":"工坊 "+WorkshopId;
                return Name+" · "+Category+(source.Length==0?"":" · "+source)+(SourceStatus==null?"":"\r\n"+SourceStatus+"，本地副本未同步。");
            }
        }
        internal DateTime ImportedUtc;
        internal string DisplayName { get { return (Favorite?"★ ":"")+(SourceStatus!=null?"⚠ ":"")+Name; } }
        internal string MissingId;
        internal string Id { get { return MissingId ?? Path.GetFileName(Dir); } }
        internal long Bytes;
        internal string BinFallbackDigest;
        internal readonly Dictionary<string,int> Clashes = new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        internal readonly HashSet<Pack> Related = new HashSet<Pack>();
        // Only repeated paths need a content identity. Equal hashes share a value, unique lengths use the pack itself.
        internal readonly Dictionary<string,object> Variants = new Dictionary<string,object>(StringComparer.OrdinalIgnoreCase);
        internal bool Active, Managed, Removed;
        internal readonly List<Pack> Conflicts = new List<Pack>();
        internal int Shared;
        internal readonly HashSet<string> Files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string,Tuple<long,long>> Stamps=new Dictionary<string,Tuple<long,long>>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Overlap = new List<string>();
        internal bool HasModel
        {
            get
            {
                foreach (string path in Files)
                    if (path.StartsWith(@"models\",StringComparison.OrdinalIgnoreCase) && path.EndsWith(".mdl",StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
        }
        internal string Category
        {
            get
            {
                bool sound = false, material = false;
                foreach (string path in Files)
                {
                    if (path.StartsWith(@"models\",StringComparison.OrdinalIgnoreCase)) return "模型";
                    if (path.StartsWith(@"sound\",StringComparison.OrdinalIgnoreCase)) sound = true;
                    if (path.StartsWith(@"materials\",StringComparison.OrdinalIgnoreCase)) material = true;
                }
                return sound ? "音频" : material ? "材质与界面" : "其他";
            }
        }
    }

    readonly string live, library;
    internal int ReusedHashes { get; private set; }
    internal AddonLibrary(string game)
    {
        live = Path.Combine(game, "addons");
        library = Path.Combine(game, "RXAddonManager");
        if (!File.Exists(Path.Combine(game,"gameinfo.txt")) || !Directory.Exists(live)) throw new IOException("请选择含 addons 和 gameinfo.txt 的 garrysmod 文件夹。");
        Plain(game); Plain(live);
        if (Directory.Exists(library)) Plain(library);
    }

    static void Plain(string file)
    {
        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException("跳过链接目录或文件：" + Path.GetFileName(file));
    }

    const int MaxDepth=20;
    static IEnumerable<string> Walk(string root, int depth)
    {
        if (depth > MaxDepth) throw new IOException("文件夹层级过深。");
        Plain(root);
        foreach (string p in Directory.EnumerateFileSystemEntries(root))
        {
            Plain(p);
            if (Directory.Exists(p)) { foreach (string f in Walk(p, depth+1)) yield return f; }
            else yield return p;
        }
    }

    string Bin { get { return Path.Combine(library,"removed"); } }

    static string ReadSmall(string file, int limit)
    {
        Plain(file);
        using (var stream = File.OpenRead(file))
        {
            if (stream.Length > limit) throw new IOException("文件过大：" + Path.GetFileName(file));
            using (var reader = new StreamReader(stream,System.Text.Encoding.UTF8,true)) return reader.ReadToEnd();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BasicFileInfo
    {
        internal long Created, Accessed, Written, Changed;
        internal uint Attributes;
    }

    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, EntryPoint="CreateFileW", ExactSpelling=true)]
    static extern SafeFileHandle OpenAttributes(string name, uint access, uint sharing, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, out BasicFileInfo info, int size);

    // NTFS ChangeTime 也会随重设修改时间而改变。只读属性，避免为列表打开文件内容。
    static long ChangeStamp(string file)
    {
        // FILE_READ_ATTRIBUTES, SHARE_READ|WRITE|DELETE, OPEN_EXISTING, OPEN_REPARSE_POINT
        using (var handle=OpenAttributes(file,0x80,7,IntPtr.Zero,3,0x200000,IntPtr.Zero))
        {
            BasicFileInfo info;
            if (handle.IsInvalid || !GetFileInformationByHandleEx(handle,0,out info,Marshal.SizeOf(typeof(BasicFileInfo)))) return 0;
            if ((info.Attributes & (uint)FileAttributes.ReparsePoint)!=0) throw new IOException("回收项中存在链接文件。");
            return info.Changed;
        }
    }

    bool SupportsChangeStamp()
    {
        try
        {
            var drive=new DriveInfo(Path.GetPathRoot(Bin));
            return drive.DriveType==DriveType.Fixed && drive.DriveFormat=="NTFS";
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (ArgumentException) { return false; }
    }

    internal List<Pack> Scan(bool removed = false)
    {
        return ScanCore(removed,null,true);
    }

    // Only the presentation layer may reuse hashes from its previous snapshot.
    internal List<Pack> Browse(List<Pack> previous)
    {
        return ScanCore(false,previous,true);
    }

    internal List<Pack> Inventory() { return ScanCore(false,null,false); }

    List<Pack> ScanCore(bool removed,List<Pack> previous,bool conflicts)
    {
        ReusedHashes=0;
        var result = new List<Pack>();
        if (Directory.Exists(library)) Plain(library);
        bool quick=removed && SupportsChangeStamp();
        foreach (string parent in removed ? new[] { Bin } : new[] { live, library })
        {
            if (!Directory.Exists(parent)) continue;
            Plain(parent);
            foreach (string dir in Directory.EnumerateDirectories(parent))
            {
                string id = Path.GetFileName(dir);
                bool owned = Regex.IsMatch(id, "^rx_[0-9a-f]{32}$") && File.Exists(Path.Combine(library,id+".name"));
                if (!owned && parent != live) continue;
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                var pack = new Pack { Name = owned ? ReadSmall(Path.Combine(library,id+".name"),2048) : id,
                    Active = parent == live, Managed = owned, Dir = dir, Removed = removed };
                if (owned && File.Exists(Path.Combine(library,id+".origin")))
                    pack.Original = ReadSmall(Path.Combine(library,id+".origin"),2048);
                if (owned)
                {
                    string meta=Path.Combine(library,id);
                    pack.ImportedUtc=Directory.GetCreationTimeUtc(dir);
                    pack.Favorite=File.Exists(meta+".star");
                    if (File.Exists(meta+".workshop")) ReadSource(pack,meta+".workshop");
                    pack.HasRecipe=File.Exists(meta+".mix");
                }
                if (!owned)
                {
                    try
                    {
                        foreach (string file in Walk(dir,0))
                        {
                            string rel=file.Substring(dir.Length+1);
                            pack.Files.Add(rel);
                            pack.Bytes+=new FileInfo(file).Length;
                        }
                    }
                    catch (IOException ex) { Native.LogWarn("AddonScanUnmanaged", ex); continue; }
                    catch (UnauthorizedAccessException ex) { Native.LogWarn("AddonScanUnmanaged", ex); continue; }
                }
                else
                {
                    foreach (string file in Walk(dir,0))
                    {
                        string rel=file.Substring(dir.Length+1);
                        pack.Files.Add(rel);
                        var info=new FileInfo(file);
                        pack.Bytes+=info.Length;
                        if (!removed) pack.Stamps.Add(rel,Tuple.Create(info.Length,info.LastWriteTimeUtc.Ticks));
                        else if (quick)
                        {
                            long stamp=ChangeStamp(file);
                            if (stamp>0) pack.Stamps.Add(rel,Tuple.Create(info.Length,stamp));
                        }
                    }
                }
                // 没有可靠变更时间时保留原来的全量内容快照。
                if (removed && pack.Stamps.Count!=pack.Files.Count) pack.BinFallbackDigest=Digest(pack.Dir,pack.Files);
                result.Add(pack);
            }
        }
        if (!removed && conflicts) IndexConflicts(result,previous);
        return result;
    }

    internal void SetFavorite(Pack pack,bool value)
    {
        using (LockLibrary())
        {
            string marker=Path.Combine(library,Validate(pack)+".star");
            if (File.Exists(marker)) Plain(marker);
            if (!value) File.Delete(marker);
            else if (!TextFile.AtomicWriteText(marker,"1")) throw new IOException("收藏保存失败。");
            pack.Favorite=value;
        }
    }

    static string Leaf(string name)
    {
        if (String.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.EndsWith(".") || name.EndsWith(" ") || Path.GetFileName(name) != name) throw new IOException("原文件夹名称无效。");
        return name;
    }

    string Validate(Pack pack)
    {
        Plain(live); Plain(library); Plain(pack.Dir);
        string id = Path.GetFileName(pack.Dir);
        if (pack.Removed) Plain(Bin);
        if (!pack.Managed || !Regex.IsMatch(id,"^rx_[0-9a-f]{32}$") || pack.Dir != Path.Combine(pack.Removed ? Bin : pack.Active ? live : library,id)
            || ReadSmall(Path.Combine(library,id+".name"),2048) != pack.Name) throw new IOException("目录已变化，请刷新。");
        return id;
    }

    static void Move(string from,string to)
    {
        if (Directory.Exists(to) || File.Exists(to)) throw new IOException("目标位置已被占用，已保留原文件：" + Path.GetFileName(to));
        Directory.Move(from,to);
    }

    internal void Toggle(Pack pack)
    {
        if (pack.Removed) throw new IOException("请先从回收区恢复。");
        string id = Validate(pack);
        Move(pack.Dir,Path.Combine(pack.Active ? library : live,id));
    }

    internal void SwitchTo(Pack target)
    {
        if (target.Active || target.Removed) throw new IOException("请选择已禁用的美化包。");
        Validate(target);
        var current = Scan().Find(item => item.Dir == target.Dir);
        if (current == null || current.Conflicts.Count != target.Conflicts.Count ||
            target.Conflicts.Exists(old => !current.Conflicts.Exists(item => item.Dir == old.Dir && item.Name == old.Name)))
            throw new IOException("冲突列表已变化，请刷新后重试。");
        foreach (var other in target.Conflicts)
        {
            if (!other.Managed || !other.Active) throw new IOException("冲突项中有未托管的插件，请先自行处理。");
            Validate(other);
        }
        var moved = new Stack<Pack>();
        try
        {
            foreach (var other in target.Conflicts) { Toggle(other); moved.Push(other); }
            Toggle(target);
        }
        catch (Exception ex)
        {
            var failures = new List<string>();
            foreach (var p in moved)
            {
                try { Move(Path.Combine(library,Path.GetFileName(p.Dir)),p.Dir); }
                catch (IOException) { failures.Add(p.Name); }
                catch (UnauthorizedAccessException) { failures.Add(p.Name); }
            }
            if (failures.Count > 0) throw new IOException("切换失败，以下组件需手动重新启用：" + String.Join("、",failures),ex);
            throw;
        }
    }

    internal void Recycle(Pack pack)
    {
        string id = Validate(pack);
        if (pack.Original != null) throw new IOException("原有插件请使用解除托管。");
        if (!pack.Removed) { Directory.CreateDirectory(Bin); Plain(Bin); }
        Move(pack.Dir,Path.Combine(pack.Removed ? library : Bin,id));
    }

    internal void Adopt(Pack p)
    {
        Adopt(p,"rx_"+Guid.NewGuid().ToString("N"));
    }

    void Adopt(Pack p,string id)
    {
        Plain(live); Plain(p.Dir);
        string old = Leaf(Path.GetFileName(p.Dir));
        if (p.Dir != Path.Combine(live,old) || AdoptionIssue(p)!=null)
            throw new IOException("只能托管独立的本地美化文件夹。");
        if (!p.Files.SetEquals(System.Linq.Enumerable.Select(Walk(p.Dir,0),f=>f.Substring(p.Dir.Length+1))))
            throw new IOException("目录内容已变化，请刷新后重新选择。");
        Directory.CreateDirectory(library); Plain(library);
        string meta = Path.Combine(library,id);
        try
        {
            if (!TextFile.AtomicWriteText(meta+".origin",old) || !TextFile.AtomicWriteText(meta+".name",old)) throw new IOException("未能记录原目录。");
            Move(p.Dir,Path.Combine(live,id));
        }
        catch { File.Delete(meta+".origin"); File.Delete(meta+".name"); throw; }
    }

    internal void Release(Pack p) { Release(p,null); }

    internal void Release(Pack p,Plans expected)
    {
        string meta = Path.Combine(library,Validate(p));
        if (p.Removed || p.Original == null || ReadSmall(meta+".origin",2048) != p.Original) throw new IOException("未找到原始目录记录。");
        if (!p.Active)
        {
            var current = Scan().Find(item => item.Dir == p.Dir);
            if (current == null) throw new IOException("目录已变化，请刷新。");
            if (current.Conflicts.Count != 0) throw new IOException("恢复原目录会重新启用此包。请先处理冲突：\r\n" + String.Join("\r\n",current.Overlap));
        }
        var book=LoadPlans(Inventory());
        Fresh(expected??book);
        string target=Path.Combine(live,Leaf(p.Original));
        if (Directory.Exists(target) || File.Exists(target)) throw new IOException("原目录名已被占用，已保留托管状态。");
        foreach (var plan in book.All) plan.Remove(p.Id);
        string rev=Guid.NewGuid().ToString("N");
        string encoded=Encode(book,rev);
        if (!TextFile.AtomicWriteText(ReleaseJournal,rev+"\n"+p.Id+"\n"+(p.Active?"1":"0")))
            throw new IOException("无法保存解除托管恢复记录。");
        try
        {
            Move(p.Dir,target);
            if (!TextFile.AtomicWriteText(PlanFile,encoded)) throw new IOException("保存方案失败。");
        }
        catch { RecoverRelease(); throw; }
        FinishRelease(meta);
    }

    static bool IsNote(string path)
    {
        return path.EndsWith(".txt",StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(Path.GetFileName(path),@"^addon(info)?\.txt$",RegexOptions.IgnoreCase);
    }

    internal string Notes(Pack p)
    {
        if (p.Managed)
        {
            string note = Path.Combine(library,Validate(p)+".txt");
            if (File.Exists(note)) return ReadSmall(note,256*1024);
        }
        var notes = new List<string>();
        foreach (string path in p.Files)
        {
            if (notes.Count >= 4) break;
            if (IsNote(path) && path.IndexOf('\\') < 0)
                using (var file = File.OpenRead(Path.Combine(p.Dir,path))) ReadNote(notes,path,file,file.Length);
        }
        return String.Join("\r\n\r\n",notes);
    }

    static void ReadNote(List<string> notes,string name,Stream source,long size)
    {
        if (size <= 0 || size > 16384 || notes.Count >= 4) return;
        var bytes = new byte[(int)size]; int offset = 0;
        while (offset < bytes.Length)
        {
            int n = source.Read(bytes,offset,bytes.Length-offset);
            if (n == 0) return;
            offset += n;
        }
        string text;
        try { text = new System.Text.UTF8Encoding(false,true).GetString(bytes); }
        catch (System.Text.DecoderFallbackException) { text = System.Text.Encoding.GetEncoding(936).GetString(bytes); }
        if (text.IndexOf('\0') < 0) notes.Add("【" + Path.GetFileName(name) + "】\r\n" + text.TrimStart('\ufeff').Replace("\r\n","\n").Replace("\n","\r\n"));
    }

    // 仅复制常见静态资源，不直接将压缩包展开到游戏的加载目录。
    static readonly Regex Resource = new Regex(@"^(materials|models|sound)/.+\.(vtf|vmt|png|jpe?g|tga|mdl|vvd|vtx|phy|ani|mp3|wav|ogg)$",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal sealed class ImportReport
    {
        internal int Models,Materials,Sounds,Scripts,Links,Dependencies,Archives,Other,Notes;
        internal readonly List<string> Examples=new List<string>();
        internal int Ignored { get { return Scripts+Links+Dependencies+Archives+Other; } }
        internal void Ignore(string path)
        {
            string reason;
            if (Regex.IsMatch(path,@"\.(lua|dll|exe|bat|cmd|ps1|vbs|js)$",RegexOptions.IgnoreCase)) { Scripts++; reason="脚本或程序"; }
            else if (path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)) { Links++; reason="快捷方式"; }
            else if (Regex.IsMatch(path,@"\.(pcf|ttf|vcs|raw|properties|vcd)$",RegexOptions.IgnoreCase)) { Dependencies++; reason="不支持的配套资源"; }
            else if (Regex.IsMatch(path,@"\.(zip|rar|7z|gma|bin)$",RegexOptions.IgnoreCase)) { Archives++; reason="内层包，请单独导入"; }
            else { Other++; reason="其他格式或目录"; }
            if (Examples.Count<8) Examples.Add(reason+"："+TextFile.Shorten(TextFile.CleanCtrl(path,true)));
        }
        internal string Summary()
        {
            var parts=new List<string>();
            if (Scripts>0) parts.Add("脚本或程序 "+Scripts);
            if (Links>0) parts.Add("快捷方式 "+Links);
            if (Dependencies>0) parts.Add("配套资源 "+Dependencies);
            if (Archives>0) parts.Add("内层包 "+Archives);
            if (Other>0) parts.Add("其他格式或目录 "+Other);
            return "模型文件 "+Models+"　材质图片 "+Materials+"　音频 "+Sounds+"　说明 "+Notes+
                (Ignored==0?"":"\r\n已跳过："+String.Join("、",parts))+
                (Scripts+Dependencies>0?"\r\n部分效果可能依赖未导入的文件。":"");
        }
    }

    sealed class Batch
    {
        internal readonly ImportReport Report=new ImportReport();
        internal readonly Dictionary<string,string> Groups = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Notes = new List<string>();
        internal long Bytes;
        internal int Count;
        int nestedIndex;
        internal void Copy(string name, Stream source, long length, string stage, string nestedGroup="")
        {
            if (++Count > 10000) throw new IOException("单包文件过多。");
            name = name.Replace('\\','/');
            while (name.StartsWith("./", StringComparison.Ordinal)) name = name.Substring(2);
            string[] parts = name.Split('/');
            foreach (string part in parts)
                if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ") || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    Regex.IsMatch(part,@"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|$)",RegexOptions.IgnoreCase)) throw new IOException("压缩包内有无效路径。");
            int pos = 0;
            while (pos < parts.Length && !Regex.IsMatch(parts[pos],"^(materials|models|sound)$",RegexOptions.IgnoreCase)) pos++;
            if (pos == parts.Length)
            {
                int before=Notes.Count;
                if (IsNote(name)) ReadNote(Notes,name,source,length);
                if (Notes.Count>before) Report.Notes++; else Report.Ignore(name);
                return;
            }
            string rel = String.Join("/",parts,pos,parts.Length-pos);
            if (!Resource.IsMatch(rel)) { Report.Ignore(name); return; }
            if (parts[pos].Equals("models",StringComparison.OrdinalIgnoreCase)) Report.Models++;
            else if (parts[pos].Equals("sound",StringComparison.OrdinalIgnoreCase)) Report.Sounds++;
            else Report.Materials++;
            if (parts.Length-pos-1>MaxDepth) throw new IOException("资源文件夹层级过深。请检查美化包目录。");
            if (length < 0 || length > MaxFile || (Bytes += length) > MaxPack) throw new IOException("超过单文件 512 MB、单包 2 GB 的限制。");
            string key = nestedGroup + String.Join("/",parts,0,pos), id;
            if (!Groups.TryGetValue(key,out id))
            {
                if (Groups.Count >= 32) throw new IOException("美化组件过多。");
                Groups.Add(key,id = Groups.Count.ToString("D2",System.Globalization.CultureInfo.InvariantCulture));
            }
            // 回收区是组件可能抵达的最长路径，保证启停、恢复都留有余量。
            int finalLength = Path.GetDirectoryName(stage).Length + 1 + "removed".Length + 1 + 35 + 1 + rel.Length;
            if (finalLength >= 260 || finalLength - Path.GetFileName(rel).Length - 1 >= 248)
                throw new PathTooLongException("游戏目录与资源路径合计过长：" + TextFile.Shorten(rel));
            string file = Path.Combine(stage,id,rel.Replace('/','\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            using (var output = new FileStream(file,FileMode.CreateNew,FileAccess.Write))
            {
                byte[] buffer = new byte[65536];
                while (length > 0)
                {
                    int n = source.Read(buffer,0,(int)Math.Min(buffer.Length,length));
                    if (n == 0) throw new InvalidDataException("资源不完整。");
                    output.Write(buffer,0,n); length -= n;
                }
                if (source.ReadByte() != -1) throw new InvalidDataException("文件大小不符。");
            }
        }

        internal void Zip(Stream input,string stage,bool nested,string nestedGroup="")
        {
            using (var zip = new ZipArchive(input,ZipArchiveMode.Read,true,System.Text.Encoding.Default))
            {
                if (zip.Entries.Count > 10000) throw new IOException("压缩包条目过多。");
                foreach (var entry in zip.Entries)
                {
                    if (entry.Name.Length == 0) continue;
                    using (var stream = entry.Open())
                    {
                        if (!nested && entry.FullName.EndsWith(".zip",StringComparison.OrdinalIgnoreCase) && entry.FullName.IndexOfAny(new[]{'/','\\'}) < 0 && zip.Entries.Count <= 8)
                        {
                            if (entry.Length > 128*1024*1024) throw new IOException("内层压缩包过大，请先解压。");
                            using (var temp = new MemoryStream())
                            {
                                var buf = new byte[65536]; int n;
                                while ((n=stream.Read(buf,0,buf.Length))>0) { if (temp.Length+n>entry.Length) throw new InvalidDataException(); temp.Write(buf,0,n); }
                                if (temp.Length!=entry.Length) throw new InvalidDataException("内层压缩包不完整。");
                                temp.Position=0;
                                Zip(temp,stage,true,"#"+ (++nestedIndex) +"/" + Path.GetFileNameWithoutExtension(entry.Name) + "/");
                            }
                        }
                        else Copy(entry.FullName,stream,entry.Length,stage,nestedGroup);
                    }
                }
            }
        }
    }

    static bool SameFile(string a, string b)
    {
        Plain(a); Plain(b);
        return new FileInfo(a).Length==new FileInfo(b).Length && HashFile(a)==HashFile(b);
    }

    static string HashFile(string path)
    {
        Plain(path);
        using (var input=File.OpenRead(path))
        using (var sha=System.Security.Cryptography.SHA256.Create())
            return Convert.ToBase64String(sha.ComputeHash(input));
    }

    static bool Duplicate(string dir, List<Pack> known, out Pack candidate)
    {
        var pack = new Pack { Dir = dir, Managed = true };
        foreach (string path in Walk(dir,0)) pack.Files.Add(path.Substring(dir.Length+1));
        candidate = pack;
        foreach (var existing in known)
        {
            if (!existing.Files.SetEquals(pack.Files)) continue;
            bool same = true;
            foreach (string path in pack.Files)
                if (!SameFile(Path.Combine(dir,path),Path.Combine(existing.Dir,path))) { same = false; break; }
            if (same) return true;
        }
        return false;
    }

    internal int Import(string source)
    {
        int skipped = 0;
        return Import(source,Inventory(),ref skipped);
    }

    internal int Import(string source, List<Pack> known, ref int skipped)
    {
        return ImportCore(source,known,ref skipped,null);
    }

    internal void UpdatePack(Pack old,string source)
    {
        Validate(old);
        if (old.Original!=null || old.Removed) throw new IOException("仅支持替换独立导入的美化包。");
        int skipped=0;
        if (ImportCore(source,Inventory(),ref skipped,old)==0) throw new IOException("相同版本已在美化库中。");
    }

    internal void ImportWithReport(string source,List<Pack> known,ref int added,ref int skipped,List<string> reports)
    {
        int before=known.Count;
        try { ImportCore(source,known,ref skipped,null,reports); }
        finally { added+=known.Count-before; }
    }

    int ImportCore(string source, List<Pack> known, ref int skipped, Pack replace,List<string> reports=null)
    {
        source = Path.GetFullPath(source).TrimEnd('\\');
        Plain(source);
        bool folder = Directory.Exists(source);
        if (folder && ((library+"\\").StartsWith(source+"\\",StringComparison.OrdinalIgnoreCase) ||
            (source+"\\").StartsWith(library+"\\",StringComparison.OrdinalIgnoreCase) || source.Equals(live,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("请选择单个美化包目录。");
        Directory.CreateDirectory(library); Plain(library);
        string stage = Path.Combine(library,"tmp_" + Path.GetRandomFileName());
        if (Directory.Exists(stage)) throw new IOException("临时目录已存在，请重试。");
        Directory.CreateDirectory(stage);
        try
        {
            var batch = new Batch();
            WorkshopItem workshop=null;
            string title = folder ? Path.GetFileName(source) : Path.GetFileNameWithoutExtension(source);
            if (folder)
            {
                foreach (string path in Walk(source,0))
                    using (var stream = File.OpenRead(path)) batch.Copy(path.Substring(source.Length+1),stream,stream.Length,stage);
            }
            else if (Path.GetExtension(source).Equals(".zip",StringComparison.OrdinalIgnoreCase))
            {
                using (var stream = File.OpenRead(source)) batch.Zip(stream,stage,false);
            }
            else if (Regex.IsMatch(source,@"\.(rar|7z)$",RegexOptions.IgnoreCase))
                AddonArchive.Read(source,delegate(string name,Stream stream,long length) { batch.Copy(name,stream,length,stage); });
            else if (LegacyGma(source) || Path.GetExtension(source).Equals(".gma",StringComparison.OrdinalIgnoreCase))
            {
                workshop=ReadGma(source,batch,stage);
                title=workshop.Title;
                batch.Notes.Add("GMA 静态资源副本 · "+title+(workshop.Id.Length==0 ? "" : "\r\n创意工坊 ID："+workshop.Id+"\r\nhttps://steamcommunity.com/sharedfiles/filedetails/?id="+workshop.Id));
            }
            else throw new IOException("请选择 ZIP、RAR、7Z、GMA、旧版工坊 _legacy.bin 或文件夹。");
            var report=batch.Report;
            string detail=report.Summary();
            if (reports!=null) reports.Add(Path.GetFileName(source)+"\r\n"+detail+
                (report.Ignored>0?"\r\n"+String.Join("\r\n",report.Examples)+(report.Ignored>report.Examples.Count?"\r\n…仅列出前 8 项":""):""));
            if (batch.Groups.Count == 0) throw new IOException("找不到可导入的模型、材质或声音资源。"+detail);
            if (report.Ignored>0) batch.Notes.Add("源包分析："+detail);
            if (replace!=null && batch.Groups.Count!=1) throw new IOException("压缩包中有多个组件，请选择单个组件的文件夹。");
            int imported = 0;
            foreach (var pair in batch.Groups)
            {
                Pack candidate;
                string dir = Path.Combine(stage,pair.Value);
                if (Duplicate(dir,known,out candidate)) { skipped++; continue; }
                if (replace!=null)
                {
                    if (replace.Active) foreach (var other in known)
                    {
                        if (!other.Active || other.Dir==replace.Dir) continue;
                        foreach (string rel in candidate.Files)
                            if (other.Files.Contains(rel) && !SameFile(Path.Combine(dir,rel),Path.Combine(other.Dir,rel)))
                                throw new IOException("新版与「"+other.Name+"」冲突："+rel);
                    }
                    InstallReplacement(replace,dir,String.Join("\r\n\r\n",batch.Notes),workshop==null?null:workshop.Metadata);
                    return 1;
                }
                string label = batch.Groups.Count == 1 || pair.Key.Length == 0 ? title : title + " · " + Path.GetFileName(pair.Key.TrimEnd('/'));
                SaveImported(candidate,label,batch.Notes,workshop==null?null:workshop.Metadata);
                known.Add(candidate);
                imported++;
            }
            return imported;
        }
        finally { try { Directory.Delete(stage,true); } catch (IOException) {} catch (UnauthorizedAccessException) {} }
    }

    void SaveImported(Pack candidate,string label,List<string> notes,string workshopMeta=null,string recipe=null)
    {
        string id="rx_"+Guid.NewGuid().ToString("N");
        string meta=Path.Combine(library,id+".name"), note=Path.Combine(library,id+".txt");
        string workshop=Path.Combine(library,id+".workshop");
        string mix=Path.Combine(library,id+".mix");
        string target=Path.Combine(library,id);
        if (!TextFile.AtomicWriteText(meta,label)) throw new IOException("无法保存美化包名称。");
        try
        {
            if (notes.Count>0 && !TextFile.AtomicWriteText(note,String.Join("\r\n\r\n",notes))) throw new IOException("无法保存作者说明。");
            if (workshopMeta!=null && !TextFile.AtomicWriteText(workshop,workshopMeta)) throw new IOException("无法保存创意工坊来源记录。");
            if (recipe!=null && !TextFile.AtomicWriteText(mix,recipe)) throw new IOException("无法保存组合来源。");
            Directory.Move(candidate.Dir,target);
        }
        catch
        {
            foreach (string p in new[] { meta, note, workshop, mix })
            {
                try { if (File.Exists(p)) File.Delete(p); } catch { }
            }
            throw;
        }
        candidate.Dir=target; candidate.Name=label;
    }
}
