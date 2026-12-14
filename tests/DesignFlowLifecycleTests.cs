using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Threading;using PSAICanvas;
class DesignFlowLifecycleTests {
    static int checks,downloads,reads,submits,stops;static string mode="mixed";static CancellationTokenSource cancel;
    static readonly byte[] png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jHDoAAAAASUVORK5CYII=");
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
    static void Fail(Action action,string label){try{action();}catch{Check(true,label);return;}throw new Exception("Expected failure: "+label);}
    static string Envelope(object data){return Json.Encode(new{ok=true,schemaVersion="1",data=data});}
    static string Arg(IList<string> a,string key){return a[a.IndexOf(key)+1];}
    static Dictionary<string,object> Read(string tool,Dictionary<string,object> args,CancellationToken token){
        if(tool=="designflow_stop_execution"){stops++;Check(Json.Str(args,"canvasId")=="saved" && Json.Array(args,"nodeIds").Select(Convert.ToString).SequenceEqual(new[]{"shape:own"}),"Remote stop is scoped to acknowledged original target only");if(mode=="stop-rejected")return Json.Object("{\"content\":[{\"type\":\"text\",\"text\":\"{\\\"ok\\\":false}\"}]}");return new Dictionary<string,object>();}
        reads++;string id=Json.Str(args,"jobId");
        if(mode=="cancel-query"){cancel.Cancel();token.ThrowIfCancellationRequested();}
        if(mode=="ack-cancel")return Json.Object(Json.Encode(new{jobId=id,status="cancelled",outputs=new object[0]}));
        int batch=mode=="mixed-four"?4:1;
        return Json.Object(Json.Encode(new{jobId=id,status=id=="a"&&mode.StartsWith("mixed")?"failed":id=="a"&&mode=="pending"?"running":"completed",error=id=="a"?"upstream refused":"",outputs=Enumerable.Range(0,batch).Select(n=>new{id="local-asset:"+id+"-"+n}).ToArray()}));
    }
    static string Run(IList<string> args,CancellationToken token){
        if(args.Contains("generate")){
            if(args.Contains("--dry-run"))return Envelope(new{estimatedCredits=0,unknownPricingModels=new object[0]});
            submits++;cancel.Cancel();
            if(mode=="lost-ack")throw new OperationCanceledException(token);
            return Envelope(new{commandId="operation",jobIds=new[]{"a"},result=new{targetShapeIds=new[]{"shape:own"}}});
        }
        if(args.Contains("download")){
            if(mode=="download-failure" && Arg(args,"--asset-id").Contains(":a-"))throw new Exception("download temporarily failed");
            if(mode=="cancel-download" && Arg(args,"--asset-id").Contains(":b-")){cancel.Cancel();token.ThrowIfCancellationRequested();}
            File.WriteAllBytes(Arg(args,"--out"),png);downloads++;return Envelope(new{saved=true});
        }
        if(args.Contains("wait")){
            if(mode=="cancel-legacy"){cancel.Cancel();token.ThrowIfCancellationRequested();}
            return Envelope(new{status=mode,error="original terminal error"});
        }
        if(args.Contains("show"))return Envelope(new{result=new{result=new{inspected=new{node=new{lastError="node failed"}}}}});
        throw new Exception("Unexpected CLI mock");
    }
    static DesignFlowJob Job(DesignFlowJobs store,int count,int batch){var j=store.Create("saved",null,Enumerable.Range(1,count).Select(i=>new Dictionary<string,object>{{"index",i},{"count",count},{"batchId","original"},{"mask","shape-with-hole"}}).ToArray());j.jobIds=Enumerable.Range(0,count).Select(i=>((char)('a'+i)).ToString()).ToArray();j.operationId="run";j.state="running";j.generationBatchSize=batch;store.Save(j);return j;}
    static int Main(string[] args){try{
        DesignFlow.Runner=Run;DesignFlowMcp.Reader=Read;var store=new DesignFlowJobs(args[0]);
        foreach(int batch in new[]{1,4}){
            mode=batch==1?"mixed":"mixed-four";var j=Job(store,3,batch);int before=downloads;var images=store.Recover(j,CancellationToken.None);var loaded=store.Load(j.requestId);
            Check(images.Length==2*batch && downloads==before+2*batch && loaded.state=="partial-failed","One failed task does not block successful siblings, batch="+batch);
            Check(loaded.taskResults.Single(r=>r.id=="a").status=="failed" && loaded.taskResults.Single(r=>r.id=="a").error=="upstream refused","Per-task failure is durable");
            var candidates=DesignFlowJobs.Candidates(loaded,images);var identities=candidates.Select(c=>c.index+":"+c.slot).ToArray();
            Check(candidates.Select(c=>c.index).SequenceEqual(Enumerable.Range(0,batch).SelectMany(n=>new[]{2+3*n,3+3*n})) && candidates.All(c=>Json.Str(c.delivery,"mask")=="shape-with-hole"),"Partial candidates keep original source, global numbering and mask");
            foreach(var c in candidates)store.MarkCandidateDelivered(loaded,c.slot);
            int oldReads=reads;before=downloads;loaded=store.Load(j.requestId);var again=store.Recover(loaded,CancellationToken.None);
            Check(downloads==before && reads==oldReads && DesignFlowJobs.Candidates(loaded,again).Select(c=>c.index+":"+c.slot).SequenceEqual(identities),"Repeated recovery skips known failures and reuses every archived file without renumbering");
            Check(store.Load(j.requestId).candidateDelivered.Length==2*batch,"Repeated recovery preserves delivery ledger");
        }
        mode="download-failure";var retry=Job(store,2,1);var got=store.Recover(retry,CancellationToken.None);
        Check(got.Length==1 && DesignFlowJobs.Candidates(retry,got).Single().index==2,"One download failure does not hide another successful result");
        int downloaded=downloads;mode="complete";got=store.Recover(store.Load(retry.requestId),CancellationToken.None);
        Check(got.Length==2 && downloads==downloaded+1,"Recovery downloads only the missing original asset");
        mode="pending";var pending=Job(store,2,1);got=store.Recover(pending,CancellationToken.None);var oldCandidate=DesignFlowJobs.Candidates(pending,got).Single();
        Check(oldCandidate.index==2 && oldCandidate.slot==2 && pending.state=="running","An unfinished sibling cannot hide an available original result");
        downloaded=downloads;mode="complete";var completed=store.Load(pending.requestId);got=store.Recover(completed,CancellationToken.None);
        var sameCandidate=DesignFlowJobs.Candidates(completed,got).Single(c=>c.index==oldCandidate.index);
        Check(got.Length==2 && downloads==downloaded+1 && sameCandidate.slot==oldCandidate.slot && sameCandidate.image==oldCandidate.image,"Later completion does not redownload or renumber the earlier candidate");
        mode="cancel-download";cancel=new CancellationTokenSource();var interrupted=Job(store,2,1);downloaded=downloads;
        Fail(()=>store.Recover(interrupted,cancel.Token),"Stop during a later download propagates");interrupted=store.Load(interrupted.requestId);
        Check(interrupted.state=="paused" && interrupted.taskResults.Single(r=>r.id=="a").files.Length==1,"A completed first download is journalled before later cancellation");
        mode="complete";got=store.Recover(interrupted,CancellationToken.None);Check(got.Length==2 && downloads==downloaded+2,"Resume a cancelled download reuses its already archived sibling");
        mode="lost-ack";cancel=new CancellationTokenSource();var unknown=store.Create("saved",null,new[]{new Dictionary<string,object>()});int oldSubmits=submits;
        Fail(()=>store.Submit(unknown,"test","local:libtv:test","1:1","2K",new string[0],cancel.Token),"Stop during submission propagates cancellation");
        unknown=store.Load(unknown.requestId);Check(unknown.state=="uncertain" && unknown.pausedAt!=null && unknown.lastError.Contains("远端可能已接单") && stops==0,"Lost acknowledgement is uncertain, never falsely stopped or remotely cancelled");
        Fail(()=>store.Recover(unknown,CancellationToken.None),"Unknown submission needs original-request lookup");
        Fail(()=>store.Submit(unknown,"test","local:libtv:test","1:1","2K",new string[0],CancellationToken.None),"Unknown submission cannot be resubmitted");Check(submits==oldSubmits+1,"Unknown recovery never duplicates generation or billing");
        mode="ack-cancel";cancel=new CancellationTokenSource();var acknowledged=store.Create("saved",null,new[]{new Dictionary<string,object>()});
        Fail(()=>store.Submit(acknowledged,"test","local:libtv:test","1:1","2K",new string[0],cancel.Token),"Acknowledged submission can request a precisely scoped stop");
        acknowledged=store.Load(acknowledged.requestId);Check(stops==1 && acknowledged.state=="cancelled" && acknowledged.remoteStopStatus=="requested","Remote cancellation is terminal only after query confirms the original job");
        mode="stop-rejected";cancel=new CancellationTokenSource();var rejected=store.Create("saved",null,new[]{new Dictionary<string,object>()});
        Fail(()=>store.Submit(rejected,"test","local:libtv:test","1:1","2K",new string[0],cancel.Token),"Remote stop rejection preserves local cancellation");rejected=store.Load(rejected.requestId);
        Check(rejected.state=="paused" && rejected.remoteStopStatus=="unconfirmed" && rejected.jobIds.Length==1,"A rejected remote stop stays paused and recoverable, never falsely cancelled");
        foreach(string status in new[]{"failed","cancelled","rejected","skipped"}){
            mode=status;var legacy=Job(store,1,1);legacy.jobIds=new string[0];store.Save(legacy);
            Fail(()=>store.Recover(legacy,CancellationToken.None),"Legacy "+status+" reports failure");legacy=store.Load(legacy.requestId);
            Check(legacy.state==status && legacy.lastError=="original terminal error" && legacy.updatedAt!=null,"Legacy terminal state and error persist before throwing: "+status);
        }
        mode="completed";var node=Job(store,1,1);node.jobIds=new string[0];node.nodeIds=new[]{"shape:own"};Fail(()=>store.Recover(node,CancellationToken.None),"Legacy node failure is reported");Check(store.Load(node.requestId).state=="failed","Legacy node failure cannot remain running");
        foreach(bool headless in new[]{true,false}){
            mode=headless?"cancel-query":"cancel-legacy";cancel=new CancellationTokenSource();var paused=Job(store,1,1);if(!headless)paused.jobIds=new string[0];
            int oldStops=stops;Fail(()=>store.Recover(paused,cancel.Token),"Stop original recovery query");paused=store.Load(paused.requestId);
            Check(paused.state=="paused" && paused.pausedAt!=null && paused.updatedAt!=null && paused.operationId=="run" && stops==oldStops,"Reopen preserves paused state and original IDs without claiming remote cancellation");
            var row=store.List().Select(o=>Json.Object(Json.Encode(o))).Single(o=>Json.Str(o,"requestId")==paused.requestId);Check(Json.Bool(row,"canRecover") && Json.Str(row,"state")=="paused","Paused recovery stays visible and recoverable after reload");
        }
        Console.WriteLine("PASSED "+checks);return 0;
    }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}finally{DesignFlow.Runner=null;DesignFlowMcp.Reader=null;if(cancel!=null)cancel.Dispose();}}
}
