using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Exercise services without a window, game, clipboard or network.
internal static class ServiceTests
{
    internal static void Run(Action<string, bool, string> check, string tmpDir)
    {
        var filters = new FilterSettings { Enabled=true, Selected=2 };
        filters.Current[3]=-20;
        var decodedFilter=FilterSettings.Decode(filters.Encode());
        check("滤镜预设保存、越界拒绝", decodedFilter.Enabled && decodedFilter.Selected==2
            && decodedFilter.Current[3]==-20 && !FilterSettings.Decode(filters.Encode().Replace("-20","-30")).Enabled, "");
        float[] grayFilter=GameFilter.Matrix(new int[]{0,100,0,0});
        float[] normalFilter=GameFilter.Matrix(new int[]{100,100,0,0});
        check("滤镜灰度与原色矩阵", grayFilter[0]==grayFilter[1] && grayFilter[1]==grayFilter[2]
            && normalFilter[0]==1 && normalFilter[6]==1 && normalFilter[12]==1 && normalFilter[20]==0, "");
        check("滤镜仅恢复自己的效果", GameFilter.MayRestore(grayFilter,grayFilter)
            && !GameFilter.MayRestore(normalFilter,normalFilter) && !GameFilter.MayRestore(null,grayFilter)
            && !GameFilter.MayRestore(GameFilter.Matrix(filters.Current),grayFilter), "");
        var legacyFilter=FilterSettings.Decode("1,1,145,100,0,0,117,94,8,-4,120,108,2,-10,115,102,0,12");
        check("滤镜旧默认值升级，手调参数保持静态",legacyFilter.Enabled && legacyFilter.Selected==1
            && legacyFilter.Values[0][4]==65 && legacyFilter.Values[3][4]==35
            && string.Join(",",legacyFilter.Current)=="117,94,8,-4,0"
            && FilterSettings.Decode(legacyFilter.Encode()).Encode()==legacyFilter.Encode(),"");
        check("动态滤镜越界和缺列拒绝",!FilterSettings.Decode(filters.Encode().Replace(",65,",",101,")).Enabled
            && !FilterSettings.Decode(filters.Encode()+",0").Enabled,"");
        var oldNight=FilterSettings.Decode("1,0,120,96,2,0,65,114,90,5,0,100,106,92,4,0,0,112,98,1,0,35");
        var tunedNight=FilterSettings.Decode("1,1,120,96,2,0,64,114,90,6,0,100,106,92,4,0,0,112,98,1,0,35");
        check("两档暗景仅迁移旧默认值，逐档保留手调参数",
            oldNight.Encode()==new FilterSettings{Enabled=true,Automatic=false}.Encode()
            && string.Join(",",tunedNight.Values[0])=="120,96,2,0,64"
            && string.Join(",",tunedNight.Current)=="114,90,6,0,100","");
        using(var mask=GameFilter.HudMask(1f))
        using(var halfMask=GameFilter.HudMask(0.5f))
        {
            check("HUD 保护覆盖三行和图标，保留行间背景",
                mask.GetPixel(22,28).A==255 && mask.GetPixel(130,78).A==255 &&
                mask.GetPixel(160,128).A==255 && mask.GetPixel(130,53).A==0 &&
                mask.GetPixel(250,78).A==0 && mask.GetPixel(58,78).A>0 &&
                mask.GetPixel(58,78).A<255 && halfMask.GetPixel(65,39).A==255,"");
        }
        System.Drawing.Point anchor;
        var monitor=new System.Drawing.Rectangle(0,0,2560,1440);
        var window=new System.Drawing.Rectangle(130,70,1920,1080);
        float ratio=GameFilter.HudLayout(window,monitor,out anchor);
        check("1080P 等比放大到 2K",Math.Abs(ratio-4f/3)<0.001 && anchor.X==0 && anchor.Y==1440,"");
        GameFilter.HudLayout(new System.Drawing.Rectangle(0,0,1280,960),monitor,out anchor);
        check("4:3 居中放大避开黑边",anchor.X==320 && anchor.Y==1440,"");
        foreach(int screenHeight in new int[]{720,960,1080,1440})
        {
            var client=new System.Drawing.Rectangle(25,40,screenHeight*16/9,screenHeight);
            check("原生 HUD 固定像素 "+screenHeight,GameFilter.HudLayout(client,System.Drawing.Rectangle.Empty,out anchor)==1f
                && anchor.X==25 && anchor.Y==40+screenHeight,"");
        }
        foreach(float screenHeight in new float[]{1f,4f/3,1.5f,2f})
        using(var regular=GameFilter.HudMask(screenHeight))
        using(var marker=GameFilter.HudMask(screenHeight,true))
        {
            bool aligned=regular.Size==marker.Size;
            for(int y=0;y<regular.Height && aligned;y+=2)
                for(int x=0;x<regular.Width;x+=2)
                {
                    System.Drawing.Color shade=regular.GetPixel(x,y), green=marker.GetPixel(x,y);
                    if(shade.A!=green.A || (green.A>0 && (green.G<254 || green.R!=0 || green.B!=0))) { aligned=false; break; }
                }
            check("HUD 绿色标记与补偿范围一致 "+screenHeight,aligned,"");
        }
        check("HUD 补偿随增益变化，原色和纯增色不压暗",
            GameFilter.HudAlpha(GameFilter.Matrix(new int[]{150,100,0,0}))==0 &&
            GameFilter.HudAlpha(GameFilter.Matrix(new int[]{100,200,0,0}))==128,"");
        var autoFilter=new FilterSettings { Enabled=true,Selected=1 };
        autoFilter.AutoValues[2]=80;
        var autoCopy=FilterSettings.Decode(autoFilter.Encode());
        var savedFilter=autoFilter.Encode(forStorage:true);
        var startupFilter=FilterSettings.Decode(autoFilter.Encode(),forStorage:true);
        check("旧配置已启用时重启仍关闭滤镜，保留模式、预设和参数",
            !startupFilter.Enabled && startupFilter.Encode()==savedFilter
            && savedFilter=="0"+autoFilter.Encode().Substring(1),"");
        check("保存设置不影响本次启用及滤镜进程",autoFilter.Enabled && autoCopy.Enabled
            && !FilterSettings.Decode(savedFilter).Enabled,"");
        check("自动档配置独立保存，旧版进入手动档",autoCopy.Automatic && autoCopy.AutoValues[2]==80
            && autoCopy.Selected==1 && !oldNight.Automatic && autoCopy.Current[2]==2
            && !FilterSettings.Decode(autoFilter.Encode()+",1").Enabled,"");
        var shadowAuto=autoCopy.Evaluate(new int[]{0x121212,0x171717});
        var mixedAuto=autoCopy.Evaluate(new int[]{0x121212,0x171717,0x999999});
        check("自动档全暗增强、遇亮收敛、纯黑与亮场恢复原色",
            shadowAuto[0]>mixedAuto[0] && mixedAuto[0]>1 && GameFilter.Same(normalFilter,autoCopy.Evaluate(null))
            && GameFilter.Same(normalFilter,autoCopy.Evaluate(new int[]{0,0}))
            && GameFilter.Same(normalFilter,autoCopy.Evaluate(new int[]{0xc4c4c4,0xffffff})),"");
        autoCopy.AutoValues[0]=0;
        check("自动档零强度保持原色",GameFilter.Same(normalFilter,autoCopy.Evaluate(new int[]{0x181818})),"");
        var previousAuto=FilterSettings.Decode(autoFilter.Encode().Replace(",100,50,80,P2",",84,37,15"));
        check("旧自动档保留强度和鲜艳度，旧速度不作为暗部优先",
            previousAuto.Automatic && previousAuto.Enabled && previousAuto.Selected==1
            && string.Join(",",previousAuto.AutoValues)=="84,37,75"
            && !FilterSettings.Decode(autoFilter.Encode().Replace(",80,P2",",101,P2")).Enabled,"");
        var backlit=new int[100];
        for(int i=0;i<100;i++) backlit[i]=i<10 ? 0xffffff : 0x141414;
        Func<int,float> shadowLevel=delegate(int priority) {
            float[] m=GameFilter.SceneMatrix(new int[]{100,50,priority},backlit,true);
            return 20*(m[0]+m[5]+m[10])+255*m[20];
        };
        check("一成强光下优先级越高阴影越清楚，默认档保留提亮",
            shadowLevel(0)<27 && shadowLevel(0)<shadowLevel(50) && shadowLevel(50)<shadowLevel(75)
            && shadowLevel(75)>40 && shadowLevel(75)<shadowLevel(100),"");
        float lastShadow=shadowLevel(75);
        bool gradualLights=true;
        for(int i=10;i<35;i++)
        {
            backlit[i]=0xffffff;
            float nextShadow=shadowLevel(75);
            gradualLights &= nextShadow<=lastShadow+0.01f && lastShadow-nextShadow<2;
            lastShadow=nextShadow;
        }
        check("亮区占比从一成逐步增长时阴影平滑回落",gradualLights,"");
        check("大面积亮区恢复高光限制",Math.Abs(shadowLevel(100)-shadowLevel(0))<0.01f,"");
        for(int i=0;i<100;i++) backlit[i]=i<20 ? 0xb4b4b4 : 0x141414;
        check("手电照墙仍保留暗处层次",shadowLevel(75)>38 && shadowLevel(75)>shadowLevel(0),"");
        var histogramFilter=new FilterSettings();
        var blackPatch=histogramFilter.Evaluate(new int[]{0,0,0x191919,0x232323});
        var texture=histogramFilter.Evaluate(new int[]{0x030303,0x070707,0x161616,0x232323});
        var redLight=histogramFilter.Evaluate(new int[]{0x100000,0x200000,0xff0000});
        check("自动黑位保留纯黑，有纹理的阴影有限提亮",blackPatch[20]==0 && texture[20]>0
            && texture[20]*255<=13.01f && redLight[0]+redLight[20]<=1.0001f,"");
        var centerPixels=new int[576];
        var border=new int[576];
        int outside=0;
        for(int i=0;i<576;i++)
        {
            bool center=i%32>=8 && i%32<24 && i/32>=4 && i/32<14;
            centerPixels[i]=center ? 0x101010 : 0x777777;
            border[i]=!center && outside++<160 ? 0x101010 : 0x777777;
        }
        var centerDark=histogramFilter.Evaluate(centerPixels);
        var edgeDark=histogramFilter.Evaluate(border);
        check("相同亮度分布时优先照顾中央暗区",centerDark[6]>edgeDark[6],"");
        var history=new GameFilter.SceneHistory();
        var autoHistory=new GameFilter.SceneHistory();
        autoHistory.Observe(texture,true);
        var jitter=(float[])texture.Clone();
        jitter[6]+=0.05f;
        autoHistory.Observe(jitter,true);
        check("自动档忽略轻微曝光抖动",Object.ReferenceEquals(autoHistory.Accepted,texture),"");
        var cadence=new GameFilter.SceneHistory();
        cadence.Observe(texture,true);
        for(int i=0;i<3;i++) cadence.Observe(jitter,true);
        bool gradualDelay=cadence.SampleDelay==320;
        for(int i=0;i<9;i++) cadence.Observe(texture,true);
        check("稳定暗场分两档降频且最长间隔为400毫秒",gradualDelay && cadence.SampleDelay==400,"");
        cadence.Observe(normalFilter,true);
        bool quickCheck=cadence.SampleDelay==120;
        cadence.Observe(normalFilter,true);
        check("稳定后转亮仍快速确认并恢复常规采样",quickCheck && cadence.SampleDelay==240
            && GameFilter.Same(cadence.Accepted,normalFilter),"");
        for(int i=0;i<9;i++) cadence.Observe(normalFilter,true);
        bool stableDay=cadence.SampleDelay==400;
        cadence.Observe(texture,true);
        cadence.Observe(normalFilter,true);
        check("亮场降频后短暂闪暗不改变曝光",stableDay && cadence.SampleDelay==240
            && GameFilter.Same(cadence.Accepted,normalFilter),"");
        for(int i=0;i<9;i++) cadence.Observe(texture,false);
        check("手动档稳定后保留原采样频率",cadence.SampleDelay==240,"");
        autoHistory.Observe(mixedAuto,true);
        autoHistory.Observe(mixedAuto,true);
        check("自动档持续转向灯下时分步调整",autoHistory.Accepted[6]<texture[6]
            && autoHistory.Accepted[6]>mixedAuto[6],"");
        autoHistory.Observe(normalFilter,true);
        autoHistory.Observe(normalFilter,true);
        check("自动档确认亮场后直接恢复原色目标",GameFilter.Same(autoHistory.Accepted,normalFilter),"");
        history.Observe(texture);
        history.Observe(normalFilter);
        bool pendingFlash=history.Confirming && GameFilter.Same(history.Accepted,texture);
        history.Observe(texture);
        bool ignoredFlash=!history.Confirming && GameFilter.Same(history.Accepted,texture);
        history.Observe(normalFilter);
        history.Observe(normalFilter);
        check("一次闪光不改变曝光，持续切换到亮场正常收回",pendingFlash && ignoredFlash
            && !history.Confirming && GameFilter.Same(history.Accepted,normalFilter),"");
        int[] night=FilterSettings.Default(0);
        var dim=new int[]{0x202020,0x282828,0x101010,0x181818};
        float[] dark=GameFilter.SceneMatrix(night,dim);
        float[] light=GameFilter.SceneMatrix(night,new int[]{0xaaaaaa,0xf0f0f0,0xffffff});
        float[] vivid=GameFilter.SceneMatrix(night,new int[]{0xff8800,0x00ff00});
        Func<float[],int,float> filteredGray=(m,x)=>x*(m[0]+m[5]+m[10])+255*m[20];
        var deep=GameFilter.SceneMatrix(FilterSettings.Default(1),dim);
        check("暗景限制黑位并拉开阴影层次，深暗档保留更强提亮",
            filteredGray(dark,0)<=9 && filteredGray(dark,32)-filteredGray(dark,16)>24
            && filteredGray(deep,0)<=15 && filteredGray(deep,32)>filteredGray(dark,32),"");
        check("暗景增强提亮并拉开暗阶，亮景白点不漂移",filteredGray(dark,32)>56
            && filteredGray(dark,32)-filteredGray(dark,16)>18 && filteredGray(light,32)<44
            && Math.Abs(filteredGray(light,255)-255)<0.01f,"");
        check("浓色减弱增色，亮灯限制暗景增益",vivid[0]-vivid[1]<light[0]-light[1]
            && filteredGray(GameFilter.SceneMatrix(night,new int[]{0x101010,0x101010,0xffffff}),255)<255.01f,"");
        // gm_construct 暗室与灯下地砖，平均亮度相近时仍应按亮区余量区分。
        var mixed=new int[100];
        for(int i=0;i<mixed.Length;i++) mixed[i]=i<10 ? 0x8c8c8c : 0x0f0f0f;
        var lamps=GameFilter.SceneMatrix(FilterSettings.Default(1),mixed);
        check("全暗场加强暗阶，混合照明保留地面高光",
            filteredGray(deep,20)>60 && filteredGray(lamps,110)<170 && filteredGray(lamps,110)>125
            && filteredGray(lamps,140)<210 && filteredGray(lamps,20)<filteredGray(deep,20),"");
        var neutral=GameFilter.SceneMatrix(new int[]{100,96,2,0,100},dim);
        check("极暗画面保留红色层次，原色设置不强制增色",
            deep[0]-deep[1]>2.8f && neutral[1]==0 && neutral[5]==0,"");
        float[] step=GameFilter.Approach(light,dark,32);
        bool gradual=step[20]>light[20] && step[20]<dark[20];
        for(int j=0;j<150;j++) step=GameFilter.Approach(step,dark,32);
        var calm=new GameFilter.SceneHistory();
        calm.Observe(dark);
        var noise=(float[])dark.Clone();
        noise[6]+=0.01f;
        noise[20]+=0.0005f;
        calm.Observe(noise);
        check("滤镜微小波动不反复改色",Object.ReferenceEquals(calm.Accepted,dark),"");
        var fastFrames=dark;
        var slowFrames=dark;
        bool smooth=true;
        for(int j=0;j<30;j++)
        {
            float[] previous=slowFrames;
            slowFrames=GameFilter.Approach(previous,light,32);
            fastFrames=GameFilter.Approach(GameFilter.Approach(fastFrames,light,16),light,16);
            smooth &= slowFrames[6]<=previous[6] && previous[6]-slowFrames[6]<=0.084f;
        }
        check("转亮单步限幅，不同帧间隔下响应接近，卡顿后不跳变",
            smooth && Math.Abs(fastFrames[6]-slowFrames[6])<0.01f
            && dark[6]-GameFilter.Approach(dark,light,900)[6]<0.126f,"");
        check("滤镜平滑过渡且恢复只认最后一次写入",gradual && GameFilter.Same(step,dark)
            && GameFilter.MayRestore(step,dark) && !GameFilter.MayRestore(step,light),"");
        var fixedPreset=FilterSettings.Default(2);
        check("静态预设与黑屏回退",GameFilter.Same(GameFilter.Matrix(fixedPreset),GameFilter.SceneMatrix(fixedPreset,dim))
            && GameFilter.Same(GameFilter.Matrix(night),GameFilter.SceneMatrix(night,new int[576])),"");
        using (var scene=new System.Drawing.Bitmap(640,360,System.Drawing.Imaging.PixelFormat.Format32bppRgb))
        using (var filterSample=new System.Drawing.Bitmap(32,18,System.Drawing.Imaging.PixelFormat.Format32bppRgb))
        using (var surface=System.Drawing.Graphics.FromImage(scene))
        using (var context=new System.Drawing.BufferedGraphicsContext())
        using (var buffer=context.Allocate(surface,new System.Drawing.Rectangle(0,0,640,360)))
        {
            // 从可读的内存 DC 取样，Graphics.FromImage 的临时 HDC 只适合写入。
            var graphics=buffer.Graphics;
            int[] rgb=new int[576];
            graphics.Clear(System.Drawing.Color.White);
            using (var brush=new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(16,32,48)))
                graphics.FillRectangle(brush,64,36,512,288);
            var center=new System.Drawing.Rectangle(64,36,512,288);
            bool sampled=GameFilter.Reduce(graphics,center,filterSample,rgb) && Array.TrueForAll(rgb,p=>(p&0xffffff)==0x102030);
            graphics.Clear(System.Drawing.Color.White);
            check("滤镜缩采样裁掉边缘并刷新明暗帧",sampled && GameFilter.Reduce(graphics,center,filterSample,rgb)
                && Array.TrueForAll(rgb,p=>(p&0xffffff)==0xffffff),"暗帧="+sampled+"，首像素="+rgb[0].ToString("X8"));
        }
        var packet = new byte[] {255,255,255,255,68,2,0,65,0,0,0,0,0,0,0,0,0,1,0,0,0,0,0,0,0,0,0};
        var rawNames = ServerQueryService.ReadPlayerNames(packet,true);
        check("空名仍占位，不能按完整名单恢复", rawNames.Count==2 && ServerQueryService.ParseA2SPlayerNames(packet).Count==1
            && JoinSession.CheckRoster("me",2,2,rawNames)==JoinSession.Roster.Loading,"");
        packet[5]=1;
        check("名单条数不符时不可重试",ServerQueryService.ReadPlayerNames(packet,true).Count==0,"");
        packet[5]=2;
        Array.Resize(ref packet,packet.Length-1);
        check("截断名单不可重试",ServerQueryService.ReadPlayerNames(packet,true).Count==0,"");
        var namesForJoin=new List<string>{"foo","bar"};
        check("完整满员且不含本人",JoinSession.CheckRoster("me",2,2,namesForJoin)==JoinSession.Roster.FullAbsent
            && JoinSession.CheckRoster("",2,2,namesForJoin)==JoinSession.Roster.Unknown
            && JoinSession.CheckRoster("me",2,3,namesForJoin)==JoinSession.Roster.Unknown
            && JoinSession.CheckRoster("me",3,3,namesForJoin)==JoinSession.Roster.Unknown
            && JoinSession.CheckRoster("FO",2,2,namesForJoin)==JoinSession.Roster.PossibleSelf,"");
        foreach(string loadingName in new[]{"   ","Loading...","unconnected","正在连接","加载中"})
            check("加载占位保护 "+loadingName,JoinSession.CheckRoster("me",1,1,new List<string>{loadingName})==JoinSession.Roster.Loading,"");
        var guard=new JoinSession();
        guard.StartWatch();
        guard.BeginCooldown("me");
        long hz=System.Diagnostics.Stopwatch.Frequency, at=guard.AttemptTicks+30*hz;
        guard.RecordScene("menu",at);
        guard.RecordScene("nogame",at+hz);
        guard.RecordScene("other",at+2*hz);
        check("未知画面不计入冷却结束确认",guard.EndOcrChecks==0,"");
        guard.RecordScene("menu",at+3*hz);
        guard.RecordScene("list",at+4*hz);
        check("两次有效画面确认",guard.EndOcrChecks==2,"");
        check("连接前段与末段加快识屏",guard.WatchOcrIntervalMs(guard.AttemptTicks)==500
            && guard.WatchOcrIntervalMs(guard.AttemptTicks+12*hz)==750 && guard.WatchOcrIntervalMs(at)==500,"");
        guard.RosterGuard=true;
        check("名单保底阶段降低识屏频率",guard.WatchOcrIntervalMs(at)==1500,"");
        guard.CooldownUntilTicks=guard.AttemptTicks+180*hz;
        var absent=JoinSession.Roster.FullAbsent;
        check("名单连续确认遇到空名中断",!guard.ObserveRoster(absent,at+6*hz)
            && !guard.ObserveRoster(absent,at+14*hz) && !guard.ObserveRoster(JoinSession.Roster.Loading,at+22*hz)
            && guard.RosterHits==0,"");
        guard.RecordScene("loading",at+27*hz);
        check("识屏仍在加载时不累积",!guard.ObserveRoster(absent,at+30*hz) && guard.RosterHits==0,"");
        check("无响应优先于满员名单",!guard.RecordScene("hung",at+34*hz)
            && !guard.ObserveRoster(absent,at+35*hz) && guard.RosterHits==0,"");
        guard.RecordScene("other",at+36*hz);
        check("三次完整满员才恢复，重复回调及超时无效",!guard.ObserveRoster(absent,at+38*hz)
            && !guard.ObserveRoster(absent,at+39*hz) && !guard.ObserveRoster(absent,at+46*hz)
            && guard.ObserveRoster(absent,at+54*hz) && !guard.ConfirmRosterRetry(at+53*hz)
            && guard.ConfirmRosterRetry(at+57*hz) && !guard.ConfirmRosterRetry(at+61*hz)
            && !guard.ObserveRoster(absent,guard.CooldownUntilTicks),"");
        guard.ResumeWatch();
        check("恢复监测后旧名单无效",!guard.RosterGuard && !guard.ObserveRoster(absent,at+62*hz),"");
        var owner = new JoinSession();
        var contender = new JoinSession();
        string leaseName = @"Local\RXJoinTest_" + Guid.NewGuid().ToString("N");
        try
        {
            check("第二个挤服任务不能同时启动",owner.TryReserveJoin(leaseName) && !contender.TryReserveJoin(leaseName),"");
            owner.Stop();
            check("停止后另一实例可接手",contender.TryReserveJoin(leaseName),"");
        }
        finally { owner.Stop(); contender.Stop(); }
        var stalled=new JoinSession();
        stalled.StartWatch();
        stalled.BeginCooldown();
        long startHung=stalled.AttemptTicks;
        check("短暂卡顿、间隔过长及旧帧不能推定加载",!stalled.RecordScene("hung",startHung-1)
            && !stalled.RecordScene("hung",startHung) && !stalled.RecordScene("other",startHung+hz)
            && !stalled.RecordScene("hung",startHung+2*hz) && !stalled.RecordScene("hung",startHung+10*hz),"");
        check("高频采样仍需持续无响应一秒",!stalled.RecordScene("hung",startHung+10*hz+hz/2)
            && stalled.RecordScene("hung",startHung+11*hz),"");
        stalled.BeginCooldown();
        check("不同连接不累计无响应",!stalled.RecordScene("hung",stalled.AttemptTicks),"");
        stalled.SawConfirmFail=true;
        check("无响应后未知画面保持防重连",stalled.HoldUncertain("hung") && stalled.HoldUncertain("other")
            && stalled.HoldUncertain("fail") && !stalled.SawConfirmFail && stalled.OcrHoldSend
            && stalled.Summary()=="等待游戏响应" && stalled.HoldUncertain("modal_full")
            && stalled.HoldUncertain("blank") && stalled.HoldUncertain("nogame")
            && !stalled.HoldUncertain("menu") && !stalled.HoldUncertain("loading_plugin"), "");
        stalled.ResumeWatch();
        check("恢复监测清除无响应保护",!stalled.OcrHoldSend && !stalled.HoldUncertain("other"), "");
        string detail;
        var health = new AppPaths(Path.Combine(tmpDir, "health-private-dir"));
        Directory.CreateDirectory(health.Root);
        File.WriteAllText(health.Settings, "MySteamName=private-nickname\nHubKey=private-token\n");
        File.WriteAllText(health.Custom, "private-title\u0001[RXIMG:LOCAL]custom-images\\private-card.png\u0002");
        string summary = LocalHealth.Inspect(health, new string[] { "crosshairs\\private-missing.png", @"\\example.invalid\private\test.png" });
        check("本地诊断只统计缺图，跳过外部引用并隐藏个人信息", summary.Contains("引用 2，缺失 1，未检查 1")
            && summary.Contains("本地卡片图片：引用 1，缺失 1") && !summary.Contains("private") && !summary.Contains("example.invalid"), "");
        var featured = CrosshairCollection.Build();
        bool featuredOk = featured.Count == 20;
        var featuredNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var featuredImages = new HashSet<string>();
        int sourced = 0;
        foreach (var entry in featured)
        {
            var p = entry.Preset;
            featuredOk &= featuredNames.Add(p.Name);
            if (entry.Source.StartsWith("https://prosettings.net/blog/", StringComparison.Ordinal)) sourced++;
            else featuredOk &= entry.Group == "原创" || entry.Group == "醒目";
            string code = CrosshairShare.Encode(p);
            var restored = CrosshairCode.Parse("分享：" + code, out detail);
            featuredOk &= restored != null && CrosshairShare.Encode(restored) == code;
            using (var tile = CrosshairShare.Render(p))
            using (var stream = new MemoryStream())
            {
                tile.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                featuredOk &= tile.Height <= 38 && featuredImages.Add(Convert.ToBase64String(stream.ToArray()));
            }
        }
        check("精选库 12 套有出处，名称和渲染结果无重复", sourced == 12 && featuredNames.Count == 20 && featuredImages.Count == 20, "");
        var small = featured[0];
        var enlarged = small.ForDisplay(0);
        check("推荐大小放大小准星，手选倍率可分享且原始参数不变", enlarged.ScalePct > 100 && small.ForDisplay(100).ScalePct == 100
            && CrosshairCode.Parse(CrosshairShare.Encode(small.ForDisplay(300)), out detail).ScalePct == 300
            && small.Preset.ScalePct == 100 && enlarged.Length == small.Preset.Length, "");
        check("精选库 20 套均可完整绘制、分享并重新导入", featuredOk, "");
        var rxSource = new CrosshairPreset { Name = "本地方案", Starred = true, OffsetX = 12, OffsetY = -7,
            ColorIndex = Overlay.Palette.Length, Rgb = 0x12abcd, ScalePct = 325, ScaleStroke = false, OpacityPct = 73,
            Details = new CrossDetails { DotColor = 0x123457, DotOpacity = 61, DotShape = 2, EdgeColor = 0xabcdef,
                EdgeOpacity = 47, VerticalLength = 13, VerticalGap = 3, HiddenArms = 5, Radius = 17, RingWidth = 3 } };
        string rxCode = CrosshairShare.Encode(rxSource);
        var rxBack = CrosshairShare.Decode("队友：试试这个「" + rxCode + "」！");
        check("C3 聊天提取与高级参数往返", rxBack.Details.Encode() == rxSource.Details.Encode()
            && rxBack.ScalePct == 325 && !rxBack.ScaleStroke && rxBack.Rgb == rxSource.Rgb && rxBack.OpacityPct == 73, "");
        check("C3 不分享名称、偏移和星标", rxBack.Name != rxSource.Name && !rxBack.Starred
            && rxBack.OffsetX == 0 && rxBack.OffsetY == 0 && CrosshairShare.Encode(rxBack) == rxCode, "");
        foreach (string invalidRx in new[] { rxCode.Substring(0, rxCode.Length - 2) + (rxCode[rxCode.Length - 2] == 'A' ? "B" : "A")
            + rxCode[rxCode.Length - 1], rxCode + "\n" + rxCode })
        {
            bool rxRejected = false;
            try { CrosshairShare.Decode(invalidRx); } catch (FormatException) { rxRejected = true; }
            check(invalidRx.Length == rxCode.Length ? "C3 拒绝校验错码" : "C3 拒绝多码", rxRejected, "");
        }
        rxSource.CustomImagePath = "local.png";
        bool rxImageRejected = false;
        try { CrosshairShare.Encode(rxSource); } catch (InvalidOperationException) { rxImageRejected = true; }
        check("C3 图片方案拒绝生成分享码", rxImageRejected, "");
        var rxArm = new CrosshairPreset { Thickness = 1, DotSize = 0, OutlineWidth = 0, Gap = 3, Length = 8,
            OpacityPct = 50, Details = new CrossDetails { HiddenArms = 13 } };
        using (var rxLayer = CrosshairShare.Render(rxArm))
        using (var rxStream = new MemoryStream())
        {
            rxLayer.Save(rxStream, System.Drawing.Imaging.ImageFormat.Png);
            rxStream.Position = 0;
            using (var rxPng = new System.Drawing.Bitmap(rxStream))
            {
                int rxCenter = rxPng.Width / 2;
                check("C3 透明 PNG 单右臂保留原中心及全局透明度", rxPng.Width == rxPng.Height && rxPng.Width % 2 == 1
                    && rxCenter >= 11 && rxPng.GetPixel(rxCenter - 4, rxCenter).A == 0
                    && rxPng.GetPixel(rxCenter + 3, rxCenter).A == 0 && rxPng.GetPixel(rxCenter + 4, rxCenter).A == 128
                    && rxPng.GetPixel(rxCenter + 11, rxCenter).A == 128, "");
            }
        }
        var ringCross = CrosshairCode.Parse(CrosshairCode.OwExample, out detail);
        var circle = CrosshairCode.Parse("Type\tCircle\r\nColor: Cyan\r\nCenter Gap: 12\r\nDot Size: 3\r\nDot Opacity: 0%", out detail);
        check("守望中英文圆环与圆环十字", ringCross != null && ringCross.StyleIndex == 8 && ringCross.Gap == 6 && ringCross.DotSize == 2
            && circle != null && circle.StyleIndex == 7 && circle.Length == 12 && circle.DotSize == 0 && circle.Rgb == 0xffff, detail);
        var owDot = CrosshairCode.Parse("类型：点，准点大小：3，准点不透明度：80%，不透明度：0%", out detail);
        check("守望独立点透明度与无效输入", owDot != null && owDot.StyleIndex == 6 && owDot.OpacityPct == 80
            && CrosshairCode.Parse("Type: Dot; Dot Opacity: 0", out detail) == null && CrosshairCode.Parse("类型：十字；长度：-5", out detail) == null, "");
        check("CS 整段示例可用，单行线宽引导粘贴整套参数", CrosshairCode.Parse(CrosshairCode.CsExample, out detail) != null
            && CrosshairCode.Parse("cl_crosshairthickness 0.5", out detail) == null && detail.Contains("线宽") && detail.Contains("CS 示例"), "");
        var cfg = CrosshairCode.Parse("cl_crosshairsize 2; cl_crosshairgap \"-2\"; cl_crosshaircolor 5; cl_crosshaircolor_r 123; cl_crosshair_t true", out detail);
        check("CS 配置文本解析及混杂指令拒绝", cfg != null && cfg.StyleIndex == 5 && cfg.Gap == 2 && cfg.Rgb == 0x7bff00
            && CrosshairCode.Parse("cl_crosshairsize 3; echo test", out detail) == null, "");
        var thin = CrosshairCode.Parse("0;P;c;1;h;0;0t;1;0l;5;0o;2;0a;1;1b;0", out detail);
        using (var cross = new Overlay())
        using (var bitmap = new System.Drawing.Bitmap(100, 100))
        using (var g = System.Drawing.Graphics.FromImage(bitmap))
        {
            ringCross.ApplyScalarToOverlay(cross);
            bool centered = true;
            foreach (int width in new int[] { 1, 2 })
            foreach (int size in new int[] { 1, 2, 3, 4 })
            {
                cross.Thickness = width; cross.DotSize = size;
                g.Clear(System.Drawing.Color.Transparent);
                cross.DrawCrosshair(g, 50, 50);
                int area = 0, mx = 0, my = 0;
                for (int i = 47; i <= 52; i++)
                for (int j = 47; j <= 52; j++)
                {
                    int a = bitmap.GetPixel(i, j).A;
                    area += a; mx += i * a; my += j * a;
                }
                int axis = 100 - (width == 2 ? 1 : 0);
                centered &= 2 * mx == axis * area && 2 * my == axis * area && Math.Abs(area - 255 * size * size) < 10;
            }
            check("圆环十字不同奇偶线宽和点径共用中心且保持覆盖面积", centered, "");
            var custom = thin.Clone();
            custom.Starred = true; custom.DotSize = 1;
            custom.Details = new CrossDetails { DotColor = 0xff0001, DotOpacity = 50, VerticalLength = 9, VerticalGap = 5, HiddenArms = 1 };
            var customBack = CrosshairPreset.DeserializePresets(CrosshairPreset.SerializePresets(new List<CrosshairPreset> { custom }))[0];
            customBack.ApplyScalarToOverlay(cross);
            g.Clear(System.Drawing.Color.Transparent); cross.DrawCrosshair(g, 50, 50);
            var middle = bitmap.GetPixel(50, 50);
            check("高级准星独立点色和透明度、纵臂、隐藏左臂及星标往返", customBack.Starred && custom.MatchesOverlay(cross)
                && middle.R == 255 && middle.A == 128 && bitmap.GetPixel(45,50).A == 0 && bitmap.GetPixel(55,50).G == 255
                && bitmap.GetPixel(50,63).G == 255 && bitmap.GetPixel(50,54).A == 0, "");
            thin.ApplyScalarToOverlay(cross);
            bool symmetric = true;
            foreach (int pct in new int[] { 50, 100, 133, 150, 200, 300, 500 })
            {
                cross.ScalePct = pct;
                g.Clear(System.Drawing.Color.Transparent);
                cross.DrawCrosshair(g, 50, 50);
                int axis = pct == 150 || pct == 200 ? 99 : 100;
                for (int i = 1; i < 99; i++)
                {
                    int alpha = bitmap.GetPixel(i, 50).A;
                    symmetric &= alpha == bitmap.GetPixel(axis - i, 50).A && alpha == bitmap.GetPixel(50, i).A;
                    if (pct == 100) symmetric &= (alpha != 0) == (Math.Abs(i - 50) >= 3 && Math.Abs(i - 50) <= 7);
                }
            }
            check("绿色细十字四臂对称、间隙与臂长正确", symmetric, "");
            cross.ScaleStroke = false;
            var savedScale = CrosshairPreset.FromOverlay("放大", cross);
            var loadedScale = CrosshairPreset.DeserializePresets(CrosshairPreset.SerializePresets(new List<CrosshairPreset> { savedScale }))[0];
            check("准星缩放随方案往返，基础线宽不变", loadedScale.ScalePct == 500 && !loadedScale.ScaleStroke && loadedScale.MatchesOverlay(cross), "");
        }
        var cs = CrosshairCode.Parse("CSGO-wAD3c-ykt5L-zvZ98-vBisR-6sWPA", out detail);
        check("CS 短码：青色、负间距与无描边", cs != null && cs.Rgb == 65535 && cs.Gap == 0 && cs.OutlineWidth == 0, detail);
        var modern = CrosshairCode.Parse("CSvbPubOq37zTGqtsPTP5QTrp5CB4xFXiKRLfzJsm49ZRe", out detail);
        check("CS2 长码：红色中心点", modern != null && modern.Rgb == 0xff0000 && modern.Length == 5 && modern.DotSize == 1, detail);
        var val = CrosshairCode.Parse("0;s;1;P;c;8;u;1234ABFF;h;0;0l;4;0o;2;1b;0;A;c;2;S;c;3", out detail);
        check("无畏契约仅取主准星，方案保留 RGB", val != null && val.Length == 4 && val.Gap == 2
            && CrosshairPreset.DeserializePresets(CrosshairPreset.SerializePresets(new List<CrosshairPreset> { val }))[0].Rgb == 0x1234ab, detail);
        var point = CrosshairCode.Parse("0;P;d;1;z;3;0b;0;1b;0", out detail);
        check("无畏契约单点", point != null && point.StyleIndex == 6 && point.DotSize == 3, detail);
        check("拒绝错码、不可见主准星和截断输入", CrosshairCode.Parse("CSGO-wAD3c-ykt5L-zvZ98-vBisR-6sWPB", out detail) == null
            && CrosshairCode.Parse("0;P;0b;0;1b;0", out detail) == null && CrosshairCode.Parse("0;P;c", out detail) == null
            && CrosshairCode.Parse("0;P;c;8;u;123", out detail) == null && CrosshairCode.Parse("0;P;q;1", out detail) == null, "");
        var paths = new AppPaths(Path.Combine(tmpDir, "services"));
        Directory.CreateDirectory(paths.Images);
        var ini = new SettingsStore();
        ini.Set("Checked", "");
        ini.Set("IgnoredServer", "one");
        ini.Set("IgnoredServer", "two");
        ini.Set("Value", "a=b=c");
        bool saved = ini.Save(paths.Settings);
        var settings = new List<KeyValuePair<string, string>>(SettingsStore.Read(paths.Settings));
        check("配置往返：空值、重复键和等号", saved && settings.Count == 4 && settings[0].Value == ""
            && settings[1].Value == "one" && settings[2].Value == "two" && settings[3].Value == "a=b=c", "");

        var session = new JoinSession();
        session.SetTargets(new List<string> { "first", "second" });
        session.StartTyping();
        IntPtr game = new IntPtr(42);
        int pasteGeneration = session.Generation;
        check("粘贴前检查前台，切窗后不补发回车", session.CanSend(pasteGeneration, game, game)
            && !session.CanSend(pasteGeneration, game, new IntPtr(43)) && !session.CanSend(pasteGeneration, IntPtr.Zero, IntPtr.Zero), "");
        check("只还原本次写入的命令，保留玩家另行复制的相同文本", JoinSession.OwnsPaste("connect a", 7, "connect a", 7)
            && !JoinSession.OwnsPaste("connect a", 7, "connect a", 8) && !JoinSession.OwnsPaste("connect a", 7, "connect b", 7)
            && !JoinSession.OwnsPaste(null, 0, null, 0), "");
        check("轮询准备不消耗目标",session.PeekTarget()=="first" && session.PeekTarget()=="first","");
        bool rotation = session.NextTarget() == "first" && session.NextTarget() == "second";
        session.SetTargets(new List<string> { "other" });
        check("轮询与替换目标", rotation && session.NextTarget() == "other", "");
        session.Stop();
        session.StartWatch();
        session.SetWatchResult(2,0,0,0,8,9);
        check("无 VIP 排队显示空位差额",session.Summary()=="还差 1 个空位","");
        session.SetWatchResult(2,0,0,0,9,9,36*hz);
        check("同服保护倒数随时间更新并自行消失",session.PollHint(33*hz)=="同服保护剩余 3 秒"
            && session.PollHint(36*hz)=="","");
        session.SetWatchResult(2, 1, 1, 0, 0);
        bool partial = session.Summary() == "等待空位";
        session.SetWatchResult(2, 2, 2, 0, 0);
        bool overtime = session.Summary() == "5K 等待结局";
        session.SetWatchResult(2, 2, 0, 0, 0);
        check("仅全部目标暂缓才提示等待重启或 5K 结局", partial && overtime && session.Summary() == "等待重启", "");
        int beforeCooldown = session.Generation;
        session.InFlight = 2;
        session.BeginCooldown();
        check("进入冷却即废弃多服在途查询", session.Generation != beforeCooldown && session.InFlight == 0, "");
        check("已发出请求后冷却覆盖上一轮监测状态", session.Summary() == "冷却中", "");
        int generation = session.Generation;
        session.OcrHoldSend = true;
        session.Stop();
        session.StartTap();
        bool clearedHold = !session.OcrHoldSend;
        bool staleSend = session.CanSend(pasteGeneration, game, game);
        session.OcrHoldSend = true;
        check("旧任务和加载待确认期间不发送按键", !staleSend && !session.CanSend(session.Generation, game, game), "");
        session.OcrHoldSend = false;
        check("重启进服后旧 OCR 结果失效，冷却及暂停状态清零", generation != session.Generation
            && session.Active && !session.Typing && !session.Watching && clearedHold
            && session.SlotWatchCooldownRemainSec() == 0, "");

        var clock = new TimerService { TotalSeconds = 60 };
        var start = new DateTime(2026, 1, 1);
        clock.Reset(true, start);
        clock.Advance(start.AddSeconds(-30));
        check("倒计时不会超过初始时长",clock.RemainingSeconds==60,"");
        clock.TogglePause(start.AddMilliseconds(1250));
        bool paused = clock.RemainingSeconds == 59 && !clock.Advance(start.AddSeconds(75));
        clock.Seek(12, start.AddSeconds(76));
        clock.TogglePause(start.AddSeconds(90));
        clock.Advance(start.AddSeconds(95));
        check("倒计时暂停、跳转、恢复", paused && clock.RemainingSeconds == 7 && clock.Running && !clock.Paused, "");
        clock.Advance(start.AddSeconds(105));
        check("倒计时结束归零", !clock.Running && clock.RemainingSeconds == 0, "");
        clock.Reset(true,start);
        clock.TogglePause(start.AddSeconds(1));
        check("手动暂停后拖至零即停止",clock.Seek(0,start.AddSeconds(2)) && !clock.Running && !clock.Paused,"");
        clock.Reset(true,start);
        clock.TogglePause(start.AddSeconds(60));
        check("截止时刻按暂停不残留暂停态",clock.RemainingSeconds == 0 && !clock.Running && !clock.Paused,"");
        var sample = new ServerRoundState { ModeName = "5K", RoundTimeLeft = 8 };
        check("自动计时模式与负校准下限", TimerAutoSync.DurationSeconds(sample) == 1080
            && TimerAutoSync.DurationSeconds(null) == 1020 && TimerAutoSync.RemainingSeconds(sample, 1, -10) == 0
            && TimerAutoSync.RemainingSeconds(null, 1, 0) == -1, "");

        var cards = new CustomStore(paths);
        File.WriteAllText(paths.Custom, "旧标题\u0002多行\u0001一\r\n二\u0002", Encoding.UTF8);
        cards.Load();
        bool moved = cards.Swap(0, 1);
        cards.Load();
        check("旧格式卡片、换行和排序往返", moved && cards.Count == 2 && cards[0].Title == "多行"
            && cards[0].Body == "一\r\n二" && cards[1].Title == "旧标题" && cards[1].Body == "", "");
        string rel = Path.Combine("custom-images", "test.png");
        string path = paths.ResolveLocalImagePath(rel);
        File.WriteAllBytes(path, new byte[] { 1 });
        string imageBody = CustomBody.BuildLocalImageBody(rel);
        cards.Append("A", imageBody);
        cards.Append("B", imageBody);
        string imageId = cards[2].Id;
        check("连续删除共享图片时保留撤销所需文件", cards.RemoveAt(2, true) && cards.RemoveAt(2, true)
            && File.Exists(path) && cards.UndoRemoval() && File.Exists(path) && cards[2].Title == "B" && cards[2].Id != imageId, "");
        cards.Append("A", imageBody);
        cards.Swap(2, 3);
        bool retained = cards.RemoveAt(2) && File.Exists(path);
        check("共享图片保留至最后一个引用删除", retained && cards[2].Title == "B", "");
        // 允许读取和普通写入，但禁止替换：错误地降级成直接覆盖时此测试会失败。
        using (File.Open(paths.Custom, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            check("保存失败保留原图及卡片", !cards.Update(2, "changed", "text") && !cards.RemoveAt(2)
                && cards[2].Body == imageBody && File.Exists(path), "");
        }
        cards.Load();
        check("成功替换卡片后才清理原图", cards[2].Body == imageBody && cards.Update(2, "changed", "text")
            && !File.Exists(path), "");
        string stable = cards[2].Id;
        bool organized = cards.Organize(2, "常用", true, false) && cards.Update(2, "多行", "一\r\n二") && cards.Move(2, 0);
        cards.Load();
        check("同名同内容卡片移动后，星标和分组随稳定 ID 保留", organized && cards[0].Id == stable && cards[0].Starred
            && cards[0].Group == "常用" && !cards[1].Starred && cards[1].Id != stable, "");
        check("移除分组保留卡片", cards.Organize(0, "", false, true) && cards.Count == 3 && cards[0].Starred, "");
        var locked = new CustomStore(paths);
        using (File.Open(paths.Custom, FileMode.Open, FileAccess.Read, FileShare.None)) locked.Load();
        check("正文读取失败后，即使解除锁定也不允许空列表覆盖旧卡片", locked.ReadFailed && !locked.Append("sample", "example"), "");
        using (File.Open(Path.Combine(paths.Root, CustomStore.MetaName), FileMode.Open, FileAccess.Read, FileShare.None)) locked.Load();
        check("分组文件暂时不可读时保留正文并阻止写入", locked.ReadFailed && locked.Count == 3 && !locked.RemoveAt(0), "");
        locked.Load();
        check("重新加载后恢复稳定 ID 及迁移备份", !locked.ReadFailed && locked[0].Id == stable && locked[0].Starred
            && File.ReadAllText(paths.Custom + ".pre-ux3").StartsWith("旧标题\u0002"), "");
        var uploads = new ImageStore(paths);
        string url = "https://rx-tools.pages.dev/img/0123456789abcdef01234567.gif";
        string token = Guid.NewGuid().ToString("N");
        string body = CustomBody.BuildUrlImageBody(url, token);
        check("暂存凭证只对原 RX 直链有效", uploads.RememberUpload(url, token)
            && !uploads.RememberUpload(url + "?x", token) && uploads.RecoverUpload(url + "?x") == ""
            && new ImageStore(paths).RecoverUpload(url) == token, "");
        using (File.Open(paths.Custom, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            check("卡片写入失败仍可恢复上传凭证", !locked.Append("图片", body) && uploads.RecoverUpload(url) == token, "");
        check("成功保存卡片才清理暂存凭证", locked.Append("图片", body) && uploads.RecoverUpload(url) == "", "");
        int last = locked.Count - 1;
        check("编辑同一直链保留凭证，换图后可通过原链接恢复删除权限",
            locked.Update(last, "改名", CustomBody.BuildUrlImageBody(url)) && locked[last].Body == body
            && locked.Update(last, "新图", CustomBody.BuildUrlImageBody("https://example.invalid/new.png"))
            && uploads.RecoverUpload(url) == token, "");

        int beforeDelete = locked.Count;
        bool twoLinks = locked.Append("同名", CustomBody.BuildUrlImageBody(url)) && locked.Append("同名", body);
        using (File.Open(paths.Custom, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            check("关联图片卡片保存失败时整组保留", twoLinks && !locked.RemoveRxImageCards(url)
                && locked.Count == beforeDelete + 2, "");
        bool removedLinks = locked.RemoveRxImageCards(url);
        locked.Load();
        check("删除同一直链的全部卡片，其他卡片原样保留", removedLinks && locked.Count == beforeDelete
            && locked[0].Id == stable && locked[last].Title == "新图", "");

        var shots = new List<MainForm.FeedbackShot>();
        var one = new MainForm.FeedbackShot(Encoding.ASCII.GetBytes("abc"));
        shots.Add(one);
        string shotMessage = MainForm.FeedbackMessage("说明", shots, "");
        var draft = new MainForm.FeedbackDraft();
        string receipt = draft.ReceiptFor(shotMessage);
        check("原样重试沿用反馈回执，修改后换新回执", receipt.Length == 32
            && receipt == draft.ReceiptFor(shotMessage) && receipt != draft.ReceiptFor(shotMessage+"修改"), "");
        check("截图预排链接与图床内容摘要一致，未提交时仅保存在内存",
            !one.Uploaded && shotMessage == "说明\n[截图] https://rx-tools.pages.dev/img/ba7816bf8f01cfea414140de.png", "");
        string exact = new string('x', 1000 - shotMessage.Length + 2);
        check("提交前先检查正文和截图链接总长，环境摘要不得截断链接",
            MainForm.FeedbackMessage(exact + "x", shots, "") == null
            && MainForm.FeedbackMessage(exact, shots, "诊断") == exact + "\n[截图] " + one.Url, "");
        var two = new MainForm.FeedbackShot(new byte[]{1,2});
        shots.Add(two);
        int uploadCalls = 0;
        Func<MainForm.FeedbackShot,string> mockUpload = delegate(MainForm.FeedbackShot shot) {
            uploadCalls++;
            return uploadCalls == 2 ? "网络失败" : null;
        };
        check("截图上传部分失败时停止提交，重试仅上传未完成的图片",
            MainForm.UploadFeedbackShots(shots, mockUpload) == "网络失败" && one.Uploaded && !two.Uploaded
            && MainForm.UploadFeedbackShots(shots, mockUpload) == null && two.Uploaded
            && MainForm.UploadFeedbackShots(shots, mockUpload) == null && uploadCalls == 3, "");
        two.UnsavedToken = "pending";
        check("已上传截图的本地凭证保存失败时，重试不能跳过该凭证",
            MainForm.UploadFeedbackShots(shots, delegate(MainForm.FeedbackShot shot) {
                return shot == two && shot.Uploaded ? "重试保存" : null;
            }) == "重试保存", "");
        shots.Clear();
        check("移除全部截图后仅提交文字", MainForm.FeedbackMessage("文字", shots, "") == "文字"
            && MainForm.UploadFeedbackShots(shots, mockUpload) == null && uploadCalls == 3, "");

        string dirtyLine = @"C:\Users\Alice\Desktop\test.txt C:\Users\John Doe\Desktop\a.log /Users/Mary Jane/b.txt C:/Users/Bob/a.log /Users/Carol/b HubKey=secret123 76561198012345678 [WARN] fail";
        string cleanLine = MainForm.SanitizeDiagnosticLine(dirtyLine);
        string masked = MainForm.SanitizeDiagnosticLine("{\"delToken\":\"secret value\"} X-Key: secret2 Authorization: Bearer secret3");
        check("反馈摘要隐藏 JSON 及请求头凭证", !masked.Contains("secret") && !masked.Contains("value")
            && masked.Contains("delToken=***") && masked.Contains("X-Key=***") && masked.Contains("Authorization=***"), "");
        check("反馈诊断行脱敏（含空格用户名、正反斜杠用户目录、密钥与 SteamID64）",
            !cleanLine.Contains("Alice") && !cleanLine.Contains("John") && !cleanLine.Contains("Doe")
            && !cleanLine.Contains("Mary") && !cleanLine.Contains("Jane")
            && !cleanLine.Contains("Bob") && !cleanLine.Contains("Carol")
            && !cleanLine.Contains("secret123") && !cleanLine.Contains("76561198012345678")
            && cleanLine.Contains("<USER>") && cleanLine.Contains("HubKey=***") && cleanLine.Contains("<ID>"), cleanLine);

        check("Windows 版本号标签识别 Win10 与 Win11 Build",
            MainForm.FormatWindowsVersionLabel("26100", true) == "Win11 (26100) x64"
            && MainForm.FormatWindowsVersionLabel("19045", true) == "Win10 (19045) x64"
            && MainForm.FormatWindowsVersionLabel("bad", true) == "", "");

        int realDpi = Native.GetPrimaryDisplayScalePct();
        check("真实主屏缩放百分比位于合理区间", realDpi >= 50 && realDpi <= 500, realDpi.ToString());

        string diagLog = Path.Combine(tmpDir, "feedback_diag.log");
        File.WriteAllLines(diagLog, new[]
        {
            "12:00:00 normal startup",
            @"12:00:01 [WARN] C:\Users\Bob\App\ocr.png OCR hung_bg token=abc999"
        }, Encoding.UTF8);
        string diagText = MainForm.BuildFeedbackDiagnostics(diagLog, 125);
        string combined = MainForm.AppendDiagnosticsToFeedback(new string('A', 970), diagText, 1000);
        check("反馈环境摘要抽取最近异常并严格限长 1000",
            diagText.Contains("DPI=125%") && diagText.Contains("OCR hung_bg")
            && !diagText.Contains("Bob") && !diagText.Contains("abc999")
            && combined.Length <= 1000 && combined.StartsWith(new string('A', 970), StringComparison.Ordinal), "");

        string bigLog = Path.Combine(tmpDir, "feedback_diag_big.log");
        var bigSb = new StringBuilder();
        while (Encoding.UTF8.GetByteCount(bigSb.ToString()) < 8188)
            bigSb.Append("12:00:00 normal filler line for padding\r\n");
        bigSb.Append("12:00:01 [WARN] 中文截断边界测试行 truncated_head_error\r\n");
        bigSb.Append(new string('x', 8200)).Append("\r\n");
        bigSb.Append("12:00:02 [WARN] 尾部完整错误 tail_valid_error\r\n");
        File.WriteAllText(bigLog, bigSb.ToString(), new UTF8Encoding(false));
        string bigDiag = MainForm.BuildFeedbackDiagnostics(bigLog, 150);
        check("大日志尾部截断丢弃残缺首行且无乱码",
            bigDiag.Contains("tail_valid_error") && !bigDiag.Contains("truncated_head_error")
            && bigDiag.IndexOf('\uFFFD') < 0, bigDiag);

        string quotaErr;
        var parsedQuota = ImageHostingService.ParseCfImageQuotaResult(
            "{\"ok\":true,\"ipUsedBytes\":5242880,\"ipQuotaBytes\":104857600,\"count\":2,\"last\":\"2026-12-16T04:00:00Z\",\"recent\":[{\"fingerprint\":\"d93d975796fbcfff5a168edbe1b9b0de00d24803424c02836c383242624c0d9e\",\"size\":3145728,\"ts\":\"2026-12-16T04:00:00Z\"}]}",
            out quotaErr);
        var badQuota = ImageHostingService.ParseCfImageQuotaResult("{\"ok\":false,\"error\":\"rate limit\"}", out quotaErr);
        check("RX 图床配额响应解析（正常、空异常拦截）",
            parsedQuota != null && parsedQuota.IpUsedBytes == 5242880 && parsedQuota.Count == 2
            && parsedQuota.Recent.Count == 1 && parsedQuota.Recent[0].SizeBytes == 3145728
            && parsedQuota.Recent[0].Fingerprint == ImageHostingService.ImageQuotaFingerprint(url)
            && badQuota == null && quotaErr == "rate limit", quotaErr);

        string url2 = "https://rx-tools.pages.dev/img/fedcba9876543210fedcba98.png";
        string tok2 = Guid.NewGuid().ToString("N");
        bool savedTok = uploads.SaveDeleteToken(url2, tok2);
        string foundTok = uploads.FindDeleteToken(url2);
        var savedList = uploads.ListSavedTokenUrls();
        uploads.ForgetDeleteToken(url2);
        check("RX 图床长期上传凭证保存、列举与清理",
            savedTok && foundTok == tok2 && savedList.Contains(url2) && uploads.FindDeleteToken(url2) == "", "");
    }
}
