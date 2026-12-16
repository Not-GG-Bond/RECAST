using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;
static class DurabilityUiBoundary { internal static Action<object> Post; }
class ApiResponseJournalTests {
 static readonly BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
 static readonly string Image="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aZ1cAAAAASUVORK5CYII=";
 static int count;
 static void Check(bool b,string m){if(!b)throw new Exception("FAIL "+m);Console.WriteLine("PASS "+(++count)+" "+m);}
 static void Set(object o,string n,object v){o.GetType().GetField(n,F).SetValue(o,v);}
 static object Call(object o,string n,params object[] a){try{return o.GetType().GetMethod(n,F).Invoke(o,a);}catch(TargetInvocationException e){throw e.InnerException;}}
 static Dictionary<string,object>[] Deliveries(string output,string scene,string request,int n){string batch=Guid.NewGuid().ToString("N");return Enumerable.Range(1,n).Select(i=>new Dictionary<string,object>{{"index",i},{"count",n},{"plan",Json.Encode(new GenerationPlan{width=1,height=1})},{"meta",new Dictionary<string,object>{{"creationId",scene},{"creationRequestId",request},{"docId",71},{"photoshopSession","test-ps-session"},{"pixelWidth",1},{"pixelHeight",1},{"bounds",new[]{0,0,1,1}}}},{"settings",new Dictionary<string,object>{{"generationChannel","api"},{"imageModel","test-model"},{"colorPreset","none"},{"apiKey","SECRET-MUST-NOT-PERSIST"},{"nested",new Dictionary<string,object>{{"password","SECRET-NESTED"}}},{"baseUrl","SECRET-ENDPOINT"}}},{"batchId",batch},{"reference",Image},{"mask",Image},{"output",output},{"fullImage",true}}).ToArray();}
 [STAThread]static void Main(string[] args){try{Run(args[0]).GetAwaiter().GetResult();Console.WriteLine("RESULT "+count+" PASS / 0 FAIL");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
 static async Task Run(string profile){
  SynchronizationContext.SetSynchronizationContext(null);Directory.CreateDirectory(profile);string output=Path.Combine(profile,"outputs");Directory.CreateDirectory(output);
  string scene="scene",request=Guid.NewGuid().ToString("N");var deliveries=Deliveries(output,scene,request,2);var store=new ApiResponseJournal(profile);var b=store.Prepare(deliveries);
  bool damaged;
  var mixed=ProfileData.ReadHistory("[null,{\"Id\":\"ok\",\"File\":\"ok.png\",\"Pending\":true,\"Meta\":{\"docId\":71}},{}]",out damaged);
  Check(damaged && mixed.Count==1 && mixed[0].Id=="ok" && !mixed[0].Pending,"keep valid rows and prevent replay after mixed corrupt history");
  var partlyDamaged=ProfileData.ReadHistory("[{\"Id\":\"half\",\"File\":\"half.png\",\"Pending\":true,\"Meta\":{\"docId\":71,\"docName\":\"one\",\"docWidth\":512}},{\"Id\":\"valid\",\"File\":\"ok.png\",\"Pending\":true,\"Meta\":{\"docId\":71,\"docName\":\"one\"}}]",out damaged);
  Check(damaged && partlyDamaged.Count==2 && PendingPlacement.Detached(partlyDamaged[0]) && partlyDamaged[1].Pending,"only the incomplete target is isolated in primary history");
  ReferenceInput.ValidateMentions("主图1 配图2 图层3 底图4 效果图5",new ReferenceInput[0]);
  foreach(var mention in new[]{"参考图1","图2","＠图3","@参考图4","请按参考图2修改","使用图2的构图","请把图9换成图2"}){
    bool blocked=false;try{ReferenceInput.ValidateMentions(mention,new ReferenceInput[0]);}catch(Exception){blocked=true;}
    Check(blocked,"reject missing standalone or explicit reference: "+mention);
  }
  string endpoint=Environment.GetEnvironmentVariable("RECAST_RECOVERY_TEST");
  if(!String.IsNullOrEmpty(endpoint))using(var client=new ApiClient()){
    var download=store.Prepare(Deliveries(output,"download",Guid.NewGuid().ToString("N"),1));
    var config=new Dictionary<string,object>{{"baseUrl",endpoint},{"imageModel","image-test"},{"imageProtocol","openai"},{"extra","{}"}};
    bool failed=false;
    try{await store.Request(download,1,()=>client.Generate(config,"local-only","offline",new[]{Image},"2K",CancellationToken.None,Image,null,null,null,url=>store.RememberDownload(download,1,url)));}
    catch(System.Net.Http.HttpRequestException){failed=true;}
    var ticket=Path.Combine(profile,"api-responses",download.batchId+"-1.download");
    Check(failed && store.Downloads(download).SequenceEqual(new[]{1}) && !File.ReadAllText(ticket).Contains("fixture-only"),"503 retains an encrypted download ticket");
    var restart=new ApiResponseJournal(profile);await restart.ResumeDownload(restart.Load(download.batchId),1,client,CancellationToken.None);
    Check(!File.Exists(ticket) && restart.Received(download).SequenceEqual(new[]{1}),"explicit retry after restart commits original and clears ticket");
  }
  string manifest=File.ReadAllText(Path.Combine(profile,"api-responses",b.batchId+".json"));Check(!manifest.Contains("SECRET") && !manifest.Contains("baseUrl") && !manifest.Contains("apiKey"),"journal persists only whitelisted model/preset, never full settings or secrets");
  Check(Directory.GetFiles(Path.Combine(output,".recast-api-responses",b.batchId)).Length==2,"reference and mask stored once per batch, not per variant");
  bool duplicate=false;try{store.Prepare(deliveries);}catch(IOException){duplicate=true;}Check(duplicate,"duplicate batch cannot overwrite original snapshots");
  int sends=0,consumes=0;using(var stop=new CancellationTokenSource()){
   try{await GenerationBatch.Run<string[]>(2,(slot,t)=>store.Request(b,slot,()=>{Interlocked.Increment(ref sends);return Task.FromResult(new[]{Image});}),(slot,images,t)=>{consumes++;stop.Cancel();return Task.FromResult(0);},stop.Token);}catch(OperationCanceledException){}
  }
  Check(sends==2 && consumes==1 && store.Received(b).SequenceEqual(new[]{1,2}),"actual batch Stop preserves both completed responses before discarded consumer");
  Check(store.Image(b,1)==Image && store.Image(b,2)==Image,"raw model PNG bytes are exact and slots remain distinct");
  var reloaded=new ApiResponseJournal(profile);b=reloaded.Load(b.batchId);Check(reloaded.Delivery(b,2)["reference"].Equals(Image),"new store restores original shared capture without settings/PS/provider");
  var recovery=new CreationRecovery(scene,request,2);recovery.Api(b,reloaded);var status=Json.Object(Json.Encode(recovery.View()));Check(Json.Bool(status,"queryable")&&!Json.Bool(status,"complete")&&Json.Str(status,"localResponseCount")=="2","creation status exposes local composition recovery without claiming remote completion");
  Environment.SetEnvironmentVariable("RECAST_DATA_DIR",profile);Environment.SetEnvironmentVariable("RECAST_STARTUP_MODE","bridge");
  var bar=new FillBar(new EventWaitHandle(false,EventResetMode.AutoReset),0);Call(bar,"LoadData");SynchronizationContext.SetSynchronizationContext(null);var results=new List<FillResult>();var normalizers=new Dictionary<string,TaskCompletionSource<ProcessedImages>>();
  Set(bar,"folder",profile);Set(bar,"results",results);Set(bar,"normalizers",normalizers);
  int composeCalls=0;using(var stop=new CancellationTokenSource()){
   DurabilityUiBoundary.Post=o=>{var d=Json.Object(Json.Encode(o));if(d.ContainsKey("normalizeId")){composeCalls++;stop.Cancel();}};
   bool cancelled=false;try{await (Task)Call(bar,"RecoverApiResponses",reloaded,b,stop.Token,new List<string>());}catch(OperationCanceledException){cancelled=true;}
   Check(cancelled && results.Count==0 && reloaded.Received(b).Length==2,"actual host cancellation at real compose leaves both raw receipts recoverable");
  }
  DurabilityUiBoundary.Post=o=>{var d=Json.Object(Json.Encode(o));if(d.ContainsKey("normalizeId")){composeCalls++;normalizers[Json.Str(d,"normalizeId")].SetResult(new ProcessedImages{Images=new[]{Image},Width=1,Height=1,EffectiveWidth=1,EffectiveHeight=1,Corrections=new object[0]});}};
  var errors=new List<string>();await (Task)Call(bar,"RecoverApiResponses",reloaded,b,CancellationToken.None,errors);
  if(errors.Count>0)Console.WriteLine("COMPOSE ERRORS "+string.Join(" | ",errors));
  Check(errors.Count==0 && results.Count==2 && results.All(r=>File.Exists(ResultStorage.PathFor(output,r))),"actual DeliverGenerated saves both original slots after recompose");
  Check(results.Select(r=>Json.Str(r.Meta,"variant")).OrderBy(x=>x).SequenceEqual(new[]{"1","2"})&&results.All(r=>Json.Str(r.Meta,"creationRequestId")==request&&Json.Str(r.Meta,"docId")=="71"),"recovery preserves original request, target and variant indices");
  var view=store.View(b,results.Select(r=>b.batchId+":"+Json.Str(r.Meta,"variant")).ToArray());Check(Json.Str(view,"recoverable")=="0"&&Json.Str(view,"saved")=="2","shared list/recovery view reports no remaining local composition after usable finals");
  int previous=composeCalls;await (Task)Call(bar,"RecoverApiResponses",reloaded,b,CancellationToken.None,new List<string>());Check(results.Count==2&&composeCalls==previous&&sends==2,"repeated recovery does not regenerate, recompose saved slots or duplicate results");
  var final=Json.Object(Json.Encode(Call(bar,"CreationRequestStatus",scene,request,2)));Check(Json.Bool(final,"complete"),"actual creation settlement completes only when both usable result files exist");
  string raw=Path.Combine(output,".recast-api-responses",b.batchId,"slot-1.image");byte[] before=File.ReadAllBytes(raw);File.WriteAllBytes(raw,new byte[]{1,2});bool corrupt=false;try{store.Image(b,1);}catch(IOException){corrupt=true;}Check(corrupt,"raw hash mismatch prevents unsafe composition");File.WriteAllBytes(raw,before);
  string mask=Path.Combine(output,".recast-api-responses",b.batchId,"mask.txt");File.WriteAllText(mask,"changed");bool wrongMask=false;try{store.Delivery(b,1);}catch(IOException){wrongMask=true;}Check(wrongMask,"changed original mask is rejected rather than silently applied");
  errors.Clear();previous=composeCalls;await (Task)Call(bar,"RecoverApiResponses",store,b,CancellationToken.None,errors);Check(errors.Count==0 && composeCalls==previous,"usable final results do not depend on damaged old raw/input receipts");
  var sibling=store.Prepare(Deliveries(output,"siblings",Guid.NewGuid().ToString("N"),2));store.Receive(sibling,1,new[]{Image});store.Receive(sibling,2,new[]{Image});
  int attempted=0;DurabilityUiBoundary.Post=o=>{var d=Json.Object(Json.Encode(o));if(d.ContainsKey("normalizeId")){attempted++;var waiter=normalizers[Json.Str(d,"normalizeId")];if(attempted==1)waiter.SetException(new IOException("injected slot-1 compose failure"));else waiter.SetResult(new ProcessedImages{Images=new[]{Image},Width=1,Height=1,EffectiveWidth=1,EffectiveHeight=1,Corrections=new object[0]});}};
  errors.Clear();await (Task)Call(bar,"RecoverApiResponses",store,sibling,CancellationToken.None,errors);
  Check(errors.Count==1 && attempted==2 && results.Any(r=>Json.Str(r.Meta,"batchId")==sibling.batchId && Json.Str(r.Meta,"variant")=="2"),"a failed slot does not prevent the original second slot being saved");
  DurabilityUiBoundary.Post=o=>{var d=Json.Object(Json.Encode(o));if(d.ContainsKey("normalizeId")){attempted++;normalizers[Json.Str(d,"normalizeId")].SetResult(new ProcessedImages{Images=new[]{Image},Width=1,Height=1,EffectiveWidth=1,EffectiveHeight=1,Corrections=new object[0]});}};
  errors.Clear();await (Task)Call(bar,"RecoverApiResponses",store,sibling,CancellationToken.None,errors);
  Check(errors.Count==0 && attempted==3 && results.Count(r=>Json.Str(r.Meta,"batchId")==sibling.batchId)==2 && sends==2,"retry composes only the failed slot, retains its sibling and never calls a provider");
  var interrupted=store.Prepare(Deliveries(output,"interrupted",Guid.NewGuid().ToString("N"),2));store.Receive(interrupted,1,new[]{Image});store.Receive(interrupted,2,new[]{Image});
  var partial=store.Prepare(Deliveries(output,"partial",Guid.NewGuid().ToString("N"),2));store.Receive(partial,2,new[]{Image});view=store.View(partial,new[]{partial.batchId+":2",partial.batchId+":2",partial.batchId+":3",b.batchId+":1"});Check(Json.Str(view,"saved")=="1"&&Json.Str(view,"received")=="1"&&Json.Str(view,"recoverable")=="0"&&Json.Str(view,"count")=="2","saved local subset is not a complete batch and unrelated/duplicate slots do not inflate progress");
  var partialData=new Dictionary<string,object>{{"sceneId","partial"},{"requestId",Json.Str(CodexRpc.GetObject(partial.deliveries[0],"meta"),"creationRequestId")},{"expectedCount",2}};
  var partialStatus=Json.Object(Json.Encode(await (Task<object>)Call(bar,"CreationAction","recover",partialData)));
  Check(!Json.Bool(partialStatus,"complete")&&Json.Str(partialStatus,"savedCount")=="1"&&results.Any(r=>Json.Str(r.Meta,"batchId")==partial.batchId&&Json.Str(r.Meta,"variant")=="2"),"actual creation recover command restores the original second slot but leaves the missing response unresolved");
  store.Receive(partial,1,new[]{Image});partialStatus=Json.Object(Json.Encode(await (Task<object>)Call(bar,"CreationAction","recover",partialData)));
  Check(Json.Bool(partialStatus,"complete")&&Json.Str(partialStatus,"savedCount")=="2"&&sends==2,"actual creation recovery settles only both usable original slots, without provider calls");
  using(var stop=new CancellationTokenSource()){
   int steps=0;DurabilityUiBoundary.Post=o=>{var d=Json.Object(Json.Encode(o));if(d.ContainsKey("normalizeId")){if(++steps==2)stop.Cancel();else normalizers[Json.Str(d,"normalizeId")].SetResult(new ProcessedImages{Images=new[]{Image},Width=1,Height=1,EffectiveWidth=1,EffectiveHeight=1,Corrections=new object[0]});}};
   bool stopped=false;try{await (Task)Call(bar,"RecoverApiResponses",store,interrupted,stop.Token,new List<string>());}catch(OperationCanceledException){stopped=true;}
   Check(stopped && results.Count(r=>Json.Str(r.Meta,"batchId")==interrupted.batchId)==1 && store.Received(interrupted).Length==2,"Stop after one saved result preserves that result and the other returned original");
  }
  var writeFailure=store.Prepare(Deliveries(output,"receipt-io",Guid.NewGuid().ToString("N"),1));string failedAssets=Path.Combine(output,".recast-api-responses",writeFailure.batchId);Directory.CreateDirectory(Path.Combine(failedAssets,"slot-1.json"));int ioSends=0;bool ioFailed=false;
  try{await store.Request(writeFailure,1,()=>{ioSends++;return Task.FromResult(new[]{Image});});}catch(IOException){ioFailed=true;}
  Check(ioFailed&&ioSends==1&&store.Received(writeFailure).Length==0,"receipt commit failure is explicit, never fabricates a saved response or automatically resubmits");
  Check(File.ReadAllBytes(Path.Combine(failedAssets,"slot-1.image")).SequenceEqual(Convert.FromBase64String(Image.Substring(Image.IndexOf(',')+1))),"raw bytes survive a receipt IO failure; no crash/disk-full atomic recovery guarantee is claimed");
  File.WriteAllText(Path.Combine(profile,"api-responses",Guid.NewGuid().ToString("N")+".json"),"{");var warnings=new List<string>();var batches=store.Batches(warnings);
  Check(batches.Length==(String.IsNullOrEmpty(endpoint)?5:6) && batches.Any(x=>x.batchId==writeFailure.batchId) && warnings.Count==1,"one malformed journal is reported without hiding healthy local batches");
  Check(Json.Str(store.View(writeFailure,new string[0]),"damaged")=="1","orphan image is discoverable but not trusted without its receipt");
  var missing=store.Prepare(Deliveries(output,"missing-image",Guid.NewGuid().ToString("N"),1));store.Receive(missing,1,new[]{Image});
  File.Delete(Path.Combine(output,".recast-api-responses",missing.batchId,"slot-1.image"));
  Check(store.Received(missing).Length==0 && Json.Str(store.View(missing,new string[0]),"recoverable")=="0","missing original does not count as recoverable");
  store.Receive(missing,1,new[]{Image});Check(store.Image(missing,1)==Image,"same receipt repairs a missing original");
  var invalidTarget=Deliveries(output,"identity",Guid.NewGuid().ToString("N"),2);((Dictionary<string,object>)invalidTarget[1]["meta"])["docId"]=72;
  bool targetRejected=false;try{store.Prepare(invalidTarget);}catch(IOException){targetRejected=true;}
  Check(targetRejected && !File.Exists(Path.Combine(profile,"api-responses",Json.Str(invalidTarget[0],"batchId")+".json")),"mixed target identities are rejected before writing a batch or submitting");
  string blockedOutput=Path.Combine(profile,"not-a-directory");File.WriteAllText(blockedOutput,"block");bool diskRejected=false;try{store.Prepare(Deliveries(blockedOutput,"disk",Guid.NewGuid().ToString("N"),1));}catch(IOException){diskRejected=true;}
  Check(diskRejected && sends==2,"local snapshot write failure is explicit and performs no additional provider request");
  var failedRequest=store.Prepare(Deliveries(output,"no-response",Guid.NewGuid().ToString("N"),1));bool sendFailed=false;try{await store.Request(failedRequest,1,()=>{throw new IOException("injected provider failure");});}catch(IOException){sendFailed=true;}
  Check(sendFailed && store.Received(failedRequest).Length==0,"failed provider does not fabricate a returned image or a successful receipt");
  bool invalid=false;try{store.Load("../outside");}catch(ArgumentException){invalid=true;}Check(invalid,"local recovery IDs cannot escape the profile journal");
  Console.WriteLine("BOUNDARY actual methods; isolated host; Post/Status/Tick/UpdateBridgeActivity/renderer boundaries substituted; no Main/PS/provider/window/clipboard");
 }
}
