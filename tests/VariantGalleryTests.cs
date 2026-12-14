using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using PSAICanvas;
class VariantGalleryTests {
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    static Dictionary<string,object> Item(object value){return Json.Object(Json.Encode(value));}
    static FillResult Result(string id,string batch,int number,bool pending=false){return new FillResult{Id=id,File=id+".png",Created="2026-10-26T18:00:00",Pending=pending,Meta=new Dictionary<string,object>{{"batchId",batch},{"variant",number},{"docId",17},{"docName","isolated test"}}};}
    static void Save(string path,Color color,int width=40,int height=30){using(var image=new Bitmap(width,height)){using(var g=Graphics.FromImage(image))g.Clear(color);using(var stream=new MemoryStream()){image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);File.WriteAllBytes(path,stream.ToArray());}}}
    static string Background(string folder,string batch,Color color){using(var image=new Bitmap(160,100)){using(var g=Graphics.FromImage(image))g.Clear(color);using(var stream=new MemoryStream()){image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);return VariantPreview.SaveBackground(folder,batch,"data:image/png;base64,"+Convert.ToBase64String(stream.ToArray()));}}}
    static string Preview(VariantGallery gallery,FillResult result){return Json.Str(Item(gallery.Build(new[]{result}).items[0]),"thumbnail");}
    static Color Pixel(string preview,int x,int y){using(var stream=new MemoryStream(Convert.FromBase64String(preview.Split(',')[1])))using(var image=new Bitmap(stream))return image.GetPixel(x,y);}
    static bool Same(Color a,Color b){return a.ToArgb()==b.ToArgb();}
    static void CompletePreviews(string parent){
        string folder=Path.Combine(parent,"complete-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        Color blue=Color.FromArgb(30,90,150);var result=Result("complete","complete",1);result.OutputDirectory=folder;string file=Path.Combine(folder,result.File);Save(file,Color.Red);
        result.Meta["previewBaseFile"]=Background(folder,"shared",blue);result.Meta["previewBounds"]=new double[]{0,0,160,100};result.Meta["bounds"]=new double[]{60,40,100,70};
        var gallery=new VariantGallery(folder);string first=Preview(gallery,result),history=Json.Encode(new[]{result});
        Check(Same(Pixel(first,40,40),blue) && Same(Pixel(first,160,110),Color.Red),"gallery renders the full document background plus its selected patch instead of only the masked result");
        Check(Preview(gallery,result)==first && Json.Encode(new[]{result})==history,"repeated full-preview reads leave saved metadata and selected state untouched");
        string basePath=Path.Combine(folder,".recast-previews",Json.Str(result.Meta,"previewBaseFile"));
        Background(folder,"shared",Color.Purple);File.SetLastWriteTimeUtc(basePath,DateTime.UtcNow.AddMinutes(1));
        string sidecarChanged=Preview(gallery,result);
        Check(sidecarChanged!=first && Same(Pixel(sidecarChanged,40,40),Color.Purple) && Same(Pixel(sidecarChanged,160,110),Color.Red),"updating only the background sidecar invalidates the cached composite using its fingerprint");
        Save(file,Color.Lime);File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddMinutes(2));
        string patchChanged=Preview(gallery,result);Check(patchChanged!=sidecarChanged && Same(Pixel(patchChanged,160,110),Color.Lime),"patch file updates refresh cached previews independently of the source snapshot");
        Save(file,Color.Gold);gallery.Invalidate(file);string graded=Preview(gallery,result);
        Check(graded!=patchChanged && Same(Pixel(graded,160,110),Color.Gold) && Same(Pixel(graded,40,40),Color.Purple),"preset invalidation recomposites the final patch while protecting original background colors");
        result.Meta["placementBounds"]=new double[]{10,10,50,40};string geometry=Preview(gallery,result);
        Check(geometry!=graded && Same(Pixel(geometry,60,40),Color.Gold) && Same(Pixel(geometry,160,110),Color.Purple),"the thumbnail cache distinguishes geometry changes even when patch and base files stay the same");
        result.Meta.Remove("placementBounds");
        string legacyForCurrentPatch=VariantPreview.Thumbnail(file,new Dictionary<string,object>());
        foreach(string key in new[]{"docWidth","docHeight"}) {
            string valid=Preview(gallery,result);result.Meta[key]="invalid";
            Check(valid!=legacyForCurrentPatch && Preview(gallery,result)==legacyForCurrentPatch,"an invalid optional "+key+" cannot reuse a full-preview cache entry created while that field was absent");
            result.Meta.Remove(key);Check(Preview(gallery,result)==valid,"removing invalid optional "+key+" restores the saved composite without requiring file changes");
        }
        string stateFile=Path.Combine(folder,"preview-history.json");File.WriteAllText(stateFile,Json.Encode(new[]{result}));
        var restored=Json.Serializer().Deserialize<FillResult[]>(File.ReadAllText(stateFile));
        Check(Preview(new VariantGallery(folder),restored[0])==Preview(gallery,result),"a newly constructed gallery restores full previews from saved metadata and the shared background");
        string externalFolder=Path.Combine(parent,"external-complete-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(externalFolder);
        var external=Result(result.Id,"external-full",1);external.OutputDirectory=externalFolder;external.Meta=new Dictionary<string,object>(result.Meta);
        external.Meta["previewBaseFile"]=Background(externalFolder,"shared",Color.Cyan);Save(Path.Combine(externalFolder,external.File),Color.Gold);
        string other=Preview(gallery,external);
        Check(Same(Pixel(other,40,40),Color.Cyan) && !Same(Pixel(Preview(gallery,result),40,40),Color.Cyan),"identical patch and sidecar basenames in different output directories never share composite cache entries");
        var malformed=Result("malformed","malformed",1);malformed.OutputDirectory=folder;malformed.File=result.File;malformed.Meta=new Dictionary<string,object>(result.Meta);malformed.Meta["previewBaseFile"]="../preview-history.json";
        string legacy=VariantPreview.Thumbnail(file,new Dictionary<string,object>());
        Check(Preview(gallery,malformed)==legacy,"invalid sidecar metadata degrades to legacy without reading outside the result-local preview directory");
        File.WriteAllBytes(basePath,new byte[]{1,2,3,4});
        Check(Preview(gallery,result)==legacy,"corrupt sidecar metadata cannot retain a stale full preview or crash the gallery");
        Background(folder,"shared",Color.Purple);File.SetLastWriteTimeUtc(basePath,DateTime.UtcNow.AddMinutes(3));
        Check(Same(Pixel(Preview(gallery,result),40,40),Color.Purple),"repairing a background immediately restores the full composite after a safe fallback");
        bool bounded=true;
        for(int i=0;i<90;i++){var next=Result("cache-"+i,"cache-"+i,1);next.OutputDirectory=folder;Save(Path.Combine(folder,next.File),Color.Red,8,8);bounded&=Preview(gallery,next).StartsWith("data:image/png;base64,");}
        var cache=(System.Collections.IDictionary)typeof(VariantGallery).GetField("thumbnails",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(gallery);
        var fingerprints=(System.Collections.IDictionary)typeof(VariantGallery).GetField("thumbnailFingerprints",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(gallery);
        Check(bounded && cache.Count<=80 && fingerprints.Count==cache.Count,"thumbnail images and fingerprint bookkeeping remain bounded together to at most 80 entries");
    }
    static void Main(string[] args){try{
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
        var results=new List<FillResult>{Result("legacy","",1),Result("old","old-batch",1)};
        for(int i=1;i<=4;i++){
            var result=Result("new-"+i,"new-batch",i,i==4);result.Selected=i==2;results.Add(result);
            using(var bitmap=new Bitmap(600,400)){using(var g=Graphics.FromImage(bitmap))g.Clear(Color.FromArgb(120,50*i,100,160));bitmap.Save(Path.Combine(folder,result.File),System.Drawing.Imaging.ImageFormat.Png);}
        }
        var gallery=new VariantGallery(folder);var latest=gallery.Build(results);
        Check(latest.batchId=="new-batch" && latest.items.Length==4 && latest.batches.Length==3,"latest batch includes all four ordered variants without mixing old batches");
        Check(Enumerable.Range(0,4).All(i=>Convert.ToInt32(Item(latest.items[i])["number"])==i+1),"thumbnail order follows variant numbers");
        Check(Json.Bool(Item(latest.items[1]),"selected") && !Json.Bool(Item(latest.items[0]),"selected") && Json.Bool(Item(latest.items[3]),"pending"),"confirmed selection and pending state are exposed independently");
        string image=Json.Str(Item(latest.items[0]),"thumbnail");
        using(var stream=new MemoryStream(Convert.FromBase64String(image.Split(',')[1])))using(var bitmap=new Bitmap(stream))Check(bitmap.Width==320 && bitmap.Height==200 && bitmap.GetPixel(160,100).A==255,"legacy gallery uses bounded 320x200 PNG thumbnails with a visible alpha checkerboard");
        Check(gallery.Build(results,"old-batch").items.Length==1 && gallery.Build(results,"legacy").batchId=="legacy","older batches and pre-batch results remain accessible");
        Check(gallery.Build(new FillResult[0]).items.Length==0,"empty history renders an empty gallery");
        results[0].File="../settings.json";Check(Json.Str(Item(gallery.Build(results,"legacy").items[0]),"thumbnail")=="","thumbnail requests cannot traverse outside the results directory");
        Check(!results[0].Selected && !results[1].Selected,"view construction does not mutate saved history");
        string custom=Path.Combine(folder,"custom-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(custom);
        var external=Result("new-1","external",1);external.OutputDirectory=custom;
        using(var bitmap=new Bitmap(60,40)){using(var g=Graphics.FromImage(bitmap))g.Clear(Color.Red);bitmap.Save(Path.Combine(custom,external.File),System.Drawing.Imaging.ImageFormat.Png);}
        var mixed=gallery.Build(results.Concat(new[]{external}),"external");string externalPreview=Json.Str(Item(mixed.items[0]),"thumbnail");
        Check(externalPreview.StartsWith("data:image/png;base64,") && externalPreview!=image,"custom-folder preview uses the actual saved image even when another folder has the same filename cached");
        using(var bitmap=new Bitmap(60,40)){using(var g=Graphics.FromImage(bitmap))g.Clear(Color.Blue);bitmap.Save(Path.Combine(custom,external.File),System.Drawing.Imaging.ImageFormat.Png);}
        gallery.Invalidate(Path.Combine(custom,external.File));
        Check(Json.Str(Item(gallery.Build(results.Concat(new[]{external}),"external").items[0]),"thumbnail")!=externalPreview,"preset rendering invalidates the saved result thumbnail instead of showing its old color");
        CompletePreviews(folder);
    }catch(Exception ex){Console.WriteLine("FAIL: "+ex.Message);Environment.ExitCode=1;}}
}
