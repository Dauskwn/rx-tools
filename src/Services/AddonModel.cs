using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Static Source 1 preview. Only references resolved through the scanned pack are read.
internal sealed class AddonModel
{
    internal const int Width=320, Height=394;
    const int MaxVertices=524288, MaxFaces=650000, MaxSourceVertices=1048576;
    internal int DetailLevel;
    internal bool Clustered;
    sealed class BudgetExceeded : Exception { }
    int[] remap;
    int[] sources;
    int vertexStart, vertexCount;
    Data rawVertices;
    internal static readonly object Gate=new object();
    readonly string root;
    readonly Dictionary<string,string> files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly CancellationToken cancel;
    internal int Missing, Textured, Triangles;
    internal readonly List<string> Models=new List<string>();
    readonly Dictionary<int,SourceTexture> materials=new Dictionary<int,SourceTexture>();
    readonly HashSet<int> outlines=new HashSet<int>();
    readonly List<Face> faces=new List<Face>();
    Vertex[] vertices;
    int work, pixelsLeft=40000000, textureBudget=16777216;
    float minX=float.MaxValue,minY=float.MaxValue,minZ=float.MaxValue,maxX=float.MinValue,maxY=float.MinValue,maxZ=float.MinValue;
    struct Vertex { internal float X,Y,Z,U,V,Light; }
    struct Face { internal int A,B,C,Mat; }

    internal AddonModel(AddonLibrary.Pack pack,CancellationToken token)
    {
        root=Path.GetFullPath(pack.Dir); cancel=token;
        foreach (string key in pack.Files)
        {
            if (key.Contains(":") || Path.IsPathRooted(key) || ("\\"+key.Replace('/','\\')+"\\").Contains("\\..\\")) continue;
            files[key]=key;
            if (key.StartsWith(@"models\",StringComparison.OrdinalIgnoreCase) && key.EndsWith(".mdl",StringComparison.OrdinalIgnoreCase)) Models.Add(key);
        }
        Models.Sort(StringComparer.OrdinalIgnoreCase);
    }

    internal FileStream Open(string key,long limit)
    {
        string relative;
        if (!files.TryGetValue(key,out relative)) throw new InvalidDataException("包中缺少 " + Path.GetFileName(key));
        string full=Path.GetFullPath(Path.Combine(root,relative));
        if (!full.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase) || new Uri(full).IsUnc) throw new InvalidDataException();
        for (string path=full;path!=null;path=Path.GetDirectoryName(path))
            if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new IOException("无法预览链接文件。");
        var stream=File.OpenRead(full);
        if (stream.Length<=limit) return stream;
        stream.Dispose(); throw new InvalidDataException("预览资源过大。");
    }

    internal string MainModel()
    {
        string best=null; long size=-1;
        foreach (string key in Models)
        {
            cancel.ThrowIfCancellationRequested();
            string stem=Path.ChangeExtension(key,null);
            if (!files.ContainsKey(stem+".vvd") || !files.ContainsKey(stem+".dx90.vtx")) continue;
            using (var data=Open(stem+".vvd",AddonLibrary.MaxFile))
            {
                long score=data.Length;
                if (Regex.IsMatch(stem,@"(?:^|[\\_])(arms|hands|helmet|head)(?:$|[\\_])",RegexOptions.IgnoreCase)) score/=10;
                if (score>size) { best=key; size=score; }
            }
        }
        if (Models.Count==0) throw new InvalidDataException("没有可预览的模型。");
        return best ?? Models[0];
    }

    sealed class Data
    {
        readonly byte[] b;
        internal Data(FileStream stream)
        {
            using (stream) using (var r=new BinaryReader(stream)) b=r.ReadBytes((int)stream.Length);
        }
        internal int Offset(int p,int length)
        {
            if (p<0 || length<0 || p>b.Length-length) throw new InvalidDataException("模型数据不完整。");
            return p;
        }
        internal int I(int p) { return BitConverter.ToInt32(b,Offset(p,4)); }
        internal int U(int p) { return BitConverter.ToUInt16(b,Offset(p,2)); }
        internal int B(int p) { return b[Offset(p,1)]; }
        internal int Count(int p,int bound)
        {
            int n=I(p); if (n<0 || n>bound) throw new InvalidDataException("模型规模超出预览限制。"); return n;
        }
        internal float F(int p)
        {
            float f=BitConverter.ToSingle(b,Offset(p,4));
            if (!(Math.Abs(f)<1000000)) throw new InvalidDataException("无效的模型坐标。"); return f;
        }
        internal string Text(int p)
        {
            Offset(p,1); int end=Array.IndexOf(b,(byte)0,p,Math.Min(512,b.Length-p));
            if (end<0) throw new InvalidDataException();
            return Encoding.UTF8.GetString(b,p,end-p).Replace('/','\\').Trim('\\');
        }
    }

    internal static string StripMaterialComments(string text)
    {
        return Regex.Replace(text, @"""[^""\r\n]*""|//[^\r\n]*", m => m.Value.StartsWith("//", StringComparison.Ordinal) ? "" : m.Value);
    }

    internal static string BaseTextureName(string text)
    {
        var match=Regex.Match(text, @"""?\$basetexture""?\s+(?:""([^""\r\n]+)""|([^\s{}""]+))", RegexOptions.IgnoreCase);
        if (!match.Success) return "";
        string name=match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
        return Regex.Replace(name.Trim().Replace('/','\\').Trim('\\'),@"\.vtf$","",RegexOptions.IgnoreCase);
    }

    SourceTexture Texture(Data mdl,int material)
    {
        if (material<0 || material>=mdl.Count(204,2048)) return null;
        int at=mdl.I(208)+64*material;
        string name=mdl.Text(at+mdl.I(at));
        if (Regex.IsMatch(name,@"^(toon|outline)(?:_.*|[0-9]*)$",RegexOptions.IgnoreCase)) outlines.Add(material);
        string path=@"materials\"+name;
        for (int i=0;i<mdl.Count(212,64);i++)
        {
            string prefix=mdl.Text(mdl.I(mdl.I(216)+i*4));
            string trial=@"materials\"+(prefix.Length>0?prefix+"\\":"")+name;
            if (files.ContainsKey(trial+".vmt") || files.ContainsKey(trial+".vtf")) { path=trial; break; }
        }
        bool cut=false;
        if (files.ContainsKey(path+".vmt"))
        {
            string text;
            using (var reader=new StreamReader(Open(path+".vmt",262144))) text=reader.ReadToEnd();
            text=StripMaterialComments(text);
            string texture = BaseTextureName(text);
            if (texture.Length > 0) path=@"materials\"+texture;
            text=text.Replace('"',' ');
            cut=Regex.IsMatch(text,@"\$(alphatest|translucent)\s+1",RegexOptions.IgnoreCase);
        }
        if (!files.ContainsKey(path+".vtf")) return null;
        using (var input=Open(path+".vtf",AddonLibrary.MaxFile))
        {
            SourceTexture tex=SourceTexture.Read(input,ref textureBudget); tex.Cutout=cut; return tex;
        }
    }

    Vertex VertexAt(int index)
    {
        var v=rawVertices;
        int p=vertexStart+48*(sources==null ? index : sources[index]);
        return new Vertex { X=v.F(p+16),Y=v.F(p+20),Z=v.F(p+24),U=v.F(p+40),V=v.F(p+44),
            Light=Math.Max(.64f,Math.Min(1.15f,.88f+.23f*v.F(p+36)+.09f*v.F(p+28)-.08f*v.F(p+32))) };
    }

    void LoadVertices(Data v,int level)
    {
        int full=v.Count(16,MaxSourceVertices), count=v.Count(16+4*level,full), fixes=v.Count(48,65536);
        if (!Clustered && count>MaxVertices) throw new BudgetExceeded();
        rawVertices=v; vertexCount=count; vertexStart=v.I(56);
        v.Offset(vertexStart,full*48);
        if (fixes>0) v.Offset(v.I(52),fixes*12);
        sources=fixes==0 ? null : new int[count];
        int dest=0;
        for (int f=0;f<fixes;f++)
        {
            int fix=v.I(52)+12*f;
            if (v.Count(fix,7)<level) continue;
            int src=v.Count(fix+4,full), length=v.Count(fix+8,count-dest);
            if (src+length>full) throw new InvalidDataException();
            for (int i=0;i<length;i++) sources[dest++]=src+i;
        }
        if (fixes>0 && dest!=count) throw new InvalidDataException("顶点映射不完整。");
        vertices=new Vertex[Clustered ? Math.Min(MaxVertices,count) : count];
        if (Clustered) { remap=new int[count]; return; }
        for (int i=0;i<count;i++)
        {
            if ((i&16383)==0) cancel.ThrowIfCancellationRequested();
            vertices[i]=VertexAt(i);
        }
    }

    // 合并只在一个网格内部进行。保留 UV 分区，避免贴图接缝两侧被焊到一起。
    int compactCount;
    void ClusterMesh(int first,int length,int cells)
    {
        if (length==0) return;
        float x=float.MaxValue,y=x,z=x,xx=float.MinValue,yy=xx,zz=xx;
        for (int i=first;i<first+length;i++)
        {
            var p=VertexAt(i);
            x=Math.Min(x,p.X); y=Math.Min(y,p.Y); z=Math.Min(z,p.Z);
            xx=Math.Max(xx,p.X); yy=Math.Max(yy,p.Y); zz=Math.Max(zz,p.Z);
        }
        float scale=cells/Math.Max(.0001f,Math.Max(xx-x,Math.Max(yy-y,zz-z)));
        var grid=new Dictionary<long,int>();
        for (int i=first;i<first+length;i++)
        {
            if ((i&8191)==0) cancel.ThrowIfCancellationRequested();
            var p=VertexAt(i);
            long key=(long)((p.X-x)*scale) | ((long)((p.Y-y)*scale)<<10) | ((long)((p.Z-z)*scale)<<20)
                | (((long)Math.Floor(p.U*16)&65535)<<30) | (((long)Math.Floor(p.V*16)&65535)<<46);
            int index;
            if (!grid.TryGetValue(key,out index))
            {
                if (compactCount>=vertices.Length) throw new BudgetExceeded();
                index=compactCount++; grid.Add(key,index); vertices[index]=p;
            }
            remap[i]=index;
        }
    }

    void Include(int index)
    {
        if (index<0 || index>=vertices.Length) throw new InvalidDataException("无效的顶点索引。");
        Vertex v=vertices[index];
        minX=Math.Min(minX,v.X); minY=Math.Min(minY,v.Y); minZ=Math.Min(minZ,v.Z);
        maxX=Math.Max(maxX,v.X); maxY=Math.Max(maxY,v.Y); maxZ=Math.Max(maxZ,v.Z);
    }

    void Groups(Data t,int mesh,int first,int length,int mat)
    {
        int groups=t.Count(mesh,2048), group=mesh+t.I(mesh+4);
        for (int g=0;g<groups;g++,group+=25)
        {
            int n=t.Count(group,65536), verts=group+t.I(group+4), indices=group+t.I(group+12);
            int count=t.Count(group+8,1500000), strips=t.Count(group+16,65536), strip=group+t.I(group+20);
            if ((work+=count+n+strips+1)>(Clustered ? 16000000 : 6000000)) throw new BudgetExceeded();
            for (int s=0;s<strips;s++,strip+=27)
            {
                int num=t.Count(strip,count), start=t.Count(strip+4,count);
                if (num+start>count) throw new InvalidDataException();
                if ((work+=num)>(Clustered ? 16000000 : 6000000)) throw new BudgetExceeded();
                bool list=(t.B(strip+18)&1)!=0;
                int a=0,b=0;
                for (int j=0;j<num;j++)
                {
                    int i=t.U(indices+2*(start+j));
                    if (i>=n) throw new InvalidDataException("无效的网格索引。");
                    int local=t.U(verts+9*i+4);
                    if (local>=length) throw new InvalidDataException("网格与模型不匹配。");
                    if ((j&16383)==0) cancel.ThrowIfCancellationRequested();
                    int c=Clustered ? remap[first+local] : first+local;
                    if (j>=2 && (!list || j%3==2) && a!=b && a!=c && b!=c)
                    {
                        if (faces.Count>=MaxFaces) throw new BudgetExceeded();
                        if (faces.Count==faces.Capacity && faces.Capacity>MaxFaces/2) faces.Capacity=MaxFaces;
                        Include(a); Include(b); Include(c);
                        faces.Add(new Face { A=a,B=b,C=c,Mat=mat });
                    }
                    a=b; b=c;
                }
            }
        }
    }

    void Geometry(Data m,Data v,Data t,int level,int cells)
    {
        DetailLevel=level; Clustered=cells>0;
        faces.Clear(); work=compactCount=0;
        minX=minY=minZ=float.MaxValue; maxX=maxY=maxZ=float.MinValue;
        LoadVertices(v,level);
        int bodies=m.Count(232,256), first=0;
        if (t.I(28)!=bodies) throw new InvalidDataException();
        for (int i=0;i<bodies;i++)
        {
            cancel.ThrowIfCancellationRequested();
            int bp=m.I(236)+i*16, tb=t.I(32)+i*8;
            int models=m.Count(bp+4,256);
            if (models==0 || models!=t.I(tb)) throw new InvalidDataException();
            for (int j=0;j<models;j++)
            {
                // Only draw the default bodygroup, but advance past all alternate vertex ranges.
                int model=bp+m.I(bp+12)+j*148, size=m.Count(model+80,MaxSourceVertices);
                int meshes=m.Count(model+72,1024), tm=tb+t.I(tb+4)+j*8;
                if (size==0) continue;
                if (t.Count(tm,8)<=level) throw new InvalidDataException("缺少对应的细节层级。");
                int lod=tm+t.I(tm+4)+level*12;
                if (t.I(lod)!=meshes) throw new InvalidDataException("网格数量不匹配。");
                int packed=0;
                for (int k=0;k<meshes;k++)
                {
                    if ((work+=64)>16000000) throw new BudgetExceeded();
                    int mesh=model+m.I(model+76)+k*116, mat=m.Count(mesh,2048);
                    if (mat<m.Count(220,2048)) mat=m.U(m.I(228)+mat*2);
                    int offset=level==0 ? m.Count(mesh+12,size) : packed;
                    int length=m.Count(mesh+(level==0 ? 8 : 52+4*level),size-offset);
                    packed+=length;
                    if (first+offset+length>vertexCount || packed>size) throw new InvalidDataException("顶点数量不匹配。");
                    if (j!=0 || length==0) continue;
                    if (Clustered) ClusterMesh(first+offset,length,cells);
                    Groups(t,lod+t.I(lod+4)+k*9,first+offset,length,mat);
                }
                first+=level==0 ? size : packed;
                if (first>vertexCount) throw new InvalidDataException("顶点数量不匹配。");
            }
        }
        if (level>0 && first!=vertexCount) throw new InvalidDataException("低精度顶点数量不匹配。");
        Triangles=faces.Count;
        if (Triangles==0) throw new InvalidDataException("默认外观没有可见网格。");
    }

    void ReadModel(string key)
    {
        string baseName=Path.ChangeExtension(key,null);
        var m=new Data(Open(key,16<<20));
        var v=new Data(Open(baseName+".vvd",68<<20));
        var t=new Data(Open(baseName+".dx90.vtx",48<<20));
        if (m.I(0)!=0x54534449 || m.I(4)<48 || m.I(4)>49 || v.I(0)!=0x56534449 || v.I(4)!=4 || t.I(0)!=7 ||
            m.I(8)!=v.I(8) || m.I(8)!=t.I(16)) throw new InvalidDataException("模型版本不支持或配套文件不一致。");
        int levels=Math.Min(v.Count(12,8),t.Count(20,8));
        if (levels<1) throw new InvalidDataException("没有模型层级。");
        bool ready=false;
        for (int level=0;level<levels && !ready;level++)
        {
            cancel.ThrowIfCancellationRequested();
            try { Geometry(m,v,t,level,0); ready=true; }
            catch (BudgetExceeded) { }
            catch (InvalidDataException) { if (level==0) throw; }
        }
        if (!ready)
        {
            try { Geometry(m,v,t,0,128); }
            catch (BudgetExceeded)
            {
                try { Geometry(m,v,t,0,64); }
                catch (BudgetExceeded) { throw new InvalidDataException("简化后仍超过预览上限。"); }
            }
        }
        rawVertices=null; remap=null; sources=null;
        foreach (var face in faces)
        {
            if (materials.ContainsKey(face.Mat)) continue;
            cancel.ThrowIfCancellationRequested();
            SourceTexture tex=null;
            if (materials.Count<32)
                try { tex=Texture(m,face.Mat); } catch (InvalidDataException) { } catch (EndOfStreamException) { }
            materials.Add(face.Mat,tex);
            if (tex==null) Missing++; else Textured++;
        }
        if (outlines.Count>0 && outlines.Count<materials.Count) faces.RemoveAll(f=>outlines.Contains(f.Mat));
    }

    internal double Yaw=-Math.PI/2, Pitch;
    internal string Framing="人物";
    Vertex[] projected;
    float[] depth;
    int[] image;

    // Use the summed projected areas, not vertex counts: dense bevels shouldn't outweigh a card face.
    void ChooseCamera(string key)
    {
        double xx=0,yy=0,zz=0,xy=0,xz=0,yz=0;
        int step=Math.Max(1,faces.Count/12000);
        for (int i=0;i<faces.Count;i+=step)
        {
            var face=faces[i]; var a=vertices[face.A]; var b=vertices[face.B]; var c=vertices[face.C];
            double ux=b.X-a.X,uy=b.Y-a.Y,uz=b.Z-a.Z,vx=c.X-a.X,vy=c.Y-a.Y,vz=c.Z-a.Z;
            double x=uy*vz-uz*vy,y=uz*vx-ux*vz,z=ux*vy-uy*vx;
            double size=Math.Sqrt(x*x+y*y+z*z);
            if (size<1e-15) continue;
            xx+=x*x/size; yy+=y*y/size; zz+=z*z/size;
            xy+=x*y/size; xz+=x*z/size; yz+=y*z/size;
        }
        double total=xx+yy+zz;
        if (total<=0) return;
        // Principal normal works for rotated flat meshes and for opposite windings.
        double nx=0,ny=0,nz=0;
        if (xx>=yy && xx>=zz) nx=1; else if (yy>=zz) ny=-1; else nz=1;
        double weight=0;
        for (int i=0;i<6;i++)
        {
            double x=xx*nx+xy*ny+xz*nz,y=xy*nx+yy*ny+yz*nz,z=xz*nx+yz*ny+zz*nz;
            weight=Math.Sqrt(x*x+y*y+z*z);
            if (weight==0) return;
            nx=x/weight; ny=y/weight; nz=z/weight;
        }
        double dx=maxX-minX,dy=maxY-minY,dz=maxZ-minZ;
        if (weight/total>.82)
        {
            Framing="正反面";
            Yaw=Math.Abs(nz)>.999 ? -Math.PI/2 : Math.Atan2(ny,nx);
            Pitch=Math.Asin(Math.Max(-1,Math.Min(1,nz)));
        }
        else if (dz<Math.Max(dx,dy)*.94 || Regex.IsMatch(key,@"(?:^|[\\_])(props|items|breach_items|keycards|ammo|box)(?:[\\_.]|$)",RegexOptions.IgnoreCase))
        {
            Framing="斜俯视";
            Yaw=(xx>yy ? 0 : -Math.PI/2)-.48;
            Pitch=dz<Math.Max(dx,dy)*.4 ? .95 : .48;
        }
    }

    void View(double angle,double pitch,float zoom,int left,int w,int h,int stride,float panX,float panY)
    {
        float sin=(float)Math.Sin(angle), cos=(float)Math.Cos(angle);
        float sp=(float)Math.Sin(pitch),cp=(float)Math.Cos(pitch);
        float span=Math.Abs(sin)*(maxX-minX)+Math.Abs(cos)*(maxY-minY);
        float vertical=Math.Abs(cp)*(maxZ-minZ)+Math.Abs(sp)*(Math.Abs(cos)*(maxX-minX)+Math.Abs(sin)*(maxY-minY));
        float scale=.94f*zoom*Math.Min(w/Math.Max(.001f,span),h/Math.Max(.001f,vertical));
        float centerX=w*(.5f+panX),centerY=h*(.5f+panY);
        for (int i=0;i<projected.Length;i++)
        {
            var p=vertices[i]; float x=p.X-(maxX+minX)/2, y=p.Y-(maxY+minY)/2;
            projected[i]=p;
            projected[i].X=centerX+(cos*y-sin*x)*scale;
            float z=p.Z-(maxZ+minZ)/2, d=x*cos+y*sin;
            projected[i].Y=centerY-(z*cp-d*sp)*scale;
            projected[i].Z=d*cp+z*sp;
        }
        for (int i=0;i<w*h;i++) depth[i]=float.MinValue;
        int index=0;
        foreach (Face face in faces)
        {
            if ((index++&2047)==0) cancel.ThrowIfCancellationRequested();
            Vertex a=projected[face.A], b=projected[face.B], c=projected[face.C];
            float dx=b.X-a.X,dy=b.Y-a.Y,ex=c.X-a.X,ey=c.Y-a.Y,det=dx*ey-dy*ex;
            if (Math.Abs(det)<.0001f) continue;
            int x0=Math.Max(0,(int)Math.Min(a.X,Math.Min(b.X,c.X))),x1=Math.Min(w-1,(int)Math.Max(a.X,Math.Max(b.X,c.X)));
            int y0=Math.Max(0,(int)Math.Min(a.Y,Math.Min(b.Y,c.Y))),y1=Math.Min(h-1,(int)Math.Max(a.Y,Math.Max(b.Y,c.Y)));
            if (x0>x1 || y0>y1) continue;
            if ((pixelsLeft-=(x1-x0+1)*(y1-y0+1))<0) throw new InvalidDataException("模型重叠面过多。");
            SourceTexture tex=materials[face.Mat];
            for (int y=y0;y<=y1;y++) for (int x=x0;x<=x1;x++)
            {
                float s=((x-a.X)*ey-(y-a.Y)*ex)/det,t=((y-a.Y)*dx-(x-a.X)*dy)/det,r=1-s-t;
                if (s<0 || t<0 || r<0) continue;
                int pos=y*w+x; float z=a.Z*r+b.Z*s+c.Z*t;
                if (z<=depth[pos]) continue;
                uint color=tex==null ? 0xffa7afbc : tex.Sample(a.U*r+b.U*s+c.U*t,a.V*r+b.V*s+c.V*t);
                if (tex!=null && tex.Cutout && color<0x60000000) continue;
                float light=a.Light*r+b.Light*s+c.Light*t;
                int red=Math.Min(255,(int)(((color>>16)&255)*light)),green=Math.Min(255,(int)(((color>>8)&255)*light)),blue=Math.Min(255,(int)((color&255)*light));
                depth[pos]=z; image[y*stride+x+left]=unchecked((int)0xff000000)|(red<<16)|(green<<8)|blue;
            }
        }
    }

    internal Bitmap Render(string model,bool dual)
    {
        ReadModel(model);
        ChooseCamera(model);
        image=new int[Width*Height*8];
        projected=new Vertex[vertices.Length];
        depth=new float[Width*Height*(dual?4:8)];
        return Frame(0,0,1,false,dual,0,0);
    }

    internal Bitmap Frame(double yaw,double pitch,float zoom,bool draft,bool dual,float panX,float panY)
    {
        cancel.ThrowIfCancellationRequested();
        int w=Width*(draft?2:4),h=Height*(draft?1:2);
        pixelsLeft=40000000;
        for (int i=0;i<w*h;i++) image[i]=unchecked((int)0xff384353);
        int viewWidth=dual ? w/2 : w;
        if (depth.Length<viewWidth*h) depth=new float[viewWidth*h];
        double azimuth=Yaw+yaw, elevation=Pitch+pitch;
        View(azimuth,elevation,zoom,0,viewWidth,h,w,panX,panY);
        // 对向观察时俯仰角也要反转，平放的薄片才能同时看到正反面。
        if (dual) View(azimuth+Math.PI,-elevation,zoom,viewWidth,viewWidth,h,w,panX,panY);
        using (var bmp=new Bitmap(w,h,PixelFormat.Format32bppArgb))
        {
            var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,bmp.PixelFormat);
            try { Marshal.Copy(image,0,data.Scan0,w*h); } finally { bmp.UnlockBits(data); }
            return new Bitmap(bmp,Width*2,Height);
        }
    }
}
