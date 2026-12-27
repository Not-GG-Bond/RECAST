using System;
using System.Collections.Generic;
using System.Linq;

namespace PSAICanvas {
// A successful open-document snapshot is authoritative. A busy/unavailable
// Photoshop must never be represented by an empty snapshot by the caller.
public static class PendingPlacement {
    public const string Closed="document-closed";
    public const string RetryPaused="retry-paused";
    public const string NeedsReview="needs-review";
    public static bool Paused(FillResult r){return !r.Pending && Json.Str(r.Meta,"placementState")==RetryPaused;}
    static bool HasSourceLayer(IDictionary<string,object> meta){int n;return meta!=null && int.TryParse(Json.Str(meta,"sourceLayerId"),out n) && n>0;}
    static bool HasSourceParents(IDictionary<string,object> meta){object value;return meta!=null && meta.TryGetValue("sourceParents",out value) && value is string;}
    // Pre-upgrade ordinary fill tasks recorded sourceLayerId without sourceParents.
    // An explicit empty string is a valid root-level layer; omission or null is not.
    public static bool LegacyAnchor(FillResult r){return r!=null && r.Meta!=null && Json.Str(r.Meta,"creationId").Length==0 && HasSourceLayer(r.Meta) && !HasSourceParents(r.Meta);}
    // Legacy captures may omit both dimensions. A partial pair is never safe.
    public static bool ValidTarget(FillResult r){return ValidRecord(r) && !LegacyAnchor(r);}
    // A genuine old capture needs migration, not a damaged-profile backup on
    // every launch. Startup normalizes and persists these after deserialization.
    internal static bool ValidRecord(FillResult r){
        int n;
        if(r==null || r.Meta==null)return false;
        if(!int.TryParse(Json.Str(r.Meta,"docId"),out n) || n<=0 || string.IsNullOrWhiteSpace(Json.Str(r.Meta,"docName")))return false;
        if(r.Meta.ContainsKey("docWidth")!=r.Meta.ContainsKey("docHeight"))return false;
        foreach(var key in new[]{"docWidth","docHeight","variant","variantCount"})
            if(r.Meta.ContainsKey(key) && (!int.TryParse(Json.Str(r.Meta,key),out n) || n<=0))return false;
        return true;
    }
    public static bool Detached(FillResult result){string state=Json.Str(result.Meta,"placementState");return state==RetryPaused || state==Closed || state=="size-changed" || state=="user-stopped" || state==NeedsReview;}
    public static bool Cached(FillResult result){return !result.Pending && Json.Str(result.Meta,"placementState")=="cached";}
    public static bool Selectable(FillResult result){return Loaded(result) || Cached(result);}
    // Called on the UI thread immediately before adding the result, with no await
    // between the claim and insertion. The claim survives restart, undo and stop.
    public static void ClaimFirst(FillResult row,IEnumerable<FillResult> history){
        if(row==null || row.Meta==null || !row.Pending || Json.Str(row.Meta,"creationId").Length!=0)return;
        if(LegacyAnchor(row)){Stop(row,NeedsReview);return;}
        if(!BatchLayer.Shared(row.Meta))return;
        var prior=history.FirstOrDefault(r=>VariantGallery.BatchKey(r)==VariantGallery.BatchKey(row) &&
            (Json.Bool(r.Meta,"autoClaimed") || r.Pending || Loaded(r) || Cached(r) || Json.Str(r.Meta,"placementState")=="user-stopped" || Json.Str(r.Meta,"placementState")==NeedsReview));
        if(prior==null){row.Meta["autoClaimed"]=true;return;}
        // A shared batch cannot span two targets. Never borrow another layer's binding.
        if(LegacyAnchor(prior) || HasSourceParents(prior.Meta)!=HasSourceParents(row.Meta) ||
            new[]{"photoshopSession","docId","sourceLayerId","sourceParents"}.Any(k=>Json.Str(prior.Meta,k)!=Json.Str(row.Meta,k))){Stop(row,NeedsReview);return;}
        row.Pending=false;row.Selected=false;row.Meta["placementState"]="cached";
        foreach(string key in new[]{"layerId","sharedRevision"})if(prior.Meta.ContainsKey(key))row.Meta[key]=prior.Meta[key];
    }
    // Pre-upgrade queues could contain ten pending PNGs for one result layer.
    // Do not let a restart bypass the new claim, or revive an interrupted write.
    public static bool NormalizeSharedQueue(IEnumerable<FillResult> history){
        if(history==null)return false;
        var rows=history as IList<FillResult>??history.ToArray();
        bool changed=false;
        foreach(var row in rows){
            if(row!=null && row.Meta!=null && (row.Pending || Paused(row)) && LegacyAnchor(row)){Stop(row,NeedsReview);changed=true;}
        }
        foreach(var group in rows.Where(r=>r!=null && r.Meta!=null && BatchLayer.Shared(r.Meta) && Json.Str(r.Meta,"creationId").Length==0).GroupBy(VariantGallery.BatchKey)){
            var pending=group.Where(r=>r.Pending).ToArray();if(pending.Length==0)continue;
            var claimed=group.Where(r=>!r.Pending && (Loaded(r) || Json.Bool(r.Meta,"autoClaimed") || Json.Str(r.Meta,"placementState")==NeedsReview || Json.Str(r.Meta,"placementState")=="user-stopped")).ToList();
            foreach(var row in pending.OrderByDescending(r=>Json.Bool(r.Meta,"autoClaimed"))){
                bool wasClaimed=Json.Bool(row.Meta,"autoClaimed");
                ClaimFirst(row,claimed);if(!wasClaimed || !row.Pending)changed=true;
                if(row.Pending)claimed.Add(row);
            }
        }
        return changed;
    }
    public static void Applied(FillResult row){if(Cached(row))row.Meta.Remove("placementState");}
    public static bool Loaded(FillResult result){return !result.Pending && !Cached(result) && !Detached(result) && (Json.Str(result.Meta,"creationId").Length==0 || Json.Bool(result.Meta,"creationFilled"));}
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
            if(!ValidTarget(result)){Stop(result,NeedsReview);changed++;continue;}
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
