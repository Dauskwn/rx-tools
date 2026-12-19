using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class AddonPlan
{
    internal string Name;
    internal readonly List<string> Items = new List<string>();
    internal readonly HashSet<string> Enabled = new HashSet<string>();
    internal AddonPlan(string name) { Name=name; }
    internal AddonPlan Copy(string name)
    {
        var result=new AddonPlan(name);
        result.Items.AddRange(Items); result.Enabled.UnionWith(Enabled);
        return result;
    }
    internal void Set(string id,bool enabled)
    {
        if (!Items.Contains(id)) Items.Add(id);
        if (enabled) Enabled.Add(id); else Enabled.Remove(id);
    }
    internal void Remove(string id) { Items.Remove(id); Enabled.Remove(id); }
    internal bool Same(AddonPlan other)
    {
        return other!=null && Name==other.Name && Items.SequenceEqual(other.Items) && Enabled.SetEquals(other.Enabled);
    }
    internal static AddonPlan Current(IEnumerable<AddonLibrary.Pack> all,string name)
    {
        var plan=new AddonPlan(name);
        foreach (var p in all) if (p.Managed && p.Active) plan.Set(p.Id,true);
        return plan;
    }
    internal IEnumerable<AddonLibrary.Pack> Pending(IEnumerable<AddonLibrary.Pack> all)
    {
        return all.Where(p=>p.Managed && p.Active!=Includes(p));
    }
    internal List<string> Changes(IEnumerable<AddonLibrary.Pack> all)
    {
        return Pending(all).OrderByDescending(p=>p.Active)
            .Select(p=>(p.Active?"禁用　":"启用　")+p.Name).ToList();
    }
    internal bool Includes(AddonLibrary.Pack p) { return p.Managed ? Enabled.Contains(p.Id) : p.Active; }

    internal sealed class SwitchPreview
    {
        internal AddonPlan UseNew, AddDisabled;
        internal readonly List<AddonLibrary.Comparison> Pairs=new List<AddonLibrary.Comparison>();
        internal readonly List<string> Lost=new List<string>();
        internal readonly List<string> Conflicts=new List<string>();
        internal readonly List<string> Blockers=new List<string>();
    }

    // Work on copies so that dismissing the dialog also rolls back membership changes.
    internal SwitchPreview PreviewEnable(IEnumerable<AddonLibrary.Pack> requested,List<AddonLibrary.Pack> all)
    {
        var result=new SwitchPreview { UseNew=Copy(Name), AddDisabled=Copy(Name) };
        var added=new HashSet<string>();
        var selected=new HashSet<string>();
        var incoming=new List<AddonLibrary.Pack>();
        foreach (var p in requested)
        {
            selected.Add(p.Id);
            if (Enabled.Contains(p.Id) || !added.Add(p.Id)) continue;
            if (!p.Managed || p.Removed || p.Dir==null || !all.Contains(p))
                throw new InvalidOperationException("选中项缺失或未托管，请先恢复或纳入托管。");
            incoming.Add(p);
            result.UseNew.Set(p.Id,true);
            result.AddDisabled.Set(p.Id,false);
        }
        foreach (var p in incoming)
        {
            foreach (var other in all)
            {
                int count;
                if (!p.Clashes.TryGetValue(other.Id,out count) || count<=0) continue;
                string pair=p.Name+" 与 "+other.Name+"（"+count+" 个文件）";
                if (selected.Contains(other.Id))
                {
                    if (!added.Contains(other.Id) || String.CompareOrdinal(p.Id,other.Id)<0)
                    {
                        result.Blockers.Add("本次选择互相冲突："+pair);
                        result.Pairs.Add(new AddonLibrary.Comparison(p,other));
                    }
                }
                else if (Includes(other))
                {
                    result.Pairs.Add(new AddonLibrary.Comparison(p,other));
                    if (!other.Managed) result.Blockers.Add("与未托管插件冲突："+pair);
                    else
                    {
                        result.Conflicts.Add("取消勾选「"+other.Name+"」 · 与「"+p.Name+"」冲突 "+count+" 个文件");
                        result.UseNew.Set(other.Id,false);
                    }
                }
            }
        }
        if (result.Blockers.Count>0) result.UseNew=null;
        else if (result.Conflicts.Count>0)
        {
            var lost=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in all)
                if (Includes(p) && !result.UseNew.Includes(p)) lost.UnionWith(p.Files.Where(AddonLibrary.IsResource));
            foreach (var p in all)
                if (result.UseNew.Includes(p)) lost.ExceptWith(p.Files);
            result.Lost.AddRange(lost.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase));
        }
        return result;
    }

    internal List<string> Problems(List<AddonLibrary.Pack> all)
    {
        var problems=new List<string>();
        var chosen=all.Where(Includes).ToDictionary(p=>p.Id,StringComparer.OrdinalIgnoreCase);
        foreach (string id in Enabled)
            if (!chosen.ContainsKey(id) || !chosen[id].Managed) problems.Add("缺少已勾选的资源："+id);
        foreach (var a in chosen.Values) foreach (var clash in a.Clashes)
        {
            AddonLibrary.Pack b;
            if (String.CompareOrdinal(a.Id,clash.Key)>0 && chosen.TryGetValue(clash.Key,out b) && (a.Managed || b.Managed))
                problems.Add(a.Name+" 与 "+b.Name+"："+clash.Value+" 个文件冲突");
        }
        return problems;
    }
}

internal sealed partial class AddonLibrary
{
    internal sealed class Plans
    {
        internal readonly List<AddonPlan> All = new List<AddonPlan>();
        internal readonly HashSet<string> Favorites=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal string Active, Revision;
        internal AddonPlan Find(string name) { return All.Find(x=>String.Equals(x.Name,name,StringComparison.OrdinalIgnoreCase)); }
        internal Plans Copy()
        {
            var result=new Plans { Active=Active,Revision=Revision };
            result.Favorites.UnionWith(Favorites);
            foreach (var p in All) result.All.Add(p.Copy(p.Name));
            return result;
        }
    }

    internal static bool IsResource(string file) { return Resource.IsMatch(file.Replace('\\','/')); }

    internal sealed class Comparison
    {
        internal readonly Pack First,Second;
        internal Comparison(Pack first,Pack second) { First=first; Second=second; }

        internal List<string>[] Paths()
        {
            var parts=new[]{new List<string>(),new List<string>(),new List<string>(),new List<string>()};
            foreach (string file in First.Files)
            {
                if (!IsResource(file)) continue;
                if (!Second.Files.Contains(file)) parts[2].Add(file);
                else parts[Object.Equals(First.Variants[file],Second.Variants[file]) ? 1 : 0].Add(file);
            }
            foreach (string file in Second.Files)
                if (!First.Files.Contains(file) && IsResource(file)) parts[3].Add(file);
            foreach (var part in parts) part.Sort(StringComparer.OrdinalIgnoreCase);
            return parts;
        }
    }

    void IndexConflicts(List<Pack> packs,List<Pack> snapshot)
    {
        var old=snapshot==null ? null : snapshot.Where(p=>p.Managed && !p.Removed && p.CanReuse).ToDictionary(p=>p.Dir,StringComparer.OrdinalIgnoreCase);
        var index=new Dictionary<string,List<Pack>>(StringComparer.OrdinalIgnoreCase);
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in packs)
        {
            if (!ids.Add(p.Id)) throw new IOException("启用目录与美化库包含同一编号，请检查："+p.Name);
            foreach (var file in p.Files)
            {
                if (!IsResource(file)) continue;
                List<Pack> owners;
                if (!index.TryGetValue(file,out owners)) index.Add(file,owners=new List<Pack>());
                owners.Add(p);
            }
        }
        // Only hash files of matching length that are present in more than one pack.
        foreach (var entry in index)
        {
            if (entry.Value.Count<2) continue;
            var hashes=new Dictionary<Pack,string>();
            foreach (var group in entry.Value.GroupBy(p=>p.Managed?p.Stamps[entry.Key].Item1:new FileInfo(Path.Combine(p.Dir,entry.Key)).Length))
            {
                if (group.Count()<2) continue;
                foreach (var p in group)
                {
                    Pack prior; Tuple<long,long> stamp; object digest;
                    if (old!=null && p.Managed && old.TryGetValue(p.Dir,out prior) && prior.Stamps.TryGetValue(entry.Key,out stamp) &&
                        stamp.Equals(p.Stamps[entry.Key]) && prior.Variants.TryGetValue(entry.Key,out digest) && digest is string)
                    {
                        hashes.Add(p,(string)digest); ReusedHashes++;
                    }
                    else hashes.Add(p,HashFile(Path.Combine(p.Dir,entry.Key)));
                }
            }
            foreach (var p in entry.Value)
            {
                string hash;
                p.Variants.Add(entry.Key,hashes.TryGetValue(p,out hash) ? (object)hash : p);
            }
            foreach (var p in entry.Value)
            {
                bool shared=false;
                foreach (var other in entry.Value)
                {
                    if (p==other) continue;
                    p.Related.Add(other);
                    if (Object.Equals(p.Variants[entry.Key],other.Variants[entry.Key]))
                    {
                        if (other.Active) shared=true;
                        continue;
                    }
                    int previous; p.Clashes.TryGetValue(other.Id,out previous);
                    p.Clashes[other.Id]=previous+1;
                }
                if (shared) p.Shared++;
            }
        }
        foreach (var p in packs) foreach (var other in p.Related)
        {
            int count;
            if (!other.Active || !p.Clashes.TryGetValue(other.Id,out count)) continue;
            p.Conflicts.Add(other);
            p.Overlap.Add(other.Name+"（"+count+" 个文件）");
        }
    }

    string PlanFile { get { return Path.Combine(library,"plans.v1"); } }
    string PlanStars { get { return Path.Combine(library,"favorites.v1"); } }
    string Journal { get { return Path.Combine(library,"apply.pending"); } }
    string Replacement { get { return Path.Combine(library,"replace.pending"); } }
    static bool ValidId(string id) { return id!=null && Regex.IsMatch(id,@"\Arx_[0-9a-f]{32}\z"); }
    static bool ValidName(string name) { return !String.IsNullOrWhiteSpace(name) && name.Length<=64 && !Regex.IsMatch(name,@"[\x00-\x1f]"); }

    internal FileStream LockLibrary()
    {
        Plain(live); Directory.CreateDirectory(library); Plain(library);
        string file=Path.Combine(library,"manager.lock");
        if (File.Exists(file)) Plain(file);
        try { return File.Open(file,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); }
        catch (IOException) { throw new IOException("其他窗口正在处理美化包，请稍后刷新。"); }
    }

    internal Plans LoadPlans(List<Pack> rows)
    {
        var book=new Plans();
        if (File.Exists(PlanStars))
        {
            try
            {
                foreach (string name in ReadSmall(PlanStars,32768).Split('\n'))
                    if (ValidName(name)) book.Favorites.Add(name);
            }
            catch (Exception ex) { throw new IOException("收藏读取失败，请解除文件占用后重试。",ex); }
        }
        if (!File.Exists(PlanFile))
        {
            book.Active="我的搭配";
            book.All.Add(AddonPlan.Current(rows ?? Inventory(),book.Active));
            book.All.Add(new AddonPlan("原版体验"));
            return book;
        }
        var lines=ReadSmall(PlanFile,2097152).Split('\n');
        Guid rev;
        if (lines.Length<3 || !Guid.TryParseExact(lines[0],"N",out rev)) throw new InvalidDataException("美化方案记录不完整。");
        book.Revision=lines[0]; book.Active=lines[1];
        for (int i=2;i<lines.Length;i++)
        {
            var plan=ParsePlan(lines[i]);
            if (book.Find(plan.Name)!=null || book.All.Count>=128) throw new InvalidDataException("美化方案名称无效或重复。");
            book.All.Add(plan);
        }
        if (book.Find(book.Active)==null) throw new InvalidDataException("找不到上次应用的美化方案。");
        return book;
    }

    string Encode(Plans book,string revision)
    {
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (book.All.Count>128 || book.Find(book.Active)==null) throw new IOException("方案过多或缺少当前方案。");
        var text=new StringBuilder(revision).Append('\n').Append(book.Active);
        foreach (var p in book.All)
        {
            if (!ValidName(p.Name) || !names.Add(p.Name)) throw new IOException("方案名需为 1～64 个字符且不能重复。");
            text.Append('\n').Append(PlanLine(p));
        }
        if (Encoding.UTF8.GetByteCount(text.ToString())>2097148) throw new IOException("方案文件过大。");
        return text.ToString();
    }

    void Fresh(Plans book)
    {
        if (File.Exists(ReleaseJournal) || File.Exists(AdoptionJournal) || File.Exists(Replacement) || File.Exists(Journal) || LoadPlans(new List<Pack>()).Revision!=book.Revision) throw new IOException("方案已在其他窗口更改，请刷新。");
        if (File.Exists(HistoryPending))
        {
            FinishHistory(book.Revision,true);
            if (HistoryWarning!=null) throw new IOException(HistoryWarning);
        }
    }

    internal void SavePlans(Plans book)
    {
        using (LockLibrary())
        {
            Fresh(book);
            string rev=Guid.NewGuid().ToString("N");
            string encoded=Encode(book,rev);
            book.Favorites.IntersectWith(book.All.Select(p=>p.Name));
            byte[] previousStars=File.Exists(PlanStars) ? File.ReadAllBytes(PlanStars) : null;
            if ((book.Favorites.Count>0 || previousStars!=null) && !TextFile.AtomicWriteText(PlanStars,String.Join("\n",book.Favorites)))
                throw new IOException("无法保存收藏记录。");
            if (!TextFile.AtomicWriteText(PlanFile,encoded))
            {
                if (previousStars==null) File.Delete(PlanStars);
                else if (!TextFile.AtomicWrite(PlanStars,delegate(Stream s){ s.Write(previousStars,0,previousStars.Length); }))
                    throw new IOException("保存方案失败，收藏恢复失败，请刷新核对。");
                throw new IOException("保存方案失败。");
            }
            book.Revision=rev;
        }
    }

    // Caller holds the library lock. The revision is committed last, so recovery is idempotent.
    internal bool Recover()
    {
        HistoryWarning=null;
        if (File.Exists(AdoptionJournal)) RecoverAdoption();
        if (File.Exists(ReleaseJournal)) RecoverRelease();
        if (File.Exists(Replacement)) RecoverReplacement();
        if (!File.Exists(Journal))
        {
            if (File.Exists(HistoryPending)) FinishHistory(LoadPlans(new List<Pack>()).Revision,true);
            return false;
        }
        var lines=ReadSmall(Journal,2097152).Split('\n'); Guid rev;
        if (!Guid.TryParseExact(lines[0],"N",out rev)) throw new IOException("未完成的应用记录损坏，请检查目录。");
        bool committed=LoadPlans(new List<Pack>()).Revision==lines[0];
        if (!committed)
        {
            var restore=new List<Action>();
            var ids=new HashSet<string>();
            foreach (var line in lines.Skip(1).Reverse())
            {
                if (line.Length!=36 || (line[0]!='+' && line[0]!='-') || !ValidId(line.Substring(1))) throw new IOException("无效的恢复记录。");
                string id=line.Substring(1);
                if (!ids.Add(id) || !File.Exists(Path.Combine(library,id+".name"))) throw new IOException("恢复时找不到美化包信息。");
                string before=Path.Combine(line[0]=='+'?live:library,id), after=Path.Combine(line[0]=='+'?library:live,id);
                if (Directory.Exists(before)==Directory.Exists(after)) throw new IOException("恢复时发现目录缺失或重复："+id);
                Plain(Directory.Exists(before)?before:after);
                if (Directory.Exists(after)) restore.Add(delegate { Move(after,before); });
            }
            foreach (var step in restore) step();
        }
        FinishHistory(lines[0],committed);
        if (!committed && HistoryWarning!=null) throw new IOException(HistoryWarning);
        File.Delete(Journal);
        return !committed;
    }

    internal void Apply(Plans book,List<Pack> snapshot)
    {
        using (LockLibrary())
        {
            HistoryWarning=null;
            Fresh(book);
            var now=Scan();
            var before=snapshot.ToDictionary(p=>p.Id,StringComparer.OrdinalIgnoreCase);
            if (before.Count!=now.Count || now.Any(p=>!SameSnapshot(p,before)))
                throw new IOException("美化包列表有变化，请刷新后再应用。");
            var plan=book.Find(book.Active);
            var problems=plan.Problems(now);
            if (problems.Count>0) throw new IOException(String.Join("\r\n",problems));
            string rev=Guid.NewGuid().ToString("N"), encoded=Encode(book,rev);
            var changes=plan.Pending(now).OrderByDescending(p=>p.Active).ToList();
            var journal=new StringBuilder(rev);
            foreach (var p in changes)
            {
                string id=Validate(p), destination=Path.Combine(p.Active?library:live,id);
                if (File.Exists(destination) || Directory.Exists(destination)) throw new IOException("目标位置被占用："+p.Name);
                journal.Append('\n').Append(p.Active?'+':'-').Append(id);
            }
            if (!TextFile.AtomicWriteText(Journal,journal.ToString())) throw new IOException("未能保存恢复记录。");
            try
            {
                PrepareHistory(now,plan,rev);
                foreach (var p in changes) Toggle(p);
                if (!TextFile.AtomicWriteText(PlanFile,encoded)) throw new IOException("保存方案失败。");
                book.Revision=rev;
            }
            catch (Exception error)
            {
                try { Recover(); }
                catch (Exception rollback) { throw new IOException("回退未完成，恢复记录已保留。"+rollback.Message,error); }
                throw;
            }
            FinishHistory(rev,true);
            try { File.Delete(Journal); }
            catch (IOException ex) { Native.LogWarn("AddonJournal",ex); }
            catch (UnauthorizedAccessException ex) { Native.LogWarn("AddonJournal",ex); }
        }
    }

    static bool SameSnapshot(Pack p,Dictionary<string,Pack> before)
    {
        Pack old;
        if (!before.TryGetValue(p.Id,out old) || old.Dir!=p.Dir || old.Managed!=p.Managed || old.Name!=p.Name ||
            old.Bytes!=p.Bytes || !old.Files.SetEquals(p.Files)) return false;
        foreach (var file in p.Stamps)
        {
            Tuple<long,long> stamp;
            if (!old.Stamps.TryGetValue(file.Key,out stamp) || !stamp.Equals(file.Value)) return false;
            object cached,actual;
            if (old.Variants.TryGetValue(file.Key,out cached) && cached is string &&
                p.Variants.TryGetValue(file.Key,out actual) && actual is string && !Object.Equals(cached,actual)) return false;
        }
        return true;
    }

    internal void Rename(Pack p,string name)
    {
        string id=Validate(p);
        if (!ValidName(name) || !TextFile.AtomicWriteText(Path.Combine(library,id+".name"),name)) throw new IOException("名称需为 1～64 个字符且可写入。");
    }

    // After a crash the two directory locations determine whether the swap completed.
    void RecoverReplacement()
    {
        string[] parts=ReadSmall(Replacement,512).Split('\t');
        if (parts.Length!=3 || !ValidId(parts[0]) || !ValidId(parts[1]) || parts[0]==parts[1] || (parts[2]!="0" && parts[2]!="1"))
            throw new IOException("版本替换记录损坏，请检查美化库。");
        Plain(Bin);
        string original=Path.Combine(parts[2]=="1"?live:library,parts[0]);
        string backup=Path.Combine(Bin,parts[1]);
        string note=Path.Combine(library,parts[0]+".txt"), pending=Path.Combine(library,parts[1]+".next");
        string pendingSource=pending+".source", targetMeta=Path.Combine(library,parts[0]);
        if (!File.Exists(targetMeta+".name") || (Directory.Exists(backup) && !File.Exists(Path.Combine(library,parts[1]+".name")))) throw new IOException("缺少替换记录。");
        if (!Directory.Exists(original)) { Plain(backup); Move(backup,original); }
        else if (Directory.Exists(backup))
        {
            Plain(original); Plain(backup);
            string next=ReadSmall(pending,262144);
            if (!TextFile.AtomicWriteText(note,next)) throw new IOException("新版作者说明未能写入，请刷新重试。");
            if (File.Exists(pendingSource))
            {
                string source=ReadSmall(pendingSource,8192);
                if (source.Length==0) File.Delete(targetMeta+".workshop");
                else if (!TextFile.AtomicWriteText(targetMeta+".workshop",source)) throw new IOException("新版来源写入失败，请刷新重试。");
                File.Delete(targetMeta+".mix");
            }
        }
        if (!Directory.Exists(backup))
        {
            File.Delete(Path.Combine(library,parts[1]+".name"));
            File.Delete(Path.Combine(library,parts[1]+".txt"));
            File.Delete(Path.Combine(library,parts[1]+".workshop"));
            File.Delete(Path.Combine(library,parts[1]+".mix"));
        }
        File.Delete(Replacement);
        File.Delete(pending);
        File.Delete(pendingSource);
    }

    void InstallReplacement(Pack p,string staged,string notes,string source)
    {
        string id=Validate(p), saved="rx_"+Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Bin); Plain(Bin);
        string path=Path.Combine(Bin,saved), meta=Path.Combine(library,saved);
        if (File.Exists(Replacement) || File.Exists(Journal)) throw new IOException("请先刷新以恢复未完成的操作。");
        CheckSource(p);
        foreach (string suffix in new[]{".workshop",".mix"})
        {
            string old=Path.Combine(library,id+suffix);
            if (File.Exists(old) && !TextFile.AtomicWriteText(meta+suffix,ReadSmall(old,8388608))) throw new IOException("无法保存旧版来源。");
        }
        if (!TextFile.AtomicWriteText(meta+".name",TextFile.Shorten(p.Name)+"（旧版）") ||
            !TextFile.AtomicWriteText(meta+".next.source",source??"") ||
            !TextFile.AtomicWriteText(meta+".txt",Notes(p)) || !TextFile.AtomicWriteText(meta+".next",notes) ||
            !TextFile.AtomicWriteText(Replacement,id+"\t"+saved+"\t"+(p.Active?"1":"0"))) throw new IOException("无法保存替换记录。");
        try { Move(p.Dir,path); Move(staged,p.Dir); }
        finally { RecoverReplacement(); }
    }

    static string Digest(string dir,IEnumerable<string> files)
    {
        using (var hash=System.Security.Cryptography.SHA256.Create())
        {
            var text=new StringBuilder();
            foreach (string file in files.OrderBy(x=>x,StringComparer.Ordinal))
            {
                string full=Path.Combine(dir,file);
                text.Append(file).Append('\t').Append(HashFile(full)).Append('\n');
            }
            return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())));
        }
    }

    // 确认框打开后仅校验所选包，确认后再独立读取一次。列表缓存不能授权删除。
    internal string PreparePurge(Pack p)
    {
        string id=Validate(p);
        if (!p.Removed || p.Original!=null || File.Exists(Path.Combine(library,id+".origin")) || Directory.Exists(Path.Combine(live,id)) || Directory.Exists(Path.Combine(library,id)))
            throw new IOException("只能清理回收区中的独立导入项。");
        var contents=new HashSet<string>(Walk(p.Dir,0).Select(file=>file.Substring(p.Dir.Length+1)),StringComparer.OrdinalIgnoreCase);
        const string changed="文件已被外部修改，请刷新并检查回收区。";
        if (!contents.SetEquals(p.Files) || contents.Any(x=>!Resource.IsMatch(x.Replace('\\','/'))))
            throw new IOException(changed);
        if (p.BinFallbackDigest==null)
        {
            foreach (string file in contents)
            {
                Tuple<long,long> stamp;
                string full=Path.Combine(p.Dir,file);
                if (!p.Stamps.TryGetValue(file,out stamp) || new FileInfo(full).Length!=stamp.Item1 ||
                    ChangeStamp(full)!=stamp.Item2) throw new IOException(changed);
            }
        }
        string digest=Digest(p.Dir,contents);
        if (p.BinFallbackDigest!=null && digest!=p.BinFallbackDigest) throw new IOException(changed);
        return digest;
    }

    internal void Purge(Pack p,string confirmedDigest)
    {
        if (confirmedDigest==null || PreparePurge(p)!=confirmedDigest)
            throw new IOException("回收项未校验或内容已变化，请刷新后重试。");
        string id=Validate(p);
        // 长文件校验期间也可能有新文件写入，删除前再核对一次目录。
        if (!p.Files.SetEquals(Walk(p.Dir,0).Select(file=>file.Substring(p.Dir.Length+1))))
            throw new IOException("回收项目录已变化，请刷新后重试。");
        Directory.Delete(p.Dir,true);
        foreach (string suffix in new[]{".name",".txt",".workshop",".star",".mix"}) File.Delete(Path.Combine(library,id+suffix));
    }
}
