using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace PSAICanvas {
public static class CanvasClipboard {
    static uint Number(byte[] data,int at){return ((uint)data[at]<<24)|((uint)data[at+1]<<16)|((uint)data[at+2]<<8)|data[at+3];}
    static byte[] Profile(byte[] png){
        for(int p=8;p<png.Length-12;){
            int length=checked((int)Number(png,p));if(length>png.Length-p-12)throw new InvalidDataException("PNG 数据不完整。");
            if(Encoding.ASCII.GetString(png,p+4,4)=="iCCP"){
                int first=p+8,end=first+length,zero=Array.IndexOf(png,(byte)0,first,length);
                if(zero<first || zero+8>end || png[zero+1]!=0)throw new InvalidDataException("PNG 色彩配置无效。");
                using(var input=new MemoryStream(png,zero+4,end-zero-8))using(var zip=new DeflateStream(input,CompressionMode.Decompress))using(var output=new MemoryStream()){
                    zip.CopyTo(output);return output.ToArray();
                }
            }
            p+=length+12;
        }
        return new byte[0];
    }
    // Build privately first. The user's clipboard is untouched on capture,
    // decode, allocation or validation failure. PNG bytes are never re-encoded.
    public static DataObject BuildData(byte[] png,string imageFile=null){
        if(png==null || png.Length<33 || png[0]!=137 || Encoding.ASCII.GetString(png,1,3)!="PNG" || Encoding.ASCII.GetString(png,12,4)!="IHDR")throw new InvalidDataException("未读取到有效的无损 PNG。");
        // File paste is a separate Windows clipboard contract. Some chat
        // editors accept image files but reject otherwise valid raster/OLE
        // representations. Both paths must refer to exactly the same PNG.
        if(imageFile!=null){
            imageFile=Path.GetFullPath(imageFile);
            if(!string.Equals(Path.GetExtension(imageFile),".png",StringComparison.OrdinalIgnoreCase) || !File.ReadAllBytes(imageFile).SequenceEqual(png))throw new InvalidDataException("剪贴板图片文件与原始 PNG 不一致。");
        }
        int width=checked((int)Number(png,16)),height=checked((int)Number(png,20));
        if(width<1 || height<1)throw new InvalidDataException("画面尺寸无效。");
        var data=new DataObject();data.SetData("PNG",false,new MemoryStream(png,false));data.SetData("image/png",false,new MemoryStream(png,false));
        // Compatibility rasters have their own precision. PNG always carries
        // the unmodified source, including for 16-bit and indexed captures.
        byte[] profile=Profile(png);
        int pixels=checked(width*height*4);
        using(var input=new MemoryStream(png,false))
        using(var bitmap=new Bitmap(input))
        using(var buffer=new MemoryStream(checked(124+pixels+profile.Length)))
        using(var writer=new BinaryWriter(buffer)){
            writer.Write((uint)124);writer.Write(width);writer.Write(-height);writer.Write((ushort)1);writer.Write((ushort)32);
            WriteMetrics(writer,0,pixels,bitmap);
            writer.Write(0x00ff0000u);writer.Write(0x0000ff00u);writer.Write(0x000000ffu);writer.Write(0xff000000u);
            writer.Write(profile.Length>0?0x4d424544u:0x57696e20u);
            writer.Write(new byte[48]);writer.Write(4);writer.Write(profile.Length>0?124+pixels:0);writer.Write(profile.Length);writer.Write(0);
            // Give OLE an actual HBITMAP representation. Windows may invert or
            // discard pixels when synthesizing one from top-down packed DIBs.
            data.SetData(DataFormats.Bitmap,false,bitmap.Clone(new Rectangle(0,0,width,height),PixelFormat.Format32bppArgb));
            var bits=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try {
                byte[] row=new byte[checked(width*4)];
                for(int y=0;y<height;y++){
                    Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),row,0,row.Length);
                    writer.Write(row);
                }
            } finally {bitmap.UnlockBits(bits);}
            writer.Write(profile);writer.Flush();
            data.SetData(DataFormats.GetFormat(17).Name,false,new MemoryStream(buffer.GetBuffer(),0,(int)buffer.Length,false,true));
            using(var legacy=new MemoryStream(checked(52+pixels)))using(var header=new BinaryWriter(legacy)){
                header.Write(40);header.Write(width);header.Write(-height);header.Write((ushort)1);header.Write((ushort)32);
                WriteMetrics(header,3,pixels,bitmap);
                header.Write(0x00ff0000u);header.Write(0x0000ff00u);header.Write(0x000000ffu);
                header.Write(buffer.GetBuffer(),124,pixels);header.Flush();
                data.SetData(DataFormats.Dib,false,new MemoryStream(legacy.GetBuffer(),0,(int)legacy.Length,false,true));
            }
        }
        if(imageFile!=null){
            data.SetData(DataFormats.FileDrop,false,new[]{imageFile});
            data.SetData("Preferred DropEffect",false,new MemoryStream(new byte[]{1,0,0,0},false));
        }
        return data;
    }
    static void WriteMetrics(BinaryWriter writer,int compression,int pixels,Bitmap image){
        writer.Write(compression);writer.Write(pixels);
        writer.Write((int)Math.Round(image.HorizontalResolution/0.0254));writer.Write((int)Math.Round(image.VerticalResolution/0.0254));
        writer.Write(0);writer.Write(0);
    }
    public static object Copy(string folder){
        var snapshot=FillCapture.CaptureClipboard(folder);
        string imageFile=RetainPng(snapshot.Png,Path.Combine(folder,"clipboard-images"));
        var data=BuildData(snapshot.Png,imageFile);
        try{Clipboard.SetDataObject(data,true,8,60);}
        catch(ExternalException){throw new Exception("剪贴板正被其他程序占用，请稍后再点复制。");}
        finally{var bitmap=data.GetData(DataFormats.Bitmap,false) as Image;if(bitmap!=null)bitmap.Dispose();}
        return snapshot.Info;
    }
    public static string RetainPng(byte[] png,string folder){
        if(png==null || png.Length<33)throw new InvalidDataException("未读取到有效的无损 PNG。");
        string digest;using(var hash=SHA256.Create())digest=BitConverter.ToString(hash.ComputeHash(png)).Replace("-","").ToLowerInvariant();
        Directory.CreateDirectory(folder);string path=Path.Combine(Path.GetFullPath(folder),"RECAST-"+digest+".png");
        // Do not use the capture file: CaptureClipboard deletes that file on
        // return. Keep this immutable file beyond Copy so delayed Ctrl+V works.
        // No timer purges files while another application may still need them.
        try{using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read))stream.Write(png,0,png.Length);}
        catch(IOException){if(!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(png))throw;}
        return path;
    }
}
}
