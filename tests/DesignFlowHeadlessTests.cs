using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Reflection;using System.Threading;using PSAICanvas;
class DesignFlowHeadlessTests {
 static int checks,downloads;static string scenario="complete";
 static readonly string png="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jHDoAAAAASUVORK5CYII=";
 static void Check(bool value,string label){if(!value)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
 static void Fail(Action action,string label){try{action();}catch{Check(true,label);return;}throw new Exception("Expected rejection: "+label);}
 static FieldInfo Reader=typeof(DesignFlow).Assembly.GetType("PSAICanvas.DesignFlowMcp").GetField("Reader",BindingFlags.NonPublic|BindingFlags.Static);
 static Dictionary<string,object> Read(string tool,Dictionary<string,object> args,CancellationToken token){
  Check(tool=="designflow_query_request","Recovery uses the official read-only job tool");
  string id=Json.Str(args,"jobId");Check(id=="job-a"||id=="job-b","Recovery only reads acknowledged job IDs");
  if(scenario=="fixed-four"||scenario=="partial-four")return Json.Object(Json.Encode(new{jobId=id,status="completed",outputs=Enumerable.Range(0,scenario=="partial-four"?3:4).Select(n=>new{id="local-asset:"+id+"-"+n}).ToArray()}));
  return Json.Object(Json.Encode(new{jobId=scenario=="wrong-id"?"unrelated":id,status=scenario=="failed"?"failed":scenario=="skipped"?"skipped":"completed",error="download failed",outputs=scenario=="missing"?new object[0]:new object[]{new{id="local-asset:"+(scenario=="duplicate"?"job-a":id)}}}));
 }
 static string Mock(IList<string> args,CancellationToken token){
  if(args.Contains("generate"))throw new Exception("Recovery must not generate");
  if(!args.Contains("download"))throw new Exception("Unexpected CLI recovery command");
  string id=args[args.IndexOf("--asset-id")+1];Check(id=="local-asset:job-a"||id=="local-asset:job-b"||(scenario=="fixed-four"&&Enumerable.Range(0,4).Any(n=>id=="local-asset:job-a-"+n||id=="local-asset:job-b-"+n)),"Input reference nodes can never become results");
  string file=args[args.IndexOf("--out")+1];File.WriteAllBytes(file,Convert.FromBase64String(png.Split(',')[1]));downloads++;
  return Json.Encode(new{ok=true,schemaVersion="1",data=new{saved=true}});
 }
 static DesignFlowJob Job(DesignFlowJobs store){var j=store.Create("audit",null,new[]{new Dictionary<string,object>(),new Dictionary<string,object>()});j.jobIds=new[]{"job-a","job-b"};j.operationId="headless_run_test";return j;}
 static int Main(string[] args){try{
  var normalized=DesignFlow.NormalizeModels(Json.Object("{\"localModels\":[{\"id\":\"local:dreamina:four\",\"channel\":\"dreamina\",\"ratios\":[\"1:1\"],\"sizes\":[\"2K\"],\"generationBatchSize\":4},{\"id\":\"local:dreamina:one\",\"channel\":\"dreamina\",\"ratios\":[\"1:1\"],\"sizes\":[\"2K\"]}]}"));
  Check(normalized[0].capabilities.generationBatchSize==4&&normalized[1].capabilities.generationBatchSize==1,"Official fixed candidate contract survives catalogue normalization; missing metadata defaults to one");
  var runner=typeof(DesignFlow).GetField("Runner",BindingFlags.Static|BindingFlags.NonPublic);
  var credits=typeof(DesignFlow).GetMethod("UsesAccountCredits",BindingFlags.Static|BindingFlags.NonPublic);
  Check((bool)credits.Invoke(null,new object[]{"local:libtv:lib-image-2.6-a"}),"LibTV normal mode is not forced through zero-credit checks");
  Check(!(bool)credits.Invoke(null,new object[]{"custom:test"}),"Existing non-account zero-budget guard is preserved");
  var merge=typeof(DesignFlowJobs).GetMethod("Merge",BindingFlags.Static|BindingFlags.NonPublic);
  var merged=new DesignFlowJob();merge.Invoke(null,new object[]{merged,Json.Object("{\"jobIds\":[\"job-a\"],\"result\":{\"targetShapeIds\":[\"shape:result\"],\"createdShapeIds\":[\"shape:result\",\"shape:reference\"]}}")});
  Check(merged.jobIds.SequenceEqual(new[]{"job-a"})&&merged.nodeIds.SequenceEqual(new[]{"shape:result"}),"Headless acknowledgement keeps job IDs and excludes newly imported references");
  Reader.SetValue(null,new Func<string,Dictionary<string,object>,CancellationToken,Dictionary<string,object>>(Read));runner.SetValue(null,new Func<IList<string>,CancellationToken,string>(Mock));
  var store=new DesignFlowJobs(args[0]);var job=Job(store);var images=store.Recover(job,CancellationToken.None);
  Check(images.Length==2&&downloads==2&&job.assetIds.SequenceEqual(new[]{"local-asset:job-a","local-asset:job-b"}),"Headless original results recover in acknowledged order");
  Reader.SetValue(null,new Func<string,Dictionary<string,object>,CancellationToken,Dictionary<string,object>>((a,b,c)=>{throw new Exception("Cache must not query");}));
  Check(store.Recover(job,CancellationToken.None).Length==2&&downloads==2,"Repeated recovery reuses files without remote calls or generation");
  Reader.SetValue(null,new Func<string,Dictionary<string,object>,CancellationToken,Dictionary<string,object>>(Read));scenario="missing";
  Fail(()=>store.Recover(Job(store),CancellationToken.None),"Completed jobs with missing outputs cannot be filled");Check(downloads==2,"Missing outputs never download unrelated assets");
  scenario="failed";Fail(()=>store.Recover(Job(store),CancellationToken.None),"Failed generation remains failed without resubmission");Check(downloads==2,"Failed jobs never download unrelated assets");
  scenario="skipped";Fail(()=>store.Recover(Job(store),CancellationToken.None),"A billing skip is terminal and cannot wait for nine minutes");
  scenario="wrong-id";Fail(()=>store.Recover(Job(store),CancellationToken.None),"Mismatched job identity cannot be filled");Check(downloads==2,"Skipped or mismatched jobs cannot download or resubmit");
  scenario="duplicate";Fail(()=>store.Recover(Job(store),CancellationToken.None),"Duplicated remote assets cannot impersonate two different results");Check(downloads==2,"Duplicate results cannot be downloaded or filled");
  var legacy=Job(store);legacy.operationId=null;legacy.files=null;legacy.delivered=null;typeof(DesignFlowJobs).GetMethod("Save",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(store,new object[]{legacy});
  var listed=store.List().Select(o=>Json.Object(Json.Encode(o))).First(o=>Json.Str(o,"requestId")==legacy.requestId);
  Check(Json.Bool(listed,"canRecover")&&Json.Str(listed,"delivered")=="0","Headless job-only journals stay recoverable with null legacy fields");
  scenario="fixed-four";var grouped=Job(store);grouped.generationBatchSize=4;int previousDownloads=downloads;
  var groupedImages=store.Recover(grouped,CancellationToken.None);
  Check(groupedImages.Length==8&&downloads==previousDownloads+8,"Fixed four-candidate groups expose every paid result");
  Check(grouped.assetIds.SequenceEqual(new[]{"local-asset:job-a-0","local-asset:job-b-0"})&&grouped.candidateAssetIds.Length==8&&grouped.candidateFiles.All(File.Exists),"Requested variants keep job order and all candidates remain recoverable");
  var unknownGroup=Job(store);Fail(()=>store.Recover(unknownGroup,CancellationToken.None),"Unannounced extra outputs still stop instead of guessing a batch contract");
  scenario="partial-four";var partial=Job(store);partial.generationBatchSize=4;previousDownloads=downloads;Fail(()=>store.Recover(partial,CancellationToken.None),"Incomplete fixed candidate groups cannot be accepted as fully recovered");Check(downloads==previousDownloads,"Incomplete paid group stops before any candidate delivery");
  Reader.SetValue(null,null);runner.SetValue(null,null);
  // This reads an already-paid completed task through the actual native MCP
  // and downloads its existing asset. It cannot submit a new image request.
  if(args.Length>1){var liveStore=new DesignFlowJobs(Path.Combine(args[0],"live"));var live=liveStore.Create("canvas-1794798495945-5kjjx0","D:\\画布\\designflow.exe",new[]{new Dictionary<string,object>()});live.jobIds=new[]{args[1]};live.operationId="headless_run_existing";var result=liveStore.Recover(live,CancellationToken.None);Check(result.Length==1&&new FileInfo(live.files[0]).Length>100000,"Real native MCP recovered and downloaded existing 2K LibTV result without resubmission");}
  Console.WriteLine("PASSED "+checks);return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}finally{Reader.SetValue(null,null);typeof(DesignFlow).GetField("Runner",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,null);}}
}
