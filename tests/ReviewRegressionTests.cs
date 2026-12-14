using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

// Private profiles and mock transports only. No Photoshop or provider calls.
class ReviewRegressionTests {
    static int checks;
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS: "+label);}
    static void Reject(Action action,string label){bool failed=false;try{action();}catch{failed=true;}Check(failed,label);}
    static Dictionary<string,object> Obj(object value){return Json.Object(Json.Encode(value));}
    static bool Listed(CodexChatSession session,string id){return Json.Array(Obj(session.View()),"conversations").OfType<Dictionary<string,object>>().Any(e=>Json.Str(e,"id")==id);}
    static string Pixel(){using(var b=new Bitmap(4,4))using(var stream=new MemoryStream()){b.Save(stream,System.Drawing.Imaging.ImageFormat.Png);return ApiClient.DataUrl(stream.ToArray());}}
    sealed class EchoError : HttpMessageHandler {
        public string expected;public bool gemini;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
            string sent=gemini?request.Headers.GetValues("x-goog-api-key").Single():request.Headers.Authorization.Parameter;
            Check(sent==expected,"Wire credential normalized for "+(gemini?"Gemini":"Bearer"));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized){Content=new StringContent(Json.Encode(new{error=new{message="credential="+sent+" "+new string('x',900)}}))});
        }
    }
    [STAThread]static int Main(string[] args){try{Run(args[0]).GetAwaiter().GetResult();Console.WriteLine("RESULT: "+checks+" PASS / 0 FAIL");return 0;}catch(Exception e){Console.WriteLine("FAIL: "+e);return 1;}}
    static async Task Run(string root){
        Directory.CreateDirectory(root);string png=Pixel();
        string historyRoot=Path.Combine(root,"history");var store=new CreationStore(historyRoot);
        using(var session=new CodexChatSession(historyRoot,a=>a())){
            string original=session.ConversationId;var project=new CreationProject{rules="产品标识不变"};project.Scene.captureFile="capture-fixture";store.Save(original,project);
            byte[] before=File.ReadAllBytes(Path.Combine(historyRoot,"creation",original+".json"));
            session.NewConversation();Check(Listed(session,original),"Rules/capture-only creation remains in history without chat messages");
            session.SwitchConversation(original);Check(store.Load(original).Scene.captureFile=="capture-fixture" && store.Load(original).rules==project.rules,"Returning restores the same creation project");
            Check(before.SequenceEqual(File.ReadAllBytes(Path.Combine(historyRoot,"creation",original+".json"))),"Archiving never rewrites the creation payload");
            session.NewConversation();string legacy=Guid.NewGuid().ToString("N");store.Save(legacy,project);
            // A fresh session exercises discovery of records orphaned by older releases.
            var invalidIds=new List<string>();
            foreach(string invalid in new[]{"null","{broken","{}"}){string id=Guid.NewGuid().ToString("N");invalidIds.Add(id);File.WriteAllText(Path.Combine(historyRoot,"creation",id+".json"),invalid);}
            using(var reopened=new CodexChatSession(historyRoot,a=>a())){
                Check(Listed(reopened,legacy),"Legacy creation-only record is discoverable without an archive");
                reopened.SwitchConversation(legacy);Check(reopened.ConversationId==legacy,"Legacy record can be reopened without creating a different project");
                Check(!Json.Array(Obj(reopened.View()),"messages").Any(),"Legacy fallback never inherits another conversation's messages");
                foreach(string id in invalidIds)Check(!Listed(reopened,id),"Invalid creation record does not break or pollute history: "+id);
            }
            var references=new[]{new ChatReference{number=1,file="fixture.png",source="canvas",name="当前画面"}};
            typeof(CodexChatSession).GetField("referenceContext",Hidden).SetValue(session,references);
            string referenceId=session.ConversationId;session.NewConversation();Check(Listed(session,referenceId),"A saved PS reference alone is archived");
            session.SwitchConversation(referenceId);Check(((ChatReference[])typeof(CodexChatSession).GetField("referenceContext",Hidden).GetValue(session)).Length==1,"Reference-only history retains reference metadata");
        }
        foreach(object limit in new object[]{null,0,3}){
            var raw=new Dictionary<string,object>{{"id","fixture"},{"channel","libtv"},{"kind","image"},{"ratios",new[]{"1:1"}},{"sizes",new[]{"1K"}},{"maxReferences",limit}};
            var model=DesignFlow.NormalizeModels(new Dictionary<string,object>{{"localModels",new[]{raw}}},"0.7.24").Single();
            Check(model.capabilities.maxReferenceImages==(limit==null?(int?)null:Convert.ToInt32(limit)),"Reference limit preserves "+(limit??"unknown"));
            if(limit==null)FlowithJobs.ValidateInputs(model.capabilities,8);
            else Reject(()=>FlowithJobs.ValidateInputs(model.capabilities,Convert.ToInt32(limit)+1),"Explicit reference limit is still enforced: "+limit);
        }
        foreach(bool gemini in new[]{false,true})using(var api=new ApiClient()){
            var field=typeof(ApiClient).GetField("http",Hidden);((HttpClient)field.GetValue(api)).Dispose();
            field.SetValue(api,new HttpClient(new EchoError{expected="private-fixture-key",gemini=gemini}));
            var send=(Task<Dictionary<string,object>>)typeof(ApiClient).GetMethod("Send",Hidden).Invoke(api,new object[]{new Uri("https://fixture.invalid/v1"),new StringContent("{}")," \tprivate-fixture-key \r\n",CancellationToken.None,gemini});
            string error="";try{await send;}catch(Exception e){error=e.Message;}
            Check(error.Contains("密钥已隐藏") && !error.Contains("private-fixture-key") && error.Length<=650,"Padded key is redacted before error truncation for "+(gemini?"Gemini":"Bearer"));
        }
        string flowRoot=Path.Combine(root,"flowith");var jobs=new FlowithJobs(flowRoot);string canvas=Guid.NewGuid().ToString(),account=Guid.NewGuid().ToString();int sends=0;
        foreach(string failure in new[]{"preflight","cost","cancel","image-invalid"}){
            var job=jobs.Create(canvas,1,new Dictionary<string,object>(),account);string directory=Path.Combine(flowRoot,"flowith-jobs",job.requestId);
            File.WriteAllText(Path.Combine(directory,"preserve.txt"),"keep");
            FlowithCowork.Runner=(args,token)=>{
                if(!args.Contains("--dry-run")){sends++;throw new Exception("Unexpected remote send");}
                Check(Directory.GetFiles(directory,"reference-*").Length==1,"Preflight receives the temporary original");
                if(failure=="preflight")throw new Exception("fixture offline");
                if(failure=="cancel")throw new OperationCanceledException();
                return Json.Encode(new{model="fixture",jobs=1,estimatedCredits=(object)null});
            };
            Reject(()=>jobs.Submit(job,"test","fixture","1:1","1k",failure=="image-invalid"?new[]{png,"not-an-image"}:new[]{png},CancellationToken.None,true),"Local failure surfaces: "+failure);
            Check(Directory.GetFiles(directory,"reference-*").Length==0,"All temporary originals removed after "+failure);
            Check(File.Exists(Path.Combine(directory,"job.json")) && File.ReadAllText(Path.Combine(directory,"preserve.txt"))=="keep","Journal and unrelated files retained after "+failure);
            Check(jobs.Load(job.requestId).state== (failure=="cancel"?"not-submitted":"prepared"),"Pre-submit failure never claims a remote submission: "+failure);
        }
        FlowithCowork.Runner=null;Check(sends==0,"All failure regressions invoke zero actual image submissions");
    }
}
