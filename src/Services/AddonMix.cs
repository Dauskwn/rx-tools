using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

internal sealed partial class AddonLibrary
{
    internal sealed class Mix
    {
        internal readonly Pack A,B;
        internal readonly List<string> Choices;
        internal readonly HashSet<string> FromB=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string,string> Groups=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Files;
        internal string Name;
        internal int Unique,Shared;

        static string Group(string path)
        {
            if (path.StartsWith(@"materials\",StringComparison.OrdinalIgnoreCase))
                return Regex.Replace(path,@"\.(vmt|vtf)$",".vmt+vtf",RegexOptions.IgnoreCase);
            if (!path.StartsWith(@"models\",StringComparison.OrdinalIgnoreCase)) return path;
            return Regex.Replace(path,@"\.(?:(?:dx80\.|dx90\.|sw\.)?vtx|vvd|mdl|phy|ani)$",".*",RegexOptions.IgnoreCase);
        }

        internal Mix(Comparison pair)
        {
            A=pair.First; B=pair.Second;
            if (!A.Managed || !B.Managed || A.Removed || B.Removed || A.Id==B.Id || !A.Related.Contains(B))
                throw new IOException("请选择两个有相同资源路径的受管美化包。");
            var parts=pair.Paths();
            Unique=parts[2].Count+parts[3].Count; Shared=parts[1].Count;
            Files=parts.SelectMany(x=>x).ToList();
            if (Files.Count>10000) throw new IOException("组合后的资源超过 1 万个。");
            // A lone VTF or VMT stays individually selectable. Bind same-stem pairs.
            var paired=new HashSet<string>(Files.GroupBy(Group,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key),StringComparer.OrdinalIgnoreCase);
            Func<string,string> keyOf=path=>path.StartsWith(@"materials\",StringComparison.OrdinalIgnoreCase) && !paired.Contains(Group(path)) ? path : Group(path);
            Choices=parts[0].Select(keyOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var keys=new HashSet<string>(Choices,StringComparer.OrdinalIgnoreCase);
            foreach (var group in Files.GroupBy(keyOf,StringComparer.OrdinalIgnoreCase))
                if ((group.Key.EndsWith(".*") || group.Key.EndsWith(".vmt+vtf")) &&
                    group.Any(A.Files.Contains) && group.Any(B.Files.Contains) && group.Any(x=>!A.Files.Contains(x) || !B.Files.Contains(x)))
                    throw new IOException("模型或材质配套文件不一致，无法安全组合："+group.Key);
            foreach (string file in Files)
            {
                string key=keyOf(file);
                if (!keys.Contains(key)) continue;
                Groups.Add(file,key);
            }
            Name=A.Name+" + "+B.Name;
            if (Name.Length>64) Name="组合 · "+A.Name.Substring(0,Math.Min(26,A.Name.Length))+" + "+B.Name.Substring(0,Math.Min(26,B.Name.Length));
        }

        internal Pack Source(string file)
        {
            string key;
            return !A.Files.Contains(file) || (Groups.TryGetValue(file,out key) && FromB.Contains(key)) ? B : A;
        }

        internal long Size()
        {
            return Files.Sum(path=>Source(path).Stamps[path].Item1);
        }

        internal string Recipe()
        {
            var text=new System.Text.StringBuilder("RXM1");
            foreach (var p in new[]{A,B}) text.Append('\t').Append(p.Id).Append('\t').Append(ResourceDigest(p));
            foreach (string key in Choices) text.Append('\n').Append(FromB.Contains(key)?'B':'A').Append(key);
            if (System.Text.Encoding.UTF8.GetByteCount(text.ToString())>8388600) throw new IOException("组合来源记录过大。");
            return text.ToString();
        }
    }

    static string ResourceDigest(Pack pack)
    {
        return Digest(pack.Dir,pack.Files.Where(IsResource));
    }

    internal Mix ReadMix(Pack copy)
    {
        string[] lines=ReadSmall(Path.Combine(library,Validate(copy)+".mix"),8388608).Split('\n');
        var fields=lines[0].Split('\t');
        if (fields.Length!=5 || fields[0]!="RXM1" || !ValidId(fields[1]) || !ValidId(fields[3])) throw new IOException("组合来源记录无效。");
        var rows=Scan();
        var a=rows.Find(p=>p.Managed && p.Id==fields[1]); var b=rows.Find(p=>p.Managed && p.Id==fields[3]);
        if (a==null || b==null) throw new IOException("原包缺失，请先从回收区恢复。现有组合仍可独立使用。");
        if (ResourceDigest(a)!=fields[2] || ResourceDigest(b)!=fields[4]) throw new IOException("原包版本已变化，请重新对比并选择来源。");
        var mix=new Mix(new Comparison(a,b));
        var remaining=new HashSet<string>(mix.Choices,StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
        {
            if (line.Length<2 || (line[0]!='A' && line[0]!='B') || !remaining.Remove(line.Substring(1))) throw new IOException("组合来源记录不匹配。");
            if (line[0]=='B') mix.FromB.Add(line.Substring(1));
        }
        if (remaining.Count>0) throw new IOException("组合来源记录不完整。");
        mix.Name=copy.Name.Substring(0,Math.Min(60,copy.Name.Length))+" 副本";
        return mix;
    }

    void CheckSource(Pack p)
    {
        Validate(p);
        int count=0;
        foreach (string path in Walk(p.Dir,0))
        {
            var fi=new FileInfo(path);
            Tuple<long,long> stamp;
            if (!p.Stamps.TryGetValue(path.Substring(p.Dir.Length+1),out stamp) || fi.Length!=stamp.Item1 || fi.LastWriteTimeUtc.Ticks!=stamp.Item2)
                throw new IOException("来源文件有变化，请刷新后重新组合："+p.Name);
            count++;
        }
        if (count!=p.Stamps.Count) throw new IOException("来源文件已缺失，请刷新："+p.Name);
    }

    // Caller holds manager.lock. Only the completed snapshot is moved into the disabled library.
    internal string CreateMix(Mix mix)
    {
        if (!ValidName(mix.Name)) throw new IOException("组合名称需为 1～64 个字符。");
        CheckSource(mix.A); CheckSource(mix.B);
        if (mix.Size()>MaxPack) throw new IOException("组合后的资源超过 2 GB。");
        var known=Scan();
        var before=new[]{mix.A,mix.B}.ToDictionary(p=>p.Id);
        if (known.Count(p=>before.ContainsKey(p.Id) && SameSnapshot(p,before))!=2)
            throw new IOException("来源文件有变化，请刷新后重新组合。");
        string recipe=mix.Recipe();
        string stage=Path.Combine(library,"tmp_"+Guid.NewGuid().ToString("N"));
        if (Directory.Exists(stage)) throw new IOException("临时目录已存在，请重试。");
        Directory.CreateDirectory(stage);
        try
        {
            var batch=new Batch();
            foreach (string path in mix.Files)
            {
                var src=mix.Source(path);
                string full=Path.Combine(src.Dir,path);
                Plain(full);
                using (var stream=File.OpenRead(full)) batch.Copy(path,stream,src.Stamps[path].Item1,stage);
            }
            CheckSource(mix.A); CheckSource(mix.B);
            Pack candidate;
            if (batch.Groups.Count!=1 || batch.Count!=mix.Files.Count) throw new IOException("组合文件清单异常。");
            if (Duplicate(Path.Combine(stage,batch.Groups[""]),known,out candidate))
                throw new IOException("美化库已有相同内容，可直接使用已有包。");
            batch.Notes.Add("本地组合副本\r\nA："+mix.A.Name+"\r\nB："+mix.B.Name+"\r\n保留双方独有资源 "+mix.Unique+" 个，共享 "+mix.Shared+" 个。");
            if (mix.Choices.Count>0)
            {
                var lines=mix.Choices.Take(200).Select(k=>(mix.FromB.Contains(k)?"B  ":"A  ")+k);
                batch.Notes.Add("冲突来源（共 "+mix.Choices.Count+" 组，最多显示 200 组）\r\n"+String.Join("\r\n",lines));
            }
            SaveImported(candidate,mix.Name,batch.Notes,null,recipe);
            return candidate.Id;
        }
        finally { try { Directory.Delete(stage,true); } catch (IOException) {} catch (UnauthorizedAccessException) {} }
    }
}
