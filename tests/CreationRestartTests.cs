using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class CreationRestartTests {
    static readonly BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    const string Image="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aZ1cAAAAASUVORK5CYII=";
    static int count;
    static void Check(bool value,string name){if(!value)throw new Exception("FAIL "+name);Console.WriteLine("PASS "+(++count)+" "+name);}
    static object Call(object o,string n,params object[] a){try{return o.GetType().GetMethod(n,F).Invoke(o,a);}catch(TargetInvocationException e){throw e.InnerException;}}
    static object Field(object o,string n){return o.GetType().GetField(n,F).GetValue(o);}
    static void Set(object o,string n,object v){o.GetType().GetField(n,F).SetValue(o,v);}
    static async Task<object> Command(CodexChatWindow w,string cmd,string id){return await (Task<object>)Call(w,"CreationCommand",cmd,new Dictionary<string,object>{{"requestId",id}});}
    [STAThread] static void Main(string[] args){Console.OutputEncoding=new System.Text.UTF8Encoding(false);try{Run(args[0]).GetAwaiter().GetResult();}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static async Task Run(string root){
        Directory.CreateDirectory(root);
        foreach(string phase in new[]{"generation-submitted","generation-planning","discussion-retrying","accepted"}){
            string folder=Path.Combine(root,phase);Directory.CreateDirectory(folder);string conv=Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(folder,"chat.json"),Json.Encode(new{conversationId=conv,model="fixture",effort="medium",messages=new object[0]}));
            var store=new CreationStore(folder);var p=new CreationProject();var scene=p.Scene;
            scene.versions.Add(new CreationVersion{id="v2",image=Image,prompt="original v2"});p.SelectVersion("v2");scene.generationBasis="version";
            scene.captureFile="target";scene.visualFile="target";scene.references=new object[]{new Dictionary<string,object>{{"dataUrl",Image},{"mentionId",1}}};
            store.Save("target",new{image=Image,meta=new{docId=17,docName="fixture.psd"}});
            var request=new CreationRequest{id="req",sceneId=scene.id,versionId="v2",phase=phase,text=phase=="discussion-retrying"?"按2改":"生成两张",expectedCount=2,captureFile=phase=="accepted"?null:"snapshot",error="original evidence"};scene.requests.Add(request);
            if(request.captureFile!=null)store.Save(request.captureFile,new{project=Json.Encode(p),context="ORIGINAL FROZEN CONTEXT",skills="ORIGINAL SKILL"});
            store.Save(conv,p);string file=Path.Combine(folder,"creation",conv+".json"),before=File.ReadAllText(file);
            store.Progress(conv);store.Load(conv);Check(File.ReadAllText(file)==before,phase+": metadata inspection does not interrupt persisted tasks");
            int generated=0,captured=0,recovered=0,discussed=0;bool fail=false;string context="",actualImage="";
            Func<string,Dictionary<string,object>,Task<object>> host=(a,d)=>{
                if(a=="generate")generated++;if(a=="capture"||a=="visual")captured++;if(a=="recover")recovered++;
                if(a=="results")return Task.FromResult<object>(new object[0]);
                return Task.FromResult<object>(a=="recover"?new{complete=false,expectedCount=2,savedCount=1,failedCount=0,pendingCount=1,message="1/2 still pending"}:(object)true);
            };
            using(var w=new CodexChatWindow(folder,null,null,null,null,null,null,host)){
                SynchronizationContext.SetSynchronizationContext(null);
                Set(w,"creationThinkOverride",(Func<string,bool,string,Task<Dictionary<string,object>>> )((t,r,a)=>{
                    discussed++;var operation=Field(w,"activeCreationOperation");context=(string)Field(operation,"frozenContext");
                    actualImage=((string[][])Call(w,"CreationPlanningImages",false,null))[0][0];
                    if(fail)throw new IOException("fixture planner failure");
                    return Task.FromResult(new Dictionary<string,object>{{"reply","recovered reply"},{"prompt","recovered plan"},{"suggestions",new object[0]}});
                }));
                var loaded=(CreationProject)Call(w,"ActiveCreationProject");var turn=loaded.Scene.requests.Single();string expected=phase=="generation-submitted"?"generation-unknown":phase=="generation-planning"?"failed-planning":phase=="accepted"?"failed-before-submit":"failed-discussion";
                Check(turn.phase==expected,phase+": true cold load gains correct recovery state");
                Check(turn.error.Contains("original evidence") && turn.expectedCount==2 && turn.sceneId==scene.id && turn.versionId=="v2",phase+": original evidence, count and target identity preserved");
                Check(store.Load(conv).Scene.requests.Single().phase==expected,phase+": normalization persisted once");
                string normalized=File.ReadAllText(file);turn.phase=phase;
                Check(Object.ReferenceEquals(loaded,Call(w,"ActiveCreationProject")) && turn.phase==phase && File.ReadAllText(file)==normalized,phase+": cached in-memory task never normalized again");turn.phase=expected;
                if(phase=="generation-submitted"){
                    await Command(w,"creation-recover","req");Check(recovered==1 && turn.phase=="generation-unknown","Submitted cold request queries original rather than resubmitting");
                    bool denied=false;try{await Command(w,"creation-restore-request","req");}catch{denied=true;}Check(denied,"Potentially submitted request cannot become a payable draft retry");
                }else if(phase=="accepted"){
                    loaded.Draft="new draft";bool denied=false;try{await Command(w,"creation-restore-request","req");}catch{denied=true;}Check(denied && loaded.Draft=="new draft","Draft restore never overwrites later typing");
                    var front=new Dictionary<string,object>{{"requestId","req"},{"conversationId",conv},{"sceneId",scene.id},{"draftSceneId",scene.id},{"draftVersionId","v2"},{"draft","NEW UNSAVED USER TEXT"}};
                    loaded.Draft="";denied=false;try{await (Task<object>)Call(w,"CreationCommand","creation-restore-request",front);}catch{denied=true;}Check(denied && loaded.Draft=="NEW UNSAVED USER TEXT","Current unsaved frontend draft is persisted and protected before restore");
                    front["draft"]="";await (Task<object>)Call(w,"CreationCommand","creation-restore-request",front);Check(loaded.Draft==request.text,"Clearing frontend draft supersedes stale saved text before restore");
                    front["draftSceneId"]="stale-scene";front["draft"]="STALE PAGE";denied=false;try{await (Task<object>)Call(w,"CreationCommand","creation-restore-request",front);}catch{denied=true;}Check(denied && loaded.Draft==request.text,"Stale frontend identity is rejected before persisting any draft");
                    loaded.Draft="";await Command(w,"creation-restore-request","req");Check(loaded.Draft==request.text && discussed==0,"Accepted request restores original text without capture, planner or submission");
                    loaded.Scene.versions.Add(new CreationVersion{id="v3",image=Image,prompt="another base"});loaded.SelectVersion("v3");loaded.Draft="";denied=false;try{await Command(w,"creation-restore-request","req");}catch{denied=true;}Check(denied && loaded.Draft=="","Draft restore cannot silently switch version base");
                }else{
                    string cmd=phase=="generation-planning"?"creation-retry-planning":"creation-retry-discussion";
                    fail=true;bool failed=false;try{await Command(w,cmd,"req");}catch(Exception e){failed=e.Message.Contains("fixture");}
                    turn=loaded.Scene.requests.Single();Check(failed && turn.phase==expected && !w.Busy,"Planner retry failure retains safe retry state and releases busy");
                    fail=false;await Command(w,cmd,"req");turn=loaded.Scene.requests.Single();
                    Check(turn.phase=="complete" && loaded.Scene.prompt=="recovered plan","Original interrupted planning/discussion can complete as a plan");
                    Check(context=="ORIGINAL FROZEN CONTEXT" && actualImage==Image && loaded.Scene.generationBasis=="version","Retry uses saved context and selected v2 image/basis");
                    Check(discussed==2 && generated==0 && captured==0,"Planning retry never refreshes PS, charges or reuses stale settings lease");
                }
                Check(generated==0 && captured==0 && !w.IsHandleCreated,phase+": no generation, PS capture or window handles");
            }
        }
        var stable=new CreationProject();foreach(string phase in new[]{"complete","generation-unknown","failed-discussion","failed-planning","failed-before-submit","failed-generation"})stable.Scene.requests.Add(new CreationRequest{phase=phase,error="keep"});
        string prior=Json.Encode(stable);Check(!CreationRestart.Normalize(stable) && prior==Json.Encode(stable),"Terminal/recoverable records remain byte-equivalent under normalization");
    }
}
