using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using PSAICanvas;
class DesignFlowChannelTests {
    static int checks,submits,downloads;static decimal cost=0;static bool uncertain;
    static string profile;static string[] previewArgs;
    static readonly string png="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jHDoAAAAASUVORK5CYII=";
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
    static void Fail(Action action,string label){try{action();}catch{Check(true,label);return;}throw new Exception("Expected failure: "+label);}
    static string Arg(IList<string> args,string key){int i=args.IndexOf(key);return i<0?"":args[i+1];}
    static string Envelope(object data){return Json.Encode(new{ok=true,schemaVersion="1",data=data});}
    static object Models(){return new{apiModels=new[]{new{id="api-unknown",label="API",channel="api"}},localModels=new object[]{new{id="banana",label="Banana 2",channel="libtv",maxReferences=8,ratios=new[]{"1:1","3:2"},sizes=new[]{"1K","2K","4K"}},new{id="matrix",label="Matrix",channel="libtv",usesSizeMatrix=true,ratios=new[]{"1:1"},sizes=new[]{"1K"}}}};}
    static string Mock(IList<string> args,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(args[0]=="version")return Envelope(new{version="0.7.22",endpoint="http://127.0.0.1:17372"});
        if(args[0]=="canvas")return Envelope(new{activeCanvases=new[]{new{online=true,title="test",target=new{canvasId="test-canvas",projectId="__root__",workspaceKey="test"}}}});
        if(args[0]=="model")return Envelope(Models());
        if(args[0]=="schema")return File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"schema-fixture.json"));
        if(args.Contains("generate")){
            Check(Arg(args,"--max-credits")=="0" && Arg(args,"--count")=="3","DES exact zero budget and single-node count=3");
            Check(args.Count(a=>a=="--ref")==2,"Full PS/context reference list remains ordered and counted");
            if(args.Contains("--dry-run")){previewArgs=args.Take(args.Count-1).ToArray();return Envelope(new{estimatedCredits=cost,unknownPricingModels=new string[0]});}
            Check(args.Take(args.Count-1).SequenceEqual(previewArgs),"DES submission exactly matches preflight");
            submits++;
            string request=Arg(args,"--request-id").Substring("AI-Fill-".Length);
            Check(new DesignFlowJobs(profile).Load(request).state=="submitting","Journal exists before remote submit");
            if(uncertain)throw new Exception("lost ACK");
            return Envelope(new{commandId="cmd-test",shapeIds=new[]{"shape:test"},status="pending"});
        }
        if(args.Contains("operation"))return Envelope(new{commandId="cmd-test",status="completed",shapeIds=new[]{"shape:test"}});
        if(args.Contains("show"))return Envelope(new{result=new{result=new{inspected=new{node=new{lastError=(string)null,resultUrls=new[]{"asset:asset:a","asset:asset:b","asset:asset:c"}}}}}});
        if(args.Contains("download")){
            string path=Arg(args,"--out");File.WriteAllBytes(path,Convert.FromBase64String(png.Split(',')[1]));downloads++;return Envelope(new{saved=true,outputPath=path});
        }
        throw new Exception("Unexpected mock request");
    }
    static int Main(string[] args){try{
        profile=args[0];Directory.CreateDirectory(profile);
        var runner=typeof(DesignFlow).GetField("Runner",BindingFlags.Static|BindingFlags.NonPublic);runner.SetValue(null,new Func<IList<string>,CancellationToken,string>(Mock));
        var state=DesignFlow.ReadState();Check(state.available && state.models.Length==3,"Official CLI envelopes and mixed catalogue parse");
        Check(state.capabilities.Contains("zero-budget-preflight"),"Connection checks actual schema capabilities, not a fixed version list");
        var incompatible=Json.Object("{\"subcommands\":[]}");
        var contract=typeof(DesignFlow).GetMethod("ContractIssue",BindingFlags.Static|BindingFlags.NonPublic);
        Check(((string)contract.Invoke(null,new object[]{incompatible})).Length>0,"Missing safe submit/recovery contract is rejected");
        Check(state.models.Single(m=>m.id=="matrix").supported==false && state.models.Single(m=>m.id=="api-unknown").supported==false,"Unknown/matrix capabilities cannot silently invent settings");
        Check(DesignFlow.Canvas(state,"")=="test-canvas","Unique online target is task-scoped, not a global canvas use");
        Fail(()=>DesignFlow.Canvas(state,"other"),"Offline explicit canvas never routes to another document");
        Fail(()=>DesignFlow.Endpoint("https://evil.example"),"Remote DesignFlow page rejected");
        Fail(()=>DesignFlow.Endpoint("http://user:secret@127.0.0.1:17372"),"Credentials cannot be smuggled in page URL");
        var settings=new Dictionary<string,object>{{"generationChannel","api"},{"imageModel","gemini-nano-banana-2.1"},{"imageProtocol","gemini"},{"baseUrl","https://example.test"},{"apiCount","2"},{"flowithCount","4"},{"designflowCount","1"},{"resolution","auto"}};
        var routed=DesignFlow.SelectModel(settings,"banana","2",state);Check(Json.Str(routed,"generationChannel")=="designflow"&&Json.Str(routed,"apiCount")=="2"&&Json.Str(routed,"flowithCount")=="4","DES route preserves independent API and Flowith quantity");
        Check(Json.Str(routed,"imageModel")==Json.Str(settings,"imageModel"),"DES does not overwrite original API model");
        var snapshot=FlowithJobs.Snapshot(routed);Check(Json.Str(snapshot,"imageModel")=="banana"&&!Json.Bool(snapshot,"refine"),"DES snapshot routes selected provider and skips API refiner");
        var plan=GenerationPlan.Create(snapshot,1023,900,state.models.Single(m=>m.id=="banana").capabilities);Check(plan.size=="2K"&&plan.aspect=="1:1","DES plan derives model size/aspect from its own settings");
        var api=FlowithCowork.SelectModel(routed,"api","gemini-nano-banana-2.1","3",null);Check(Json.Str(api,"designflowCount")=="3"&&Json.Str(api,"apiCount")=="2","Leaving DES records its quantity and restores API settings");
        var navigation=typeof(CodexChatWindow).GetMethod("AllowedDesignFlowNavigation",BindingFlags.Static|BindingFlags.NonPublic);
        Check((bool)navigation.Invoke(null,new object[]{"http://127.0.0.1:17372/local?canvas=test","http://127.0.0.1:17372"}),"Official local page navigation allowed");
        Check(!(bool)navigation.Invoke(null,new object[]{"https://ps-ai-canvas.local/chat.html","http://127.0.0.1:17372"}),"Canvas cannot navigate into privileged AI Fill chat origin");
        var deliveries=Enumerable.Range(0,3).Select(_=>new Dictionary<string,object>{{"plan",Json.Encode(new GenerationPlan{smartOutpaint=true,width=1023,height=1023})},{"reference",png}}).ToArray();
        var store=new DesignFlowJobs(profile);var job=store.Create("test-canvas",null,deliveries);cost=.1m;
        Fail(()=>store.Submit(job,"test","banana","1:1","2K",new[]{png,png},CancellationToken.None),"Fractional positive price blocks submission");Check(submits==0&&store.Load(job.requestId).state=="not-submitted","Cost protection runs before submit and records safe state");
        cost=0;job=store.Create("test-canvas",null,deliveries);var images=store.Submit(job,"test","banana","1:1","2K",new[]{png,png},CancellationToken.None);
        Check(images.Length==3&&submits==1&&downloads==3,"One DES generation request produces exactly three downloads, not nine");
        var loaded=store.Load(job.requestId);Check(Json.Str(loaded.deliveries[0],"plan").Contains("\"smartOutpaint\":true"),"Recovery retains smart-outpaint delivery plan");
        Fail(()=>store.Submit(loaded,"test","banana","1:1","2K",new[]{png,png},CancellationToken.None),"Downloaded request cannot be resubmitted");
        store.MarkDelivered(loaded,1);store.MarkDelivered(loaded,2);store.MarkDelivered(loaded,3);Check(store.Load(job.requestId).state=="delivered","All consumed results release journal terminal state");
        int before=submits;Check(store.Recover(loaded,CancellationToken.None).Length==3&&submits==before,"Recovery reuses downloaded files without generation");
        uncertain=true;job=store.Create("test-canvas",null,deliveries);Fail(()=>store.Submit(job,"test","banana","1:1","2K",new[]{png,png},CancellationToken.None),"Lost submit ACK remains uncertain");
        before=submits;Fail(()=>store.Recover(store.Load(job.requestId),CancellationToken.None),"Uncertain request without operation ID fails safely");Check(submits==before,"Recovery never retries uncertain submission");
        var cancelled=new CancellationTokenSource();cancelled.Cancel();job=store.Create("test-canvas",null,deliveries);Fail(()=>store.Submit(job,"test","banana","1:1","2K",new[]{png,png},cancelled.Token),"Cancellation prevents new work");Check(submits==before,"Cancelled request submits nothing");
        runner.SetValue(null,null);
        var live=DesignFlow.ReadState();Check(live.available&&live.models.Length>0,"Installed DesignFlow real read-only version/catalogue connection");Console.WriteLine("LIVE "+live.message);Console.WriteLine("PASSED "+checks);return 0;
    }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
}
