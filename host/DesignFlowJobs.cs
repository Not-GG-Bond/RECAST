using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace PSAICanvas {
public sealed class DesignFlowTaskResult {
    public string id,status,error,updatedAt;
    public string[] assetIds=new string[0],files=new string[0];
}
public sealed class DesignFlowJob {
    public string requestId,canvasId,operationId,state,created,cliPath;
    public string executionId,updatedAt,pausedAt,lastError,remoteStopStatus;
    public DesignFlowTaskResult[] taskResults=new DesignFlowTaskResult[0];
    public int[] primarySourceSlots=new int[0],candidateSlots=new int[0];
    public int expected;
    public int generationBatchSize=1;
    public string[] candidateAssetIds=new string[0],candidateFiles=new string[0];
    public int[] candidateSourceSlots=new int[0],candidateDelivered=new int[0];
    public string[] nodeIds=new string[0],assetIds=new string[0],files=new string[0],jobIds=new string[0];
    public int[] delivered=new int[0];
    public Dictionary<string,object>[] deliveries;
}
public sealed class DesignFlowCandidate {
    public int slot,index;
    public string image;
    public Dictionary<string,object> delivery;
}
public sealed class DesignFlowJobs {
    internal Action Downloading;
    internal bool StreamFirstGroup;
    readonly string root;
    public DesignFlowJobs(string profile){root=Path.Combine(profile,"designflow-jobs");}
    string FileFor(string id){Guid value;if(!Guid.TryParseExact(id,"N",out value))throw new Exception("DesignFlow 任务编号无效。");return Path.Combine(root,id,"job.json");}
    internal void Save(DesignFlowJob job){job.updatedAt=DateTime.UtcNow.ToString("o");string file=FileFor(job.requestId);Directory.CreateDirectory(Path.GetDirectoryName(file));string temp=file+".tmp";File.WriteAllText(temp,Json.Encode(job));Json.CommitFile(temp,file);}
    public DesignFlowJob Load(string id){return Json.Serializer().Deserialize<DesignFlowJob>(File.ReadAllText(FileFor(id)));}
    public object[] List(){
        if(!Directory.Exists(root))return new object[0];var jobs=new List<object>();
        foreach(var path in Directory.GetFiles(root,"job.json",SearchOption.AllDirectories))try{var j=Json.Serializer().Deserialize<DesignFlowJob>(File.ReadAllText(path));if(j==null)continue;int total=j.expected*Math.Max(1,j.generationBatchSize);int delivered=(j.candidateDelivered??new int[0]).Length;if(delivered==0)delivered=(j.delivered??new int[0]).Length;jobs.Add(new{requestId=j.requestId,state=j.state=="delivered"&&delivered<total?"downloaded":j.state,created=j.created,count=total,delivered=delivered,canRecover=!String.IsNullOrEmpty(j.operationId)||(j.jobIds??new string[0]).Length>0||(j.files??new string[0]).Length>0||(j.candidateFiles??new string[0]).Length>0});}catch(IOException){}catch(ArgumentException){}
        return jobs.OrderByDescending(j=>Json.Str(Json.Object(Json.Encode(j)),"created")).ToArray();
    }
    public DesignFlowJob Create(string canvas,string path,Dictionary<string,object>[] deliveries){
        if(String.IsNullOrEmpty(canvas))throw new Exception("DesignFlow 任务缺少画布，未提交。");
        var job=new DesignFlowJob{requestId=Guid.NewGuid().ToString("N"),canvasId=canvas,cliPath=path,created=DateTime.UtcNow.ToString("o"),state="prepared",expected=GenerationBatch.Count(deliveries.Length.ToString()),deliveries=deliveries};Save(job);return job;
    }
    public string[] Submit(DesignFlowJob job,string prompt,string model,string aspect,string size,string[] images,CancellationToken token,int generationBatchSize=1,Action submissionStarting=null){
        if(job.state!="prepared")throw new Exception("此 DesignFlow 任务已经提交过，请恢复原任务，不能重复提交。");
        token.ThrowIfCancellationRequested();var dir=Path.GetDirectoryName(FileFor(job.requestId));var refs=FlowithJobs.WriteReferences(dir,images);bool sendStarted=false;
        try{
            var args=DesignFlow.GenerateArgs(job.canvasId,prompt,model,aspect,size,job.expected,refs,"RECAST-"+job.requestId,true);
            var preview=DesignFlow.Run(args,job.cliPath,token);
            if(!DesignFlow.UsesAccountCredits(model))DesignFlow.ZeroBudget(preview);
            token.ThrowIfCancellationRequested();
            // Exact arguments feed preflight and submission. Native Dreamina and
            // LibTV use account credits; the independent free channel stays guarded.
            if(generationBatchSize<1||generationBatchSize>4)throw new Exception("DesignFlow 模型的固定出图组数无效，未提交。");
            job.generationBatchSize=generationBatchSize;
            args[args.Count-1]="--no-wait";
            job.state="submitting";Save(job);
            // The local journal can fail independently of the session journal.
            // Do not claim a possible remote send until local writes complete.
            token.ThrowIfCancellationRequested();if(submissionStarting!=null)submissionStarting();sendStarted=true;
            var accepted=DesignFlow.Run(args,job.cliPath,token,60000);
            job.operationId=Json.Str(accepted,"commandId",Json.Str(accepted,"id",Json.Str(accepted,"runId")));
            Merge(job,accepted);job.state=String.IsNullOrEmpty(job.operationId)?"uncertain":"running";Save(job);
            return Recover(job,token);
        }catch(OperationCanceledException){
            if(!sendStarted)job.state="prepared";
            Pause(job);
            // Only acknowledged, precisely scoped targets may receive a remote
            // stop. Lost acknowledgements must never be treated as unsubmitted.
            if(HasAcknowledgement(job) && job.state=="paused")RequestRemoteStop(job);
            throw;
        }
        catch(Exception){if(!sendStarted)job.state="not-submitted";else if(job.state=="submitting")job.state="uncertain";Save(job);throw;}
        finally{foreach(var file in refs)try{File.Delete(file);}catch(IOException){}}
    }
    internal static void Merge(DesignFlowJob job,Dictionary<string,object> response){
        var result=DesignFlow.Object(response,"result");var inner=DesignFlow.Object(result,"result");
        var targets=Json.Array(result,"targetShapeIds").Concat(Json.Array(inner,"targetShapeIds")).ToArray();
        var ids=(targets.Length>0?targets:Json.Array(response,"shapeIds").Concat(Json.Array(result,"createdShapeIds")).Concat(Json.Array(inner,"createdShapeIds"))).Select(Convert.ToString).Where(s=>s.StartsWith("shape:")).Distinct().ToArray();
        if(ids.Length>0)job.nodeIds=job.nodeIds.Concat(ids).Distinct().ToArray();
        job.jobIds=(job.jobIds??new string[0]).Concat(Json.Array(response,"jobIds").Select(Convert.ToString)).Where(s=>s.Length>0).Distinct().ToArray();
        var execution=DesignFlow.Object(response,"execution");if(execution.Count==0)execution=DesignFlow.Object(result,"execution");if(execution.Count==0)execution=DesignFlow.Object(inner,"execution");
        string executionId=Json.Str(response,"executionId",Json.Str(execution,"id"));if(executionId.Length>0)job.executionId=executionId;
        var assets=Json.Array(execution,"resultAssetIds").Select(Convert.ToString).Where(s=>s.Length>0);job.assetIds=job.assetIds.Concat(assets).Distinct().ToArray();
    }
    public string[] Recover(DesignFlowJob job,CancellationToken token){
        try{return RecoverCore(job,token);}catch(OperationCanceledException){Pause(job);throw;}
    }
    static bool Terminal(string status){return new[]{"failed","cancelled","rejected","skipped"}.Contains(status);}
    static string RemoteError(Dictionary<string,object> response,string fallback){
        foreach(string key in new[]{"error","skipReason"}){
            object value;if(!response.TryGetValue(key,out value)||value==null)continue;
            var detail=value as Dictionary<string,object>;string text=detail!=null?Json.Str(detail,"message",Json.Str(detail,"reason")):value as string;
            if(!String.IsNullOrEmpty(text))return text;
        }
        return fallback;
    }
    static bool HasAcknowledgement(DesignFlowJob job){return !String.IsNullOrEmpty(job.operationId)||(job.jobIds??new string[0]).Length>0;}
    void Pause(DesignFlowJob job){
        job.pausedAt=DateTime.UtcNow.ToString("o");
        if(job.state=="prepared")job.state="not-submitted";
        else if(!HasAcknowledgement(job) && (job.state=="submitting"||job.state=="uncertain")){
            job.state="uncertain";job.lastError="提交回执未取得，远端可能已接单；需查询原任务，不能重新提交。";
        }else if(!Terminal(job.state) && job.state!="delivered")job.state="paused";
        Save(job);
    }
    void RequestRemoteStop(DesignFlowJob job){
        if(String.IsNullOrEmpty(job.executionId) && (job.nodeIds??new string[0]).Length==0){job.remoteStopStatus="unaddressable";Save(job);return;}
        try{
            using(var mcp=new DesignFlowMcp(job.cliPath)){
                mcp.Stop(job.canvasId,job.executionId,job.nodeIds,CancellationToken.None);
                job.remoteStopStatus="requested";Save(job);
                // A successful stop request is not a confirmed remote terminal.
                foreach(string id in job.jobIds??new string[0]){
                    var state=mcp.ReadJob(id,CancellationToken.None);
                    if(Json.Str(state,"jobId",Json.Str(state,"id"))!=id)continue;
                    var result=TaskResult(job,id);result.status=Json.Str(state,"status");result.error=RemoteError(state,Terminal(result.status)?"DesignFlow 原任务状态："+result.status:"");result.updatedAt=DateTime.UtcNow.ToString("o");
                }
                if((job.jobIds??new string[0]).Length>0 && job.jobIds.All(id=>Terminal(TaskResult(job,id).status)))job.state=job.jobIds.All(id=>TaskResult(job,id).status=="cancelled")?"cancelled":"failed";
                Save(job);
            }
        }catch(Exception ex){job.remoteStopStatus="unconfirmed";job.lastError="停止请求未确认："+ex.Message;Save(job);}
    }
    void TerminalFailure(DesignFlowJob job,string status,string error){job.state=status;job.lastError=error;Save(job);}
    string[] RecoverCore(DesignFlowJob job,CancellationToken token){
        token.ThrowIfCancellationRequested();
        var cached=ResultFiles(job);
        if(cached.Length==job.expected*Math.Max(1,job.generationBatchSize) && cached.All(File.Exists))return cached.Select(f=>ApiClient.DataUrl(File.ReadAllBytes(f))).ToArray();
        if(job.jobIds!=null && job.jobIds.Length>0)return RecoverHeadless(job,token);
        if(Terminal(job.state))throw new Exception(job.lastError??"DesignFlow 原任务已经结束且未成功；未重新提交。");
        if(String.IsNullOrEmpty(job.operationId)){job.state="uncertain";job.lastError="DesignFlow 提交结果不确定，缺少操作编号，已阻止重新提交。请在 DesignFlow 检查原任务；此处不会补提或扣费重试。";Save(job);throw new Exception(job.lastError);}
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while(clock.Elapsed<TimeSpan.FromMinutes(9)){
            token.ThrowIfCancellationRequested();
            Dictionary<string,object> response=null;
            try{response=DesignFlow.Run(new[]{"--canvas-id",job.canvasId,"--non-interactive","operation","wait",job.operationId,"--timeout","25"},job.cliPath,token,35000);}
            catch(DesignFlowException ex){if(Json.Str(DesignFlow.Object(ex.Response,"error"),"code")!="WAIT_TIMEOUT")throw;}
            if(response!=null){
                Merge(job,response);Save(job);
                if(Terminal(Json.Str(response,"status"))){TerminalFailure(job,Json.Str(response,"status"),RemoteError(response,"DesignFlow 原任务未成功或被渠道跳过；已保留操作编号，未重提。"));throw new Exception(job.lastError);}
            }
            // Command acceptance and image completion are different states. Read only
            // the exact returned node IDs; never export an unrelated selected node.
            foreach(string nodeId in job.nodeIds){
                var inspected=DesignFlow.Run(new[]{"--canvas-id",job.canvasId,"--non-interactive","node","show","--node-id",nodeId},job.cliPath,token);
                var content=DesignFlow.Object(DesignFlow.Object(DesignFlow.Object(inspected,"result"),"result"),"inspected");var node=DesignFlow.Object(content,"node");
                if(Json.Str(node,"lastError").Length>0){TerminalFailure(job,"failed",Json.Str(node,"lastError"));throw new Exception("DesignFlow 原节点报告生成失败；未自动重试。");}
                var urls=Json.Array(node,"resultUrls").Select(Convert.ToString).ToArray();
                if(urls.Any(u=>!u.StartsWith("asset:",StringComparison.Ordinal)))throw new Exception("DesignFlow 结果不是可下载的素材编号，未用临时网址替代。");
                job.assetIds=job.assetIds.Concat(urls.Select(u=>u.Substring(6))).Distinct().ToArray();
            }
            Save(job);
            if(job.assetIds.Length>=job.expected){
                if(job.assetIds.Length!=job.expected)throw new Exception("DesignFlow 返回数量与本次任务不符，已停止自动回填。");
                var files=new List<string>();var previous=job.files??new string[0];
                for(int i=0;i<job.assetIds.Length;i++){
                    string target=Path.Combine(Path.GetDirectoryName(FileFor(job.requestId)),"result-"+i+".image");
                    if(previous.Length<=i || previous[i]!=target || !File.Exists(target))Download(job,job.assetIds[i],target,token);
                    else ApiClient.ValidateReferenceFile(target);
                    files.Add(target);
                    if(i>=previous.Length || previous[i]!=target){job.files=files.ToArray();Save(job);}
                }
                job.files=files.ToArray();job.state="downloaded";Save(job);return files.Select(f=>ApiClient.DataUrl(File.ReadAllBytes(f))).ToArray();
            }
            job.state="running";Save(job);if(token.WaitHandle.WaitOne(2500))token.ThrowIfCancellationRequested();
        }
        throw new Exception("DesignFlow 原任务仍在等待。可恢复原任务；不会重复提交。停止只结束本地等待，远端可能继续。");
    }
    static DesignFlowTaskResult TaskResult(DesignFlowJob job,string id){
        var result=(job.taskResults??new DesignFlowTaskResult[0]).FirstOrDefault(r=>r.id==id);
        if(result==null){result=new DesignFlowTaskResult{id=id};job.taskResults=(job.taskResults??new DesignFlowTaskResult[0]).Concat(new[]{result}).ToArray();}
        return result;
    }
    string Download(DesignFlowJob job,string asset,string target,CancellationToken token){
        if(Downloading!=null)Downloading();
        var exported=DesignFlow.Run(new[]{"--canvas-id",job.canvasId,"--non-interactive","asset","download","--asset-id",asset,"--out",target,"--overwrite"},job.cliPath,token,120000);
        if(!Json.Bool(exported,"saved")||!File.Exists(target))throw new Exception("DesignFlow 原图未完整取回，请恢复原任务。");
        ApiClient.ValidateReferenceFile(target);return target;
    }
    // Continue the same submission after a partial delivery. Do not return the
    // same completed subset in a tight loop when another slot is still pending.
    internal string[] RecoverMore(DesignFlowJob job,CancellationToken token){
        if(job.state!="running" || job.jobIds==null || job.jobIds.Length==0)throw new InvalidOperationException("没有待取回的原任务。");
        try{return RecoverHeadless(job,token,(job.primarySourceSlots??new int[0]).Length);}
        catch(OperationCanceledException){Pause(job);throw;}
    }
    string[] RecoverHeadless(DesignFlowJob job,CancellationToken token,int alreadyReady=0){
        if(job.jobIds.Length!=job.expected || job.jobIds.Distinct().Count()!=job.expected)throw new Exception("DesignFlow 任务组编号不完整，未猜测结果归属。");
        int batch=Math.Max(1,job.generationBatchSize);var clock=System.Diagnostics.Stopwatch.StartNew();
        int delay=300;
        using(var mcp=new DesignFlowMcp(job.cliPath,token))while(clock.Elapsed<TimeSpan.FromMinutes(9)){
            // One stdio stream: never block an earlier sibling behind a slow job.
            var slots=job.jobIds.Select(id=>TaskResult(job,id)).ToArray();
            int remaining=slots.Count(r=>!Terminal(r.status) && r.status!="completed");
            bool backlog=slots.Any(r=>r.status=="completed" && ((r.files??new string[0]).Length!=batch || !r.files.All(File.Exists)));
            long cycleStart=clock.ElapsedMilliseconds;
            token.ThrowIfCancellationRequested();bool pending=false;string queryError=null;
            foreach(string id in job.jobIds){
                var result=TaskResult(job,id);
                // Remote terminal records and already-validated successful outputs
                // are durable. Never re-submit or let a failed sibling block them.
                if(Terminal(result.status) || result.status=="completed" && (result.assetIds??new string[0]).Length==batch)continue;
                try{
                    var state=mcp.ReadJob(id,token,remaining==1 && !backlog);
                    var nested=DesignFlow.Object(state,"job");
                    if(nested.Count>0)state=nested;
                    string status=Json.Str(state,"status");if(status=="succeeded")status="completed";
                    string returnedId=Json.Str(state,"jobId",Json.Str(state,"id"));
                    if(returnedId.Length>0 && returnedId!=id)throw new Exception("DesignFlow 返回的任务编号不符，未自动回填或重新提交。");
                    if(status=="completed"){
                        var assets=Json.Array(state,"outputs").OfType<Dictionary<string,object>>().Select(o=>Json.Str(o,"id")).ToArray();
                        if(assets.Length!=batch || assets.Any(v=>!v.StartsWith("local-asset:",StringComparison.Ordinal)&&!v.StartsWith("asset:",StringComparison.Ordinal)))throw new Exception("DesignFlow 候选组或素材编号不完整，请恢复原任务；未重新生成。");
                        result.assetIds=assets;
                    }
                    result.status=status;result.error=RemoteError(state,Terminal(status)?"DesignFlow 原任务状态："+status:"");result.updatedAt=DateTime.UtcNow.ToString("o");Save(job);
                }catch(OperationCanceledException){throw;}
                catch(Exception ex){result.error=ex.Message;queryError=ex.Message;Save(job);}
            }
            var known=job.jobIds.Select(id=>TaskResult(job,id)).ToArray();
            var assetsKnown=known.SelectMany(r=>r.assetIds??new string[0]).ToArray();
            if(assetsKnown.Distinct().Count()!=assetsKnown.Length)throw new Exception("DesignFlow 返回了重复的结果素材，已停止自动回填；原任务保留，未重新生成。");
            // Archive by original task/candidate position, never by the number of
            // successful siblings. Persist each download so interruption is safe.
            bool firstGroupReady=false;
            for(int task=0;task<known.Length;task++){
                var result=known[task];
                if(result.status!="completed" || result.assetIds.Length!=batch){if(!Terminal(result.status))pending=true;continue;}
                var saved=(result.files??new string[0]).ToList();
                if(StreamFirstGroup && alreadyReady==0 && firstGroupReady && (saved.Count!=batch || !saved.All(File.Exists))){pending=true;continue;}
                for(int column=0;column<batch;column++){
                    token.ThrowIfCancellationRequested();
                    if(column<saved.Count && File.Exists(saved[column]))continue;
                    try{
                        string target=Path.Combine(Path.GetDirectoryName(FileFor(job.requestId)),"result-"+(task*batch+column)+".image");
                        // Reuse files written by pre-lifecycle journals as well.
                        var oldAssets=job.candidateAssetIds??new string[0];var oldFiles=job.candidateFiles??new string[0];int old=Array.IndexOf(oldAssets,result.assetIds[column]);
                        if(old>=0 && old<oldFiles.Length && File.Exists(oldFiles[old]))target=oldFiles[old];
                        else target=Download(job,result.assetIds[column],target,token);
                        while(saved.Count<=column)saved.Add(null);saved[column]=target;result.files=saved.ToArray();Save(job);
                    }catch(OperationCanceledException){throw;}
                    catch(Exception ex){result.error=ex.Message;queryError=ex.Message;Save(job);}
                }
                if(saved.Count==batch && saved.All(File.Exists))firstGroupReady=true;
            }
            var ready=Enumerable.Range(0,known.Length).Where(i=>known[i].status=="completed" && (known[i].files??new string[0]).Length==batch && known[i].files.All(f=>f!=null&&File.Exists(f))).ToArray();
            job.primarySourceSlots=ready;
            job.files=ready.Select(i=>known[i].files[0]).ToArray();job.assetIds=ready.Select(i=>known[i].assetIds[0]).ToArray();
            job.candidateFiles=ready.SelectMany(i=>known[i].files).ToArray();job.candidateAssetIds=ready.SelectMany(i=>known[i].assetIds).ToArray();
            job.candidateSourceSlots=ready.SelectMany(i=>Enumerable.Repeat(i,batch)).ToArray();
            job.candidateSlots=ready.SelectMany(i=>Enumerable.Range(0,batch).Select(c=>c==0?i+1:job.expected+i*(batch-1)+c)).ToArray();
            bool failed=known.Any(r=>Terminal(r.status));
            job.state=pending?"running":queryError!=null?"download-incomplete":failed?(ready.Length>0?"partial-failed":"failed"):"downloaded";
            job.lastError=queryError??(failed?"部分原任务未成功；成功结果可取回，失败项未重新提交。":null);Save(job);
            if(ready.Length>alreadyReady || (!pending && ready.Length>0))return ResultFiles(job).Select(f=>ApiClient.DataUrl(File.ReadAllBytes(f))).ToArray();
            if(!pending || queryError!=null)throw new Exception(job.lastError??"DesignFlow 原后台任务未返回完整图片；未重新提交。");
            // Old services can ignore wait=true. Back off only when a query
            // actually returned early. A slow server-side wait needs no extra sleep.
            int rest=delay-(int)(clock.ElapsedMilliseconds-cycleStart);
            if(rest>0 && token.WaitHandle.WaitOne(rest))token.ThrowIfCancellationRequested();
            delay=Math.Min(1500,delay*2);
        }
        throw new Exception("DesignFlow 原后台任务仍在等待，可恢复原任务；未重新提交。");
    }
    public static int DeliveryIndex(DesignFlowJob job,int slot){
        if(job.deliveries==null || slot<0 || slot>=job.deliveries.Length)throw new Exception("原任务缺少回填信息。");
        int index=Convert.ToInt32(Json.Str(job.deliveries[slot],"index",(slot+1).ToString()));
        if(index<1 || index>4)throw new Exception("原任务方案编号无效，未回填。");
        return index;
    }
    // Keep primary files first so journals created before all-candidate support
    // retain their existing variant identities. Extra candidates follow by round.
    public static string[] ResultFiles(DesignFlowJob job){
        var primary=job.files??new string[0];var all=job.candidateFiles??new string[0];
        if(all.Length==0)return primary;
        bool mapped=(job.primarySourceSlots??new int[0]).Length==primary.Length && primary.Length>0;
        if((primary.Length!=job.expected && !mapped) || primary.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=primary.Length || primary.Any(f=>!all.Contains(f,StringComparer.OrdinalIgnoreCase)) || all.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=all.Length)throw new Exception("DesignFlow 候选文件归属或数量无效，未自动回填。");
        return primary.Concat(all.Where(f=>!primary.Contains(f,StringComparer.OrdinalIgnoreCase))).ToArray();
    }
    public static DesignFlowCandidate[] Candidates(DesignFlowJob job,string[] images){
        var files=ResultFiles(job);int batch=Math.Max(1,job.generationBatchSize);
        bool mapped=(job.primarySourceSlots??new int[0]).Length==job.files.Length && job.files.Length>0;
        if(job.deliveries==null || job.deliveries.Length!=job.expected || (!mapped && files.Length!=job.expected*batch) || images.Length!=files.Length)throw new Exception("原任务候选或回填信息不完整，未重新提交。");
        var all=job.candidateFiles??new string[0];var sources=job.candidateSourceSlots??new int[0];
        var ordinal=new int[job.expected];var answer=new List<DesignFlowCandidate>();
        for(int i=0;i<files.Length;i++){
            int source;
            if(i<job.files.Length)source=mapped?job.primarySourceSlots[i]:i;
            else{
                int asset=Array.FindIndex(all,f=>String.Equals(f,files[i],StringComparison.OrdinalIgnoreCase));
                // Old journals store complete fixed groups in job order. Check
                // the primary mapping before interpreting this legacy layout.
                if(sources.Length==all.Length && asset>=0)source=sources[asset];
                else{
                    if(all.Length!=job.expected*batch || Enumerable.Range(0,job.expected).Any(n=>!String.Equals(job.files[n],all[n*batch],StringComparison.OrdinalIgnoreCase)))throw new Exception("原任务缺少可信候选归属，未自动回填。");
                    source=asset/batch;
                }
            }
            if(source<0||source>=job.expected)throw new Exception("原任务候选归属无效，未自动回填。");
            int taskIndex=DeliveryIndex(job,source),requested=GenerationBatch.Count(Json.Str(job.deliveries[source],"count",job.expected.ToString()));
            if(taskIndex>requested || ordinal[source]>=batch)throw new Exception("原任务候选编号无效，未自动回填。");
            int variant=taskIndex+requested*ordinal[source]++;
            var delivery=Json.Object(Json.Encode(job.deliveries[source]));
            delivery["count"]=requested*batch;delivery["index"]=variant;delivery["taskIndex"]=taskIndex;
            delivery["candidateRequestId"]=job.requestId;delivery["candidateSlot"]=i+1;
            int archived=Array.FindIndex(all,f=>String.Equals(f,files[i],StringComparison.OrdinalIgnoreCase));
            int slot=(job.candidateSlots??new int[0]).Length==all.Length && archived>=0?job.candidateSlots[archived]:i+1;
            answer.Add(new DesignFlowCandidate{slot=slot,index=variant,image=images[i],delivery=delivery});
        }
        if(ordinal.Any(n=>n!=batch && (!mapped || n!=0)) || answer.Select(c=>c.index).Distinct().Count()!=answer.Count || answer.Select(c=>c.slot).Distinct().Count()!=answer.Count || answer.Select(c=>Convert.ToInt32(c.delivery["count"])).Distinct().Count()!=1)throw new Exception("原任务候选组或编号不完整，未自动回填。");
        return answer.OrderBy(c=>c.index).ToArray();
    }
    public void MarkCandidateDelivered(DesignFlowJob job,int slot){
        int total=job.expected*Math.Max(1,job.generationBatchSize);
        if(slot<1||slot>total)throw new ArgumentOutOfRangeException("slot");
        job.candidateDelivered=(job.candidateDelivered??new int[0]).Concat(new[]{slot}).Distinct().ToArray();
        if(slot<=job.expected)job.delivered=(job.delivered??new int[0]).Concat(new[]{slot}).Distinct().ToArray();
        if(job.candidateDelivered.Length==total)job.state="delivered";
        else if(job.state!="partial-failed" && job.state!="running" && job.state!="download-incomplete")job.state="downloaded";
        Save(job);
    }
    public void MarkDelivered(DesignFlowJob job,int index){job.delivered=job.delivered.Concat(new[]{index}).Distinct().ToArray();job.state=job.delivered.Length==job.expected?"delivered":"downloaded";Save(job);}
}
}
