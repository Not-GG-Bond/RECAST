using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using PSAICanvas;
class LinkWaitTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static DesignFlowJob Job(DesignFlowJobs store,int count){
        var j=store.Create("offline",null,Enumerable.Range(1,count).Select(i=>new Dictionary<string,object>{{"index",i},{"count",count},{"batchId","b"}}).ToArray());
        j.jobIds=Enumerable.Range(1,count).Select(i=>"job"+i).ToArray();j.operationId="offline";j.state="running";store.Save(j);return j;
    }
    static void Main(string[] args){
        int reads=0,downloads=0;var store=new DesignFlowJobs(args[0]);
        DesignFlow.Runner=(a,t)=>{
            if(!a.Contains("download") || a.Contains("generate"))throw new Exception("forbidden submission");
            downloads++;File.WriteAllBytes(a[a.IndexOf("--out")+1],Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jHDoAAAAASUVORK5CYII="));
            return Json.Encode(new{ok=true,schemaVersion="1",data=new{saved=true}});
        };
        DesignFlowMcp.Reader=(k,a,t)=>{
            reads++;var id=Json.Str(a,"jobId");Check(k=="designflow_query_request","read-only query");
            if(reads<=2)Check(!Json.Bool(a,"wait"),"first sweep never blocks siblings");
            else Check(id=="job1" && Json.Bool(a,"wait") && Convert.ToInt32(a["timeoutMs"])<45000,"last remaining job waits with bounded timeout");
            bool ready=id=="job2" || reads>3;
            return Json.Object(Json.Encode(new{job=new{jobId=id,status=ready?"succeeded":"running",outputs=ready?new object[]{new{id="local-asset:"+id}}:new object[0]}}));
        };
        try{
            var j=Job(store,2);var first=store.Recover(j,CancellationToken.None);
            Check(DesignFlowJobs.Candidates(j,first).Single().index==2 && downloads==1 && reads==2,"02 visible before 01");
            store.MarkCandidateDelivered(j,2);var all=store.RecoverMore(j,CancellationToken.None);
            Check(all.Length==2 && reads==4 && downloads==2 && j.candidateDelivered.SequenceEqual(new[]{2}),"pending old-service response does not re-download or re-submit 02");
            var together=Job(store,2);store.StreamFirstGroup=true;
            DesignFlowMcp.Reader=(k,a,t)=>{string id=Json.Str(a,"jobId");return Json.Object(Json.Encode(new{jobId=id,status="completed",outputs=new[]{new{id="local-asset:"+id}}}));};
            Check(store.Recover(together,CancellationToken.None).Length==1 && downloads==3 && together.state=="running","first ready group delivered before second download");
            Check(store.RecoverMore(together,CancellationToken.None).Length==2 && downloads==4,"remaining files downloaded once");
            var slow=Job(store,1);using(var cancel=new CancellationTokenSource()){
                DesignFlowMcp.Reader=(k,a,t)=>{cancel.Cancel();return Json.Object(Json.Encode(new{jobId="job1",status="running"}));};
                try{store.Recover(slow,cancel.Token);throw new Exception("cancellation lost");}catch(OperationCanceledException){}
                Check(slow.state=="paused" && downloads==4,"cancellation preserves original job and stops fallback wait");
            }
        }finally{DesignFlowMcp.Reader=null;DesignFlow.Runner=null;}
    }
}
