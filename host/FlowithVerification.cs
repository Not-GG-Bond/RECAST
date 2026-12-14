using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace PSAICanvas {
public sealed partial class FillBar {
    // Explicit, one-shot release verification; no automation port is exposed.
    Func<CaptureAccess> verificationCapture;
    static object VerificationPs(string code){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{code});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    async Task VerificationUntil(Func<bool> predicate,int milliseconds){var until=DateTime.UtcNow.AddMilliseconds(milliseconds);while(!predicate()){if(DateTime.UtcNow>until)throw new TimeoutException("验证等待超时，未重提生成。");await Task.Delay(100);}}
    async Task VerificationJs(string flag,int milliseconds){
        var until=DateTime.UtcNow.AddMilliseconds(milliseconds);
        while(DateTime.UtcNow<until){
            string error=await web.CoreWebView2.ExecuteScriptAsync("window.flowithVerify?.error||''");
            if(error!="\"\""&&error!="null")throw new Exception(error);
            if(await web.CoreWebView2.ExecuteScriptAsync("window.flowithVerify?."+flag+"===true")=="true")return;
            await Task.Delay(150);
        }throw new TimeoutException("验证等待超时，未重提生成。");
    }
    async void StartFlowithVerification(){
        string path=Environment.GetEnvironmentVariable("RECAST_VERIFY_FLOWITH_ONCE");if(string.IsNullOrEmpty(path))return;
        Environment.SetEnvironmentVariable("RECAST_VERIFY_FLOWITH_ONCE",null);
        var record=new Dictionary<string,object>{{"version",BuildInfo.Version},{"started",DateTime.UtcNow.ToString("o")},{"hostPid",System.Diagnostics.Process.GetCurrentProcess().Id}};
        Dictionary<string,object> original=null;int fixture=0,previous=0;string output=null;bool submitted=false;
        try{
            var config=Json.Object(File.ReadAllText(path));if(!Json.Bool(config,"authorizedOneUnlimitedImage"))throw new Exception("未授权此项验证。");
            output=Path.GetDirectoryName(Path.GetFullPath(path));
            string recoverId=Json.Str(config,"recoverRequestId");
            if(recoverId.Length==0 && File.Exists(Path.Combine(output,"submission-claimed.json")))throw new Exception("该验证已运行，禁止重提。");
            await VerificationUntil(()=>initialized&&job==null&&!placing&&!capturingReference,30000);await Task.Delay(3000);
            await web.CoreWebView2.ExecuteScriptAsync(@"window.flowithRecoveryTrace=[];window.addEventListener('error',e=>flowithRecoveryTrace.push({error:e.message}));window.addEventListener('unhandledrejection',e=>flowithRecoveryTrace.push({rejection:String(e.reason)}));chrome.webview.addEventListener('message',e=>{if(e.data.normalizeId)flowithRecoveryTrace.push({normalizeId:e.data.normalizeId,operation:e.data.operation,fullImage:e.data.fullImage});});const oldPost=chrome.webview.postMessage.bind(chrome.webview);chrome.webview.postMessage=data=>{if(data.command==='normalized')flowithRecoveryTrace.push({command:data.command,normalizeId:data.data?.normalizeId,error:data.data?.error});oldPost(data);};");
            original=new Dictionary<string,object>(settings);
            var state=await Task.Run(()=>FlowithCowork.ReadState(Json.Str(settings,"flowithAccountId")));
            if(!state.loggedIn||String.IsNullOrWhiteSpace(state.userId))throw new Exception("指定账号未连接。");
            if(recoverId.Length==0)await Task.Run(()=>FlowithCowork.VerifyUnlimited("gemini-3.1-flash-image",1,state.userId));
            settings["flowithAccountId"]=state.userId;settings["flowithAllowCredits"]=false;
            settings["flowithAspect"]="1:1";settings["flowithSize"]="1k";settings["outputDirectory"]=output;
            var beforeCredits=Json.Object(await Task.Run(()=>FlowithCowork.Run(new[]{"credits","--json","--quiet","--bound-account",state.userId})));
            record["creditsBefore"]=beforeCredits["credits"];
            var info=(Dictionary<string,object>)VerificationPs("var p=app.documents.length?app.activeDocument.id:0,d=app.open(new File("+Json.Encode(Json.Str(config,"source"))+"));d.flatten();d.selection.deselect();return {previous:p,id:d.id,name:d.name,sourceLayerId:d.activeLayer.id,layers:d.layers.length,width:d.width.as('px'),height:d.height.as('px')};");
            fixture=Convert.ToInt32(info["id"]);previous=Convert.ToInt32(info["previous"]);record["documentBefore"]=info;
            verificationCapture=()=>Convert.ToBoolean(VerificationPs("return app.documents.length && app.activeDocument.id==="+fixture+";"))?CaptureAccess.Ready:CaptureAccess.DifferentDocument;
            // Exactly the request API used by the taskbar's model and send buttons.
            await web.CoreWebView2.ExecuteScriptAsync("window.flowithVerify={};(async()=>{try{await aiFillChannelBridge.request('select-model',{channel:'flowith',model:'gemini-3.1-flash-image',count:'1'});flowithVerify.selected=true;}catch(e){flowithVerify.error=e.message;}})();");
            await VerificationJs("selected",60000);
            if(recoverId.Length>0){
                var store=new FlowithJobs(folder);var existing=store.Load(recoverId);
                if(existing.accountId!=state.userId || existing.expected!=1 || existing.cardIds.Length!=1)throw new Exception("原任务身份或数量不匹配，未恢复。");
                var target=(Dictionary<string,object>)existing.delivery["meta"];
                target["docId"]=fixture;target["docName"]=info["name"];target["sourceLayerId"]=info["sourceLayerId"];
                existing.delivery["output"]=output;
                AtomicWrite(Path.Combine(folder,"flowith-jobs",recoverId,"job.json"),Json.Encode(existing));
                record["recoveredRequestId"]=recoverId;verificationCapture=null;
                if(previous>0)VerificationPs("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+previous+")app.activeDocument=app.documents[i];return true;");
                await web.CoreWebView2.ExecuteScriptAsync("(async()=>{try{await aiFillChannelBridge.request('flowith-recover',{requestId:"+Json.Encode(recoverId)+"});flowithVerify.done=true;}catch(e){flowithVerify.error=e.message;}})();");
            }else{
            File.WriteAllText(Path.Combine(output,"submission-claimed.json"),Json.Encode(new{time=DateTime.UtcNow.ToString("o"),model="gemini-3.1-flash-image",count=1,mode="unlimited"}));submitted=true;
            await web.CoreWebView2.ExecuteScriptAsync("(async()=>{try{await aiFillChannelBridge.request('generate',{prompt:'保持锅具数量、轮廓和位置不变，将背景白墙调整成浅暖灰，保留产品颜色和真实光线。',count:1,countExplicit:true,promptMode:'direct',mode:'auto',references:[]});flowithVerify.done=true;}catch(e){flowithVerify.error=e.message;}})();");
            await VerificationUntil(()=>stage=="generate"||stage=="error"||stage=="partial",120000);verificationCapture=null;
            if(previous>0)VerificationPs("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+previous+")app.activeDocument=app.documents[i];return true;");

            }
            await VerificationJs("done",720000);
            await VerificationUntil(()=>job==null&&!placing&&!results.Any(r=>r.Pending),60000);
            if(results.Count(r=>Convert.ToInt32(r.Meta["docId"])==fixture)!=1)throw new Exception("未完成恰好一张结果。");
            var result=results.Last(r=>Convert.ToInt32(r.Meta["docId"])==fixture);record["result"]=new{result.Id,result.File,result.Pending,meta=result.Meta};
            record["documentAfter"]=VerificationPs("var d=null,p=app.activeDocument.id;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+fixture+")d=app.documents[i];if(!d)throw new Error('test document missing');app.activeDocument=d;d.saveAs(new File("+Json.Encode(Path.Combine(output,"ps-composite.png"))+"),new PNGSaveOptions(),true,Extension.LOWERCASE);var r={id:d.id,layers:d.layers.length,width:d.width.as('px'),height:d.height.as('px'),activeBefore:p};for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===p)app.activeDocument=app.documents[i];return r;");
            var afterCredits=Json.Object(await Task.Run(()=>FlowithCowork.Run(new[]{"credits","--json","--quiet","--bound-account",state.userId})));
            record["creditsAfter"]=afterCredits["credits"];record["status"]="passed-installed-host-generation-and-PS-placement";
        }catch(Exception e){record["status"]="failed";record["error"]=e.Message;record["submitted"]=submitted;}
        finally{
            verificationCapture=null;
            if(original!=null){settings=original;configFile.SaveChecked(Json.Encode(settings));}
            if(fixture>0)try{VerificationPs("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+fixture+"){app.activeDocument=app.documents[i];app.activeDocument.close(SaveOptions.DONOTSAVECHANGES);break;}for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+previous+")app.activeDocument=app.documents[i];return true;");}catch(Exception e){record["cleanupError"]=e.Message;}
            if(output!=null)File.WriteAllText(Path.Combine(output,"verification.json"),Json.Encode(record));Post(new{settings=settings});Status();
        }
    }
}
}
