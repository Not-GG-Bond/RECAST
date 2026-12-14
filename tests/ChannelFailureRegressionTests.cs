using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using PSAICanvas;
class ChannelFailureRegressionTests {
    static int downloadFailures;
    static int checks,desSubmits,flowSubmits,lookCalls,saveCalls,defaultReads;static bool missingDefault;static string folder,marker;
    static bool loseAck,queryDown;static string png="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jHDoAAAAASUVORK5CYII=";
    static string account="1323a42a-e02a-4fef-b91b-d75da3a86c80";
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);checks++;}
    static void Fail(Action action,string label){try{action();}catch{Check(true,label);return;}throw new Exception("Expected failure: "+label);}
    static string Arg(IList<string> args,string key){int i=args.IndexOf(key);return i<0?"":args[i+1];}
    static string Envelope(object data){return Json.Encode(new{ok=true,schemaVersion="1",data=data});}
    static string DesMock(IList<string> args,CancellationToken token){
        if(args.Contains("node") && args.Contains("ls")){
            Check(args.SequenceEqual(new[]{"--non-interactive","node","ls","--limit","1"}),"Default resolution uses only official read command");
            defaultReads++;return Envelope(new{target=new{canvasId=missingDefault?"":"official-default"}});
        }
        if(args[0]=="version")return Envelope(new{version="0.7.24",endpoint="http://127.0.0.1:17372"});
        if(args[0]=="canvas" && args[1]=="current")return Envelope(new{activeCanvases=new object[0],headlessCanvasSupported=true,boundTarget=new{canvasId="saved-target"}});
        if(args[0]=="canvas" && args[1]=="ls")return Envelope(new{rootCanvases=new[]{new{id="saved-target",title="test"}},projects=new object[0]});
        if(args[0]=="model")return Envelope(new{apiModels=new object[0],localModels=new[]{new{id="local:dreamina:seedream_5.5",channel="dreamina",sizes=new[]{"2K"},ratios=new[]{"1:1"}}}});
        if(args[0]=="schema")return Envelope(new{subcommands=new object[]{
            new{name="node",subcommands=new[]{new{name="generate",flags=new[]{"prompt","model","ratio","size","count","ref","request-id","max-credits","dry-run","no-wait"}},new{name="show",flags=new[]{"node-id"}}}},
            new{name="operation",subcommands=new[]{new{name="wait",flags=new[]{"timeout"}}}},
            new{name="asset",subcommands=new[]{new{name="download",flags=new[]{"asset-id","out","overwrite"}}}}
        }});
        if(args.Contains("generate")){
            bool account=Arg(args,"--model").StartsWith("local:dreamina:")||Arg(args,"--model").StartsWith("local:libtv:");
            Check(account?!args.Contains("--max-credits"):Arg(args,"--max-credits")=="0","Dreamina and LibTV normal mode omit zero-credit budget");
            if(args.Contains("--dry-run"))return Envelope(new{estimatedCredits=0,unknownPricingModels=new[]{Arg(args,"--model")},submitted=false});
            desSubmits++;return Envelope(new{commandId="cmd",shapeIds=new[]{"shape:test"}});
        }
        if(args.Contains("operation"))return Envelope(new{status="completed",shapeIds=new[]{"shape:test"}});
        if(args.Contains("show"))return Envelope(new{result=new{result=new{inspected=new{node=new{resultUrls=new[]{"asset:a","asset:b"}}}}}});
        if(args.Contains("download")){File.WriteAllBytes(Arg(args,"--out"),Convert.FromBase64String(png.Split(',')[1]));return Envelope(new{saved=true});}
        throw new Exception("Unexpected DES mock");
    }
    static string FlowMock(IList<string> args,CancellationToken token){
        if(args[0]=="image" && args.Contains("--dry-run"))return Json.Encode(new{model="model",jobs=1,estimatedCredits=45});
        if(args[0]=="image"){
            flowSubmits++;marker=Arg(args,"--title");if(loseAck)throw new Exception("lost ACK");
            return Json.Encode(new{cards=new[]{new{id="card",kind="image",title=marker,status="running"}}});
        }
        if(args[0]=="look"){
            lookCalls++;Check(Arg(args,"--bound-account")==account,"Original lookup is account-bound");
            if(queryDown || lookCalls==1)throw new Exception("temporary query failure");
            return Json.Encode(new{cards=new[]{new{id="card",kind="image",title=marker,status="finished"}}});
        }
        if(args[0]=="save"){
            if(downloadFailures>0){downloadFailures--;saveCalls++;throw new Exception("temporary CDN failure");}
            saveCalls++;string file=Path.Combine(Arg(args,"--out"),"original.png");File.WriteAllBytes(file,Convert.FromBase64String(png.Split(',')[1]));return Json.Encode(new{saved=new[]{new{file=file}}});
        }
        throw new Exception("Unexpected Flowith mock");
    }
    static int Main(string[] args){try{
        folder=args[0];DesignFlow.Runner=DesMock;
        var state=DesignFlow.ReadState();Check(state.available&&state.headlessCanvasSupported,"Current contract reads headless capability");
        Check(state.canvases.Length==1&&DesignFlow.Canvas(state,"")=="saved-target","Bound default works with no online canvas");
        Check(DesignFlow.Canvas(state,"saved-target")=="saved-target","Explicit saved offline canvas is accepted");
        Fail(()=>DesignFlow.Canvas(state,"missing"),"Unknown target never silently switches");
        state.defaultCanvasId=null;Check(DesignFlow.Canvas(state,"")=="saved-target","Unique saved canvas usable without opening it");
        state.canvases=new object[]{new Dictionary<string,object>{{"online",false},{"target",new Dictionary<string,object>{{"canvasId","a"}}}},new Dictionary<string,object>{{"online",false},{"target",new Dictionary<string,object>{{"canvasId","b"}}}}};
        Fail(()=>DesignFlow.Canvas(state,""),"Ambiguous offline targets require explicit task choice");
        string resolved=DesignFlow.ResolveTaskCanvas(state,"",null,CancellationToken.None);
        Check(resolved=="official-default" && defaultReads==1 && desSubmits==0,"Multiple offline canvases resolve official default without submitting or selecting globally");
        Check(DesignFlow.ResolveTaskCanvas(state,"a",null,CancellationToken.None)=="a" && defaultReads==1,"Explicit valid target stays unchanged without default lookup");
        Fail(()=>DesignFlow.ResolveTaskCanvas(state,"missing",null,CancellationToken.None),"Invalid explicit target never falls back");
        missingDefault=true;Fail(()=>DesignFlow.ResolveTaskCanvas(state,"",null,CancellationToken.None),"Missing official default stops before submission");missingDefault=false;
        var store=new DesignFlowJobs(Path.Combine(folder,"des"));var deliveries=new[]{new Dictionary<string,object>(),new Dictionary<string,object>()};
        var defaultJob=store.Create(resolved,null,deliveries);
        Check(store.Load(defaultJob.requestId).canvasId==resolved,"Resolved target persists only in task journal for original-request recovery");
        var job=store.Create("saved-target",null,deliveries);
        Check(store.Submit(job,"test","local:dreamina:seedream_5.5","1:1","2K",new[]{png},CancellationToken.None).Length==2&&desSubmits==1,"Dreamina unknown pricing uses normal authorized channel; count stays two");
        job=store.Create("saved-target",null,deliveries);
        Check(store.Submit(job,"test","local:libtv:test","1:1","2K",new[]{png},CancellationToken.None).Length==2&&desSubmits==2,"LibTV normal mode can submit with unknown pricing");
        job=store.Create("saved-target",null,deliveries);
        Fail(()=>store.Submit(job,"test","custom:test","1:1","2K",new[]{png},CancellationToken.None),"Other channels retain zero-budget unknown-pricing block");
        Check(desSubmits==2&&store.Load(job.requestId).state=="not-submitted","Non-account protection stops before submit");
        int entitlementReads=0;string entitlement="eligible";
        FlowithCowork.Runner=(a,t)=>{
            if(a[0]=="unlimited-precheck"){
                entitlementReads++;Check(Arg(a,"--user-id")==account && Arg(a,"--n")=="1","Free precheck keeps account and actual single-request count");
                if(entitlement!="eligible")throw new FlowithOperationException(entitlement,"mock entitlement failure");
                return Json.Encode(new{eligible=true,precheck="passed",channel=FlowithCowork.UnlimitedChannel,model="model",count=int.Parse(Arg(a,"--n"))});
            }
            return FlowMock(a,t);
        };
        Check(!FlowithCowork.UseCredits("model",3,account,true),"Eligible free model uses unlimited mode");
        entitlement="UNLIMITED_NOT_ELIGIBLE";Fail(()=>FlowithCowork.UseCredits("model",3,account,true),"Ineligible free selection never silently becomes paid");
        entitlement="SERVICE_REQUEST_FAILED";Fail(()=>FlowithCowork.UseCredits("model",3,account,true),"Failed free verification never silently falls back to paid");
        int readBefore=entitlementReads;Check(FlowithCowork.UseCredits("model",3,account,false)&&entitlementReads==readBefore,"Explicit paid mode does not require free entitlement lookup");
        var paid=FlowithCowork.ImageArgs("test","model","3:2","1k",1,new[]{"local-ref"},"existing-canvas");paid.AddRange(new[]{"--no-wait","--credit-budget","45"});
        FlowithCowork.ValidatePaidSubmission(paid);Check(!paid.Contains("--unlimited")&&Arg(paid,"--n")=="1"&&Arg(paid,"--ref")=="local-ref"&&Arg(paid,"--ratio")=="3:2","Paid dry-run preserves requested model, references, size, ratio and one-job count");
        paid[paid.Count-1]="44";Fail(()=>FlowithCowork.ValidatePaidSubmission(paid),"Price above authorized budget stops paid submit");
        paid.RemoveRange(paid.Count-2,2);Fail(()=>FlowithCowork.ValidatePaidSubmission(paid),"Paid submission requires explicit positive budget");
        Fail(()=>FlowithCowork.EnforceCostProtection(new FlowithPreflightResult{estimatedCredits=45},false),"Unapproved paid request shows quote and stops");
        FlowithCowork.Runner=FlowMock;var flows=new FlowithJobs(Path.Combine(folder,"flow"));var f=flows.Create("8a299634-7254-4efa-bb67-dd0c4c4e74ab",1,new Dictionary<string,object>(),account);
        Check(flows.Submit(f,"test","model","1:1","2k",new[]{png},CancellationToken.None,true).Length==1,"Transient read failure recovers original result");
        Check(flowSubmits==1&&lookCalls==2&&saveCalls==1,"Only lookup retried; submit and download not duplicated");
        int before=lookCalls;Check(flows.Recover(f.requestId,CancellationToken.None).Length==1&&lookCalls==before,"Downloaded recovery reuses original local file");
        loseAck=true;f=flows.Create("8a299634-7254-4efa-bb67-dd0c4c4e74ab",1,new Dictionary<string,object>(),account);
        Fail(()=>flows.Submit(f,"test","model","1:1","2k",new[]{png},CancellationToken.None,true),"Lost submission ACK does not retry submit");
        var uncertain=flows.Load(f.requestId);Check(uncertain.state=="uncertain"&&uncertain.lastErrorCode=="SUBMIT_ACK_UNKNOWN","Uncertain ACK has safe stage-specific journal");
        before=flowSubmits;Check(flows.Recover(f.requestId,CancellationToken.None).Length==1&&flowSubmits==before,"Uncertain original request recovered without generation");
        loseAck=false;queryDown=true;lookCalls=0;f=flows.Create("8a299634-7254-4efa-bb67-dd0c4c4e74ab",1,new Dictionary<string,object>(),account);
        Fail(()=>flows.Submit(f,"test","model","1:1","2k",new[]{png},CancellationToken.None,true),"Read outage fails after bounded retries");
        var waiting=flows.Load(f.requestId);Check(waiting.state=="running"&&waiting.cardIds.Length==1&&waiting.lastErrorCode=="QUERY_INCOMPLETE"&&lookCalls==3,"Known submitted task retains card and running state; three read attempts only");
        Check(uncertain.requestId!=waiting.requestId,"Independent requests retain independent IDs");
        queryDown=false;downloadFailures=1;lookCalls=0;int oldSave=saveCalls,oldSubmit=flowSubmits;
        f=flows.Create("8a299634-7254-4efa-bb67-dd0c4c4e74ab",1,new Dictionary<string,object>(),account);
        Check(flows.Submit(f,"test","model","1:1","2k",new[]{png},CancellationToken.None,true).Length==1,"Transient CDN download retries the existing finished card");
        Check(flowSubmits==oldSubmit+1&&saveCalls==oldSave+2,"Download retry never submits another image");
        downloadFailures=5;oldSave=saveCalls;oldSubmit=flowSubmits;lookCalls=0;
        f=flows.Create("8a299634-7254-4efa-bb67-dd0c4c4e74ab",1,new Dictionary<string,object>(),account);
        Fail(()=>flows.Submit(f,"test","model","1:1","2k",new[]{png},CancellationToken.None,true),"Persistent CDN failure stops after bounded attempts");
        var downloading=flows.Load(f.requestId);Check(saveCalls==oldSave+3&&flowSubmits==oldSubmit+1&&downloading.lastErrorCode=="DOWNLOAD_INCOMPLETE"&&downloading.cardIds.Length==1,"Download outage retains original card and stage after exactly three reads");
        downloadFailures=0;oldSubmit=flowSubmits;Check(flows.Recover(f.requestId,CancellationToken.None).Length==1&&flowSubmits==oldSubmit,"Download recovery reads the original card without generation");
        Console.WriteLine("PASSED "+checks+"; mocks only, no image generation/clipboard/Photoshop access");return 0;
    }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}finally{DesignFlow.Runner=null;FlowithCowork.Runner=null;}}
}
