using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using PSAICanvas;

class ApiSettingsPersistenceTests {
    static int checks;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);checks++;}
    static Dictionary<string,object> Config(string channel){return Json.Object("{\"generationChannel\":\""+channel+"\",\"baseUrl\":\"https://example.invalid/v1\",\"imageModel\":\"fixture-image\",\"imageProtocol\":\"openai\",\"flowithModel\":\"fixture-flow\",\"designflowModel\":\"fixture-des\",\"extra\":\"{}\",\"geminiExtra\":\"{}\",\"remember\":true,\"resolution\":\"2K\",\"unrelated\":\"keep\"}");}
    static string ReadKey(string folder){return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(folder,"credential.bin")),null,DataProtectionScope.CurrentUser));}
    static void Main(string[] args){
        string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);
        var fresh=new Dictionary<string,object>();ModelCatalog.ApplyDefaults(fresh);Check(Json.Str(fresh,"generationChannel")=="api","Fresh settings have an explicit API channel default");
        foreach(string channel in new[]{"api","flowith","designflow"}){
            string folder=Path.Combine(root,channel);Directory.CreateDirectory(folder);string file=Path.Combine(folder,"settings.json");
            Action<string> persist=text=>File.WriteAllText(file,text);
            var current=Config(channel);var next=new Dictionary<string,object>(current);next["baseUrl"]="https://changed.invalid/v1";
            ApiSettingsPersistence.Validate(current,next,true);
            string key=ApiSettingsPersistence.Save(folder,current,next,"","VIRTUAL-KEY-ONE",true,persist);
            Check(key=="VIRTUAL-KEY-ONE" && ReadKey(folder)==key,channel+": explicit virtual key encrypted/decrypted with CurrentUser DPAPI");
            var reopened=Json.Object(File.ReadAllText(file));
            Check(Json.Str(reopened,"baseUrl")=="https://changed.invalid/v1" && Json.Str(reopened,"generationChannel")==channel,channel+": edited provider persists without changing active generation channel");
            Check(channel=="api" ? Json.Str(reopened,"apiRouting")=="direct-v1" : Json.Str(reopened,"apiRouting")!="direct-v1",channel+": direct API route marker is normalized only for the active API channel");
            Check(Json.Str(reopened,"unrelated")=="keep" && Json.Str(reopened,"resolution")=="2K",channel+": unrelated user configuration preserved");
            Check(!File.ReadAllText(file).Contains("VIRTUAL-KEY") && !File.ReadAllBytes(Path.Combine(folder,"credential.bin")).SequenceEqual(Encoding.UTF8.GetBytes(key)),channel+": no plaintext key in settings or credential bytes");
            byte[] old=File.ReadAllBytes(Path.Combine(folder,"credential.bin"));
            key=ApiSettingsPersistence.Save(folder,next,new Dictionary<string,object>(next),key,"IGNORED-SUPPLIED",false,persist);
            Check(key=="VIRTUAL-KEY-ONE" && old.SequenceEqual(File.ReadAllBytes(Path.Combine(folder,"credential.bin"))),channel+": unchanged key does not rewrite ciphertext or adopt a supplied value");
            var change=new Dictionary<string,object>(next);change["baseUrl"]="https://must-not-commit.invalid/v1";
            bool blocked=false;try{ApiSettingsPersistence.Save(folder,next,change,key,"",false,persist);}catch(InvalidOperationException){blocked=true;}
            Check(blocked && ReadKey(folder)==key && Json.Str(Json.Object(File.ReadAllText(file)),"baseUrl")=="https://changed.invalid/v1",channel+": changing endpoint cannot silently reuse credentials");
            bool failed=false;try{ApiSettingsPersistence.Save(folder,next,change,key,"VIRTUAL-KEY-TWO",true,text=>{throw new IOException("Synthetic settings failure");});}catch(IOException){failed=true;}
            Check(failed && old.SequenceEqual(File.ReadAllBytes(Path.Combine(folder,"credential.bin"))) && ReadKey(folder)==key,channel+": failed settings write restores previous encrypted credential bytes");
            Check(Json.Str(Json.Object(File.ReadAllText(file)),"baseUrl")=="https://changed.invalid/v1",channel+": failed save preserves committed settings");
            bool writeCalled=false;failed=false;
            using(var locked=File.Open(Path.Combine(folder,"credential.bin"),FileMode.Open,FileAccess.Read,FileShare.None)){
                try{ApiSettingsPersistence.Save(folder,next,change,key,"VIRTUAL-KEY-TWO",true,text=>writeCalled=true);}catch(IOException){failed=true;}
            }
            Check(failed && !writeCalled && ReadKey(folder)==key,channel+": credential lock prevents settings commit and preserves key");
            var memoryOnly=new Dictionary<string,object>(next);memoryOnly["remember"]=false;
            key=ApiSettingsPersistence.Save(folder,next,memoryOnly,key,"",false,persist);
            Check(key=="VIRTUAL-KEY-ONE" && !File.Exists(Path.Combine(folder,"credential.bin")),channel+": disabling remember removes disk credential but preserves session key");
            var remember=new Dictionary<string,object>(memoryOnly);remember["remember"]=true;
            key=ApiSettingsPersistence.Save(folder,memoryOnly,remember,key,"",false,persist);
            Check(ReadKey(folder)==key,channel+": enabling remember persists existing session key without re-entry");
            key=ApiSettingsPersistence.Save(folder,remember,new Dictionary<string,object>(remember),key,"",true,persist);
            Check(key=="" && !File.Exists(Path.Combine(folder,"credential.bin")),channel+": explicit clear removes both session and remembered key");
            Check(Directory.GetFiles(folder,"*.tmp").Length==0,channel+": staged credential files cleaned after success and failure");
        }
        var a=Config("flowith");var bad=new Dictionary<string,object>(a);bad["baseUrl"]="not a url";bool rejected=false;
        try{ApiSettingsPersistence.Validate(a,bad,false);}catch{rejected=true;}
        Check(rejected,"Changed API address is validated even while Flowith is active");
        bad=new Dictionary<string,object>(a);bad["extra"]="[]";rejected=false;
        try{ApiSettingsPersistence.Validate(a,bad,false);}catch{rejected=true;}
        Check(rejected,"Invalid additional-parameter type is rejected independent of active channel");
        var receipts=new SettingsSaveReceipts();int writes=0;
        string operation=Guid.NewGuid().ToString();
        receipts.Run(operation,()=>writes++);receipts.Run(operation,()=>writes++);
        Check(writes==1,"Lost-reply retry of one operation returns receipt without rewriting settings or credential");
        string failedOperation=Guid.NewGuid().ToString();int failures=0;
        for(int i=0;i<2;i++)try{receipts.Run(failedOperation,()=>{failures++;throw new IOException("Original failure");});}catch(IOException){}
        Check(failures==1,"Failed receipt is replayed without retrying an uncertain storage mutation");
        receipts.Run(Guid.NewGuid().ToString(),()=>writes++);
        Check(writes==2,"A newly edited draft uses a new operation and saves independently");
        string faultFolder=Path.Combine(root,"faults");Directory.CreateDirectory(faultFolder);
        var oldConfig=Config("api");var newConfig=new Dictionary<string,object>(oldConfig);
        ApiSettingsPersistence.Save(faultFolder,oldConfig,newConfig,"","VIRTUAL-OLD",true,text=>{});
        Exception seen=null;
        try{ApiSettingsPersistence.Save(faultFolder,oldConfig,newConfig,"VIRTUAL-OLD","VIRTUAL-NEW",true,
            text=>{throw new IOException("Primary failure");},(path,bytes)=>{throw new IOException("Restore failure");},path=>{throw new IOException("Cleanup failure");});}catch(Exception error){seen=error;}
        Check(seen!=null && seen.Message.Contains("Primary failure") && seen.Message.Contains("Restore failure") && seen.InnerException is AggregateException,"Rollback failure preserves primary and recovery errors instead of replacing them");
        Check(seen.Data["CredentialCleanupError"].ToString()=="Cleanup failure","Cleanup failure is attached without hiding commit/rollback outcome");
        string cleanupKey=ApiSettingsPersistence.Save(faultFolder,oldConfig,newConfig,"VIRTUAL-NEW","VIRTUAL-COMMITTED",true,text=>{},null,path=>{throw new IOException("Cleanup only");});
        Check(cleanupKey=="VIRTUAL-COMMITTED" && ReadKey(faultFolder)==cleanupKey,"Successful commit remains successful when best-effort cleanup fails");
        Console.WriteLine("TOTAL "+checks+" PASS; virtual temporary profiles only; no PS, network or user credentials.");
    }
}
