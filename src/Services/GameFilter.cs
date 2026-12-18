using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed class FilterSettings
{
    internal static readonly int[] Min = { 0, 70, -20, -25, 0 }, Max = { 180, 130, 20, 25, 100 };
    internal static readonly string[] Names = { "暗景亮丽", "深暗地图", "柔和提亮", "自然增色" };
    static readonly int[][] Legacy = { new int[]{145,100,0,0}, new int[]{110,95,7,0},
        new int[]{120,108,2,-10}, new int[]{115,102,0,12} };
    static readonly int[][] PreviousNight = { new int[]{120,96,2,0,65}, new int[]{114,90,5,0,100} };
    internal static int[] Default(int i)
    {
        // 基础亮度抵消对比度下降带来的白点偏移，避免默认预设截断高光。
        return new int[][] { new int[]{122,98,1,0,65}, new int[]{114,96,2,0,100},
            new int[]{106,92,4,0,0}, new int[]{112,98,1,0,35} }[i];
    }
    internal int[][] Values = { Default(0), Default(1), Default(2), Default(3) };
    internal int Selected;
    internal bool Enabled;
    internal bool Automatic=true;
    internal static int[] AutoDefaults() { return new int[]{100,50,75}; }
    internal int[] AutoValues=AutoDefaults();
    internal int[] Active { get { return Automatic ? AutoValues : Current; } }
    internal string ModeName { get { return Automatic ? "自动" : "手动 · "+Names[Selected]; } }
    internal int[] Defaults() { return Automatic ? AutoDefaults() : Default(Selected); }
    internal float[] Evaluate(int[] pixels) { return GameFilter.SceneMatrix(Active,pixels,Automatic); }
    internal int[] Current { get { return Values[Selected]; } }
    // 启用状态只传给本次运行的滤镜进程，配置文件不记忆开关。
    internal string Encode(bool forStorage=false)
    {
        string text = (Enabled && !forStorage ? "1" : "0") + "," + Selected;
        foreach (int[] v in Values) text += "," + string.Join(",", v);
        return text+","+(Automatic ? "1" : "0")+","+string.Join(",",AutoValues)+",P2";
    }
    internal static FilterSettings Decode(string text,bool forStorage=false)
    {
        string[] fields = (text ?? "").Split(',');
        var f = new FilterSettings();
        int stride=fields.Length==18 ? 4 : Min.Length;
        int count=2+stride*Names.Length;
        bool priorityFormat=fields.Length==count+5 && fields[count+4]=="P2";
        bool extended=priorityFormat || fields.Length==count+4;
        if ((!extended && fields.Length!=count) || (fields[0] != "1" && fields[0] != "0")
            || !int.TryParse(fields[1], out f.Selected) || f.Selected < 0 || f.Selected >= Names.Length)
            return new FilterSettings();
        // 已保存的四档配置沿用手动模式。P2 将自动档第三项从响应速度改为暗部优先。
        f.Automatic=false;
        if (extended)
        {
            if (fields[count]!="0" && fields[count]!="1") return new FilterSettings();
            f.Automatic=fields[count]=="1";
            for(int i=0;i<3;i++)
            {
                int value;
                if (!int.TryParse(fields[count+1+i],out value) || value<0 || value>100)
                    return new FilterSettings();
                if (priorityFormat || i<2) f.AutoValues[i]=value;
            }
        }
        for (int i=0; i<Names.Length; i++)
        {
            var values=new int[Min.Length];
            int[] previous=stride==4 ? Legacy[i] : (i<PreviousNight.Length ? PreviousNight[i] : null);
            bool factory=!extended && previous!=null;
            for (int j=0;j<stride;j++)
            {
                if (!int.TryParse(fields[2+i*stride+j],out values[j]) || values[j]<Min[j] || values[j]>Max[j])
                    return new FilterSettings();
                if (factory && values[j]!=previous[j]) factory=false;
            }
            // 只替换原厂预设，手调配置保留各项数值。
            if (factory) continue;
            f.Values[i]=values;
        }
        f.Enabled = !forStorage && fields[0] == "1";
        return f;
    }
}

internal static class GameFilter
{
    [DllImport("Magnification.dll")] static extern bool MagInitialize();
    [DllImport("Magnification.dll")] static extern bool MagUninitialize();
    [DllImport("Magnification.dll")] static extern bool MagGetFullscreenColorEffect([Out] float[] matrix);
    [DllImport("Magnification.dll")] static extern bool MagSetFullscreenColorEffect([In] float[] matrix);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr hwnd, string name);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Native.RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref Point origin);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dest,int x,int y,int w,int h,
        IntPtr source,int sx,int sy,int sw,int sh,int rop);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc,int mode);
    const string MagpieClass="Window_Magpie_967EB565-6F73-4E94-AE53-00CC42592A22";
    static readonly float[] Normal = Matrix(new int[]{100,100,0,0});
    static float Unit(float x) { return Math.Max(0f,Math.Min(1f,x)); }

    // 用亮度均值估计暗度，用接近最亮的通道限制增益，忽略零星准星和粒子。
    internal static float[] SceneMatrix(int[] v, int[] pixels, bool automatic=false)
    {
        if (pixels==null || pixels.Length==0 || (automatic ? v[0]==0 : v.Length<5 || v[4]==0))
            return automatic ? Normal : Matrix(v);
        // 中心区域加权只用于曝光，画面边缘的灯光仍参与全局峰值保护。
        int[] luma=automatic ? new int[256] : null;
        int totalWeight=0;
        int[] peaks=new int[256];
        float light=0, chroma=0;
        for(int i=0;i<pixels.Length;i++)
        {
            int pixel=pixels[i];
            int r=(pixel>>16)&255, g=(pixel>>8)&255, b=pixel&255;
            int hi=Math.Max(r,Math.Max(g,b)), lo=Math.Min(r,Math.Min(g,b));
            peaks[hi]++;
            float y=0.2126f*r+0.7152f*g+0.0722f*b;
            if(automatic)
            {
                int weight=pixels.Length==32*18 && i%32>=8 && i%32<24 && i/32>=4 && i/32<14 ? 2 : 1;
                luma[(int)(y+0.5f)]+=weight;
                totalWeight+=weight;
            }
            light+=y;
            chroma+=(hi-lo)/(float)Math.Max(48,hi);
        }
        // 对高亮尾部取均值，减少灯光刚好跨过分位线时的反复跳变。
        int skip=pixels.Length/100, count=Math.Max(1,pixels.Length/32);
        int remaining=count,total=0;
        for (int i=255;i>=0 && remaining>0;i--)
        {
            int ignored=Math.Min(skip,peaks[i]);
            skip-=ignored;
            int take=Math.Min(remaining,peaks[i]-ignored);
            total+=take*i;
            remaining-=take;
        }
        float peak=total/(float)count;
        if (peak<5) return automatic ? Normal : Matrix(v); // 黑屏、切图或无法采集
        if (automatic)
        {
            return AutoMatrix(v,luma,totalWeight,light/pixels.Length,chroma/pixels.Length,peak,peaks,pixels.Length);
        }
        float strength=v[4]/100f;
        float dark=Unit((126-light/pixels.Length)/94f)*strength;
        float colorful=Unit((chroma/pixels.Length-0.12f)/0.4f);
        // 低均值也可能来自半明半暗的房间。按亮区强度平滑收回额外增益，
        // 让全暗场景里的纹理更明显，同时避免把灯下地面推到接近白色。
        float shadow=Unit((113f-peak)/60f);
        shadow=shadow*shadow*(3-2*shadow);
        float sat=v[0]/100f;
        if (sat>1)
        {
            // 只补偿暗处提亮冲淡的颜色，原色、降饱和及浓色画面保留各自限制。
            float extra=Math.Min(0.14f,sat-1)*shadow*dark*(1-colorful);
            sat=1+(sat-1)*(1-strength*colorful)+extra;
        }
        float contrast=v[1]/100f;
        float offset=(1-contrast)/2+v[2]/100f;
        // 暗场主要靠增益拉开暗阶，满强度额外抬黑不到 5 级。亮灯出现时以高光余量为限。
        float lift=0.018f*dark;
        float headroom=(1-offset-lift-Math.Abs(v[3])/200f)*255/peak-contrast;
        float gain=Math.Min((0.30f+1.30f*shadow)*dark,Math.Max(-lift,headroom));
        return Compose(sat,contrast+gain,offset+lift,v[3]);
    }

    // 在分位点两侧取一小段均值，避免两块明暗区域占比接近时中位数跳变。
    static float PercentileBand(int[] histogram,int count,int from,int to)
    {
        int start=count*from/100, end=Math.Max(start+1,(count*to+99)/100);
        int sum=0,seen=0;
        for(int i=0;i<histogram.Length && seen<end;i++)
        {
            int next=seen+histogram[i];
            sum+=i*Math.Max(0,Math.Min(next,end)-Math.Max(seen,start));
            seen=next;
        }
        return sum/(float)(end-start);
    }

    static float[] AutoMatrix(int[] v,int[] histogram,int count,float mean,float chroma,float peak,int[] peaks,int pixels)
    {
        float black=PercentileBand(histogram,count,5,15);
        float mid=PercentileBand(histogram,count,40,60);
        float white=PercentileBand(histogram,count,92,98);
        float exposure=Unit((132-(mean*0.55f+mid*0.45f))/98f);
        float amount=v[0]/100f*exposure;
        if(amount<=0) return Normal;

        // 全黑或大片纯黑没有可恢复的纹理。黑位已有亮度时也减少整体偏移。
        float detail=Unit((white-black)/14f);
        float shadow=Unit((36-black)/32f);
        float lift=amount*shadow*(3+10*detail)*Unit(black/2f)/255f;
        float low=Unit((116-Math.Max(white,peak*0.85f))/70f);
        low=low*low*(3-2*low);
        float color=Unit((chroma-0.12f)/0.45f);
        float sat=1+amount*(v[1]/100f)*(0.30f+0.24f*low)*(1-0.85f*color);
        // 高光用未加权的最亮通道约束，防止红灯等低亮度高饱和画面溢出。
        float boost=amount*(0.19f+0.08f*shadow+low*(1.12f+0.24f*detail));
        float limit=(1-lift)*255/peak;
        float gain=Math.Min(1+boost,limit);
        // 先保留高光保护下的增色上限，放宽曝光时不额外放大饱和度。
        sat=Math.Min(sat,limit/gain);
        if(v[2]>0)
        {
            // 用全画面的通道分布判断强光面积。最亮的一成可让步，
            // 其下的亮区越宽，越接近原有保护。中央暗区优先，黑位保持不变。
            // 先对各亮度级计算可用增益，再按像素占比混合，避免一盏灯
            // 刚跨过分位线就把整片阴影的增益拉低。
            float dim=0;
            int seen=0;
            for(int i=255;i>=0 && seen<pixels*0.28f;i--)
            {
                if(peaks[i]==0) continue;
                float weight=Unit(((seen+peaks[i])/(float)pixels-0.08f)/0.20f)
                            -Unit((seen/(float)pixels-0.08f)/0.20f);
                float level=Unit((125-i)/65f);
                dim+=weight*level*level*(3-2*level);
                seen+=peaks[i];
            }
            float body=PercentileBand(peaks,pixels,72,92);
            float priority=v[2]/100f*Unit((85-mid)/55f);
            // 手电光斑可能覆盖整个高光分位段。按亮区面积连续退让，
            // 仅在画面主体仍暗时保留增益，大片亮墙和彩色强光仍受峰值限制。
            float lit=0;
            for(int i=85;i<256;i++) lit+=peaks[i]*Unit((i-85)/70f);
            float local=Unit((0.33f-lit/pixels)/0.25f)*Unit((85-PercentileBand(peaks,pixels,35,65))/55f);
            float desired=1+amount*(0.23f+1.30f*dim);
            float safe=(1-lift)*255/(Math.Max(1,body)*sat);
            float retained=Math.Min(1,gain)+amount*1.53f*local;
            gain+=priority*Math.Max(0,Math.Max(retained,Math.Min(desired,safe))-gain);
        }
        return Compose(sat,gain,lift,0);
    }

    internal static float[] Matrix(int[] v)
    {
        float saturation=v[0]/100f, contrast=v[1]/100f;
        float offset=(1-contrast)/2+v[2]/100f;
        return Compose(saturation,contrast,offset,v[3]);
    }
    static float[] Compose(float saturation,float contrast,float offset,int warmth)
    {
        float[] w={0.2126f,0.7152f,0.0722f};
        var m=new float[25];
        for(int i=0;i<3;i++)
        {
            for(int j=0;j<3;j++)
                m[i*5+j]=contrast*(w[i]*(1-saturation)+(i==j?saturation:0));
            m[20+i]=offset+(1-i)*warmth/200f;
        }
        m[18]=m[24]=1;
        return m;
    }

    // 用统一的插值比例保持颜色通道同步。偏移量在暗部更明显，单独折算到同一尺度。
    static float Distance(float[] a,float[] b)
    {
        float max=0;
        for(int i=0;i<25;i++)
            max=Math.Max(max,Math.Abs(a[i]-b[i])*(i>=20 ? 16f : 1f));
        return max;
    }

    static float[] Blend(float[] current,float[] target,float rate)
    {
        var next=new float[25];
        for(int i=0;i<next.Length;i++) next[i]=current[i]+rate*(target[i]-current[i]);
        return next;
    }

    internal static float[] Approach(float[] current,float[] target,long elapsedMs)
    {
        if(ReferenceEquals(current,target)) return current;
        float delta=Distance(current,target);
        if(delta<=0.004f) return target;
        // 按时间而非循环次数衰减。线程卡顿后也不一次补完，限制大幅明暗切换时的单步变化。
        float dt=Math.Max(1,Math.Min(48,elapsedMs));
        bool reduce=target[6]<current[6];
        float rate=(float)(1-Math.Exp(-dt/(reduce ? 330f : 560f)));
        float maxStep=dt*(reduce ? 0.0026f : 0.0019f);
        return Blend(current,target,Math.Min(rate,maxStep/delta));
    }

    // 突变只延后一次，短促闪光消失后不再追着上一帧改变曝光。
    internal sealed class SceneHistory
    {
        internal float[] Accepted;
        internal bool Confirming;
        int stableSamples;
        internal int SampleDelay
        {
            get { return Confirming ? 120 : stableSamples>=7 ? 400 : stableSamples>=3 ? 320 : 240; }
        }
        internal void Observe(float[] next,bool automatic=false)
        {
            // 只在自动档目标连续稳定时降频。突变的第二次确认仍只等 120 ms。
            float[] before=Accepted;
            bool pending=Confirming;
            UpdateTarget(next,automatic);
            stableSamples=automatic && !pending && !Confirming && Same(before,Accepted)
                ? Math.Min(7,stableSamples+1) : 0;
        }
        void UpdateTarget(float[] next,bool automatic)
        {
            if(Accepted!=null && !Confirming &&
                (Math.Abs(Accepted[6]-next[6])>0.32f || Math.Abs(Accepted[20]-next[20])>0.025f))
            {
                Confirming=true;
                return;
            }
            Confirming=false;
            if(Accepted!=null && !Same(next,Normal))
            {
                // 静止时保留已确认的目标，避免纹理和准星造成的微小波动反复写入系统。
                float delta=Distance(Accepted,next);
                if(delta<(automatic ? 0.065f : 0.018f)) return;
                if(automatic && next[6]>1.15f)
                {
                    // 暗场转镜时先吸收一部分变化，持续的变化会在后续采样中跟上。
                    next=Blend(Accepted,next,0.35f+0.45f*Unit((delta-0.32f)/0.8f));
                }
                else if(delta<0.32f) next=Blend(Accepted,next,0.45f);
            }
            Accepted=next;
        }
    }

    // 工作进程内仅采样前台窗口中部，不保存、传输或记录像素。
    // 采样和调色恢复分线程，显卡读回阻塞时仍能处理失焦和退出。
    sealed class Meter
    {
        readonly FilterSettings settings;
        readonly int gamePid;
        internal volatile float[] Target;
        internal volatile bool Stopped, Failed;
        internal Meter(FilterSettings v,int pid,float[] initial)
        {
            settings=v;
            gamePid=pid;
            Target=initial;
        }
        internal void Poll()
        {
            try
            {
                const int w=32,h=18;
                int[] pixels=new int[w*h];
                using (var sample=new Bitmap(w,h,PixelFormat.Format32bppRgb))
                {
                    int slow=0, failures=0;
                    var history=new SceneHistory();
                    while (!Stopped)
                    {
                        IntPtr fg=GetForegroundWindow();
                        bool magpie;
                        if (Game(out magpie)!=gamePid || fg!=GetForegroundWindow()) { Stopped=true; return; }
                        var timer=Stopwatch.StartNew();
                        if (!Sample(fg,sample,pixels))
                        {
                            if (++failures>=3) break;
                            Thread.Sleep(200);
                            continue;
                        }
                        failures=0;
                        slow=timer.ElapsedMilliseconds>50 ? slow+1 : 0;
                        if (slow>=2) break;
                        var next=settings.Evaluate(pixels);
                        history.Observe(next,settings.Automatic);
                        Target=history.Accepted;
                        Thread.Sleep(history.SampleDelay);
                    }
                }
            }
            catch (Exception) { }
            if (!Stopped)
            {
                Failed=true;
            }
        }
        static bool Sample(IntPtr fg,Bitmap sample,int[] pixels)
        {
            Native.RECT rect;
            Point origin=Point.Empty;
            if (!GetClientRect(fg,out rect) || rect.R<160 || rect.B<90 || !ClientToScreen(fg,ref origin)) return false;
            int dx=rect.R/10,dy=rect.B/10;
            using (var screen=Graphics.FromHwnd(IntPtr.Zero))
            {
                if (GetForegroundWindow()!=fg) return false;
                return Reduce(screen,new Rectangle(origin.X+dx,origin.Y+dy,rect.R-2*dx,rect.B-2*dy),sample,pixels);
            }
        }
    }

    internal static bool Reduce(Graphics source,Rectangle area,Bitmap sample,int[] pixels)
    {
        if (sample.PixelFormat!=PixelFormat.Format32bppRgb || pixels.Length!=sample.Width*sample.Height) return false;
        using (var small=Graphics.FromImage(sample))
        {
            IntPtr src=source.GetHdc();
            try
            {
                IntPtr dst=small.GetHdc();
                try
                {
                    if (SetStretchBltMode(dst,3)==0 || !StretchBlt(dst,0,0,sample.Width,sample.Height,
                        src,area.X,area.Y,area.Width,area.Height,0x00CC0020)) return false;
                }
                finally { small.ReleaseHdc(dst); }
            }
            finally { source.ReleaseHdc(src); }
        }
        var bits=sample.LockBits(new Rectangle(Point.Empty,sample.Size),ImageLockMode.ReadOnly,sample.PixelFormat);
        try
        {
            if (bits.Stride!=sample.Width*4) return false;
            Marshal.Copy(bits.Scan0,pixels,0,pixels.Length);
        }
        finally { sample.UnlockBits(bits); }
        return true;
    }
    static float[] Read()
    {
        var m=new float[25];
        return MagGetFullscreenColorEffect(m)?m:null;
    }
    internal static bool Same(float[] a,float[] b)
    {
        if(a==null || b==null || a.Length!=25 || b.Length!=25) return false;
        for(int i=0;i<25;i++) if(!(Math.Abs(a[i]-b[i])<0.0001f)) return false;
        return true;
    }
    static bool SourceMatches(IntPtr fg,IntPtr scale,IntPtr src)
    {
        return fg!=IntPtr.Zero && src!=IntPtr.Zero && scale!=IntPtr.Zero && (fg==src || fg==scale);
    }
    static bool IsGame(string name)
    {
        return name=="gmod" || name=="gmod_win64" || name=="gmod_x64";
    }
    static int ForegroundPid(out bool magpie)
    {
        magpie=false;
        try
        {
            IntPtr fg=GetForegroundWindow();
            if(fg==IntPtr.Zero) return 0;
            IntPtr scale=FindWindow(MagpieClass,null);
            IntPtr src=scale==IntPtr.Zero?IntPtr.Zero:GetProp(scale,"Magpie.SrcHWND");
            bool linked=SourceMatches(fg,scale,src) && IsWindowVisible(scale);
            IntPtr game=linked?src:fg;
            uint pid;
            if(!IsWindowVisible(game) || IsIconic(game) || GetWindowThreadProcessId(game,out pid)==0 || pid==0) return 0;
            magpie=linked;
            return (int)pid;
        }
        catch { return 0; }
    }

    internal static int Game(out bool magpie)
    {
        int pid=ForegroundPid(out magpie);
        if(pid==0) return 0;
        try
        {
            using(var p=Process.GetProcessById(pid))
                if(IsGame(p.ProcessName.ToLowerInvariant())) return pid;
        }
        catch { }
        magpie=false;
        return 0;
    }

    internal static bool MayRestore(float[] current, float[] applied)
    {
        return Same(current,applied) && !Same(current,Normal);
    }

    // 独立进程只服务一次前台会话，主窗口卡住或退出也能自行恢复。
    // 1080p 原版录像中的 HUD 以客户区左下角为原点，三行中心距底边 130 / 80 / 30 px。
    // 在桌面调色之前按增益倒数衰减，保留黑位和饱和度的变化。
    internal static byte HudAlpha(float[] matrix)
    {
        float gain=matrix[0]+matrix[5]+matrix[10];
        return gain<=1.01f ? (byte)0 : (byte)Math.Min(170,Math.Round(255*(1-1/gain)));
    }

    // 原生 HUD 使用固定像素。外部工具按比例铺满时，锚点是有效画面而非黑边。
    internal static float HudLayout(Rectangle source,Rectangle output,out Point bottomLeft)
    {
        bottomLeft=new Point(source.Left,source.Bottom);
        if(output.IsEmpty) return 1f;
        float ratio=Math.Min(output.Width/(float)source.Width,output.Height/(float)source.Height);
        bottomLeft=new Point(output.Left+(int)Math.Round((output.Width-source.Width*ratio)/2),
            output.Bottom-(int)Math.Round((output.Height-source.Height*ratio)/2));
        return ratio;
    }

    internal static Bitmap HudMask(float scale,bool preview=false)
    {
        var bmp=new Bitmap((int)Math.Ceiling(278*scale),(int)Math.Ceiling(158*scale),PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.ScaleTransform(scale,scale);
            // 向外羽化 5px，避免整块背景一起变暗。
            for(int d=4;d>=0;d--)
            {
                float k=1-d/5f;
                using(var brush=new SolidBrush(Color.FromArgb((int)Math.Round(255*k*k*(3-2*k)),0,preview ? 255 : 0,0)))
                for(int row=0;row<3;row++)
                {
                    float y=bmp.Height/scale-(130-50*row);
                    g.FillRectangle(brush,10-d,y-20-d,40+2*d,40+2*d);
                    g.FillRectangle(brush,60-d,y-14-d,(row==1 ? 175 : 211)+2*d,28+2*d);
                }
            }
        }
        return bmp;
    }

    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint command);

    // Magpie 切换缩放时可以重建置顶窗口。只在它实际盖住本游戏的遮罩时修正一次。
    internal static bool RestoreHudOrder(IntPtr hud,IntPtr scale,IntPtr source)
    {
        if(hud==IntPtr.Zero || scale==IntPtr.Zero || source==IntPtr.Zero ||
            !IsWindowVisible(scale) || GetProp(scale,"Magpie.SrcHWND")!=source) return false;
        IntPtr above=hud;
        for(int i=0;i<256;i++)
        {
            above=GetWindow(above,3); // GW_HWNDPREV
            if(above==IntPtr.Zero || above==hud) break;
            if(above==scale)
            {
                if(!SourceMatches(GetForegroundWindow(),scale,source)) return false;
                // 只改层级，不移动窗口、不激活，不抢游戏焦点。
                return Native.SetWindowPos(hud,new IntPtr(-1),0,0,0,0,0x13);
            }
        }
        return false;
    }

    sealed class HudWindow : System.Windows.Forms.NativeWindow, IDisposable
    {
        readonly bool preview;
        readonly bool fitScreen;
        internal HudWindow(bool preview,bool fitScreen) { this.preview=preview; this.fitScreen=fitScreen; }
        Bitmap mask;
        float lastRatio;
        Point position;
        byte alpha;
        long nextOrderCheck;
        internal bool Update(IntPtr fg,float[] effect)
        {
            System.Windows.Forms.Application.DoEvents();
            Native.RECT area;
            Point origin=Point.Empty;
            byte next=preview ? (byte)105 : HudAlpha(effect);
            IntPtr source=fg;
            IntPtr scale=fitScreen ? FindWindow(MagpieClass,null) : IntPtr.Zero;
            if(scale!=IntPtr.Zero && fg==scale) source=GetProp(scale,"Magpie.SrcHWND");
            if(next==0 || !GetClientRect(source,out area) || area.B<360 || area.B>8640 ||
                area.R<area.B/3 || !ClientToScreen(source,ref origin) || fg!=GetForegroundWindow())
            {
                if(alpha!=0) Native.ShowWindow(Handle,0);
                alpha=0;
                return true;
            }
            if(Handle==IntPtr.Zero)
                CreateHandle(new System.Windows.Forms.CreateParams {
                    Caption="RX Breach HUD", Style=unchecked((int)0x80000000),
                    // WS_EX_NOACTIVATE | LAYERED | TOOLWINDOW | TRANSPARENT | TOPMOST
                    ExStyle=0x080800A8, Width=1,Height=1 });
            Rectangle client=new Rectangle(origin.X,origin.Y,area.R,area.B);
            Rectangle output=fitScreen ? System.Windows.Forms.Screen.FromHandle(fg).Bounds : Rectangle.Empty;
            float ratio=HudLayout(client,output,out origin);
            if(ratio>8 || ratio<=0) return false;
            if(lastRatio!=ratio)
            {
                if(mask!=null) mask.Dispose();
                mask=HudMask(ratio,preview);
                lastRatio=ratio;
                alpha=0;
            }
            origin.Y-=mask.Height;
            // 静态预览和恒定亮度时也要检查层级，不能被位图缓存提前返回跳过。
            if(alpha!=0 && scale!=IntPtr.Zero)
            {
                long now=Stopwatch.GetTimestamp();
                if(now>=nextOrderCheck)
                {
                    nextOrderCheck=now+Stopwatch.Frequency/4;
                    RestoreHudOrder(Handle,scale,source);
                }
            }
            if(next==alpha && position==origin) return true;
            if(!Native.PushLayeredBitmap(Handle,mask,origin.X,origin.Y,next)) return false;
            if(alpha==0 && !Native.SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x53)) return false;
            alpha=next;
            position=origin;
            return true;
        }
        public void Dispose()
        {
            if(Handle!=IntPtr.Zero) DestroyHandle();
            if(mask!=null) mask.Dispose();
        }
    }

    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    internal static int Run(string[] args)
    {
        try
        {
            int parent;
            Guid key;
            bool fit=args.Length==7 && args[6]=="--fit-screen";
            bool hasMode=args.Length==6 || fit;
            bool preview=hasMode && args[5]=="--hud-preview";
            bool protectHud=preview || (hasMode && args[5]=="--breach-hud");
            if ((!protectHud && args.Length!=5) || !int.TryParse(args[2],out parent) || !Guid.TryParseExact(args[3],"N",out key)) return 1;
            var settings=FilterSettings.Decode(args[4]);
            if (!settings.Enabled) return 1;
            // 仅独立滤镜进程的遮罩线程使用物理像素，避免桌面缩放再次放大。
            if(protectHud)
            {
                try { SetThreadDpiAwarenessContext(new IntPtr(-4)); }
                catch(EntryPointNotFoundException) { }
            }
            float[] effect=settings.Evaluate(null);
            using (var stop=EventWaitHandle.OpenExisting(@"Local\RXFilter_"+key.ToString("N")))
            using (var owner=Process.GetProcessById(parent))
            using (var gate=new Mutex(false,@"Local\RXToolboxColorOwner"))
            {
                try { if (!gate.WaitOne(0)) return 2; } catch (AbandonedMutexException) { }
                try
                {
                    // DEV 对齐模式沿用相同的遮罩和坐标，不采样、不修改桌面颜色。
                    if (preview)
                    {
                        bool linked;
                        int gameId=Game(out linked);
                        if(gameId==0) return 0;
                        using(var marker=new HudWindow(true,fit))
                        {
                            while(!stop.WaitOne(50) && !owner.HasExited)
                            {
                                IntPtr window=GetForegroundWindow();
                                if(ForegroundPid(out linked)!=gameId) break;
                                if(!marker.Update(window,Normal)) return 6;
                            }
                        }
                        return 0;
                    }
                    if (!MagInitialize()) return 3;
                    try
                    {
                        bool magpie;
                        int pid=Game(out magpie);
                        bool adaptive=settings.Automatic ? settings.AutoValues[0]>0 : settings.Current[4]>0;
                        if ((!adaptive && Same(effect,Normal)) || owner.HasExited || stop.WaitOne(0) || pid==0) return 0;
                        float[] before=Read();
                        if (before==null) return 3;
                        if (!Same(before,Normal)) return 2;
                        if (!MagSetFullscreenColorEffect(effect)) return 3;
                        int result=0;
                        Meter meter=null;
                        HudWindow hud=null;
                        try
                        {
                            if(protectHud) hud=new HudWindow(false,fit);
                            if (adaptive)
                            {
                                meter=new Meter(settings,pid,effect);
                                new Thread(meter.Poll) { IsBackground=true }.Start();
                            }
                            var clock=Stopwatch.StartNew();
                            long lastStep=0, nextCheck=800;
                            int delay=80;
                            // 已核验游戏进程，插值期间只核对前台 PID，避免每步重复查询进程名。
                            while (!stop.WaitOne(delay) && !owner.HasExited && ForegroundPid(out magpie)==pid)
                            {
                                long nowMs=clock.ElapsedMilliseconds;
                                if (meter!=null && (meter.Failed || meter.Stopped)) { result=meter.Failed ? 5 : 0; break; }
                                float[] target=meter==null ? effect : meter.Target;
                                float[] next=Approach(effect,target,nowMs-lastStep);
                                lastStep=nowMs;
                                bool change=!ReferenceEquals(next,effect) && !Same(effect,next);
                                delay=change ? 32 : 80;
                                if(hud!=null)
                                {
                                    IntPtr fg=GetForegroundWindow();
                                    if(ForegroundPid(out magpie)!=pid) break;
                                    if(!hud.Update(fg,change ? next : effect)) { result=6; break; }
                                }
                                if (!change && nowMs<nextCheck) continue;
                                nextCheck=nowMs+800;
                                if (!Same(Read(),effect)) { result=2; break; }
                                if (!change) continue;
                                if (stop.WaitOne(0) || owner.HasExited || ForegroundPid(out magpie)!=pid) break;
                                if (!MagSetFullscreenColorEffect(next)) { result=3; break; }
                                effect=next;
                            }
                        }
                        finally
                        {
                            if (meter!=null) meter.Stopped=true;
                            bool restored=false;
                            for (int i=0;i<5;i++)
                            {
                                float[] now=Read();
                                if (now!=null && !MayRestore(now,effect)) { restored=true; break; }
                                if (now!=null && MagSetFullscreenColorEffect(before) && Same(Read(),before)) { restored=true; break; }
                                Thread.Sleep(60);
                            }
                            if(hud!=null) hud.Dispose();
                            if (!restored) result=4;
                        }
                        return result;
                    }
                    finally { MagUninitialize(); }
                }
                finally { gate.ReleaseMutex(); }
            }
        }
        catch { return 3; }
    }
}
