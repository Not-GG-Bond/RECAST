using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PSAICanvas {
public static class PngColorProfile {
    static uint Number(byte[] data,int at){return ((uint)data[at]<<24)|((uint)data[at+1]<<16)|((uint)data[at+2]<<8)|data[at+3];}
    static void Number(Stream stream,uint value){for(int shift=24;shift>=0;shift-=8)stream.WriteByte((byte)(value>>shift));}
    static byte[] Profile() {
        byte[] icc=File.ReadAllBytes(Path.Combine(Environment.SystemDirectory,"spool","drivers","color","sRGB Color Space Profile.icm"));
        using(var data=new MemoryStream()) {
            byte[] name=Encoding.ASCII.GetBytes("sRGB IEC61966-2.1");data.Write(name,0,name.Length);data.WriteByte(0);data.WriteByte(0);
            data.WriteByte(0x78);data.WriteByte(0x9c);
            using(var zip=new DeflateStream(data,CompressionMode.Compress,true))zip.Write(icc,0,icc.Length);
            uint a=1,b=0;foreach(byte value in icc){a=(a+value)%65521;b=(b+a)%65521;}Number(data,(b<<16)|a);return data.ToArray();
        }
    }
    public static byte[] AsSrgb(byte[] png) {
        if(png.Length<33 || Encoding.ASCII.GetString(png,1,3)!="PNG")throw new InvalidDataException("回传图像不是 PNG。");
        using(var output=new MemoryStream()) {
            output.Write(png,0,8);bool tagged=false;
            for(int pos=8;pos<png.Length;) {
                if(pos>png.Length-12)throw new InvalidDataException("PNG 数据不完整。");uint length=Number(png,pos);
                if(length>(uint)(png.Length-pos-12))throw new InvalidDataException("PNG 数据长度无效。");
                string type=Encoding.ASCII.GetString(png,pos+4,4);
                // Canvas pixels were decoded/composited in sRGB. Label their actual
                // space so Photoshop cannot interpret them as the working RGB space.
                if(type!="iCCP" && type!="sRGB" && type!="gAMA" && type!="cHRM")output.Write(png,pos,(int)length+12);
                if(type=="IHDR") {
                    byte[] data=Profile(),chunk=new byte[data.Length+4];Encoding.ASCII.GetBytes("iCCP").CopyTo(chunk,0);data.CopyTo(chunk,4);uint crc=0xffffffff;
                    foreach(byte b in chunk){crc^=b;for(int bit=0;bit<8;bit++)crc=(crc&1)!=0?(crc>>1)^0xedb88320:crc>>1;}
                    Number(output,(uint)data.Length);output.Write(chunk,0,chunk.Length);Number(output,crc^0xffffffff);tagged=true;
                }
                pos+=(int)length+12;
            }
            if(!tagged)throw new InvalidDataException("PNG 缺少尺寸头。");return output.ToArray();
        }
    }
}
}
