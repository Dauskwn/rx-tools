using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

internal sealed partial class AddonLibrary
{
    const string ManifestHeader="RXPLAN1\t";

    internal string ExportManifest(AddonPlan plan,List<Pack> snapshot)
    {
        var packs=snapshot.Where(x=>x.Managed && !x.Removed).ToDictionary(x=>x.Id);
        var text=new StringBuilder(ManifestHeader).Append(plan.Name);
        foreach (string id in plan.Items)
        {
            Pack p;
            if (!packs.TryGetValue(id,out p)) throw new IOException("请先恢复缺失的美化包："+id);
            CheckSource(p);
            string name=Regex.Replace(p.Name,@"[\x00-\x1f]"," ");
            text.Append('\n').Append(plan.Enabled.Contains(id)?'+':'-').Append(p.Bytes).Append('\t')
                .Append(Digest(p.Dir,p.Files)).Append('\t').Append(p.WorkshopId).Append('\t').Append(name);
        }
        if (Encoding.UTF8.GetByteCount(text.ToString())>2097148) throw new IOException("清单超过 2 MB。");
        return text.ToString();
    }

    internal sealed class Manifest
    {
        internal AddonPlan Plan;
        internal readonly List<string> Missing=new List<string>();
    }

    internal Manifest ImportManifest(string file)
    {
        var lines=ReadSmall(file,2097152).Replace("\r\n","\n").TrimEnd('\n').Split('\n');
        if (!lines[0].StartsWith(ManifestHeader,StringComparison.Ordinal) || !ValidName(lines[0].Substring(ManifestHeader.Length)))
            throw new InvalidDataException("请选择 RX 导出的方案清单。");
        var result=new Manifest { Plan=new AddonPlan(lines[0].Substring(ManifestHeader.Length)) };
        var entries=new List<string[]>();
        var sizes=new HashSet<long>();
        foreach (string line in lines.Skip(1))
        {
            string[] fields=line.Split('\t'); long bytes;
            if (fields.Length!=4 || !Regex.IsMatch(fields[0],@"\A[+-][0-9]+\z") || !Int64.TryParse(fields[0].Substring(1),out bytes) ||
                !Regex.IsMatch(fields[1],@"\A[A-Za-z0-9+/]{43}=\z") || !Regex.IsMatch(fields[2],@"\A[0-9]{0,20}\z") ||
                fields[3].Length>2048 || Regex.IsMatch(fields[3],@"[\x00-\x1f]")) throw new InvalidDataException("清单条目损坏。");
            entries.Add(fields); sizes.Add(bytes);
        }
        // A display name or Workshop ID alone does not identify a particular revision.
        var candidates=Inventory().Where(p=>p.Managed && sizes.Contains(p.Bytes)).ToLookup(p=>p.Bytes+"\t"+Digest(p.Dir,p.Files));
        var used=new HashSet<string>();
        foreach (var fields in entries)
        {
            var hits=candidates[fields[0].Substring(1)+"\t"+fields[1]].Take(2).ToList();
            if (hits.Count!=1 || !used.Add(hits[0].Id))
            {
                result.Missing.Add((hits.Count==0?"缺失或版本不同：":"重复匹配：")+fields[3]+(fields[2]==""?"":" · 工坊 "+fields[2]));
                continue;
            }
            result.Plan.Items.Add(hits[0].Id);
            if (fields[0][0]=='+') result.Plan.Enabled.Add(hits[0].Id);
        }
        return result;
    }
}
