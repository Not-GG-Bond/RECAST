using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
// Journal contains local IDs and local delivery context, never credentials or signed URLs.
public sealed class FlowithJob {
    public string requestId,canvasId,marker,state,created,accountId,lastStage,lastErrorCode,updatedAt,pausedAt;
    public int expected;
    public string[] cardIds=new string[0],files=new string[0];
    public Dictionary<string,object> delivery;
    // Explicit source slots are required for old multi-card requests: a failed
    // sibling must never renumber the remaining images or their frozen target.
    public FlowithCardResult[] cardResults=new FlowithCardResult[0];
    public Dictionary<string,string> legacyFilesByCardId;
}
public sealed class FlowithCardResult {
    public int slot;
    public string cardId,status,file,error,deliveryError;
    public bool delivered;
}
public sealed class FlowithRecoveredImage {
    public int slot,index;
    public string image;
    public Dictionary<string,object> delivery;
}
public sealed class FlowithJobs {
    internal Action Downloading;
    readonly string root;
    readonly object gate=new object();
    public FlowithJobs(string profile){root=Path.Combine(profile,"flowith-jobs");}
    string FileFor(string id){Guid parsed;if(!Guid.TryParseExact(id,"N",out parsed))throw new Exception("Flowith 任务编号无效。");return Path.Combine(root,id,"job.json");}
    void Save(FlowithJob job){lock(gate){job.updatedAt=DateTime.UtcNow.ToString("o");var file=FileFor(job.requestId);Directory.CreateDirectory(Path.GetDirectoryName(file));string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";File.WriteAllText(temp,Json.Encode(job));Json.CommitFile(temp,file);}}
    public FlowithJob Load(string id){return Json.Serializer().Deserialize<FlowithJob>(File.ReadAllText(FileFor(id)));}
    public object[] List(){if(!Directory.Exists(root))return new object[0];var list=new List<object>();foreach(var file in Directory.GetFiles(root,"job.json",SearchOption.AllDirectories))try{var j=Json.Serializer().Deserialize<FlowithJob>(File.ReadAllText(file));list.Add(new {requestId=j.requestId,state=j.state,created=j.created,count=j.expected,found=(j.cardIds??new string[0]).Length,saved=(j.cardResults??new FlowithCardResult[0]).Count(r=>r!=null&&File.Exists(r.file)),failed=(j.cardResults??new FlowithCardResult[0]).Count(r=>r!=null&&Terminal(r.status))});}catch{}return list.OrderByDescending(x=>Json.Str(Json.Object(Json.Encode(x)),"created")).ToArray();}
    public static void ValidateInputs(FlowithModelInfo model,int references){
        if(model==null)throw new Exception("Flowith 所选模型已不在官方目录中，请重新选择。");
        if(references>0 && model.supportsImageInput==false)throw new Exception("此模型不支持图片输入。");
        // Upstream imageRequest only enforces maxReferenceImages when declared.
        // Missing means no published limit, not zero; never invent a numeric cap.
        if(model.maxReferenceImages.HasValue && references>model.maxReferenceImages.Value)throw new Exception("此模型最多接受 "+model.maxReferenceImages.Value+" 张图片；本次含主图、选区上下文、扩图锚点、范围蒙版和用户参考图共 "+references+" 张，请减少参考图或换模型。");
    }
    internal static string[] WriteReferences(string directory,string[] images){
        Directory.CreateDirectory(directory);var files=new List<string>();
        try{for(int i=0;i<images.Length;i++){string image=images[i];
            byte[] body=ApiClient.ReferenceBytes(image);string mime=image.Substring(5,image.IndexOf(';')-5);
            string ext=mime=="image/png"?"png":mime=="image/webp"?"webp":"jpg";
            string file=Path.Combine(directory,"reference-"+i+"."+ext);files.Add(file);File.WriteAllBytes(file,body);
        }return files.ToArray();}
        catch{foreach(string file in files)try{File.Delete(file);}catch{}throw;}
    }
    public static Dictionary<string,object> Snapshot(Dictionary<string,object> settings){
        var result=new Dictionary<string,object>(settings);
        if(Json.Str(settings,"generationChannel","api")=="flowith"){
            if(string.IsNullOrWhiteSpace(Json.Str(settings,"flowithModel")))throw new Exception("请先选择 Flowith 模型。");
            result["imageModel"]=Json.Str(settings,"flowithModel");result["refine"]=false;
        }
        if(Json.Str(settings,"generationChannel","api")=="designflow"){result["imageModel"]=Json.Str(settings,"designflowModel");result["refine"]=false;}return result;
    }
    public FlowithJob Create(string canvas,int count,Dictionary<string,object> delivery,string accountId=null){
        Guid id;if(!Guid.TryParse(canvas,out id))throw new Exception("Flowith 官方会话当前画布不可用，未提交生成；请先检查账号连接。");
        var job=new FlowithJob {requestId=Guid.NewGuid().ToString("N"),canvasId=id.ToString(),expected=count,accountId=accountId,created=DateTime.UtcNow.ToString("o"),state="prepared",delivery=delivery};job.marker="RECAST-"+job.requestId;Save(job);return job;
    }
    // Must be called once for a new request only. An interrupted request can never enter here again.
    public string[] Submit(FlowithJob job,string prompt,string model,string ratio,string size,string[] images,CancellationToken token,bool allowCredits=false,Action submissionStarting=null){
        if(job.state!="prepared")throw new Exception("该任务已开始提交，请恢复查询，不能重复提交。");
        token.ThrowIfCancellationRequested();
        if(!allowCredits)FlowithCowork.VerifyUnlimited(model,1,job.accountId);
        var dir=Path.GetDirectoryName(FileFor(job.requestId));var refs=new List<string>();bool sendStarted=false;
        try{
        refs.AddRange(WriteReferences(dir,images));
        // Exact same arguments feed dry-run and image. Guard precedes all remote uploads.
        var preview=FlowithCowork.Preflight(prompt,model,ratio,size,job.expected,refs,job.canvasId);
        if(allowCredits)FlowithCowork.EnforceCostProtection(preview,true);token.ThrowIfCancellationRequested();
        var args=FlowithCowork.ImageArgs(prompt,model,ratio,size,job.expected,refs,job.canvasId);
        args.AddRange(new[]{"--bound-account",job.accountId});
        if(!allowCredits)args.Add("--unlimited");
        else args.AddRange(new[]{"--credit-budget",preview.estimatedCredits.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)});
        args.AddRange(new[]{"--title",job.marker,"--group",job.marker,"--no-wait"});
        // Durable before placeCards/upload/sendAll, not after the final CLI JSON.
        job.state="submitting";job.lastStage="submit";job.lastErrorCode=null;Save(job);
        // Finish fallible local journal writes before claiming the shared send
        // boundary. A failed journal/claim must never consume the move snapshot.
        token.ThrowIfCancellationRequested();if(submissionStarting!=null)submissionStarting();sendStarted=true;
            var result=FlowithCowork.ParseObject(FlowithCowork.Run(args,180000,false,token));
            var cards=Json.Array(result,"cards").OfType<Dictionary<string,object>>().Where(c=>Json.Str(c,"kind")=="image").ToArray();
            job.cardIds=cards.Select(c=>Json.Str(c,"id")).Where(id=>id.Length>0).Distinct().ToArray();job.state=job.cardIds.Length==job.expected?"running":"uncertain";Save(job);
            return Poll(job,token);
        }catch(OperationCanceledException){job.state=!sendStarted?"not-submitted":job.state=="submitting"&&job.cardIds.Length==0?"uncertain":"stopped-local";Save(job);throw;}
        catch{
            if(!sendStarted&&job.state!="prepared"){job.state="not-submitted";job.lastStage="preflight";job.lastErrorCode="PREFLIGHT_FAILED";Save(job);throw;}
            if(job.state=="prepared"){job.lastStage="preflight";job.lastErrorCode="PREFLIGHT_FAILED";Save(job);throw;}
            if(job.state=="failed"){job.lastErrorCode="REMOTE_FAILED";Save(job);throw;}
            bool unknown=job.lastStage=="submit";
            if(unknown)job.state="uncertain";
            job.lastErrorCode=unknown?"SUBMIT_ACK_UNKNOWN":job.lastStage=="download"?"DOWNLOAD_INCOMPLETE":"QUERY_INCOMPLETE";Save(job);
            throw new Exception(unknown?"Flowith 提交回执未完整返回；请恢复查询原任务，不会重复提交。":job.lastStage=="download"?"Flowith 原任务已完成，但图片未完整下载；请恢复原任务继续取图，不会重新生成。":"Flowith 原任务查询未完成；已保留原任务编号，请恢复查询，不会重新生成。");
        }
        finally{foreach(var file in refs)try{File.Delete(file);}catch{}}
    }
    public string[] Recover(string id,CancellationToken token){
        token.ThrowIfCancellationRequested();var job=Load(id);
        if(job.expected>1){
            try{return RecoverBatch(job,token);}
            catch(OperationCanceledException){PauseRecovery(job);throw;}
        }
        if(job.files.Length==job.expected && job.files.All(File.Exists))return job.files.Select(f=>ApiClient.DataUrl(File.ReadAllBytes(f))).ToArray();
        try{return Poll(job,token);}
        catch(OperationCanceledException){
            // This stops only the local read/download. The remote request may
            // still be running; retain its exact identity and frozen delivery.
            PauseRecovery(job);throw;
        }
    }
    void PauseRecovery(FlowithJob job){job.state="recovery-paused";job.pausedAt=DateTime.UtcNow.ToString("o");job.lastErrorCode="RECOVERY_PAUSED";Save(job);}
    static bool Terminal(string status){return status=="failed" || status=="cancelled" || status=="canceled" || status=="skipped";}
    static bool Archived(FlowithCardResult result){return result.status=="finished" && !string.IsNullOrEmpty(result.file) && File.Exists(result.file);}
    static FlowithCardResult[] OrderedResults(FlowithJob job){
        var records=job.cardResults??new FlowithCardResult[0];
        if(job.expected<1 || job.expected>4 || records.Length!=job.expected || records.Any(r=>r==null || r.slot<1 || r.slot>job.expected) || records.Select(r=>r.slot).Distinct().Count()!=job.expected || records.Where(r=>!string.IsNullOrEmpty(r.cardId)).GroupBy(r=>r.cardId).Any(g=>g.Count()>1))throw new Exception("Flowith 原任务卡片归属不完整，未自动回填或重新提交。");
        if(records.Where(Archived).Select(r=>Path.GetFullPath(r.file)).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=records.Count(Archived))throw new Exception("Flowith 不同原卡片关联同一文件，未自动回填。");
        return records.OrderBy(r=>r.slot).ToArray();
    }
    static int TitleSlot(FlowithJob job,string title){
        for(int i=1;i<=job.expected;i++)if(title==job.marker+" "+i)return i;
        return 0;
    }
    // Only the legacy multi-card journal needs this path. Current generation
    // still submits one separately journaled card per variant.
    string[] RecoverBatch(FlowithJob job,CancellationToken token){
        if(string.IsNullOrWhiteSpace(job.accountId))throw new Exception("原任务缺少绑定账号，未切换账号或重新提交。");
        if((job.cardResults??new FlowithCardResult[0]).Length==0){
            var oldIds=job.cardIds??new string[0];var oldFiles=job.files??new string[0];
            bool fullIds=oldIds.Length==job.expected && oldIds.All(s=>!string.IsNullOrWhiteSpace(s)) && oldIds.Distinct().Count()==job.expected;
            if(oldIds.Length==job.expected && !fullIds)throw new Exception("Flowith 原任务卡片编号重复或无效，未自动回填。");
            job.cardResults=Enumerable.Range(1,job.expected).Select(i=>new FlowithCardResult{slot=i,status="unknown"}).ToArray();
            // Old Poll overwrote ACK order with each query order. These arrays
            // prove only file -> card ID, never card ID -> variant slot. Preserve
            // that association, then confirm numbered titles with a read-only look.
            job.legacyFilesByCardId=new Dictionary<string,string>();
            if(fullIds && oldFiles.Length==job.expected)for(int i=0;i<job.expected;i++)if(File.Exists(oldFiles[i]))job.legacyFilesByCardId[oldIds[i]]=oldFiles[i];
            Save(job);
        }
        var records=OrderedResults(job);
        if(records.Any(r=>!Archived(r) && !Terminal(r.status))){
            var view=QueryOriginal(job,token);
            var cards=Json.Array(view,"cards").OfType<Dictionary<string,object>>().Where(c=>Json.Str(c,"kind")=="image" && (Json.Str(c,"title")==job.marker || TitleSlot(job,Json.Str(c,"title"))>0)).ToArray();
            if(cards.Length>job.expected || cards.Any(c=>string.IsNullOrWhiteSpace(Json.Str(c,"id"))) || cards.Select(c=>Json.Str(c,"id")).Distinct().Count()!=cards.Length)throw new Exception("Flowith 原任务卡片匹配不唯一，未自动回填。");
            // Validate the entire response before changing any slot or file.
            var assignments=new Dictionary<int,Dictionary<string,object>>();
            foreach(var card in cards){
                string id=Json.Str(card,"id");int numbered=TitleSlot(job,Json.Str(card,"title"));
                var known=records.FirstOrDefault(r=>r.cardId==id);int slot=known!=null?known.slot:numbered;
                if(slot==0 || numbered>0 && slot!=numbered || assignments.ContainsKey(slot) || records.Any(r=>r.slot==slot && !string.IsNullOrEmpty(r.cardId) && r.cardId!=id))throw new Exception("Flowith 原任务卡片与原方案编号不符，未自动回填。");
                assignments.Add(slot,card);
            }
            foreach(var entry in assignments){
                var r=records[entry.Key-1];if(Archived(r) || Terminal(r.status))continue;r.cardId=Json.Str(entry.Value,"id");r.status=Json.Str(entry.Value,"status","unknown");r.error=Terminal(r.status)?"原卡片状态："+r.status:null;
                string oldFile;if(r.status=="finished" && job.legacyFilesByCardId!=null && job.legacyFilesByCardId.TryGetValue(r.cardId,out oldFile) && File.Exists(oldFile))r.file=oldFile;
            }
            if(records.Where(Archived).Select(r=>Path.GetFullPath(r.file)).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=records.Count(Archived))throw new Exception("Flowith 旧归档文件归属重复，未自动回填。");
            job.cardIds=records.Where(r=>!string.IsNullOrEmpty(r.cardId)).Select(r=>r.cardId).ToArray();Save(job);
        }
        foreach(var r in records){
            token.ThrowIfCancellationRequested();if(r.status!="finished" || Archived(r))continue;
            try{
                job.lastStage="download";Save(job);
                string dir=Path.Combine(Path.GetDirectoryName(FileFor(job.requestId)),"images","slot-"+r.slot);Directory.CreateDirectory(dir);
                var args=new List<string>{"save",r.cardId,"--canvas",job.canvasId,"--out",dir,"--json","--quiet","--bound-account",job.accountId};
                var saved=Json.Array(DownloadOriginal(job,args,token),"saved").OfType<Dictionary<string,object>>().ToArray();
                if(saved.Length!=1)throw new Exception("Flowith 原卡片下载数量无效。");
                string file=Json.Str(saved[0],"file");
                if(string.IsNullOrWhiteSpace(file) || !Path.GetFullPath(file).StartsWith(Path.GetFullPath(dir)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) || !File.Exists(file))throw new Exception("Flowith 原卡片下载文件无效。");
                // Persist every card before cancellation or the next download.
                r.file=file;r.error=null;Save(job);
            }catch(OperationCanceledException){throw;}
            catch(Exception error){r.error=error.Message;Save(job);}
        }
        var ready=records.Where(Archived).ToArray();job.files=ready.Select(r=>r.file).ToArray();
        bool failed=records.Any(r=>Terminal(r.status)),pending=records.Any(r=>!Archived(r) && !Terminal(r.status));
        job.state=pending?"partial-pending":failed?"partial-failed":records.All(r=>r.delivered)?"delivered":"downloaded";
        if(ready.Length==0 && !pending)job.state="failed";
        job.lastStage=pending && records.Any(r=>r.status=="finished" && !Archived(r))?"download":"recovered";
        job.lastErrorCode=pending?"RECOVERY_INCOMPLETE":failed?"REMOTE_FAILED":null;job.pausedAt=null;Save(job);
        if(ready.Length==0)throw new Exception(failed?"Flowith 原任务未有可取回的成功图片；失败项已记录，未重新提交。":"Flowith 原任务尚无已完成图片，请稍后恢复原任务；未重新提交。");
        return ready.Select(r=>ApiClient.DataUrl(File.ReadAllBytes(r.file))).ToArray();
    }
    public static FlowithRecoveredImage[] Candidates(FlowithJob job,string[] images){
        var delivery=job.delivery;if(delivery==null)throw new Exception("原任务缺少回填上下文。");
        int first=Convert.ToInt32(Json.Str(delivery,"index","0")),count=Convert.ToInt32(Json.Str(delivery,"count","0"));
        if(first<1 || count<1 || count>4 || first+job.expected-1>count)throw new Exception("原任务方案序号或总数无效，未自动回填。");
        var ready=job.expected==1?new[]{new FlowithCardResult{slot=1,status="finished",delivered=job.state=="delivered"}}:OrderedResults(job).Where(Archived).ToArray();
        if(images.Length!=ready.Length)throw new Exception("原任务图片与归档序号不符，未自动回填。");
        return ready.Select((r,i)=>{if(r.delivered)return null;var context=Json.Object(Json.Encode(delivery));context["index"]=first+r.slot-1;return new FlowithRecoveredImage{slot=r.slot,index=first+r.slot-1,image=images[i],delivery=context};}).Where(c=>c!=null).ToArray();
    }
    public void ReopenMissingDelivery(string id,Func<int,bool> available){
        var job=Load(id);int first=Convert.ToInt32(Json.Str(job.delivery,"index","0"));if(first<1)throw new Exception("原任务交付序号无效。");
        bool changed=false;
        if(job.expected==1){if(job.state=="delivered" && !available(first)){job.state="downloaded";changed=true;}}
        else foreach(var r in OrderedResults(job))if(r.delivered && !available(first+r.slot-1)){r.delivered=false;changed=true;}
        if(changed){if(job.state=="delivered")job.state="downloaded";Save(job);}
    }

    public void MarkRecoveredDelivered(string id,int slot){
        var job=Load(id);if(job.expected==1){if(slot!=1)throw new ArgumentOutOfRangeException("slot");MarkDelivered(id);return;}
        var records=OrderedResults(job);var r=records.SingleOrDefault(v=>v.slot==slot);
        if(r==null || !Archived(r))throw new Exception("原任务方案尚未下载，不能标记为已交付。");
        r.delivered=true;r.deliveryError=null;if(records.All(v=>v.delivered))job.state="delivered";Save(job);
    }
    public async Task DeliverRecovered(string id,string[] images,CancellationToken token,Func<FlowithRecoveredImage,Task> deliver){
        var failures=new List<int>();
        foreach(var candidate in Candidates(Load(id),images)){
            try{
                token.ThrowIfCancellationRequested();await deliver(candidate);
                // A failed/cancelled local compose stays retryable; only mark
                // after the result consumer has durably accepted this slot.
                MarkRecoveredDelivered(id,candidate.slot);
            }catch(OperationCanceledException){PauseRecovery(Load(id));throw;}
            catch(Exception error){
                failures.Add(candidate.index);var job=Load(id);
                if(job.expected>1){OrderedResults(job).Single(r=>r.slot==candidate.slot).deliveryError=error.Message;if(job.state!="partial-failed"&&job.state!="partial-pending")job.state="delivery-incomplete";}
                job.lastErrorCode="DELIVERY_INCOMPLETE";Save(job);
            }
        }
        if(failures.Count>0)throw new Exception("Flowith 方案 "+string.Join("、",failures)+" 尚未保存；其它成功方案已保留，可恢复原任务重试，未重新生成。");
    }
    Dictionary<string,object> QueryOriginal(FlowithJob job,CancellationToken token){
        job.lastStage="query";Save(job);
        for(int attempt=0;;attempt++)try{
            var view=FlowithCowork.ParseObject(FlowithCowork.Run(new[]{"look",job.marker,"--canvas",job.canvasId,"--kind","image","--json","--quiet","--bound-account",job.accountId},30000,false,token));
            job.lastErrorCode=null;Save(job);return view;
        }catch(OperationCanceledException){throw;}
        catch{
            // Only read-only look is retried. Never image/send/retry/vary.
            job.lastErrorCode="QUERY_INCOMPLETE";Save(job);
            if(attempt>=2)throw new Exception("Flowith 原任务暂时无法查询，已保留任务；请稍后恢复，不会重复生成。");
            if(token.WaitHandle.WaitOne(500*(attempt+1)))token.ThrowIfCancellationRequested();
        }
    }
    Dictionary<string,object> DownloadOriginal(FlowithJob job,IList<string> args,CancellationToken token){
        if(Downloading!=null)Downloading();
        // Save only reads the acknowledged cards. A transient CDN failure must
        // not force a new generation or discard an already-paid result.
        for(int attempt=0;;attempt++)try{
            var result=FlowithCowork.ParseObject(FlowithCowork.Run(args,120000,false,token));
            job.lastErrorCode=null;Save(job);return result;
        }catch(OperationCanceledException){throw;}
        catch{
            job.lastErrorCode="DOWNLOAD_INCOMPLETE";Save(job);
            if(attempt>=2)throw new Exception("Flowith 原图下载暂未完成；请恢复原任务继续下载，不会重新生成。");
            if(token.WaitHandle.WaitOne(500*(attempt+1)))token.ThrowIfCancellationRequested();
        }
    }
    string[] Poll(FlowithJob job,CancellationToken token){
        var clock=System.Diagnostics.Stopwatch.StartNew();
        do {
            token.ThrowIfCancellationRequested();
            // look never sends/retries/varies. Filter by exact unique title, not fuzzy prompt matches.
            if(string.IsNullOrWhiteSpace(job.accountId))throw new Exception("原任务缺少绑定账号，已停止恢复，未切换账号或重新提交。");
            var view=QueryOriginal(job,token);
            var cards=Json.Array(view,"cards").OfType<Dictionary<string,object>>().Where(c=>Json.Str(c,"kind")=="image" && (Json.Str(c,"title")==job.marker || Enumerable.Range(1,job.expected).Any(n=>Json.Str(c,"title")==job.marker+" "+n))).ToArray();
            if(cards.Length>job.expected)throw new Exception("Flowith 原任务标识匹配不唯一，已停止自动处理。");
            job.cardIds=cards.Select(c=>Json.Str(c,"id")).ToArray();Save(job);
            if(cards.Any(c=>Json.Str(c,"status")=="failed")){job.state="failed";Save(job);throw new Exception("Flowith 原任务有失败结果；未重新提交。可稍后恢复获取已完成图片。");}
            if(cards.Length==job.expected && cards.All(c=>Json.Str(c,"status")=="finished")){
                job.lastStage="download";Save(job);
                var dir=Path.Combine(Path.GetDirectoryName(FileFor(job.requestId)),"images");Directory.CreateDirectory(dir);
                var args=new List<string>{"save"};args.AddRange(job.cardIds);args.AddRange(new[]{"--canvas",job.canvasId,"--out",dir,"--json","--quiet","--bound-account",job.accountId});
                var saved=DownloadOriginal(job,args,token);
                var files=Json.Array(saved,"saved").OfType<Dictionary<string,object>>().Select(c=>Json.Str(c,"file")).ToArray();
                if(files.Length!=job.expected || files.Any(f=>!Path.GetFullPath(f).StartsWith(Path.GetFullPath(dir)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!File.Exists(f)))throw new Exception("Flowith 结果下载不完整，未提交新任务。");
                job.files=files;job.state="downloaded";job.lastStage="downloaded";job.lastErrorCode=null;job.pausedAt=null;Save(job);return files.Select(f=>ApiClient.DataUrl(File.ReadAllBytes(f))).ToArray();
            }
            job.state=cards.Length==job.expected?"running":"uncertain";Save(job);
            if(cards.Length<job.expected)throw new Exception("Flowith 提交结果不确定，已找到 "+cards.Length+"/"+job.expected+" 张原卡片；未补提，请稍后恢复查询。");
            if(token.WaitHandle.WaitOne(2000))token.ThrowIfCancellationRequested();
        }while(clock.Elapsed<TimeSpan.FromMinutes(8));
        throw new Exception("Flowith 原任务仍在运行；请稍后恢复，不会重复提交。");
    }
    public void MarkDelivered(string id){var job=Load(id);job.state="delivered";Save(job);}
}
}
