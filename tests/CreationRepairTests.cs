using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using PSAICanvas;

// No PS, network, window handle or real user profile. Tests production entrypoints.
class CreationRepairTests {
    static int passed;static BindingFlags F=BindingFlags.NonPublic|BindingFlags.Instance;
    static object Get(object o,string n){return o.GetType().GetField(n,F).GetValue(o);}
    static void Set(object o,string n,object v){o.GetType().GetField(n,F).SetValue(o,v);}
    static object Invoke(object o,string n,params object[] a){try{return o.GetType().GetMethod(n,F).Invoke(o,a);}catch(TargetInvocationException e){throw e.InnerException;}}
    static async Task Call(object o,string n,params object[] a){await (Task)Invoke(o,n,a);}
    static void Check(bool b,string n){if(!b)throw new Exception(n);Console.WriteLine("PASS: "+n);passed++;}
    static async Task Reject(Func<Task> f,string n){bool rejected=false;try{await f();}catch{rejected=true;}Check(rejected,n);}
    [STAThread]static void Main(string[] args){try{Run(args[0]).GetAwaiter().GetResult();Console.WriteLine("RESULT: "+passed+" PASS / 0 FAIL");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static string Pixel(){using(var bitmap=new System.Drawing.Bitmap(2,2))using(var g=System.Drawing.Graphics.FromImage(bitmap))using(var stream=new MemoryStream()){g.Clear(System.Drawing.Color.Lime);bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);return "data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());}}
    static async Task Run(string folder){
        Directory.CreateDirectory(folder);int captures=0,generations=0,recoveries=0,visuals=0;bool failGeneration=false,failVisual=false;int document=1;
        Dictionary<string,object> submitted=null;
        const string image="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aZ1cAAAAASUVORK5CYII=";
        Func<string,Dictionary<string,object>,Task<object>> host=(action,data)=>{
            object result=true;
            if(action=="configuration")result=new{channel="fixture",model="fixture",count=1};
            if(action=="visual" || action=="capture"){
                if(action=="capture")captures++;else visuals++;
                if(failVisual)throw new Exception("fixture PS busy");
                result=new{image=image,meta=new{docId=document,docName="fixture"+document+".psd",pixelWidth=1,pixelHeight=1,bounds=new[]{0,0,1,1}}};
            }
            if(action=="generate"){generations++;submitted=data;if(failGeneration)throw new Exception("fixture response lost");}
            if(action=="recover")recoveries++;
            if(action=="results")result=new object[0];return Task.FromResult(result);
        };
        var priceSettings=new Dictionary<string,object>{{"generationChannel","flowith"},{"flowithAccountId","fixture-account"},{"flowithModel","priced"},{"flowithCount","3"},{"flowithSize","2k"},{"flowithAspect","4:3"}};
        var now=DateTime.UtcNow;var catalog=new FlowithState{loggedIn=true,userId="fixture-account",models=new[]{new FlowithModelInfo{id="priced",estimatedCredits=.1m,generationBatchSize=4}}};
        var config=Json.Object(Json.Encode(CreationConfiguration.Read(priceSettings,catalog,now,now)));
        Check(Json.Str(config,"price").Contains("本次约 0.3 积分") && Json.Str(config,"price").Contains("每组 4 张"),"Creation uses catalogue reference group price times submitted jobs without float tails");
        Check(Json.Str(config,"aspect")=="4:3" && Json.Str(config,"size")=="2k" && Json.Str(config,"count")=="3","Creation configuration exposes actual size, ratio and count");
        Check(Json.Str(Json.Object(Json.Encode(CreationConfiguration.Read(priceSettings,catalog,now.AddMinutes(-6),now))),"price").Contains("未知"),"Stale catalogue is not quoted as current price");
        catalog.userId="other";Check(Json.Str(Json.Object(Json.Encode(CreationConfiguration.Read(priceSettings,catalog,now,now))),"price").Contains("未知"),"Another account catalogue is not reused");
        priceSettings["generationChannel"]="api";Check(Json.Str(Json.Object(Json.Encode(CreationConfiguration.Read(priceSettings,null,now,now))),"price").Contains("云端按接口实际计费"),"Cloud API price is not invented as channel credits");
        using(var w=new CodexChatWindow(folder,null,null,null,null,null,null,host)){
            var session=(CodexChatSession)Get(w,"session");
            Set(session,"models",new object[]{new Dictionary<string,object>{{"model","fixture"},{"defaultReasoningEffort","medium"},{"supportedReasoningEfforts",new object[]{new Dictionary<string,object>{{"reasoningEffort","medium"}}}}}});
            Func<string,bool,string,Task<Dictionary<string,object>>> think=(text,review,actual)=>Task.FromResult(new Dictionary<string,object>{{"reply","fixture discussion"},{"prompt","fixture approved plan"},{"suggestions",new object[0]},{"stageSummary","fixture same-turn summary"}});
            Set(w,"creationThinkOverride",think);
            Func<string,Task> send=text=>Call(w,"CreationSend",new Dictionary<string,object>{{"text",text},{"model","fixture"},{"effort","medium"}});
            var p=(CreationProject)Invoke(w,"ActiveCreationProject");p.Scene.prompt="fixture approved plan";
            await Call(w,"CreationCommand","creation-generate",new Dictionary<string,object>());
            Check(captures==1 && generations==1,"Blank generate captures once and submits once");
            string id=Json.Str(submitted,"requestId");
            Check(id.Length>0 && p.Scene.requests.Single().id==id && p.Scene.requests[0].phase=="complete","Blank generate has a persisted request journal");
            await Reject(()=>Call(w,"CreationSend",new Dictionary<string,object>{{"text","生成"},{"requestId",id}}),"Same request cannot submit twice");Check(generations==1,"Duplicate rejection does not spend another generation");
            failGeneration=true;await Reject(()=>send("生成"),"Lost generation response surfaces");
            var uncertain=p.Scene.requests.Last();Check(uncertain.phase=="generation-unknown" && !(bool)Get(w,"creationBusy"),"Unknown submission journal survives and busy releases");
            int old=generations;await Call(w,"CreationCommand","creation-recover",new Dictionary<string,object>{{"requestId",uncertain.id}});
            Check(recoveries==1 && generations==old,"Recovery queries original request without a new submission");failGeneration=false;

            string boundCapture=p.Scene.captureFile;
            string versionImage=Pixel();p.Scene.versions.Add(new CreationVersion{id="cross-doc",image=versionImage,prompt="old",captureFile=boundCapture});p.SelectVersion("cross-doc");
            document=2;int beforeMismatch=generations;
            await Reject(()=>send("生成"),"Different live document cannot silently edit old version target");
            Check(generations==beforeMismatch,"Cross-document mismatch never submits");document=1;
            p.Scene.feedbackVersion="cross-doc";p.Scene.suggestions=new[]{"narrow reflection","retain shape","remove prop"};
            foreach(string choice in new[]{"2","按2改","结合1和3"}){int beforeChoice=generations;await send(choice);Check(generations==beforeChoice && p.Scene.generationBasis=="version","Suggestion choice discusses without spending: "+choice);}
            var planning=(string[][])Invoke(w,"CreationPlanningImages",false,null);
            Check(planning[0][0]==versionImage && planning[0][1]==image && planning[0][0]!=planning[0][1] && planning[1][0].Contains("cross-doc") && planning[1][1].Contains("仅对照"),"Suggestion planner receives selected version first with distinct PS comparison label");
            Set(w,"creationThinkOverride",(Func<string,bool,string,Task<Dictionary<string,object>>>)((t,r,a)=>{throw new Exception("fixture suggestion failure");}));
            await Reject(()=>send("按2改"),"Suggestion discussion failure is recoverable");var suggestionRetry=p.Scene.requests.Last();bool retryInputs=false;
            Set(w,"creationThinkOverride",(Func<string,bool,string,Task<Dictionary<string,object>>>)((t,r,a)=>{var inputs=(string[][])Invoke(w,"CreationPlanningImages",false,null);retryInputs=inputs[0][0]==versionImage && inputs[1][0].Contains("cross-doc");return think(t,r,a);}));
            await Call(w,"CreationCommand","creation-retry-discussion",new Dictionary<string,object>{{"requestId",suggestionRetry.id}});
            Check(retryInputs && p.Scene.generationBasis=="version" && p.Scene.selectedVersion=="cross-doc","Suggestion retry preserves selected version basis");
            Set(w,"creationThinkOverride",think);
            await Call(w,"CreationCommand","creation-generate",new Dictionary<string,object>());
            Check(!Json.Bool(submitted,"useCurrentBase") && Json.Str(submitted,"versionId")=="cross-doc","Suggestion discussion then blank Generate uses selected version, not original PS pixels");
            string firstScene=p.current;p.Next();p.Draft="new scene draft";
            Invoke(w,"SaveCreationDraft",new Dictionary<string,object>{{"sceneId",firstScene},{"versionId",""},{"draft","old scene late draft"}});
            Check(p.Draft=="new scene draft" && p.scenes[0].draft=="old scene late draft","Delayed draft returns to original scene only");
            p.Scene.versions.Add(new CreationVersion{id="v1",prompt="first"});p.Scene.versions.Add(new CreationVersion{id="v2",prompt="second"});p.SelectVersion("v2");p.Draft="v2 draft";
            Invoke(w,"SaveCreationDraft",new Dictionary<string,object>{{"sceneId",p.current},{"versionId","v1"},{"draft","v1 late"}});
            Check(p.Draft=="v2 draft" && p.Scene.versions[0].draft=="v1 late","Delayed version draft cannot overwrite viewed version");
            Invoke(w,"SaveCreationDraft",new Dictionary<string,object>{{"sceneId",p.current},{"versionId","deleted-version"},{"draft","bad"}});
            Check(p.Draft=="v2 draft","Missing original version does not redirect draft");
            Invoke(w,"SaveCreationDraft",new Dictionary<string,object>{{"conversationId","other"},{"draft","bad"}});
            Check(p.Draft=="v2 draft","Other conversation draft cannot cross records");
            await Call(w,"CreationCommand","creation-select-version",new Dictionary<string,object>{{"versionId","v1"},{"draftSceneId",p.current},{"draftVersionId","v2"},{"draft","saved before navigation"}});
            Check(p.Scene.versions[1].draft=="saved before navigation" && p.Draft=="v1 late","Navigation destination is distinct from draft origin");
            p.Next();await send("讨论当前画面");Check(visuals>0 && p.Scene.visualFile!=null,"Discussion automatically obtains fresh PS visual");
            Check(p.Context().Contains("fixture same-turn summary") && p.Scene.memory.stages.Count==1,"Normal discussion saves optional semantic summary from its own response");
            failVisual=true;await send("继续讨论");Check(p.Scene.visualFile==null && p.Scene.visualStatus.Contains("本轮未取得"),"Failed visual read does not masquerade as current image");failVisual=false;
            var delayed=new TaskCompletionSource<Dictionary<string,object>>();Set(w,"creationThinkOverride",(Func<string,bool,string,Task<Dictionary<string,object>>>)((t,r,a)=>delayed.Task));
            string pendingScene=p.current;var task=send("稍后回复讨论");await Call(w,"CreationCommand","creation-select-scene",new Dictionary<string,object>{{"sceneId",firstScene},{"draft","next draft"}});p.Draft="viewed draft";
            delayed.SetResult(new Dictionary<string,object>{{"reply","delayed"},{"prompt","old scene plan"}});await task;
            Check(p.scenes.First(s=>s.id==pendingScene).prompt=="old scene plan" && p.Draft=="viewed draft","Delayed answer updates originating plan without consuming viewed draft");Set(w,"creationThinkOverride",think);

            string skill=Path.Combine(folder,"missing-skill.md");Set(session,"skills",new[]{new ChatSkill{name="missing",path=skill}});Set(session,"selectedSkill",skill);
            await Reject(()=>send("讨论失效技能"),"Missing skill rejects safely");Check(!(bool)Get(w,"creationBusy") && Get(w,"creationCancellation")==null,"Binding failure leaves no busy or cancellation leak");Set(session,"selectedSkill","");
            await send("恢复普通讨论");Check(!(bool)Get(w,"creationBusy"),"Message after binding failure remains usable");
            Set(w,"creationThinkOverride",(Func<string,bool,string,Task<Dictionary<string,object>>>)((t,r,a)=>{throw new Exception("fixture planner failure");}));
            await Reject(()=>send("失败讨论"),"Discussion failure journals original turn");var retry=p.Scene.requests.Last();int reads=captures+visuals;
            Set(w,"creationThinkOverride",think);
            string snapshot=Path.Combine(folder,"creation",retry.captureFile+".json");string saved=File.ReadAllText(snapshot);File.Delete(snapshot);
            await Reject(()=>Call(w,"CreationCommand","creation-retry-discussion",new Dictionary<string,object>{{"requestId",retry.id}}),"Missing retry snapshot rejects instead of recapturing");
            Check(!(bool)Get(w,"creationBusy"),"Missing snapshot leaves window unlocked");File.WriteAllText(snapshot,"{broken");
            await Reject(()=>Call(w,"CreationCommand","creation-retry-discussion",new Dictionary<string,object>{{"requestId",retry.id}}),"Corrupt retry snapshot rejects safely");
            Check(!(bool)Get(w,"creationBusy"),"Corrupt snapshot leaves window unlocked");
            var corrupt=Json.Object(saved);corrupt["preferences"]="invalid";File.WriteAllText(snapshot,Json.Encode(corrupt));
            await Reject(()=>Call(w,"CreationCommand","creation-retry-discussion",new Dictionary<string,object>{{"requestId",retry.id}}),"Corrupt bound preferences clean up operation");Check(!(bool)Get(w,"creationBusy") && Get(w,"creationCancellation")==null,"Retry exception releases busy and CTS");
            File.WriteAllText(snapshot,saved);int turns=p.Scene.requests.Count;await Call(w,"CreationCommand","creation-retry-discussion",new Dictionary<string,object>{{"requestId",retry.id}});
            Check(retry.phase=="complete" && p.Scene.requests.Count==turns && captures+visuals==reads,"Retry uses original round and visual without another capture");
            Check(p.Context().Contains("fixture same-turn summary"),"Retried discussion saves stage summary on the canonical original scene");
            await send("异常后继续");Check(!(bool)Get(w,"creationBusy") && !w.IsHandleCreated,"Subsequent discussion succeeds without a window handle");
        }
    }
}
