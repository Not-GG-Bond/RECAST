using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
public sealed partial class FillBar {
    MoveRepairSession moveRepairSession;
    int moveRepairSelectionRevision;
    CancellationTokenSource moveRepairStop;
    CodexPromptPlanner moveRepairPlanner;
    Process MoveRepairProcess(){
        if(!startupMode.AllowPhotoshopReads)throw new Exception("隔离测试不访问 Photoshop。");
        var p=Process.GetProcessesByName("Photoshop").FirstOrDefault(x=>PhotoshopWindow.Find(x.Id,photoshop)!=IntPtr.Zero);
        if(p==null)throw new Exception("请先打开需要移动修复的 Photoshop 文档。");return p;
    }
    async Task<object> BeginMoveRepair(){
        if(job!=null || capturingReference || placing || moveRepairStop!=null)throw new Exception("当前有任务正在处理，请稍后选择移动修复。");
        LeaveMoveRepair();int selection=moveRepairSelectionRevision;
        var process=MoveRepairProcess();capturingReference=true;Status("正在保存移动前原画面…","capture");
        // No model call on skill selection. A failed new capture never leaves
        // the previous document's baseline eligible for this selection.
        moveRepairSession=null;
        try{
            await Task.Yield();var before=FillCapture.CaptureMoveRepair(FilePath("temp"),PhotoshopSession(process),false);
            var captured=await Task.Run(()=>MoveRepairSession.Begin(folder,before));
            if(selection!=moveRepairSelectionRevision)throw new OperationCanceledException("已离开移动修复，未恢复旧原图。");
            MoveRepairCheckpoint.Save(folder,captured,PhotoshopSession(process));moveRepairSession=captured;
            Status("原画面已保存 · 在 PS 抠出并移动产品，完成后点击生成","idle");
            return new{id=moveRepairSession.Id,documentId=before.documentId};
        }finally{capturingReference=false;Status();}
    }
    void LeaveMoveRepair(){moveRepairSelectionRevision++;moveRepairSession=null;MoveRepairCheckpoint.Clear(folder);}
    object RestoreMoveRepairDraft(object saved){
        var draft=saved==null?new Dictionary<string,object>():Json.Object(Json.Encode(saved));
        if(Json.Str(draft,"workflow")==MoveRepairSession.WorkflowId){
            // A repeated init carrying an older draft cannot borrow the live
            // session's authority or replace the currently selected baseline.
            if(moveRepairSession!=null && moveRepairSession.Id!=Json.Str(draft,"moveRepairSession")){
                draft["workflow"]="";draft["moveRepairSession"]="";return draft;
            }
            try{if(moveRepairSession==null){moveRepairSession=MoveRepairCheckpoint.Restore(folder,draft,PhotoshopSession(MoveRepairProcess()));if(moveRepairSession!=null)WindowStateLog("move-repair checkpoint restored; id="+moveRepairSession.Id);}}
            catch(Exception e){WindowStateLog("move-repair checkpoint unavailable: "+SafeLog.Error(e));moveRepairSession=null;}
            if(moveRepairSession==null){draft["workflow"]="";draft["moveRepairSession"]="";}
        }
        return draft;
    }
    object MoveRepairDraft(Dictionary<string,object> data){
        string workflow=Json.Str(data,"workflow"),id=Json.Str(data,"moveRepairSession");
        if(workflow==MoveRepairSession.WorkflowId && (moveRepairSession==null || id!=moveRepairSession.Id)){
            // A pending Begin or an unverified local draft is not resumable.
            workflow="";id="";
        }
        return new{prompt=Json.Str(data,"prompt"),count=Json.Str(data,"count","1"),countExplicit=GenerationBatch.IsCountExplicit(Json.Str(data,"count","1"),data.ContainsKey("countExplicit") && data["countExplicit"] is bool?(bool?)data["countExplicit"]:null),mode=Json.Str(data,"mode","auto"),workflow=workflow,promptMode=Json.Str(data,"promptMode","direct"),moveRepairSession=workflow==MoveRepairSession.WorkflowId?id:"",productSkillCounts=ProductSkillDraftCounts(data)};
    }
    static Dictionary<string,int> ProductSkillDraftCounts(Dictionary<string,object> data){
        // Preferences are not workflow/session authority. Keep only explicit
        // valid counts for the three skills, independently of ordinary count.
        var result=new Dictionary<string,int>();object value;
        var saved=data.TryGetValue("productSkillCounts",out value)?value as Dictionary<string,object>:null;
        if(saved!=null)foreach(string skill in new[]{ProductWorkflow.Remove,ProductWorkflow.Lighting,MoveRepairSession.WorkflowId})
            if(saved.TryGetValue(skill,out value) && value is int && (int)value>=1 && (int)value<=4)result[skill]=(int)value;
        return result;
    }
    void StopMoveRepair(){if(moveRepairStop!=null)moveRepairStop.Cancel();}
    void DisposeMoveRepair(){
        ReleaseResource("move-repair.cancel",StopMoveRepair);
        ReleaseResource("move-repair.planner",()=>{if(moveRepairPlanner!=null){var planner=moveRepairPlanner;moveRepairPlanner=null;planner.Dispose();}});
    }
    async Task<object> RunMoveRepair(Dictionary<string,object> data){
        historyFile.RequireWritable();configFile.RequireWritable();
        if(!startupMode.AllowPaidRequests)throw new Exception("隔离测试不提交模型请求。");
        if(job!=null || capturingReference || placing || moveRepairStop!=null)throw new Exception("当前有任务正在处理。");
        var session=moveRepairSession;
        if(session==null || Json.Str(data,"moveRepairSession")!=session.Id)throw new Exception("请重新选择移动修复，先自动保存移动前画面。");
        var snapshot=FlowithJobs.Snapshot(settings);string key=apiKey;
        // Validate & freeze the user's references/configuration before any await.
        var request=Json.Object(Json.Encode(data));var originalRefs=ReferenceInput.Read(request);
        int count=GenerationBatch.Count(Json.Str(data,"count","2"));
        var preferences=CodexPromptPreferences.Read(folder);var process=MoveRepairProcess();string psSession=PhotoshopSession(process);
        if(session.Read().photoshopSession!=psSession)throw new Exception("PS 会话已改变，请重新选择技能保存原图。");
        var stop=new CancellationTokenSource(TimeSpan.FromMinutes(12));moveRepairStop=stop;job=stop;jobClock.Restart();
        try{
            capturingReference=true;Status("正在读取移动后画面与产品图层…","capture");await Task.Yield();
            MoveRepairFrame after;
            try{after=FillCapture.CaptureMoveRepair(FilePath("temp"),psSession,true);}finally{capturingReference=false;}
            string beforeHistory=session.Read().beforeHistoryId;
            Func<bool> current=()=>!process.HasExited && PhotoshopSession(process)==psSession && FillCapture.MoveRepairStillCurrent(after,beforeHistory);
            Status("正在识别原位置 A 与新位置 B · 此步骤不提交生图","refine");
            if(moveRepairPlanner==null)moveRepairPlanner=new CodexPromptPlanner(folder);
            var work=await session.Prepare(after,new MoveRepairEvidence{operationId=Guid.NewGuid().ToString("N"),beforeHistoryId=beforeHistory,afterHistoryId=after.historyId,generateRequested=true},snapshot,
                async(images,token)=>{
                    const string contract="只分析这次移动，不生成图片。图片1是移动后画面，图片2是同文档移动前原图。判断是否为单个产品的纯平移（允许先抠图生成新图层，残留背景边）；保持人物手部、食物和接触物。不能确认唯一 A/B、存在缩放旋转/其它改动时 matched=false。仅输出 JSON，不要代码块：{\"matched\":true,\"objectCount\":1,\"ambiguous\":false,\"translationOnly\":true,\"protectedSubjectsIncluded\":false,\"sourceBox\":[0,0,1,1],\"destinationBox\":[0,0,1,1],\"source\":\"原位置及目标描述\",\"destination\":\"新位置描述\",\"instruction\":\"补A背景、融合B残边及接触光影的具体要求\"}。Box为相对整幅图0~1的left,top,right,bottom，略留匹配余量；不是编辑蒙版。protectedSubjectsIncluded表示被移动产品层是否包含手部/食物等不能改的主体，不能把它们当产品修复。";
                    var result=await moveRepairPlanner.Plan("比较移动前后，识别一个产品的 A/B。",images,preferences,token,null,new[]{"图片1：移动后编辑底图。","图片2：移动前原画面，仅用于辨认源位置。"},contract);
                    token.ThrowIfCancellationRequested();return await Task.Run(()=>MoveRepairGeometry.Build(MoveRepairGeneration.Decode(images[1]),after.png,after.layerPng,result.Prompt,token),token);
                },current,stop.Token,count,Json.Str(data,"prompt"));
            object output=null;
            var payload=await Task.Run(()=>MoveRepairGeneration.Request(request,work,originalRefs),stop.Token);
            var frozenCapture=await Task.Run(()=>MoveRepairGeneration.Capture(work,stop.Token),stop.Token);
            await session.SubmitTracked(work,current,async(accepted,token)=>{
                // RunGeneration owns the ordinary batch lifetime. Link the move
                // cancellation token without leaving an analysis job lock behind.
                job=null;
                output=await RunGeneration(payload,frozenCapture,"",accepted,snapshot,key,token);
            },stop.Token);
            return output;
        }finally{
            if(session.Read().submissionStarted){moveRepairSession=null;ReleaseResource("move-repair.checkpoint",()=>MoveRepairCheckpoint.Clear(folder));Post(new{moveRepairConsumed=session.Id});}
            capturingReference=false;if(job==stop)job=null;if(moveRepairStop==stop)moveRepairStop=null;stop.Dispose();jobClock.Stop();Status();
        }
    }
}
// Pure request construction is also used by the isolated integration checks.
// User reference numbering is never shifted by the added before snapshot.
public static class MoveRepairGeneration {
    internal static byte[] Decode(string image){return Convert.FromBase64String(image.Substring(image.IndexOf(',')+1));}
    public static Dictionary<string,object> Request(Dictionary<string,object> data,MoveRepairWork work,ReferenceInput[] references){
        var request=Json.Object(Json.Encode(data));int id=references.Select(r=>r.MentionId).DefaultIfEmpty(0).Max()+1;
        var items=Json.Array(data,"references").ToList();items.Add(new Dictionary<string,object>{{"name","移动前快照"},{"dataUrl",BeforeReference(work.beforeImage)},{"mentionId",id},{"role","composition"},{"source","upload"},{"note","移动前原图，仅辨认A的背景，不改变移动后B的产品位置；不是待编辑底图。"}});
        request["references"]=items.ToArray();request["workflow"]=MoveRepairSession.WorkflowId;request["promptMode"]="direct";request["mode"]="material";request["count"]=work.count;request["countExplicit"]=true;
        // Freeze only the submitted user text as colour intent. work.prompt
        // includes visual-analysis instructions, not permission to regrade.
        request["colorIntentUserRequest"]=Json.Str(data,"prompt");
        request["prompt"]=work.prompt+"\n@参考图"+id+" 是本次移动前快照；其余用户参考按原编号使用。";
        ReferenceInput.Read(request);return request;
    }
    static string BeforeReference(string data){
        // Keep the lossless full-resolution before on disk. This supplementary
        // model reference can be smaller; it never controls matching or return geometry.
        byte[] png=Decode(data);using(var stream=new MemoryStream(png))using(var image=System.Drawing.Image.FromStream(stream)){
            double scale=Math.Min(1,2048.0/Math.Max(image.Width,image.Height));
            if(scale==1 && png.Length<=12*1024*1024)return data;
            using(var bitmap=new System.Drawing.Bitmap(Math.Max(1,(int)(image.Width*scale)),Math.Max(1,(int)(image.Height*scale))))using(var g=System.Drawing.Graphics.FromImage(bitmap))using(var output=new MemoryStream()){
                g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;g.DrawImage(image,0,0,bitmap.Width,bitmap.Height);bitmap.Save(output,System.Drawing.Imaging.ImageFormat.Png);return ApiClient.DataUrl(output.ToArray());
            }
        }
    }
    public static Dictionary<string,object> Capture(MoveRepairWork work,CancellationToken token=default(CancellationToken)){
        // Session/geometry masks are opaque grayscale coverage (white edits).
        // Shared generation and composition use inverse alpha (transparent
        // edits). Convert only this submission copy; never rewrite the durable
        // work mask, baseline or its hash. Preserve holes and partial coverage.
        token.ThrowIfCancellationRequested();
        var coverage=new MoveRepairPixels(Decode(work.mask));var pixels=coverage.Bytes;
        for(int y=0;y<coverage.Height;y++){
            token.ThrowIfCancellationRequested();
            for(int x=0;x<coverage.Width;x++){
                int i=(y*coverage.Width+x)*4,value=pixels[i];
                if(pixels[i+1]!=value || pixels[i+2]!=value || pixels[i+3]!=255)throw new Exception("移动蒙版必须是不透明灰度图。");
                pixels[i]=pixels[i+1]=pixels[i+2]=255;pixels[i+3]=(byte)(255-value);
            }
        }
        string mask=ApiClient.DataUrl(MoveRepairPixels.Png(pixels,coverage.Width,coverage.Height));
        var meta=Json.Object(Json.Encode(work.target));meta["selection"]=true;meta["global"]=false;meta["autoExpand"]=false;meta["expand"]=false;meta["moveRepairId"]=work.requestId;meta["selectionFeatherFraction"]=0;
        return new Dictionary<string,object>{{"image",work.afterImage},{"mask",mask},{"preview",work.afterImage},{"meta",meta}};
    }
}
}
