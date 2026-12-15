using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

public partial class MainForm
{
    sealed partial class AddonPage
    {
        AddonLibrary.Mix ChooseMix(Form parent,AddonLibrary.Comparison pair)
        {
            AddonLibrary.Mix mix;
            try { mix=new AddonLibrary.Mix(pair); }
            catch (IOException ex) { MessageBox.Show(parent,ex.Message,"局部覆盖"); return null; }
            return EditMix(parent,mix);
        }

        void ReopenMix(AddonLibrary.Pack p)
        {
            ReadInBackground("正在核对组合来源…",delegate {
                using (store.LockLibrary()) return store.ReadMix(p);
            },delegate(AddonLibrary.Mix saved) {
                var updated=EditMix(owner,saved,true);
                if (updated!=null) Reload(null,null,updated);
            });
        }

        static string MixCategory(string key)
        {
            if (key.StartsWith(@"models\",StringComparison.OrdinalIgnoreCase)) return "模型";
            if (key.StartsWith(@"materials\",StringComparison.OrdinalIgnoreCase)) return "材质与贴图";
            string scene=AddonAudio.Label(key);
            if (scene.StartsWith("SCP-")) return "SCP 收容";
            if (scene.StartsWith("发电机 ")) return "发电机";
            return scene;
        }

        AddonLibrary.Mix EditMix(Form parent,AddonLibrary.Mix mix,bool editing=false)
        {
            var tracks=new HashSet<string>(AddonAudio.Tracks(mix.A),StringComparer.OrdinalIgnoreCase);
            tracks.IntersectWith(mix.Choices);
            bool hasAudio=tracks.Count>0;
            var playing=LabelFor("");
            var stop=ButtonFor("停止"); stop.SetBounds(200,392,66,30); stop.Enabled=false;
            Action<string> done=delegate(string message) {
                if (playing.IsDisposed) return;
                playing.Text=message ?? "试听结束"; stop.Enabled=false;
            };
            using (var audio=new AddonAudio(done))
            using (var dialog=owner.AddonWindow("局部覆盖 · 挑选要替换的内容",760,558))
            using (var tip=new ToolTip())
            {
                bool noChoices=mix.Choices.Count==0;
                var guide=LabelFor(noChoices?"没有需要二选一的内容。两边独有的文件都会保留，相同文件只存一份。":
                    (editing?"已载入上次的选择。":"不同的内容默认用 A。")+"选中想替换的项目，再点「改用 B」。两边独有的文件都会保留。");
                guide.SetBounds(16,8,728,28);
                var a=LabelFor("A  ·  "+mix.A.Name); a.SetBounds(16,38,356,26);
                var b=LabelFor("B  ·  "+mix.B.Name); b.SetBounds(384,38,360,26);
                tip.SetToolTip(a,a.Text); tip.SetToolTip(b,b.Text);
                var categories=mix.Choices.ToDictionary(k=>k,MixCategory);
                var kind=Combo("筛选场景或类型"); kind.SetBounds(16,76,152,28);
                kind.Items.Add("全部内容");
                kind.Items.AddRange(categories.Values.Distinct().OrderBy(x=>x).ToArray()); kind.SelectedIndex=0;
                var label=LabelFor("搜索"); label.SetBounds(180,74,44,28);
                var search=new TextBox { Left=226,Top=76,Width=222,AccessibleName="搜索场景、文件名或路径" };
                var all=ButtonFor("全选当前结果"); all.SetBounds(458,72,152,30);
                var review=new ThemedCheckBox { Text="只看用 B 的项",Left=622,Top=73,Width=122,Height=28 };
                var list=new BufferedListView { Left=16,Top=112,Width=728,Height=hasAudio?200:240,View=View.Details,
                    MultiSelect=true,FullRowSelect=true,HideSelection=false,ShowItemToolTips=true,HeaderStyle=ColumnHeaderStyle.Nonclickable,AccessibleName="逐项选择来源" };
                list.Columns.Add("采用",66); list.Columns.Add("场景 / 类型",132);
                list.Columns.Add("文件名或配套组",284); list.Columns.Add("所在目录",218);
                int y=list.Bottom+34;
                var pathHint=LabelFor(""); pathHint.SetBounds(16,list.Bottom+2,728,28);
                var useA=ButtonFor("改用 A"); useA.SetBounds(16,y,100,32);
                var useB=ButtonFor("改用 B"); useB.SetBounds(124,y,100,32); useB.BackColor=System.Drawing.Color.FromArgb(224,237,255);
                var selectedCount=LabelFor(""); selectedCount.SetBounds(236,y,358,32);
                var undo=ButtonFor("撤销上次修改"); undo.SetBounds(606,y,138,32); undo.Enabled=false;
                var hearA=ButtonFor("试听 A"); hearA.SetBounds(16,392,84,30);
                var hearB=ButtonFor("试听 B"); hearB.SetBounds(108,392,84,30);
                var volume=new TrackBar { Left=276,Top=392,Width=120,Height=30,AutoSize=false,TickStyle=TickStyle.None,
                    Maximum=100,Value=30,AccessibleName="试听音量" };
                playing.SetBounds(406,392,338,30);
                hearA.Visible=hearB.Visible=stop.Visible=volume.Visible=playing.Visible=hasAudio;
                var summary=LabelFor(""); summary.SetBounds(16,428,728,28);
                var title=LabelFor("组合名称"); title.SetBounds(16,466,76,28);
                var name=new TextBox { Left=94,Top=466,Width=650,MaxLength=64,Text=mix.Name,AccessibleName=title.Text };
                var size=LabelFor(""); size.SetBounds(16,505,448,44);
                var create=ButtonFor("生成到美化库"); create.SetBounds(474,510,152,34); create.DialogResult=DialogResult.OK;
                var cancel=ButtonFor("取消"); cancel.SetBounds(636,510,108,34); cancel.DialogResult=DialogResult.Cancel;
                dialog.Controls.AddRange(new Control[]{guide,a,b,kind,label,search,all,review,list,pathHint,useA,useB,selectedCount,undo,hearA,hearB,stop,volume,playing,summary,title,name,size,create,cancel});
                kind.Enabled=search.Enabled=review.Enabled=!noChoices;
                dialog.CancelButton=cancel;
                Action halt=delegate { audio.Stop(); done(""); };
                Action<bool> listen=delegate(bool second) {
                    if (list.SelectedItems.Count!=1) return;
                    string path=(string)list.SelectedItems[0].Tag;
                    if (!tracks.Contains(path)) return;
                    try
                    {
                        audio.Play(AddonAudio.LocalFile(second?mix.B:mix.A,path),volume.Value/100.0);
                        stop.Enabled=true;
                        playing.Text=(second?"B  ":"A  ")+Path.GetFileName(path);
                    }
                    catch (Exception ex) { audio.Stop(); done("无法试听："+ex.Message); }
                };
                hearA.Click+=delegate { listen(false); };
                hearB.Click+=delegate { listen(true); };
                stop.Click+=delegate { halt(); };
                volume.ValueChanged+=delegate {
                    if (!stop.Enabled) return;
                    try { audio.SetVolume(volume.Value/100.0); }
                    catch (Exception ex) { audio.Stop(); done(ex.Message); }
                };
                Action sync=delegate {
                    long bytes=mix.Size();
                    int countB=mix.FromB.Count, countA=mix.Choices.Count-countB;
                    summary.Text="组合结果：用 A 的 "+countA+" 项，用 B 的 "+countB+" 项　　另保留独有文件 "+mix.Unique+" 个，相同文件 "+mix.Shared+" 个";
                    bool sameA=countB==0 && mix.Files.All(mix.A.Files.Contains);
                    bool sameB=countA==0 && mix.Files.All(mix.B.Files.Contains);
                    string problem=bytes>AddonLibrary.MaxPack?"超过单包 2 GB 上限":String.IsNullOrWhiteSpace(name.Text)?"请填写组合名称":
                        sameA || sameB?"与 "+(sameA?"A":"B")+" 包内容相同，"+(noChoices?"可直接使用原包。":"请挑选不同来源的内容。"):null;
                    size.Text=(problem??("新增占用 "+SizeOf(bytes)+"，原包不变。"))+"\r\n新包默认禁用，加入方案并应用后生效。";
                    create.Enabled=problem==null;
                };
                bool filling=false;
                Action select=delegate {
                    int n=list.SelectedItems.Count;
                    string path=n==1?(string)list.SelectedItems[0].Tag:null;
                    hearA.Enabled=hearB.Enabled=path!=null && tracks.Contains(path);
                    useA.Enabled=useB.Enabled=n>0;
                    all.Enabled=list.Items.Count>0;
                    all.Text=n>0 && n==list.Items.Count?"取消全选":"全选当前结果";
                    selectedCount.Text="已选 "+n+" 项　显示 "+list.Items.Count+" / "+mix.Choices.Count+" 项";
                    pathHint.Text=path??(noChoices?"无需选择来源。":list.Items.Count==0?"没有匹配的项目，请调整筛选条件。":n>0?"改用 A 或 B 仅影响选中的项目。":"单击选择一项，按住 Ctrl 或 Shift 可多选。" );
                    tip.SetToolTip(pathHint,path);
                };
                Action render=delegate {
                    if (stop.Enabled) halt();
                    string term=search.Text.Trim().Replace('/','\\');
                    filling=true;
                    list.BeginUpdate();
                    try
                    {
                        list.Items.Clear();
                        foreach (string key in mix.Choices)
                        {
                            if (review.Checked && !mix.FromB.Contains(key)) continue;
                            if (kind.SelectedIndex>0 && categories[key]!=kind.Text) continue;
                            string scene=tracks.Contains(key)?AddonAudio.Label(key):categories[key];
                            if (key.IndexOf(term,StringComparison.OrdinalIgnoreCase)<0 && scene.IndexOf(term,StringComparison.OrdinalIgnoreCase)<0) continue;
                            string source=mix.FromB.Contains(key)?"B":"A";
                            string file=Path.GetFileName(key);
                            if (file.EndsWith(".*")) file=Path.GetFileNameWithoutExtension(file)+"（模型组）";
                            else if (file.EndsWith(".vmt+vtf")) file=Path.GetFileNameWithoutExtension(file)+"（材质组）";
                            list.Items.Add(new ListViewItem(new[]{source,scene,file,Path.GetDirectoryName(key)}) { Tag=key,ToolTipText=key });
                        }
                    }
                    finally { list.EndUpdate(); filling=false; }
                    select();
                };
                string[] previous=null;
                bool previousWasB=false;
                Action<bool> choose=delegate(bool second) {
                    var changed=list.SelectedItems.Cast<ListViewItem>().Where(item=>mix.FromB.Contains((string)item.Tag)!=second).ToArray();
                    if (changed.Length==0) return;
                    previous=changed.Select(item=>(string)item.Tag).ToArray(); previousWasB=!second; undo.Enabled=true;
                    list.BeginUpdate();
                    try
                    {
                        foreach (ListViewItem item in changed)
                        {
                            if (second) mix.FromB.Add((string)item.Tag); else mix.FromB.Remove((string)item.Tag);
                            item.Text=second?"B":"A";
                        }
                    }
                    finally { list.EndUpdate(); }
                    if (review.Checked) render();
                    sync();
                };
                undo.Click+=delegate {
                    foreach (string key in previous) { if (previousWasB) mix.FromB.Add(key); else mix.FromB.Remove(key); }
                    undo.Enabled=false; render(); sync();
                };
                all.Click+=delegate {
                    if (stop.Enabled) halt();
                    bool mark=list.SelectedItems.Count!=list.Items.Count;
                    filling=true; list.BeginUpdate();
                    try { foreach (ListViewItem item in list.Items) item.Selected=mark; }
                    finally { list.EndUpdate(); filling=false; }
                    select();
                };
                useA.Click+=delegate { choose(false); };
                useB.Click+=delegate { choose(true); };
                list.SelectedIndexChanged+=delegate { if (filling) return; if (stop.Enabled) halt(); select(); };
                kind.SelectedIndexChanged+=delegate { render(); };
                review.CheckedChanged+=delegate { render(); };
                search.TextChanged+=delegate { render(); };
                name.TextChanged+=delegate { sync(); };
                render(); sync(); owner.ThemeDialog(dialog);
                if (dialog.ShowDialog(parent)!=DialogResult.OK) return null;
                mix.Name=name.Text.Trim();
                return mix;
            }
        }
    }
}
