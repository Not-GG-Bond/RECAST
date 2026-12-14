using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class MoveRepairSubmissionTests {
    static int checks;
    static string profile;
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);checks++;Console.WriteLine("PASS: "+text);}
    static async Task Reject(Func<Task> action,string text){try{await action();}catch{Check(true,text);return;}throw new Exception("Expected rejection: "+text);}
    static byte[] Png(Color color,int mark=-1){using(var b=new Bitmap(4,4))using(var g=Graphics.FromImage(b))using(var s=new MemoryStream()){g.Clear(color);if(mark>=0)g.FillRectangle(Brushes.White,mark,1,1,2);b.Save(s,ImageFormat.Png);return s.ToArray();}}
    static MoveRepairFrame Frame(bool before){return new MoveRepairFrame{photoshopSession="isolated",documentId=17,layerId=before?1:2,width=4,height=4,historyId=before?"before":"after",png=Png(before?Color.Red:Color.Green),target=new Dictionary<string,object>{{"docId",17},{"sourceLayerId",before?1:2}}};}
    static MoveRepairSession New(){return MoveRepairSession.Begin(profile,Frame(true));}
    static Task<MoveRepairWork> Prepare(MoveRepairSession s){return s.Prepare(Frame(false),new MoveRepairEvidence{generateRequested=true,operationId=Guid.NewGuid().ToString("N"),beforeHistoryId="before",afterHistoryId="after"},new Dictionary<string,object>(),(i,t)=>Task.FromResult(new MoveRepairAnalysis{matched=true,source="A",destination="B",instruction="repair",sourceMask=Png(Color.Black,0),destinationMask=Png(Color.Black,2)}),()=>true,CancellationToken.None);}
    static FillBar Bar(){var bar=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));GC.SuppressFinalize(bar);Field(bar,"startupMode",StartupDiagnosticMode.Parse(""));Field(bar,"folder",profile);return bar;}
    static void Field(object o,string name,object value){o.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(o,value);}
    static async Task LocalHostFailure(){
        var s=New();var work=await Prepare(s);var bar=Bar();int calls=0;
        var settings=new Dictionary<string,object>{{"generationChannel","api"},{"apiRouting","invalid-local"},{"imageModel","synthetic-model"}};
        var request=MoveRepairGeneration.Request(new Dictionary<string,object>(),work,new ReferenceInput[0]);
        await Reject(()=>s.SubmitTracked(work,()=>true,async(w,t)=>{
            calls++;await (Task<object>)typeof(FillBar).GetMethod("RunGeneration",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bar,new object[]{request,MoveRepairGeneration.Capture(w),"",w,settings,"synthetic",t,null});
        },CancellationToken.None),"actual RunGeneration local API-routing preflight rejects");
        Check(calls==1&&!s.Read().submissionStarted&&s.Read().state=="prepared","local delegate rejection is durably unsubmitted, not unknown");
        var retry=await Prepare(MoveRepairSession.Open(profile,s.Id));
        Check(retry.beforeImage==work.beforeImage,"local preflight retry preserves original before");
    }
    static FillResult Result(string batch,int slot,bool present){
        string name=Guid.NewGuid().ToString("N")+".png";if(present)File.WriteAllBytes(Path.Combine(profile,name),Png(Color.Blue));
        return new FillResult{File=name,OutputDirectory=profile,Meta=new Dictionary<string,object>{{"batchId",batch},{"variant",slot}}};
    }
    static void SetResults(FillBar bar,params FillResult[] results){Field(bar,"results",results.ToList());}
    static async Task Partial(bool missing){
        var s=New();var work=await Prepare(s);var bar=Bar();MoveRepairWork capability=null;int sends=0;
        // Distinct extra candidates and another batch may not replace slot 2.
        SetResults(bar,Result("own",1,true),Result("own",3,true),Result("other",2,true),Result("own",2,!missing));
        if(!missing)SetResults(bar,Result("own",1,true),Result("own",1,true),Result("own",3,true),Result("other",2,true));
        await Reject(()=>s.SubmitTracked(work,()=>true,(w,t)=>{
            capability=w;w.submissionStarting();sends++;bar.ConfirmMoveRepairResults(w,"own");return Task.FromResult(true);
        },CancellationToken.None),missing?"missing primary file cannot settle complete":"normal provider subset cannot settle complete");
        var reopened=MoveRepairSession.Open(profile,s.Id);
        Check(reopened.Read().state=="generation-unknown"&&reopened.Read().submissionStarted,"partial output retains submitted identity");
        await Reject(()=>Prepare(reopened),"partial generation cannot be resubmitted");
        Check(sends==1,"partial recovery never repeats provider");
        await Reject(()=>{capability.submissionStarting();return Task.FromResult(true);},"expired provider callback cannot send after return");
    }
    static async Task Cancellation(bool after){
        var s=New();var work=await Prepare(s);using(var stop=new CancellationTokenSource()){
            await Reject(()=>s.SubmitTracked(work,()=>true,(w,t)=>{
                if(after)w.submissionStarting();stop.Cancel();t.ThrowIfCancellationRequested();return Task.FromResult(true);
            },stop.Token),after?"cancel after send boundary propagates":"cancel inside local preparation propagates");
            Check(s.Read().submissionStarted==after&&s.Read().state==(after?"generation-unknown":"prepared"),"cancel preserves exact known send boundary");
            if(!after)Check((await Prepare(MoveRepairSession.Open(profile,s.Id))).beforeImage==work.beforeImage,"pre-send cancellation keeps before retryable");
            else await Reject(()=>Prepare(MoveRepairSession.Open(profile,s.Id)),"post-send cancellation blocks replay");
        }
    }
    static async Task Callbacks(){
        var s=New();var work=await Prepare(s);MoveRepairWork capability=null;int durable=0;
        await s.SubmitTracked(work,()=>true,async(w,t)=>{
            capability=w;
            await Task.WhenAll(Enumerable.Range(0,8).Select(i=>Task.Run(()=>{
                w.submissionStarting();var r=Json.Serializer().Deserialize<MoveRepairRecord>(File.ReadAllText(Path.Combine(profile,"move-repair",s.Id,"session.json")));
                if(r.submissionStarted&&r.state=="submitting")Interlocked.Increment(ref durable);
            })));
            var bar=Bar();SetResults(bar,Result("own",1,true),Result("own",2,true));bar.ConfirmMoveRepairResults(w,"own");
        },CancellationToken.None);
        Check(durable==8&&s.Read().state=="generated","parallel providers see durable first boundary and distinct saved slots complete");
        Check(!File.ReadAllText(Path.Combine(profile,"move-repair",s.Id,"work.json")).Contains("submissionStarting"),"ephemeral callbacks never enter work journal");
        await Reject(()=>{capability.resultsSaved(new[]{1,2});return Task.FromResult(true);},"expired completion callback rejected");
        await Reject(()=>Prepare(s),"completed tracked request never replays");
        s=New();work=await Prepare(s);
        await Reject(()=>s.SubmitTracked(work,()=>true,(w,t)=>{w.submissionStarting();return Task.FromResult(true);},CancellationToken.None),"delegate normal return without delivery proof stays unknown");
        Check(s.Read().state=="generation-unknown","normal return is not complete evidence");
        s=New();work=await Prepare(s);
        await Reject(()=>s.SubmitTracked(work,()=>true,(w,t)=>Task.FromResult(true),CancellationToken.None),"no send and no outputs cannot report generated");
        Check(!s.Read().submissionStarted&&s.Read().state=="prepared","no-submit return stays safely retryable");
        s=New();work=await Prepare(s);
        await Reject(()=>s.SubmitTracked(work,()=>true,(w,t)=>{w.submissionStarting();throw new IOException("lost ack");},CancellationToken.None),"lost ack after provider boundary propagates");
        Check(MoveRepairSession.Open(profile,s.Id).Read().state=="generation-unknown","lost acknowledgement remains durable unknown");
    }
    static async Task Persistence(){
        var s=New();var work=await Prepare(s);int sent=0;
        await Reject(()=>s.SubmitTracked(work,()=>true,(w,t)=>{
            using(var locked=new FileStream(Path.Combine(profile,"move-repair",s.Id,"session.json"),FileMode.Open,FileAccess.Read,FileShare.None)){w.submissionStarting();sent++;}
            return Task.FromResult(true);
        },CancellationToken.None),"checkpoint persistence failure prevents send");
        Check(sent==0&&!s.Read().submissionStarted,"failed durable marker never allows provider");
        Check((await Prepare(MoveRepairSession.Open(profile,s.Id))).beforeImage==work.beforeImage,"failed checkpoint preserves retry and original before");
        s=New();work=await Prepare(s);string file=Path.Combine(profile,"move-repair",s.Id,"session.json");var record=Json.Object(File.ReadAllText(file));record["state"]="preparing-generation";File.WriteAllText(file,Json.Encode(record));
        Check(MoveRepairSession.Open(profile,s.Id).Read().state=="prepared","cold open of interrupted local preparation is retryable");
    }
    static async Task ParallelPartial(bool cancel){
        var s=New();var work=await Prepare(s);int sends=0;var first=new TaskCompletionSource<bool>();
        await Reject(()=>s.SubmitTracked(work,()=>true,async(w,t)=>{
            await Task.WhenAll(Task.Run(()=>{w.submissionStarting();Interlocked.Increment(ref sends);first.SetResult(true);}),Task.Run(async()=>{
                await first.Task;if(cancel)throw new OperationCanceledException();throw new IOException("second branch local failure");
            }));
        },CancellationToken.None),cancel?"parallel sibling cancelled after first sent":"parallel sibling failed locally after first sent");
        Check(sends==1&&s.Read().submissionStarted&&s.Read().state=="generation-unknown","one sent branch keeps whole original request protected");
        await Reject(()=>Prepare(MoveRepairSession.Open(profile,s.Id)),"parallel partial request cannot replay successful branch");
    }
    static Dictionary<string,object> ApiSettings(string url,string protocol){return new Dictionary<string,object>{{"baseUrl",url},{"imageModel","fixture"},{"imageProtocol",protocol},{"extra","{}"},{"geminiExtra","{}"}};}
    static async Task ApiBoundary(){
        using(var api=new ApiClient()){
            int calls=0;
            foreach(string protocol in new[]{"openai","gemini"}){
                await Reject(()=>api.Generate(ApiSettings("bad-url",protocol),"","test",new string[0],"1024x1024",CancellationToken.None,null,null,()=>calls++),protocol+" invalid endpoint never reaches send checkpoint");
                Check(calls==0,"local API error does not mark submitted");
                using(var cts=new CancellationTokenSource()){cts.Cancel();await Reject(()=>api.Generate(ApiSettings("http://127.0.0.1:1",protocol),"","test",new string[0],"1024x1024",cts.Token,null,null,()=>calls++),protocol+" pre-send cancellation keeps marker unset");}
                Check(calls==0,"cancelled API never reaches marker");
            }
            var tcp=new TcpListener(IPAddress.Loopback,0);tcp.Start();int port=((IPEndPoint)tcp.LocalEndpoint).Port;tcp.Stop();
            using(var listener=new HttpListener()){
                listener.Prefixes.Add("http://127.0.0.1:"+port+"/");listener.Start();
                for(int i=0;i<2;i++){
                    string protocol=i==0?"openai":"gemini";int marked=0;
                    var server=Task.Run(async()=>{var c=await listener.GetContextAsync();using(var reader=new StreamReader(c.Request.InputStream))await reader.ReadToEndAsync();Check(Volatile.Read(ref marked)==1,protocol+" loopback receives only after checkpoint");string b64=Convert.ToBase64String(Png(Color.Green));string reply=protocol=="gemini"?Json.Encode(new{candidates=new[]{new{content=new{parts=new[]{new{inlineData=new{mimeType="image/png",data=b64}}}}}}}):Json.Encode(new{data=new[]{new{b64_json=b64}}});byte[] bytes=System.Text.Encoding.UTF8.GetBytes(reply);c.Response.ContentType="application/json";c.Response.ContentLength64=bytes.Length;await c.Response.OutputStream.WriteAsync(bytes,0,bytes.Length);c.Response.Close();});
                    var output=await api.Generate(ApiSettings("http://127.0.0.1:"+port,protocol),"","test",new string[0],"1024x1024",CancellationToken.None,null,null,()=>Interlocked.Increment(ref marked));await server;
                    Check(output.Length==1&&marked==1,protocol+" successful response keeps one send checkpoint");
                }
                // Persistence/target callback failure must fail closed with no HTTP.
                await Reject(()=>api.Generate(ApiSettings("http://127.0.0.1:"+port,"openai"),"","test",new string[0],"1024x1024",CancellationToken.None,null,null,()=>{throw new IOException("save failed");}),"API checkpoint error stops before network");
            }
        }
    }
    static string Env(object value){return Json.Encode(new{ok=true,schemaVersion="1",data=value});}
    static async Task CliBoundaries(){
        int marks=0,sends=0;bool dryFail=true,blockMarker=false;
        DesignFlow.Runner=(a,t)=>{if(a.Contains("--dry-run")){if(dryFail)throw new IOException("dry-run failed");return Env(new{allowed=true});}sends++;Check(marks>0,"DES actual command follows durable checkpoint");throw new IOException("ack lost");};
        try{
            var store=new DesignFlowJobs(Path.Combine(profile,"des"));
            foreach(bool fail in new[]{true,false}){dryFail=fail;var j=store.Create("saved",null,new[]{new Dictionary<string,object>()});int before=marks;await Reject(()=>Task.Run(()=>store.Submit(j,"test","local:libtv:test","1:1","2K",new string[0],CancellationToken.None,1,()=>{marks++;if(blockMarker)throw new IOException();})),fail?"DES dry-run failure is local":"DES ack lost is submitted");Check(marks==before+(fail?0:1),"DES marker excludes preflight");}
            blockMarker=true;var blocked=store.Create("saved",null,new[]{new Dictionary<string,object>()});int count=sends;await Reject(()=>Task.Run(()=>store.Submit(blocked,"test","local:libtv:test","1:1","2K",new string[0],CancellationToken.None,1,()=>{throw new IOException("checkpoint");})),"DES marker error is fail-closed");Check(sends==count&&store.Load(blocked.requestId).state=="not-submitted","DES failed marker never invokes remote command");
        }finally{DesignFlow.Runner=null;}
        marks=sends=0;dryFail=true;
        FlowithCowork.Runner=(a,t)=>{
            if(a[0]=="whoami")return Json.Encode(new{userId="account"});
            if(a.Contains("--dry-run")){if(dryFail)throw new IOException("dry-run");return Json.Encode(new{model="test",jobs=1,estimatedCredits=1});}
            sends++;Check(marks>0,"Flowith actual command follows durable checkpoint");throw new IOException("ack lost");
        };
        try{
            var store=new FlowithJobs(Path.Combine(profile,"flow"));
            foreach(bool fail in new[]{true,false}){dryFail=fail;var j=store.Create(Guid.NewGuid().ToString(),1,new Dictionary<string,object>(),"account");int before=marks;await Reject(()=>Task.Run(()=>store.Submit(j,"test","test","1:1","1k",new string[0],CancellationToken.None,true,()=>marks++)),fail?"Flowith preflight failure is local":"Flowith ack lost is submitted");Check(marks==before+(fail?0:1),"Flowith marker excludes preflight");}
            var blocked=store.Create(Guid.NewGuid().ToString(),1,new Dictionary<string,object>(),"account");int count=sends;await Reject(()=>Task.Run(()=>store.Submit(blocked,"test","test","1:1","1k",new string[0],CancellationToken.None,true,()=>{throw new IOException("checkpoint");})),"Flowith marker error is fail-closed");Check(sends==count&&store.Load(blocked.requestId).state=="not-submitted","Flowith failed marker never invokes remote command");
        }finally{FlowithCowork.Runner=null;}
    }
    static async Task ChannelJournalFailure(bool flow){
        var s=New();var work=await Prepare(s);int sends=0,marks=0;FileStream held=null;
        string dir=Path.Combine(profile,flow?"flow-journal":"des-journal"),journal=null;
        var des=new DesignFlowJobs(dir);var f=new FlowithJobs(dir);
        var dj=flow?null:des.Create("saved",null,new[]{new Dictionary<string,object>()});
        var fj=flow?f.Create(Guid.NewGuid().ToString(),1,new Dictionary<string,object>(),"account"):null;
        journal=Path.Combine(dir,flow?"flowith-jobs":"designflow-jobs",flow?fj.requestId:dj.requestId,"job.json");
        FlowithCowork.Runner=(a,t)=>{if(a.Contains("--dry-run")){held=new FileStream(journal,FileMode.Open,FileAccess.Read,FileShare.None);return Json.Encode(new{model="test",jobs=1,estimatedCredits=1});}sends++;throw new IOException("unexpected send");};
        DesignFlow.Runner=(a,t)=>{if(a.Contains("--dry-run")){held=new FileStream(journal,FileMode.Open,FileAccess.Read,FileShare.None);return Env(new{allowed=true});}sends++;throw new IOException("unexpected send");};
        try{
            await Reject(()=>s.SubmitTracked(work,()=>true,(w,t)=>Task.Run(()=>{
                Action boundary=()=>{marks++;w.submissionStarting();};
                if(flow)f.Submit(fj,"test","test","1:1","1k",new string[0],t,true,boundary);
                else des.Submit(dj,"test","local:libtv:test","1:1","2K",new string[0],t,1,boundary);
            }),CancellationToken.None),(flow?"Flowith":"DES")+" journal IO failure propagates before shared marker");
        }finally{if(held!=null)held.Dispose();FlowithCowork.Runner=null;DesignFlow.Runner=null;}
        Check(sends==0&&marks==0&&!s.Read().submissionStarted&&s.Read().state=="prepared","channel journal failure never claims remote submission");
        Check(Json.Str(Json.Object(File.ReadAllText(journal)),"state")=="prepared","failed channel write retains original prepared journal");
        Check((await Prepare(MoveRepairSession.Open(profile,s.Id))).beforeImage==work.beforeImage,"channel IO retry retains same before snapshot");
    }
    static int Main(string[] args){profile=args[0];Directory.CreateDirectory(profile);try{
        LocalHostFailure().GetAwaiter().GetResult();Partial(false).GetAwaiter().GetResult();Partial(true).GetAwaiter().GetResult();Cancellation(false).GetAwaiter().GetResult();Cancellation(true).GetAwaiter().GetResult();Callbacks().GetAwaiter().GetResult();Persistence().GetAwaiter().GetResult();ParallelPartial(false).GetAwaiter().GetResult();ParallelPartial(true).GetAwaiter().GetResult();ApiBoundary().GetAwaiter().GetResult();CliBoundaries().GetAwaiter().GetResult();ChannelJournalFailure(false).GetAwaiter().GetResult();ChannelJournalFailure(true).GetAwaiter().GetResult();
        Console.WriteLine("Checks: "+checks+"; actual host sources, loopback and mock CLI only; no Photoshop/provider/user settings.");return 0;
    }catch(Exception e){Console.WriteLine("FAIL: "+e);return 1;}}
}
