using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;
class FlowithChannelTests {
    static string[] preflightArgs;static int checks,submits;static decimal? cost=45;static bool unlimitedAllowed=true;static string marker,canvas="8a299634-7254-4efa-bb67-dd0c4c4e74ab",card="ff299634-7254-4efa-bb67-dd0c4c4e74ab",folder,account="1323a42a-e02a-4fef-b91b-d75da3a86c80";
    static string png="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jHDoAAAAASUVORK5CYII=";
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;Console.WriteLine("PASS "+message);}
    static void Throws(Action a,string message){try{a();}catch{Check(true,message);return;}throw new Exception("Expected failure: "+message);}
    static string Arg(IList<string> a,string key){int i=a.IndexOf(key);return i<0?"":a[i+1];}
    static string Mock(IList<string> args,CancellationToken token){
        if(args[0]=="unlimited-precheck"){
            Check(Arg(args,"--user-id")==account,"unlimited eligibility is bound to the verified Flowith user id");
            Check(Arg(args,"--channel")==FlowithCowork.UnlimitedChannel,"precheck uses the channel verified from the installed 0.7.22 adapter");
            if(!unlimitedAllowed)throw new Exception("UNLIMITED_NOT_ELIGIBLE");
            return Json.Encode(new{model=Arg(args,"--model"),channel=Arg(args,"--channel"),count=int.Parse(Arg(args,"--n")),eligible=true,precheck="passed"});
        }
        if(args[0]=="image" && args.Contains("--dry-run")){preflightArgs=args.Where(a=>a!="--dry-run").ToArray();return Json.Encode(new{model=Arg(args,"--model"),jobs=int.Parse(Arg(args,"--n")),estimatedCredits=cost});}
        if(args[0]=="image"){
            var sentArgs=args.Take(args.IndexOf("--title")).Where(a=>a!="--unlimited"&&a!="--bound-account"&&a!=Arg(args,"--bound-account")&&a!="--credit-budget"&&a!=Arg(args,"--credit-budget")).ToArray();
            Check(sentArgs.SequenceEqual(preflightArgs),"submitted prompt/model/ratio/size/count/refs exactly match preflight");
            if(!args.Contains("--unlimited"))Check(Arg(args,"--credit-budget")==cost.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),"paid send budget matches the official preflight instead of an unbounded submission");
            if(args.Contains("--unlimited"))Check(Arg(args,"--bound-account")==account,"unlimited send carries the same bound account to the send boundary");
            submits++;marker=Arg(args,"--title");Check(Arg(args,"--n")=="1","outer batch submits exactly one Cowork image per request");
            var j=new FlowithJobs(folder).Load(marker.Substring("AI-Fill-".Length));Check(j.state=="submitting"&&j.canvasId==canvas,"request and canvas durable before official image starts");
            return Json.Encode(new{cards=new[]{new{id=card,kind="image",status="running",title=marker}}});
        }
        if(args[0]=="look"){Check(Arg(args,"--bound-account")==account,"recovery checks the original job account");return Json.Encode(new{cards=new[]{new{id=card,kind="image",title=marker,status="finished"}}});}
        if(args[0]=="save"){
            Check(Arg(args,"--bound-account")==account,"download checks the original job account");
            var path=Path.Combine(Arg(args,"--out"),"result.png");File.WriteAllBytes(path,Convert.FromBase64String(png.Split(',')[1]));return Json.Encode(new{saved=new[]{new{file=path}}});
        }
        throw new Exception("Unexpected command "+args[0]);
    }
    static int Main(string[] args){
        if(args.Length>0&&args[0]=="--emit-utf8-json"){
            Console.OutputEncoding=new UTF8Encoding(false);
            Console.Write("{\"prompt\":\"白墙、锅盖与百叶\"}");return 0;
        }
        try{
        var child=new ProcessStartInfo{FileName=System.Reflection.Assembly.GetExecutingAssembly().Location,Arguments="--emit-utf8-json",UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        int childExit;string childJson=FlowithCowork.RunProcess(child,5000,CancellationToken.None,out childExit);
        Check(childExit==0&&Json.Str(FlowithCowork.ParseObject(childJson),"prompt")=="白墙、锅盖与百叶","real subprocess UTF-8 preserves Chinese JSON before Flowith parsing");
        folder=args[0];Directory.CreateDirectory(folder);FlowithCowork.Runner=Mock;
        foreach(object price in new object[]{.1m,.4m,45m,0m,-1m,"NaN","Infinity",true}){
            decimal? parsed=FlowithCowork.Credits(new Dictionary<string,object>{{"cost",price}},"cost");
            if(price is decimal && (decimal)price>0)Check(parsed==(decimal)price,"fractional estimate preserved "+price);
            Throws(()=>FlowithCowork.EnforceCostProtection(new FlowithPreflightResult{estimatedCredits=parsed},false),"default protection rejects "+price);
        }
        var upstream=File.ReadAllText(args[1]);Check(upstream.Contains("Math.round(estimates.reduce"),"fixture confirms pinned upstream rounds fractional total");
        cost=0;var rounded=FlowithCowork.Preflight("test","model","1:1","2k",1,new string[0],canvas);
        Throws(()=>FlowithCowork.EnforceCostProtection(rounded,false),"upstream 0.1 rounded to zero is not proof of free entitlement");
        FlowithCowork.EnforceCostProtection(new FlowithPreflightResult{estimatedCredits=.1m},true);Check(true,"explicit paid authorization keeps decimal fee");cost=45;
        var store=new FlowithJobs(folder);var plan=new GenerationPlan{width=1023,height=1023,smartOutpaint=true,outpaintOverlap=0};
        var delivery=new Dictionary<string,object>{{"plan",Json.Encode(plan)},{"prompt","isolated smart prompt"}};
        var blocked=store.Create(canvas,1,delivery,account);int before=submits;unlimitedAllowed=false;
        Throws(()=>store.Submit(blocked,"test","model","1:1","2k",new[]{png},CancellationToken.None),"ineligible model blocked before upload or paid image command");Check(submits==before,"failed unlimited eligibility never invokes image command");unlimitedAllowed=true;
        for(int i=0;i<3;i++){
            var j=store.Create(canvas,1,delivery,account);var images=store.Submit(j,"test","model","1:1","2k",new[]{png},CancellationToken.None,true);Check(images.Length==1,"one returned image restored from official save");
        }Check(submits==3,"three-image batch produces three, not nine");
        int noFeeBefore=submits;var unlimitedJob=store.Create(canvas,1,delivery,account);
        var unlimitedImages=store.Submit(unlimitedJob,"test","gemini-3.1-flash-image","1:1","1k",new[]{png},CancellationToken.None,false);
        Check(unlimitedImages.Length==1&&submits==noFeeBefore+1,"verified unlimited route reaches one official image request without enabling paid credits");
        var denied=store.Create(canvas,1,delivery,account);unlimitedAllowed=false;int deniedBefore=submits;
        Throws(()=>store.Submit(denied,"test","gemini-3.1-flash-image","1:1","1k",new[]{png},CancellationToken.None,false),"ineligible unlimited request fails closed before image submit");
        Check(submits==deniedBefore&&store.Load(denied.requestId).state=="prepared","failed unlimited precheck leaves the request unsubmitted");unlimitedAllowed=true;
        var lost=store.Create(canvas,1,delivery,account);marker=lost.marker;
        FlowithCowork.Runner=(a,t)=>{if(a[0]=="image"&&!a.Contains("--dry-run")){submits++;throw new Exception("lost response");}return Mock(a,t);};
        Throws(()=>store.Submit(lost,"test","model","1:1","2k",new[]{png},CancellationToken.None,true),"lost JSON leaves recoverable uncertain request");
        Check(store.Load(lost.requestId).state=="uncertain","uncertain state durable across service restart");
        int sent=submits;FlowithCowork.Runner=Mock;var restarted=new FlowithJobs(folder);var restored=restarted.Recover(lost.requestId,CancellationToken.None);
        Check(restored.Length==1&&submits==sent,"recovery discovers marker using look/save only, no duplicate image/retry/vary");
        var restoredPlan=Json.Serializer().Deserialize<GenerationPlan>(Json.Str(restarted.Load(lost.requestId).delivery,"plan"));
        Check(restoredPlan.smartOutpaint&&restoredPlan.outpaintOverlap==0&&restoredPlan.width==1023,"restarted smart-outpaint retains document grid and original protection flag");
        Throws(()=>restarted.Submit(restarted.Load(lost.requestId),"test","model","1:1","2k",new[]{png},CancellationToken.None,true),"same submitted request cannot reenter submission");
        var stopped=store.Create(canvas,1,delivery,account);using(var cancel=new CancellationTokenSource()){
            FlowithCowork.Runner=(a,t)=>{if(a[0]=="image"&&!a.Contains("--dry-run")){marker=Arg(a,"--title");submits++;cancel.Cancel();t.ThrowIfCancellationRequested();}return Mock(a,t);};
            Throws(()=>store.Submit(stopped,"test","model","1:1","2k",new[]{png},cancel.Token,true),"local stop interrupts wait without claiming remote cancellation");
        }Check(store.Load(stopped.requestId).state=="uncertain","stop before acknowledgement retains unknown submission for original-request recovery");
        FlowithCowork.Runner=Mock;sent=submits;store.Recover(stopped.requestId,CancellationToken.None);Check(submits==sent,"recover after stop never resends");
        var fresh=store.Create(canvas,1,delivery,account);Check(fresh.requestId!=stopped.requestId,"explicit new generation creates new request");
        FlowithJobs.ValidateInputs(new FlowithModelInfo{supportsImageInput=true,maxReferenceImages=4},4);
        Throws(()=>FlowithJobs.ValidateInputs(new FlowithModelInfo{supportsImageInput=true,maxReferenceImages=4},5),"all internal context images count toward reference limit");
        FlowithJobs.ValidateInputs(new FlowithModelInfo{supportsImageInput=true},1);Check(true,"missing limit follows official imageRequest instead of inventing zero");
        var jpg=ApiClient.DataUrl(new byte[]{255,216,255,0,0,0,0,0,0,0,0,0});var webp=ApiClient.DataUrl(System.Text.Encoding.ASCII.GetBytes("RIFF0000WEBP0000"));
        var files=FlowithJobs.WriteReferences(Path.Combine(folder,"mime"),new[]{png,jpg,webp});Check(files.Select(Path.GetExtension).SequenceEqual(new[]{".png",".jpg",".webp"}),"preflight and production share MIME-correct reference files");
        var original=new Dictionary<string,object>{{"imageModel","original-api"},{"baseUrl","https://example.com"},{"generationChannel","flowith"},{"flowithModel","model"},{"flowithAspect","3:2"},{"flowithSize","4k"},{"apiCount","2"},{"flowithCount","4"}};
        var snap=FlowithJobs.Snapshot(original);Check(Json.Str(original,"imageModel")=="original-api"&&Json.Str(snap,"imageModel")=="model","Flowith snapshot preserves original API settings");
        var model=FlowithCowork.NormalizeModel(Json.Object(@"{""id"":""matrix"",""sizeMatrix"":{""ratios"":[""1:1"",""3:2""],""resolutions"":[""1k"",""4k""],""sizes"":{""1:1"":{""1k"":""1024x1024"",""4k"":""4096x4096""},""3:2"":{""4k"":""4096x2730""}}}}"));
        Check(model.supportedAspectRatios.SequenceEqual(new[]{"1:1","3:2"})&&model.supportedImageSizes.Contains("4k"),"official sizeMatrix normalized without fallback 2k");
        var sized=GenerationPlan.Create(snap,1000,900,model);Check(sized.aspect=="3:2"&&sized.size=="4k","Flowith model size and ratio independent of API protocol");
        snap["flowithAspect"]="auto";snap["flowithSize"]="4k";
        Check(GenerationPlan.Create(snap,1600,1000,model).aspect=="3:2","automatic ratio selected only from model catalogue");
        snap["flowithSize"]="1k";Check(GenerationPlan.Create(snap,1600,1000,model).aspect=="1:1","automatic ratio respects tier matrix");
        snap["flowithAspect"]="3:2";Throws(()=>GenerationPlan.Create(snap,1000,900,model),"unsupported ratio-tier combination blocked before upload");
        Throws(()=>GenerationPlan.Create(snap,1000,900),"unknown sizing catalogue fails closed");
        var inferred=FlowithCowork.NormalizeModel(Json.Object(@"{""sizeMatrix"":{""sizes"":{""4:3"":{""medium"":""1365x1024""}}}}"));
        Check(inferred.supportedAspectRatios.Single()=="4:3"&&inferred.supportedImageSizes.Single()=="medium","matrix keys normalize absent declared arrays");
        var officialCase=FlowithCowork.NormalizeModel(Json.Object(@"{""id"":""case"",""sizeMatrix"":{""ratios"":[""3:2""],""resolutions"":[""1K"",""2K""],""sizes"":{""3:2"":{""1K"":""1024x688"",""2K"":""2048x1360""}}}}"));
        Check(officialCase.sizesByAspect["3:2"].SequenceEqual(new[]{"1k","2k"}),"official uppercase matrix tiers normalize to stable lower-case menu values");
        var routeCatalog=new[]{new FlowithModelInfo{id="matrix",supportedAspectRatios=new[]{"1:1","3:2"},supportedImageSizes=new[]{"1k","4k"},sizesByAspect=new Dictionary<string,string[]>{{"1:1",new[]{"1k","4k"}},{"3:2",new[]{"4k"}}},supportsSizing=true}};
        var routeSettings=new Dictionary<string,object>{{"generationChannel","api"},{"imageModel","gemini-nano-banana-2.1"},{"imageProtocol","gemini"},{"baseUrl","https://example.com/v1"},{"flowithCanvas",canvas},{"flowithModel","matrix"},{"flowithAspect","3:2"},{"flowithSize","1k"},{"apiCount","2"},{"flowithCount","4"}};
        var flowithSelected=FlowithCowork.SelectModel(routeSettings,"flowith","matrix","2",routeCatalog);
        Check(Json.Str(flowithSelected,"generationChannel")=="flowith"&&Json.Str(flowithSelected,"flowithCount")=="4"&&Json.Str(flowithSelected,"apiCount")=="2"&&Json.Str(flowithSelected,"flowithSize")=="4k","API to Flowith routing preserves each channel quantity and repairs an unsupported matrix tier");
        var apiSelected=FlowithCowork.SelectModel(flowithSelected,"api","gemini-nano-banana-2.1","4",routeCatalog);
        Check(Json.Str(apiSelected,"generationChannel")=="api"&&Json.Str(apiSelected,"flowithCount")=="4"&&Json.Str(apiSelected,"apiCount")=="2","Flowith to API routing stores the leaving quantity independently");
        var flowithRestored=FlowithCowork.SelectModel(apiSelected,"flowith","matrix","1",routeCatalog);
        Check(Json.Str(flowithRestored,"flowithCount")=="4"&&Json.Str(flowithRestored,"apiCount")=="1","returning to Flowith restores its own last quantity");
        var beforeFailure=Json.Encode(apiSelected);Throws(()=>FlowithCowork.SelectModel(apiSelected,"flowith","missing","1",routeCatalog),"unavailable model selection fails closed");
        Check(Json.Encode(apiSelected)==beforeFailure,"failed routing leaves persisted settings untouched");
        var apiSnap=new Dictionary<string,object>{{"imageModel","gemini-3-pro-image-preview"},{"imageProtocol","gemini"},{"geminiExtra","{}"},{"resolution","2K"}};
        Check(GenerationPlan.Create(apiSnap,1023,1023).label=="2K","original API planning remains independent of Flowith catalogue");
        var autoModel=new FlowithModelInfo{id="banana3",supportedAspectRatios=new[]{"1:1","3:4"},supportedImageSizes=new[]{"1k","2k","4k","8k"},supportsSizing=true};
        var autoFlow=new Dictionary<string,object>{{"generationChannel","flowith"},{"flowithModel","banana3"},{"flowithAspect","auto"},{"flowithSize","auto"}};
        Check(GenerationPlan.Create(autoFlow,800,800,autoModel).size=="1k","Flowith auto resolution picks 1k for small canvas");
        Check(GenerationPlan.Create(autoFlow,1600,1600,autoModel).size=="2k","Flowith auto resolution picks 2k for medium canvas");
        Check(GenerationPlan.Create(autoFlow,3000,3000,autoModel).size=="4k","Flowith auto resolution picks 4k for large canvas and caps below 8k");
        var desModel=new FlowithModelInfo{id="seedream",supportedAspectRatios=new[]{"1:1","3:4"},supportedImageSizes=new[]{"2K","4K"},supportsSizing=true};
        var autoDes=new Dictionary<string,object>{{"generationChannel","designflow"},{"designflowModel","seedream"},{"designflowAspect","auto"},{"designflowSize","auto"}};
        Check(GenerationPlan.Create(autoDes,800,800,desModel).size=="2K","DesignFlow auto resolution picks smallest supported tier when 1K unavailable");
        Check(GenerationPlan.Create(autoDes,3000,3000,desModel).size=="4K","DesignFlow auto resolution picks 4K for large canvas");
        Console.WriteLine("TOTAL "+checks+" assertions; no network, credentials, Photoshop or clipboard accessed");return 0;
    }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}finally{FlowithCowork.Runner=null;}}
}
