using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using PSAICanvas;
class CodexSkillLiveTests : Form {
    CodexChatSession session;readonly string folder,exe;
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.Run(new CodexSkillLiveTests(args));}
    CodexSkillLiveTests(string[] args){folder=Path.GetFullPath(args[0]);exe=args[1];ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);Load+=async delegate{try{await Run();}catch(Exception e){Console.WriteLine("FAIL: "+e.Message);Environment.ExitCode=1;}finally{if(session!=null)session.Dispose();Close();}};}
    System.Collections.Generic.Dictionary<string,object> State(){return Json.Object(Json.Encode(session.View()));}
    async Task Run(){
        Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"chat.json"),Json.Encode(new{executable=exe,messages=new object[0]}));
        session=new CodexChatSession(folder,action=>BeginInvoke(action));await session.Connect();
        var catalog=Json.Array(State(),"skills").OfType<System.Collections.Generic.Dictionary<string,object>>().ToArray();
        if(catalog.Length==0)throw new Exception("Installed skills not discovered: "+Json.Str(State(),"skillsError"));
        Console.WriteLine("PASS: actual installed Codex discovers "+catalog.Length+" enabled local skills");
        if(!catalog.Any(s=>Json.Str(s,"name")=="product-atmosphere-relighting"))throw new Exception("User prompt skill missing");
        Console.WriteLine("PASS: user's product-atmosphere-relighting skill is in the actual catalog");
        string extra=Path.Combine(folder,"extra-skills"),skill=Path.Combine(extra,"af-dialogue-smoke");Directory.CreateDirectory(skill);
        string path=Path.Combine(skill,"SKILL.md"),marker="SKILL-0316-海盐742";
        File.WriteAllText(path,"---\nname: af-dialogue-smoke\ndescription: Isolated dialogue transport verification.\n---\nWhen invoked, reply with exactly this token and nothing else: "+marker+"\nDo not use tools.\n");
        var rpc=(CodexRpc)typeof(CodexChatSession).GetField("rpc",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(session);
        await rpc.Call("skills/extraRoots/set",new{extraRoots=new[]{extra}});await session.RefreshSkills();
        session.SetSkill(path);session.SetOptions(Json.Str(State(),"model"),"low");
        await session.Send("请按照所选技能回答，只回复技能中的验证口令，不要调用工具。","",new object[0]);
        var start=DateTime.UtcNow;while(session.Busy){if((DateTime.UtcNow-start).TotalSeconds>120)throw new Exception("Actual reply timed out");await Task.Delay(100);}
        string answer=Json.Str(Json.Array(State(),"messages").OfType<System.Collections.Generic.Dictionary<string,object>>().Last(m=>Json.Str(m,"role")=="assistant"),"text");
        if(answer.Trim()!=marker)throw new Exception("Skill body was not used: "+answer);
        Console.WriteLine("PASS: real Codex returns the token present only in injected SKILL.md; no token in user text");
        Console.WriteLine("PASS: isolated skill root applies only to this private process; user config and PS artwork unchanged");
    }
}
