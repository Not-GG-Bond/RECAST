using System;
using System.Collections.Generic;
using System.Linq;

namespace PSAICanvas {
// A successful open-document snapshot is authoritative. A busy/unavailable
// Photoshop must never be represented by an empty snapshot by the caller.
public static class PendingPlacement {
    public const string Closed="document-closed";
    public const string RetryPaused="retry-paused";
    public static bool Paused(FillResult r){return !r.Pending && Json.Str(r.Meta,"placementState")==RetryPaused;}
    // Legacy captures may omit both dimensions. A partial pair is never safe.
    public static bool ValidTarget(FillResult r){
        int n;
        if(!int.TryParse(Json.Str(r.Meta,"docId"),out n) || n<=0 || string.IsNullOrWhiteSpace(Json.Str(r.Meta,"docName")))return false;
        if(r.Meta.ContainsKey("docWidth")!=r.Meta.ContainsKey("docHeight"))return false;
        foreach(var key in new[]{"docWidth","docHeight","variant","variantCount"})
            if(r.Meta.ContainsKey(key) && (!int.TryParse(Json.Str(r.Meta,key),out n) || n<=0))return false;
        return true;
    }
    public static bool Detached(FillResult result){string state=Json.Str(result.Meta,"placementState");return state==RetryPaused || state==Closed || state=="size-changed" || state=="user-stopped" || state=="needs-review";}
    public static bool Loaded(FillResult result){return !result.Pending && !Detached(result) && (Json.Str(result.Meta,"creationId").Length==0 || Json.Bool(result.Meta,"creationFilled"));}
    public static bool ActiveTarget(FillResult result,Dictionary<string,object> document){
        return document!=null && Json.Bool(document,"active") && Convert.ToInt32(document["docId"])==Convert.ToInt32(result.Meta["docId"]) && Json.Str(result.Meta,"docName")==Json.Str(document,"docName");
    }
    public static FillResult[] Eligible(IEnumerable<FillResult> pending,Dictionary<string,object>[] documents,string session,bool quiet){
        var focus=documents.FirstOrDefault(d=>Json.Bool(d,"active"));
        if(focus==null)return new FillResult[0];
        return pending.Where(r=>r.Pending && ValidTarget(r) && documents.Any(d=>
            Convert.ToInt32(d["docId"])==Convert.ToInt32(r.Meta["docId"]) && Json.Str(d,"docName")==Json.Str(r.Meta,"docName") &&
            (Json.Bool(d,"active") || (quiet && session.Length>0 && Json.Str(r.Meta,"photoshopSession")==session && r.Meta.ContainsKey("docWidth") && r.Meta.ContainsKey("docHeight")))))
            .OrderByDescending(r=>ActiveTarget(r,focus)).ToArray();
    }
    public static void Stop(FillResult r,string reason){
        r.Pending=false;r.Selected=false;r.Meta["placementState"]=reason;
        r.Meta["placementStoppedAt"]=DateTime.Now.ToString("s");
    }
    static bool Changed(FillResult r,Dictionary<string,object> doc,string key){
        return r.Meta.ContainsKey(key) && doc.ContainsKey(key) && Convert.ToInt32(doc[key])>0 && Convert.ToInt32(r.Meta[key])!=Convert.ToInt32(doc[key]);
    }
    public static int Reconcile(IEnumerable<FillResult> results,Dictionary<string,object>[] documents,string session) {
        if(documents==null)throw new ArgumentNullException("documents");
        int changed=0;
        foreach(var result in results.Where(r=>r.Pending)) {
            if(!ValidTarget(result)){Stop(result,"needs-review");changed++;continue;}
            string capturedSession=Json.Str(result.Meta,"photoshopSession");
            var document=documents.FirstOrDefault(d=>Convert.ToInt32(d["docId"])==Convert.ToInt32(result.Meta["docId"]));
            if(document==null || (capturedSession.Length>0 && capturedSession!=session)) {
                Stop(result,Closed);changed++;
            }else if(Changed(result,document,"docWidth") || Changed(result,document,"docHeight")){
                // Even restoring the old dimensions cannot prove the contents are unchanged.
                Stop(result,"size-changed");changed++;
            }else if(Json.Str(result.Meta,"docName")!=Json.Str(document,"docName")) {
                // Save As changes the title without closing the original document.
                result.Meta["docName"]=Json.Str(document,"docName");changed++;
            }
        }
        return changed;
    }
}
}
