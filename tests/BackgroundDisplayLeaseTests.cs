using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace PSAICanvas {
// Compile with the production BackgroundDisplay and PlacementPolling. No Photoshop or network.
class FillResult {public Map Meta; public bool Pending=true;}
static class Json {public static string Str(Map m,string k){return m.ContainsKey(k)?Convert.ToString(m[k]):"";}public static bool Bool(Map m,string k){return m.ContainsKey(k)&&true.Equals(m[k]);}}
static class Photoshop {public static Map ReserveSlot(Map m,bool f){throw new Exception();}public static string RetireSlot(Map m){throw new Exception();}}
static class BatchLayer { public static bool Single(Map m){return true;} public static bool Shared(Map m){return true;} }
static class ColorPreset {public static bool Required(Map m){return false;}}
static class ReturnPixels {public static Map Render(string file,Map meta){return new Map{{"rgba","test"}};}}
public sealed partial class FillBar {
    class Mode {public bool AllowPhotoshopReads=true,IsDiagnostic=false;}
    Mode startupMode=new Mode();bool sceneModal=false,placing=false,closing=false,preparingUpdate=false;
    int lastSceneCount=2,lastSceneDocument=0;DateTime lastSceneAt=DateTime.UtcNow;
    object job=null;string canvasTitle="A";List<FillResult> results=new List<FillResult>();
    PlacementPolling placementPolling=new PlacementPolling();string PendingPlacementKey(){return "task";}
    string ResultPath(FillResult r){return "fixture";}void Status(string a,string b){}
    uint idle=1500;uint IdleMilliseconds(){return idle;}bool SafeReturnNow(bool manual){return !sceneModal&&!ReturnInFlight;}
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
    Task<object> Send(string action,string lease,bool untouched=false,bool verified=false){return DisplayRequest(new Map{{"displayRequest",action},{"marker","m"},{"lease",lease},{"untouched",untouched},{"verified",verified},{"history",9}});}
    async Task Run(bool uncertain){
        var r=new FillResult{Meta=new Map{{"displaySlot","m"},{"docId",2},{"docName","B"},{"docWidth",500},{"docHeight",500}}};results.Add(r);
        var slot=slotsByMarker["m"]=new DisplaySlot{proof=new Map{{"doc",2},{"layer",3},{"history",8},{"name","B"}}};
        await PrepareDisplay(r,1);string first=slot.lease;
        idle=0;Check(await Send("claim",first)==null,"input blocks claim");idle=1500;
        sceneModal=true;Check(await Send("claim",first)==null,"modal blocks claim");sceneModal=false;
        await PrepareDisplay(r,4);string second=slot.lease;
        Check(first!=second&&await Send("claim",first)==null,"new active canvas invalidates old lease");
        Check(true.Equals(await Send("claim",second))&&ReturnInFlight,"claim once");
        Check(await Send("claim",second)==null,"duplicate blocked");
        await Send("finish",second,true);Check(!ReturnInFlight&&!slot.abandoned&&!slot.issued,"confirmed no write can retry");
        await PrepareDisplay(r,4);string third=slot.lease;Check(third!=second&&true.Equals(await Send("claim",third)),"fresh retry");
        Check(await Send("finish",second,true)==null,"ignore stale receipt");
        await Send("finish",third,false,!uncertain);await PrepareDisplay(r,4);
        Check(offer==null&&slot.issued&&slot.shown!=uncertain&&slot.abandoned==uncertain,"no repeat after success or uncertainty");
        if(uncertain){
            bool deferred=false;try{DisplayProof(r);}catch(OperationCanceledException){deferred=true;}
            Check(deferred,"uncertain write waits for expiry");slot.expires=DateTime.UtcNow.AddSeconds(-1);
        }
        Check((int)DisplayProof(r)["history"]==(uncertain?8:9)&&r.Pending,"final conversion uses verified history only");
    }
    static void Main(){Environment.SetEnvironmentVariable("RECAST_DISPLAY_TRIAL","fixture-1.1.5");new FillBar().Run(false).GetAwaiter().GetResult();new FillBar().Run(true).GetAwaiter().GetResult();}
}}
