using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using PSAICanvas;

// Offline only: no Photoshop, profile writes, provider connections or MCP configuration.
class LinkPlacementTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static void Reject(Action work,string label){try{work();}catch(Exception){Check(true,label);return;}throw new Exception(label);}
    static FillResult Row(int n){return new FillResult{Id="v"+n,File="v"+n+".png",Pending=true,Meta=new Dictionary<string,object>{
        {"batchId","b"},{"containerFormat","psd-comps"},{"containerFile","b-variants.psd"},{"layerMode","single"},{"variant",n},{"variantCount",10},
        {"sourceLayerId",18},{"sourceParents","38/22"},{"photoshopSession","ps1"},{"docName","long.psb"},{"docId",7},{"docWidth",790},{"docHeight",39491}}};}
    static void Main(string[] args){
        var rows=new List<FillResult>();
        foreach(int number in new[]{3,1,7,4,9,2,6,8,5,10}){var row=Row(number);PendingPlacement.ClaimFirst(row,rows);rows.Add(row);}
        var doc=new Dictionary<string,object>(rows[0].Meta){{"active",true}};
        Check(PendingPlacement.Eligible(rows,new[]{doc},"ps1",true).Single().Id=="v3" && rows.Count(PendingPlacement.Cached)==9,"10 results: only first ready (03) eligible, 9 cached");
        var legacy=Enumerable.Range(1,10).Select(Row).ToArray();
        Check(PendingPlacement.NormalizeSharedQueue(legacy) && legacy.Count(r=>r.Pending)==1 && legacy.Count(PendingPlacement.Cached)==9 && !PendingPlacement.NormalizeSharedQueue(legacy),"old ten-row queue collapses exactly once on restart");
        var gallery=new VariantGallery(args[0]);var view=gallery.Build(rows);
        Check(view.items.All(o=>Json.Bool(Json.Object(Json.Encode(o)),"pending")),"no manual switch before first binding");
        var binding=rows[0];binding.Pending=false;binding.Selected=true;binding.Meta["layerId"]=59;binding.Meta["containerCompId"]=103;
        var ctx=new Dictionary<string,object>{{"docWidth",790},{"docHeight",39491},{"docId",7},{"layerId",59},{"selectedCount",1},{"fileReference","b-variants.psd"},{"compID",103},{"historyId",106},{"parentPath","38/22"}};
        Check(LayerProperties.Choose(rows,ctx,ctx,"v1")==rows[1] && !PendingPlacement.Loaded(rows[1]),"cached selectable without fake loaded flag");
        foreach(string key in new[]{"historyId","parentPath","docId","layerId","compID"}){var other=new Dictionary<string,object>(ctx);other[key]=999;Reject(()=>LayerProperties.Choose(rows,ctx,other,"v1"),"reject stale "+key);}
        var regrouped=new Dictionary<string,object>(ctx);regrouped["parentPath"]="38/33";
        Reject(()=>LayerProperties.Choose(rows,regrouped,regrouped,"v1"),"original layer moved before refreshing preview");
        PendingPlacement.Applied(rows[1]);Check(PendingPlacement.Loaded(rows[1]),"mark switched only after success");
        var restored=Json.Serializer().Deserialize<List<FillResult>>(Json.Encode(rows));var late=Row(11);PendingPlacement.ClaimFirst(late,restored);
        Check(PendingPlacement.Cached(late) && Json.Str(late.Meta,"layerId")=="59","restart and late results preserve first binding without new writes");
        var moved=Row(12);moved.Meta["sourceParents"]="38/23";PendingPlacement.ClaimFirst(moved,restored);Check(PendingPlacement.Detached(moved),"mismatched source is quarantined");
        var stopped=Row(1);PendingPlacement.ClaimFirst(stopped,new FillResult[0]);PendingPlacement.Stop(stopped,"user-stopped");var next=Row(2);PendingPlacement.ClaimFirst(next,new[]{stopped});Check(PendingPlacement.Cached(next),"stopping first blocks late automatic fill");
        var bad=Row(1);PendingPlacement.Stop(bad,PendingPlacement.RetryPaused);var valid=Row(2);PendingPlacement.ClaimFirst(valid,new[]{bad});Check(valid.Pending,"bad mask before first claim cannot starve valid candidate");
        var psd=Path.Combine(args[0],"b-variants.psd");File.WriteAllText(psd,"original");
        BatchLayer.RecordRevision(rows,Path.Combine(args[0],"image.png"),binding.Meta);BatchLayer.CheckRevision(psd,rows[1].Meta);
        File.AppendAllText(psd,"edited");Reject(()=>BatchLayer.CheckRevision(psd,rows[1].Meta),"edited shared file not overwritten");
        File.Delete(psd);Reject(()=>BatchLayer.CheckRevision(psd,rows[1].Meta),"lost shared file cannot drop prior comps");
        BatchLayer.RecordRevision(rows,Path.Combine(args[0],"image.png"),binding.Meta);
        Check(Json.Str(binding.Meta,"sharedRevision")=="unverified","post-write stat failure never restarts placement");
        File.WriteAllText(psd,"foreign");Reject(()=>BatchLayer.CheckRevision(psd,rows[1].Meta),"unverified replacement remains blocked");
        var uncertain=Row(8);PendingPlacement.ClaimFirst(uncertain,new FillResult[0]);PendingPlacement.Stop(uncertain,"needs-review");
        var afterLoss=Row(9);PendingPlacement.ClaimFirst(afterLoss,new[]{uncertain});
        Check(!uncertain.Pending && !PendingPlacement.Loaded(uncertain) && PendingPlacement.Cached(afterLoss) && !PendingPlacement.NormalizeSharedQueue(new[]{uncertain,afterLoss}),"lost acknowledgement blocks retries, late takeover and restart");
        var plan=new GenerationPlan{width=790,height=500};plan.CheckPlacementSize(false,true,true);Check(true,"local crop of long PSB accepted");
        plan.height=30000;plan.CheckPlacementSize(false,true,true);Reject(()=>plan.CheckPlacementSize(true,true,true),"expansion padding counts towards shared PSD limit");
        plan.height=30001;Reject(()=>plan.CheckPlacementSize(false,true,true),"shared PSD too tall blocked before submit");
        var patch=Path.Combine(args[0],"image.png");var mask=Path.ChangeExtension(patch,".mask.png");using(var bm=new Bitmap(20,10)){bm.Save(patch,System.Drawing.Imaging.ImageFormat.Png);}
        var meta=new Dictionary<string,object>();Check(VariantPreview.RequireMask(patch,meta)=="","unmasked workflow remains valid");
        meta["correction"]=new Dictionary<string,object>{{"separateLayerMask",true}};Reject(()=>VariantPreview.RequireMask(patch,meta),"legacy separate mask without filename blocked");
        meta["layerMaskFile"]="../image.mask.png";Reject(()=>VariantPreview.RequireMask(patch,meta),"mask directory traversal blocked");
        meta["layerMaskFile"]=Path.GetFileName(mask);File.WriteAllText(mask,"bad");Reject(()=>VariantPreview.RequireMask(patch,meta),"corrupt mask blocked");
        using(var bm=new Bitmap(10,10)){bm.Save(mask,System.Drawing.Imaging.ImageFormat.Png);}Reject(()=>VariantPreview.RequireMask(patch,meta),"dimension mismatch blocked");
        File.Copy(patch,mask,true);Check(VariantPreview.RequireMask(patch,meta)==mask && VariantPreview.Thumbnail(patch,meta).Length>0,"matching RGBA mask accepted");
        string stamp=VariantPreview.Fingerprint(patch,meta);File.Delete(mask);Check(stamp!=VariantPreview.Fingerprint(patch,meta) && VariantPreview.Thumbnail(patch,meta)=="","missing mask invalidates thumbnail without exposing full image");
        Reject(()=>VariantPreview.FullPreview(patch,meta),"full preview also fails closed");
        using(var gate=new PhotoshopScriptGate()){Reject(()=>new PhotoshopScriptGate(),"same-process reentry rejected");}
        using(var gate=new PhotoshopScriptGate()){Check(PhotoshopScriptGate.Executing,"gate reusable after release");}
        // Legacy queue migration safety: sourceLayerId without sourceParents must never guess-place or revive.
        var legacyPng=Path.Combine(args[0],"legacy-1.png");File.Copy(patch,legacyPng,true);
        var legacyShared1=Row(1);legacyShared1.Id="legacy-1";legacyShared1.File="legacy-1.png";legacyShared1.Meta["batchId"]="legacy-b";legacyShared1.Meta.Remove("sourceParents");
        var legacyShared2=Row(2);legacyShared2.Id="legacy-2";legacyShared2.File="legacy-2.png";legacyShared2.Meta["batchId"]="legacy-b";legacyShared2.Meta["sourceParents"]=null;
        var legacyPaused=Row(3);legacyPaused.Id="legacy-3";legacyPaused.File="legacy-3.png";legacyPaused.Meta["batchId"]="legacy-b";legacyPaused.Meta.Remove("sourceParents");PendingPlacement.Stop(legacyPaused,PendingPlacement.RetryPaused);
        var legacySingle=Row(4);legacySingle.Id="legacy-4";legacySingle.File="legacy-4.png";legacySingle.Meta["batchId"]="legacy-single";legacySingle.Meta.Remove("containerFormat");legacySingle.Meta.Remove("sourceParents");
        var legacyDone=Row(5);legacyDone.Id="legacy-5";legacyDone.File="legacy-5.png";legacyDone.Pending=false;legacyDone.Meta["batchId"]="legacy-done";legacyDone.Meta["layerId"]=77;legacyDone.Meta.Remove("sourceParents");
        var root1=Row(1);root1.Id="root-1";root1.File="root-1.png";root1.Meta["batchId"]="root-b";root1.Meta["sourceParents"]="";
        var root2=Row(2);root2.Id="root-2";root2.File="root-2.png";root2.Meta["batchId"]="root-b";root2.Meta["sourceParents"]="";
        var anchorless=Row(1);anchorless.Id="anchorless-1";anchorless.File="anchorless-1.png";anchorless.Meta["batchId"]="anchorless-b";anchorless.Meta.Remove("sourceLayerId");anchorless.Meta.Remove("sourceParents");
        var zeroAnchor=Row(1);zeroAnchor.Id="zero-1";zeroAnchor.File="zero-1.png";zeroAnchor.Meta["batchId"]="zero-b";zeroAnchor.Meta["sourceLayerId"]=0;zeroAnchor.Meta.Remove("sourceParents");zeroAnchor.Meta.Remove("containerFormat");
        var creationRow=Row(1);creationRow.Id="creation-1";creationRow.File="creation-1.png";creationRow.Pending=false;creationRow.Meta["creationId"]="scene-1";creationRow.Meta["placementState"]="creation-preview";creationRow.Meta.Remove("sourceParents");
        Check(PendingPlacement.LegacyAnchor(legacyShared1) && PendingPlacement.LegacyAnchor(legacyShared2) && !PendingPlacement.ValidTarget(legacyShared1) && !PendingPlacement.ValidTarget(legacyShared2),"legacy anchor missing or null sourceParents is rejected as target");
        Check(!PendingPlacement.LegacyAnchor(root1) && PendingPlacement.ValidTarget(root1),"explicit empty sourceParents (root layer) remains valid");
        Check(!PendingPlacement.LegacyAnchor(anchorless) && PendingPlacement.ValidTarget(anchorless) && !PendingPlacement.LegacyAnchor(zeroAnchor) && PendingPlacement.ValidTarget(zeroAnchor),"explicitly anchorless tasks remain valid");
        Check(!PendingPlacement.LegacyAnchor(creationRow) && PendingPlacement.ValidTarget(creationRow),"creation mode is not treated as legacy ordinary anchor");
        Check(PendingPlacement.Eligible(new[]{legacyShared1,legacySingle,root1,anchorless,zeroAnchor},new[]{doc},"ps1",true).Select(r=>r.Id).OrderBy(id=>id).SequenceEqual(new[]{"anchorless-1","root-1","zero-1"}),"legacy tasks are excluded from Eligible while root and anchorless stay eligible");
        var migQueue=new[]{legacyShared1,legacyShared2,legacyPaused,legacySingle,legacyDone,root1,root2,anchorless,zeroAnchor,creationRow};
        Check(PendingPlacement.NormalizeSharedQueue(migQueue),"NormalizeSharedQueue quarantines legacy pending and retry-paused rows");
        Check(new[]{legacyShared1,legacyShared2,legacyPaused,legacySingle}.All(r=>!r.Pending && !PendingPlacement.Paused(r) && !PendingPlacement.Loaded(r) && !PendingPlacement.Cached(r) && !PendingPlacement.Selectable(r) && PendingPlacement.Detached(r) && Json.Str(r.Meta,"placementState")==PendingPlacement.NeedsReview),"quarantined legacy rows enter non-retryable needs-review state");
        Check(File.Exists(legacyPng),"quarantining legacy rows preserves image file on disk");
        Check(PendingPlacement.Loaded(legacyDone) && !PendingPlacement.Detached(legacyDone),"completed legacy record is untouched");
        Check(root1.Pending && Json.Bool(root1.Meta,"autoClaimed") && PendingPlacement.Cached(root2) && anchorless.Pending && zeroAnchor.Pending && Json.Str(creationRow.Meta,"placementState")=="creation-preview","root-layer, anchorless and creation rows are not harmed");
        Check(!PendingPlacement.NormalizeSharedQueue(migQueue),"second NormalizeSharedQueue pass does not revive quarantined legacy rows");
        var lateLegacyShared=Row(6);lateLegacyShared.Id="late-shared";lateLegacyShared.Meta["batchId"]="legacy-done";lateLegacyShared.Meta.Remove("sourceParents");
        PendingPlacement.ClaimFirst(lateLegacyShared,new[]{legacyDone});
        Check(!lateLegacyShared.Pending && !PendingPlacement.Cached(lateLegacyShared) && Json.Str(lateLegacyShared.Meta,"placementState")==PendingPlacement.NeedsReview && !lateLegacyShared.Meta.ContainsKey("layerId"),"late legacy shared result is quarantined without borrowing prior layerId");
        var lateLegacySingle=Row(7);lateLegacySingle.Id="late-single";lateLegacySingle.Meta.Remove("containerFormat");lateLegacySingle.Meta.Remove("sourceParents");
        PendingPlacement.ClaimFirst(lateLegacySingle,new FillResult[0]);
        Check(!lateLegacySingle.Pending && Json.Str(lateLegacySingle.Meta,"placementState")==PendingPlacement.NeedsReview,"late legacy single result is quarantined by ClaimFirst");
        var rootVsLegacy=Row(8);rootVsLegacy.Id="root-vs-legacy";rootVsLegacy.Meta["batchId"]="legacy-done";rootVsLegacy.Meta["sourceParents"]="";
        PendingPlacement.ClaimFirst(rootVsLegacy,new[]{legacyDone});
        Check(!rootVsLegacy.Pending && !PendingPlacement.Cached(rootVsLegacy) && Json.Str(rootVsLegacy.Meta,"placementState")==PendingPlacement.NeedsReview,"root-layer task never borrows binding from a legacy row lacking sourceParents");
        var recLegacy=Row(9);recLegacy.Id="rec-legacy";recLegacy.Meta.Remove("sourceParents");
        var recRoot=Row(10);recRoot.Id="rec-root";recRoot.Meta["sourceParents"]="";
        Check(PendingPlacement.Reconcile(new[]{recLegacy,recRoot,legacyDone},new[]{doc},"ps1")==1 && !recLegacy.Pending && Json.Str(recLegacy.Meta,"placementState")==PendingPlacement.NeedsReview && recRoot.Pending && PendingPlacement.Loaded(legacyDone),"Reconcile pauses legacy pending task while preserving root task and completed legacy record");
        bool damaged;var restarted=ProfileData.ReadHistory(Json.Encode(new[]{
            new FillResult{Id="rs-legacy",File="rs-legacy.png",Pending=true,Meta=new Dictionary<string,object>{{"docId",7},{"docName","long.psb"},{"sourceLayerId",18}}},
            new FillResult{Id="rs-root",File="rs-root.png",Pending=true,Meta=new Dictionary<string,object>{{"docId",7},{"docName","long.psb"},{"sourceLayerId",18},{"sourceParents",""}}},
            new FillResult{Id="rs-done",File="rs-done.png",Pending=false,Meta=new Dictionary<string,object>{{"docId",7},{"docName","long.psb"},{"sourceLayerId",18},{"layerId",55}}}
        }),out damaged);
        Check(!damaged && restarted.Count==3,"legacy task is not profile corruption");
        Check(!PendingPlacement.ValidTarget(restarted[0]) && PendingPlacement.ValidTarget(restarted[1]) && PendingPlacement.NormalizeSharedQueue(restarted) && !restarted[0].Pending && Json.Str(restarted[0].Meta,"placementState")==PendingPlacement.NeedsReview && restarted[1].Pending && PendingPlacement.Loaded(restarted[2]) && !PendingPlacement.NormalizeSharedQueue(restarted),"restart JSON round-trip pauses legacy task while keeping root-layer pending and legacy completed records intact");
        var prior=Row(3);prior.Pending=false;var clicked=Row(1);var unseen=Row(2);var dir=Path.Combine(args[0],"cache-append");Directory.CreateDirectory(dir);
        var set=new[]{prior,clicked,unseen};Func<FillResult,string> fileOf=r=>Path.Combine(dir,r.File);
        foreach(var r in set){
            r.Meta["bounds"]=new int[]{0,0,20,10};File.Copy(patch,fileOf(r));BatchLayer.SetCanvas(r.Meta,fileOf(r));
            if(r!=prior)PendingPlacement.ClaimFirst(r,new[]{prior});
        }
        prior.Meta["containerCompId"]=100003;
        var container=Path.Combine(dir,"b-variants.psd");var stage=Path.Combine(dir,"temp.psd");
        var basis=new SharedVariantInput{CompName="RECAST 3",VariantNumber=3,ImagePath=fileOf(prior),ImageBounds=new double[]{0,0,20,10}};
        SharedPsdBuilder.Build(container,20,10,basis.ImageBounds,new[]{basis},basis.CompName);
        BatchLayer.RecordRevision(set,fileOf(prior),prior.Meta);var inputs=VariantGallery.AppendInputs(clicked,set,fileOf);
        Check(inputs.Count==2 && inputs[0].VariantNumber==3 && inputs[1].VariantNumber==1,"append includes only loaded + clicked, never unseen rows");
        byte[] bytes=File.ReadAllBytes(container);
        Check(BatchLayer.StageAppend(container,stage,clicked.Meta,inputs) && new FileInfo(stage).Length>bytes.Length && bytes.SequenceEqual(File.ReadAllBytes(container)),"deterministic append stages without touching original");
        var writeAt=File.GetLastWriteTimeUtc(container);bytes[bytes.Length-1]^=1;File.WriteAllBytes(container,bytes);File.SetLastWriteTimeUtc(container,writeAt);
        Check(!BatchLayer.StageAppend(container,stage,clicked.Meta,inputs) && bytes.SequenceEqual(File.ReadAllBytes(container)),"same-size/time edited PSD cannot take rebuild shortcut");
        prior.Meta["fullCompId"]=999;Check(VariantGallery.AppendInputs(clicked,set,fileOf)==null,"full outpaint comp not dropped");prior.Meta.Remove("fullCompId");
        prior.Meta["containerCompId"]=66;Check(VariantGallery.AppendInputs(clicked,set,fileOf)==null,"Photoshop-native comps keep original append path");
    }
}
