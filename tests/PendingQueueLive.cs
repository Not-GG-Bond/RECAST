using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using PSAICanvas;

// Invoked by verify_inactive_return_mcp.py: only its owned A/B can be written.
// The FillBar is never shown/initialized; all state is in an isolated profile.
class PendingQueueLive {
    const BindingFlags F=BindingFlags.NonPublic|BindingFlags.Instance;
    static readonly Dictionary<string,object> report=new Dictionary<string,object>();
    static object Get(FillBar bar,string name){return typeof(FillBar).GetField(name,F).GetValue(bar);}
    static object Ps(string code){try{return typeof(Photoshop).GetMethod("Run",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{code});}catch(TargetInvocationException ex){throw ex.InnerException??ex;}}
    static void Poll(FillBar bar){
        typeof(FillBar).GetMethod("TryPlace",F).Invoke(bar,new object[]{false,true});
        var end=DateTime.UtcNow.AddSeconds(15);
        while((bool)Get(bar,"placing") && DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(10);}
        if((bool)Get(bar,"placing"))throw new Exception("Placement did not settle in 15 seconds; no retry.");
    }
    [STAThread]static void Main(string[] args){
        var input=Json.Object(File.ReadAllText(args[0]));
        string folder=Json.Str(input,"folder"),profile=Path.Combine(folder,"isolated-profile");
        Directory.CreateDirectory(Path.Combine(profile,"outputs"));
        Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",profile);
        Environment.SetEnvironmentVariable("PSAIFILL_STARTUP_MODE","bridge");
        try{
            var a=(Dictionary<string,object>)input["a"];var b=(Dictionary<string,object>)input["b"];
            int aId=Convert.ToInt32(a["document_id"]),bId=Convert.ToInt32(b["document_id"]);
            string aName=Json.Str(a,"expected_name"),bName=Json.Str(b,"expected_name");
            Func<string> working=()=>Json.Encode(Ps("var d=app.activeDocument;if(d.id!=="+bId+" || d.name!=="+Json.Encode(bName)+")throw Error('Expected owned B');var r=new ActionReference();r.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));return {id:d.id,layer:d.activeLayer.id,history:executeActionGet(r).getInteger(stringIDToTypeID('ID')),layers:d.layers.length,saved:d.saved};"));
            var meta=new Dictionary<string,object>{{"docId",aId},{"docName",aName},{"docWidth",96},{"docHeight",64},{"bounds",new[]{16,12,48,36}},{"sourceLayerId",1},{"variant",1},{"variantCount",1}};
            string good=Path.Combine(profile,"outputs","good.png");
            using(var image=new Bitmap(32,24)){using(var g=Graphics.FromImage(image))g.Clear(Color.FromArgb(255,230,40,70));image.Save(good,ImageFormat.Png);}
            var broken=new FillResult{Id="missing-first",File="missing.png",Pending=true,Meta=new Dictionary<string,object>(meta),Created=DateTime.Now.ToString("s")};
            broken.Meta["colorPreset"]=ColorPreset.Id;
            var valid=new FillResult{Id="valid-second",File="good.png",Pending=true,Meta=new Dictionary<string,object>(meta),Created=DateTime.Now.ToString("s")};
            var list=new List<FillResult>{broken,valid};string before=working();
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
                typeof(FillBar).GetField("results",F).SetValue(bar,list);
                var polls=new List<object>();
                for(int i=0;i<3 && valid.Pending;i++){Poll(bar);polls.Add(new{attempt=i+1,missingPending=broken.Pending,validPending=valid.Pending,status=Get(bar,"phase")});}
                report["polls"]=polls;report["brokenRemainsPending"]=broken.Pending;report["validLoaded"]=!valid.Pending && valid.Meta.ContainsKey("layerId");
                report["hasWindowHandle"]=bar.IsHandleCreated;report["workingBefore"]=before;report["workingAfter"]=working();
                report["workingUnchanged"]=before==working();
                if(valid.Pending)throw new Exception("A missing first result blocks a later valid result across three actual host polls.");
                if(!broken.Pending || before!=working() || bar.IsHandleCreated)throw new Exception("Queue safety check failed.");
                Console.WriteLine("PASS: later valid result loads through actual TryPlace while missing result remains recoverable and B is unchanged.");
            }
        }catch(Exception ex){report["error"]=ex.ToString();Environment.ExitCode=1;Console.WriteLine("FAIL: "+ex.Message);}
        finally{File.WriteAllText(Path.Combine(folder,"production-report.json"),Json.Encode(report));}
    }
}
