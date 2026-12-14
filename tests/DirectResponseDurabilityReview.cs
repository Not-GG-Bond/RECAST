using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;
// Only UI notifications are replaced. Actual DeliverGenerated, ProcessImages
// and GenerationBatch execute, without Main, window handles, PS or a provider.
static class DurabilityUiBoundary { internal static Action<object> Post; }
class DirectResponseDurabilityReview {
 static readonly BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static void Set(object o,string n,object v){o.GetType().GetField(n,F).SetValue(o,v);}
 [STAThread]static void Main(string[] args){try{Run(args[0]).GetAwaiter().GetResult();}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
 static async Task Run(string folder){
  SynchronizationContext.SetSynchronizationContext(null);Directory.CreateDirectory(folder);
  var bar=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));GC.SuppressFinalize(bar);
  var progress=new GenerationProgress();progress.Start(1);
  Set(bar,"folder",folder);Set(bar,"results",new List<FillResult>());Set(bar,"normalizers",new Dictionary<string,TaskCompletionSource<ProcessedImages>>());Set(bar,"generationProgress",progress);
  string image="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aZ1cAAAAASUVORK5CYII=";
  var delivery=new Dictionary<string,object>{{"index",1},{"count",1},{"plan",Json.Encode(new GenerationPlan{width=1,height=1})},{"meta",new Dictionary<string,object>()},{"settings",new Dictionary<string,object>{{"generationChannel","api"}}},{"batchId",Guid.NewGuid().ToString("N")},{"output",Path.Combine(folder,"outputs")},{"fullImage",true}};
  bool reachedCompose=false,cancelled=false;
  using(var stop=new CancellationTokenSource()){
   DurabilityUiBoundary.Post=o=>{var d=Json.Object(Json.Encode(o));if(d.ContainsKey("normalizeId")){reachedCompose=true;stop.Cancel();}};
   try{await (Task)typeof(FillBar).GetMethod("DeliverGenerated",F).Invoke(bar,new object[]{1,new[]{image},stop.Token,delivery});}catch(OperationCanceledException){cancelled=true;}
  }
  var imageFiles=Directory.GetFiles(folder,"*",SearchOption.AllDirectories).Where(p=>new[]{".png",".jpg",".webp",".image"}.Contains(Path.GetExtension(p))).ToArray();
  if(!reachedCompose||!cancelled||imageFiles.Length!=0)throw new Exception("Review assumptions did not reproduce");
  Console.WriteLine("CONFIRMED actual DeliverGenerated: returned API image reaches compose; cancellation leaves no saved raw or usable result");
  int returned=0,consumed=0;
  using(var stop=new CancellationTokenSource()){
   try{await GenerationBatch.Run<string[]>(2,(i,t)=>{Interlocked.Increment(ref returned);return Task.FromResult(new[]{image});},(i,v,t)=>{consumed++;stop.Cancel();return Task.FromResult(0);},stop.Token);}catch(OperationCanceledException){}
  }
  if(returned!=2||consumed!=1)throw new Exception("Queue review assumptions did not reproduce");
  Console.WriteLine("CONFIRMED actual GenerationBatch: two successful API responses, Stop after first consumer leaves second response without delivery/persistence");
  Console.WriteLine("BOUNDARY: no real provider, PS, clipboard, window or production profile used; cancellation behavior itself remains required");
 }
}
