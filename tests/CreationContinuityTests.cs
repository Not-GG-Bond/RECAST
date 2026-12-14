using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

// Access real window routing without handles, UI, PS or account/network calls.
namespace PSAICanvas {public sealed partial class CodexChatWindow {
    internal async Task<Dictionary<string,object>> ProbePlanning(string text,bool review,CancellationToken token,string conversation="probe-chat",string scene="probe-scene",string version="probe-version"){
        var op=BindCreation(text,token);op.conversation=conversation;
        op.project=new CreationProject();op.project.Scene.id=scene;op.project.current=scene;op.project.Scene.selectedVersion=version;
        try{return await CreationThink(text,review);}finally{creationOperation.Value=null;}
    }
    internal object ProbeReply(bool review,string conversation,string scene,string version){var stream=review?creationReviewStream:creationStream;return stream==null?null:stream.View(conversation,scene,version);}
}}
class CreationContinuityTests {
    static int passed;static string log;
    static void Check(bool b,string name){if(!b)throw new Exception(name);Console.WriteLine("PASS: "+name);passed++;}
    static Dictionary<string,object>[] Events(){var records=new List<Dictionary<string,object>>();foreach(string path in Directory.GetFiles(Path.GetDirectoryName(log),Path.GetFileName(log)+".*")){using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))using(var reader=new StreamReader(file)){string text=reader.ReadToEnd();foreach(string line in text.Split('\n').Take(text.Split('\n').Length-1))if(line.Length>0)records.Add(Json.Object(line));}}return records.OrderBy(e=>Convert.ToInt64(e["stamp"])).ToArray();}
    static async Task Until(Func<bool> condition){for(int i=0;i<150;i++){if(condition())return;await Task.Delay(10);}throw new Exception("fixture condition timeout");}
    static async Task Cancelled(Task task,string name){bool canceled=false;try{await task;}catch(OperationCanceledException){canceled=true;}Check(canceled,name);}
    [STAThread]static void Main(string[] a){try{Run(a).GetAwaiter().GetResult();Console.WriteLine("RESULT: "+passed+" PASS / 0 FAIL");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
    static async Task Run(string[] a){
        string folder=a[0],server=a[1];Directory.CreateDirectory(folder);log=Path.Combine(folder,"rpc.jsonl");File.WriteAllText(log,"");Environment.SetEnvironmentVariable("CREATION_PLANNER_TEST_LOG",log);
        var p=new CreationProject();p.rules="项目规则：品牌D";
        p.Remember("你",new string('前',25000));p.Remember("你","中段确认：背景必须白色，保留品牌标识");p.Remember("助手",new string('后',30000));
        Check(p.Context().Contains("中段确认：背景必须白色"),"Over 48k history retains exact middle requirement");
        p.Remember("你","撤销白背景，改成浅灰；保留品牌标识仍有效");p.RememberStage("阶段：改浅灰，不改标识");
        string context=p.Context();Check(context.IndexOf("背景必须白色")<context.IndexOf("撤销白背景") && context.Contains("阶段：改浅灰"),"Chronological exact requirements coexist with same-turn semantic summary");
        Check(!context.Contains(new string('后',30000)) && context.Contains(new string('前',25000)),"Summary compresses assistant history only; user wording is never sliced");
        p.Scene.versions.Add(new CreationVersion{id="a",prompt="A"});p.SelectVersion("a");p.Remember("你","仅A：减少右侧道具");p.RememberStage("A已减少右道具");
        p.Scene.versions.Add(new CreationVersion{id="b",parentVersion="a",prompt="B"});p.SelectVersion("b");p.Remember("你","仅B：加鸡蛋");
        Check(p.Context().Contains("仅A") && p.Context().Contains("仅B"),"Child modification retains parent branch requirements");
        p.Scene.versions.Add(new CreationVersion{id="c",parentVersion="a",prompt="C"});p.SelectVersion("c");
        Check(p.Context().Contains("仅A") && !p.Context().Contains("仅B") && !p.Context().Contains("A已减少右道具"),"Sibling requirements and other-version summary do not leak");
        var clone=Json.Serializer().Deserialize<CreationProject>(Json.Encode(p));Check(clone.Context()==p.Context(),"Memory and version scope survive serialization");
        p.Next();Check(p.Context().Contains("品牌D") && !p.Context().Contains("减少右侧道具") && !p.rules.Contains("右侧"),"Next picture keeps only explicit project rules, not local opinions");
        var legacy=new CreationProject();legacy.Scene.context.Add("你：旧中段条件");legacy.Remember("助手","回应");Check(legacy.Scene.memory.entries.Count==2 && legacy.Context().Contains("旧中段条件"),"Old history migrates once without duplicate entries");
        legacy.RememberStage("");legacy.RememberStage(new string('x',12001));Check(legacy.Context().Contains("回应"),"Absent or malformed optional summary cannot discard discussion");
        string raw="{\"prompt\":\"SECRET\",\"nested\":{\"reply\":\"FAKE\"},\"reply\":\"A\\n\\\"B\\\"\\uD83D\\uDE00\",\"stageSummary\":\"HIDDEN\"}";
        string expected="A\n\"B\"😀";bool prefixes=true;
        for(int i=0;i<=raw.Length;i++){string body=CreationReplyStream.Read(raw.Substring(0,i));prefixes &= expected.StartsWith(body) && (body.Length==0 || !char.IsHighSurrogate(body[body.Length-1]));}
        Check(prefixes && CreationReplyStream.Read(raw)==expected,"Every JSON chunk boundary decodes reply only, with escaped quotes/newline/Unicode");
        Check(CreationReplyStream.Read("{\"reply\":null}")=="" && CreationReplyStream.Read("{\"reply\":\"bad\\q")=="", "Invalid reply never displays raw JSON or malformed escapes");
        var stream=new CreationStream("chat-a","scene-a","v2");stream.Publish("正文");
        Check(stream.View("chat-a","scene-a","v2")!=null && stream.View("chat-b","scene-a","v2")==null && stream.View("chat-a","scene-b","v2")==null && stream.View("chat-a","scene-a","v1")==null,"Transient reply belongs to exact conversation, scene and version");
        stream.Close();Check(!stream.Publish("late") && stream.View("chat-a","scene-a","v2")==null,"Canceled/closed reply rejects late deltas and is not retained");
        var options=new CodexPromptPreferences{model="fixture",executable=server};
        using(var planner=new CodexPromptPlanner(folder,null,true)){
            var deltas=new List<string>();var first=planner.Plan("[hold]",new string[0],options,CancellationToken.None,null,new string[0],"JSON reply",s=>{lock(deltas)deltas.Add(s);});
            await Until(()=>{lock(deltas)return deltas.Count>0;});Check(!first.IsCompleted,"Reply body arrives before complete result, without exposing prompt");await first;
            lock(deltas)Check(deltas.All(s=>!s.Contains("SECRET")&&!s.Contains("LATE")) && deltas.Last().Contains("第二行"),"Protocol stream contains only complete decoded body prefixes");
            await planner.Plan("second",new string[0],options,CancellationToken.None,null,new string[0],"JSON reply");
            var events=Events();Check(events.Count(e=>Json.Str(e,"method")=="initialize")==1 && events.Count(e=>Json.Str(e,"method")=="account/read")==1 && events.Count(e=>Json.Str(e,"method")=="model/list")==1,"Warm request reuses owned process and account/model catalog");
            var turns=events.Where(e=>Json.Str(e,"method")=="turn/start").ToArray();Check(turns.Length==2 && Json.Str(turns[0],"thread")!=Json.Str(turns[1],"thread"),"Each request uses fresh isolated ephemeral context despite connection reuse");
            using(var queuedCancel=new CancellationTokenSource()){
                int before=Events().Length;var active=planner.Plan("[hold] active",new string[0],options,CancellationToken.None,null,new string[0],"JSON reply");
                await Until(()=>Events().Skip(before).Any(e=>Json.Str(e,"method")=="turn/start"));var queued=planner.Plan("queued",new string[0],options,queuedCancel.Token,null,new string[0],"JSON reply");queuedCancel.Cancel();await Cancelled(queued,"Queued cancellation does not acquire/dispose active transport");await active;Check(!Events().Any(e=>Json.Str(e,"text")=="queued"),"Canceled queued turn never submits");
            }
            using(var activeCancel=new CancellationTokenSource()){
                int before=Events().Length;var active=planner.Plan("[hold] canceled",new string[0],options,activeCancel.Token,null,new string[0],"JSON reply");await Until(()=>Events().Skip(before).Any(e=>Json.Str(e,"method")=="turn/start"));activeCancel.Cancel();await Cancelled(active,"Active cancellation cleans up its own owned process");
                await planner.Plan("after cancel",new string[0],options,CancellationToken.None,null,new string[0],"JSON reply");Check(Events().Count(e=>Json.Str(e,"method")=="initialize")==2,"Next explicit request safely rebuilds disconnected private transport");
            }
            bool failed=false;try{await planner.Plan("[disconnect]",new string[0],options,CancellationToken.None,null,new string[0],"JSON reply");}catch{failed=true;}
            Check(failed && Events().Count(e=>Json.Str(e,"text")=="[disconnect]")==1,"Unknown/disconnected turn is surfaced once, never blindly resubmitted");
        }
        CodexPromptPreferences.Save(folder,"fixture","",server);
        using(var window=new CodexChatWindow(folder,null))using(var cancelReview=new CancellationTokenSource()){
            SynchronizationContext.SetSynchronizationContext(null);
            int before=Events().Length;var review=window.ProbePlanning("[hold] review",true,cancelReview.Token,"review-chat","review-scene","review-v2");await Until(()=>window.ProbeReply(true,"review-chat","review-scene","review-v2")!=null);
            Check(window.ProbeReply(true,"discussion-chat","review-scene","review-v2")==null,"Delayed review stream remains bound to original conversation/scene/version");
            var discussion=window.ProbePlanning("new discussion",false,CancellationToken.None);var answer=await discussion;
            Check(!review.IsCompleted && Json.Str(answer,"reply").Contains("观察"),"Delayed background review does not block new discussion through real window routing");
            var channelEvents=Events().Skip(before).Where(e=>Json.Str(e,"method")=="turn/start").ToArray();Check(channelEvents.Length==2 && Json.Str(channelEvents[0],"pid")!=Json.Str(channelEvents[1],"pid"),"Review and discussion use distinct owned processes/contexts");
            cancelReview.Cancel();await Cancelled(review,"Cancel review does not kill discussion transport");
            await window.ProbePlanning("discussion remains",false,CancellationToken.None);Check(true,"Discussion transport remains usable after independent review cancellation");
            using(var cancelDiscussion=new CancellationTokenSource()){
                var secondReview=window.ProbePlanning("[hold] second review",true,CancellationToken.None,"other-chat","other-scene","other-v3");
                await Until(()=>window.ProbeReply(true,"other-chat","other-scene","other-v3")!=null);
                var secondDiscussion=window.ProbePlanning("[hold] second discussion",false,cancelDiscussion.Token);
                await Until(()=>window.ProbeReply(false,"probe-chat","probe-scene","probe-version")!=null);
                cancelDiscussion.Cancel();await Cancelled(secondDiscussion,"Cancel discussion does not cancel background review");
                Check(Json.Str(await secondReview,"reply").Contains("观察"),"Independent review completes and retains its original feedback");
            }
            before=Events().Length;
            var closingReview=window.ProbePlanning("[hold] closing review",true,CancellationToken.None);
            var closingDiscussion=window.ProbePlanning("[hold] closing discussion",false,CancellationToken.None);
            await Until(()=>Events().Skip(before).Count(e=>Json.Str(e,"method")=="turn/start")==2);
            var processIds=Events().Skip(before).Where(e=>Json.Str(e,"method")=="turn/start").Select(e=>Convert.ToInt32(e["pid"])).Distinct().ToArray();
            window.Dispose();bool bothFailed=true;
            foreach(var closing in new[]{closingReview,closingDiscussion}){try{await closing;bothFailed=false;}catch{}}
            Check(bothFailed && processIds.Length==2 && processIds.All(pid=>{try{return Process.GetProcessById(pid).HasExited;}catch(ArgumentException){return true;}}),"Closing window releases both owned planner processes and pending calls");
        }
        Check(!Directory.GetDirectories(Path.Combine(folder,"prompt-workspace")).Any(),"All per-request image workspaces removed after success/failure/cancel");
        var clock=new PlacementPolling();var now=DateTime.UtcNow;
        Check(clock.Due("a",now),"New pending result is immediately eligible for fresh check");clock.Wait("a",now);
        Check(!clock.Due("a",now.AddSeconds(1)) && clock.Due("a",now.AddSeconds(2)),"Unavailable target backs off instead of polling COM every second");
        clock.Wait("a",now.AddSeconds(2));Check(!clock.Due("a",now.AddSeconds(5)) && clock.Due("a",now.AddSeconds(6)),"Repeated missing/busy target increases wait");
        Check(clock.Due("b",now) && clock.Due("a",now,true),"New result and explicit placement bypass old-target wait");
        for(int i=0;i<10;i++)clock.Wait("a",now);Check(clock.Due("a",now.AddSeconds(15)) && !clock.Due("a",now.AddSeconds(14)),"Retry delay is bounded at 15 seconds");clock.Ready();Check(clock.Due("a",now),"Successful write resets polling delay");
    }
}
