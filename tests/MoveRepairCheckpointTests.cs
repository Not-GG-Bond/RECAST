using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;
class MoveRepairCheckpointTests {
 static int checks; static string root;
 static void Check(bool v,string n){if(!v)throw new Exception(n);Console.WriteLine("PASS: "+n);checks++;}
 static void Reject(Action a,string n){bool rejected=false;try{a();}catch{rejected=true;}Check(rejected,n);}
 static byte[] Png(int value){var b=new byte[8*6*4];for(int i=0;i<b.Length;i+=4){b[i]=(byte)value;b[i+1]=90;b[i+2]=170;b[i+3]=255;}return MoveRepairPixels.Png(b,8,6);}
 static MoveRepairFrame Frame(bool before){return new MoveRepairFrame{photoshopSession="ps/123",documentId=17,layerId=2,width=8,height=6,historyId=before?"20":"21",png=Png(before?60:80),target=new Dictionary<string,object>{{"docId",17},{"sourceLayerId",2}}};}
 static async Task<MoveRepairSession> Prepared(){var s=MoveRepairSession.Begin(root,Frame(true));await s.Prepare(Frame(false),new MoveRepairEvidence{generateRequested=true,operationId="once",beforeHistoryId="20",afterHistoryId="21"},new Dictionary<string,object>(),(imgs,t)=>{
 var a=new byte[8*6*4];var b=new byte[a.Length];for(int i=3;i<a.Length;i+=4)a[i]=b[i]=255;a[0]=a[1]=a[2]=255;b[8]=b[9]=b[10]=255;
 return Task.FromResult(new MoveRepairAnalysis{matched=true,source="A",destination="B",instruction="repair",sourceMask=MoveRepairPixels.Png(a,8,6),destinationMask=MoveRepairPixels.Png(b,8,6)});},()=>true,CancellationToken.None);return s;}
 static Dictionary<string,object> Draft(string id){return new Dictionary<string,object>{{"workflow","move-repair"},{"moveRepairSession",id},{"prompt","unsent text"}};}
 static Dictionary<string,string> Files(string id){return Directory.GetFiles(Path.Combine(root,"move-repair",id)).Where(p=>!p.EndsWith("operation.lock")).ToDictionary(Path.GetFileName,p=>MoveRepairSession.Hash(File.ReadAllBytes(p)));}
 static void Field(object o,string n,object v){typeof(FillBar).GetField(n,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(o,v);}
 static object Call(object o,string n,params object[] v){return typeof(FillBar).GetMethod(n,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(o,v);}
 static void Main(string[] args){root=args[0];Directory.CreateDirectory(root);try{Run(args.Length>1?args[1]:null).GetAwaiter().GetResult();Console.WriteLine("CHECKS: "+checks);}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
 static async Task Run(string actual){
  var s=await Prepared();var before=Files(s.Id);var draft=Draft(s.Id);
  Check(!File.Exists(Path.Combine(root,MoveRepairCheckpoint.FileName)),"legacy 180 profile has no checkpoint");
  Check(MoveRepairCheckpoint.Restore(root,draft,"ps/123")==null,"taskbar ID alone is never restore authority");
  MoveRepairCheckpoint.Save(root,s,"ps/123");
  var r=MoveRepairCheckpoint.Restore(root,draft,"ps/123");Check(r!=null&&r.Id==s.Id&&r.Read().state=="prepared","first legacy explicit migration restores the same prepared baseline");
  Check(Files(s.Id).All(p=>before[p.Key]==p.Value),"migration and restore do not rewrite session/work/before/after/mask");
  Check(MoveRepairCheckpoint.Restore(root,Draft(Guid.NewGuid().ToString("N")),"ps/123")==null,"mismatched UI/session IDs cannot restore");
  Check(MoveRepairCheckpoint.Restore(root,draft,"ps/new")==null,"PS restart cannot restore old baseline");
  Check(MoveRepairCheckpoint.Restore(root,new Dictionary<string,object>{{"workflow",""}},"ps/123")==null,"leaving workflow prevents old draft restore");
  MoveRepairCheckpoint.Clear(root);Check(MoveRepairCheckpoint.Restore(root,draft,"ps/123")==null,"checkpoint tombstone blocks old update snapshot");
  MoveRepairCheckpoint.Save(root,s,"ps/123");
  var host=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));Field(host,"folder",root);Field(host,"moveRepairSession",s);
  var stale=(Dictionary<string,object>)Call(host,"RestoreMoveRepairDraft",Draft(Guid.NewGuid().ToString("N")));
  Check(Json.Str(stale,"workflow")==""&&Json.Str(stale,"moveRepairSession")=="","stale ui-init draft cannot borrow another live session");
  var same=(Dictionary<string,object>)Call(host,"RestoreMoveRepairDraft",draft);
  Check(Json.Str(same,"moveRepairSession")==s.Id,"repeated matching ui-init preserves live baseline without capture");
  Call(host,"LeaveMoveRepair");Check(MoveRepairCheckpoint.Restore(root,draft,"ps/123")==null,"actual host Leave clears checkpoint and baseline");
  MoveRepairCheckpoint.Save(root,s,"ps/123");Field(host,"moveRepairSession",s);
  bool failed=false;try{await (Task<object>)Call(host,"BeginMoveRepair");}catch{failed=true;}
  Check(failed&&MoveRepairCheckpoint.Restore(root,draft,"ps/123")==null,"failed new Begin cannot revive prior checkpoint");
  MoveRepairCheckpoint.Save(root,s,"ps/123");var workPath=Path.Combine(root,"move-repair",s.Id,"work.json");var bytes=File.ReadAllBytes(workPath);File.AppendAllText(workPath," ");
  Reject(()=>MoveRepairCheckpoint.Restore(root,draft,"ps/123"),"corrupt work hash refuses restore");File.WriteAllBytes(workPath,bytes);
  foreach(string name in new[]{"before.png","after.png","mask.png"}){string p=Path.Combine(root,"move-repair",s.Id,name);var original=File.ReadAllBytes(p);File.AppendAllText(p," ");Reject(()=>MoveRepairCheckpoint.Restore(root,draft,"ps/123"),"corrupt "+name+" refuses restore");File.WriteAllBytes(p,original);}
  Reject(()=>MoveRepairSession.ResumeUnsubmitted(root,"../outside","ps/123"),"external path session ID is rejected");
  var work=Json.Serializer().Deserialize<MoveRepairWork>(File.ReadAllText(workPath));
  try{await s.SubmitTracked(work,()=>true,(w,t)=>{w.submissionStarting();throw new IOException("unknown remote outcome");},CancellationToken.None);}catch{}
  Reject(()=>MoveRepairCheckpoint.Restore(root,draft,"ps/123"),"submitted unknown cannot be revived after restart");
  Check(s.Read().submissionStarted&&s.Read().state=="generation-unknown","restore rejection does not downgrade remote unknown journal");
  var cancel=new CancellationTokenSource();cancel.Cancel();Reject(()=>MoveRepairGeneration.Capture(work,cancel.Token),"actual Capture observes already cancelled token before pixel conversion");
  if(actual!=null){string id=Path.GetFileName(actual),copy=Path.Combine(root,"move-repair",id);Directory.CreateDirectory(copy);foreach(var p in Directory.GetFiles(actual))File.Copy(p,Path.Combine(copy,Path.GetFileName(p)));
   var initial=Files(id);var rec=Json.Serializer().Deserialize<MoveRepairRecord>(File.ReadAllText(Path.Combine(copy,"session.json")));Check(rec.state=="prepared"&&!rec.submissionStarted,"actual 180 source is definitively prepared and unsubmitted");
   var a=MoveRepairSession.ResumeUnsubmitted(root,id,rec.photoshopSession);MoveRepairCheckpoint.Save(root,a,rec.photoshopSession);
   Check(MoveRepairCheckpoint.Restore(root,Draft(id),rec.photoshopSession).Id==id,"actual 180 explicit ID migrates to new checkpoint without recapture");
   Check(Files(id).All(p=>initial[p.Key]==p.Value),"actual 180 four hashes and entire journal stay byte-for-byte unchanged");
  }
 }
}
