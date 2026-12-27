using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
namespace PSAICanvas {
public sealed partial class FillBar {
    async Task<object> RunGeneration(Dictionary<string,object> data,Dictionary<string,object> frozenCapture=null,string creationId="",MoveRepairWork moveWork=null,Dictionary<string,object> frozenSettings=null,string frozenApiKey=null,CancellationToken parentToken=default(CancellationToken),Action creationSubmissionStarting=null) {
                if(linkInbox!=null || linkApplying)throw new InvalidOperationException("请先结束接收图片，未提交生成。");
                historyFile.RequireWritable();configFile.RequireWritable();
                if(!startupMode.AllowPaidRequests)throw new Exception("启动隔离测试不提交生图或付费请求。");
                string chatRequestId=Json.Str(data,"chatRequestId");
                if(chatRequestId.Length>0 && (chatRequestId!=chatGenerationId || chatGenerationRequest==null || chatGenerationRequest.Task.IsCompleted))throw new Exception("这次对话生图请求已失效，请重新点击直接生图。");
                bool parallel=frozenCapture==null && creationId.Length==0 && chatRequestId.Length==0 && Json.Str(data,"workflow").Length==0;
                if(capturingReference || placing || !AcceptsNext || (!parallel && this.job!=null))throw new Exception("已有读图、载入或生成任务正在执行。");
                string workflowId=Json.Str(data,"workflow");
                bool moveRepair=workflowId==MoveRepairSession.WorkflowId && moveWork!=null && frozenCapture!=null && moveWork.requestId==Json.Str((Dictionary<string,object>)frozenCapture["meta"],"moveRepairId");
                Action submissionStarting=moveRepair?moveWork.submissionStarting:creationId.Length>0?creationSubmissionStarting:null;
                if(workflowId.Length>0 && workflowId!=StainlessWorkflow.Id && !ProductWorkflow.Supports(workflowId) && !moveRepair)throw new Exception("该生图技能已不可用，请重新选择。");
                var workflow=workflowId==StainlessWorkflow.Id?new StainlessWorkflow(Json.Str(data,"prompt")):null;
                var productWorkflow=ProductWorkflow.Supports(workflowId)?new ProductWorkflow(workflowId,Json.Str(data,"prompt")):null;
                string requestedCount=Json.Str(data,"count","1");
                bool countExplicit=GenerationBatch.IsCountExplicit(requestedCount,data.ContainsKey("countExplicit") && data["countExplicit"] is bool?(bool?)data["countExplicit"]:null);
                int count=GenerationBatch.ResolveCount(requestedCount,countExplicit,false,workflow!=null);
                if(productWorkflow!=null)count=productWorkflow.Count(requestedCount,countExplicit);
                // Automatic range detection can turn a single default request
                // into four expansion variants. Reserve that time up front.
                int maximumCount=countExplicit?count:4;
                var references=ReferenceInput.Read(data);
                string mode=workflow!=null || productWorkflow!=null?"material":Json.Str(data,"mode");if(mode.Length==0)mode="auto";
                bool expand=mode=="expand";
                string instruction=Json.Str(data,"prompt").Trim();
                string promptMode=chatRequestId.Length>0 || productWorkflow!=null || moveRepair?"direct":Json.Str(data,"promptMode","direct");
                if(promptMode!="direct" && promptMode!="codex")throw new Exception("请选择直接生图或智能理解模式。");
                // Snapshot before the first await; later chat changes apply to
                // the next request, never to an already accepted batch.
                var promptPreferences=promptMode=="codex"?CodexPromptPreferences.Read(folder):null;
                var inputSettings=frozenSettings??settings;
                if(expand && Json.Bool(data,"smartOutpaint")){
                    inputSettings=new Dictionary<string,object>(inputSettings);
                    inputSettings["generationChannel"]="api";
                    if(!string.Equals(Json.Str(inputSettings,"baseUrl").TrimEnd('/'),ModelCatalog.DefaultBaseUrl,StringComparison.OrdinalIgnoreCase)){
                        var profile=Json.Array(inputSettings,"apiProfiles").Select(x=>Json.Object(Json.Encode(x))).FirstOrDefault(x=>string.Equals(Json.Str(x,"baseUrl").TrimEnd('/'),ModelCatalog.DefaultBaseUrl,StringComparison.OrdinalIgnoreCase));
                        if(profile==null || Json.Str(profile,"sealedKey").Length==0)throw new Exception("扩图需要内置 API，请先配置密钥。未提交请求。");
                        frozenApiKey=ApiProfiles.Credential("api-profile-unlock",profile);
                        foreach(string field in new[]{"baseUrl","apiModelCatalog","geminiPath","geminiExtra","extra","imageProtocol"}){
                            if(profile.ContainsKey(field))inputSettings[field]=profile[field];else inputSettings.Remove(field);
                        }
                    }
                    if(string.IsNullOrWhiteSpace(frozenApiKey??apiKey))throw new Exception("请先填写内置 API 密钥。未提交扩图请求。");
                    inputSettings["imageModel"]=ModelCatalog.Banana3;inputSettings["imageProtocol"]="gemini";
                    requestedCount="2";
                    count=maximumCount=2;countExplicit=true;
                }
                // apiRouting is a migration/catalog hint, not proof that the user's API is valid.
                // Normal API settings are allowed to generate directly after the user saves an
                // address, model, protocol and key; the real endpoint/key validation below remains
                // the source of truth and produces the provider's actual error if it fails.
                if(workflow==null && Json.Str(inputSettings,"generationChannel","api")=="api")
                    ApiClient.ValidateSettings(inputSettings);
                var snapshot=workflow!=null?new Dictionary<string,object>(inputSettings):FlowithJobs.Snapshot(inputSettings);
                string key=frozenApiKey??apiKey;ColorPreset.Selected(snapshot);
                if(workflow==null && string.IsNullOrEmpty(Json.Str(snapshot,"imageModel")))throw new Exception("先在设置里填写图片模型和 API 地址。");
                string batchOutputDirectory=ResultStorage.Prepare(snapshot,folder);
                var captureProcess=Process.GetProcessesByName("Photoshop").FirstOrDefault(p=>PhotoshopWindow.Find(p.Id,photoshop)!=IntPtr.Zero);
                if(captureProcess==null)throw new Exception("请先打开 Photoshop 文档。");
                IntPtr captureWindow=PhotoshopWindow.Find(captureProcess.Id,photoshop);
                string captureCaption=PhotoshopWindow.Title(captureWindow);
                string captureTitle=DocumentTitleKey(captureCaption);
                bool explicitCrop=expand && Json.Bool(data,"smartOutpaint") && frozenCapture==null && chatRequestId.Length==0 && workflowId.Length==0;
                var captureStart=Stopwatch.StartNew();
                var run=new RunState{client=Convert.ToInt32(Json.Str(data,"client","0")),parallel=parallel,source=CancellationTokenSource.CreateLinkedTokenSource(parentToken)};
                var job=run.source;bool acquired=false;string displaySlot="";
                flow.Value=run;runs.Add(run);
                batchCurrent=0;batchTotal=maximumCount;batchSaved=0;currentBatchId="";batchFailure="";
                generationProgress.Start(maximumCount);
                job.CancelAfter(TimeSpan.FromMinutes(10*maximumCount+2));jobClock.Restart();resolutionInfo="";Status(expand?"正在识别扩展空白与原图…":"正在读取画面并识别编辑范围…","capture");
                var activeJob=job;
                IProgress<bool> downloadProgress=new Progress<bool>(ignored=>{
                    if(runs.Contains(run) && !activeJob.IsCancellationRequested && run.step=="generate")Status("正在下载生成结果…","download");
                });
                Action downloading=()=>downloadProgress.Report(true);
                try {
                if(creationId.Length==0)CollapseEditor();
                CompleteChatGeneration(chatRequestId);
                    await Task.Yield();
                    // Accept pixels and the exact mask, then release only that
                    // selection before any network/channel initialization. Frozen
                    // creation references use their saved proof, never a new capture.
                    bool cropSent=false,reportedBusy=false,rejected=false,interrupted=false;
                    Func<CaptureAccess> access=()=>{
                        var state=CaptureAccessNow(captureTitle);
                        if(state!=CaptureAccess.Ready && state!=CaptureAccess.InputHeld)interrupted=true;
                        return state;
                    };
                    Func<bool> preview=()=>PhotoshopWindow.IsMain(captureWindow,captureProcess.Id) && CropCommit.IsPreview(PhotoshopWindow.Title(captureWindow),captureTitle);
                    Func<bool> commit=()=>{
                        bool verified=CropCommit.CanUseToolProof(explicitCrop,rejected,canvasWindow==captureWindow,canvasFlags,canvasTitle,captureTitle,(long)(DateTime.UtcNow-canvasObservedAt).TotalMilliseconds)
                            && captureStart.ElapsedMilliseconds<3000 && !reportedBusy;
                        bool sent=CropCommit.Dispatch(captureWindow,captureTitle,()=>{
                            IntPtr front=GetForegroundWindow();
                            return !job.IsCancellationRequested && access()==CaptureAccess.Ready &&
                                CropCommit.CanDispatch(explicitCrop,(front==captureWindow || front==Handle) && PhotoshopWindow.IsMain(captureWindow,captureProcess.Id),
                                    PhotoshopEditingState.AllowsCrop(PhotoshopEditingState.Inspect((uint)captureProcess.Id),focusGuard.IsFocused),
                                    !interrupted && !closing && !preparingUpdate,captureStart.ElapsedMilliseconds);
                        },verified?captureCaption:null);
                        if(sent || !reportedBusy)WindowStateLog("crop confirm: "+(sent?"queued":preview()?"guarded":"no matching preview"));
                        reportedBusy=true;cropSent=sent;return sent;
                    };
                    var captured=frozenCapture??await CaptureWaiter.Capture(
                        ()=>{
                            rejected=false;
                            if(explicitCrop){
                                try{Photoshop.ProbeCropAccess();}
                                catch(PhotoshopBusyException ex){rejected=Photoshop.IsRejectedCall(ex.InnerException as System.Runtime.InteropServices.COMException);throw;}
                            }
                            return FillCapture.CaptureForGeneration(FilePath("temp"),mode,instruction);
                        },
                        access,text=>Status(text,"canvas"),job.Token,900,explicitCrop?commit:null,preview);
                    if(cropSent)WindowStateLog("crop confirm: canvas read");
                    var meta=(Dictionary<string,object>)captured["meta"];
                    if(frozenCapture==null)meta["photoshopSession"]=PhotoshopSession(captureProcess);
                    string selectionRelease=await FillCapture.CompleteSelectionRelease(meta,()=>captureProcess.HasExited?"":PhotoshopSession(captureProcess),job.Token);
                    NormalizationLog("selection","release",new{state=selectionRelease,frozen=frozenCapture!=null});
                    if(selectionRelease=="busy" || selectionRelease=="failed")Status("画面与蒙版已保存；PS 暂未取消选区，继续使用本次快照生成","capture");
                    run.document=Json.Str(meta,"docName");run.targetLabel=LinkTargetLabel(meta);
                    if(CanReserveDisplay && parallel && !explicitCrop && ColorPreset.Selected(snapshot)=="none" && !job.IsCancellationRequested && access()==CaptureAccess.Ready)
                        displaySlot=CreateDisplaySlot(meta);
                    if(creationId.Length==0 && !moveRepair && chatRequestId.Length==0){
                        try{await Task.Run(()=>StoreSnapshot(run.key,references),job.Token);
                        recoveryDrafts[run.key]=new {referenceCount=references.Length,workflow=workflowId,receipt=run.key,document=run.document,prompt=instruction,model=Json.Str(snapshot,"imageModel"),count=count,created=DateTime.Now.ToString("s")};SaveRunDrafts();}
                        catch(OperationCanceledException){throw;}
                        catch(Exception e){WindowStateLog("draft snapshot: "+SafeLog.Error(e));}
                    }
                    job.CancelAfter(Timeout.Infinite); // Queue time does not consume the generation deadline.
                    run.captured=true;run.waiting=slots.CurrentCount==0;
                    Status(run.waiting?"排队中 · 已保存本次画面":"已读取画面","prepare");
                    await slots.WaitAsync(job.Token);acquired=true;run.waiting=false;
                    job.CancelAfter(TimeSpan.FromMinutes(10*maximumCount+2));job.Token.ThrowIfCancellationRequested();
                    Status("正在准备图片…","prepare");
                    string mentionFullPreview=Json.Str(captured,"preview");
                    if(mentionFullPreview.Length>0 || Json.Bool(meta,"global"))RememberMentionPreview(mentionFullPreview.Length>0?mentionFullPreview:Json.Str(captured,"image"));
                    if(creationId.Length>0){meta["creationId"]=creationId;meta["placementState"]="creation-preview";}
                    if(workflow!=null){
                        if(Json.Str(snapshot,"generationChannel","api")=="designflow"){
                            var skillState=await Task.Run(()=>DesignFlow.ReadState(Json.Str(snapshot,"designflowCli")));
                            workflow.ConfigureDreamina(snapshot,skillState);
                        }else{
                            workflow.Configure(snapshot);
                        }
                    }
                    FlowithModelInfo flowithModel=null;DesignFlowState designflowState=null;
                    bool designflowChannel=Json.Str(snapshot,"generationChannel")=="designflow";
                    string designflowCanvas=null;
                    if(designflowChannel){
                        designflowState=await Task.Run(()=>DesignFlow.ReadState(Json.Str(snapshot,"designflowCli")));
                        if(!designflowState.available)throw new Exception(designflowState.message);
                        var desModel=designflowState.models.FirstOrDefault(m=>m.id==Json.Str(snapshot,"imageModel") && m.supported);
                        if(desModel==null)throw new Exception("DesignFlow 所选模型未提供完整可用规格，请重新选择。");
                        flowithModel=desModel.capabilities;
                        designflowCanvas=await Task.Run(()=>DesignFlow.ResolveTaskCanvas(designflowState,Json.Str(snapshot,"designflowCanvas"),Json.Str(snapshot,"designflowCli"),job.Token));
                    }
                    if(Json.Str(snapshot,"generationChannel","api")=="flowith"){
                        var state=await Task.Run(()=>FlowithCowork.ReadState(Json.Str(snapshot,"flowithAccountId")));RememberCreationCatalog(state);
                        if(!state.loggedIn)throw new Exception("请先在设置中连接 Flowith。");
                        flowithModel=(state.models??new FlowithModelInfo[0]).FirstOrDefault(m=>m.id==Json.Str(snapshot,"imageModel"));
                        FlowithJobs.ValidateInputs(flowithModel,0);
                    }
                    bool fullImage=Json.Bool(meta,"global");
                    bool emptyUserPrompt=string.IsNullOrWhiteSpace(instruction);
                    bool generativeFill=emptyUserPrompt && !fullImage && !Json.Bool(meta,"expand") && references.Length==0 && workflow==null && productWorkflow==null && !moveRepair;
                    if(emptyUserPrompt)instruction=fullImage?"根据当前整张画面进行自然、协调的整体优化，保持原有主体身份、结构、标识和构图，改善整体画面质量，不额外添加或移除无关内容。":Json.Bool(meta,"expand")?"自然延续原图，补全扩展画布的空白区域，匹配原图透视、光照、纹理与背景，保持已有主体和构图不变。":GenerationPromptBatch.DefaultSelectionInstruction;
                    string reference=(string)captured["image"],mask=(string)captured["mask"];
                    var plan=GenerationPlan.Create(snapshot,Convert.ToInt32(meta["pixelWidth"]),Convert.ToInt32(meta["pixelHeight"]),flowithModel);
                    plan.ConfigureRequestColorIntent(data,instruction,creationId.Length>0,moveRepair);
                    plan.smartOutpaint=Json.Bool(data,"smartOutpaint");
                    plan.sourceSize=workflow!=null && Json.Str(snapshot,"resolution")!="4K";plan.material=workflow!=null;
                    plan.objectEdit=productWorkflow!=null || moveRepair;
                    plan.outpaintOverlap=Json.Bool(meta,"autoExpand")?OutpaintContext.DefaultOverlap:0;
                    plan.ConfigureCapturedSelection(meta);
                    var captureBounds=Json.Array(meta,"bounds");
                    if(captureBounds.Length==4)plan.canvasEdges=new[]{Convert.ToDouble(captureBounds[0])<=0?"left":"",Convert.ToDouble(captureBounds[1])<=0?"top":"",Convert.ToDouble(captureBounds[2])>=Convert.ToDouble(meta["docWidth"])?"right":"",Convert.ToDouble(captureBounds[3])>=Convert.ToDouble(meta["docHeight"])?"bottom":""}.Where(edge=>edge.Length>0).ToArray();
                    resolutionInfo="参考 "+plan.width+"×"+plan.height+" · 请求 "+plan.label;Status(fullImage?"已识别全图调整，正在准备整张画面…":Json.Bool(meta,"expand")?"已识别扩图补白，正在准备画面…":"已识别选区修改，正在准备画面…");
                    plan.applyUserPreset=ColorPreset.Selected(snapshot)==ColorPreset.Id;
                    var prepared=await ProcessImages("prepare",new[]{reference},mask,plan,null,Json.Bool(meta,"autoExpand"),fullImage,job.Token);
                    bool edgeFill=prepared.Context!=null && Json.Bool(prepared.Context,"isEdgeFill"),expanding=Json.Bool(meta,"autoExpand") || edgeFill;
                    if(expanding)generativeFill=false;
                    count=GenerationBatch.ResolveCount(requestedCount,countExplicit,expanding,workflow!=null);
                    if(productWorkflow!=null){if(expanding)throw new Exception("产品编辑技能不执行扩图，请关闭技能后使用智能扩图。");count=productWorkflow.Count(requestedCount,countExplicit);}
                    batchTotal=count;
                    // No milestones are completed before the final range/count
                    // is known, so changing the total cannot move progress back.
                    if(count!=maximumCount)generationProgress.Start(count);
                    generationProgress.Complete("capture");
                    if(!parallel)Post(new{effectiveBatchCount=count});
                    plan.manualEdgeFill=edgeFill && !Json.Bool(meta,"autoExpand");
                    bool sharedOutput=creationId.Length==0 && (count>1 || (designflowChannel && flowithModel!=null && flowithModel.generationBatchSize>1));
                    plan.CheckPlacementSize(expanding,sharedOutput,plan.sourceSize || (expanding && plan.smartOutpaint && !plan.manualEdgeFill) || (!expanding && !fullImage && plan.selectionFeatherFraction<=0));
                    if(expanding){
                        plan.selectionFeatherFraction=0;
                        if(string.IsNullOrEmpty(prepared.Mask))throw new Exception("扩图共享蒙版未准备完成，请重新生成。");
                        mask=prepared.Mask;plan.outpaintOverlap=OutpaintContext.OverlapFraction(prepared.Context);
                        meta["edgeFill"]=edgeFill;meta["outpaintOverlap"]=plan.outpaintOverlap;
                    }else if(plan.selectionContextFraction>0){
                        if(prepared.Context==null || !prepared.Context.ContainsKey("selectionContextFraction") || Convert.ToDouble(prepared.Context["selectionContextFraction"])!=plan.selectionContextFraction)throw new Exception("选区上下文未准备完成，请重新生成。");
                        // Keep the original capture, not a model-sized/re-encoded
                        // prepared mask. PS remains authoritative for holes/edges.
                        meta["selectionFeatherFraction"]=0;
                        meta["selectionContextFraction"]=plan.selectionContextFraction;
                        if(prepared.Context.ContainsKey("selectionTransition"))meta["selectionTransition"]=prepared.Context["selectionTransition"];
                    }
                    bool flowithChannel=Json.Str(snapshot,"generationChannel","api")=="flowith";
                    string channelMask=(expanding || Json.Bool(snapshot,"sendMask",true)) && !fullImage?prepared.Images[1]:null;
                    int contextReferenceLimit=Json.Str(snapshot,"imageModel")=="seedream-5-pro"?10:12;
                    bool hasContextImageRoom=!fullImage && !expanding && references.Length<=contextReferenceLimit;
                    string fullSceneContext=Json.Str(captured,"preview");
                    bool useFullSceneContext=hasContextImageRoom && fullSceneContext.StartsWith("data:image/",StringComparison.Ordinal);
                    // Skip the extra zoomed-in selection detail crop during empty-prompt
                    // Generative Fill or Remove-Product (would leak removed object pixels)
                    // or when the cropped primary frame is already compact (<=1280px).
                    bool punchMaskHole=generativeFill || (productWorkflow!=null && productWorkflow.Id==ProductWorkflow.Remove && !fullImage && !expanding);
                    bool compactPrimaryFrame=plan.width<=1536 && plan.height<=1536;
                    bool useSelectionContext=hasContextImageRoom && !punchMaskHole && !compactPrimaryFrame && prepared.SelectionContext.Length>0;
                    bool useExpansionAnchor=expanding;
                    if(flowithChannel || designflowChannel){
                        var contextSlots=ReferenceBudget.Contexts(references.Length,flowithModel.maxReferenceImages,String.IsNullOrEmpty(channelMask)?0:1,!fullImage&&!expanding&&fullSceneContext.StartsWith("data:image/",StringComparison.Ordinal)&&fullSceneContext!=prepared.Images[0],expanding||(!fullImage&&!punchMaskHole&&!compactPrimaryFrame&&prepared.SelectionContext.Length>0&&prepared.SelectionContext!=prepared.Images[0]&&prepared.SelectionContext!=fullSceneContext));
                        useFullSceneContext=contextSlots[0];useSelectionContext=!expanding&&contextSlots[1];useExpansionAnchor=expanding&&contextSlots[1];
                    }
                    string primaryInputImage=punchMaskHole && !string.IsNullOrEmpty(channelMask)?await Task.Run(()=>ApiClient.PunchSelectionHole(prepared.Images[0],channelMask),job.Token):prepared.Images[0];
                    var inputImages=new[]{primaryInputImage}.Concat(references.Select(r=>r.DataUrl)).Concat(useFullSceneContext?new[]{fullSceneContext}:new string[0]).Concat(useSelectionContext?new[]{prepared.SelectionContext}:new string[0]).Concat(useExpansionAnchor?new[]{string.IsNullOrEmpty(prepared.DetailAnchor)?reference:prepared.DetailAnchor}:new string[0]).ToArray();
                    if(flowithChannel || designflowChannel){
                        inputImages=await Task.Run(()=>ApiClient.ReferenceEditImages(inputImages,channelMask),job.Token);
                        // Include the appended range guide in the actual provider limit.
                        FlowithJobs.ValidateInputs(flowithModel,inputImages.Length);
                    }
                    Func<string,Task<string>> legacyRefine=null;
                    if(productWorkflow==null && !moveRepair && creationId.Length==0 && chatRequestId.Length==0 && Json.Bool(snapshot,"refine",true) && !string.IsNullOrWhiteSpace(Json.Str(snapshot,"textModel")))legacyRefine=text=>{
                        Status("正在理解修改要求 · 你可以继续编辑","refine");
                        string guided=ReferenceInput.Guide(text,references,fullImage);
                        if(useFullSceneContext || useSelectionContext)guided=SelectionContext.AppendInstruction(guided,useFullSceneContext?references.Length+2:0,useSelectionContext?references.Length+(useFullSceneContext?3:2):0);
                        return api.Refine(snapshot,key,guided,new[]{reference}.Concat(references.Select(r=>r.DataUrl)).Concat(useFullSceneContext?new[]{fullSceneContext}:new string[0]).Concat(useSelectionContext?new[]{prepared.SelectionContext}:new string[0]).ToArray(),job.Token);
                    };
                    if(promptMode=="codex")Status("Codex 正在结合画面理解要求 · 同步对话模型与推理强度 · 你可以继续编辑","refine");
                    var promptBatch=await GenerationPromptBatch.Prepare(new CodexPromptPlanner(folder),promptPreferences,promptMode,instruction,reference,references,fullImage,expanding,count,workflow,legacyRefine,job.Token,useSelectionContext,useFullSceneContext,useFullSceneContext?fullSceneContext:null,useSelectionContext?prepared.SelectionContext:null,productWorkflow,generativeFill);
                    var understanding=promptBatch.Understanding;
                    generationProgress.Complete("prepare");
                    string batchId=Guid.NewGuid().ToString("N");currentBatchId=batchId;
                    // One small immutable background per batch. Panel previews
                    // later combine it with the final saved patch using files
                    // only, including after a user color preset is applied.
                    try {
                        string fullPreview=Json.Str(captured,"preview");
                        meta["previewBaseFile"]=VariantPreview.SaveBackground(batchOutputDirectory,batchId,fullPreview.Length>0?fullPreview:reference);
                        if(fullPreview.Length==0 || !meta.ContainsKey("previewBounds"))meta["previewBounds"]=meta["bounds"];
                        meta["previewVersion"]=1;
                    }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(OutOfMemoryException){}
                    var batchPrompts=promptBatch.Prompts;
                    if(flowithChannel || designflowChannel){
                        string rectangleGuide=prepared.Context==null?null:Json.Str(prepared.Context,"rectangleGuide");
                        batchPrompts=batchPrompts.Select(text=>ApiClient.ReferenceEditPrompt(text,channelMask,rectangleGuide,generativeFill)).ToArray();
                    }
                    var deliveries=Enumerable.Range(1,count).Select(i=>new Dictionary<string,object>{
                        {"plan",Json.Encode(plan)},{"meta",new Dictionary<string,object>(meta)},{"settings",new Dictionary<string,object>(snapshot)},
                        {"reference",reference},{"mask",mask},{"batchId",batchId},{"output",batchOutputDirectory},{"instruction",instruction},
                        {"promptMode",promptMode},{"expanding",expanding},{"fullImage",fullImage},{"count",count},{"index",i},
                        {"prompt",batchPrompts[i-1]},{"workflow",workflow!=null},{"workflowId",workflowId},{"userPrompt",Json.Str(data,"prompt")},
                        {"understandingModel",understanding==null?"":understanding.Model},{"understandingEffort",understanding==null?"":understanding.Effort}
                    }).ToArray();
                    var flowithRequests=new FlowithJob[count];var flowithJobs=new FlowithJobs(folder){Downloading=downloading};
                    var apiResponses=new ApiResponseJournal(folder);
                    var apiBatch=flowithChannel || designflowChannel?null:await Task.Run(()=>apiResponses.Prepare(deliveries),job.Token);
                    if(flowithChannel){
                        bool useFlowithCredits;
                        // Local reference files for dry-run; official --dry-run cannot upload.
                        string checkDir=Path.Combine(folder,"temp","flowith-preflight-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(checkDir);
                        try{
                            var checkRefs=FlowithJobs.WriteReferences(checkDir,inputImages);
                            useFlowithCredits=await Task.Run(()=>FlowithCowork.PreflightIndependentBatch(batchPrompts,Json.Str(snapshot,"imageModel"),plan.aspect,plan.size,count,checkRefs,Json.Str(snapshot,"flowithAccountId"),Json.Bool(snapshot,"flowithFreeMode",true),job.Token));
                        }finally{foreach(string f in Directory.GetFiles(checkDir))File.Delete(f);Directory.Delete(checkDir);}
                        job.Token.ThrowIfCancellationRequested();
                        snapshot["flowithAllowCredits"]=useFlowithCredits;
                        // Freeze the official current canvas only in this task's recovery journal.
                        // It is never persisted as a user/channel binding.
                        string taskCanvas=FlowithCowork.CurrentTaskCanvas(await Task.Run(()=>FlowithCowork.ReadState(Json.Str(snapshot,"flowithAccountId"))));
                        for(int i=0;i<count;i++)flowithRequests[i]=flowithJobs.Create(taskCanvas,1,deliveries[i],Json.Str(snapshot,"flowithAccountId"));
                    }
                    Status((creationId.Length>0?"创作结果仅预览 · ":"后台")+(count>1?"并行生成 ":"生成 ")+count+" 张"+(creationId.Length>0?" · 选择后回填PS":" · 首张自动回填 · 其他方案按需切换"),"generate");
                    if(designflowChannel){
                        var desStore=new DesignFlowJobs(folder){Downloading=downloading,StreamFirstGroup=true};
                        int candidateBatch=flowithModel.generationBatchSize>0?flowithModel.generationBatchSize:1;
                        batchTotal=count*candidateBatch;generationProgress.IncludeCandidates(batchTotal);
                        if(batchPrompts.Distinct().Count()==1 && !moveRepair){
                            var desJob=desStore.Create(designflowCanvas,Json.Str(snapshot,"designflowCli"),deliveries);
                            var desImages=await Task.Run(()=>desStore.Submit(desJob,batchPrompts[0],Json.Str(snapshot,"imageModel"),plan.aspect,plan.size,inputImages,job.Token,flowithModel.generationBatchSize>0?flowithModel.generationBatchSize:1,submissionStarting));
                            await DeliverDesignFlowCandidates(desStore,desJob,desImages,job.Token);
                        }else{
                            // Skills have four distinct prompts. Each official node
                            // is journaled separately, count=1. Official fixed
                            // candidates are exposed without submitting extra tasks.
                            var skillJobs=Enumerable.Range(0,count).Select(i=>desStore.Create(designflowCanvas,Json.Str(snapshot,"designflowCli"),new[]{deliveries[i]})).ToArray();
                            await GenerationBatch.Run<string[]>(count,(index,token)=>Task.Run(()=>desStore.Submit(skillJobs[index-1],batchPrompts[index-1],Json.Str(snapshot,"imageModel"),plan.aspect,plan.size,inputImages,token,flowithModel.generationBatchSize>0?flowithModel.generationBatchSize:1,submissionStarting),token),
                                async(index,images,token)=>{await DeliverDesignFlowCandidates(desStore,skillJobs[index-1],images,token);},job.Token);
                        }
                    }else await GenerationBatch.Run<string[]>(count,(index,token)=>
                        flowithChannel?Task.Run(()=>flowithJobs.Submit(flowithRequests[index-1],batchPrompts[index-1],Json.Str(snapshot,"imageModel"),plan.aspect,plan.size,inputImages,token,Json.Bool(snapshot,"flowithAllowCredits"),submissionStarting),token):
                        apiResponses.Request(apiBatch,index,()=>Task.Run(()=>api.Generate(snapshot,key,batchPrompts[index-1],inputImages,plan.size,token,expanding || Json.Bool(snapshot,"sendMask",true)?prepared.Images[1]:null,prepared.Context==null?null:Json.Str(prepared.Context,"rectangleGuide"),submissionStarting,downloading,address=>apiResponses.RememberDownload(apiBatch,index,address),generativeFill),token)),
                        async (index,images,token)=>{
                        await DeliverGenerated(index,images,token,deliveries[index-1]);
                        if(flowithRequests[index-1]!=null)flowithJobs.MarkDelivered(flowithRequests[index-1].requestId);
                    },job.Token);
                    // A provider can return a successful subset without throwing.
                    // Count primary request slots with usable files, not extra
                    // native candidates or the delegate's normal completion.
                    if(moveRepair)ConfirmMoveRepairResults(moveWork,batchId);
                    bool pendingBatch=results.Any(r=>r.Pending && Json.Str(r.Meta,"batchId")==batchId);
                    bool closedBatch=results.Any(r=>PendingPlacement.Detached(r) && Json.Str(r.Meta,"batchId")==batchId);
                    int smallerReturns=results.Count(r=>Json.Str(r.Meta,"batchId")==batchId && Json.Str(r.Meta,"resolutionWarning").Length>0);
                    Status(creationId.Length>0?"已保存 "+batchSaved+"/"+batchTotal+" 张 · 请在创作中预览并选择回填":pendingBatch?"已保存 "+batchSaved+"/"+batchTotal+" 张 · 空闲后自动回填":closedBatch?"有方案已暂停回填 · 已保存 "+batchSaved+"/"+batchTotal+" 张，已停止回填":"已保存 "+batchSaved+"/"+batchTotal+" 张"+(smallerReturns>0?" · "+smallerReturns+" 张未达到请求 "+plan.label:" · 已回填首张，在属性中切换"),creationId.Length>0?"saved":pendingBatch?"waiting":closedBatch?"saved":"complete");
                }catch(OperationCanceledException){throw;}
                catch(GenerationBatchException ex){
                    foreach(int failedIndex in ex.FailedIndices)for(int candidate=failedIndex;candidate<=batchTotal;candidate+=count)generationProgress.Fail(candidate);
                    batchFailure=ex.Message;if(key.Length>0)batchFailure=batchFailure.Replace(key,"[密钥已隐藏]");
                    foreach(var saved in results.Where(r=>Json.Str(r.Meta,"batchId")==currentBatchId))saved.Meta["batchFailure"]=batchFailure;
                    SaveResults();throw new Exception(BatchFailureStatus(),ex);
                }
                catch(Exception ex){throw new Exception("已保存 "+batchSaved+"/"+batchTotal+" 张；"+ex.Message+(batchSaved>0?" 已保存方案仍保留。":""));
                }finally{
                    EndSlotJob(displaySlot);
                    jobClock.Stop();runs.Remove(run);lastRun=run;
                    if(!closing && (run.userStopped || batchSaved>=batchTotal || !run.captured))try{ForgetDraft(run.key);}catch(Exception){WindowStateLog("task receipt cleanup deferred");}
                    if(acquired)slots.Release();job.Dispose();Status();
                    if(!closing && !IsDisposed)Post(new{interrupted=Interrupted()});
                }
                Tick(null,EventArgs.Empty);
                return results.Where(r=>Json.Str(r.Meta,"creationId")==creationId && Json.Str(r.Meta,"batchId")==currentBatchId).Select(r=>CreationResultView(r)).ToArray();
    }
    internal void ConfirmMoveRepairResults(MoveRepairWork work,string batchId){
        if(work.resultsSaved!=null)work.resultsSaved(results.Where(r=>r!=null && r.Meta!=null && Json.Str(r.Meta,"batchId")==batchId && ResultAvailable(r)).Select(r=>{int slot;return int.TryParse(Json.Str(r.Meta,"variant"),out slot)?slot:0;}).Distinct().ToArray());
    }
}
}
