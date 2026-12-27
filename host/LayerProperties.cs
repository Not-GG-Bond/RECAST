using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PSAICanvas {
// File reference and the smart object's selected layer comp bind alternatives
// after renaming, duplication and reopening; saved document IDs may be stale.
public static class LayerProperties {
    public static string FileReference(FillResult result){return BatchLayer.Single(result.Meta)?Json.Str(result.Meta,"containerFile"):result.File;}
    public static string[] AllowedFiles(IEnumerable<FillResult> results){return results.SelectMany(r=>new[]{FileReference(r),Json.Str(r.Meta,"candidateLegacyFile")}).Where(f=>f.Length>0).Distinct().ToArray();}
    static int Comp(IDictionary<string,object> value,string key){int id;return int.TryParse(Json.Str(value,key),out id)?id:-1;}
    public static FillResult Resolve(IEnumerable<FillResult> results,IDictionary<string,object> context){
        if(context==null || !context.ContainsKey("layerId") || Convert.ToInt32(context["layerId"])<1 || !context.ContainsKey("selectedCount") || Convert.ToInt32(context["selectedCount"])!=1)return null;
        string file=Json.Str(context,"fileReference");if(file.Length==0 || Path.GetFileName(file)!=file)return null;
        // Until the first recovered alternative is applied, an older standalone
        // smart object still points to its original PNG rather than the PSD.
        var legacy=results.Where(r=>PendingPlacement.Loaded(r) && Json.Str(r.Meta,"candidateLegacyFile")==file).ToArray();
        if(legacy.Length==1)return legacy[0];
        var matches=results.Where(r=>PendingPlacement.Loaded(r) && FileReference(r)==file).ToArray();
        if(matches.Any(r=>Json.Str(r.Meta,"containerFormat")=="psd-comps"))return matches.LastOrDefault(r=>Comp(context,"compID")>=0 && (Comp(r.Meta,"containerCompId")==Comp(context,"compID") || Comp(r.Meta,"fullCompId")==Comp(context,"compID")));
        return matches.LastOrDefault();
    }
    public static bool SameContext(IDictionary<string,object> a,IDictionary<string,object> b){
        return a!=null && b!=null && new[]{"historyId","parentPath","docWidth","docHeight","docName"}.All(k=>a.ContainsKey(k)==b.ContainsKey(k) && Json.Str(a,k)==Json.Str(b,k)) && new[]{"docId","layerId","selectedCount"}.All(k=>a.ContainsKey(k)&&b.ContainsKey(k)&&Convert.ToInt32(a[k])==Convert.ToInt32(b[k])) && Json.Str(a,"fileReference")==Json.Str(b,"fileReference") && Comp(a,"compID")==Comp(b,"compID");
    }
    public static FillResult Choose(IEnumerable<FillResult> history,IDictionary<string,object> expected,IDictionary<string,object> current,string id){
        if(!SameContext(expected,current))throw new Exception("所选图层已改变，请在当前图层重新选择方案。");
        var results=history.ToArray();var bound=Resolve(results,current);
        if(bound==null)throw new Exception("当前图层不再属于这些生成方案。");
        // A deliberate selection on a copy is still supported. The original
        // bound layer, however, must not silently follow a moved ancestor.
        if(bound.Meta.ContainsKey("sourceParents") && Json.Str(bound.Meta,"docId")==Json.Str(current,"docId") && Json.Str(bound.Meta,"layerId")==Json.Str(current,"layerId") &&
            (Json.Str(bound.Meta,"sourceParents")!=Json.Str(current,"parentPath") || new[]{"docWidth","docHeight"}.Any(k=>bound.Meta.ContainsKey(k) && Json.Str(bound.Meta,k)!=Json.Str(current,k))))
            throw new Exception("原结果层所在组、画板或文档尺寸已变，未替换方案。");
        var chosen=results.FirstOrDefault(r=>r.Id==id && BatchKeyMatches(r,bound) && PendingPlacement.Selectable(r));
        if(chosen==null)throw new Exception("这个方案尚未完成载入。");
        return chosen;
    }
    static bool BatchKeyMatches(FillResult a,FillResult b){return VariantGallery.BatchKey(a)==VariantGallery.BatchKey(b);}
    public static void RememberChoice(IEnumerable<FillResult> siblings,FillResult chosen,IDictionary<string,object> context,bool raw=false){
        string key=Json.Str(context,"docId")+":"+Json.Str(context,"layerId");
        foreach(var sibling in siblings.Where(r=>BatchKeyMatches(r,chosen))){
            var choices=sibling.Meta.ContainsKey("propertiesChoices")?Json.Object(Json.Encode(sibling.Meta["propertiesChoices"])):new Dictionary<string,object>();
            choices[key]=chosen.Id;choices[key+":full"]=raw && Json.Bool(chosen.Meta,"hasFullOutpaint");sibling.Meta["propertiesChoices"]=choices;
        }
    }
    public static string PreferredComp(FillResult preferred,FillResult arriving,int layerId){
        if(preferred==null)return null;
        string name=Json.Str(preferred.Meta,"containerCompName"),key=Json.Str(arriving.Meta,"docId")+":"+layerId;
        if(!preferred.Meta.ContainsKey("propertiesChoices") || Comp(preferred.Meta,"fullCompId")<0)return name;
        var choices=Json.Object(Json.Encode(preferred.Meta["propertiesChoices"]));
        return Json.Bool(choices,key+":full")?name+" Full":name;
    }
    public static FillResult PlacementChoice(IEnumerable<FillResult> history,FillResult arriving,int layerId){
        // A choice on a duplicated/reopened layer must not redirect the frozen
        // original batch. Store display preference separately from input/target.
        var siblings=history.Where(r=>BatchKeyMatches(r,arriving)).ToArray();
        string key=Json.Str(arriving.Meta,"docId")+":"+layerId,id="";
        foreach(var sibling in siblings)if(sibling.Meta.ContainsKey("propertiesChoices")){var choices=Json.Object(Json.Encode(sibling.Meta["propertiesChoices"]));string candidate=Json.Str(choices,key);if(candidate.Length>0)id=candidate;}
        return siblings.FirstOrDefault(r=>r.Id==id && PendingPlacement.Loaded(r));
    }
    public static object View(IEnumerable<FillResult> history,IDictionary<string,object> context,VariantGallery gallery,bool canSelect){
        var results=history.ToArray();var bound=Resolve(results,context);
        if(bound==null)return new{matched=false,items=new object[0],hint="选择一个 RECAST 生成图层查看方案"};
        string batch=VariantGallery.BatchKey(bound);var siblings=results.Where(r=>VariantGallery.BatchKey(r)==batch).ToArray();
        var view=gallery.Build(siblings,batch);
        var items=view.items.Select(value=>{
            var item=Json.Object(Json.Encode(value));
            // The selected thumbnail follows the actual embedded contents. A
            // duplicated layer can therefore show its own independent choice.
            item["selected"]=Json.Str(item,"id")==bound.Id;
            var row=siblings.First(r=>r.Id==Json.Str(item,"id"));
            item["pending"]=!PendingPlacement.Selectable(row);
            item["cached"]=PendingPlacement.Cached(row);
            return (object)item;
        }).ToArray();
        string failure=siblings.Select(r=>Json.Str(r.Meta,"batchFailure")).FirstOrDefault(s=>s.Length>0)??"";
        string requested=Json.Str(bound.Meta,"requestedModel");var preset=ModelCatalog.Find(requested);
        return new{matched=true,batchId=batch,context=context,layerName=Json.Str(context,"layerName"),
            requestedModel=preset==null?requested:preset.label,requestedResolution=Json.Str(bound.Meta,"requestedResolution"),
            instruction=siblings.OrderBy(VariantGallery.Number).Select(r=>r.Instruction).FirstOrDefault(t=>!string.IsNullOrWhiteSpace(t))??"",hasFullOutpaint=Json.Bool(bound.Meta,"hasFullOutpaint"),unprotected=Comp(bound.Meta,"fullCompId")>=0 && Comp(bound.Meta,"fullCompId")==Comp(context,"compID"),items=items,total=bound.Meta.ContainsKey("variantCount")?Convert.ToInt32(bound.Meta["variantCount"]):siblings.Length,canSelect=canSelect,hint=failure.Length>0?"部分方案失败；"+failure:""};
    }
}
}
