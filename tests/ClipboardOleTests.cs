using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Forms;
using PSAICanvas;

// Ask the actual OLE data object for native media without publishing anything
// to the shared Windows clipboard. This catches managed-only representations.
class ClipboardOleTests {
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr handle);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    static STGMEDIUM Medium(DataObject data,string name,TYMED type){
        var format=new FORMATETC{cfFormat=unchecked((short)DataFormats.GetFormat(name).Id),dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=type};
        var native=(System.Runtime.InteropServices.ComTypes.IDataObject)data;
        Check(native.QueryGetData(ref format)==0,"OLE advertises "+name+" as "+type);
        STGMEDIUM medium;native.GetData(ref format,out medium);
        Check(medium.tymed==type && medium.unionmember!=IntPtr.Zero,"OLE renders a native "+name+" medium");
        return medium;
    }
    static byte[] Bytes(DataObject data,string name){
        var medium=Medium(data,name,TYMED.TYMED_HGLOBAL);
        try{
            var pointer=GlobalLock(medium.unionmember);if(pointer==IntPtr.Zero)throw new Exception("Cannot lock "+name);
            try{var bytes=new byte[checked((int)GlobalSize(medium.unionmember).ToUInt64())];Marshal.Copy(pointer,bytes,0,bytes.Length);return bytes;}
            finally{GlobalUnlock(medium.unionmember);}
        }finally{ReleaseStgMedium(ref medium);}
    }
    [STAThread] static void Main(string[] args){try{
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
        byte[] png;const int width=7,height=5;
        using(var bitmap=new Bitmap(width,height,PixelFormat.Format32bppArgb))using(var output=new MemoryStream()){
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)bitmap.SetPixel(x,y,Color.FromArgb((x+y)%3==0?0:(x+y)%3==1?128:255,11+x*23,17+y*37,31+x*7+y*11));
            bitmap.Save(output,ImageFormat.Png);png=output.ToArray();
        }
        string file=CanvasClipboard.RetainPng(png,folder);var data=CanvasClipboard.BuildData(png,file);
        try{
            foreach(string name in new[]{"PNG","image/png"})Check(Bytes(data,name).Take(png.Length).SequenceEqual(png),"Native "+name+" contains exact PNG bytes without an OLE serialization wrapper");
            var dib=Bytes(data,DataFormats.Dib);var v5=Bytes(data,DataFormats.GetFormat(17).Name);
            Check(BitConverter.ToInt32(dib,0)==40 && BitConverter.ToInt32(dib,16)==3 && BitConverter.ToInt32(v5,0)==124 && BitConverter.ToInt32(v5,16)==0,"Native DIB headers are actual BI_BITFIELDS / BI_RGB data");
            Check(BitConverter.ToInt32(dib,8)==-height && BitConverter.ToInt32(v5,8)==-height,"Both native rasters declare their top-down row orientation");
            Check(dib.Skip(52).Take(width*height*4).SequenceEqual(v5.Skip(124).Take(width*height*4)),"Every native BGRA pixel agrees between CF_DIB and CF_DIBV5");
            using(var input=new MemoryStream(png))using(var image=new Bitmap(input)){
                for(int y=0;y<height;y++)for(int x=0;x<width;x++){
                    int offset=124+(y*width+x)*4;var expected=image.GetPixel(x,y);
                    if(v5[offset]!=expected.B || v5[offset+1]!=expected.G || v5[offset+2]!=expected.R || v5[offset+3]!=expected.A)throw new Exception("Native BGRA mismatch at "+x+","+y);
                }
            }
            Check(true,"Native pixel layout retains all decoded RGB and transparent / semitransparent alpha samples");
            byte[] drop=Bytes(data,DataFormats.FileDrop);int start=BitConverter.ToInt32(drop,0);
            File.WriteAllBytes(Path.Combine(folder,"native-filedrop.bin"),drop);
            Console.WriteLine("DROPFILES: bytes="+drop.Length+", offset="+start+", wide="+BitConverter.ToInt32(drop,16)+", tail="+BitConverter.ToString(drop.Skip(Math.Max(0,drop.Length-8)).ToArray()));
            Check(start==20 && BitConverter.ToInt32(drop,16)!=0 && drop.Skip(drop.Length-4).All(b=>b==0),"Native CF_HDROP has a Unicode DROPFILES header and a double-terminated path list");
            string path=Encoding.Unicode.GetString(drop,start,drop.Length-start).TrimEnd('\0');
            Check(path==file && File.ReadAllBytes(path).SequenceEqual(png),"OLE file paste resolves to the same persistent original PNG");
            Check(BitConverter.ToInt32(Bytes(data,"Preferred DropEffect"),0)==1,"Native file drop effect is COPY");
            var medium=Medium(data,DataFormats.Bitmap,TYMED.TYMED_GDI);
            try{using(var image=Image.FromHbitmap(medium.unionmember))Check(image.Width==width && image.Height==height && image.GetPixel(6,2).R==149,"Native CF_BITMAP has correct dimensions, orientation and opaque RGB");}
            finally{ReleaseStgMedium(ref medium);}
            File.WriteAllBytes(Path.Combine(folder,"native-dib.bin"),dib);File.WriteAllBytes(Path.Combine(folder,"native-dibv5.bin"),v5);
            Console.WriteLine("No system clipboard or Photoshop access was performed.");
        }finally{var bitmap=data.GetData(DataFormats.Bitmap,false) as Image;if(bitmap!=null)bitmap.Dispose();}
    }catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
}
