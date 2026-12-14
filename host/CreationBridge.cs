using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace PSAICanvas {
public sealed partial class FillBar {
    string activeCreationScene="";
    FlowithState creationFlowithCatalog;
    DateTime creationFlowithCatalogAt;
    CreationSettingsLeases creationSettingsLeases;
    void RememberCreationCatalog(FlowithState state){creationFlowithCatalog=state;creationFlowithCatalogAt=DateTime.UtcNow;}
    object CreationResultView(FillResult result){
        if(!ResultAvailable(result))return new{id=result.Id,image="",filled=Json.Bool(result.Meta,"creationFilled"),unavailable=true,message="原结果文件暂不可用；历史已保留，可恢复原任务，不会重新生成。"};
        var preview=Json.Object(Json.Encode(VariantPreview.FullPreview(ResultPath(result),result.Meta)));
        return new{id=result.Id,image=Json.Str(preview,"image"),filled=Json.Bool(result.Meta,"creationFilled"),unavailable=false,message="",feedback="",parentVersion=Json.Str(result.Meta,"creationParentVersion"),requestId=Json.Str(result.Meta,"creationRequestId"),captureFile=Json.Str(result.Meta,"creationCaptureFile"),prompt=result.Prompt};
    }
    async Task<object> CreationAction(string action,Dictionary<string,object> data){
        if(action=="configuration"){
            var source=Json.Object(Json.Encode(settings));CreationSettingsLease lease=null;
            string countKey=Json.Str(source,"generationChannel")=="flowith"?"flowithCount":Json.Str(source,"generationChannel")=="designflow"?"designflowCount":"apiCount";
            source[countKey]=Convert.ToString(GenerationBatch.Count(data.ContainsKey("count") && data["count"]!=null?Convert.ToString(data["count"]):Json.Str(source,countKey,"1")));
            var view=Json.Object(Json.Encode(CreationConfiguration.Read(source,creationFlowithCatalog,creationFlowithCatalogAt,DateTime.UtcNow)));
            if(Json.Bool(data,"freeze")){
                if(creationSettingsLeases==null)creationSettingsLeases=new CreationSettingsLeases();
                lease=creationSettingsLeases.Create(source,apiKey,Json.Str(data,"sceneId"),Json.Str(data,"requestId"),DateTime.UtcNow);view["configurationId"]=lease.id;
            }
            return view;
        }
        if(action=="release-configuration"){if(creationSettingsLeases!=null)creationSettingsLeases.Release(Json.Str(data,"configurationId"),Json.Str(data,"sceneId"),Json.Str(data,"requestId"));return true;}
        if(action=="cancel"){if(job!=null && activeCreationScene==Json.Str(data,"sceneId"))job.Cancel();return true;}
        if(action=="visual"){
            if(placing || capturingReference)throw new Exception("PS 正在读取或写入，未覆盖本轮视觉引用。");
            capturingReference=true;UpdateBridgeActivity();try{var snapshot=FillCapture.CaptureReference(FilePath("temp"),2048);return new{image=Json.Str(snapshot,"dataUrl"),meta=snapshot};}finally{capturingReference=false;UpdateBridgeActivity();}
        }
        if(action=="capture"){
            if(job!=null || placing || capturingReference)throw new Exception("请等待当前读图或生成结束。");
            capturingReference=true;UpdateBridgeActivity();
            try{
                await Task.Yield();var capture=Json.Bool(data,"freeze")?FillCapture.CaptureForGeneration(FilePath("temp"),"auto",""):FillCapture.CaptureCreation(FilePath("temp"),Json.Str(data,"kind","current"));
                var process=Process.GetProcessesByName("Photoshop").FirstOrDefault();
                if(process==null)throw new Exception("Photoshop 已关闭，未绑定引用。");
                ((Dictionary<string,object>)capture["meta"])["photoshopSession"]=PhotoshopSession(process);return capture;
            }finally{capturingReference=false;UpdateBridgeActivity();}
        }
        string scene=Json.Str(data,"sceneId");if(scene.Length==0)throw new Exception("缺少画面编号。");
        if(action=="settlement")return CreationRequestStatus(scene,Json.Str(data,"requestId"),Convert.ToInt32(Json.Str(data,"expectedCount","0")));
        if(action=="recover")return await RecoverCreationRequestCore(scene,Json.Str(data,"requestId"),data.ContainsKey("expectedCount")?Convert.ToInt32(data["expectedCount"]):0);
        if(action=="generate"){
            return await CreationSubmissionBoundary.Run(async submissionStarting=>{
            if(creationSettingsLeases==null)throw new Exception("本次生成配置缺失，未改用当前设置提交。");
            var configuration=creationSettingsLeases.Take(Json.Str(data,"configurationId"),scene,Json.Str(data,"requestId"),DateTime.UtcNow);
            var capture=data["capture"] as Dictionary<string,object>;if(capture==null)throw new Exception("画面引用快照缺失。");
            // Snapshot metadata is copied: results cannot mutate the source target.
            capture=Json.Object(Json.Encode(capture));
            string version=Json.Str(data,"versionId");
            if(version.Length>0 && !Json.Bool(data,"useCurrentBase")){var result=CreationOwnedResult(scene,version);RequireCreationResultAvailable(result);capture["image"]=CreationEditBase(result,capture);capture["preview"]=Json.Str(Json.Object(Json.Encode(VariantPreview.FullPreview(ResultPath(result),result.Meta))),"image");}
            ((Dictionary<string,object>)capture["meta"])["creationParentVersion"]=version;
            ((Dictionary<string,object>)capture["meta"])["creationRequestId"]=Json.Str(data,"requestId");
            ((Dictionary<string,object>)capture["meta"])["creationCaptureFile"]=Json.Str(data,"captureFile");
            var frozen=configuration.settings;
            string requestedCount=Json.Str(frozen,Json.Str(frozen,"generationChannel")=="flowith"?"flowithCount":Json.Str(frozen,"generationChannel")=="designflow"?"designflowCount":"apiCount","1");
            if(data.ContainsKey("count") && data["count"]!=null && GenerationBatch.Count(Convert.ToString(data["count"]))!=GenerationBatch.Count(requestedCount))throw new Exception("本次张数与已确认配置不符，未提交生图。");
            activeCreationScene=scene;try{return await RunGeneration(new Dictionary<string,object>{{"prompt",Json.Str(data,"prompt")},{"colorIntentUserRequest",Json.Str(data,"colorIntentUserRequest")},{"mode","auto"},{"promptMode","direct"},{"count",requestedCount},{"countExplicit",true},{"references",Json.Array(data,"references")}},capture,scene,null,frozen,configuration.key,default(System.Threading.CancellationToken),submissionStarting);}finally{activeCreationScene="";}
            });
        }
        if(action=="results"){
            var known=Json.Array(data,"known").Select(x=>x as Dictionary<string,object>).Where(x=>x!=null).GroupBy(x=>Json.Str(x,"id")).ToDictionary(g=>g.Key,g=>g.Last());
            return results.Where(r=>Json.Str(r.Meta,"creationId")==scene && (!known.ContainsKey(r.Id) || Json.Bool(known[r.Id],"filled")!=Json.Bool(r.Meta,"creationFilled") || Json.Bool(known[r.Id],"unavailable")!=!ResultAvailable(r))).Select(CreationResultView).ToArray();
        }
        var chosen=CreationOwnedResult(scene,Json.Str(data,"versionId"));
        if(action=="fill" || action=="review"){
            RequireCreationResultAvailable(chosen);
            if(PropertiesLocked)throw new Exception("PS 正在读取或写入，结果已保留，请稍后重试回填。");
            placing=true;UpdateBridgeActivity();
            try{
                var process=Process.GetProcessesByName("Photoshop").FirstOrDefault();
                if(process==null || Json.Str(chosen.Meta,"photoshopSession")!=PhotoshopSession(process))throw new Exception("原Photoshop会话已结束，未回填到其他文档。");
                if(action=="review" && !Json.Bool(chosen.Meta,"creationFilled"))throw new Exception("该版本尚未回填，请先回填PS。");
                if(!Json.Bool(chosen.Meta,"creationFilled")){
                    // Separate new layer, never enqueue in the normal auto-place poller.
                    var placementMeta=new Dictionary<string,object>(chosen.Meta);placementMeta["variantCount"]=1;placementMeta["variant"]=1;chosen.Meta["layerId"]=FillCapture.Place(ResultPath(chosen),placementMeta,true);
                    chosen.Meta["creationFilled"]=true;chosen.Meta["placementState"]="creation-filled";chosen.Pending=false;SaveResults();
                }
                var ownedLayers=results.Where(r=>Json.Str(r.Meta,"creationId")==scene && Json.Bool(r.Meta,"creationFilled") && r.Meta.ContainsKey("layerId")).Select(r=>Convert.ToInt32(r.Meta["layerId"])).ToArray();
                if(action=="fill")FillCapture.PresentCreationVersion(chosen.Meta,Convert.ToInt32(chosen.Meta["layerId"]),ownedLayers);
                else FillCapture.ValidateCreationVersion(chosen.Meta,Convert.ToInt32(chosen.Meta["layerId"]),ownedLayers);
                // Return the actual original document after insertion, not the prompt
                // or the pre-composite model response. Retry does not place twice.
                try{var snapshot=FillCapture.CaptureReference(FilePath("temp"),4096,Convert.ToInt32(chosen.Meta["docId"]));return new{filled=true,image=Json.Str(snapshot,"dataUrl"),id=chosen.Id};}
                catch(Exception){return new{filled=true,image="",id=chosen.Id};}
            }finally{placing=false;UpdateBridgeActivity();}
        }
        throw new Exception("未知创作操作。");
    }
    bool ResultAvailable(FillResult result){try{return File.Exists(ResultPath(result));}catch(ArgumentException){return false;}catch(NotSupportedException){return false;}}
    void RequireCreationResultAvailable(FillResult result){if(!ResultAvailable(result))throw new Exception("原结果文件暂不可用，未回填或改用其它底图。请恢复原文件或查询原任务；历史预览仍保留。");}
    object CreationRequestStatus(string scene,string request,int expected){
        var recovery=new CreationRecovery(scene,request,expected);
        var apiStore=new ApiResponseJournal(folder);foreach(var b in apiStore.Batches())recovery.Api(b,apiStore);
        foreach(string channel in new[]{"designflow-jobs","flowith-jobs"}){
            string root=Path.Combine(folder,channel);if(!Directory.Exists(root))continue;
            foreach(string path in Directory.GetFiles(root,"job.json",SearchOption.AllDirectories)){
                try{string json=File.ReadAllText(path);if(channel=="designflow-jobs")recovery.DesignFlow(Json.Serializer().Deserialize<DesignFlowJob>(json));else recovery.Flowith(Json.Serializer().Deserialize<FlowithJob>(json));}
                catch(Exception error){if(!(error is IOException) && !(error is ArgumentException) && !(error is InvalidOperationException))throw;recovery.errors.Add("有任务记录暂不可读，未判为全部完成。");}
            }
        }
        recovery.Results(results.Where(ResultAvailable));return recovery.View();
    }
    Task<object> RecoverCreationRequest(string scene,string request){return RecoverCreationRequestCore(scene,request,0);}
    async Task<object> RecoverCreationRequestCore(string scene,string request,int expected){
        historyFile.RequireWritable();
        Guid id;if(!Guid.TryParse(request,out id))throw new Exception("原请求编号无效，未重新提交。");
        if(job!=null || placing || capturingReference)throw new Exception("请等待当前任务结束后查询原结果。");
        var recovery=new CreationRecovery(scene,request,expected);job=new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10));UpdateBridgeActivity();
        try{
            var apiStore=new ApiResponseJournal(folder);
            foreach(var b in apiStore.Batches().Where(b=>b.deliveries.Any(d=>CreationDeliveryMatches(d,scene,request)))){
                await RecoverApiResponses(apiStore,b,job.Token,recovery.errors);recovery.Api(b,apiStore);
            }
            string desRoot=Path.Combine(folder,"designflow-jobs");var desStore=new DesignFlowJobs(folder);
            if(Directory.Exists(desRoot))foreach(string path in Directory.GetFiles(desRoot,"job.json",SearchOption.AllDirectories)){
                var original=Json.Serializer().Deserialize<DesignFlowJob>(File.ReadAllText(path));
                if(original==null || original.deliveries==null || !original.deliveries.Any(d=>CreationDeliveryMatches(d,scene,request)))continue;
                try{var images=await Task.Run(()=>desStore.Recover(original,job.Token));await DeliverDesignFlowCandidates(desStore,original,images,job.Token);}
                catch(OperationCanceledException){throw;}
                catch(Exception error){recovery.errors.Add(error.Message);}
                finally{recovery.DesignFlow(original);}
            }
            string flowRoot=Path.Combine(folder,"flowith-jobs");var flowStore=new FlowithJobs(folder);
            if(Directory.Exists(flowRoot))foreach(string path in Directory.GetFiles(flowRoot,"job.json",SearchOption.AllDirectories)){
                var original=Json.Serializer().Deserialize<FlowithJob>(File.ReadAllText(path));if(original==null || !CreationDeliveryMatches(original.delivery,scene,request))continue;
                flowStore.ReopenMissingDelivery(original.requestId,index=>results.Any(r=>Json.Str(r.Meta,"creationId")==scene && Json.Str(r.Meta,"creationRequestId")==request && Json.Str(r.Meta,"batchId")==Json.Str(original.delivery,"batchId") && Json.Str(r.Meta,"variant")==index.ToString() && ResultAvailable(r)));
                original=flowStore.Load(original.requestId);
                if(original.state=="delivered"){recovery.Flowith(original);continue;}
                try{
                    var images=await Task.Run(()=>flowStore.Recover(original.requestId,job.Token));
                    await flowStore.DeliverRecovered(original.requestId,images,job.Token,candidate=>DeliverGenerated(candidate.index,new[]{candidate.image},job.Token,candidate.delivery));
                }catch(OperationCanceledException){throw;}
                catch(Exception error){recovery.errors.Add(error.Message);}
                finally{recovery.Flowith(flowStore.Load(original.requestId));}
            }
            recovery.Results(results.Where(r=>r.Meta!=null && Json.Str(r.Meta,"creationId")==scene && Json.Str(r.Meta,"creationRequestId")==request && ResultAvailable(r)));return recovery.View();
        }finally{job.Dispose();job=null;UpdateBridgeActivity();}
    }
    static bool CreationDeliveryMatches(Dictionary<string,object> delivery,string scene,string request){
        if(delivery==null)return false;var meta=CodexRpc.GetObject(delivery,"meta");return meta!=null && Json.Str(meta,"creationId")==scene && Json.Str(meta,"creationRequestId")==request;
    }
    FillResult CreationOwnedResult(string scene,string id){var result=results.FirstOrDefault(r=>r.Id==id && Json.Str(r.Meta,"creationId")==scene);if(result==null)throw new Exception("这张结果不属于当前画面，未执行回填。");return result;}
    string CreationEditBase(FillResult result,Dictionary<string,object> capture){
        var meta=(Dictionary<string,object>)capture["meta"];int w=Convert.ToInt32(meta["pixelWidth"]),h=Convert.ToInt32(meta["pixelHeight"]);
        var bounds=Json.Array(meta,"bounds");var placement=Json.Array(result.Meta,result.Meta.ContainsKey("placementBounds")?"placementBounds":"bounds");
        // Reconstruct at the capture pixel grid, including the protected source.
        using(var sourceStream=new MemoryStream(Convert.FromBase64String(Json.Str(capture,"image").Split(',')[1])))
        using(var source=Image.FromStream(sourceStream))using(var patch=Image.FromFile(ResultPath(result)))
        using(var bitmap=new Bitmap(w,h))using(var g=Graphics.FromImage(bitmap))using(var output=new MemoryStream()){
            g.DrawImage(source,0,0,w,h);g.DrawImage(patch,new RectangleF((float)(Convert.ToDouble(placement[0])-Convert.ToDouble(bounds[0])),(float)(Convert.ToDouble(placement[1])-Convert.ToDouble(bounds[1])),(float)(Convert.ToDouble(placement[2])-Convert.ToDouble(placement[0])),(float)(Convert.ToDouble(placement[3])-Convert.ToDouble(placement[1]))));bitmap.Save(output,ImageFormat.Png);return ApiClient.DataUrl(output.ToArray());
        }
    }
}
}
