using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PSAICanvas;

class PropertiesBatchSafetyTests {
    static BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Set(FillBar bar,string name,object value){var field=typeof(FillBar).GetField(name,Fields);if(field!=null)field.SetValue(bar,value);else typeof(FillBar).GetProperty(name,Fields).SetValue(bar,value,null);}
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static Task<object> Request(FillBar bar,string path,Dictionary<string,object> data=null){return (Task<object>)typeof(FillBar).GetMethod("PropertiesRequest",Fields).Invoke(bar,new object[]{path,data??new Dictionary<string,object>{{"generation",true},{"panelRevision",PropertiesBridge.ExpectedPanelRuntime}}});}
    static object Wait(Task<object> task){var until=DateTime.UtcNow.AddSeconds(5);while(!task.IsCompleted && DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new Exception("UI dispatch timed out");return task.GetAwaiter().GetResult();}
    [STAThread]static void Main(string[] args){try{Run(Path.GetFullPath(args[0]));}catch(Exception ex){Console.WriteLine("FAIL: "+ex.Message);Environment.ExitCode=1;}}
    static void Run(string folder){
        Directory.CreateDirectory(folder);Environment.SetEnvironmentVariable("RECAST_DATA_DIR",folder);
        string source=Path.Combine(folder,"result.png");using(var image=new Bitmap(16,16))image.Save(source);
        string baseFile;
        using(var image=new Bitmap(160,100))using(var stream=new MemoryStream()){using(var g=Graphics.FromImage(image))g.Clear(Color.FromArgb(30,90,150));image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);baseFile=VariantPreview.SaveBackground(folder,"batch-preview","data:image/png;base64,"+Convert.ToBase64String(stream.ToArray()));}
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal))using(var job=new CancellationTokenSource()){
            var handle=bar.Handle; // Do not show, initialize, attach or read Photoshop.
            Set(bar,"initialized",true);Set(bar,"job",job);Set(bar,"currentBatchId","test-batch");Set(bar,"batchTotal",4);
            var context=new Dictionary<string,object>{{"docId",17},{"docName","fixture"},{"layerId",7},{"selectedCount",1},{"fileReference","result.png"},{"compID",-1}};
            Set(bar,"lastPropertiesContext",context);
            Set(bar,"results",new List<FillResult>{new FillResult{Id="one",File="result.png",OutputDirectory=folder,Created="2026-10-27T00:00:00",Selected=true,Instruction="local fixture",Meta=new Dictionary<string,object>{{"batchId","test-batch"},{"variant",1},{"variantCount",4},{"layerId",7},{"previewBaseFile",baseFile},{"previewBounds",new double[]{0,0,160,100}},{"bounds",new double[]{60,40,100,70}}}}});
            foreach(string stage in new[]{"capture","generate","compose","place"}){
                bool locked=stage=="capture" || stage=="place";Set(bar,"placing",stage=="place");
                Set(bar,"stage",stage);var view=Json.Object(Json.Encode(Wait(Request(bar,"/v1/view"))));
                Check(Json.Bool(view,"matched") && Json.Array(view,"items").Length==1 && Convert.ToInt32(view["total"])==4 && Json.Bool(view,"canSelect")==!locked,"actual native dispatcher retains bound layer and only locks real PS activity during "+stage);
                var item=Json.Object(Json.Encode(Json.Array(view,"items")[0]));string preview=Json.Str(item,"thumbnail");
                using(var stream=new MemoryStream(Convert.FromBase64String(preview.Split(',')[1])))using(var image=new Bitmap(stream))Check(image.Width==320 && image.Height==200 && image.GetPixel(40,40).ToArgb()==Color.FromArgb(30,90,150).ToArgb() && !File.Exists(Path.Combine(folder,"photoshop-operations.log")),"full saved background is composited locally without COM or live document access during "+stage);
                var actual=Json.Object(Json.Encode(Wait(Request(bar,"/v1/context"))));
                Check(locked?Json.Bool(actual,"contextPending"):LayerProperties.SameContext(context,actual),"native context remains layer-bound during network/CPU work and defers only capture/write during "+stage);
            }
            bool blocked=false;try{Wait(Request(bar,"/v1/select"));}catch(Exception){blocked=true;}
            Check(blocked && !File.Exists(Path.Combine(folder,"photoshop-operations.log")),"batch panel switching is rejected before any COM or live layer access");
            Set(bar,"placing",false);Set(bar,"stage","generate");Set(bar,"currentBatchId","other-empty-batch");
            var originalResults=(List<FillResult>)typeof(FillBar).GetField("results",Fields).GetValue(bar);
            var originalMeta=Json.Encode(originalResults[0].Meta);
            var oldView=Json.Object(Json.Encode(Wait(Request(bar,"/v1/view"))));
            Check(Json.Str(oldView,"batchId")=="test-batch" && Json.Bool(oldView,"canSelect"),"new empty batch cannot replace loaded old alternatives during actual host generation");
            foreach(string runtime in new[]{"paged-cards-0145","static-cards-0344"}){
                var cached=Json.Object(Json.Encode(Wait(Request(bar,"/v1/view",new Dictionary<string,object>{{"generation",true},{"panelRevision",runtime}}))));
                Check(Json.Str(cached,"batchId")=="test-batch" && !Json.Bool(cached,"canSelect") && Json.Str(cached,"hint").Contains("重新加载"),"cached "+runtime+" retains old alternatives but explicitly requires reload for generation-time clicks");
            }
            foreach(string flag in new[]{"capturingReference","placing"}){
                Set(bar,flag,true);Check(Json.Bool(Json.Object(Json.Encode(Wait(Request(bar,"/v1/context")))),"contextPending"),"actual "+flag+" lease defers even during network generation");Set(bar,flag,false);
            }
            using(var gate=new PhotoshopScriptGate())Check(Json.Bool(Json.Object(Json.Encode(Wait(Request(bar,"/v1/context")))),"contextPending"),"nested COM gate prevents context access during network generation");
            foreach(string terminal in new[]{"error","cancelled"}){
                Set(bar,"job",null);Set(bar,"stage",terminal);var after=Json.Object(Json.Encode(Wait(Request(bar,"/v1/view"))));
                Check(Json.Str(after,"batchId")=="test-batch" && Json.Bool(after,"canSelect"),"actual "+terminal+" cleanup restores loaded choices without a new batch fallback");
            }
            Check(Json.Encode(originalResults[0].Meta)==originalMeta,"host context/view and failure/cancel cleanup never mutate generation target or mask metadata");
            Set(bar,"job",null);
            var web=(Control)typeof(FillBar).GetField("web",Fields).GetValue(bar);web.Dispose();
            typeof(FillBar).GetMethod("Post",Fields).Invoke(bar,new object[]{new{status="late completion"}});
            Check((bool)typeof(FillBar).GetField("closing",Fields).GetValue(bar),"late message to a real disposed WebView retires its host without a framework dialog");
        }
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
            var handle=bar.Handle;
            var queued=Request(bar,"/v1/context");
            bar.Dispose();
            Check(queued.IsFaulted,"disposing the host completes queued panel requests before the UI loop ends");
            Application.DoEvents();
            Check(!File.Exists(Path.Combine(folder,"photoshop-operations.log")),"a panel request queued before shutdown cannot execute Photoshop afterward");
            var late=Request(bar,"/v1/context");
            Check(late.IsFaulted,"panel requests after host disposal fail immediately instead of hanging");
        }
    }
}
