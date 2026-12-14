using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

// Production chat entrypoints. No PS, network, real account/profile or HWND.
class CreationConcurrentSelectionTests {
    const BindingFlags F=BindingFlags.NonPublic|BindingFlags.Instance;
    static int passed;
    static object Get(object o,string n){return o.GetType().GetField(n,F).GetValue(o);}
    static void Set(object o,string n,object v){o.GetType().GetField(n,F).SetValue(o,v);}
    static object Invoke(object o,string n,params object[] args){try{return o.GetType().GetMethod(n,F).Invoke(o,args);}catch(TargetInvocationException e){throw e.InnerException;}}
    static Task Call(object o,string n,params object[] args){return (Task)Invoke(o,n,args);}
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);passed++;}
    static async Task Reject(Func<Task> action,string text){bool rejected=false;try{await action();}catch{rejected=true;}Check(rejected,text);}
    [STAThread]static void Main(string[] args){try{Run(args[0]).GetAwaiter().GetResult();Console.WriteLine("RESULT: "+passed+" PASS / 0 FAIL");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static async Task Run(string folder){
        Directory.CreateDirectory(folder);
        string image="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aZ1cAAAAASUVORK5CYII=";
        var generation=new TaskCompletionSource<object>();var fill=new TaskCompletionSource<object>();
        Dictionary<string,object> submitted=null;object[] completed=new object[0];int submissions=0,fills=0;bool psBusy=false,failFill=false,knownShape=true;
        Func<string,Dictionary<string,object>,Task<object>> host=(action,data)=>{
            if(action=="configuration")return Task.FromResult((object)new{channel="fixture",model="fixture",count=1});
            if(action=="visual"||action=="capture")return Task.FromResult((object)new{image=image,meta=new{docId=7,docName="A.psd",pixelWidth=1,pixelHeight=1,bounds=new[]{0,0,1,1}}});
            if(action=="settlement")return Task.FromResult((object)new{complete=true,expectedCount=1,savedCount=1,failedCount=0,pendingCount=0,remotePending=false});
            if(action=="generate"){submissions++;submitted=data;return generation.Task;}
            if(action=="results"){knownShape &= Json.Array(data,"known").All(x=>x is Dictionary<string,object>);return Task.FromResult((object)completed);}
            if(action=="fill"||action=="review"){fills++;if(failFill)throw new Exception("fixture placement failed");return fill.Task;}
            return Task.FromResult((object)true);
        };
        using(var w=new CodexChatWindow(folder,null,null,null,null,null,null,host,()=>psBusy)){
            var session=(CodexChatSession)Get(w,"session");
            Set(session,"models",new object[]{new Dictionary<string,object>{{"model","fixture"},{"defaultReasoningEffort","medium"},{"supportedReasoningEfforts",new object[]{new Dictionary<string,object>{{"reasoningEffort","medium"}}}}}});
            Set(w,"creationThinkOverride",(Func<string,bool,string,Task<Dictionary<string,object>>>)((t,r,a)=>Task.FromResult(new Dictionary<string,object>{{"reply","observed result"},{"prompt","fixture edit"},{"suggestions",new[]{"keep reflection"}}})));
            var p=(CreationProject)Invoke(w,"ActiveCreationProject");var scene=p.Scene;
            scene.captureFile="base";scene.visualFile="base";scene.referenceKind="selection";
            var store=(CreationStore)Get(w,"creationStore");store.Save("base",new{image=image,meta=new{docId=7,docName="A.psd",bounds=new[]{0,0,1,1}}});
            scene.versions.Add(new CreationVersion{id="base-a",image=image,prompt="edit a",captureFile="base",draft="a draft"});
            scene.versions.Add(new CreationVersion{id="base-b",image=image,prompt="edit b",captureFile="base",draft="b draft"});p.SelectVersion("base-a");
            scene.references=new object[]{new Dictionary<string,object>{{"name","original-ref"},{"dataUrl",image},{"mentionId",1}}};
            var task=Call(w,"CreationSend",new Dictionary<string,object>{{"text","生成"},{"requestId","request-1"},{"model","fixture"},{"effort","medium"}});
            Check(!task.IsCompleted && submissions==1,"Generation is genuinely suspended at the host await");
            string originalPayload=Json.Encode(submitted);
            var nav=new Dictionary<string,object>{{"versionId","base-b"},{"draftSceneId",scene.id},{"draftVersionId","base-a"},{"draft","a new draft"}};
            await Call(w,"CreationCommand","creation-select-version",nav);
            Check(scene.selectedVersion=="base-b" && p.Draft=="b draft","Existing version is selectable during generation");
            p.Draft="typed during generation";scene.references=new object[0];p.rules="later rules";
            Check(Json.Encode(submitted)==originalPayload && Json.Str(submitted,"versionId")=="base-a" && !Json.Bool(submitted,"useCurrentBase"),"Version, references, target and submitted payload remain frozen");
            Check(Json.Str((Dictionary<string,object>)((Dictionary<string,object>)submitted["capture"])["meta"],"docId")=="7","Frozen original document identity survives navigation");
            var view=Json.Object(Json.Encode(Invoke(w,"CreationView")));
            Check(Json.Bool(view,"busy") && Json.Bool(view,"canFill"),"Network busy does not masquerade as Photoshop write busy");
            psBusy=true;view=Json.Object(Json.Encode(Invoke(w,"CreationView")));
            Check(!Json.Bool(view,"canFill"),"Actual Photoshop lock disables fill only");
            await Reject(()=>Call(w,"CreationCommand","creation-fill",new Dictionary<string,object>{{"versionId","base-b"}}),"Write lock rejects fill without cancelling generation");
            psBusy=false;
            var fillTask=Call(w,"CreationCommand","creation-fill",new Dictionary<string,object>{{"versionId","base-b"}});
            Check(!fillTask.IsCompleted && fills==1 && (bool)Get(w,"creationBusy") && (bool)Get(w,"creationResultBusy"),"Fill has its own lifetime while network generation continues");
            await Reject(()=>Call(w,"CreationCommand","creation-fill",new Dictionary<string,object>{{"versionId","base-b"}}),"Concurrent PS result actions are serialized");
            fill.SetResult(new{filled=true,image=image});await fillTask;
            Check(scene.versions.First(v=>v.id=="base-b").filled && (bool)Get(w,"creationBusy") && !(bool)Get(w,"creationResultBusy"),"Fill completion preserves running generation and releases its own lock");
            completed=new object[]{new{id="new-1",image=image,filled=false,parentVersion="base-a",requestId="request-1",prompt="edit a"}};
            Set(w,"creationResultsReadAt",DateTime.MinValue);Invoke(w,"PollCreationResults");
            Check(scene.versions.Any(v=>v.id=="new-1") && !task.IsCompleted,"Same-batch completed result becomes visible before the request finishes");
            Check(scene.selectedVersion=="base-b" && p.Draft=="typed during generation","Partial arrival cannot steal user's selected version or draft");
            await Call(w,"CreationCommand","creation-select-version",new Dictionary<string,object>{{"versionId","new-1"}});
            Check(scene.selectedVersion=="new-1","A partially completed batch result is selectable");
            await Call(w,"CreationCommand","creation-select-version",new Dictionary<string,object>{{"versionId","base-b"}});
            completed=new object[]{new{id="new-1",image=image,filled=false,parentVersion="base-a",requestId="request-1",prompt="edit a"},new{id="new-2",image=image,filled=false,parentVersion="base-a",requestId="request-1",prompt="edit a"}};
            generation.SetResult(true);await task;
            Check(scene.selectedVersion=="base-b" && p.Draft=="typed during generation","Final late results also preserve explicit selection and draft");
            Check(scene.versions.Where(v=>v.id.StartsWith("new-")).All(v=>v.parentVersion=="base-a" && v.captureFile=="base" && v.prompt=="edit a"),"All late versions retain original parent, plan and target");
            Check(scene.versions.First(v=>v.id=="base-b").filled && p.rules=="later rules" && scene.references.Length==0,"Generation merge does not roll back independent fill or later user edits");
            Check(scene.requests.Single().phase=="complete" && !(bool)Get(w,"creationBusy"),"Original request completes and unlocks without re-submission");
            failFill=true;await Reject(()=>Call(w,"CreationCommand","creation-fill",new Dictionary<string,object>{{"versionId","new-2"}}),"Placement failure retains generated output");
            Check(!(bool)Get(w,"creationResultBusy") && Get(w,"creationResultCancellation")==null && scene.versions.Any(v=>v.id=="new-2"),"Failed result action releases lock and preserves retryable result");
            Check(submissions==1 && !w.IsHandleCreated,"Selection, preview, fill and refresh never submit again or create a window handle");
            await Reject(()=>Call(w,"CreationCommand","creation-fill",new Dictionary<string,object>{{"sceneId","other-scene"},{"versionId","base-a"}}),"Stale scene cannot fill a different scene");
            await Reject(()=>Call(w,"CreationCommand","creation-select-version",new Dictionary<string,object>{{"sceneId","other-scene"},{"versionId","base-a"}}),"Stale scene selection is rejected before changing the current version");
            await Reject(()=>Call(w,"CreationCommand","creation-select-version",new Dictionary<string,object>{{"conversationId","other-chat"},{"versionId","base-a"}}),"Stale conversation selection cannot change the active project");
            generation=new TaskCompletionSource<object>();fill=new TaskCompletionSource<object>();failFill=false;
            var second=Call(w,"CreationSend",new Dictionary<string,object>{{"text","生成"},{"requestId","request-2"},{"model","fixture"},{"effort","medium"}});
            await Call(w,"CreationCommand","creation-select-version",new Dictionary<string,object>{{"versionId","base-a"}});
            await Call(w,"CreationCommand","creation-select-version",new Dictionary<string,object>{{"versionId","base-b"}});
            var pendingFill=Call(w,"CreationCommand","creation-fill",new Dictionary<string,object>{{"versionId","base-b"}});
            generation.SetException(new Exception("fixture lost server response"));
            await Reject(()=>second,"Unknown generation receipt is surfaced without a replacement submission");
            Check(!(bool)Get(w,"creationBusy") && (bool)Get(w,"creationResultBusy") && !pendingFill.IsCompleted,"Generation failure cannot end or cancel an independent fill");
            Check(scene.requests.Last().phase=="generation-unknown" && scene.selectedVersion=="base-b","Failure retains recoverable original request and browsed selection");
            fill.SetResult(new{filled=true,image=image});await pendingFill;
            Check(!(bool)Get(w,"creationResultBusy") && submissions==2,"Independent fill completes after generation failure without re-generation");
            Check(((CreationStore)Get(w,"creationStore")).Load(session.ConversationId).Scene.selectedVersion=="base-b","Persisted project reopens on the user's chosen version");
            generation=new TaskCompletionSource<object>();fill= new TaskCompletionSource<object>();fill.SetResult(new{filled=true,image=image});
            var auto=Call(w,"CreationSend",new Dictionary<string,object>{{"text","生成并自动回填PS"},{"requestId","request-3"},{"model","fixture"},{"effort","medium"}});
            await Call(w,"CreationCommand","creation-select-version",new Dictionary<string,object>{{"versionId","base-a"}});
            await Call(w,"CreationCommand","creation-select-version",new Dictionary<string,object>{{"versionId","base-b"}});
            completed=new object[]{new{id="new-3",image=image,filled=false,parentVersion="base-b",requestId="request-3",prompt="edit b"}};
            int priorFills=fills;generation.SetResult(true);await auto;
            Check(fills==priorFills && scene.selectedVersion=="base-b","Returning to the same preview still cancels late automatic PS presentation after a user choice");
            generation=new TaskCompletionSource<object>();
            var untouched=Call(w,"CreationSend",new Dictionary<string,object>{{"text","生成并自动回填PS"},{"requestId","request-4"},{"model","fixture"},{"effort","medium"}});
            completed=new object[]{new{id="foreign-result",image=image,filled=false,parentVersion="base-b",requestId="another-request",prompt="foreign"},new{id="new-4",image=image,filled=false,parentVersion="base-b",requestId="request-4",prompt="edit b"}};
            generation.SetResult(true);await untouched;
            Check(fills==priorFills+1 && scene.selectedVersion=="new-4" && scene.versions.First(v=>v.id=="new-4").filled,"Explicit automatic fill still runs once for its own result when user did not change selection");
            Check(!scene.versions.First(v=>v.id=="foreign-result").filled,"Another request's imported result cannot become this request's auto-fill target");
            Check(knownShape,"Direct host bridge receives dictionary identities and can skip unchanged previews");
        }
        // Actual host lock/filter entrypoints, with no HWND or PS invocation.
        var bar=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));
        using(var running=new CancellationTokenSource()){
            Set(bar,"job",running);Set(bar,"stage","generate");
            var gate=typeof(FillBar).GetProperty("PropertiesLocked",F);
            Check(!(bool)gate.GetValue(bar,null),"FillBar network generation does not hold the Photoshop write gate");
            Set(bar,"placing",true);Check((bool)gate.GetValue(bar,null),"FillBar actual placement keeps its write gate");Set(bar,"placing",false);
            Set(bar,"stage","capture");Check((bool)gate.GetValue(bar,null),"FillBar capture remains protected");Set(bar,"stage","generate");
            Directory.CreateDirectory(Path.Combine(folder,"outputs"));File.WriteAllBytes(Path.Combine(folder,"outputs","known.png"),Convert.FromBase64String(image.Split(',')[1]));Set(bar,"folder",folder);
            Set(bar,"results",new List<FillResult>{new FillResult{Id="known",File="known.png",Meta=new Dictionary<string,object>{{"creationId","scene"},{"creationFilled",false}}}});
            var query=(Task<object>)Invoke(bar,"CreationAction","results",new Dictionary<string,object>{{"sceneId","scene"},{"known",new[]{new Dictionary<string,object>{{"id","known"},{"filled",false}}}}});
            Check(((object[])await query).Length==0,"Actual FillBar result query omits known unchanged output without decoding a preview");
        }
    }
}
