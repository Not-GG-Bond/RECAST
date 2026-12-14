using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class SelectionReleaseTests {
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static Dictionary<string,object> Meta(){return new Dictionary<string,object>{{"captureHistoryId",7},{"photoshopSession","31/42"},{"selectionReleaseState","pending"}};}
    static Task<string> Finish(Dictionary<string,object> meta,Func<string> release,int attempts=4){return SelectionRelease.Complete(meta,()=>"31/42",release,CancellationToken.None,attempts,1);}
    static void Main(){Test().GetAwaiter().GetResult();}
    static async Task Test(){
        var meta=Meta();int calls=0;
        Check(await Finish(meta,()=>{calls++;return "released";})=="released" && calls==1,"saved selection releases once");
        await Finish(meta,()=>{calls++;return "released";});
        Check(calls==1,"completed capture never deselects a second time");

        meta=Meta();calls=0;
        SelectionRelease.TryOnce(meta,()=>{calls++;throw new PhotoshopBusyException(null);});
        Check(Convert.ToString(meta["selectionReleaseState"])=="busy" && meta.ContainsKey("captureHistoryId"),"busy capture keeps proof without throwing into capture retry");
        Check(await Finish(meta,()=>{calls++;return "released";})=="released" && calls==2,"release-only retry resumes saved capture");

        meta=Meta();calls=0;
        Check(await Finish(meta,()=>{calls++;throw new PhotoshopBusyException(null);})=="busy" && calls==4,"persistent busy stops after bounded attempts");
        foreach(string stale in new[]{"changed-document","changed-history","no-selection","input-held"}){
            meta=Meta();calls=0;
            Check(await Finish(meta,()=>{calls++;if(calls==1)throw new PhotoshopBusyException(null);return stale;})==stale && calls==2,"stop on "+stale+" after busy; never clear newer work");
            await Finish(meta,()=>{calls++;return "released";});Check(calls==2,stale+" remains terminal for this capture");
        }

        meta=Meta();calls=0;int sessions=0;
        Check(await SelectionRelease.Complete(meta,()=>++sessions==1?"31/42":"32/50",()=>{calls++;throw new PhotoshopBusyException(null);},CancellationToken.None,4,1)=="changed-session" && calls==1,"process restart between attempts blocks stale release");
        meta=Meta();meta.Remove("photoshopSession");calls=0;
        Check(await Finish(meta,()=>{calls++;return "released";})=="changed-session" && calls==0,"legacy frozen snapshot cannot clear current selection");
        meta=Meta();meta.Remove("captureHistoryId");calls=0;
        Check(await Finish(meta,()=>{calls++;return "released";})=="not-captured" && calls==0,"full canvas or layer reference has no selection to clear");

        meta=Meta();calls=0;
        Check(await Finish(meta,()=>{calls++;throw new InvalidOperationException("script failed");})=="failed" && calls==1 && Convert.ToString(meta["selectionReleaseError"])=="InvalidOperationException","script failure preserves snapshot and records distinct outcome");
        bool cancelled=false;meta=Meta();calls=0;
        using(var cancel=new CancellationTokenSource()){
            try{await SelectionRelease.Complete(meta,()=>"31/42",()=>{calls++;cancel.Cancel();throw new PhotoshopBusyException(null);},cancel.Token,4,1);}
            catch(OperationCanceledException){cancelled=true;}
        }
        Check(cancelled && calls==1,"cancellation during retry stops without recapture");

        int captures=0,crops=0;meta=Meta();
        var saved=await CaptureWaiter.Capture(()=>{captures++;SelectionRelease.TryOnce(meta,()=>{throw new PhotoshopBusyException(null);});return new Dictionary<string,object>{{"image","original pixels"},{"mask","irregular mask with hole"},{"meta",meta}};},()=>CaptureAccess.Ready,t=>{},CancellationToken.None,1,()=>{crops++;return true;});
        await Finish(meta,()=>"released");
        Check(captures==1 && crops==0 && Convert.ToString(saved["image"])=="original pixels" && Convert.ToString(saved["mask"])=="irregular mask with hole","release busy never recaptures, commits a crop or replaces image/mask");
        meta=Meta();calls=0;int network=0;
        await Finish(meta,()=>{calls++;Check(network==0,"release precedes simulated channel initialization");return "released";});network++;
        Check(calls==1 && network==1,"channel starts after release completes");
    }
}
