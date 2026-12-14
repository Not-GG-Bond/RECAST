using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using PSAICanvas;

class FlowithRecoveryLifecycleTests {
    static int checks,submissions,queries,downloads;
    static string mode,root;
    static CancellationTokenSource cancel;
    const string account="1323a42a-e02a-4fef-b91b-d75da3a86c80";
    const string canvas="8a299634-7254-4efa-bb67-dd0c4c4e74ab";
    const string png="iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jHDoAAAAASUVORK5CYII=";
    static void Check(bool value,string label){if(!value)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
    static void Cancelled(Action action,string label){try{action();}catch(OperationCanceledException){Check(true,label);return;}throw new Exception("Expected cancellation: "+label);}
    static string Arg(IList<string> args,string name){int i=args.IndexOf(name);return i<0?"":args[i+1];}
    static string PathFor(FlowithJob job){return Path.Combine(root,"flowith-jobs",job.requestId,"job.json");}
    static FlowithJob Existing(FlowithJobs store){
        var job=store.Create(canvas,1,new Dictionary<string,object>{{"batchId","frozen-batch"},{"index",2},{"meta",new{documentId=42,bounds=new[]{7,9,107,209}}}},account);
        job.cardIds=new[]{"original-card"};job.state="running";
        File.WriteAllText(PathFor(job),Json.Encode(job));return job;
    }
    static string Run(IList<string> args,CancellationToken token){
        string command=args[0];
        if(command=="image" && args.Contains("--dry-run")){
            if(mode=="preflight-cancel"){cancel.Cancel();token.ThrowIfCancellationRequested();}
            return Json.Encode(new{model=Arg(args,"--model"),jobs=int.Parse(Arg(args,"--n")),estimatedCredits=1});
        }
        if(command=="image"){
            submissions++;
            if(mode=="submit-cancel"){cancel.Cancel();token.ThrowIfCancellationRequested();}
            return Json.Encode(new{cards=new[]{new{id="original-card",kind="image"}}});
        }
        if(command=="look"){
            queries++;Check(Arg(args,"--bound-account")==account && Arg(args,"--canvas")==canvas,"Original lookup stays bound to its account and canvas");
            if(mode=="query-cancel" || mode=="acknowledged-cancel"){cancel.Cancel();token.ThrowIfCancellationRequested();}
            return Json.Encode(new{cards=new[]{new{id="original-card",kind="image",title=args[1],status="finished"}}});
        }
        if(command=="save"){
            downloads++;Check(args[1]=="original-card" && Arg(args,"--bound-account")==account,"Download reads only the acknowledged original card");
            if(mode=="download-cancel"){cancel.Cancel();token.ThrowIfCancellationRequested();}
            string file=Path.Combine(Arg(args,"--out"),"original.png");File.WriteAllBytes(file,Convert.FromBase64String(png));
            return Json.Encode(new{saved=new[]{new{file=file}}});
        }
        throw new Exception("Unexpected command, including any remote cancellation: "+command);
    }
    static int Main(string[] args){try{
        root=args[0];Directory.CreateDirectory(root);FlowithCowork.Runner=Run;var store=new FlowithJobs(root);
        foreach(string stage in new[]{"query-cancel","download-cancel"}){
            var job=Existing(store);string frozen=Json.Encode(job.delivery);mode=stage;
            using(cancel=new CancellationTokenSource())Cancelled(()=>store.Recover(job.requestId,cancel.Token),"Stop interrupts "+stage);
            var paused=store.Load(job.requestId);
            Check(paused.state=="recovery-paused" && paused.lastErrorCode=="RECOVERY_PAUSED","Recovery stop persists a local paused state instead of running: "+stage);
            Check(!string.IsNullOrEmpty(Json.Str(Json.Object(File.ReadAllText(PathFor(job))),"pausedAt")),"Recovery stop persists its UTC pause timestamp: "+stage);
            Check(paused.cardIds.SequenceEqual(new[]{"original-card"}) && paused.accountId==account && Json.Encode(paused.delivery)==frozen,"Pause preserves original identity and frozen delivery: "+stage);
            Check(Json.Str(Json.Object(Json.Encode(store.List().Single(x=>Json.Str(Json.Object(Json.Encode(x)),"requestId")==job.requestId))),"state")=="recovery-paused","Reopened task list displays the persisted pause: "+stage);
            mode="success";int sent=submissions;
            int readsBefore=queries,savesBefore=downloads;bool refused=false;
            try{store.Submit(paused,"test","model","1:1","1k",new string[0],CancellationToken.None,true);}
            catch(Exception error){refused=error.Message.Contains("不能重复提交");}
            Check(refused && submissions==sent && queries==readsBefore && downloads==savesBefore,"Paused original request cannot enter preflight or submit again: "+stage);
            var restarted=new FlowithJobs(root);Check(restarted.Recover(job.requestId,CancellationToken.None).Length==1 && submissions==sent,"Resume downloads the same result without another generation: "+stage);
            var resumed=restarted.Load(job.requestId);
            Check(resumed.state=="downloaded" && resumed.pausedAt==null && resumed.lastErrorCode==null,"Successful resume replaces the paused state: "+stage);
            int reads=queries,saves=downloads;
            Check(restarted.Recover(job.requestId,CancellationToken.None).Length==1 && queries==reads && downloads==saves,"Repeated recovery reuses the archived result: "+stage);
            restarted.MarkDelivered(job.requestId);
            using(cancel=new CancellationTokenSource()){cancel.Cancel();Cancelled(()=>restarted.Recover(job.requestId,cancel.Token),"Already cancelled call does not start recovery");}
            Check(restarted.Load(job.requestId).state=="delivered","Pre-cancelled call cannot downgrade a delivered task");
        }
        foreach(string stage in new[]{"submit-cancel","acknowledged-cancel","preflight-cancel"}){
            var job=store.Create(canvas,1,new Dictionary<string,object>(),account);mode=stage;
            using(cancel=new CancellationTokenSource())Cancelled(()=>store.Submit(job,"test","model","1:1","1k",new string[0],cancel.Token,true),"Submission lifecycle cancellation: "+stage);
            string expected=stage=="submit-cancel"?"uncertain":stage=="preflight-cancel"?"not-submitted":"stopped-local";
            Check(store.Load(job.requestId).state==expected,"Submission stop distinguishes unknown acknowledgement, acknowledged work and preflight: "+stage);
        }
        Console.WriteLine("PASSED "+checks+"; isolated journal and mocked read/write transport only; no real generation or Photoshop");return 0;
    }catch(Exception error){Console.Error.WriteLine(error);return 1;}finally{FlowithCowork.Runner=null;}}
}
