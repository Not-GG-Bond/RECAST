using System;
using System.Collections.Generic;
using System.Linq;

namespace PSAICanvas {
// A successful open-document snapshot is authoritative. A busy/unavailable
// Photoshop must never be represented by an empty snapshot by the caller.
public static class PendingPlacement {
    public const string Closed="document-closed";
    public static bool Detached(FillResult result){return Json.Str(result.Meta,"placementState")==Closed;}
    public static bool Loaded(FillResult result){return !result.Pending && !Detached(result) && (Json.Str(result.Meta,"creationId").Length==0 || Json.Bool(result.Meta,"creationFilled"));}
    public static bool ActiveTarget(FillResult result,Dictionary<string,object> document){
        return document!=null && Json.Bool(document,"active") && Convert.ToInt32(document["docId"])==Convert.ToInt32(result.Meta["docId"]) && Json.Str(result.Meta,"docName")==Json.Str(document,"docName");
    }
    public static FillResult[] Eligible(IEnumerable<FillResult> pending,Dictionary<string,object>[] documents,string session,bool quiet){
        var focus=documents.FirstOrDefault(d=>Json.Bool(d,"active"));
        if(focus==null)return new FillResult[0];
        return pending.Where(r=>r.Pending && documents.Any(d=>
            Convert.ToInt32(d["docId"])==Convert.ToInt32(r.Meta["docId"]) && Json.Str(d,"docName")==Json.Str(r.Meta,"docName") &&
            (Json.Bool(d,"active") || (quiet && session.Length>0 && Json.Str(r.Meta,"photoshopSession")==session && r.Meta.ContainsKey("docWidth") && r.Meta.ContainsKey("docHeight")))))
            .OrderByDescending(r=>ActiveTarget(r,focus)).ToArray();
    }
    public static int Reconcile(IEnumerable<FillResult> results,Dictionary<string,object>[] documents,string session) {
        if(documents==null)throw new ArgumentNullException("documents");
        int changed=0;
        foreach(var result in results.Where(r=>r.Pending)) {
            string capturedSession=Json.Str(result.Meta,"photoshopSession");
            var document=documents.FirstOrDefault(d=>Convert.ToInt32(d["docId"])==Convert.ToInt32(result.Meta["docId"]));
            if(document==null || (capturedSession.Length>0 && capturedSession!=session)) {
                result.Pending=false;result.Selected=false;result.Meta["placementState"]=Closed;
                result.Meta["placementStoppedAt"]=DateTime.Now.ToString("s");changed++;
            }else if(Json.Str(result.Meta,"docName")!=Json.Str(document,"docName")) {
                // Save As changes the title without closing the original document.
                result.Meta["docName"]=Json.Str(document,"docName");changed++;
            }
        }
        return changed;
    }
}
}
