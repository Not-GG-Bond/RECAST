using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class CreationRecoveryTests {
    static readonly BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object Get(object o,string n){return o.GetType().GetField(n,F).GetValue(o);}
    static void Set(object o,string n,object v){o.GetType().GetField(n,F).SetValue(o,v);}
    static object Invoke(object o,string n,params object[] a){try{return o.GetType().GetMethod(n,F).Invoke(o,a);}catch(TargetInvocationException e){throw e.InnerException;}}
    static async Task Call(object o,string n,params object[] a){await (Task)Invoke(o,n,a);}
    [STAThread]static void Main(string[] a){Console.OutputEncoding=new System.Text.UTF8Encoding(false);try{Unit();Run(a[0],false).GetAwaiter().GetResult();Run(a[0]+"-normal-return",true).GetAwaiter().GetResult();Availability(a[0]+"-availability").GetAwaiter().GetResult();}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static int checks;
    static void Check(bool good,string message){if(!good)throw new Exception("FAIL "+message);Console.WriteLine("PASS "+(++checks)+" "+message);}
    static Dictionary<string,object> Delivery(string scene,string request,int slot,int count){return new Dictionary<string,object>{{"index",slot},{"count",count},{"meta",new Dictionary<string,object>{{"creationId",scene},{"creationRequestId",request}}}};}
    static FillResult Result(string scene,string request,int slot,int count){return new FillResult{Meta=new Dictionary<string,object>{{"creationId",scene},{"creationRequestId",request},{"variant",slot},{"variantCount",count}}};}
    static Dictionary<string,object> View(CreationRecovery r){return Json.Object(Json.Encode(r.View()));}
    static async Task Availability(string folder){
        Directory.CreateDirectory(Path.Combine(folder,"outputs"));string file=Path.Combine(folder,"outputs","available.png");
        var bar=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));Set(bar,"folder",folder);var results=new List<FillResult>();Set(bar,"results",results);
        Func<string,Dictionary<string,object>,Task<object>> host=(action,data)=>(Task<object>)Invoke(bar,"CreationAction",action,data);
        using(var window=new CodexChatWindow(Path.Combine(folder,"chat"),null,null,null,null,null,null,host)){
            SynchronizationContext.SetSynchronizationContext(null);var project=(CreationProject)Invoke(window,"ActiveCreationProject");
            var version=new CreationVersion{id="missing",image="cached-preview",prompt="saved plan"};project.Scene.versions.Add(version);project.SelectVersion(version.id);project.Scene.generationBasis="version";
            results.Add(new FillResult{Id=version.id,File="available.png",Meta=new Dictionary<string,object>{{"creationId",project.Scene.id}}});
            await Call(window,"RefreshCreationResults");var view=Json.Object(Json.Encode(Invoke(window,"CreationView")));var shown=(Dictionary<string,object>)Json.Array(view,"versions").Single();
            Check(Json.Bool(shown,"unavailable") && version.image=="cached-preview" && Json.Str(shown,"availabilityMessage").Length>0,"Actual host to refresh to view preserves preview and reports missing storage");
            bool rejected=false;try{Invoke(window,"CreationPlanningImages",false,null);}catch(Exception e){rejected=e.Message.Contains("暂不可用");}Check(rejected,"Unavailable cached image is rejected as the actual planning base");
            foreach(string action in new[]{"fill","review"}){rejected=false;try{await host(action,new Dictionary<string,object>{{"sceneId",project.Scene.id},{"versionId",version.id}});}catch(Exception e){rejected=e.Message.Contains("暂不可用");}Check(rejected,"Host "+action+" rejects missing storage before accessing PS");}
            using(var bitmap=new System.Drawing.Bitmap(4,4)){bitmap.SetPixel(1,1,System.Drawing.Color.Red);bitmap.Save(file,System.Drawing.Imaging.ImageFormat.Png);}
            await Call(window,"RefreshCreationResults");view=Json.Object(Json.Encode(Invoke(window,"CreationView")));shown=(Dictionary<string,object>)Json.Array(view,"versions").Single();
            Check(!Json.Bool(shown,"unavailable") && Json.Str(shown,"availabilityMessage")=="" && version.image.StartsWith("data:image/"),"Known unavailable entry clears after original file returns and refreshes preview");
            var inputs=(string[][])Invoke(window,"CreationPlanningImages",false,null);Check(inputs[0].Length==1 && inputs[0][0]==version.image,"Restored file is usable again for the selected planning base");
            File.Delete(file);await Call(window,"RefreshCreationResults");Check(version.unavailable && project.Scene.versions.Count==1,"Repeated disconnection updates availability without deleting or duplicating history");
            Check(!window.IsHandleCreated,"Availability lifecycle uses actual host and window methods without PS or window handles");
        }
    }
    static void Unit(){
        var r=new CreationRecovery("s","r",2);r.Results(new[]{Result("s","r",1,2)});var v=View(r);
        Check(!Json.Bool(v,"complete") && Json.Str(v,"pendingCount")=="1","One of two saved is not complete");
        Check(Json.Str(v,"state")=="unqueryable","Direct API has no invented remote query identity");
        r.Results(new[]{Result("s","r",1,2),Result("other","r",2,2),Result("s","other",2,2)});Check(Json.Str(View(r),"savedCount")=="1","Duplicates and other scene/request never inflate count");
        r.Results(new[]{Result("s","r",2,2)});Check(Json.Bool(View(r),"complete"),"Both original slots allow lost-ACK resolution");
        r=new CreationRecovery("s","r",0);r.Results(new[]{Result("s","r",1,2)});Check(Json.Str(View(r),"expectedCount")=="2" && !Json.Bool(View(r),"complete"),"Legacy requests infer count from trusted result metadata");
        r=new CreationRecovery("s","r",0);Check(!Json.Bool(View(r),"complete"),"No count and no results cannot complete");
        r=new CreationRecovery("s","r",2);r.DesignFlow(new DesignFlowJob{expected=2,state="running",jobIds=new[]{"a","b"},deliveries=new[]{Delivery("s","r",1,2),Delivery("s","r",2,2)},taskResults=new[]{new DesignFlowTaskResult{id="a",status="completed"},new DesignFlowTaskResult{id="b",status="running"}}});r.Results(new[]{Result("s","r",1,2)});v=View(r);
        Check(!Json.Bool(v,"complete") && Json.Bool(v,"remotePending") && Json.Str(v,"pendingCount")=="1","DES successful subset while sibling runs remains pending");
        r=new CreationRecovery("s","r",2);r.DesignFlow(new DesignFlowJob{expected=2,state="partial-failed",jobIds=new[]{"a","b"},deliveries=new[]{Delivery("s","r",1,2),Delivery("s","r",2,2)},taskResults=new[]{new DesignFlowTaskResult{id="a",status="completed"},new DesignFlowTaskResult{id="b",status="skipped"}}});r.Results(new[]{Result("s","r",1,2)});v=View(r);
        Check(!Json.Bool(v,"complete") && Json.Str(v,"failedCount")=="1" && Json.Str(v,"state")=="partial-failed","Known skipped sibling is terminal failure, not successful completion");
        r=new CreationRecovery("s","r",2);r.DesignFlow(new DesignFlowJob{expected=1,generationBatchSize=4,state="delivered",deliveries=new[]{Delivery("s","r",1,2)}});r.Results(new[]{Result("s","r",1,8)});Check(Json.Str(View(r),"expectedCount")=="8" && !Json.Bool(View(r),"complete"),"Official candidate groups extend expected count without compressing task indices");
        r=new CreationRecovery("s","r",2);r.Flowith(new FlowithJob{expected=2,state="partial-failed",delivery=Delivery("s","r",1,2),cardResults=new[]{new FlowithCardResult{slot=1,status="failed"},new FlowithCardResult{slot=2,status="finished"}}});r.Results(new[]{Result("s","r",2,2)});v=View(r);Check(Json.Str(v,"failedCount")=="1" && Json.Str(v,"savedCount")=="1" && !Json.Bool(v,"complete"),"Flowith failed card keeps original slot while other image stays usable");
        r=new CreationRecovery("s","r",2);r.Flowith(new FlowithJob{expected=1,state="delivered",delivery=Delivery("other","r",1,2)});r.Results(new[]{Result("s","r",1,2)});Check(!Json.Bool(View(r),"queryable"),"Unrelated channel journal does not authorize a query");
        r=new CreationRecovery("s","r",2);r.Results(new[]{Result("s","r",1,2),Result("s","r",2,2)});r.errors.Add("Fixture delivery not acknowledged");Check(!Json.Bool(View(r),"complete"),"Unresolved recovery error prevents false success");
    }
    static async Task Run(string folder,bool normalReturn){
        const string image="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aZ1cAAAAASUVORK5CYII=";
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(Path.Combine(folder,"outputs"));File.WriteAllBytes(Path.Combine(folder,"outputs","first.png"),Convert.FromBase64String(image.Split(',')[1]));
        var bar=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));
        var actualResults=new List<FillResult>();Set(bar,"folder",folder);Set(bar,"results",actualResults);
        int generateCalls=0,recoverCalls=0;Dictionary<string,object> submitted=null;var records=new List<object>();
        Func<string,Dictionary<string,object>,Task<object>> host=(action,data)=>{
            object value=true;
            if(action=="configuration")value=new{channel="api",model="fixture",count=2};
            if(action=="visual"||action=="capture")value=new{image=image,meta=new{docId=17,docName="review.psd",pixelWidth=1,pixelHeight=1,bounds=new[]{0,0,1,1}}};
            if(action=="generate"){
                generateCalls++;submitted=Json.Object(Json.Encode(data));
                actualResults.Add(new FillResult{Id="only-first",File="first.png",Meta=new Dictionary<string,object>{{"creationId",Json.Str(data,"sceneId")},{"creationRequestId",Json.Str(data,"requestId")},{"variant",1},{"variantCount",2}}});
                records.Add(new{id="only-first",image=image,filled=false,parentVersion="",requestId=Json.Str(data,"requestId"),captureFile=Json.Str(data,"captureFile"),prompt="fixture"});
                if(!normalReturn)throw new IOException("Fixture: first image saved, second API response lost");
                return Task.FromResult((object)records.ToArray());
            }
            if(action=="results")value=records.ToArray();
            if(action=="settlement")value=Invoke(bar,"CreationRequestStatus",Json.Str(data,"sceneId"),Json.Str(data,"requestId"),Convert.ToInt32(Json.Str(data,"expectedCount","0")));
            if(action=="recover"){recoverCalls++;return (Task<object>)Invoke(bar,"RecoverCreationRequest",Json.Str(data,"sceneId"),Json.Str(data,"requestId"));}
            return Task.FromResult(value);
        };
        using(var window=new CodexChatWindow(Path.Combine(folder,"chat"),null,null,null,null,null,null,host)){
            SynchronizationContext.SetSynchronizationContext(null);
            var session=(CodexChatSession)Get(window,"session");
            Set(session,"models",new object[]{new Dictionary<string,object>{{"model","fixture"},{"defaultReasoningEffort","medium"},{"supportedReasoningEfforts",new object[]{new Dictionary<string,object>{{"reasoningEffort","medium"}}}}}});
            Set(window,"creationThinkOverride",(Func<string,bool,string,Task<Dictionary<string,object>>>)((t,r,a)=>Task.FromResult(new Dictionary<string,object>{{"reply","fixture"},{"prompt","fixture"},{"suggestions",new object[0]}})));
            ((CreationProject)Invoke(window,"ActiveCreationProject")).Scene.prompt="fixture: add one egg";
            string generationError="",recoverError="";
            try{await Call(window,"CreationSend",new Dictionary<string,object>{{"text","生成两张"},{"model","fixture"},{"effort","medium"}});}catch(Exception e){generationError=e.Message;}
            var project=(CreationProject)Invoke(window,"ActiveCreationProject");var request=project.Scene.requests.Single();string before=request.phase;
            try{await Call(window,"CreationCommand","creation-recover",new Dictionary<string,object>{{"requestId",request.id}});}catch(Exception e){recoverError=e.Message;}
            request=project.Scene.requests.Single();
            if(generateCalls!=1||submitted==null||Json.Str(submitted,"count")!="2"||records.Count!=1||before!="generation-unknown")throw new Exception("Baseline fixture did not establish a partial two-image request: "+Json.Encode(new{generateCalls,submitted,records=records.Count,before,generationError,recoverError}));
            Check(request.expectedCount==2,"Actual configuration persists original expected two slots");
            Check(request.phase=="generation-unknown","Actual partial API recovery remains unresolved");
            Check(request.error.Contains("1/2") && request.error.Contains("没有可查询"),"Partial status describes direct API limitation");
            Check(!window.IsHandleCreated,"Actual window command needs no UI handle or PS");
            await Call(window,"CreationCommand","creation-recover",new Dictionary<string,object>{{"requestId",request.id}});
            Check(request.phase=="generation-unknown" && generateCalls==1 && recoverCalls==2,"Repeated query retains unknown without generating again");
            actualResults.Add(new FillResult{Id="second",File="second.png",Meta=new Dictionary<string,object>{{"creationId",project.Scene.id},{"creationRequestId",request.id},{"variant",2},{"variantCount",2}}});
            await Call(window,"CreationCommand","creation-recover",new Dictionary<string,object>{{"requestId",request.id}});
            Check(request.phase=="generation-unknown","Deleted or not-yet-saved second file cannot fake completion");
            File.Copy(Path.Combine(folder,"outputs","first.png"),Path.Combine(folder,"outputs","second.png"));
            await Call(window,"CreationCommand","creation-recover",new Dictionary<string,object>{{"requestId",request.id}});
            Check(request.phase=="complete" && request.error=="" && generateCalls==1,"Complete only after both original slots are durably recorded");
            actualResults[1].OutputDirectory=Path.Combine(folder,"disconnected external disk");
            var missing=Json.Object(Json.Encode(await (Task<object>)Invoke(bar,"RecoverCreationRequest",project.Scene.id,request.id)));
            Check(!Json.Bool(missing,"complete") && Json.Str(missing,"savedCount")=="1","External unavailable history is retained but never counted as available");
            var known=actualResults.Select(r=>(object)new Dictionary<string,object>{{"id",r.Id},{"filled",false}}).ToArray();
            var unavailable=await (Task<object>)Invoke(bar,"CreationAction","results",new Dictionary<string,object>{{"sceneId",project.Scene.id},{"known",known}});
            Check(Json.Array(Json.Object("{\"items\":"+Json.Encode(unavailable)+"}"),"items").Length==1,"Known cached result still reports unavailable external file");
            actualResults[1].OutputDirectory=null;
            var flow=new FlowithJobs(folder);var fj=flow.Create(Guid.NewGuid().ToString(),2,Delivery(project.Scene.id,request.id,1,2),"fixture");
            fj.delivery["batchId"]="recover-missing";fj.state="delivered";fj.cardResults=new[]{new FlowithCardResult{slot=1,cardId="a",status="finished",file=Path.Combine(folder,"outputs","first.png"),delivered=true},new FlowithCardResult{slot=2,cardId="b",status="finished",file=Path.Combine(folder,"outputs","second.png"),delivered=true}};
            typeof(FlowithJobs).GetMethod("Save",F).Invoke(flow,new object[]{fj});
            flow.ReopenMissingDelivery(fj.requestId,i=>i==1);
            var reopened=flow.Load(fj.requestId);var candidates=FlowithJobs.Candidates(reopened,new[]{image,image});
            Check(candidates.Length==1 && candidates[0].index==2 && candidates[0].slot==2,"Missing local file reopens only original archived slot, not generation");
            flow.MarkRecoveredDelivered(fj.requestId,2);Check(flow.Load(fj.requestId).state=="delivered","Recovered missing slot can acknowledge original delivery again");
            // This journal is independent from the direct-API fixture below.
            Directory.Delete(Path.Combine(folder,"flowith-jobs"),true);
            var store=new DesignFlowJobs(folder);
            foreach(int slot in new[]{1,2}){var j=store.Create("fixture","unused-cli",new[]{Delivery(project.Scene.id,request.id,slot,2)});j.state=slot==1?"failed":"cancelled";j.lastError="Fixture original terminal "+slot;store.Save(j);}
            var partial=Json.Object(Json.Encode(await (Task<object>)Invoke(bar,"RecoverCreationRequest",project.Scene.id,request.id)));
            Check(!Json.Bool(partial,"complete") && Json.Str(partial,"savedCount")=="2","Terminal journals cannot be hidden by local saved-count success");
            Check(Json.Str(partial,"message").Contains("terminal 1") && Json.Str(partial,"message").Contains("terminal 2"),"One failed DES journal does not abort remaining original journals");
            Check(generateCalls==1,"Channel terminal recovery never invokes generation");
            Console.WriteLine(Json.Encode(new{requestedCount=Json.Str(submitted,"count"),firstRecoverySaved=1,finalSaved=2,generationError,beforePhase=before,afterPhase=request.phase,recoverError,generateCalls,recoverCalls,windowHandleCreated=window.IsHandleCreated,realPhotoshop=false,network=false,boundary="Actual CreationSend, RecoverCreationRequest and CreationCommand with isolated durable files and terminal journals; replacement provider only."}));
        }
    }
}
