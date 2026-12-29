using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Load a single VTF mip, including files with a 7.3+ resource directory.
internal sealed class SourceTexture
{
    readonly int width, height;
    readonly uint[] pixels;
    internal bool Cutout;

    internal Bitmap Preview(bool alpha)
    {
        var output=new Bitmap(width,height,PixelFormat.Format32bppArgb);
        try
        {
            var data=output.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,output.PixelFormat);
            try
            {
                var row=new int[width];
                for (int y=0;y<height;y++)
                {
                    for (int x=0;x<width;x++) row[x]=unchecked((int)(pixels[y*width+x] | (alpha ? 0u : 0xff000000u)));
                    Marshal.Copy(row,0,IntPtr.Add(data.Scan0,y*data.Stride),width);
                }
            }
            finally { output.UnlockBits(data); }
            return output;
        }
        catch { output.Dispose(); throw; }
    }

    static int Bytes(int w,int h,int format)
    {
        if (format == 13 || format == 14 || format == 15 || format == 20)
            return ((w+3)/4)*((h+3)/4)*(format == 13 || format == 20 ? 8 : 16);
        if (format == 2 || format == 3) return w*h*3;
        if (format == 0 || format == 12 || format == 16) return w*h*4;
        throw new InvalidDataException("暂不支持这种贴图格式。");
    }

    internal static SourceTexture Read(Stream stream,ref int budget)
    {
        if (stream.Length<63) throw new InvalidDataException();
        using (var r = new BinaryReader(stream,System.Text.Encoding.UTF8,true))
        {
            if (r.ReadUInt32()!=0x00465456 || r.ReadUInt32()!=7) throw new InvalidDataException();
            uint minor = r.ReadUInt32(); long start = r.ReadUInt32();
            int w=r.ReadUInt16(), h=r.ReadUInt16(); uint flags=r.ReadUInt32(); int frames=r.ReadUInt16();
            stream.Position=52;
            int format=r.ReadInt32(), mips=r.ReadByte(), low=r.ReadInt32(), lw=r.ReadByte(), lh=r.ReadByte();
            if (w<1 || h<1 || w>16384 || h>16384 || (flags&0x4000)!=0 || frames<1 || mips<1 || mips>16 ||
                (minor>=2 && r.ReadUInt16()>1)) throw new InvalidDataException();
            if (minor<3 && lw>0 && lh>0) start+=Bytes(lw,lh,low);
            if (minor>=3)
            {
                if (stream.Length<80) throw new InvalidDataException();
                start=-1;
                stream.Position=68; uint count=r.ReadUInt32();
                if (count>64 || 80L+8L*count>stream.Length) throw new InvalidDataException();
                stream.Position=80;
                for (int i=0;i<count;i++)
                {
                    uint tag=r.ReadUInt32(), offset=r.ReadUInt32();
                    if (tag==0x30) start=offset;
                }
                if (start<80L+8L*count) throw new InvalidDataException();
            }
            int level=0;
            while (level+1<mips && (Math.Max(w,h)>>level)>768) level++;
            for (int i=mips-1;i>level;i--)
                start+=(long)frames*Bytes(Math.Max(1,w>>i),Math.Max(1,h>>i),format);
            w=Math.Max(1,w>>level); h=Math.Max(1,h>>level);
            int stride=1;
            while (Math.Max(w,h)/stride>768) stride*=2;
            int output=((w+stride-1)/stride)*((h+stride-1)/stride);
            if (output>budget || (long)w*h>67108864) throw new InvalidDataException();
            budget-=output;
            int length=Bytes(w,h,format);
            if (start<63 || start+length>stream.Length) throw new InvalidDataException();
            stream.Position=start;
            return new SourceTexture(w,h,format,stream,stride);
        }
    }

    static uint Rgb565(int c)
    {
        return (uint)((((c>>11)*255/31)<<16) | ((((c>>5)&63)*255/63)<<8) | (c&31)*255/31);
    }

    static uint Mix(uint a,uint b,uint x,uint y)
    {
        uint n=x+y;
        return (((a>>16)*x+(b>>16)*y)/n<<16) | ((((a>>8)&255)*x+((b>>8)&255)*y)/n<<8) | ((a&255)*x+(b&255)*y)/n;
    }

    static void Row(Stream stream,long pos,byte[] bytes)
    {
        if (stream.Position!=pos) stream.Position=pos;
        int at=0;
        while (at<bytes.Length)
        {
            int n=stream.Read(bytes,at,bytes.Length-at);
            if (n==0) throw new InvalidDataException();
            at+=n;
        }
    }

    SourceTexture(int w,int h,int format,Stream stream,int stride)
    {
        width=(w+stride-1)/stride; height=(h+stride-1)/stride; pixels=new uint[width*height];
        long start=stream.Position;
        byte[] b=new byte[Bytes(w,1,format)];
        int p;
        if (format!=13 && format!=14 && format!=15 && format!=20)
        {
            int step=(format==2 || format==3) ? 3 : 4;
            bool rgb=format==0 || format==2;
            for (int y=0;y<height;y++)
            {
                Row(stream,start+(long)y*stride*b.Length,b);
                for (int x=0;x<width;x++)
                {
                    p=x*step*stride;
                    int alpha=step==3 || format==16 ? 255 : b[p+3];
                    pixels[y*width+x]=(uint)((alpha<<24)|(b[p+(rgb?0:2)]<<16)|(b[p+1]<<8)|b[p+(rgb?2:0)]);
                }
            }
            return;
        }
        uint[] palette=new uint[4], alphaTable=new uint[8];
        int blockStep=Math.Max(4,stride);
        for (int y=0;y<h;y+=blockStep) for (int x=0;x<w;x+=blockStep)
        {
            if (x==0) Row(stream,start+(long)(y/4)*b.Length,b);
            p=(x/4)*(format==13 || format==20 ? 8 : 16);
            ulong bits=0;
            if (format==15)
            {
                uint a=alphaTable[0]=b[p], d=alphaTable[1]=b[p+1];
                uint n=a>d ? 7u : 5u;
                for (uint j=1;j<n;j++) alphaTable[j+1]=((n-j)*a+j*d)/n;
                if (n==5) { alphaTable[6]=0; alphaTable[7]=255; }
                bits=BitConverter.ToUInt64(b,p)>>16; p+=8;
            }
            else if (format==14) { bits=BitConverter.ToUInt64(b,p); p+=8; }
            int c0=BitConverter.ToUInt16(b,p), c1=BitConverter.ToUInt16(b,p+2);
            bool three=(format==13 || format==20) && c0<=c1;
            palette[0]=Rgb565(c0); palette[1]=Rgb565(c1);
            palette[2]=Mix(palette[0],palette[1],three?1u:2u,1);
            palette[3]=three ? 0 : Mix(palette[0],palette[1],1,2);
            uint colors=BitConverter.ToUInt32(b,p+4); p+=8;
            for (int k=0;k<16;k++)
            {
                int dx=x+(k&3),dy=y+(k>>2);
                if (dx>=w || dy>=h || dx%stride!=0 || dy%stride!=0) continue;
                uint index=(colors>>(k*2))&3;
                uint alpha=format==15 ? alphaTable[(bits>>(k*3))&7] : format==14 ? (uint)((bits>>(k*4))&15)*17 : three && index==3 ? 0u : 255u;
                pixels[(dy/stride)*width+dx/stride]=palette[index]|(alpha<<24);
            }
        }
    }

    internal uint Sample(float u,float v)
    {
        int x=(int)Math.Floor(u*width)%width, y=(int)Math.Floor(v*height)%height;
        return pixels[(y<0?y+height:y)*width+(x<0?x+width:x)];
    }
}
