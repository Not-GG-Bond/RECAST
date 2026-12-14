using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using PSAICanvas;

class MoveRepairMaskTests {
    static int checks;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);checks++;}
    static void Main(string[] args){try{Run(args[0],args[1]);}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
    static byte[] Dpi(byte[] bytes,float dpi){using(var input=new MemoryStream(bytes))using(var b=new Bitmap(input))using(var output=new MemoryStream()){b.SetResolution(dpi,dpi);b.Save(output,ImageFormat.Png);return output.ToArray();}}
    static void Run(string output,string saved){
        Directory.CreateDirectory(output);const int w=80,h=50;
        var gray=new byte[w*h*4];for(int i=3;i<gray.Length;i+=4)gray[i]=255;
        foreach(int left in new[]{8,50})for(int y=12;y<28;y++)for(int x=left;x<left+16;x++){
            int i=(y*w+x)*4;gray[i]=gray[i+1]=gray[i+2]=(byte)(x==left?128:255);
        }
        foreach(int left in new[]{8,50})for(int y=18;y<21;y++)for(int x=left+6;x<left+9;x++){
            int i=(y*w+x)*4;gray[i]=gray[i+1]=gray[i+2]=0;
        }
        var raw=new byte[gray.Length];for(int i=0;i<raw.Length;i+=4){raw[i]=90;raw[i+1]=110;raw[i+2]=130;raw[i+3]=255;}
        var fixtures=new List<object>();
        foreach(float dpi in new[]{72f,96f,300f}){
            string mask=ApiClient.DataUrl(Dpi(MoveRepairPixels.Png(gray,w,h),dpi));
            var work=new MoveRepairWork{requestId="mask-test",afterImage=ApiClient.DataUrl(MoveRepairPixels.Png(raw,w,h)),mask=mask,target=new Dictionary<string,object>{{"docId",17},{"sourceLayerId",9},{"bounds",new[]{0,0,w,h}}}};
            var capture=MoveRepairGeneration.Capture(work);var converted=new MoveRepairPixels(MoveRepairGeneration.Decode(Json.Str(capture,"mask")));
            Check(converted.Width==w&&converted.Height==h,dpi+" DPI conversion keeps the document grid");
            Check(Enumerable.Range(0,w*h).All(i=>converted.Bytes[i*4+3]==255-gray[i*4]),dpi+" DPI gray coverage becomes inverse alpha exactly, including gray edge and holes");
            Check(work.mask==mask&&Json.Str(capture,"image")==work.afterImage,dpi+" DPI capture does not mutate frozen work or after image");
            fixtures.Add(Fixture("synthetic-"+dpi,capture,mask));
        }
        var original=File.ReadAllText(Path.Combine(saved,"work.json"));var actual=Json.Serializer().Deserialize<MoveRepairWork>(original);
        var actualCapture=MoveRepairGeneration.Capture(actual);var coverage=new MoveRepairPixels(MoveRepairGeneration.Decode(actual.mask));var alpha=new MoveRepairPixels(MoveRepairGeneration.Decode(Json.Str(actualCapture,"mask")));
        Check(Enumerable.Range(0,coverage.Width*coverage.Height).All(i=>alpha.Bytes[i*4+3]==255-coverage.Bytes[i*4]),"actual failed 180 capture converts every coverage pixel without double inversion");
        Check(Enumerable.Range(0,alpha.Width*alpha.Height).Count(i=>alpha.Bytes[i*4+3]<255)==60414,"actual failed selection exposes exactly 60414 editable pixels");
        Check(File.ReadAllText(Path.Combine(saved,"work.json"))==original&&actual.mask==Json.Str(Json.Object(original),"mask"),"actual session work and source mask remain unchanged");
        fixtures.Add(Fixture("actual-180",actualCapture,actual.mask));
        File.WriteAllText(Path.Combine(output,"fixtures.json"),Json.Encode(fixtures));
        Console.WriteLine("CHECKS: "+checks);
    }
    static object Fixture(string name,Dictionary<string,object> capture,string coverage){
        var image=new MoveRepairPixels(MoveRepairGeneration.Decode(Json.Str(capture,"image")));
        var plan=GenerationPlan.Create(new Dictionary<string,object>{{"imageModel",ModelCatalog.DefaultModel},{"imageProtocol","gemini"},{"geminiExtra","{}"}},image.Width,image.Height);
        plan.ConfigureCapturedSelection((Dictionary<string,object>)capture["meta"]);plan.material=true;
        return new{name=name,capture=capture,coverage=coverage,plan=plan};
    }
}
