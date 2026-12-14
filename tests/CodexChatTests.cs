using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using PSAICanvas;
class CodexChatTests : Form {
    readonly string folder,executable;readonly bool live;CodexChatSession session;int changes;
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.Run(new CodexChatTests(args));}
    CodexChatTests(string[] args){folder=Path.GetFullPath(args[0]);executable=Path.GetFullPath(args[1]);live=args.Length>2;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);Load+=async delegate{try{await Run();}catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}finally{if(session!=null)session.Dispose();Close();}};}
    void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    Dictionary<string,object> State(){return Json.Object(Json.Encode(session.View()));}
    string Last(){return Json.Str(Json.Array(State(),"messages").OfType<Dictionary<string,object>>().Last(m=>Json.Str(m,"role")=="assistant"),"text");}
    async Task Wait(Func<bool> test,int milliseconds=6000){var start=DateTime.UtcNow;while(!test()){if((DateTime.UtcNow-start).TotalMilliseconds>milliseconds)throw new Exception("Wait timed out: "+Json.Str(State(),"status"));await Task.Delay(20);}}
    void Create(){session=new CodexChatSession(folder,action=>BeginInvoke(action));session.Changed+=delegate{changes++;};}
    async Task Run(){Directory.CreateDirectory(folder);string disabled=Path.Combine(folder,"chat-workspace","disable-skill.txt");if(File.Exists(disabled))File.Delete(disabled);File.WriteAllText(Path.Combine(folder,"chat.json"),Json.Encode(new{executable=executable,messages=new object[0]}));Create();await session.Connect();Check(Json.Bool(State(),"connected"),"Official initialize/account/model handshake");
        if(live){
            var chosen=Json.Array(State(),"models").OfType<Dictionary<string,object>>().First(m=>Json.Str(m,"model")==Json.Str(State(),"model"));
            var supported=Json.Array(chosen,"supportedReasoningEfforts").OfType<Dictionary<string,object>>().Select(e=>Json.Str(e,"reasoningEffort")).ToArray();
            string selected=supported.Contains("xhigh")?"xhigh":supported.LastOrDefault()??"";session.SetOptions(Json.Str(State(),"model"),selected);
            Check(Json.Str(State(),"effort")==selected,"Actual account catalog populates reasoning effort choice");
            await session.Send("请记住本轮口令：紫杉427。只回复‘已记住’，不要调用任何工具。","",new object[0],selected);await Wait(()=>!session.Busy,120000);Console.WriteLine("Live first reply: "+Last());
            session.Dispose();Create();await session.Connect();await session.Send("上一条消息中的口令是什么？只回复口令，不使用工具。","",new object[0]);await Wait(()=>!session.Busy,120000);
            Check(Last().Contains("紫杉427"),"Real Codex reply and multi-turn memory survive independent process reconnect");return;
        }
        Check(Json.Str(State(),"effort")=="medium","Model default reasoning effort is used for old profiles");
        session.SetOptions("fixture-model","xhigh");Check(Json.Str(State(),"effort")=="xhigh","Supported reasoning effort can be selected");
        bool invalid=false;try{session.SetOptions("fixture-fast","xhigh");}catch{invalid=true;}Check(invalid && Json.Str(State(),"model")=="fixture-model","Unsupported model/effort pair rejected without changing selection");
        session.SetOptions("fixture-fast","");Check(Json.Str(State(),"effort")=="low","Model switch uses its own supported default");
        session.SetOptions("fixture-legacy","");Check(Json.Str(State(),"effort")=="","Legacy model with no effort catalog keeps server defaults");
        await session.Send("legacy","fixture-legacy",new object[0]);await Wait(()=>!session.Busy);
        session.SetOptions("fixture-model","xhigh");
        string pixel;using(var bitmap=new Bitmap(24,16))using(var stream=new MemoryStream()){bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);pixel="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());}
        await session.Send("中文测试","fixture-model",new object[]{new Dictionary<string,object>{{"name","参考.png"},{"dataUrl",pixel}}},"xhigh");await Wait(()=>!session.Busy);
        Check(Last()=="中文最终回复" && changes>4,"UTF-8 streaming, authoritative item completion, unrelated and late events filtered");
        Check(File.ReadAllText(Path.Combine(folder,"chat-workspace","requests.log")).Contains("images=1"),"Validated image bytes passed as official localImage input");
        Check(File.ReadAllText(Path.Combine(folder,"chat-workspace","requests.log")).Contains("images=1 effort=xhigh"),"Selected effort is passed to official turn/start");
        Check(Json.Array(Json.Array(State(),"messages").OfType<Dictionary<string,object>>().Last(m=>Json.Str(m,"role")=="user"),"previews").Length==1,"Sent attachments have local thumbnail previews");
        var canvasImages=new object[]{new Dictionary<string,object>{{"name","当前画面.png"},{"dataUrl",pixel},{"source","canvas"}},new Dictionary<string,object>{{"name","垫图.png"},{"dataUrl",pixel}}};
        await session.Send("canvas-order","fixture-model",canvasImages);await Wait(()=>!session.Busy);
        Check(File.ReadAllText(Path.Combine(folder,"chat-workspace","requests.log")).Contains("image-labels 图1（当前 PS 画面快照）|图2（参考图）"),"Official image inputs identify the current canvas and reference numbers in the exact displayed order");
        var canvasMessage=Json.Array(State(),"messages").OfType<Dictionary<string,object>>().Last(m=>Json.Str(m,"role")=="user");
        Check(Json.Str(canvasMessage,"text")=="canvas-order" && Json.Array(canvasMessage,"previews").Length==2,"Canvas input labels do not pollute the user's transcript or drop attachment previews");
        var msg=Json.Array(State(),"messages").OfType<Dictionary<string,object>>().Last();Check(session.Prompt(Json.Str(msg,"id"),"最终")=="最终","Prompt transfer validates selected reply text");
        var manyImages=Enumerable.Range(1,8).Select(i=>(object)new Dictionary<string,object>{{"name","reference-"+i+".png"},{"dataUrl",pixel}}).ToArray();
        await session.Send("many-images","fixture-model",manyImages);await Wait(()=>!session.Busy);
        var manyMessage=Json.Array(State(),"messages").OfType<Dictionary<string,object>>().Last(m=>Json.Str(m,"role")=="user");
        Check(Last()=="many-images" && File.ReadAllText(Path.Combine(folder,"chat-workspace","requests.log")).Contains("many-images images=8") && Json.Array(manyMessage,"previews").Length==8,"Eight images reach official localImage input and all thumbnails are retained");
        await session.Send("early","fixture-model",new object[0]);await Wait(()=>!session.Busy);Check(Last()=="early","Completion before turn/start response does not leave busy state stuck");
        await session.Send("slow","fixture-model",new object[0]);Check(session.Busy,"Streaming turn stays busy until completed");
        bool rejected=false;try{await session.Send("duplicate","fixture-model",new object[0]);}catch{rejected=true;}Check(rejected,"Concurrent send blocked");
        rejected=false;try{session.NewConversation();}catch{rejected=true;}Check(rejected,"New conversation blocked while streaming");
        rejected=false;try{session.SetSkillVisibility("",false,true);}catch{rejected=true;}Check(rejected,"Skill menu cannot change while the submitted turn is streaming");
        await session.Stop();await Wait(()=>!session.Busy);Check(Json.Str(State(),"status").Contains("停止"),"Stop uses official turn/interrupt and waits for completion");
        Task starting=session.Send("slow-start","fixture-model",new object[0]);await Task.Delay(30);await session.Stop();await starting;await Wait(()=>!session.Busy);Check(true,"Stop during turn startup interrupts after turn ID becomes available");
        await session.Send("fail","fixture-model",new object[0]);await Wait(()=>!session.Busy);Check(Json.Str(State(),"status")=="fixture failed","Failed turn releases send controls and surfaces error");
        rejected=false;try{await session.Send("reject","fixture-model",new object[0]);}catch{rejected=true;}Check(rejected && !session.Busy,"RPC errors release busy state");
        session.SetDraft("保留草稿");int count=Json.Array(State(),"messages").Length;session.Dispose();Create();await session.Connect();
        Check(Json.Str(State(),"effort")=="xhigh","Reasoning preference survives process restart");
        Check(Json.Array(State(),"messages").OfType<Dictionary<string,object>>().Any(m=>Json.Array(m,"previews").Length==1),"Sent image previews survive process restart");
        Check(Json.Array(State(),"messages").OfType<Dictionary<string,object>>().Any(m=>Json.Str(m,"text")=="many-images" && Json.Array(m,"images").Length==8 && Json.Array(m,"previews").Length==8),"All eight attachments and thumbnails survive process restart without truncation");
        Check(Json.Str(State(),"draft")=="保留草稿" && Json.Array(State(),"messages").Length==count,"Transcript and unsent draft persist across plugin restarts");
        await session.Send("activity","fixture-model",new object[0]);await Wait(()=>!session.Busy);
        var activityMessage=Json.Array(State(),"messages").OfType<Dictionary<string,object>>().Last(m=>Json.Str(m,"role")=="user");
        var activity=CodexRpc.GetObject(activityMessage,"activity");
        Check(Json.Str(activity,"state")=="completed" && Convert.ToInt64(activity["durationMs"])>=1000 && Json.Encode(activity).Contains("核对产品结构与光照。") && Json.Encode(activity).Contains("正在重试") && !Json.Encode(activity).Contains("RAW_REASONING") && !Json.Encode(activity).Contains("WRONG SUMMARY"),"Elapsed time, authoritative public reasoning summary and retry history remain separate from reply text");
        session.Dispose();Create();await session.Connect();
        var restoredActivity=CodexRpc.GetObject(Json.Array(State(),"messages").OfType<Dictionary<string,object>>().Last(m=>Json.Str(m,"role")=="user"),"activity");
        Check(Json.Str(restoredActivity,"state")=="completed" && Json.Encode(restoredActivity)==Json.Encode(activity),"Completed activity timing and summaries survive chat restart without restarting the timer");
        await session.Send("恢复","fixture-model",new object[0]);await Wait(()=>!session.Busy);Check(Last()=="恢复成功","Persisted thread resumed instead of losing conversation context");
        rejected=false;try{await session.Send("disconnect","fixture-model",new object[0]);}catch{rejected=true;}await Wait(()=>!session.Busy);Check(rejected && !Json.Bool(State(),"connected"),"Server exit fails pending request and clears busy/connected state");
        await session.Reconnect();await session.Send("after-reconnect","fixture-model",new object[0]);await Wait(()=>!session.Busy);Check(Last()=="after-reconnect","Reconnect recovers after server failure");
        var catalog=Json.Array(State(),"skills").OfType<Dictionary<string,object>>().ToArray();
        Check(catalog.Length==2 && catalog.Any(s=>Json.Str(s,"label")=="质感对话"),"Official skills/list discovers enabled skills with readable names and hides disabled entries");
        string skill=Json.Str(catalog.First(s=>Json.Str(s,"name")=="fixture-style"),"path");session.SetSkill(skill);
        await session.Send("请分析图片","fixture-model",new object[]{new Dictionary<string,object>{{"name","参考.png"},{"dataUrl",pixel}}});await Wait(()=>!session.Busy);
        Check(Last()=="SKILL_LOADED fixture-style" && File.ReadAllText(Path.Combine(folder,"chat-workspace","requests.log")).Contains("images=1 effort=xhigh skills=fixture-style"),"Selected skill becomes official skill input alongside text, image and reasoning effort");
        Check(Json.Array(Json.Array(State(),"messages").OfType<Dictionary<string,object>>().Last(m=>Json.Str(m,"role")=="user"),"skills").Contains("质感对话"),"Transcript records which skill was invoked");
        session.Dispose();Create();await session.Connect();Check(Json.Str(State(),"selectedSkill")==skill,"Skill selection survives restart and conversation resume");
        session.SetSkill("");await session.Send("$fixture-style 给我提示词","fixture-model",new object[0]);await Wait(()=>!session.Busy);Check(Last()=="SKILL_LOADED fixture-style","Typed skill marker explicitly injects the installed skill without changing the saved choice");
        session.SetSkill(skill);File.WriteAllText(disabled,"disabled");bool refused=false;try{await session.Send("不应发送","fixture-model",new object[0]);}catch{refused=true;}
        Check(refused && !session.Busy && !File.ReadAllText(Path.Combine(folder,"chat-workspace","requests.log")).Contains("turn/start 不应发送"),"Disabled skill is refreshed and refused before a turn can start");
        File.Delete(disabled);await session.RefreshSkills();session.SetSkill("");
        session.NewConversation();Check(Json.Array(State(),"messages").Length==0 && Directory.GetFiles(Path.Combine(folder,"chat-history")).Length>0,"New conversation archives old transcript and clears current context");
        session.SetSkill(skill);session.SetDraft("会话独立技能测试");string withSelectedSkill=session.ConversationId;session.NewConversation();
        session.SetSkill(skill);string originalSkill=File.ReadAllText(skill);session.SetSkillVisibility(skill,false);
        Check(Json.Str(State(),"selectedSkill")=="" && Json.Array(State(),"skills").Length==1 && Json.Array(State(),"availableSkills").Length==2 && File.ReadAllText(skill)==originalSkill,"Removing the active menu skill restores ordinary chat and preserves the installed skill file and full available catalog");
        session.SwitchConversation(withSelectedSkill);Check(Json.Str(State(),"selectedSkill")=="","Switching to an old conversation cannot silently restore a skill removed from the menu");
        await session.RefreshSkills();Check(Json.Array(State(),"skills").Length==1,"Official refresh does not re-add a skill intentionally removed from the menu");
        rejected=false;try{session.SetSkill(skill);}catch{rejected=true;}Check(rejected,"A removed menu item cannot be selected until explicitly added again");
        session.Dispose();Create();await session.Connect();Check(Json.Array(State(),"skills").Length==1 && Json.Array(State(),"availableSkills").Length==2,"Customized skill menu survives restart and retains removed items in the add catalog");
        await session.Send("$fixture-style 显式调用","fixture-model",new object[0]);await Wait(()=>!session.Busy);Check(Last()=="SKILL_LOADED fixture-style","Removing a menu shortcut preserves explicitly typed calls to the installed skill");
        session.SetSkillVisibility("",false,true);Check(Json.Array(State(),"skills").Length==0 && Json.Array(State(),"availableSkills").Length==2,"Bulk remove empties only the menu while keeping the full catalog available to add");
        session.SetSkillVisibility(skill,true);session.SetSkill(skill);Check(Json.Array(State(),"skills").Length==1 && Json.Str(State(),"selectedSkill")==skill,"Adding one skill restores only that item and permits normal skill selection");
        string preference=Path.Combine(folder,"chat-skills.json"),before=File.ReadAllText(preference);
        rejected=false;try{session.SetSkillVisibility(Path.Combine(folder,"unknown-SKILL.md"),true);}catch{rejected=true;}
        Check(rejected && File.ReadAllText(preference)==before,"Adding an undiscovered skill is rejected before modifying the persisted menu");
        File.Move(preference,preference+".saved");Directory.CreateDirectory(preference);
        try{rejected=false;try{session.SetSkillVisibility(skill,false);}catch{rejected=true;}Check(rejected && Json.Array(State(),"skills").Length==1 && Json.Str(State(),"selectedSkill")==skill,"A preference write failure leaves the selected skill and menu unchanged");}
        finally{Directory.Delete(preference);File.Move(preference+".saved",preference);}
        session.SetSkillVisibility("",true,true);Check(Json.Array(State(),"skills").Length==2,"Bulk add restores all installed skills to the menu");
    }
}
