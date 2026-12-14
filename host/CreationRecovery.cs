using System;
using System.Collections.Generic;
using System.Linq;

namespace PSAICanvas {
// Count original result slots, not returned array length. Querying a subset is
// useful, but is not an acknowledgement that the whole request has completed.
internal sealed class CreationRecovery {
    readonly string scene,request;
    readonly HashSet<int> saved=new HashSet<int>(),failed=new HashSet<int>();
    int expected,journals;
    bool remotePending;int localResponses;
    internal readonly List<string> errors=new List<string>();
    internal CreationRecovery(string scene,string request,int expected){this.scene=scene;this.request=request;this.expected=Math.Max(0,expected);}
    internal bool Matches(Dictionary<string,object> delivery){var m=delivery==null?null:CodexRpc.GetObject(delivery,"meta");return m!=null && Json.Str(m,"creationId")==scene && Json.Str(m,"creationRequestId")==request;}
    static int Number(IDictionary<string,object> value,string key){int n;return int.TryParse(Json.Str(value,key),out n) && n>0?n:0;}
    static bool Failed(string status){return new[]{"failed","cancelled","canceled","skipped","rejected"}.Contains(status);}
    static bool RemoteDone(string state){return Failed(state) || new[]{"delivered","downloaded","partial-failed"}.Contains(state);}
    internal void Results(IEnumerable<FillResult> results){
        foreach(var r in results.Where(r=>r.Meta!=null && Json.Str(r.Meta,"creationId")==scene && Json.Str(r.Meta,"creationRequestId")==request)){
            int count=Number(r.Meta,"variantCount"),slot=Number(r.Meta,"variant");expected=Math.Max(expected,count);
            if(count>0 && slot>0 && slot<=count)saved.Add(slot);
        }
    }
    internal void DesignFlow(DesignFlowJob job){
        if(job.deliveries==null || !job.deliveries.Any(Matches))return;journals++;
        int batch=Math.Max(1,job.generationBatchSize);bool allKnown=true;
        for(int source=0;source<job.deliveries.Length;source++){
            var delivery=job.deliveries[source];if(!Matches(delivery))continue;
            int count=Number(delivery,"count"),index=Number(delivery,"index");expected=Math.Max(expected,count*batch);
            string status=null;
            if(job.jobIds!=null && source<job.jobIds.Length){var item=(job.taskResults??new DesignFlowTaskResult[0]).FirstOrDefault(r=>r.id==job.jobIds[source]);if(item!=null)status=item.status;}
            if(status==null && RemoteDone(job.state))status=job.state=="partial-failed"?null:job.state;
            bool terminal=status=="completed" || status=="downloaded" || status=="delivered" || Failed(status);
            if(!terminal)allKnown=false;
            if(Failed(status) && index>0 && count>0)for(int c=0;c<batch;c++)failed.Add(index+count*c);
        }
        if(!allKnown)remotePending=true;
    }
    internal void Flowith(FlowithJob job){
        if(!Matches(job.delivery))return;journals++;
        int count=Number(job.delivery,"count"),first=Number(job.delivery,"index");expected=Math.Max(expected,count);
        var cards=job.cardResults??new FlowithCardResult[0];
        if(job.expected>1 && cards.Length==job.expected){
            foreach(var c in cards){if(c==null){remotePending=true;continue;}if(Failed(c.status) && first>0)failed.Add(first+c.slot-1);else if(c.status!="finished")remotePending=true;}
        }else if(Failed(job.state) && first>0){for(int i=0;i<job.expected;i++)failed.Add(first+i);}
        else if(!RemoteDone(job.state))remotePending=true;
    }
    internal void Api(ApiResponseBatch batch,ApiResponseJournal store){
        if(!batch.deliveries.Any(Matches))return;
        expected=Math.Max(expected,batch.deliveries.Length);localResponses+=store.Received(batch).Length;
    }
    internal object View(){
        var present=saved.Where(i=>i<=expected).ToArray();
        var failures=failed.Where(i=>i<=expected && !saved.Contains(i)).ToArray();
        int pending=Math.Max(0,expected-present.Length-failures.Length);
        bool complete=expected>0 && present.Length==expected && failures.Length==0 && !remotePending && errors.Count==0;
        string state=complete?"complete":failures.Length>0 && pending==0 && !remotePending?"partial-failed":journals==0 && localResponses==0?"unqueryable":"partial-pending";
        string message=complete?"原请求全部 "+expected+" 张结果已保存。":"原请求已保存 "+present.Length+"/"+(expected>0?expected.ToString():"未知总数")+" 张；"+(failures.Length>0?failures.Length+" 张渠道失败；":"")+(pending>0?pending+" 张仍待确认或保存；":"")+(journals==0?"没有可查询的渠道任务编号，请在渠道核对原请求；":"可继续查询原任务；")+"已保存方案可用，未重新生成。";
        if(localResponses>0 && !complete)message="原请求已保存 "+present.Length+"/"+expected+" 张；已收到 "+localResponses+" 张 API 原图，可从本地恢复合成。未返回的图片仍未确认，不会重新提交。";
        if(errors.Count>0)message+=" "+string.Join("；",errors);
        return new{complete=complete,state=state,expectedCount=expected,savedCount=present.Length,failedCount=failures.Length,pendingCount=pending,remotePending=remotePending,queryable=journals>0 || localResponses>0,localResponseCount=localResponses,message=message};
    }
}
}
