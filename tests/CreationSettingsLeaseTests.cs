using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class CreationSettingsLeaseTests {
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    static int passed;
    static void Set(object target,string key,object value){target.GetType().GetField(key,F).SetValue(target,value);}
    static object Get(object target,string key){return target.GetType().GetField(key,F).GetValue(target);}
    static object Invoke(object target,string key,params object[] args){try{return target.GetType().GetMethod(key,F).Invoke(target,args);}catch(TargetInvocationException e){throw e.InnerException;}}
    static Task<object> Host(FillBar target,string action,Dictionary<string,object> data){return (Task<object>)Invoke(target,"CreationAction",action,data);}
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);passed++;}
    static void Reject(Action action,string message){bool failed=false;try{action();}catch{failed=true;}Check(failed,message);}
    [STAThread]static void Main(string[] args){try{Run(args[0]).GetAwaiter().GetResult();Console.WriteLine("RESULT: "+passed+" PASS / 0 FAIL");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static async Task Run(string folder){
        var now=DateTime.UtcNow;
        var source=new Dictionary<string,object>{{"generationChannel","flowith"},{"flowithModel","model-original"},{"flowithFreeMode",true},{"flowithAccountId","account-original"},{"flowithCount","2"},{"flowithSize","2K"},{"flowithAspect","3:2"},{"extra",new Dictionary<string,object>{{"value","original"}}}};
        var leases=new CreationSettingsLeases();var lease=leases.Create(source,"synthetic-key-original","scene","request",now);
        ((Dictionary<string,object>)source["extra"])["value"]="changed";
        Check(Json.Str((Dictionary<string,object>)lease.settings["extra"],"value")=="original","Nested model parameters are frozen independently of mutable settings");
        Reject(()=>leases.Take(lease.id,"other-scene","request",now),"Another scene cannot consume the lease");
        Reject(()=>leases.Take(lease.id,"scene","other-request",now),"Another request cannot consume the lease");
        Check(ReferenceEquals(leases.Take(lease.id,"scene","request",now),lease),"Identity checks preserve the legitimate request lease");
        Reject(()=>leases.Take(lease.id,"scene","request",now),"Consumed configuration cannot be re-submitted");
        var expired=leases.Create(source,"","scene","expired",now);
        Reject(()=>leases.Take(expired.id,"scene","expired",now.AddMinutes(36)),"Expired request does not fall back to live settings");
        var released=leases.Create(source,null,"scene","release",now);leases.Release(released.id,"scene","release");
        Reject(()=>leases.Take(released.id,"scene","release",now),"Released configuration is no longer consumable");
        var bar=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));Set(bar,"settings",source);Set(bar,"apiKey","synthetic-key-original");
        Directory.CreateDirectory(folder);Set(bar,"folder",folder);Set(bar,"results",new List<FillResult>());string image="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aZ1cAAAAASUVORK5CYII=";
        var planner=new TaskCompletionSource<Dictionary<string,object>>();string configurationId=null;int submitted=0,releases=0;Dictionary<string,object> payload=null;
        Func<string,Dictionary<string,object>,Task<object>> host=async(action,data)=>{
            if(action=="visual" || action=="capture")return new{image=image,meta=new{docId=7,docName="A.psd",bounds=new[]{0,0,1,1}}};
            if(action=="results")return new object[0];
            if(action=="configuration"){
                var display=Json.Object(Json.Encode(await Host(bar,action,data)));configurationId=Json.Str(display,"configurationId");
                Check(!Json.Encode(display).Contains("synthetic-key"),"Actual host configuration response exposes no API key");return display;
            }
            if(action=="generate"){submitted++;payload=data;return await Host(bar,action,data);}
            if(action=="release-configuration")releases++;
            return await Host(bar,action,data);
        };
        using(var window=new CodexChatWindow(folder,null,null,null,null,null,null,host)){
            var session=(CodexChatSession)Get(window,"session");Set(session,"models",new object[]{new Dictionary<string,object>{{"model","fixture"},{"defaultReasoningEffort","medium"},{"supportedReasoningEfforts",new object[]{new Dictionary<string,object>{{"reasoningEffort","medium"}}}}}});
            Set(window,"creationThinkOverride",(Func<string,bool,string,Task<Dictionary<string,object>>>)((a,b,c)=>planner.Task));
            var project=(CreationProject)Invoke(window,"ActiveCreationProject");
            var request=new Dictionary<string,object>{{"text","请把锅换成红色"},{"explicitGenerate",true},{"requestId","original-request"},{"model","fixture"},{"effort","medium"}};
            var pending=(Task)Invoke(window,"CreationSend",request);
            Check(!pending.IsCompleted && submitted==0 && configurationId.Length>0,"Actual CreationSend freezes host configuration before the delayed planning stage");
            source["flowithModel"]="model-new";source["flowithFreeMode"]=false;source["flowithCount"]="4";source["flowithSize"]="4K";source["flowithAccountId"]="account-new";Set(bar,"apiKey","synthetic-key-new");
            planner.SetResult(new Dictionary<string,object>{{"prompt","edit the product"},{"reply","ready"}});await pending;
            var actual=(Dictionary<string,object>)FillBar.FixtureGeneration[0];
            Check(Json.Str(actual,"flowithModel")=="model-original"&&Json.Bool(actual,"flowithFreeMode"),"Actual host generate dispatch retains the original model and free mode");
            Check(Json.Str(actual,"flowithAccountId")=="account-original"&&Json.Str(actual,"flowithSize")=="2K","Original account and resolution survive live settings changes");
            Check((string)FillBar.FixtureGeneration[1]=="synthetic-key-original","Only the original in-memory key reaches the generation boundary");
            Check(Json.Str((Dictionary<string,object>)FillBar.FixtureGeneration[2],"count")=="2","Default batch count is taken from the accepted snapshot");
            Check(Json.Str(payload,"configurationId")==configurationId&&Json.Str(payload,"requestId")=="original-request","Final request carries the exact configuration and request identity");
            Check(!Json.Encode(payload).Contains("synthetic-key"),"Generated chat payload does not contain either key");
            Check(releases==1&&submitted==1,"Completed request releases its lease without a second submission");
            bool duplicate=false;try{await Host(bar,"generate",payload);}catch{duplicate=true;}Check(duplicate,"Actual host rejects repeated submission with a consumed lease");
            Check(Json.Str(source,"flowithModel")=="model-new"&&!Json.Bool(source,"flowithFreeMode"),"Frozen request never rolls back the user's later settings");
            planner=new TaskCompletionSource<Dictionary<string,object>>();request["requestId"]="failed-plan";
            pending=(Task)Invoke(window,"CreationSend",request);string failedId=configurationId;planner.SetException(new Exception("fixture planner failed"));
            bool failed=false;try{await pending;}catch{failed=true;}Check(failed&&!(bool)Get(window,"creationBusy")&&releases==2,"Planning failure releases request state and configuration");
            var store=(CreationSettingsLeases)Get(bar,"creationSettingsLeases");Reject(()=>store.Take(failedId,project.current,"failed-plan",DateTime.UtcNow),"Failed plan cannot leave a payable configuration behind");
            planner=new TaskCompletionSource<Dictionary<string,object>>();request["requestId"]="cancelled-plan";
            pending=(Task)Invoke(window,"CreationSend",request);string cancelledId=configurationId;
            ((CancellationTokenSource)Get(window,"creationCancellation")).Cancel();planner.SetResult(new Dictionary<string,object>{{"prompt","never submit"},{"reply","ready"}});
            bool cancelled=false;try{await pending;}catch(OperationCanceledException){cancelled=true;}
            Check(cancelled&&submitted==1&&releases==3&&!(bool)Get(window,"creationBusy"),"Cancelled planning releases the lease without submitting generation");
            Reject(()=>store.Take(cancelledId,project.current,"cancelled-plan",DateTime.UtcNow),"Cancelled request has no reusable credentials lease");
            var view=await Host(bar,"configuration",new Dictionary<string,object>());Check(Json.Str(Json.Object(Json.Encode(view)),"configurationId")=="","Ordinary settings display creates no generation lease");
            Check(!window.IsHandleCreated,"Configuration test creates no window, PS session or network request");
        }
        source["flowithCount"]="1";
        Set(bar,"creationFlowithCatalog",new FlowithState{loggedIn=true,userId="account-new",models=new[]{new FlowithModelInfo{id="model-new",estimatedCredits=3,generationBatchSize=1}}});
        Set(bar,"creationFlowithCatalogAt",DateTime.UtcNow);
        var explicitData=new Dictionary<string,object>{{"freeze",true},{"sceneId","explicit-scene"},{"requestId","explicit-request"},{"count",2}};
        var explicitView=Json.Object(Json.Encode(await Host(bar,"configuration",explicitData)));
        Check(Json.Str(explicitView,"count")=="2"&&Json.Str(explicitView,"price").Contains("本次约 6 积分"),"Explicit two-image count is applied before host price calculation");
        Check(Json.Str(source,"flowithCount")=="1","Per-request count never overwrites the user's saved channel count");
        var explicitPayload=new Dictionary<string,object>{{"sceneId","explicit-scene"},{"requestId","explicit-request"},{"configurationId",Json.Str(explicitView,"configurationId")},{"count",2},{"capture",new Dictionary<string,object>{{"meta",new Dictionary<string,object>()}}}};
        await Host(bar,"generate",explicitPayload);
        Check(Json.Str((Dictionary<string,object>)FillBar.FixtureGeneration[0],"flowithCount")=="2"&&Json.Str((Dictionary<string,object>)FillBar.FixtureGeneration[2],"count")=="2","Price and actual generation use the same frozen explicit count");
        foreach(string channel in new[]{"api","designflow"}){
            var channelSettings=new Dictionary<string,object>{{"generationChannel",channel},{"imageModel","api-original"},{"baseUrl","https://synthetic.invalid"},{"apiRouting","direct-v1"},{"apiCount","1"},{"resolution","1K"},{"designflowCount","1"},{"designflowModel","des-original"},{"designflowCli","synthetic-cli"},{"designflowCanvas","original-target"},{"geminiExtra",new Dictionary<string,object>{{"quality","original"}}}};
            Set(bar,"settings",channelSettings);Set(bar,"apiKey",null);
            var bound=Json.Object(Json.Encode(await Host(bar,"configuration",new Dictionary<string,object>{{"freeze",true},{"sceneId",channel},{"requestId",channel},{"count",3}})));
            channelSettings["generationChannel"]="flowith";channelSettings["imageModel"]="later-model";channelSettings["designflowCanvas"]="later-target";((Dictionary<string,object>)channelSettings["geminiExtra"])["quality"]="changed";Set(bar,"apiKey","new-key-after-empty");
            await Host(bar,"generate",new Dictionary<string,object>{{"sceneId",channel},{"requestId",channel},{"configurationId",Json.Str(bound,"configurationId")},{"capture",new Dictionary<string,object>{{"meta",new Dictionary<string,object>()}}}});
            var config=(Dictionary<string,object>)FillBar.FixtureGeneration[0];
            Check(Json.Str(config,"generationChannel")==channel&&Json.Str(config,channel=="api"?"apiCount":"designflowCount")=="3",channel+" dispatch freezes channel and explicit count");
            Check(Json.Str(config,"imageModel")=="api-original"&&Json.Str(config,"designflowCanvas")=="original-target"&&Json.Str((Dictionary<string,object>)config["geminiExtra"],"quality")=="original",channel+" dispatch preserves nested parameters and original target settings");
            Check((string)FillBar.FixtureGeneration[1]=="",channel+" freezes an absent key without falling back to a later key");
        }
        Set(bar,"settings",source);
        var mismatch=Json.Object(Json.Encode(await Host(bar,"configuration",new Dictionary<string,object>{{"freeze",true},{"sceneId","mismatch"},{"requestId","mismatch"},{"count",2}})));
        var previous=FillBar.FixtureGeneration;bool mismatchRejected=false;
        try{await Host(bar,"generate",new Dictionary<string,object>{{"sceneId","mismatch"},{"requestId","mismatch"},{"configurationId",Json.Str(mismatch,"configurationId")},{"count",4},{"capture",new Dictionary<string,object>{{"meta",new Dictionary<string,object>()}}}});}catch{mismatchRejected=true;}
        Check(mismatchRejected&&ReferenceEquals(previous,FillBar.FixtureGeneration),"Tampered count is rejected before the generation boundary");
    }
}
