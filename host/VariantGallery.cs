using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PSAICanvas {
public sealed class VariantGalleryView {
    public object[] batches;
    public string batchId;
    public object[] items;
}
public sealed class VariantGallery {
    readonly string outputs;
    readonly Dictionary<string,string> thumbnails=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> thumbnailFingerprints=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    public VariantGallery(string outputs){this.outputs=outputs;}
    public void Invalidate(string file){try{string key=Path.GetFullPath(file);thumbnails.Remove(key);thumbnailFingerprints.Remove(key);}catch{}}
    public static string BatchKey(FillResult result){string batch=Json.Str(result.Meta,"batchId");return batch.Length>0?batch:result.Id;}
    public static int Number(FillResult result){return result.Meta.ContainsKey("variant")?Convert.ToInt32(result.Meta["variant"]):1;}
    // Only an explicit click can append a cached result. Do not expand a batch
    // to include still-pending, detached or other unselected candidate files.
    internal static List<SharedVariantInput> AppendInputs(FillResult chosen,IEnumerable<FillResult> siblings,Func<FillResult,string> path){
        if(!PendingPlacement.Cached(chosen) || !BatchLayer.Shared(chosen.Meta) || Json.Str(chosen.Meta,"sharedRevision").Length==0)return null;
        var loaded=siblings.Where(PendingPlacement.Loaded).OrderBy(Number).ToList();
        if(loaded.Count==0 || loaded.Count>=10)return null;
        var list=new List<SharedVariantInput>();
        foreach(var row in loaded.Concat(new[]{chosen})){
            var m=row.Meta;int number=Number(row);string name=Json.Str(m,"containerCompName");
            if(number<1 || name!="RECAST "+number || !BatchLayer.Shared(m) || BatchKey(row)!=BatchKey(chosen) ||
               Json.Bool(m,"hasFullOutpaint") || m.ContainsKey("fullCompId") || ColorPreset.Required(m) ||
               Json.Str(m,"containerFile")!=Json.Str(chosen.Meta,"containerFile") || Json.Str(m,"sharedRevision")!=Json.Str(chosen.Meta,"sharedRevision") ||
               (row!=chosen && Json.Str(m,"containerCompId")!=SharedPsdBuilder.CompIdFor(number).ToString()) || list.Any(v=>v.VariantNumber==number))return null;
            string image=path(row);if(!File.Exists(image))return null;
            var b=Json.Array(m,m.ContainsKey("placementBounds")?"placementBounds":"bounds");if(b.Length!=4)return null;
            list.Add(new SharedVariantInput{CompName=name,VariantNumber=number,ImagePath=image,ImageBounds=Array.ConvertAll(b,x=>Convert.ToDouble(x))});
        }
        return list;
    }
    public VariantGalleryView Build(IEnumerable<FillResult> results,string requested=null){
        var all=results.GroupBy(BatchKey).Reverse().ToArray();
        var group=string.IsNullOrEmpty(requested)?all.FirstOrDefault():all.FirstOrDefault(g=>g.Key==requested);
        // Limit navigation only. Keep an explicitly selected older batch visible.
        var groups=all.Take(20).ToList();
        if(group!=null && !groups.Contains(group))groups[groups.Count-1]=group;
        var items=group==null?new FillResult[0]:group.OrderBy(Number).ToArray();
        var selected=items.FirstOrDefault(r=>r.Selected && PendingPlacement.Loaded(r))??items.FirstOrDefault(PendingPlacement.Loaded);
        return new VariantGalleryView {
            batchId=group==null?"":group.Key,
            batches=groups.Select(g=>(object)new{id=g.Key,label=(string.IsNullOrWhiteSpace(g.Last().Created)?"时间未知":g.Last().Created.Replace('T',' '))+" · "+g.Count()+" 张 · "+Json.Str(g.Last().Meta,"docName")}).ToArray(),
            items=items.Select(r=>(object)new{id=r.Id,number=Number(r),label=Json.Str(r.Meta,"variantLabel"),thumbnail=Thumbnail(r),pending=r.Pending || (PendingPlacement.Cached(r) && selected==null),cached=PendingPlacement.Cached(r),unavailable=PendingPlacement.Detached(r),selected=object.ReferenceEquals(r,selected)}).ToArray()
        };
    }
    string Thumbnail(FillResult result){
        try{
            string file=Path.GetFullPath(ResultStorage.PathFor(outputs,result)),cached,previous;
            string fingerprint=VariantPreview.Fingerprint(file,result.Meta);
            if(thumbnails.TryGetValue(file,out cached) && thumbnailFingerprints.TryGetValue(file,out previous) && previous==fingerprint)return cached;
            cached=VariantPreview.Thumbnail(file,result.Meta);
            if(thumbnails.Count>=80){thumbnails.Clear();thumbnailFingerprints.Clear();}thumbnails[file]=cached;thumbnailFingerprints[file]=fingerprint;return cached;
        }catch{return "";}
    }
}
}
