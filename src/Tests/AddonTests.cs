using System;
using System.IO;
using System.IO.Compression;

internal static class AddonTests
{
    internal static void Run(Action<string,bool,string> check, string temp)
    {
        // A red/black DXT1 block with index 2 should not leak the division remainder into blue.
        check("VMT 保留引号内空格并跳过注释", AddonModel.BaseTextureName(AddonModel.StripMaterialComments(
            "// $basetexture fake\n\"$BaseTexture\" \"my pack/skin 01.vtf\" // test")) == @"my pack\skin 01"
            && AddonModel.BaseTextureName("$basetexture models/foo") == @"models\foo", "");
        var vtf=new byte[88];
        using (var stream=new MemoryStream(vtf))
        using (var writer=new BinaryWriter(stream))
        {
            writer.Write(0x00465456); writer.Write(7); writer.Write(2); writer.Write(80);
            writer.Write((ushort)4); writer.Write((ushort)4); stream.Position=24; writer.Write((ushort)1);
            stream.Position=52; writer.Write(13); writer.Write((byte)1);
            stream.Position=80; writer.Write((ushort)0xf000); writer.Write((ushort)0); writer.Write(0xaaaaaaaaU);
            int budget=16; stream.Position=0;
            var tex=SourceTexture.Read(stream,ref budget);
            check("模型预览 DXT 插值颜色与纹理循环",tex.Sample(-.5f,1.5f)==0xffa40000U && budget==0,"");
            bool denied=false;
            try { stream.Position=0; SourceTexture.Read(stream,ref budget); } catch (InvalidDataException) { denied=true; }
            check("预览拒绝超预算的贴图",denied,"");
            stream.Position=80; writer.Write(0); writer.Write(0xffffffffU);
            stream.Position=0; budget=16;
            var transparent=SourceTexture.Read(stream,ref budget);
            using (var solid=transparent.Preview(false))
            using (var alpha=transparent.Preview(true))
                check("贴图预览按需保留透明通道",solid.GetPixel(1,1).A==255 && alpha.GetPixel(1,1).A==0,"");
        }
        int shortBudget=16;
        bool rejectedShort=false;
        try { using (var cut=new MemoryStream(vtf,0,20)) SourceTexture.Read(cut,ref shortBudget); }
        catch (InvalidDataException) { rejectedShort=true; }
        check("截断贴图按不可预览处理",rejectedShort && shortBudget==16,"");
        var resourceVtf=new byte[96];
        Array.Copy(vtf,resourceVtf,80); Array.Copy(vtf,80,resourceVtf,88,8);
        resourceVtf[8]=3; resourceVtf[12]=88; resourceVtf[57]=255;
        resourceVtf[61]=resourceVtf[62]=4; resourceVtf[68]=1; resourceVtf[80]=48; resourceVtf[84]=88;
        using (var texStream=new MemoryStream(resourceVtf))
            check("VTF 资源表主图独立于缩略图格式",SourceTexture.Read(texStream,ref shortBudget)!=null,"");
        var textures=new AddonLibrary.Pack();
        textures.Files.UnionWith(new[]{@"materials\a_normal.vtf",@"materials\card.VTF",@"models\card.jpg",@"materials\lvl1.png",@"materials\test.vmt"});
        var images=AddonTextures.Files(textures);
        check("贴图列表只取材质目录，辅助纹理后置",images.Count==3 && images[0]==@"materials\card.VTF" && images[2]==@"materials\a_normal.vtf","");
        string game = Path.Combine(temp,"fakeGame"), notice = Path.Combine(temp,"notice.txt");
        bool missing = !AddonLibrary.Accepted(notice);
        File.WriteAllText(notice,"Mio 美化使用须知 · 1");
        check("美化须知首次或旧版记录需确认",missing && !AddonLibrary.Accepted(notice) && TextFile.AtomicWriteText(notice,AddonLibrary.Notice) && AddonLibrary.Accepted(notice),"");
        string old = Path.Combine(game,@"addons\original\materials");
        Directory.CreateDirectory(old); File.WriteAllText(Path.Combine(game,"gameinfo.txt"),"");
        File.WriteAllText(Path.Combine(old,"sample.png"),"original");
        string variantGame=Path.Combine(temp,"variants","garrysmod");
        Directory.CreateDirectory(Path.Combine(variantGame,"addons"));
        File.WriteAllText(Path.Combine(variantGame,"gameinfo.txt"),"");
        string variants=Path.Combine(temp,"variants.zip");
        using (var outer=new ZipArchive(File.Create(variants),ZipArchiveMode.Create))
            foreach (string variant in new[]{"red","blue"})
            using (var inner=new ZipArchive(outer.CreateEntry(variant+".zip").Open(),ZipArchiveMode.Create))
            using (var file=new StreamWriter(inner.CreateEntry("materials/same.png").Open())) file.Write(variant);
        check("嵌套 ZIP 同路径变体分开导入",new AddonLibrary(variantGame).Import(variants)==2,"");
        var lib = new AddonLibrary(game);
        string zip = Path.Combine(temp,"sample.zip");
        using (var z = new ZipArchive(File.Create(zip),ZipArchiveMode.Create))
            foreach (string name in new[]{"ui/materials/SAMPLE.png","ui/lua/autorun/sample.lua","music/sound/a.ogg"})
                using (var output = new StreamWriter(z.CreateEntry(name).Open())) output.Write("test");
        int count = lib.Import(zip);
        var packs = lib.Scan();
        var ui = packs.Find(p => p.Name.EndsWith("ui"));
        check("多组件分开导入，禁用、排除脚本、提示同路径",count==2 && packs.Count==3 && !ui.Active && ui.Files.Count==1 && ui.Overlap.Count==1,"");
        lib.Toggle(ui); var active = lib.Scan().Find(p => p.Managed && p.Active); lib.Toggle(active);
        check("启停往返保留原有插件",Directory.Exists(ui.Dir) && File.ReadAllText(Path.Combine(old,"sample.png"))=="original","");
        using (var z = new ZipArchive(File.Create(zip),ZipArchiveMode.Create)) z.CreateEntry("../materials/x.png");
        bool rejected = false;
        try { lib.Import(zip); } catch (IOException) { rejected=true; }
        check("异常目录不写入美化库",rejected && lib.Scan().Count==3,"");
        string folder = Path.Combine(temp,"renamed");
        Directory.CreateDirectory(Path.Combine(folder,"sound"));
        File.WriteAllBytes(Path.Combine(folder,"sound","a.ogg"),System.Text.Encoding.ASCII.GetBytes("test"));
        int skipped = 0;
        var known = lib.Scan();
        check("改名和换封装的相同音频跳过",lib.Import(folder,known,ref skipped)==0 && skipped==1 && known.Count==3,"");
        File.WriteAllBytes(Path.Combine(folder,"sound","a.ogg"),System.Text.Encoding.ASCII.GetBytes("diff"));
        check("同路径同长度但内容不同仍保留",lib.Import(folder,known,ref skipped)==1 && known[3].Category=="音频" && known.Count==4 && skipped==1,"");
        var original = lib.Scan().Find(p => !p.Managed);
        lib.Adopt(original);
        var adopted = lib.Scan().Find(p => p.Original != null);
        check("托管保留全部文件与启用状态",adopted.Active && File.ReadAllText(Path.Combine(adopted.Dir,@"materials\sample.png"))=="original","");
        ui = lib.Scan().Find(p => p.Name.EndsWith("ui"));
        string occupied = Path.Combine(game,"addons",Path.GetFileName(ui.Dir));
        Directory.CreateDirectory(occupied);
        rejected = false;
        try { lib.SwitchTo(ui); } catch (IOException) { rejected = true; }
        check("换包失败恢复之前启用的包",rejected && Directory.Exists(adopted.Dir) && Directory.Exists(ui.Dir),"");
        Directory.Delete(occupied);
        lib.SwitchTo(ui);
        packs = lib.Scan();
        adopted = packs.Find(p => p.Original != null);
        ui = packs.Find(p => p.Name.EndsWith("ui"));
        check("切换仅禁用冲突包",ui.Active && !adopted.Active && ui.Overlap.Count==0,"");
        rejected = false;
        try { lib.Release(adopted); } catch (IOException) { rejected=true; }
        check("解除托管不会重新启用与当前包冲突的原件",rejected && Directory.Exists(adopted.Dir) && Directory.Exists(ui.Dir) && !Directory.Exists(original.Dir),"");
        lib.Recycle(ui);
        var removed = lib.Scan(true);
        check("卸载保留回收区副本",removed.Count==1 && !Directory.Exists(ui.Dir) && removed[0].Removed,"");
        lib.Recycle(removed[0]);
        check("回收区恢复默认禁用",lib.Scan(true).Count==0 && !lib.Scan().Find(p=>p.Name.EndsWith("ui")).Active,"");
        Directory.CreateDirectory(old);
        rejected = false;
        try { lib.Release(adopted); } catch (IOException) { rejected=true; }
        check("原目录占用时解除托管不覆盖",rejected && Directory.Exists(adopted.Dir),"");
        Directory.Delete(old); Directory.Delete(original.Dir);
        lib.Release(adopted);
        check("解除托管恢复原名与文件",File.ReadAllText(Path.Combine(old,"sample.png"))=="original" && lib.Scan().Exists(p => !p.Managed),"");
        File.WriteAllText(Path.Combine(folder,"用前须知.txt"),"测试说明");
        File.WriteAllText(Path.Combine(folder,"sound","extra.ogg"),"audio");
        lib.Import(folder);
        var withNote = lib.Scan().Find(p => p.Files.Contains(@"sound\extra.ogg"));
        check("作者说明留在管理库，不进游戏目录",lib.Notes(withNote).Contains("测试说明") && withNote.Files.Count==2,"");
        TestPlans(check,temp);
        TestAdoption(check,temp);
        TestPartialImport(check,temp);
        TestGameDiscovery(check,temp);
        TestHistory(check,temp);
        TestWorkshop(check,temp);
        TestComparison(check,temp);
        TestMix(check,temp);
        var audio = new AddonLibrary.Pack();
        audio.Files.UnionWith(new[] { @"sound\ntf\enter.ogg", @"sound\nu7\enter.ogg", @"sound\voice.MP3", @"sound\test.wav", @"materials\test.wav", @"sound\info.txt" });
        var tracks = AddonAudio.Tracks(audio);
        check("试听保留同名不同路径音频，仅列出声音目录的支持格式",tracks.Count==4 && tracks.Contains(@"sound\ntf\enter.ogg") && tracks.Contains(@"sound\nu7\enter.ogg"),"");
        check("广播场景保留编号和中文名称",AddonAudio.Label(@"sound\scp_contained\173.ogg")=="SCP-173 收容" && AddonAudio.Label(@"sound\generators\2of5.ogg")=="发电机 2/5","");
        string deep = Path.Combine(temp,"deep");
        Directory.CreateDirectory(Path.Combine(deep,"addons"));
        File.WriteAllText(Path.Combine(deep,"gameinfo.txt"),"");
        var deepLibrary = new AddonLibrary(deep);
        using (var z = new ZipArchive(File.Create(zip),ZipArchiveMode.Create))
            using (var stream = z.CreateEntry("sound/"+new string('/',20).Replace("/","sub/")+"a.ogg").Open()) stream.WriteByte(1);
        rejected=false;
        try { deepLibrary.Import(zip); } catch (IOException) { rejected=true; }
        check("过深目录在复制前拒绝，不残留导入文件",rejected && deepLibrary.Scan().Count==0 && Directory.GetDirectories(Path.Combine(deep,"RXAddonManager")).Length==0,"");
        int remaining = 255 - Path.Combine(deep,"RXAddonManager","removed","rx_"+new string('0',32),"sound","a.ogg").Length;
        if (remaining > 0)
        {
            using (var z = new ZipArchive(File.Create(zip),ZipArchiveMode.Create))
                using (var stream = z.CreateEntry("sound/" + new string('a',remaining) + "a.ogg").Open()) stream.WriteByte(1);
            deepLibrary.Import(zip);
            deepLibrary.Recycle(deepLibrary.Scan()[0]);
            deepLibrary.Recycle(deepLibrary.Scan(true)[0]);
            check("长资源路径导入、卸载与恢复",deepLibrary.Scan().Count==1 && !deepLibrary.Scan()[0].Active,"");
        }
    }

    static void WriteGma(string path,string name,uint crc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (var w=new BinaryWriter(File.Create(path)))
        {
            w.Write(0x44414d47); w.Write((byte)3); w.Write(0L); w.Write(0L); w.Write((byte)0);
            w.Write(System.Text.Encoding.UTF8.GetBytes("工坊测试\0{}\0author\0")); w.Write(1);
            w.Write(1); w.Write(System.Text.Encoding.UTF8.GetBytes("lua/autorun/test.lua\0")); w.Write(2L); w.Write(0U);
            w.Write(2); w.Write(System.Text.Encoding.UTF8.GetBytes(name+"\0")); w.Write(9L); w.Write(crc);
            w.Write(0); w.Write(System.Text.Encoding.ASCII.GetBytes("xx123456789")); w.Write(0U);
        }
    }

    static void TestGameDiscovery(Action<string,bool,string> check,string temp)
    {
        string steam=Path.Combine(temp,"Steam"), extra=Path.Combine(temp,"游戏库 A"), incomplete=Path.Combine(temp,"partial");
        const string suffix=@"steamapps\common\GarrysMod\garrysmod";
        foreach (string root in new[]{steam,extra,incomplete})
        {
            string game=Path.Combine(root,suffix);
            Directory.CreateDirectory(Path.Combine(game,"addons"));
            if (root!=incomplete) File.WriteAllText(Path.Combine(game,"gameinfo.txt"),"");
        }
        File.WriteAllText(Path.Combine(steam,@"steamapps\libraryfolders.vdf"),"\"path\"\t\""+extra.Replace(@"\",@"\\")+"\"\n\"2\" \""+incomplete+"\"");
        var games=AddonLibrary.FindGamesIn(new[]{steam,steam.ToUpperInvariant(),null});
        check("自动扫描识别多个 Steam 库，去重并跳过不完整安装",games.Count==2 && games.Contains(Path.Combine(steam,suffix)) && games.Contains(Path.Combine(extra,suffix)),"");
    }

    static void TestPartialImport(Action<string,bool,string> check,string temp)
    {
        string root=Path.Combine(temp,"partial"), zip=Path.Combine(temp,"partial.zip"), old=Path.Combine(temp,"prior");
        Directory.CreateDirectory(Path.Combine(root,"addons")); File.WriteAllText(Path.Combine(root,"gameinfo.txt"),"");
        Directory.CreateDirectory(Path.Combine(old,"sound")); File.WriteAllText(Path.Combine(old,@"sound\b.wav"),"old");
        using (var z=new ZipArchive(File.Create(zip),ZipArchiveMode.Create))
            foreach (var key in new[]{"a","b"}) using (var writer=new StreamWriter(z.CreateEntry(key+"/sound/"+key+".wav").Open())) writer.Write("new");
        var lib=new AddonLibrary(root);
        using (lib.LockLibrary())
        {
            lib.Import(old); var known=lib.Inventory(); int added=0, skipped=0; bool failed=false;
            var reports=new System.Collections.Generic.List<string>();
            using (File.Open(Path.Combine(known[0].Dir,@"sound\b.wav"),FileMode.Open,FileAccess.Read,FileShare.None))
                try { lib.ImportWithReport(zip,known,ref added,ref skipped,reports); } catch (IOException) { failed=true; }
            check("多组件中途失败仍统计已入库项",failed && added==1 && lib.Scan().Count==2,"");
            added=0; lib.ImportWithReport(zip,lib.Inventory(),ref added,ref skipped,reports);
            check("重试只补入未完成组件",added==1 && skipped==1 && lib.Scan().Count==3,"");
            foreach (var item in lib.Inventory()) lib.Recycle(item);
            check("回收区中的副本不阻止重新导入",lib.Import(zip)==2 && lib.Scan().Count==2 && lib.Scan(true).Count==3,"");
        }
    }

    static void TestAdoption(Action<string,bool,string> check,string temp)
    {
        string game=Path.Combine(temp,"adoption"), live=Path.Combine(game,"addons"), library=Path.Combine(game,"RXAddonManager");
        foreach (var name in new[]{"声音","界面","保留","插件"})
        {
            var dir=Directory.CreateDirectory(Path.Combine(live,name,"sound"));
            File.WriteAllText(Path.Combine(dir.FullName,name+".ogg"),name);
        }
        File.WriteAllText(Path.Combine(game,"gameinfo.txt"),"");
        File.WriteAllText(Path.Combine(live,"插件","test.lua"),"");
        var lib=new AddonLibrary(game);
        using (lib.LockLibrary())
        {
            var rows=lib.Scan(); var book=lib.LoadPlans(rows);
            var batch=rows.FindAll(p=>p.Name=="声音" || p.Name=="界面").ToArray();
            string extra=Path.Combine(batch[1].Dir,"new.lua"); File.WriteAllText(extra,"");
            bool rejected=false;
            try { lib.AdoptBatch(batch,book); } catch (IOException) { rejected=true; }
            check("批量托管复核新增脚本，整批停止",rejected && Directory.Exists(batch[0].Dir) && Directory.Exists(batch[1].Dir),"");
            File.Delete(extra);
            string plans=Path.Combine(library,"plans.v1");
            Directory.CreateDirectory(plans); rejected=false;
            try { lib.AdoptBatch(batch,book); } catch (IOException) { rejected=true; }
            check("方案写入失败回滚全部托管目录",rejected && Directory.Exists(batch[0].Dir) && Directory.Exists(batch[1].Dir) && !File.Exists(Path.Combine(library,"adopt.pending")),"");
            Directory.Delete(plans);
            lib.AdoptBatch(batch,book);
            rows=lib.Scan(); book=lib.LoadPlans(rows);
            check("首次托管仅接管所选包，保留原版体验与手动插件",book.Active=="我的搭配" && book.Find(book.Active).Enabled.Count==2 &&
                book.Find(book.Active).Changes(rows).Count==0 && book.Find("原版体验").Items.Count==0 && rows.Exists(p=>p.Name=="保留" && !p.Managed) &&
                rows.Exists(p=>p.Name=="插件" && !p.Managed && AddonLibrary.AdoptionIssue(p)!=null),"");
            lib.AdoptBatch(new[]{rows.Find(p=>p.Name=="保留")},book);
            var updated=lib.LoadPlans(lib.Scan());
            check("再托管另存当前搭配，保留旧方案",updated.Active=="本地搭配" && updated.Find(updated.Active).Enabled.Count==3 &&
                updated.Find("我的搭配").Same(book.Find("我的搭配")) && updated.Find("原版体验").Items.Count==0,"");
            var pack=lib.Scan().Find(p=>p.Name=="声音");
            string journal=Path.Combine(library,"release.pending"), target=Path.Combine(live,"声音");
            File.WriteAllText(journal,Guid.NewGuid().ToString("N")+"\n"+pack.Id+"\n1");
            Directory.Move(pack.Dir,target); lib.Recover(); lib.Recover();
            check("解除托管提交前中断恢复原方案和目录",Directory.Exists(pack.Dir) && !File.Exists(journal) && lib.LoadPlans(lib.Scan()).Revision==updated.Revision,"");
            lib.Release(pack,updated); rows=lib.Scan(); updated=lib.LoadPlans(rows);
            check("解除托管同步移出多个方案",Directory.Exists(target) && updated.All.TrueForAll(plan=>!plan.Items.Contains(pack.Id) && !plan.Enabled.Contains(pack.Id)) && updated.Find(updated.Active).Problems(rows).Count==0,"");
            File.WriteAllText(journal,updated.Revision+"\n"+pack.Id+"\n1"); lib.Recover();
            check("已解除托管重复清理保留原件",!File.Exists(journal) && File.ReadAllText(Path.Combine(target,@"sound\声音.ogg"))=="声音","");
        }
    }

    static void TestWorkshop(Action<string,bool,string> check,string temp)
    {
        string root=Path.Combine(temp,"steamapps"), game=Path.Combine(root,@"common\GarrysMod\garrysmod");
        Directory.CreateDirectory(Path.Combine(game,"addons")); File.WriteAllText(Path.Combine(game,"gameinfo.txt"),"");
        var lib=new AddonLibrary(game);
        string gma=Path.Combine(root,@"workshop\content\4000\1234567890\addon.gma");
        string cached=Path.Combine(game,@"cache\workshop\1234567890.gma");
        WriteGma(gma,"sound/test.ogg",0xcbf43926U);
        WriteGma(cached,"materials/old.png",0xcbf43926U);
        WriteGma(Path.Combine(game,@"cache\workshop\999.gma"),"materials/old.png",0xcbf43926U);
        File.WriteAllText(Path.Combine(game,@"cache\workshop\888.gma"),"bad");
        var items=lib.Workshop(()=>false);
        var hit=items.Find(x=>x.Matches("https://steamcommunity.com/sharedfiles/filedetails/?id=1234567890&l=schinese"));
        check("工坊清单按 ID 优先工坊目录，隔离损坏文件和旧缓存",items.Count==3 && hit!=null && hit.Sounds==1 && hit.Bytes==9 && hit.Other==1 &&
            items.Exists(x=>x.Id=="888" && x.Problem!=null) && !Directory.Exists(Path.Combine(game,"RXAddonManager")),"");
        const string manifest="[{'PublishedFileId':'1234567890','Title':'测试资源'},{'PublishedFileId':'1234567890'},"
            +"{'PublishedFileId':'888'},{'PublishedFileId':'999'},{'PublishedFileId':'777'}]";
        var resources=MioWorkshop.Parse(manifest.Replace('\'','"'));
        MioWorkshop.Check(resources,lib,()=>false);
        check("工坊检查区分损坏、缺失、缓存和已安装，不自动导入",resources.Count==4 &&
            resources.Find(x=>x.Id=="1234567890").Found && resources.Find(x=>x.Id=="999").Found &&
            resources.Find(x=>x.Id=="888").Detail.Contains("读取失败") &&
            resources.Find(x=>x.Id=="777").Detail.StartsWith("未找到") && !resources[0].Found &&
            !Directory.Exists(Path.Combine(game,"RXAddonManager")),"");
        foreach (string malformed in new[]{"[]","[{}]","[{'PublishedFileId':'../999'}]","[{'PublishedFileId':'1&x=2'}]"})
        {
            bool invalidList=false;
            try { MioWorkshop.Parse(malformed.Replace('\'','"')); } catch(InvalidDataException) { invalidList=true; }
            check("工坊异常清单不生成外链 "+malformed,invalidList,"");
        }
        string state=("'AppWorkshop' { 'WorkshopItemsInstalled' { '1234567890' { 'manifest' '111' } '999' { 'manifest' '-1' } } "+
            "'WorkshopItemDetails' { '1234567890' { 'latest_manifest' '222' } '999' { 'latest_manifest' '333' } } }").Replace('\'','"');
        check("Steam 更新仅比较同项目有效清单号",MioWorkshop.PendingUpdates(state).SetEquals(new[]{"1234567890"}) &&
            MioWorkshop.PendingUpdates(state.Replace("222","111")).Count==0 &&
            MioWorkshop.PendingUpdates(state.TrimEnd('}')).Count==0,"");
        string statePath=Path.Combine(root,@"workshop\appworkshop_4000.acf");
        File.WriteAllText(statePath,state);
        MioWorkshop.Check(resources,lib,()=>false);
        check("已安装但 Steam 清单落后单独提示",resources.Exists(x=>x.Id=="1234567890" && !x.Found &&
            x.Detail.Contains("待更新") && x.Link=="https://steamcommunity.com/sharedfiles/filedetails/?id=1234567890"),"");
        string report=MioWorkshop.IssueReport(resources);
        check("复制清单只包含异常项与工坊链接，不暴露本机路径",report.Contains("测试资源") &&
            report.Contains("?id=1234567890") && report.Contains("?id=888") && report.Contains("?id=777") &&
            !report.Contains("?id=999") && !report.Contains(temp),"");
        File.Delete(statePath);
        int count=lib.Import(gma);
        var p=lib.Scan()[0];
        check("GMA 仅复制静态资源，保留来源且默认禁用",count==1 && !p.Active && p.Name=="工坊测试" && p.Files.Count==1 &&
            File.ReadAllText(Path.Combine(p.Dir,@"sound\test.ogg"))=="123456789" && lib.Notes(p).Contains("1234567890") && lib.Import(gma)==0,"");
        bool bad=false,escape=false;
        WriteGma(gma,"materials/other.png",123U);
        try { lib.Import(gma); } catch (InvalidDataException) { bad=true; }
        WriteGma(gma,"sound/../../escape.ogg",0xcbf43926U);
        try { lib.Import(gma); } catch (IOException) { escape=true; }
        check("GMA 校验失败或路径越界不落库",bad && escape && lib.Scan().Count==1 && Directory.GetDirectories(Path.Combine(game,"RXAddonManager"),"tmp_*").Length==0,"");
        using (var file=File.Open(cached,FileMode.Append)) file.WriteByte(0);
        bool padded=lib.Import(cached)==1;
        using (var file=File.OpenWrite(cached)) { file.Position=file.Length-1; file.WriteByte(1); }
        bool rejected=false;
        try { lib.Import(cached); } catch (InvalidDataException) { rejected=true; }
        check("旧工坊缓存允许末尾零字节，拒绝未知尾部数据",padded && rejected && lib.Scan().Count==2,"");
        File.WriteAllText(gma,"bad");
        WriteGma(cached,"materials/old.png",0xcbf43926U);
        items=lib.Workshop(()=>false);
        check("工坊主文件损坏时保留同编号可用缓存",items.Exists(x=>x.FileName==cached && x.Problem==null) && items.Exists(x=>x.FileName==gma && x.Problem!=null),"");
        string local=Path.Combine(game,@"addons\extra.gma");
        WriteGma(local,"materials/extra.jpeg",0xcbf43926U);
        string bogus=Path.Combine(root,@"workshop\content\4000\1234567890\bad_legacy.bin");
        File.WriteAllText(bogus,"bad");
        items=lib.Workshop(()=>false);
        check("独立 GMA 识别 JPEG 与脚本，损坏旧版包不影响其它项目",items.Exists(x=>x.FileName==local && x.Materials==1 && x.Excluded.Scripts==1) &&
            items.Exists(x=>x.FileName==bogus && x.Problem!=null),"");
        var changed=lib.Scan().Find(x=>x.Id==p.Id);
        check("GMA 来源变化仅提示，不自动更改已导入文件",p.WorkshopId=="1234567890" && p.SourceStatus==null && changed.SourceStatus!=null && changed.Bytes==9,"");
        string newer=Path.Combine(root,@"workshop\content\4000\456\new.gma");
        WriteGma(newer,"sound/new.ogg",0xcbf43926U);
        lib.SetFavorite(changed,true);
        lib.UpdatePack(changed,newer);
        var revised=lib.Scan().Find(x=>x.Id==p.Id); var backup=lib.Scan(true)[0];
        check("跨工坊替换保留收藏，回收区记录旧来源",revised.Favorite && revised.WorkshopId=="456" && backup.WorkshopId==p.WorkshopId && backup.SourceStatus!=null,"");
        lib.Purge(backup,lib.PreparePurge(backup));
        string plain=Path.Combine(temp,"regular"); Directory.CreateDirectory(Path.Combine(plain,"sound"));
        File.WriteAllText(Path.Combine(plain,@"sound\plain.wav"),"ok"); lib.UpdatePack(revised,plain);
        check("普通包替换不继承来源，删除旧副本清理来源元数据",lib.Scan().Find(x=>x.Id==p.Id).WorkshopId==null && lib.Scan(true)[0].WorkshopId=="456" &&
            !File.Exists(Path.Combine(game,"RXAddonManager",backup.Id+".workshop")) && File.ReadAllText(gma)=="bad","");
    }

    static void TestComparison(Action<string,bool,string> check,string temp)
    {
        string game=Path.Combine(temp,"compare"), cache=Path.Combine(game,"RXAddonManager");
        Directory.CreateDirectory(cache); File.WriteAllText(Path.Combine(game,"gameinfo.txt"),"");
        foreach (char c in "abcd")
        {
            string id="rx_"+new string(c,32);
            string dir=Path.Combine(c=='b' ? cache : Path.Combine(game,"addons"),id,"sound");
            Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(cache,id+".name"),c.ToString());
            File.WriteAllText(Path.Combine(dir,"both.ogg"),"same");
            if (c!='b') File.WriteAllText(Path.Combine(dir,"kept.ogg"),"kept");
            if (c=='a' || c=='b')
            {
                File.WriteAllText(Path.Combine(dir,c=='a'?"Voice.ogg":"voice.ogg"),c.ToString());
                File.WriteAllText(Path.Combine(dir,c+".ogg"),"only");
                File.WriteAllText(Path.Combine(dir,"ignored.lua"),"ignored");
            }
        }
        var rows=new AddonLibrary(game).Scan();
        var b=rows.Find(p=>p.Name=="b");
        var plan=AddonPlan.Current(rows,"test");
        var preview=plan.PreviewEnable(new[]{b},rows);
        var paths=preview.Pairs[0].Paths();
        check("对比区分等长冲突、共享与双方独有文件",paths[0].Count==1 && paths[0][0]==@"sound\voice.ogg" && paths[1].Count==1 && paths[2].Count==1 && paths[3].Count==2,"");
        check("切换影响排除其他包仍提供的路径和非静态文件",preview.Lost.Count==1 && preview.Lost[0]==@"sound\a.ogg" && preview.UseNew.Problems(rows).Count==0,"");
        check("多包共享按唯一路径计数，仍可逐包对比",b.Shared==1 && b.Related.Count==3 && b.Clashes.Count==1,"");
    }

    static void TestMix(Action<string,bool,string> check,string temp)
    {
        string game=Path.Combine(temp,"mix"), cache=Path.Combine(game,"RXAddonManager"), live=Path.Combine(game,"addons");
        Directory.CreateDirectory(cache); File.WriteAllText(Path.Combine(game,"gameinfo.txt"),"");
        foreach (char c in "ab")
        {
            string id="rx_"+new string(c,32), dir=Path.Combine(c=='a'?live:cache,id);
            Directory.CreateDirectory(Path.Combine(dir,"sound")); Directory.CreateDirectory(Path.Combine(dir,"models"));
            TextFile.AtomicWriteText(Path.Combine(cache,id+".name"),c.ToString());
            foreach (string path in new[]{@"models\card.mdl",@"models\card.dx90.vtx",@"models\card.vvd",@"sound\voice.ogg","sound\\"+c+".ogg","ignored.lua"})
                File.WriteAllText(Path.Combine(dir,path),c.ToString());
            File.WriteAllText(Path.Combine(dir,@"sound\shared.wav"),"same");
        }
        var lib=new AddonLibrary(game);
        var rows=lib.Scan(); var a=rows.Find(p=>p.Name=="a"); var b=rows.Find(p=>p.Name=="b");
        var mix=new AddonLibrary.Mix(new AddonLibrary.Comparison(a,b));
        mix.FromB.Add(@"models\card.*");
        string created;
        using (lib.LockLibrary()) created=lib.CreateMix(mix);
        var result=lib.Scan().Find(p=>p.Id==created);
        check("组合绑定模型配套文件，独立保留音频来源及双方独有资源",mix.Choices.Count==2 && result.Files.Count==7 &&
            File.ReadAllText(Path.Combine(result.Dir,@"models\card.dx90.vtx"))=="b" && File.ReadAllText(Path.Combine(result.Dir,@"models\card.mdl"))=="b" &&
            File.ReadAllText(Path.Combine(result.Dir,@"sound\voice.ogg"))=="a" && result.Files.Contains(@"sound\b.ogg") && !result.Files.Contains("ignored.lua"),"");
        check("组合包禁用入库、保存来源且原包不变",!result.Active && lib.Notes(result).Contains(@"B  models\card.*") && Directory.GetDirectories(live).Length==1 &&
            File.ReadAllText(Path.Combine(a.Dir,@"models\card.mdl"))=="a","");
        var assembled=lib.Scan();
        var reedit=lib.ReadMix(result);
        check("重新组合载入原始选择但不覆盖副本",result.HasRecipe && reedit.FromB.SetEquals(mix.FromB) && reedit.Name!=mix.Name,"");
        var plans=lib.LoadPlans(assembled);
        var plan=plans.Find(plans.Active);
        plan.Set(a.Id,false); plan.Set(created,true);
        lib.Apply(plans,assembled);
        bool switched=Directory.GetDirectories(live).Length==1 && Directory.Exists(Path.Combine(live,created)) && Directory.Exists(Path.Combine(cache,a.Id));
        assembled=lib.Scan(); plans=lib.LoadPlans(assembled); plan=plans.Find(plans.Active);
        plan.Set(created,false); plan.Set(a.Id,true);
        lib.Apply(plans,assembled);
        check("组合包实际应用后可切回原包，副本保留供复用",switched && Directory.GetDirectories(live).Length==1 && Directory.Exists(a.Dir) && Directory.Exists(result.Dir) &&
            File.ReadAllText(Path.Combine(a.Dir,@"models\card.mdl"))=="a" && File.ReadAllText(Path.Combine(result.Dir,@"models\card.mdl"))=="b","");
        bool duplicate=false,changed=false,partial=false;
        try { using (lib.LockLibrary()) lib.CreateMix(mix); } catch (IOException) { duplicate=true; }
        string originalVoice=Path.Combine(b.Dir,@"sound\voice.ogg");
        DateTime voiceTime=File.GetLastWriteTimeUtc(originalVoice);
        File.WriteAllText(originalVoice,"x"); File.SetLastWriteTimeUtc(originalVoice,voiceTime);
        bool invalid=false;
        try { lib.ReadMix(result); } catch (IOException) { invalid=true; }
        check("同长度同时间戳的原包替换也会阻止重编旧组合",invalid,"");
        foreach (var pack in new[]{a,b})
        {
            string materials=Path.Combine(pack.Dir,"materials"); Directory.CreateDirectory(materials);
            File.WriteAllText(Path.Combine(materials,"panel.vmt"),pack.Name);
            File.WriteAllText(Path.Combine(materials,"panel.vtf"),pack.Name);
        }
        rows=lib.Scan(); var linked=new AddonLibrary.Mix(new AddonLibrary.Comparison(rows.Find(p=>p.Id==a.Id),rows.Find(p=>p.Id==b.Id)));
        linked.FromB.Add(@"materials\panel.vmt+vtf");
        check("同名材质和贴图共用来源，音频仍可独立选择",linked.Source(@"materials\panel.vmt")==linked.B && linked.Source(@"materials\panel.vtf")==linked.B && linked.Source(@"sound\voice.ogg")==linked.A,"");
        File.Delete(Path.Combine(b.Dir,@"models\card.vvd"));
        try { using (lib.LockLibrary()) lib.CreateMix(mix); } catch (IOException) { changed=true; }
        rows=lib.Scan();
        try { new AddonLibrary.Mix(new AddonLibrary.Comparison(rows.Find(p=>p.Name=="a"),rows.Find(p=>p.Name=="b"))); } catch (IOException) { partial=true; }
        check("组合拒绝重复、失效来源和不完整模型组，无残留目录",duplicate && changed && partial && rows.Count==3 && Directory.GetDirectories(cache,"tmp_*").Length==0,"");
    }

    static void TestHistory(Action<string,bool,string> check,string temp)
    {
        string game=Path.Combine(temp,"history"), live=Path.Combine(game,"addons"), cache=Path.Combine(game,"RXAddonManager");
        Directory.CreateDirectory(cache); File.WriteAllText(Path.Combine(game,"gameinfo.txt"),"");
        string a="rx_"+new string('a',32), b="rx_"+new string('b',32);
        foreach (var id in new[]{a,b})
        {
            Directory.CreateDirectory(Path.Combine(id==a?live:cache,id));
            TextFile.AtomicWriteText(Path.Combine(cache,id+".name"),id);
        }
        var lib=new AddonLibrary(game);
        var rows=lib.Scan(); var book=lib.LoadPlans(rows);
        var baseline=book.Find(book.Active);
        baseline.Set(b,false); lib.SavePlans(book);
        var draftStars=book.Copy();
        draftStars.Favorites.Add(book.Active);
        bool refusedStars=false;
        using(File.Open(Path.Combine(cache,"plans.v1"),FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            try { lib.SavePlans(draftStars); }
            catch(IOException) { refusedStars=true; }
        }
        check("方案提交失败时恢复收藏",refusedStars && !File.Exists(Path.Combine(cache,"favorites.v1")),"");
        lib.Apply(book,rows);
        check("保存方案和无变化应用不产生历史",lib.History().Count==0,"");
        var expected=baseline.Copy(baseline.Name);
        baseline.Set(a,false); baseline.Set(b,true);
        lib.Apply(book,rows);
        var entries=lib.History();
        check("历史保留切换前的勾选、成员和顺序",entries.Count==1 && entries[0].Plan.Same(expected) && entries[0].Revision==book.Revision,"");
        string journal=Path.Combine(cache,"apply.pending"), pending=Path.Combine(cache,"history.pending"), file=Path.Combine(cache,"history.v1");
        File.Move(file,pending); File.WriteAllText(journal,book.Revision);
        using (lib.LockLibrary()) lib.Recover();
        File.WriteAllText(journal,book.Revision);
        using (lib.LockLibrary()) lib.Recover();
        check("已提交的历史可在中断后补写，重复恢复不重复记录",lib.History().Count==1 && lib.History()[0].Plan.Same(expected) && !File.Exists(pending),"");
        string cancelled=Guid.NewGuid().ToString("N");
        File.WriteAllText(pending,entries[0].Encode().Replace(book.Revision,cancelled)); File.WriteAllText(journal,cancelled);
        bool blocked=false;
        using (lib.LockLibrary()) using (File.Open(pending,FileMode.Open,FileAccess.Read,FileShare.None))
            try { lib.Recover(); } catch (IOException) { blocked=File.Exists(journal); }
        check("未提交历史被占用时保留恢复记录",blocked,"");
        using (lib.LockLibrary()) lib.Recover();
        check("回滚事务不发布未提交的历史",!File.Exists(pending) && lib.History()[0].Revision==book.Revision,"");
        rows=lib.Scan(); lib.Toggle(rows.Find(p=>p.Id==a));
        rows=lib.Scan(); book.All[0]=entries[0].Plan.Copy(book.Active);
        lib.Apply(book,rows);
        check("恢复旧搭配前按真实目录保存历史，可再次切回",lib.History()[0].Plan.Enabled.SetEquals(new[]{a,b}) && Directory.Exists(Path.Combine(live,a)) && Directory.Exists(Path.Combine(cache,b)),"");
        File.WriteAllText(file,Guid.NewGuid().ToString("N")+"\t1\tbad\t+invalid\n"+File.ReadAllText(file));
        check("单条损坏的历史不影响其余记录及生效方案",lib.LoadPlans(lib.Scan()).Revision==book.Revision && lib.History().Count==2,"");
        for (int i=0;i<21;i++)
        {
            rows=lib.Scan(); book=lib.LoadPlans(rows); var plan=book.Find(book.Active);
            plan.Set(b,!plan.Enabled.Contains(b)); lib.Apply(book,rows);
        }
        entries=lib.History();
        check("应用历史只保留最近二十次且按新到旧排列",entries.Count==20 && entries[0].Revision==book.Revision && !entries[0].Plan.Enabled.Contains(b) && entries[1].Plan.Enabled.Contains(b),"");
        rows=lib.Scan(); book=lib.LoadPlans(rows); book.Find(book.Active).Set(b,false);
        bool deferred;
        using (var inUse=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            lib.Apply(book,rows);
            deferred=lib.HistoryWarning!=null && File.Exists(pending) && !File.Exists(journal) &&
                Directory.Exists(Path.Combine(cache,b)) && lib.LoadPlans(lib.Scan()).Revision==book.Revision;
        }
        using (lib.LockLibrary()) lib.Recover();
        check("历史文件被占用时正确提交方案，解锁后刷新补写",deferred && lib.HistoryWarning==null && !File.Exists(pending) && lib.History()[0].Revision==book.Revision,"");
        string data=Path.Combine(cache,b,"asset.txt");
        File.WriteAllText(data,"v1"); rows=lib.Scan(); book=lib.LoadPlans(rows); book.Find(book.Active).Set(b,true);
        File.WriteAllText(data,"v2"); File.SetLastWriteTimeUtc(data,DateTime.UtcNow.AddMinutes(-5));
        bool stale=false;
        try { lib.Apply(book,rows); } catch (IOException) { stale=true; }
        check("同长度资源在预览后被修改时阻止应用",stale && File.Exists(data) && !File.Exists(journal) && lib.History()[0].Revision==book.Revision,"");
    }

    static void TestPlans(Action<string,bool,string> check,string temp)
    {
        string game=Path.Combine(temp,"planTest"), live=Path.Combine(game,"addons"), cache=Path.Combine(game,"RXAddonManager");
        Directory.CreateDirectory(live); File.WriteAllText(Path.Combine(game,"gameinfo.txt"),"");
        var lib=new AddonLibrary(game);
        string a="rx_"+new string('a',32), b="rx_"+new string('b',32), c="rx_"+new string('c',32);
        foreach (string id in new[]{a,b,c,"manual"})
        {
            string dir=Path.Combine(id==a || id=="manual"?live:cache,id,"sound");
            Directory.CreateDirectory(dir);
            if (id!="manual") TextFile.AtomicWriteText(Path.Combine(cache,id+".name"),id.Substring(3,1));
            File.WriteAllText(Path.Combine(dir,id=="manual"?"manual.ogg":"voice.ogg"),id==b?"second":"first");
        }
        var rows=lib.Scan(); var plans=lib.LoadPlans(rows);
        check("首次载入保留已启用组合，不纳入手动插件",plans.Find(plans.Active).Enabled.SetEquals(new[]{a}) && !File.Exists(Path.Combine(cache,"plans.v1")),"");
        string voice=Path.Combine(cache,c,@"sound\voice.ogg");
        var originalTime=File.GetLastWriteTimeUtc(voice);
        File.WriteAllText(voice,"other"); File.SetLastWriteTimeUtc(voice,originalTime);
        var warm=lib.Browse(rows); bool cached=lib.ReusedHashes==2, refused=false;
        try { lib.Apply(plans,warm); } catch (IOException) { refused=true; }
        check("浏览复用哈希但应用重新校验保留时间戳的等长改动",cached && refused && !File.Exists(Path.Combine(cache,"plans.v1")),"");
        File.WriteAllText(voice,"first"); File.SetLastWriteTimeUtc(voice,originalTime);
        var draft=plans.Find(plans.Active).Copy("测试搭配"); draft.Set(c,true);
        check("同路径相同资源可共存，编辑副本不影响当前组合",draft.Problems(rows).Count==0 && plans.Find(plans.Active).Items.Count==1,"");
        var second=rows.Find(p=>p.Id==b);
        var preview=draft.PreviewEnable(new[]{second},rows);
        check("切换草稿保留原组件和其他方案，不移动文件",preview.Conflicts.Count==2 && preview.UseNew.Enabled.SetEquals(new[]{b})
            && preview.UseNew.Items.Count==3 && draft.Enabled.SetEquals(new[]{a,c}) && !draft.Items.Contains(b)
            && Directory.Exists(Path.Combine(live,a)) && Directory.Exists(Path.Combine(cache,b)),"");
        check("仅加入保留旧勾选，重新勾选可切换",preview.AddDisabled.Items.Contains(b) && preview.AddDisabled.Enabled.SetEquals(new[]{a,c})
            && preview.AddDisabled.PreviewEnable(new[]{second},rows).UseNew.Same(preview.UseNew),"");
        var mixed=new AddonPlan("混合").PreviewEnable(new[]{second,rows.Find(p=>p.Id==a)},rows);
        check("批量新增互斥资源不按顺序擅自取舍",mixed.Blockers.Count==1 && mixed.UseNew==null && mixed.AddDisabled.Enabled.Count==0 && mixed.AddDisabled.Items.Count==2,"");
        var reselect=draft.PreviewEnable(new[]{rows.Find(p=>p.Id==a),second},rows);
        check("批量启用同时选中的互斥包不误取消已勾选项",reselect.UseNew==null && reselect.Blockers.Count==1 && reselect.AddDisabled.Enabled.SetEquals(new[]{a,c}),"");
        second.Clashes.Add("manual",1);
        var manual=draft.PreviewEnable(new[]{second},rows);
        check("未托管冲突不能自动禁用",manual.UseNew==null && manual.Blockers.Count==1 && manual.AddDisabled.Enabled.SetEquals(draft.Enabled),"");
        second.Clashes.Remove("manual");
        draft.Set(b,true); draft.Set(a,false);
        check("未启用的两个组件也能提前发现冲突",draft.Problems(rows).Count==1,"");
        plans.All.Add(draft); plans.Active=draft.Name;
        bool blocked=false;
        try { lib.Apply(plans,rows); } catch (IOException) { blocked=true; }
        check("冲突阻止移动文件且不产生历史",blocked && lib.History().Count==0 && Directory.Exists(Path.Combine(live,a)) && Directory.Exists(Path.Combine(cache,b)),"");
        draft.Set(c,false); plans.Favorites.Add(draft.Name); lib.SavePlans(plans); lib.Apply(plans,rows);
        rows=lib.Scan(); var restored=lib.LoadPlans(rows);
        check("方案收藏独立保存，不改变启用记录格式",restored.Favorites.Contains(draft.Name) && !File.ReadAllText(Path.Combine(cache,"plans.v1")).Contains("\t*"),"");
        string manifest=Path.Combine(temp,"combo.rxplan");
        File.WriteAllText(manifest,lib.ExportManifest(draft,rows));
        var ambiguous=lib.ImportManifest(manifest);
        check("方案清单拒绝把相同内容猜配到某个副本",ambiguous.Missing.Count==2,"");
        File.WriteAllText(voice,"third"); rows=lib.Scan();
        File.WriteAllText(manifest,lib.ExportManifest(draft,rows));
        var imported=lib.ImportManifest(manifest);
        check("清单往返保留顺序及禁用成员，不泄漏本机路径",imported.Missing.Count==0 && imported.Plan.Same(draft) && !File.ReadAllText(manifest).Contains(game),"");
        File.WriteAllText(voice,"first");
        var unresolved=lib.ImportManifest(manifest);
        check("清单按内容识别缺失版本，不按名称误绑",unresolved.Missing.Count==2 && unresolved.Missing.Exists(x=>x=="缺失或版本不同：c") &&
            unresolved.Missing.Exists(x=>x=="重复匹配：a") && unresolved.Plan.Items.Count==1 && unresolved.Plan.Enabled.SetEquals(new[]{b}),"");
        check("切换方案后重读保留禁用成员、排列和未托管项",restored.Find(restored.Active).Same(draft) && rows.Exists(p=>p.Active && p.Id==b) && Directory.Exists(Path.Combine(live,"manual")),"");
        var stale=restored.Copy(); lib.SavePlans(restored); blocked=false;
        try { lib.SavePlans(stale); } catch (IOException) { blocked=true; }
        check("旧窗口无法覆盖另一窗口保存的方案",blocked,"");
        string journal=Path.Combine(cache,"apply.pending");
        File.WriteAllText(journal,Guid.NewGuid().ToString("N")+"\n+"+b+"\n-"+a);
        Directory.Move(Path.Combine(live,b),Path.Combine(cache,b));
        using (lib.LockLibrary()) check("模拟应用中断后恢复原组合且可重复检查",lib.Recover() && !lib.Recover() && Directory.Exists(Path.Combine(live,b)),"");
        File.WriteAllText(journal,restored.Revision+"\n-"+b);
        using (lib.LockLibrary()) check("方案已提交的残留记录不会错误回滚",!lib.Recover() && Directory.Exists(Path.Combine(live,b)) && !File.Exists(journal),"");
        var inactive=lib.Scan().Find(p=>p.Id==a); lib.Rename(inactive,"原版配音");
        check("重命名后方案编号仍匹配",lib.Scan().Exists(p=>p.Id==a && p.Name=="原版配音") && restored.All[0].Enabled.Contains(a),"");
        lib.Recycle(lib.Scan().Find(p=>p.Id==a));
        check("资源已卸载时阻止缺项方案生效",restored.All[0].Problems(lib.Scan()).Count==1,"");
        var pendingDelete=lib.Scan(true)[0];
        string edited=Path.Combine(pendingDelete.Dir,"sound","voice.ogg");
        var beforeEdit=File.GetLastWriteTimeUtc(edited);
        File.WriteAllText(edited,"other"); File.SetLastWriteTimeUtc(edited,beforeEdit); blocked=false;
        try { lib.PreparePurge(pendingDelete); } catch (IOException) { blocked=true; }
        check("确认清理前发现同名同长度文件被修改时保留回收项",blocked && File.ReadAllText(edited)=="other","");
        pendingDelete=lib.Scan(true)[0];
        string proof=lib.PreparePurge(pendingDelete);
        blocked=false;
        try { lib.Purge(pendingDelete,null); } catch (IOException) { blocked=true; }
        check("未经确认不能彻底删除回收项",blocked && File.Exists(edited),"");
        File.WriteAllText(edited,"after"); File.SetLastWriteTimeUtc(edited,beforeEdit);
        blocked=false;
        try { lib.Purge(pendingDelete,proof); } catch (IOException) { blocked=true; }
        check("确认框打开后再次替换同长度文件也阻止删除",blocked && File.ReadAllText(edited)=="after","");
        pendingDelete=lib.Scan(true)[0];
        proof=lib.PreparePurge(pendingDelete);
        string extra=Path.Combine(pendingDelete.Dir,"sound","extra.ogg");
        File.WriteAllText(extra,"added");
        blocked=false;
        try { lib.Purge(pendingDelete,proof); } catch (IOException) { blocked=true; }
        check("回收项新增文件后保留整个目录",blocked && File.Exists(edited) && File.Exists(extra),"");
        File.Delete(extra);
        pendingDelete=lib.Scan(true)[0];
        lib.Purge(pendingDelete,lib.PreparePurge(pendingDelete));
        check("清理回收项不影响已启用及未托管目录",lib.Scan(true).Count==0 && Directory.Exists(Path.Combine(live,b)) && Directory.Exists(Path.Combine(live,"manual")),"");
        var update=Path.Combine(temp,"new-sound"); Directory.CreateDirectory(Path.Combine(update,"sound"));
        File.WriteAllText(Path.Combine(update,"sound","voice.ogg"),"v2");
        File.WriteAllText(Path.Combine(update,"readme.txt"),"v2 notes");
        var prior=lib.Scan().Find(p=>p.Id==b);
        lib.UpdatePack(prior,update);
        var updated=lib.Scan().Find(p=>p.Id==b);
        check("更新保留原编号和启用状态，旧版可恢复",updated.Active && lib.Notes(updated).Contains("v2 notes") && File.ReadAllText(Path.Combine(updated.Dir,"sound","voice.ogg"))=="v2" && lib.Scan(true).Count==1 && restored.Find(restored.Active).Enabled.Contains(b),"");
        var previous=lib.Scan(true)[0];
        check("旧版文件完整保留",File.ReadAllText(Path.Combine(previous.Dir,"sound","voice.ogg"))=="second","");
    }
}
