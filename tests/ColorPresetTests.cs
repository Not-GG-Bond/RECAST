using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using PSAICanvas;
class ColorPresetTests {
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    static string State(){var code="var a=[];for(var i=0;i<app.documents.length;i++)a.push(app.documents[i].id);var d=app.documents.length?app.activeDocument:null;return {documents:a,active:d?d.id:0,layer:d?d.activeLayer.id:0,history:d?d.activeHistoryState.name:'',dialogs:String(app.displayDialogs)};";return Json.Encode(typeof(Photoshop).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code}));}
    static void Fixture(string file,int w,int h){using(var image=new Bitmap(w,h,PixelFormat.Format32bppArgb)){using(var g=Graphics.FromImage(image)){g.Clear(Color.Transparent);using(var brush=new SolidBrush(Color.FromArgb(128,180,100,70)))g.FillRectangle(brush,0,0,w/2,h);using(var brush=new SolidBrush(Color.FromArgb(255,210,80,65)))g.FillRectangle(brush,w/2,0,w/4,h);using(var brush=new SolidBrush(Color.FromArgb(255,70,140,190)))g.FillRectangle(brush,3*w/4,0,w/4,h);}using(var stream=new MemoryStream()){image.Save(stream,ImageFormat.Png);File.WriteAllBytes(file,PngColorProfile.AsSrgb(stream.ToArray()));}}}
    static void Run(string folder){Directory.CreateDirectory(folder);string state=State();
        Check(ColorPreset.Selected(new Dictionary<string,object>())=="none","existing profiles default to no color preset");
        foreach(string model in ModelCatalog.Presets.Select(p=>p.id)){var meta=new Dictionary<string,object>{{"colorPreset",ColorPreset.Id},{"imageModel",model}};Check(ColorPreset.Required(meta),"explicit preset is available for "+model);meta["colorPresetApplied"]=true;Check(!ColorPreset.Required(meta),"already processed result never requests a second application");}
        bool rejected=false;try{ColorPreset.Selected(new Dictionary<string,object>{{"colorPreset","unknown"}});}catch{rejected=true;}Check(rejected,"unknown preset is rejected");
        string file=Path.Combine(folder,"preset.png");Fixture(file,256,128);byte[] raw=File.ReadAllBytes(file);ColorPreset.ApplyFile(file);
        string original=Path.Combine(folder,".ai-fill-originals","preset.png");Check(File.ReadAllBytes(original).SequenceEqual(raw),"exact API PNG is retained as the durable source");
        byte[] first=File.ReadAllBytes(file);double difference=0;int changed=0;
        using(var a=new Bitmap(original))using(var b=new Bitmap(file)){Check(a.Size==b.Size,"native preset preserves dimensions");for(int y=0;y<a.Height;y++)for(int x=0;x<a.Width;x++){Color p=a.GetPixel(x,y),q=b.GetPixel(x,y);CheckAlpha(p.A==q.A);if(p.A>0){difference+=Math.Abs(p.R-q.R)+Math.Abs(p.G-q.G)+Math.Abs(p.B-q.B);changed++;}}}
        Check(changed>0 && difference/changed>1,"native Photoshop adjustments visibly apply the user preset");
        ColorPreset.ApplyFile(file);using(var a=new Bitmap(new MemoryStream(first)))using(var b=new Bitmap(file)){for(int y=0;y<a.Height;y++)for(int x=0;x<a.Width;x++)if(a.GetPixel(x,y)!=b.GetPixel(x,y))throw new Exception("Retry compounded the preset");}Check(true,"interrupted-save retry renders from the raw source without compounding");
        string large=Path.Combine(folder,"preset-4k.png");Fixture(large,4096,2160);ColorPreset.ApplyFile(large);using(var b=new Bitmap(large))Check(b.Width==4096 && b.Height==2160 && b.GetPixel(4,4).A==128,"4K native output retains size and fractional alpha");
        string invalid=Path.Combine(folder,"invalid.png");File.WriteAllText(invalid,"invalid png");rejected=false;try{ColorPreset.ApplyFile(invalid);}catch{rejected=true;}Check(rejected && File.ReadAllText(invalid)=="invalid png","render failure preserves the original result");
        Check(!Directory.GetFiles(folder,"*.preset-*.png").Any(),"temporary render files are removed after success and failure");
        Check(State()==state,"native processing restores user documents, active layer, history and dialog preferences");
    }
    static void CheckAlpha(bool value){if(!value)throw new Exception("Preset changed alpha");}
    static object RunPs(string code){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}catch(TargetInvocationException ex){throw ex.InnerException??ex;}}
    static object HostCall(FillBar host,string method,params object[] args){return typeof(FillBar).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(host,args);}
    static void HostBatch(string folder) {
        string profile=Path.Combine(folder,"host-profile"),old=Environment.GetEnvironmentVariable("PSAICANVAS_DATA_DIR");Directory.CreateDirectory(profile);Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",profile);
        int docId=Convert.ToInt32(RunPs("var previous=app.documents.length?app.activeDocument:null,d=app.documents.add(UnitValue(256,'px'),UnitValue(128,'px'),72,'AI Fill color preset TEST',NewDocumentMode.RGB,DocumentFill.WHITE,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1'),id=d.id;if(previous)app.activeDocument=previous;return id;"));
        try {using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var host=new FillBar(signal)) {
            HostCall(host,"LoadData");var results=(List<FillResult>)typeof(FillBar).GetField("results",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(host);
            for(int i=0;i<3;i++) {
                string name="host-preset-"+i+".png",file=Path.Combine(profile,"outputs",name);Fixture(file,256,128);
                var meta=new Dictionary<string,object>{{"docId",docId},{"docName","AI Fill color preset TEST"},{"docWidth",256},{"docHeight",128},{"bounds",new[]{0,0,256,128}},{"batchId","preset-batch"},{"variant",i+1},{"variantCount",3},{"colorPreset",ColorPreset.Id}};
                BatchLayer.SetCanvas(meta,file,i==0?null:results[0].Meta);results.Add(new FillResult{Id="preset-"+i,File=name,Meta=meta,Pending=true,Created=DateTime.Now.ToString("s")});
            }
            HostCall(host,"GalleryView",new object[]{null});
            for(int i=0;i<3;i++) {
                HostCall(host,"TryPlace",false,true);
                if(results[i].Pending)Console.WriteLine("PLACEMENT STATUS: "+typeof(FillBar).GetField("phase",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(host));
                Check(!results[i].Pending && Json.Bool(results[i].Meta,"colorPresetApplied"),"real host applies the preset before incrementally loading variant "+(i+1));
                Check(Convert.ToInt32(RunPs("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+docId+")return app.documents[i].layers.length;return 0;"))==2,"preset adds no outer adjustment layers to the generated document");
            }
            int layer=Convert.ToInt32(results[0].Meta["layerId"]);Check(results.All(r=>Convert.ToInt32(r.Meta["layerId"])==layer),"all preset variants share one result layer");
            string first=Path.Combine(profile,"outputs",results[0].File);byte[] rendered=File.ReadAllBytes(first);string[] allowed=results.Select(r=>Json.Str(r.Meta,"containerFile")).ToArray();
            Check(BatchLayer.Apply(first,results[0].Meta,layer,allowed,true)==layer && File.ReadAllBytes(first).SequenceEqual(rendered),"switching a processed variant preserves its pixels without reapplying the preset");
            Check(File.ReadAllText(Path.Combine(profile,"results.json")).Split(new[]{"\"colorPresetApplied\":true"},StringSplitOptions.None).Length==4,"all three processed states are persisted in the isolated host profile");
        }}finally {
            try{RunPs("var previous=app.documents.length?app.activeDocument.id:0;for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id==="+docId+")app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===previous)app.activeDocument=app.documents[i];return true;");}finally{Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",old);}
        }
    }
    [STAThread]static void Main(string[] args){try{string folder=Path.Combine(Path.GetFullPath(args[0]),Guid.NewGuid().ToString("N"));Console.WriteLine("ARTIFACTS: "+folder);Run(folder);HostBatch(folder);}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
}
