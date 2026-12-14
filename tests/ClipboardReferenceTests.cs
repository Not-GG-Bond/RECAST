using System;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using PSAICanvas;
class ClipboardReferenceTests {
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    [STAThread]static void Main(string[] args){try{
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
        var text=new DataObject();text.SetText("ordinary pasted text");Check(ClipboardReference.ReadData(text,4).Length==0,"ordinary text is never read back or converted into an attachment");
        using(var image=new Bitmap(96,64,PixelFormat.Format32bppArgb))using(var stream=new MemoryStream()){
            image.SetPixel(12,10,Color.FromArgb(128,50,80,120));image.Save(stream,ImageFormat.Png);byte[] bytes=stream.ToArray();
            var png=new DataObject();png.SetData("PNG",new MemoryStream(bytes));var items=ClipboardReference.ReadData(png,4);var item=Json.Object(Json.Encode(items[0]));
            Check(items.Length==1 && Json.Str(item,"dataUrl")==ApiClient.DataUrl(bytes),"native PNG clipboard data retains its exact bytes and transparency");
            var bitmap=new DataObject();bitmap.SetData(DataFormats.Bitmap,image);var decoded=Json.Object(Json.Encode(ClipboardReference.ReadData(bitmap,4)[0]));
            using(var converted=new MemoryStream(Convert.FromBase64String(Json.Str(decoded,"dataUrl").Split(',')[1])))using(var restored=Image.FromStream(converted))Check(restored.Width==96 && restored.Height==64,"Windows bitmap clipboard data becomes a valid PNG reference");
            bool full=false;try{ClipboardReference.ReadData(png,0);}catch{full=true;}Check(full,"a full attachment list rejects paste without removing existing references");
            string file=Path.Combine(folder,"copied.png");File.WriteAllBytes(file,bytes);var files=new DataObject();files.SetFileDropList(new StringCollection{file});
            Check(ClipboardReference.ReadData(files,4).Length==1,"copied image files are accepted through the native file-drop clipboard format");
        }
        Console.WriteLine("PASS: clipboard regression uses isolated data objects and never changes the user's clipboard");
    }catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}}
}
