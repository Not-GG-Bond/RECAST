using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Collections.Generic;
using PSAICanvas;
class CreationRecordsTests {
 static int n;
 static void Check(bool yes,string s){if(!yes)throw new Exception(s);Console.WriteLine("PASS: "+s);n++;}
 static Dictionary<string,object> Obj(object o){return Json.Object(Json.Encode(o));}
 static void Main(string[] args){try{Run(args[0]);Console.WriteLine("RESULT: "+n+" PASS / 0 FAIL");}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
 static void Run(string folder){Directory.CreateDirectory(folder);var store=new CreationStore(folder);
  Check(store.Progress("legacy")==null&&!File.Exists(Path.Combine(folder,"creation/legacy.json")),"Missing legacy project has no fabricated progress or write");
  var p=new CreationProject();p.Scene.versions.Add(new CreationVersion{id="v1"});store.Save("saved",p);
  Check(Convert.ToInt32(Obj(store.Progress("saved"))["versions"])==1,"Saved progress reads real version count");
  p.Next();p.Scene.versions.Add(new CreationVersion{id="v2"});p.Scene.versions.Add(new CreationVersion{id="v3"});store.Save("saved",p);
  var summary=Obj(store.Progress("saved"));Check(Convert.ToInt32(summary["number"])==2&&Convert.ToInt32(summary["versions"])==2,"Save invalidates cache and reports actual current scene");
  var loaded=store.Load("saved");Check(loaded.scenes.Count==2&&loaded.Scene.versions.Count==2,"Persisted scenes and versions restore");
  string broken=Path.Combine(folder,"creation/broken.json");File.WriteAllText(broken,"invalid");Check(store.Progress("broken")==null&&File.ReadAllText(broken)=="invalid","Unreadable history summary stays untouched");
  using(var session=new CodexChatSession(folder,a=>a())){
   session.CreationMessage("user","为新款拉丝锅拍一组柔光主图");string id=session.ConversationId;session.RenameConversation(id,"五月上新 · 拉丝锅");store.Save(id,p);
   var w=(CodexChatWindow)FormatterServices.GetUninitializedObject(typeof(CodexChatWindow));var f=BindingFlags.Instance|BindingFlags.NonPublic;
   typeof(CodexChatWindow).GetField("session",f).SetValue(w,session);typeof(CodexChatWindow).GetField("creationStore",f).SetValue(w,store);
   var view=Obj(typeof(CodexChatWindow).GetMethod("CreationChatView",f).Invoke(w,new object[]{false}));var card=Json.Array(view,"conversations").OfType<Dictionary<string,object>>().First(x=>Json.Str(x,"id")==id);
   Check(Json.Str(card,"title")=="五月上新 · 拉丝锅","Real manually named title is preserved by production view");
   Check(Convert.ToInt32(((Dictionary<string,object>)card["creationProgress"])["number"])==2,"Production view joins saved metadata to real conversation");
   session.SetDraft("保留的创作草稿");session.NewConversation();session.SetDraft("另一张草稿");session.SwitchConversation(id);
   Check(Json.Str(Obj(session.View()),"draft")=="保留的创作草稿","Actual history switch restores original draft");
   var before=File.ReadAllBytes(Path.Combine(folder,"creation",id+".json"));store.Progress(id);store.Progress(id);
   Check(before.SequenceEqual(File.ReadAllBytes(Path.Combine(folder,"creation",id+".json"))),"Summary cache never mutates saved project");
  }
 }
}
