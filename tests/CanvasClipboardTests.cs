using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PSAICanvas;

class CanvasClipboardTests {
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint id);
    [StructLayout(LayoutKind.Sequential)] struct NativeBitmap { public int type,width,height,widthBytes; public ushort planes,bitsPixel; public IntPtr bits; }
    [DllImport("gdi32.dll",EntryPoint="GetObjectW")] static extern int ReadBitmap(IntPtr handle,int bytes,out NativeBitmap value);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr handle);
    static byte[] ReadMemory(uint format){
        var handle=GetClipboardData(format);var ptr=GlobalLock(handle);
        if(ptr==IntPtr.Zero)throw new Exception("Clipboard memory unavailable "+format);
        try{var bytes=new byte[checked((int)GlobalSize(handle).ToUInt64())];Marshal.Copy(ptr,bytes,0,bytes.Length);return bytes;}finally{GlobalUnlock(handle);}
    }
    static void ReadWindows(DataObject data,byte[] expected){
        Clipboard.SetDataObject(data,true,8,60);
        Check(OpenClipboard(IntPtr.Zero),"Open real Windows clipboard");
        try{
            var formats=new System.Collections.Generic.HashSet<uint>();
            for(uint f=EnumClipboardFormats(0);f!=0;f=EnumClipboardFormats(f)) formats.Add(f);
            foreach(uint f in new uint[]{2,8,17,15})Check(formats.Contains(f),"Windows enumerates "+f);
            byte[] drop=ReadMemory(15);int fileAt=BitConverter.ToInt32(drop,0);
            string path=System.Text.Encoding.Unicode.GetString(drop,fileAt,drop.Length-fileAt).TrimEnd('\0');
            Check(BitConverter.ToInt32(drop,16)!=0 && Path.IsPathRooted(path) && File.ReadAllBytes(path).SequenceEqual(expected),"Native CF_HDROP points to an existing byte-identical PNG file");
            byte[] legacy=ReadMemory(8),modern=ReadMemory(17);
            Check(BitConverter.ToInt32(legacy,0)==40 && BitConverter.ToInt32(legacy,8)==64 && BitConverter.ToInt32(legacy,16)==0 && BitConverter.ToInt16(legacy,14)==32,"CF_DIB has 40-byte bottom-up BI_RGB header");
            Check(BitConverter.ToInt32(modern,0)==124 && BitConverter.ToInt32(modern,8)==64 && BitConverter.ToInt32(modern,16)==0 && BitConverter.ToInt16(modern,14)==32,"CF_DIBV5 has 124-byte bottom-up BI_RGB header");
            Check(ReadMemory((uint)DataFormats.GetFormat("PNG").Id).Take(expected.Length).SequenceEqual(expected),"Read back exact source PNG bytes");
            IntPtr handle=GetClipboardData(2);NativeBitmap description;
            Check(ReadBitmap(handle,Marshal.SizeOf(typeof(NativeBitmap)),out description)>0 && description.planes*description.bitsPixel==32,"CF_BITMAP reports 32 bits per pixel");
            using(var image=Image.FromHbitmap(handle)){
                Check(image.Width==4608 && image.Height==64 && image.GetPixel(3,12).R==223,"CF_BITMAP dimensions and opaque RGB pixel "+image.Size+" "+image.GetPixel(3,12));
            }
            int offset=((64-1-31)*4608+4217)*4;
            Check(legacy[40+offset]==207 && modern[124+offset+3]==128,"Read back bottom-up semitransparent BGRA bytes");
        }finally{CloseClipboard();}
    }
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    [STAThread]static void Main(string[] args){try{
        byte[] png;
        using(var image=new Bitmap(4608,64,PixelFormat.Format32bppArgb))using(var output=new MemoryStream()){
            image.SetPixel(4217,31,Color.FromArgb(128,91,123,207));image.SetPixel(3,12,Color.FromArgb(255,223,47,62));image.Save(output,ImageFormat.Png);png=PngColorProfile.AsSrgb(output.ToArray());
        }
        var data=CanvasClipboard.BuildData(png);
        foreach(string format in new[]{"PNG","image/png"})Check(((MemoryStream)data.GetData(format,false)).ToArray().SequenceEqual(png),"Original PNG bytes remain identical in "+format+", including transparency, dimensions and ICC metadata");
        byte[] dib=((MemoryStream)data.GetData(DataFormats.GetFormat(17).Name,false)).ToArray();
        Check(BitConverter.ToInt32(dib,0)==124 && BitConverter.ToInt32(dib,4)==4608 && BitConverter.ToInt32(dib,8)==64,"Windows bottom-up DIBV5 keeps dimensions beyond the reference-image 4096 limit");
        int pixel=124+((64-1-31)*4608+4217)*4;
        Check(dib[pixel]==207 && dib[pixel+1]==123 && dib[pixel+2]==91 && dib[pixel+3]==128,"Native clipboard fallback preserves straight RGB and semi-transparent alpha without lossy recompression");
        Check(dib[124]==0 && dib[127]==0,"Transparent canvas pixels remain transparent in DIBV5");
        Check(BitConverter.ToUInt32(dib,56)==0x4d424544 && BitConverter.ToInt32(dib,112)==124+4608*64*4 && BitConverter.ToInt32(dib,116)>0,"DIBV5 carries the original ICC profile, rather than assigning a different color space");
        int start=BitConverter.ToInt32(dib,112),size=BitConverter.ToInt32(dib,116);
        Check(dib.Skip(start).Take(size).SequenceEqual(File.ReadAllBytes(Path.Combine(Environment.SystemDirectory,"spool/drivers/color/sRGB Color Space Profile.icm"))),"Embedded Windows clipboard ICC bytes match the PNG profile exactly");
        byte[] sixteen=File.ReadAllBytes(args[0]);var high=CanvasClipboard.BuildData(sixteen);
        Check(((MemoryStream)high.GetData("PNG",false)).ToArray().SequenceEqual(sixteen) && high.GetDataPresent(DataFormats.GetFormat(17).Name,false),"16-bit PNG retains every source byte alongside a Windows compatibility raster");
        string folder=Path.Combine(Path.GetDirectoryName(args[0]),"retained-images");
        string file=CanvasClipboard.RetainPng(png,folder);var fileData=CanvasClipboard.BuildData(png,file);
        Check(File.ReadAllBytes(file).SequenceEqual(png),"Image-file fallback retains original PNG bytes, profile, dimensions and alpha");
        Check(CanvasClipboard.RetainPng(png,folder)==file && Directory.GetFiles(folder).Length==1,"Repeated copy reuses the immutable image instead of leaking duplicate files");
        Check(((string[])fileData.GetData(DataFormats.FileDrop,false)).SequenceEqual(new[]{file}),"CF_HDROP exposes an existing absolute PNG path to image-file paste consumers");
        Check(((MemoryStream)fileData.GetData("Preferred DropEffect",false)).ToArray().SequenceEqual(new byte[]{1,0,0,0}),"File paste requests copy rather than move");
        Check(new[]{"PNG","image/png",DataFormats.Bitmap,DataFormats.Dib,DataFormats.GetFormat(17).Name}.All(f=>fileData.GetDataPresent(f,false)),"File fallback coexists with all original Windows raster formats");
        var fromFile=Json.Object(Json.Encode(ClipboardReference.ReadData(fileData,4)[0]));
        Check(Json.Str(fromFile,"dataUrl")==ApiClient.DataUrl(png),"Reference paste accepts the same retained original PNG");
        string highFile=CanvasClipboard.RetainPng(sixteen,folder);var highFileData=CanvasClipboard.BuildData(sixteen,highFile);
        Check(File.ReadAllBytes(((string[])highFileData.GetData(DataFormats.FileDrop,false))[0]).SequenceEqual(sixteen),"File fallback preserves 16-bit PNG without re-encoding");
        bool mismatch=false;try{CanvasClipboard.BuildData(sixteen,file);}catch(InvalidDataException){mismatch=true;}
        Check(mismatch,"Reject mismatched file/raster representations before clipboard publication");
        File.WriteAllBytes(highFile,new byte[]{1,2,3});bool corrupt=false;
        try{CanvasClipboard.RetainPng(sixteen,folder);}catch(IOException){corrupt=true;}
        Check(corrupt,"Corrupt retained file is detected instead of advertising stale or truncated content");
        bool invalid=false;try{CanvasClipboard.BuildData(new byte[]{1,2,3});}catch(InvalidDataException){invalid=true;}Check(invalid,"Invalid capture fails before replacing clipboard data");
        var pasted=ClipboardReference.ReadData(data,4);var item=Json.Object(Json.Encode(pasted[0]));Check(Json.Str(item,"dataUrl")==ApiClient.DataUrl(png),"Copied native PNG can be read by the existing reference paste path without re-encoding");
        if(args.Contains("--windows"))ReadWindows(fileData,png);
    }catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
}
