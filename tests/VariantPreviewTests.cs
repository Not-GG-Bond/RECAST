using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using PSAICanvas;

// Pure local raster/storage tests. No host window, Photoshop or API calls.
class VariantPreviewTests {
    static int passes;
    static readonly Color Blue=Color.FromArgb(30,90,150),Red=Color.FromArgb(210,30,50);
    static void Check(bool value,string text){if(!value)throw new Exception(text);passes++;Console.WriteLine("PASS: "+text);}
    static Bitmap Solid(int width,int height,Color color){var bitmap=new Bitmap(width,height,PixelFormat.Format32bppArgb);using(var g=Graphics.FromImage(bitmap))g.Clear(color);return bitmap;}
    static byte[] Png(Bitmap bitmap){using(var stream=new MemoryStream()){bitmap.Save(stream,ImageFormat.Png);return stream.ToArray();}}
    static string Url(Bitmap bitmap){return "data:image/png;base64,"+Convert.ToBase64String(Png(bitmap));}
    static Bitmap Decode(string value){using(var stream=new MemoryStream(Convert.FromBase64String(value.Split(',')[1])))using(var image=new Bitmap(stream))return new Bitmap(image);}
    static bool Near(Color actual,Color expected,int tolerance=1){return Math.Abs(actual.R-expected.R)<=tolerance && Math.Abs(actual.G-expected.G)<=tolerance && Math.Abs(actual.B-expected.B)<=tolerance && actual.A==255;}
    static Dictionary<string,object> Meta(string basename,double[] frame,double[] bounds){return new Dictionary<string,object>{{"previewBaseFile",basename},{"previewBounds",frame},{"bounds",bounds}};}
    static Color At(Bitmap thumbnail,double x,double y,double[] frame){double scale=Math.Min(320/(frame[2]-frame[0]),200/(frame[3]-frame[1]));int px=(int)Math.Floor((320-(frame[2]-frame[0])*scale)/2+(x-frame[0])*scale),py=(int)Math.Floor((200-(frame[3]-frame[1])*scale)/2+(y-frame[1])*scale);return thumbnail.GetPixel(px,py);}
    static void Main(string[] args){try{Test(Path.GetFullPath(args[0]));Console.WriteLine(passes+" PASS, 0 FAIL");}catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
    static void Test(string parent){
        string folder=Path.Combine(parent,"preview-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        string largeBase;using(var original=Solid(2560,1600,Blue))largeBase=VariantPreview.SaveBackground(folder,"large",Url(original));
        Check(Path.GetFileName(largeBase)==largeBase && largeBase.EndsWith("-base.png") && File.Exists(Path.Combine(folder,".ai-fill-previews",largeBase)),"background is stored using a safe basename in the result-local preview directory");
        using(var background=new Bitmap(Path.Combine(folder,".ai-fill-previews",largeBase)))Check(background.Width==1280 && background.Height==800 && Near(background.GetPixel(640,400),Blue),"full document background is capped at 1280 pixels with aspect and source color retained");
        int files=Directory.GetFiles(folder,"*",SearchOption.AllDirectories).Length;
        foreach(string invalid in new[]{"","..","../escape","..\\escape","C:\\escape","/escape","bad:name","bad\0name","trailing."," spaces "}) {
            string saved;using(var image=Solid(16,16,Blue))saved=VariantPreview.SaveBackground(folder,invalid,Url(image));
            Check(saved=="" && Directory.GetFiles(folder,"*",SearchOption.AllDirectories).Length==files,"unsafe background batch identifier cannot create a file: "+invalid);
        }
        Check(!Directory.GetFiles(folder,"*.tmp",SearchOption.AllDirectories).Any(),"background save leaves no temporary files");

        double[] frame={0,0,160,100};string basename;using(var background=Solid(160,100,Blue))basename=VariantPreview.SaveBackground(folder,"complete",Url(background));
        string patch=Path.Combine(folder,"patch.png");
        using(var image=Solid(40,30,Red)){using(var g=Graphics.FromImage(image)){g.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;g.FillRectangle(Brushes.Transparent,10,10,20,10);}File.WriteAllBytes(patch,Png(image));}
        var meta=Meta(basename,frame,new double[]{60,40,100,70});
        byte[] beforePatch=File.ReadAllBytes(patch),beforeBase=File.ReadAllBytes(Path.Combine(folder,".ai-fill-previews",basename));string beforeMeta=Json.Encode(meta);
        using(var image=Decode(VariantPreview.Thumbnail(patch,meta))) {
            Check(image.Width==320 && image.Height==200,"full preview uses a bounded 320x200 PNG frame");
            Check(Near(At(image,20,20,frame),Blue) && Near(At(image,62,42,frame),Red) && Near(At(image,80,55,frame),Blue),"full background remains visible around a nonzero selection and through transparent patch pixels");
            Check(new[]{new Point(20,20),new Point(140,20),new Point(20,80),new Point(140,80),new Point(80,55)}.All(p=>Near(At(image,p.X,p.Y,frame),Blue,0)),"protected source core pixels keep their original RGB instead of checkerboard or generated colors");
        }
        Check(beforePatch.SequenceEqual(File.ReadAllBytes(patch)) && beforeBase.SequenceEqual(File.ReadAllBytes(Path.Combine(folder,".ai-fill-previews",basename))) && beforeMeta==Json.Encode(meta),"thumbnail rendering never edits the saved patch, background or metadata");
        var full=Json.Object(Json.Encode(VariantPreview.FullPreview(patch,meta)));
        using(var image=Decode(Json.Str(full,"image")))Check(image.Width==160 && image.Height==100 && Near(image.GetPixel(20,20),Blue) && Near(image.GetPixel(62,42),Red) && Near(image.GetPixel(80,55),Blue),"explicit full preview uses scene geometry and real image data, not an enlarged thumbnail");
        Check(beforePatch.SequenceEqual(File.ReadAllBytes(patch)) && beforeBase.SequenceEqual(File.ReadAllBytes(Path.Combine(folder,".ai-fill-previews",basename))) && beforeMeta==Json.Encode(meta),"full preview never changes the original result, sidecar or placement metadata");
        using(var image=Solid(40,30,Color.FromArgb(128,Red)))File.WriteAllBytes(patch,Png(image));
        Color blend=Color.FromArgb((Red.R*128+Blue.R*127+127)/255,(Red.G*128+Blue.G*127+127)/255,(Red.B*128+Blue.B*127+127)/255);
        using(var image=Decode(VariantPreview.Thumbnail(patch,meta)))Check(Near(At(image,80,55,frame),blend),"partial-alpha generated pixels composite over the original image rather than the preview checkerboard");

        using(var image=Solid(44,34,Red))File.WriteAllBytes(patch,Png(image));
        double[] offsetFrame={100,200,260,300};var offset=Meta(basename,offsetFrame,new double[]{100,200,260,300});offset["placementBounds"]=new double[]{158,238,202,272};
        using(var image=Decode(VariantPreview.Thumbnail(patch,offset)))Check(Near(At(image,159,250,offsetFrame),Red) && Near(At(image,154,250,offsetFrame),Blue) && Near(At(image,120,220,offsetFrame),Blue),"nonzero document frame and bleed use placementBounds before ordinary bounds without shifting protected source pixels");
        offset.Remove("placementBounds");offset["bounds"]=new double[]{160,240,200,270};
        using(var image=Decode(VariantPreview.Thumbnail(patch,offset)))Check(Near(At(image,180,255,offsetFrame),Red) && Near(At(image,120,220,offsetFrame),Blue),"legacy bounds mapping remains available when no placementBounds exists");
        double[] distantFrame={40000,50000,40160,50100};var distant=Meta(basename,distantFrame,new double[]{40060,50040,40100,50070});
        using(var image=Decode(VariantPreview.Thumbnail(patch,distant)))Check(Near(At(image,40080,50055,distantFrame),Red) && Near(At(image,40020,50020,distantFrame),Blue),"valid large-document coordinates stay independent of the small background raster dimensions");

        using(var image=Solid(4000,2500,Red)){using(var g=Graphics.FromImage(image))g.FillRectangle(Brushes.Gold,2000,0,2000,2500);File.WriteAllBytes(patch,Png(image));}
        double[] largeFrame={0,0,2560,1600};var large=Meta(largeBase,largeFrame,new double[]{640,400,1920,1200});
        using(var image=Decode(VariantPreview.Thumbnail(patch,large)))Check(Near(At(image,960,800,largeFrame),Red) && Near(At(image,1600,800,largeFrame),Color.Gold) && Near(At(image,320,200,largeFrame),Blue),"4K patch and reduced full-document background share original document coordinates during downsampling");
        full=Json.Object(Json.Encode(VariantPreview.FullPreview(patch,large)));
        using(var image=Decode(Json.Str(full,"image")))Check(image.Width==1600 && image.Height==1000 && Near(image.GetPixel(600,500),Red) && Near(image.GetPixel(1000,500),Color.Gold) && Near(image.GetPixel(200,125),Blue),"full scene is bounded to 1600px with placement and aspect intact");

        using(var image=Solid(40,30,Red))File.WriteAllBytes(patch,Png(image));
        string legacy=VariantPreview.Thumbnail(patch,new Dictionary<string,object>());
        foreach(string invalid in new[]{"../outside.png","..\\outside.png",Path.Combine(folder,"outside.png"),"C:\\outside.png","bad:name.png","."}) {
            var unsafeMeta=Meta(invalid,frame,new double[]{60,40,100,70});
            Check(VariantPreview.Thumbnail(patch,unsafeMeta)==legacy,"invalid background filename falls back to the same safe legacy preview: "+invalid);
        }
        foreach(object invalid in new object[]{null,new double[]{0,0,0,100},new double[]{10,0,0,100},new double[]{0,0,160},new double[]{0,0,double.NaN,100},new double[]{0,0,double.PositiveInfinity,100},"not bounds"}) {
            var malformed=Meta(basename,frame,new double[]{60,40,100,70});malformed["previewBounds"]=invalid;
            Check(VariantPreview.Thumbnail(patch,malformed)==legacy,"invalid background geometry safely degrades to the legacy patch preview");
        }
        foreach(object invalid in new object[]{null,new double[]{60,40,60,70},new double[]{60,40,100},new double[]{60,40,double.NegativeInfinity,70},new double[]{60,40,1000001,70}}) {
            var malformed=Meta(basename,frame,new double[]{60,40,100,70});malformed["placementBounds"]=invalid;
            Check(VariantPreview.Thumbnail(patch,malformed)==legacy,"invalid preferred placement cannot allocate an unbounded raster or hide behind otherwise valid ordinary bounds");
        }
        var missing=Meta("missing-base.png",frame,new double[]{60,40,100,70});Check(VariantPreview.Thumbnail(patch,missing)==legacy,"older or disconnected history without a background retains its legacy preview");
        File.WriteAllBytes(Path.Combine(folder,".ai-fill-previews",basename),new byte[]{1,2,3,4});Check(VariantPreview.Thumbnail(patch,meta)==legacy,"corrupt background cannot crash or suppress an otherwise valid generated patch preview");
        File.WriteAllBytes(patch,new byte[]{1,2,3});Check(VariantPreview.Thumbnail(patch,meta)=="","corrupt patch returns an empty safe preview");

        string wideBase;using(var image=Solid(500,100,Blue))wideBase=VariantPreview.SaveBackground(folder,"wide",Url(image));
        using(var image=Solid(50,50,Red))File.WriteAllBytes(patch,Png(image));
        using(var image=Decode(VariantPreview.Thumbnail(patch,Meta(wideBase,new double[]{0,0,500,100},new double[]{225,25,275,75})))) {
            Check(Near(image.GetPixel(50,100),Blue) && Near(image.GetPixel(160,100),Red) && image.GetPixel(50,10).ToArgb()==image.GetPixel(60,10).ToArgb() && !Near(image.GetPixel(50,10),Blue),"wide document is contained with uniform outer letterboxing instead of stretched or cropped");
        }
    }
}
