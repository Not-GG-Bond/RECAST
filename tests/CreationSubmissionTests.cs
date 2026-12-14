using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class CreationSubmissionTests {
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    internal const string Image="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aZ1cAAAAASUVORK5CYII=";
    static int checks;
    static object Get(object o,string n){return o.GetType().GetField(n,F).GetValue(o);}
    static void Set(object o,string n,object v){o.GetType().GetField(n,F).SetValue(o,v);}
    static object Call(object o,string n,params object[] a){try{return o.GetType().GetMethod(n,F).Invoke(o,a);}catch(TargetInvocationException e){throw e.InnerException;}}
    static void Check(bool value,string name){if(!value)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+(++checks)+" "+name);}
    static async Task<Exception> Error(Func<Task> f){try{await f();return null;}catch(Exception e){return e;}}
    [STAThread]static void Main(string[] a){Console.OutputEncoding=new System.Text.UTF8Encoding(false);try{Run(a[0]).GetAwaiter().GetResult();Console.WriteLine("RESULT "+checks+" PASS / 0 FAIL");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static async Task Run(string root){
        SynchronizationContext.SetSynchronizationContext(null);
#if BOUNDARY_STUB
        await Scenario(root,"local-io",true);
        await Scenario(root,"sent-error",false);
        await Scenario(root,"sent-cancel",false);
        await Scenario(root,"parallel-sent-local-fail",false);
        await Scenario(root,"partial-return",false);
#else
        await Unit();
        foreach(string kind in new[]{"routing","capture","count","lease"})await Scenario(root,kind,true);
#endif
    }
    static async Task Unit(){
        Action late=null;var original=new IOException("synthetic local journal failure");
        var failure=await Error(async()=>{await CreationSubmissionBoundary.Run(start=>{late=start;throw original;});});
        Check(failure is CreationNotSubmittedException && Object.ReferenceEquals(failure.InnerException,original),"Unsent proof retains the exact original local exception");
        bool rejected=false;try{late();}catch(InvalidOperationException){rejected=true;}
        Check(rejected,"A callback escaped from a failed boundary cannot later authorize a send");
        Action afterSuccess=null;await CreationSubmissionBoundary.Run(start=>{afterSuccess=start;return Task.FromResult((object)true);});
        rejected=false;try{afterSuccess();}catch(InvalidOperationException){rejected=true;}
        Check(rejected,"Successful boundary also retires its send capability");
        failure=await Error(async()=>{await CreationSubmissionBoundary.Run(start=>{start();throw original;});});
        Check(Object.ReferenceEquals(failure,original),"Once sending may have started, original failure is never downgraded to unsent");
        failure=await Error(async()=>{await CreationSubmissionBoundary.Run(start=>{throw new OperationCanceledException();});});
        Check(failure is CreationNotSubmittedException && failure.InnerException is OperationCanceledException,"Cancellation before any send remains provably local");
    }
    static async Task Scenario(string root,string kind,bool unsent){
        string folder=Path.Combine(root,kind);Directory.CreateDirectory(folder);
        var bar=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));
        Set(bar,"folder",folder);Set(bar,"results",new List<FillResult>());Set(bar,"startupMode",StartupDiagnosticMode.Parse(""));
        Set(bar,"settings",new Dictionary<string,object>{{"generationChannel","api"},{"apiRouting","invalid-local-preflight"},{"imageModel","synthetic-model"},{"apiCount","2"}});Set(bar,"apiKey","synthetic-key");
        int generates=0,recoveries=0;Dictionary<string,object> payload=null;
        Func<string,Dictionary<string,object>,Task<object>> host=async(action,data)=>{
            if(action=="capture"||action=="visual")return new{image=Image,meta=new{docId=17,docName="synthetic.psd",pixelWidth=1,pixelHeight=1,bounds=new[]{0,0,1,1}}};
            if(action=="recover")recoveries++;
            if(action=="generate"){
                generates++;payload=Json.Object(Json.Encode(data));
                if(kind=="capture")data["capture"]=null;
                if(kind=="count")data["count"]=4;
                if(kind=="lease")data["configurationId"]="unrecognized";
#if BOUNDARY_STUB
                FillBar.SubmissionFixture=kind;
#endif
            }
            return await (Task<object>)Call(bar,"CreationAction",action,data);
        };
        try{using(var w=new CodexChatWindow(Path.Combine(folder,"chat"),null,null,null,null,null,null,host)){
            SynchronizationContext.SetSynchronizationContext(null);
            var session=(CodexChatSession)Get(w,"session");
            Set(session,"models",new object[]{new Dictionary<string,object>{{"model","fixture"},{"defaultReasoningEffort","medium"},{"supportedReasoningEfforts",new object[]{new Dictionary<string,object>{{"reasoningEffort","medium"}}}}}});
            var p=(CreationProject)Call(w,"ActiveCreationProject");p.Scene.prompt="fixture: add one egg";
            var data=new Dictionary<string,object>{{"text","生成两张"},{"requestId",Guid.NewGuid().ToString("N")},{"model","fixture"},{"effort","medium"}};
            var failure=await Error(async()=>{await (Task)Call(w,"CreationSend",data);});
            p=(CreationProject)Call(w,"ActiveCreationProject");var turn=p.Scene.requests.Single();
            Check(turn.phase==(unsent?"failed-before-submit":"generation-unknown"),kind+": actual CreationSend/Generate/Host settles the correct submission state");
            Check(generates==1 && !w.IsHandleCreated && !(bool)Get(w,"creationBusy"),kind+": one attempt releases the UI without creating a window");
            Check(kind=="partial-return"?failure==null:failure!=null,kind+": original error or partial return is preserved");
            string capture=p.Scene.captureFile,visual=p.Scene.visualFile;
            var store=(CreationStore)Get(w,"creationStore");string frozen=Json.Encode(store.Capture(capture));
            var restore=new Dictionary<string,object>{{"requestId",turn.id},{"conversationId",session.ConversationId},{"sceneId",p.Scene.id},{"draftSceneId",p.Scene.id},{"draftVersionId",p.Scene.selectedVersion??""},{"draft",""}};
            var restoreError=await Error(async()=>{await (Task<object>)Call(w,"CreationCommand","creation-restore-request",restore);});
            if(unsent){
                Check(restoreError==null && p.Draft==turn.text,kind+": real recovery command restores original text to an editable draft");
                Check(generates==1 && capture==p.Scene.captureFile && visual==p.Scene.visualFile && Json.Encode(store.Capture(capture))==frozen,kind+": restoring draft neither resends nor changes the original captured target");
                var duplicate=await Error(async()=>{await (Task)Call(w,"CreationSend",data);});
                Check(duplicate!=null && generates==1,kind+": reusing the original request ID is still rejected");
                var replay=await Error(async()=>{await host("generate",payload);});
                Check(replay is CreationNotSubmittedException,kind+": consumed or invalid host lease cannot replay a request");
                int beforeRetry=generates;data["requestId"]=Guid.NewGuid().ToString("N");
                var retried=await Error(async()=>{await (Task)Call(w,"CreationSend",data);});
                Check(retried!=null && generates==beforeRetry+1 && p.Scene.requests.Last().phase=="failed-before-submit",kind+": explicit retry obtains a new lease and reaches the host rather than a dead UI state");
            }else{
                Check(restoreError!=null && generates==1,kind+": possibly sent or partial request cannot be restored as a payable retry");
                await (Task<object>)Call(w,"CreationCommand","creation-recover",new Dictionary<string,object>{{"requestId",turn.id}});
                Check(recoveries==1 && generates==1 && turn.phase=="generation-unknown",kind+": recovery queries original identity without resubmitting");
                if(kind=="partial-return")Check(turn.expectedCount==2 && Json.Str(Json.Object(Json.Encode(turn.recovery)),"savedCount")=="1",kind+": normal return with only one durable slot remains incomplete");
            }
            File.WriteAllText(Path.Combine(folder,"evidence.json"),Json.Encode(new{kind,phase=turn.phase,generates,recoveries,handle=w.IsHandleCreated,exception=failure==null?"":failure.GetType().Name,target=Json.Str((Dictionary<string,object>)store.Capture(capture)["meta"],"docId"),boundary="Actual window, configuration lease, host and recovery commands. Synthetic capture. Provider boundary replaced only in BOUNDARY_STUB build; full build fails actual local routing before PS/provider."}));
        }}finally{GC.SuppressFinalize(bar);}
    }
}
#if BOUNDARY_STUB
namespace PSAICanvas {public sealed partial class FillBar {
    internal static string SubmissionFixture;
    async Task<object> RunGeneration(Dictionary<string,object> data,Dictionary<string,object> frozenCapture=null,string creationId="",MoveRepairWork moveWork=null,Dictionary<string,object> frozenSettings=null,string frozenApiKey=null,CancellationToken parentToken=default(CancellationToken),Action creationSubmissionStarting=null){
        if(SubmissionFixture=="local-io")throw new IOException("synthetic pre-send journal failure");
        if(SubmissionFixture=="parallel-sent-local-fail"){
            var sent=new TaskCompletionSource<bool>();
            var one=Task.Run(()=>{creationSubmissionStarting();sent.SetResult(true);});
            var two=Task.Run(async()=>{await sent.Task;throw new IOException("synthetic other-branch local failure");});
            await Task.WhenAll(one,two);return true;
        }
        creationSubmissionStarting();
        if(SubmissionFixture=="sent-cancel")throw new OperationCanceledException();
        if(SubmissionFixture=="sent-error")throw new IOException("synthetic lost provider acknowledgement");
        if(SubmissionFixture=="partial-return"){
            Directory.CreateDirectory(Path.Combine(folder,"outputs"));File.WriteAllBytes(Path.Combine(folder,"outputs","one.png"),Convert.FromBase64String(CreationSubmissionTests.Image.Split(',')[1]));
            results.Add(new FillResult{Id="one",File="one.png",Meta=new Dictionary<string,object>{{"creationId",creationId},{"creationRequestId",Json.Str((Dictionary<string,object>)frozenCapture["meta"],"creationRequestId")},{"variant",1},{"variantCount",2}}});return true;
        }
        throw new Exception("Unknown fixture");
    }
}}
#endif
