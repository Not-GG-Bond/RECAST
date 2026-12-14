using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace PSAICanvas {
// Reads only the last composite alpha plane from our temporary RGB/8 PSD.
// Photoshop never has to paint a white mask layer into a document window.
public static class PsdSelectionMask {
    static ushort U16(Stream stream) { int a=stream.ReadByte(),b=stream.ReadByte();if(b<0)throw new EndOfStreamException();return (ushort)((a<<8)|b); }
    static uint U32(Stream stream) { return ((uint)U16(stream)<<16)|U16(stream); }
    static ulong U64(Stream stream) { return ((ulong)U32(stream)<<32)|U32(stream); }
    static void Skip(Stream stream,ulong count) {
        if(count>(ulong)(stream.Length-stream.Position))throw new InvalidDataException("选区数据长度无效。");
        stream.Seek((long)count,SeekOrigin.Current);
    }
    static void ReadExactly(Stream stream,byte[] bytes,int count) {
        int position=0;while(position<count){int n=stream.Read(bytes,position,count-position);if(n==0)throw new EndOfStreamException();position+=n;}
    }
    static void Unpack(byte[] encoded,byte[] row) {
        int input=0,output=0;
        while(input<encoded.Length) {
            int command=(sbyte)encoded[input++];
            if(command>=0) {
                int count=command+1;
                if(input+count>encoded.Length || output+count>row.Length)throw new InvalidDataException("选区 RLE 数据无效。");
                Buffer.BlockCopy(encoded,input,row,output,count);input+=count;output+=count;
            } else if(command!=-128) {
                int count=1-command;
                if(input>=encoded.Length || output+count>row.Length)throw new InvalidDataException("选区 RLE 数据无效。");
                byte value=encoded[input++];for(int i=0;i<count;i++)row[output++]=value;
            }
        }
        if(output!=row.Length)throw new InvalidDataException("选区像素数量无效。");
    }
    // Open the outer rim bordering newly added canvas. Opaque pixels around
    // internal holes stay protected; translucent pixels remain fully editable
    // so alpha-over does not leave a coverage gap. All coordinates
    // remain in the captured frame; shrinking protection never resizes pixels.
    public static void OpenOutpaintOverlap(Bitmap bitmap,double fraction) {
        if(double.IsNaN(fraction) || double.IsInfinity(fraction) || fraction<=0 || fraction>.18)throw new ArgumentOutOfRangeException("fraction");
        int width=bitmap.Width,height=bitmap.Height,left=width,top=height,right=0,bottom=0;
        var locked=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
        try {
            byte[] row=new byte[width*4];
            for(int y=0;y<height;y++) {
                Marshal.Copy(IntPtr.Add(locked.Scan0,y*locked.Stride),row,0,row.Length);
                for(int x=0;x<width;x++)if(row[x*4+3]>0){left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x+1);bottom=Math.Max(bottom,y+1);}
            }
            if(right<=left || bottom<=top)return;
            double insetX=Math.Max(1,(right-left)*fraction),insetY=Math.Max(1,(bottom-top)*fraction);
            for(int y=top;y<bottom;y++) {
                Marshal.Copy(IntPtr.Add(locked.Scan0,y*locked.Stride),row,0,row.Length);
                for(int x=left;x<right;x++) {
                    int i=x*4+3;
                    if(row[i]<255){row[i]=0;continue;}
                    double t=1;
                    if(left>0)t=Math.Min(t,(x-left)/insetX);
                    if(right<width)t=Math.Min(t,(right-1-x)/insetX);
                    if(top>0)t=Math.Min(t,(y-top)/insetY);
                    if(bottom<height)t=Math.Min(t,(bottom-1-y)/insetY);
                    if(t>=1)continue;
                    // The outer 75% of the rim is fully editable. Feather only
                    // within the remaining quarter, ending before the core.
                    t=Math.Max(0,(t-.75)/.25);t=t*t*(3-2*t);
                    row[i]=(byte)Math.Min(row[i],Math.Round(255*t));
                }
                Marshal.Copy(row,0,IntPtr.Add(locked.Scan0,y*locked.Stride),row.Length);
            }
        } finally {bitmap.UnlockBits(locked);}
    }
    public static string Read(string file,double outpaintOverlap=0) {
        using(var stream=File.OpenRead(file)) {
            if(U32(stream)!=0x38425053)throw new InvalidDataException("选区快照不是 PSD 格式。");
            int version=U16(stream);if(version!=1 && version!=2)throw new InvalidDataException("不支持的选区 PSD 版本。");
            Skip(stream,6);int channels=U16(stream);uint heightValue=U32(stream),widthValue=U32(stream);
            if(U16(stream)!=8 || U16(stream)!=3 || channels<4 || channels>56 || widthValue==0 || heightValue==0 || (ulong)widthValue*heightValue>64000000)
                throw new InvalidDataException("选区快照需要是带 alpha 通道的 RGB/8 图像。");
            int width=(int)widthValue,height=(int)heightValue;
            Skip(stream,U32(stream));Skip(stream,U32(stream));Skip(stream,version==1?U32(stream):U64(stream));
            int compression=U16(stream);int[] rowLengths=null;
            ulong previousBytes=0;
            if(compression==0)Skip(stream,(ulong)(channels-1)*(ulong)width*(ulong)height);
            else if(compression==1) {
                rowLengths=new int[height];
                for(int channel=0;channel<channels;channel++)for(int y=0;y<height;y++) {
                    uint length=version==1?U16(stream):U32(stream);
                    if(length>(uint)(width*2+1024))throw new InvalidDataException("选区压缩行过长。");
                    if(channel==channels-1)rowLengths[y]=(int)length;else previousBytes+=length;
                }
                Skip(stream,previousBytes);
            } else if(compression!=2 && compression!=3)throw new InvalidDataException("不支持的选区 PSD 压缩格式。");
            DeflateStream zip=null;
            try {
                Stream pixels=stream;
                byte[] row=new byte[width];
                if(compression==2 || compression==3) {
                    int a=stream.ReadByte(),b=stream.ReadByte();
                    if(a<0 || b<0 || (a&15)!=8 || ((a<<8)|b)%31!=0 || (b&32)!=0)throw new InvalidDataException("选区 ZIP 数据头无效。");
                    zip=new DeflateStream(stream,CompressionMode.Decompress,true);pixels=zip;
                    for(int channel=0;channel<channels-1;channel++)for(int y=0;y<height;y++)ReadExactly(pixels,row,width);
                }
                using(var bitmap=new Bitmap(width,height,PixelFormat.Format32bppArgb)) {
                    var locked=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                    try {
                        byte[] rgba=new byte[width*4];for(int x=0;x<width;x++){rgba[x*4]=255;rgba[x*4+1]=255;rgba[x*4+2]=255;}
                        for(int y=0;y<height;y++) {
                            if(rowLengths!=null) {byte[] encoded=new byte[rowLengths[y]];ReadExactly(stream,encoded,encoded.Length);Unpack(encoded,row);}
                            else {ReadExactly(pixels,row,width);if(compression==3)for(int x=1;x<width;x++)row[x]=unchecked((byte)(row[x]+row[x-1]));}
                            for(int x=0;x<width;x++)rgba[x*4+3]=(byte)(255-row[x]);
                            Marshal.Copy(rgba,0,IntPtr.Add(locked.Scan0,y*locked.Stride),rgba.Length);
                        }
                    } finally {bitmap.UnlockBits(locked);}
                    if(outpaintOverlap>0)OpenOutpaintOverlap(bitmap,outpaintOverlap);
                    using(var output=new MemoryStream()){bitmap.Save(output,ImageFormat.Png);return ApiClient.DataUrl(output.ToArray());}
                }
            } finally {if(zip!=null)zip.Dispose();}
        }
    }
}
}
