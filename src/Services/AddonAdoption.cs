using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

internal sealed partial class AddonLibrary
{
    string AdoptionJournal { get { return Path.Combine(library,"adopt.pending"); } }
    string ReleaseJournal { get { return Path.Combine(library,"release.pending"); } }

    void FinishRelease(string meta)
    {
        File.Delete(meta+".name"); File.Delete(meta+".star"); File.Delete(meta+".origin");
        File.Delete(ReleaseJournal);
    }

    void RecoverRelease()
    {
        var lines=ReadSmall(ReleaseJournal,512).Split('\n');
        Guid rev;
        if (lines.Length!=3 || !Guid.TryParseExact(lines[0],"N",out rev) || !ValidId(lines[1]) || (lines[2]!="1" && lines[2]!="0"))
            throw new IOException("解除托管记录损坏，请检查美化库。");
        string meta=Path.Combine(library,lines[1]);
        if (LoadPlans(new List<Pack>()).Revision==lines[0]) { FinishRelease(meta); return; }
        string source=Path.Combine(lines[2]=="1"?live:library,lines[1]);
        string target=Path.Combine(live,Leaf(ReadSmall(meta+".origin",2048)));
        if (Directory.Exists(source)==Directory.Exists(target)) throw new IOException("解除托管恢复时目录缺失或重复，请检查美化库。");
        Plain(Directory.Exists(source)?source:target);
        if (Directory.Exists(target)) Move(target,source);
        File.Delete(ReleaseJournal);
    }
    internal string AdoptionNotice { get { return Path.Combine(library,"adopt-notice.v1"); } }

    internal static string AdoptionIssue(Pack p)
    {
        if (!p.Active || p.Managed || Regex.IsMatch(p.Id,@"^(rx_[0-9a-f]{32}|models|materials|sound|lua|scripts|resource)$",RegexOptions.IgnoreCase))
            return "非独立美化包目录";
        if (p.Files.Any(f=>Regex.IsMatch(f,@"\.(lua|dll|exe|bat|cmd|ps1|gma)$",RegexOptions.IgnoreCase)))
            return "含脚本、程序或插件";
        if (!p.Files.Any(IsResource)) return "未找到支持的静态资源";
        if (p.Files.Any(f=>!IsResource(f) && !Regex.IsMatch(f,@"\.(txt|json|md|png|jpg|jpeg)$",RegexOptions.IgnoreCase)))
            return "含其他类型文件，需手动管理";
        return null;
    }

    internal static string AdoptionPlanName(Plans book)
    {
        if (book.Revision==null) return "我的搭配";
        string name="本地搭配";
        for (int i=2;book.Find(name)!=null;i++) name="本地搭配 "+i;
        return name;
    }

    // Caller holds LockLibrary. Commit the plan revision only after all renames succeed.
    internal void AdoptBatch(Pack[] selected,Plans expected)
    {
        if (selected.Length==0) throw new IOException("请先选择美化包。");
        Fresh(expected);
        var rows=Inventory();
        var before=selected.ToDictionary(p=>p.Id,StringComparer.OrdinalIgnoreCase);
        var batch=rows.Where(p=>before.ContainsKey(p.Id)).ToList();
        if (batch.Count!=selected.Length || batch.Any(p=>AdoptionIssue(p)!=null || !SameSnapshot(p,before)))
            throw new IOException("待托管的文件夹已变化，请刷新后重新选择。");
        var book=LoadPlans(rows);
        string name=AdoptionPlanName(book);
        var plan=book.Revision==null ? book.Find(name) : AddonPlan.Current(rows,name);
        if (book.Revision!=null) book.All.Add(plan);
        book.Active=name;
        string revision=Guid.NewGuid().ToString("N");
        var ids=batch.Select(p=>"rx_"+Guid.NewGuid().ToString("N")).ToArray();
        foreach (var id in ids) plan.Set(id,true);
        string encoded=Encode(book,revision);
        if (!TextFile.AtomicWriteText(AdoptionJournal,revision+"\n"+String.Join("\n",ids))) throw new IOException("无法保存托管恢复记录。");
        try
        {
            for (int i=0;i<batch.Count;i++) Adopt(batch[i],ids[i]);
            if (!TextFile.AtomicWriteText(PlanFile,encoded)) throw new IOException("无法保存托管方案。");
        }
        catch { RecoverAdoption(); throw; }
        try { File.Delete(AdoptionJournal); }
        catch (IOException ex) { Native.LogWarn("AdoptBatch",ex); }
        catch (UnauthorizedAccessException ex) { Native.LogWarn("AdoptBatch",ex); }
    }

    void RecoverAdoption()
    {
        var lines=ReadSmall(AdoptionJournal,2097152).Split('\n');
        Guid rev;
        if (lines.Length<2 || !Guid.TryParseExact(lines[0],"N",out rev) || lines.Skip(1).Any(id=>!ValidId(id)))
            throw new IOException("托管恢复记录损坏，请检查美化库。");
        if (LoadPlans(new List<Pack>()).Revision!=lines[0])
        {
            foreach (string id in lines.Skip(1).Reverse())
            {
                string meta=Path.Combine(library,id), folder=Path.Combine(live,id);
                if (!File.Exists(meta+".origin")) continue;
                string old=Leaf(ReadSmall(meta+".origin",2048));
                string target=Path.Combine(live,old);
                if (Directory.Exists(folder))
                {
                    Plain(folder);
                    if (ReadSmall(meta+".name",2048)!=old) throw new IOException("托管记录不匹配："+id);
                    Move(folder,target);
                }
                if (!Directory.Exists(target)) throw new IOException("找不到托管前的目录："+old);
                File.Delete(meta+".name"); File.Delete(meta+".origin");
            }
        }
        File.Delete(AdoptionJournal);
    }
}
