using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

internal sealed partial class AddonLibrary
{
    const int HistoryCount=20, HistoryBytes=4194304;
    string HistoryFile { get { return Path.Combine(library,"history.v1"); } }
    string HistoryPending { get { return Path.Combine(library,"history.pending"); } }
    internal string HistoryWarning { get; private set; }

    internal sealed class HistoryEntry
    {
        internal string Revision;
        internal DateTime Utc;
        internal AddonPlan Plan;

        internal string Encode()
        {
            return Revision+"\t"+Utc.Ticks.ToString(CultureInfo.InvariantCulture)+"\t"+PlanLine(Plan);
        }
    }

    static string PlanLine(AddonPlan plan)
    {
        var text=new StringBuilder(plan.Name);
        var ids=new HashSet<string>();
        foreach (string id in plan.Items)
        {
            if (!ValidId(id) || !ids.Add(id)) throw new IOException("美化包编号无效或重复。");
            text.Append('\t').Append(plan.Enabled.Contains(id)?'+':'-').Append(id);
        }
        if (!plan.Enabled.IsSubsetOf(ids)) throw new IOException("方案内容不完整。");
        return text.ToString();
    }

    static AddonPlan ParsePlan(string line)
    {
        string[] parts=line.Split('\t');
        if (!ValidName(parts[0])) throw new InvalidDataException("美化方案名称无效。");
        var plan=new AddonPlan(parts[0]);
        var ids=new HashSet<string>();
        for (int j=1;j<parts.Length;j++)
        {
            string s=parts[j];
            if (s.Length!=36 || (s[0]!='+' && s[0]!='-') || !ValidId(s.Substring(1)) || !ids.Add(s.Substring(1)))
                throw new InvalidDataException("美化方案条目无效。");
            plan.Items.Add(s.Substring(1));
            if (s[0]=='+') plan.Enabled.Add(s.Substring(1));
        }
        return plan;
    }

    static HistoryEntry ParseHistory(string line)
    {
        var parts=line.Split(new[]{'\t'},3);
        long ticks; Guid rev;
        if (parts.Length!=3 || !Guid.TryParseExact(parts[0],"N",out rev) ||
            !Int64.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out ticks) || ticks<0 || ticks>DateTime.MaxValue.Ticks)
            throw new InvalidDataException("无效的历史记录。");
        return new HistoryEntry { Revision=parts[0],Utc=new DateTime(ticks,DateTimeKind.Utc),Plan=ParsePlan(parts[2]) };
    }

    internal List<HistoryEntry> History()
    {
        var result=new List<HistoryEntry>();
        if (!File.Exists(HistoryFile)) return result;
        using (var reader=new StringReader(ReadSmall(HistoryFile,HistoryBytes)))
        {
            string line;
            while (result.Count<HistoryCount && (line=reader.ReadLine())!=null)
            {
                if (line.Length<36) continue;
                try { result.Add(ParseHistory(line)); }
                catch (InvalidDataException) { /* A malformed snapshot cannot invalidate other entries. */ }
            }
        }
        return result;
    }

    // The last saved membership/order can differ from actual activation after external changes.
    void PrepareHistory(List<Pack> rows,AddonPlan target,string revision)
    {
        var current=LoadPlans(rows);
        var previous=current.Find(current.Active);
        var ids=new HashSet<string>(previous.Items);
        previous.Enabled.Clear();
        foreach (var p in rows.Where(p=>p.Managed && p.Active))
        {
            if (ids.Add(p.Id)) previous.Items.Add(p.Id);
            previous.Enabled.Add(p.Id);
        }
        if (previous.Same(target)) return;
        var entry=new HistoryEntry { Revision=revision,Utc=DateTime.UtcNow,Plan=previous };
        string first=entry.Encode();
        int bytes=Encoding.UTF8.GetByteCount(first)+4;
        if (bytes>HistoryBytes) throw new IOException("搭配过大，无法保存应用历史。");
        var lines=new List<string> { first };
        foreach (var earlier in History())
        {
            string line=earlier.Encode();
            bytes+=1+Encoding.UTF8.GetByteCount(line);
            if (lines.Count>=HistoryCount || bytes>HistoryBytes) break;
            lines.Add(line);
        }
        if (File.Exists(HistoryPending)) Plain(HistoryPending);
        if (!TextFile.AtomicWriteText(HistoryPending,String.Join("\n",lines))) throw new IOException("无法保存切换前的搭配。");
    }

    // The plan commit, not history housekeeping, determines whether the switch succeeded.
    // A busy destination can be retried on the next refresh without replaying directory moves.
    void FinishHistory(string revision,bool committed)
    {
        HistoryWarning=null;
        if (!File.Exists(HistoryPending)) return;
        try
        {
            Plain(HistoryPending);
            if (String.IsNullOrEmpty(revision) || !ReadSmall(HistoryPending,HistoryBytes).StartsWith(revision+"\t",StringComparison.Ordinal))
            {
                File.Delete(HistoryPending);
                return;
            }
            if (!committed) { File.Delete(HistoryPending); return; }
            if (File.Exists(HistoryFile)) { Plain(HistoryFile); File.Replace(HistoryPending,HistoryFile,null); }
            else File.Move(HistoryPending,HistoryFile);
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
            Native.LogWarn("AddonHistory",ex);
            HistoryWarning="应用历史暂时无法写入，请关闭占用文件的程序后刷新。";
        }
    }
}
