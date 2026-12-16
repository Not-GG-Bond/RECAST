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
            items=items.Select(r=>(object)new{id=r.Id,number=Number(r),label=Json.Str(r.Meta,"variantLabel"),thumbnail=Thumbnail(r),pending=r.Pending,unavailable=PendingPlacement.Detached(r),selected=object.ReferenceEquals(r,selected)}).ToArray()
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
