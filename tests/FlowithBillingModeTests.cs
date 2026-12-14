using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using PSAICanvas;

class FlowithBillingModeTests {
    static int checks,prechecks,quotes,sends;
    static string eligibility="eligible",account="isolated-account";
    static decimal? cost=12.5m;
    static readonly List<int> eligibilityCounts=new List<int>(),quoteCounts=new List<int>();
    static string Arg(IList<string> a,string key){int i=a.IndexOf(key);return i<0?"":a[i+1];}
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
    static void Reject(Action action,string label){try{action();}catch{Check(true,label);return;}throw new Exception("Expected rejection: "+label);}
    static string Run(IList<string> a,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(a[0]=="whoami")return Json.Encode(new{userId=account});
        if(a[0]=="models")return Json.Encode(new{models=new[]{new{id="model",title="Test model",kind="image",supportedAspectRatios=new[]{"1:1"},supportedImageSizes=new[]{"1k"}}}});
        if(a[0]=="unlimited-precheck"){
            Interlocked.Increment(ref prechecks);int n=int.Parse(Arg(a,"--n"));lock(eligibilityCounts)eligibilityCounts.Add(n);
            if(n!=1)throw new FlowithOperationException("UNLIMITED_NOT_ELIGIBLE","Only n=1 is eligible");
            if(eligibility!="eligible")throw new FlowithOperationException(eligibility,"Entitlement unavailable");
            return Json.Encode(new{model=Arg(a,"--model"),channel=FlowithCowork.UnlimitedChannel,count=n,eligible=true,precheck="passed"});
        }
        if(a[0]=="image"&&a.Contains("--dry-run")){
            quotes++;quoteCounts.Add(int.Parse(Arg(a,"--n")));
            if(Arg(a,"--ratio")!="1:1"||Arg(a,"--size")!="1k"||Arg(a,"--ref")!="synthetic-ref")throw new Exception("Parameters changed");
            return Json.Encode(new{model=Arg(a,"--model"),jobs=int.Parse(Arg(a,"--n")),estimatedCredits=cost});
        }
        sends++;throw new Exception("No real image/upload command permitted");
    }
    static bool Prepare(int count,bool free,CancellationToken token){return FlowithCowork.PreflightIndependentBatch(new[]{"same prompt","same prompt"},"model","1:1","1k",count,new[]{"synthetic-ref"},account,free,token);}
    static int Main(){try{
        FlowithCowork.Runner=Run;
        foreach(int n in new[]{1,2,3,4}){
            int prior=quotes;
            Check(!Prepare(n,true,CancellationToken.None),n+" independent free results stay free");
            Check(quotes==prior+1&&quoteCounts.Last()==1,"n="+n+" dry-run matches one actual request, duplicate prompts checked once");
        }
        foreach(string error in new[]{"UNLIMITED_NOT_ELIGIBLE","SERVICE_REQUEST_FAILED","UNLIMITED_QUEUE_FULL","NOT_LOGGED_IN"}){
            eligibility=error;int prior=quotes;
            Reject(()=>Prepare(2,true,CancellationToken.None),error+" stops instead of switching to credits");
            Check(quotes==prior,"failed free check does not proceed to paid preflight");
        }
        int reads=prechecks;
        Check(Prepare(2,false,CancellationToken.None),"explicit paid mode works without legacy permission checkbox");
        Check(reads==prechecks,"explicit paid mode does not require unlimited entitlement");
        foreach(decimal? invalid in new decimal?[]{null,0,-1}){cost=invalid;Reject(()=>Prepare(2,false,CancellationToken.None),"paid unknown/zero/negative quote is not invented");}
        cost=12.5m;eligibility="eligible";
        var paidArgs=FlowithCowork.ImageArgs("same prompt","model","1:1","1k",1,new[]{"synthetic-ref"},null);paidArgs.AddRange(new[]{"--credit-budget","12.5","--no-wait"});
        FlowithCowork.ValidatePaidSubmission(paidArgs);Check(true,"official paid budget revalidates the exact single request");
        paidArgs[paidArgs.IndexOf("--credit-budget")+1]="12";Reject(()=>FlowithCowork.ValidatePaidSubmission(paidArgs),"quote above budget is not sent");
        using(var cts=new CancellationTokenSource()){cts.Cancel();int prior=prechecks;Reject(()=>Prepare(2,true,cts.Token),"cancel before batch does no work");Check(prechecks==prior,"cancelled preflight never calls CLI");}
        Reject(()=>Prepare(5,false,CancellationToken.None),"invalid overall count rejected in paid mode too");
        // Real asynchronous capability cache, with only file-existence placeholders
        // and Runner mocks. It must publish n=1 eligibility for the UI total of 3.
        string root=AppDomain.CurrentDomain.BaseDirectory;
        Directory.CreateDirectory(Path.Combine(root,"flowith-runtime"));File.WriteAllText(Path.Combine(root,"flowith-runtime","node.exe"),"");
        Directory.CreateDirectory(Path.Combine(root,"flowith-cowork","scripts"));File.WriteAllText(Path.Combine(root,"flowith-cowork","scripts","index.ts"),"");
        var deadline=DateTime.UtcNow.AddSeconds(5);Dictionary<string,object> state=null;
        do{state=Json.Object(Json.Encode(FlowithFreeCapabilities.Read(account,3,"model")));if(!Json.Bool(state,"checking"))break;Thread.Sleep(10);}while(DateTime.UtcNow<deadline);
        Check(!Json.Bool(state,"checking")&&Json.Array(state,"models").Any(v=>Convert.ToString(v)=="model"),"three-result UI capability cache publishes single-request free model");
        Check(Convert.ToInt32(state["count"])==3,"UI total stays three, not falsely rewritten to one");
        lock(eligibilityCounts)Check(eligibilityCounts.All(n=>n==1),"every entitlement call uses n=1 across helper and capability discovery");
        Check(sends==0,"no submit, upload or paid image executed");
        Console.WriteLine("TOTAL "+checks+" focused offline assertions");return 0;
    }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}finally{FlowithCowork.Runner=null;}}
}
