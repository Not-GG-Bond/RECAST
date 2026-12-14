using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Threading;using PSAICanvas;
class DesignFlowCandidateTests {
 static int checks;
 static void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
 static void Reject(Action action,string label){try{action();}catch{Check(true,label);return;}throw new Exception("Expected rejection: "+label);}
 static Dictionary<string,object> Delivery(int index,int count,bool creation){return new Dictionary<string,object>{{"index",index},{"count",count},{"batchId","same-batch"},{"mask","original-hole-mask"},{"reference","original-reference"},{"plan","original-plan"},{"prompt","task-"+index},{"meta",new Dictionary<string,object>{{"docId",123},{"sourceLayerId",456},{"creationId",creation?"scene-1":""},{"bounds",new[]{11,22,333,444}},{"photoshopSession","original-session"},{"creationParentVersion","v1"}}},{"settings",new Dictionary<string,object>{{"imageModel","original-model"}}}};}
 static DesignFlowJob Fixture(DesignFlowJobs store,int tasks,int globalCount,int firstIndex,int batch,bool creation,string dir){
  var deliveries=Enumerable.Range(firstIndex,tasks).Select(n=>Delivery(n,globalCount,creation)).ToArray();var j=store.Create("saved-task-canvas",null,deliveries);j.generationBatchSize=batch;
  j.candidateFiles=Enumerable.Range(0,tasks*batch).Select(n=>Path.Combine(dir,j.requestId+"-"+n+".image")).ToArray();
  foreach(var file in j.candidateFiles)File.WriteAllBytes(file,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jHDoAAAAASUVORK5CYII="));
  j.files=Enumerable.Range(0,tasks).Select(n=>j.candidateFiles[n*batch]).ToArray();j.state="delivered";j.delivered=Enumerable.Range(1,tasks).ToArray();return j;
 }
 static int Main(string[] args){try{
  string dir=args[0];Directory.CreateDirectory(dir);var store=new DesignFlowJobs(dir);
  var j=Fixture(store,2,2,1,4,false,dir);var images=DesignFlowJobs.ResultFiles(j).Select(Path.GetFileName).ToArray();var c=DesignFlowJobs.Candidates(j,images);
  Check(c.Length==8&&c.Select(v=>v.index).SequenceEqual(Enumerable.Range(1,8)),"Two paid tasks expose all eight candidates with stable, unique variant numbers");
  Check(c.Select(v=>Json.Str(v.delivery,"taskIndex")).SequenceEqual(new[]{"1","2","1","2","1","2","1","2"}),"Every candidate retains its own task prompt and mapping, including extra rounds");
  Check(c.Select(v=>v.image).SequenceEqual(Enumerable.Range(0,4).SelectMany(n=>new[]{Path.GetFileName(j.candidateFiles[n]),Path.GetFileName(j.candidateFiles[4+n])})),"Displayed image identities match round-robin variant numbers");
  Check(c.All(v=>Json.Str(v.delivery,"count")=="8"&&Json.Str(v.delivery,"mask")=="original-hole-mask"&&Json.Str(v.delivery,"plan")=="original-plan"&&Json.Str(v.delivery,"reference")=="original-reference"),"Full candidate count and original shape-mask/compose inputs reach every result");
  Check(c.All(v=>Json.Str((Dictionary<string,object>)v.delivery["meta"],"docId")=="123"&&Json.Str((Dictionary<string,object>)v.delivery["meta"],"sourceLayerId")=="456"&&Json.Str((Dictionary<string,object>)v.delivery["meta"],"photoshopSession")=="original-session"),"Switching documents cannot retarget candidate deliveries");
  ((Dictionary<string,object>)c[0].delivery["meta"])["docId"]=999;
  Check(Json.Str((Dictionary<string,object>)j.deliveries[0]["meta"],"docId")=="123"&&Json.Str((Dictionary<string,object>)c[2].delivery["meta"],"docId")=="123","Candidate metadata snapshots do not mutate siblings or recovery journals");
  Check(Json.Str(j.deliveries[0],"count")=="2","Exposing candidates does not multiply submitted job count or change stored user settings");
  // Journal is already marked delivered by 143: no operation ID and no network
  // hooks are provided. Recovery must read all paid candidates from disk only.
  foreach(var v in c)store.MarkCandidateDelivered(j,v.slot);
  var loaded=store.Load(j.requestId);var recovered=store.Recover(loaded,CancellationToken.None);
  Check(recovered.Length==8&&loaded.state=="delivered"&&loaded.candidateDelivered.Length==8,"A previously delivered task recovers all saved candidates without Submit, upload or network");
  var again=DesignFlowJobs.Candidates(loaded,recovered);
  Check(again.Select(v=>v.index).SequenceEqual(c.Select(v=>v.index))&&again.Select(v=>v.slot).SequenceEqual(c.Select(v=>v.slot)),"Repeated recovery keeps stable identities for result deduplication");
  var old=Fixture(store,1,1,1,4,false,dir);store.MarkDelivered(old,1);
  var row=store.List().Select(v=>Json.Object(Json.Encode(v))).First(v=>Json.Str(v,"requestId")==old.requestId);
  Check(Json.Str(row,"state")=="downloaded"&&Json.Str(row,"count")=="4"&&Json.Str(row,"delivered")=="1"&&Json.Bool(row,"canRecover"),"Legacy delivered journals with hidden candidates reappear in the existing recovery list");
  var skill=Fixture(store,1,4,3,4,false,dir);var sc=DesignFlowJobs.Candidates(skill,DesignFlowJobs.ResultFiles(skill));
  Check(sc.Select(v=>v.index).SequenceEqual(new[]{3,7,11,15})&&sc.All(v=>Json.Str(v.delivery,"taskIndex")=="3"&&Json.Str(v.delivery,"count")=="16"),"Distinct skill prompt 3 keeps its label while all four candidates remain globally unique");
  var creation=Fixture(store,1,1,1,4,true,dir);var cv=DesignFlowJobs.Candidates(creation,DesignFlowJobs.ResultFiles(creation));
  Check(cv.All(v=>Json.Str((Dictionary<string,object>)v.delivery["meta"],"creationId")=="scene-1"&&Json.Str((Dictionary<string,object>)v.delivery["meta"],"creationParentVersion")=="v1"),"Every creation candidate retains preview-only scene ownership and parent version");
  var legacyMeta=new Dictionary<string,object>{{"batchId","legacy-upgrade"},{"variant",1},{"variantCount",4},{"layerId",7},{"bounds",new[]{0,0,1,1}},{"candidateLegacyFile",Path.GetFileName(old.files[0])}};
  BatchLayer.SetCanvas(legacyMeta,old.files[0]);
  var legacyResult=new FillResult{Id="legacy",File=Path.GetFileName(old.files[0]),OutputDirectory=Path.GetDirectoryName(old.files[0]),Meta=legacyMeta,Created="2026-12-03T00:00:00"};
  var legacyContext=new Dictionary<string,object>{{"selectedCount",1},{"layerId",7},{"fileReference",Path.GetFileName(old.files[0])}};
  Check(LayerProperties.Resolve(new[]{legacyResult},legacyContext)==legacyResult,"Recovered standalone layer remains recognizable before its first shared-PSD replacement");
  Check(LayerProperties.AllowedFiles(new[]{legacyResult}).OrderBy(f=>f).SequenceEqual(new[]{Path.GetFileName(old.files[0]),"legacy-upgrade-variants.psd"}.OrderBy(f=>f)),"Only original and shared-container filenames are allowed during the legacy upgrade");
  var alternatives=Enumerable.Range(1,16).Select(n=>new FillResult{Id="candidate-"+n,File=legacyResult.File,OutputDirectory=legacyResult.OutputDirectory,Created=legacyResult.Created,Meta=new Dictionary<string,object>{{"batchId","sixteen"},{"variant",n},{"variantCount",16},{"layerMode","single"},{"containerFormat","psd-comps"},{"containerFile","sixteen-variants.psd"},{"containerCompId",100+n}}}).ToArray();
  var lastContext=new Dictionary<string,object>{{"selectedCount",1},{"layerId",7},{"fileReference","sixteen-variants.psd"},{"compID",116}};
  var allView=Json.Object(Json.Encode(LayerProperties.View(alternatives,lastContext,new VariantGallery(dir),true)));
  Check(Json.Bool(allView,"matched")&&Json.Array(allView,"items").Length==16&&Json.Str(allView,"total")=="16"&&Json.Bool(Json.Object(Json.Encode(Json.Array(allView,"items")[15])),"selected"),"Properties host exposes all sixteen candidates and follows actual comp 16 rather than truncating at four");
  var p=new GenerationProgress();p.Start(4);p.Complete("capture");p.Complete("prepare");string id=p.Id;p.IncludeCandidates(16);
  Check(p.Id==id&&p.Done==2&&p.Total==66,"Candidate progress extends the same request without losing capture/prepare milestones");
  for(int n=1;n<=16;n++)foreach(string step in new[]{"response","compose","save","load"})p.Complete(step,n);
  Check(p.Percent==100,"Candidate 16 can compose/save/load without max-four progress exceptions");
  Reject(()=>p.IncludeCandidates(17),"Unbounded candidate counts are rejected");
  Reject(()=>DesignFlowJobs.Candidates(j,new string[2]),"Partial candidate input cannot silently discard paid results");
  var invalid=Fixture(store,2,2,1,4,false,dir);invalid.deliveries[1]["index"]=1;Reject(()=>DesignFlowJobs.Candidates(invalid,DesignFlowJobs.ResultFiles(invalid)),"Duplicate global variant identity cannot overwrite a different paid result");
  var ambiguous=Fixture(store,2,2,1,4,false,dir);ambiguous.files=ambiguous.files.Reverse().ToArray();Reject(()=>DesignFlowJobs.Candidates(ambiguous,DesignFlowJobs.ResultFiles(ambiguous)),"Ambiguous legacy candidate ownership stops instead of using the wrong target/prompt");
  Console.WriteLine("PASSED "+checks);return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
