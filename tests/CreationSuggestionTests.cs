using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

// Actual CreationSend/CreationCommand and serialized project memory. Only the
// planner, PS capture and provider are replaced; no HWND, account or network.
class CreationSuggestionTests {
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    const string Image="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aZ1cAAAAASUVORK5CYII=";
    static int checks;
    static object Get(object o,string n){return o.GetType().GetField(n,F).GetValue(o);}
    static void Set(object o,string n,object v){o.GetType().GetField(n,F).SetValue(o,v);}
    static object Call(object o,string n,params object[] a){try{return o.GetType().GetMethod(n,F).Invoke(o,a);}catch(TargetInvocationException e){throw e.InnerException;}}
    static void Check(bool v,string n){if(!v)throw new Exception("FAIL "+n);Console.WriteLine("PASS "+(++checks)+" "+n);}
    static string Color(string text){var p=new GenerationPlan();Call(p,"ConfigureRequestColorIntent",new Dictionary<string,object>{{"colorIntentUserRequest",text}},"internal keep white balance",true,false);return p.colorMatchIntent;}
    static Task<Dictionary<string,object>> Reply(){return Task.FromResult(new Dictionary<string,object>{{"reply","已讨论"},{"prompt","修改指定物体"},{"stageSummary","仅本版本"}});}
    static CreationProject Project(){var p=new CreationProject();p.Scene.captureFile="base";p.Scene.visualFile="base";p.Scene.versions.Add(new CreationVersion{id="v1",image=Image,captureFile="base",prompt="调整产品",filled=true,feedback="已反馈",suggestions=new[]{"整体改成暖光厨房，保持产品位置","整体改成蓝色调，保持产品结构","清理抠图残边，保持原图颜色"}});p.SelectVersion("v1");return p;}
    [STAThread]static void Main(string[] a){Console.OutputEncoding=new System.Text.UTF8Encoding(false);try{Run(a[0]).GetAwaiter().GetResult();Console.WriteLine("RESULT "+checks+" PASS / 0 FAIL");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static async Task Run(string root){
        SynchronizationContext.SetSynchronizationContext(null);
        string[,] cases={{"按1生成","creative-lighting"},{"按2生成","creative-lighting"},{"按3生成","preserve-original"},{"生成","preserve-original"},{"结合1和2生成","creative-lighting"},{"按1改可以吗","preserve-original"},{"按1改怎么样","preserve-original"},{"按1生成，但保持原图颜色","preserve-original"}};
        for(int i=0;i<cases.GetLength(0);i++)await Scenario(Path.Combine(root,"case"+i),cases[i,0],cases[i,1],false,false);
        await Scenario(Path.Combine(root,"discussion-retry"),"按2改","creative-lighting",true,true);
        await Scenario(Path.Combine(root,"discussion"),"按1改","creative-lighting",true,false);
        await Scenario(Path.Combine(root,"inline-withdrawal-button"),"按1生成，但保持原图颜色","preserve-original",false,false,true);
        var p=Project();var choice=p.AcceptSuggestion("按1改");p.RememberUserRequest("按1改",choice);
        string json=Json.Encode(p);p=Json.Serializer().Deserialize<CreationProject>(json);
        p.Scene.suggestions=new[]{"保持原图颜色"};
        Check(Color(p.ColorIntentUserRequest("生成"))=="creative-lighting","Reopened project uses the accepted text, not replacement suggestions");
        Check(p.Context().Contains("整体改成暖光厨房") && p.Scene.memory.entries.Single().text=="按1改","Planning keeps accepted meaning and verbatim user text separately");
        p.Remember("你","不要暖光了，恢复原图色彩");Check(Color(p.ColorIntentUserRequest("生成"))=="preserve-original","Later explicit withdrawal wins after reopen");
        p=Project();choice=p.AcceptSuggestion("按2改");p.RememberUserRequest("按2改",choice);
        p.Scene.versions.Add(new CreationVersion{id="sibling",parentVersion="",suggestions=new string[0]});p.SelectVersion("sibling");
        Check(Color(p.ColorIntentUserRequest("生成"))=="preserve-original","Sibling version does not inherit accepted direction");
        p.Scene.versions.Add(new CreationVersion{id="child",parentVersion="v1",suggestions=new string[0]});p.SelectVersion("child");
        Check(Color(p.ColorIntentUserRequest("生成"))=="creative-lighting","Descendant retains accepted parent direction");
        p.Next();Check(Color(p.ColorIntentUserRequest("生成"))=="preserve-original","Next scene cannot inherit another scene's choices");
        p=Project();Check(p.AcceptSuggestion("按1不改，保持原图颜色")==null && !CreationProject.Intent("按1改").generate,"Negative choice is not adoption and direction-only message does not generate");
        Check(p.AcceptSuggestion("按1和2改").numbers.SequenceEqual(new[]{1,2}),"Combined numbers freeze both selected suggestions");
        bool rejected=false;try{p.AcceptSuggestion("按4生成");}catch{rejected=true;}Check(rejected,"Invalid current suggestion rejected");
        p.Scene.feedbackVersion="other";rejected=false;try{p.AcceptSuggestion("按1生成");}catch{rejected=true;}Check(rejected,"Feedback from another version cannot authorize adoption");
    }
    static async Task Scenario(string folder,string text,string expected,bool discussion,bool retry,bool explicitGenerate=false){
        Dictionary<string,object> payload=null;int generates=0,plans=0;bool fail=retry;
        var planning=new TaskCompletionSource<Dictionary<string,object>>();
        Func<string,Dictionary<string,object>,Task<object>> host=(action,data)=>{
            if(action=="configuration")return Task.FromResult((object)new{count=1,channel="fixture",configurationId="fixture"});
            if(action=="capture"||action=="visual")return Task.FromResult((object)new{image=Image,meta=new{docId=17,docName="synthetic.psd",bounds=new[]{0,0,1,1}}});
            if(action=="results")return Task.FromResult((object)new object[0]);
            if(action=="generate"){generates++;payload=Json.Object(Json.Encode(data));}
            if(action=="settlement")return Task.FromResult((object)new{expectedCount=1,savedCount=1,complete=true,failedCount=0,pendingCount=0});
            return Task.FromResult((object)true);
        };
        using(var w=new CodexChatWindow(folder,null,null,null,null,null,null,host)){
            SynchronizationContext.SetSynchronizationContext(null);
            var session=(CodexChatSession)Get(w,"session");Set(session,"models",new object[]{new Dictionary<string,object>{{"model","fixture"},{"defaultReasoningEffort","medium"},{"supportedReasoningEfforts",new object[]{new Dictionary<string,object>{{"reasoningEffort","medium"}}}}}});
            var p=Project();Set(w,"creationProject",p);Set(w,"creationConversation",session.ConversationId);
            var store=(CreationStore)Get(w,"creationStore");store.Save("base",new{image=Image,meta=new{docId=17,docName="synthetic.psd",bounds=new[]{0,0,1,1}}});
            Set(w,"creationThinkOverride",(Func<string,bool,string,Task<Dictionary<string,object>>>)((t,r,a)=>{plans++;if(fail)throw new IOException("synthetic planner failure");return planning.Task;}));
            var send=new Dictionary<string,object>{{"text",text},{"requestId",Guid.NewGuid().ToString("N")},{"model","fixture"},{"effort","medium"},{"explicitGenerate",explicitGenerate}};
            var task=(Task)Call(w,"CreationSend",send);
            if(!retry){Check(!task.IsCompleted || plans==0,text+": actual send reaches planner without creating a window");p.Scene.suggestions=new[]{"保持原图颜色"};planning.SetResult(await Reply());await task;}
            else {try{await task;}catch(IOException){}p=(CreationProject)Call(w,"ActiveCreationProject");Check(p.Scene.requests.Last().phase=="failed-discussion" && generates==0,"Failed adoption discussion has no generation");p.Scene.suggestions=new[]{"保持原图颜色"};fail=false;planning.SetResult(await Reply());await (Task<object>)Call(w,"CreationCommand","creation-retry-discussion",new Dictionary<string,object>{{"requestId",p.Scene.requests.Last().id}});}
            p=(CreationProject)Call(w,"ActiveCreationProject");
            if(discussion){
                Check(generates==0 && Color(p.ColorIntentUserRequest("生成"))==expected,text+": discussion/retry freezes original suggestion without generating");
                var reopened=store.Load(session.ConversationId);Check(Color(reopened.ColorIntentUserRequest("生成"))==expected,text+": actual store roundtrip retains adoption");
                await (Task)Call(w,"CreationSend",new Dictionary<string,object>{{"text","生成"},{"requestId",Guid.NewGuid().ToString("N")}});
            }
            bool generatesNow=discussion || explicitGenerate || CreationProject.Intent(text).generate;
            if(generatesNow)Check(generates==1 && payload!=null && Color(Json.Str(payload,"colorIntentUserRequest"))==expected,text+": actual generate payload retains only adopted colour intent");
            else Check(generates==0 && Color(p.ColorIntentUserRequest("生成"))==expected,text+": question or non-generation text does not authorize suggestions");
            Check(!w.IsHandleCreated,text+": no real UI, Photoshop or provider used");
            File.WriteAllText(Path.Combine(folder,"evidence.json"),Json.Encode(new{text,expected,generates,plans,payload,project=store.Load(session.ConversationId),windowHandleCreated=w.IsHandleCreated}));
        }
    }
}
