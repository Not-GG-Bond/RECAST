using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace PSAICanvas {
public sealed partial class FillBar {
    // A ready offer can be consumed only by the panel that has read the private
    // marker from this exact document/layer. No path or PS command is accepted.
    // The dedicated fixture run additionally rejects all user documents.
    static bool FixtureOnly {get{return Environment.GetEnvironmentVariable("RECAST_DISPLAY_TRIAL")=="fixture-1.1.5";}}
    // Require a panel with input revision tracking and confirmed no-write receipts.
    static bool DisplayEnabled {get{return FixtureOnly && Environment.GetEnvironmentVariable("RECAST_DISABLE_BACKGROUND_DISPLAY")!="1";}}
    // Only use the event-capable panel that negotiated the display protocol.
    bool CanReserveDisplay {get{return DisplayEnabled && (DateTime.UtcNow-listenerAt).TotalSeconds<=15 && lastSceneCount>=2 && !sceneModal && !placing && !closing;}}
    sealed class DisplaySlot {
        public Map proof;
        public FillResult result;
        public Map pixels;
        public string lease;
        public DateTime expires;
        public int active;
        public bool issued,shown,abandoned,rendering,cleanup;
    }
    readonly Dictionary<string,DisplaySlot> slotsByMarker=new Dictionary<string,DisplaySlot>();
    TaskCompletionSource<object> returnListener;
    Map offer;
    DateTime listenerAt;
    bool ReturnInFlight {get{return slotsByMarker.Values.Any(s=>s.issued&&!s.shown&&!s.abandoned&&DateTime.UtcNow<s.expires);}}
    string CreateDisplaySlot(Map meta){
        if(!CanReserveDisplay || (FixtureOnly && Json.Str(meta,"docName")!="RECAST fixture B 115") || !startupMode.AllowPhotoshopReads || startupMode.IsDiagnostic || !meta.ContainsKey("sourceLayerId"))return "";
        if(slotsByMarker.Values.Any(s=>Convert.ToInt32(s.proof["doc"])==Convert.ToInt32(meta["docId"])))return "";
        try{
            var proof=Photoshop.ReserveSlot(meta,FixtureOnly);if(proof==null)return "";
            string marker=Json.Str(proof,"marker");slotsByMarker.Add(marker,new DisplaySlot{proof=proof});meta["displaySlot"]=marker;return marker;
        }catch(Exception){return "";}
    }
    void EndSlotJob(string marker){
        DisplaySlot slot;if(marker==""||!slotsByMarker.TryGetValue(marker,out slot))return;
        if(!results.Any(r=>r.Pending && Json.Str(r.Meta,"displaySlot")==marker))slot.cleanup=true;
    }
    void SweepUnusedSlot(){
        if(placing || closing || preparingUpdate || DateTime.UtcNow<nextSlotSweep)return;
        nextSlotSweep=DateTime.UtcNow.AddSeconds(4);
        var slot=slotsByMarker.Values.FirstOrDefault(s=>s.cleanup && !s.issued && Json.Str(s.proof,"name")==canvasTitle);
        if(slot==null || !SafeReturnNow(false) || IdleMilliseconds()<1200)return;
        try{
            string status=Photoshop.RetireSlot(slot.proof);
            if(status!="wait")slotsByMarker.Remove(Json.Str(slot.proof,"marker"));
        }catch(Exception){nextSlotSweep=DateTime.UtcNow.AddSeconds(30);}
    }
    DateTime nextSlotSweep;
    // The proof lives in memory only. Hand it directly to the final Photoshop
    // transaction; never persist a delete instruction inside result metadata.
    Map DisplayProof(FillResult result){
        string marker=Json.Str(result.Meta,"displaySlot");DisplaySlot slot;
        if(marker=="" || !slotsByMarker.TryGetValue(marker,out slot))return null;
        // An uncertain write must never be repeated. The original history
        // proof will still allow final placement if the pixels were untouched.
        if(slot.issued && !slot.shown && DateTime.UtcNow<slot.expires)throw new OperationCanceledException();
        if(BatchLayer.Single(result.Meta) && !BatchLayer.Shared(result.Meta))return null;
        return new Map(slot.proof){{"written",slot.issued}};
    }
    void CompleteDisplay(FillResult result,Map proof){
        string marker=Json.Str(result.Meta,"displaySlot");DisplaySlot slot;
        if(marker=="" || !slotsByMarker.TryGetValue(marker,out slot))return;
        if(offer!=null && Json.Str(offer,"lease")==slot.lease)offer=null;
        slot.pixels=null;slot.lease=null;
        if(proof!=null)slotsByMarker.Remove(marker);else slot.cleanup=true;
    }
    async Task PrepareDisplay(FillResult result,int activeId){
        DisplaySlot slot;string marker=Json.Str(result.Meta,"displaySlot");
        if((BatchLayer.Single(result.Meta) && !BatchLayer.Shared(result.Meta)) || activeId<=0 || marker=="" || !slotsByMarker.TryGetValue(marker,out slot) || slot.shown || slot.issued || slot.abandoned || slot.rendering || slot.cleanup || ColorPreset.Required(result.Meta))return;
        if(slot.lease!=null && slot.active!=activeId && offer!=null && Json.Str(offer,"lease")==slot.lease){
            offer=null;slot.lease=null;slot.pixels=null;
        }
        if(slot.lease!=null && slot.active==activeId && DateTime.UtcNow<slot.expires)return;
        if(offer!=null && slotsByMarker.Values.Any(s=>s.lease==Json.Str(offer,"lease") && DateTime.UtcNow<s.expires))return;
        slot.rendering=true;
        try{
            var meta=new Map(result.Meta);string file=ResultPath(result);
            if(Convert.ToInt32(meta["docId"])==activeId || Json.Str(meta,"docName")!=Json.Str(slot.proof,"name"))return;
            var buffer=await Task.Run(()=>ReturnPixels.Render(file,meta));
            if(buffer==null || !result.Pending || closing || slot.cleanup || !slotsByMarker.ContainsKey(marker) || offer!=null)return;
            slot.result=result;slot.pixels=buffer;slot.active=activeId;slot.lease=Guid.NewGuid().ToString("N");slot.expires=DateTime.UtcNow.AddMinutes(3);
            offer=new Map{{"fixtureOnly",FixtureOnly},{"name",slot.proof["name"]},{"lease",slot.lease},{"document",slot.proof["doc"]},{"layer",slot.proof["layer"]},{"history",slot.proof["history"]},{"active",activeId},{"width",meta["docWidth"]},{"height",meta["docHeight"]}};
            if(returnListener!=null){returnListener.TrySetResult(null);returnListener=null;}
        }catch(Exception){slot.abandoned=true;}finally{slot.rendering=false;}
    }
    async Task<object> DisplayRequest(Map data){
        if(!DisplayEnabled || startupMode.IsDiagnostic || !startupMode.AllowPhotoshopReads)return new{disabled=true};
        string action=Json.Str(data,"displayRequest");
        if(action=="listen"){
            if(Json.Str(data,"protocol")!="2")return new{disabled=true};
            listenerAt=DateTime.UtcNow;
            if(offer!=null){var pending=slotsByMarker.Values.FirstOrDefault(s=>s.lease==Json.Str(offer,"lease"));
                if(pending!=null && !pending.issued && pending.expires>DateTime.UtcNow){
                    if(placing || closing || preparingUpdate || !SafeReturnNow(false) || IdleMilliseconds()<1200){await Task.Delay(750);return null;}
                    return offer;
                }
                if(pending!=null && !pending.issued){pending.pixels=null;pending.lease=null;}
                offer=null;placementPolling.Ready();
            }
            if(returnListener!=null)return null;
            var waiting=returnListener=new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            await Task.WhenAny(waiting.Task,Task.Delay(6000));
            if(returnListener==waiting)returnListener=null;
            return waiting.Task.IsCompleted?waiting.Task.Result:null;
        }
        DisplaySlot slot;var marker=Json.Str(data,"marker");
        if(!slotsByMarker.TryGetValue(marker,out slot) || slot.lease==null || slot.lease!=Json.Str(data,"lease"))return null;
        if(action=="finish" && slot.issued && !slot.shown && !slot.abandoned){
            int history;
            if(!Json.Bool(data,"untouched") && Json.Bool(data,"verified") && Int32.TryParse(Json.Str(data,"history"),out history) && history>0 && history!=Convert.ToInt32(slot.proof["history"])){
                slot.proof["history"]=history;slot.shown=true;
                if(job==null)Status("预览已写入「"+Json.Str(slot.result.Meta,"docName")+"」· 智能对象待整理","waiting");
            }else if(!Json.Bool(data,"verified") && Json.Bool(data,"untouched")){
                // Retry only a confirmed pre-write interruption, never an uncertain write.
                slot.issued=false;slot.lease=null;
                placementPolling.Wait(PendingPlacementKey(),DateTime.UtcNow);return true;
            }else slot.abandoned=true;
            placementPolling.Ready();return true;
        }
        if((lastSceneDocument>0 && lastSceneDocument!=slot.active && DateTime.UtcNow-lastSceneAt<TimeSpan.FromSeconds(5)) || slot.issued || slot.abandoned || slot.cleanup || slot.result==null || !slot.result.Pending || slot.expires<DateTime.UtcNow || !SafeReturnNow(false) || placing || closing || preparingUpdate || IdleMilliseconds()<1200)return null;
        if(action=="reject"){
            if(offer!=null && Json.Str(offer,"lease")==slot.lease)offer=null;
            slot.pixels=null;slot.lease=null;slot.abandoned=true;placementPolling.Ready();return true;
        }
        if(action=="pixels")return slot.pixels;
        if(action!="claim" || slot.pixels==null)return null;
        slot.pixels=null;slot.issued=true;slot.expires=DateTime.UtcNow.AddSeconds(8);offer=null;return true;
    }
}
}
