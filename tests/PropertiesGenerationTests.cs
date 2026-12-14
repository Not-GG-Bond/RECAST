using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using PSAICanvas;

// Pure saved-result binding/arrival tests. No Photoshop, accounts or generation.
class PropertiesGenerationTests {
    static int passed;
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);passed++;}
    static void Reject(Action action,string message){bool rejected=false;try{action();}catch{rejected=true;}Check(rejected,message);}
    static Dictionary<string,object> Obj(object value){return Json.Object(Json.Encode(value));}
    static FillResult Result(string id,string batch,int number,bool pending=false){return new FillResult{Id=id,File=id+".png",Created="2026-12-10",Pending=pending,Meta=new Dictionary<string,object>{{"batchId",batch},{"variant",number},{"variantCount",4},{"layerMode","single"},{"containerFormat","psd-comps"},{"containerFile",batch+"-variants.psd"},{"containerCompId",100+number},{"containerCompName","AI Fill "+number},{"docId",17},{"docName","original.psd"},{"docWidth",100},{"docHeight",100},{"layerId",7},{"bounds",new[]{11,21,81,91}}}};}
    static Dictionary<string,object> Context(string batch,int number){return new Dictionary<string,object>{{"docId",17},{"docName","original.psd"},{"docWidth",100},{"docHeight",100},{"layerId",7},{"selectedCount",1},{"fileReference",batch+"-variants.psd"},{"compID",100+number}};}
    static void Main(string[] args){try{
        Directory.CreateDirectory(args[0]);var one=Result("old-1","old",1);var two=Result("old-2","old",2);var incoming=Result("old-3","old",3,true);var other=Result("new-1","new",1,true);
        var results=new[]{one,two,incoming,other};foreach(var result in results)using(var b=new Bitmap(8,8))b.Save(Path.Combine(args[0],result.File));
        var context=Context("old",1);var gallery=new VariantGallery(args[0]);
        var view=Obj(LayerProperties.View(results,context,gallery,true));
        Check(Json.Str(view,"batchId")=="old" && Json.Array(view,"items").Length==3 && Json.Bool(view,"canSelect"),"new unrelated batch cannot replace the selected old layer's three saved alternatives");
        Check(LayerProperties.Choose(results,context,context,two.Id)==two,"loaded old alternative remains selectable while another batch generates");
        Reject(()=>LayerProperties.Choose(results,context,context,incoming.Id),"same-batch unplaced item cannot be selected");
        other.Pending=false;Reject(()=>LayerProperties.Choose(results,context,context,other.Id),"loaded different-batch item cannot be selected");
        foreach(var key in new[]{"docId","layerId","selectedCount","fileReference","compID"}){
            var changed=new Dictionary<string,object>(context);changed[key]=key=="fileReference"?(object)"different.psd":999;
            Reject(()=>LayerProperties.Choose(results,context,changed,two.Id),"live "+key+" changes reject stale selection before a write");
        }
        var frozen=Json.Encode(incoming.Meta);LayerProperties.RememberChoice(results,two,context);
        Check(LayerProperties.PlacementChoice(results,incoming,7)==two,"late same-batch arrival preserves the user's loaded choice");
        Check(Json.Str(other.Meta,"propertiesChoices")=="","unrelated batch does not acquire the other batch's preference");
        two.Meta["hasFullOutpaint"]=true;two.Meta["fullCompId"]=299;
        var rawContext=Context("old",199);
        Check(LayerProperties.Resolve(results,rawContext)==two,"full comp resolves to the same output");
        LayerProperties.RememberChoice(results,two,context,true);
        Check(LayerProperties.PreferredComp(two,incoming,7)=="AI Fill 2 Full","late arrival preserves full comp");
        LayerProperties.RememberChoice(results,two,rawContext,false);
        Check(LayerProperties.PreferredComp(two,incoming,7)=="AI Fill 2","protection is restored independently");
        var duplicate=new Dictionary<string,object>(context);duplicate["docId"]=99;duplicate["layerId"]=8;LayerProperties.RememberChoice(results,one,duplicate);
        Check(LayerProperties.PlacementChoice(results,incoming,7)==two,"choice on duplicate document/layer cannot replace original target's preference");
        Check(LayerProperties.PlacementChoice(results,incoming,8)==null,"same layer ID in a different target document cannot redirect placement");
        var updated=Obj(incoming.Meta);updated.Remove("propertiesChoices");Check(Json.Encode(updated)==frozen,"selection preference does not mutate frozen document, bounds, count or comp identity");
        var saved=Json.Serializer().Deserialize<List<FillResult>>(Json.Encode(results));
        Check(LayerProperties.PlacementChoice(saved,saved[2],7).Id==two.Id,"display preference survives result JSON persistence and recovery");
        two.Meta["placementState"]=PendingPlacement.Closed;Check(LayerProperties.PlacementChoice(results,incoming,7)==null,"detached/deleted result cannot be reused as an arriving display preference");
        two.Meta.Remove("placementState");incoming.Pending=false;
        Check(LayerProperties.Choose(results,context,context,incoming.Id)==incoming,"same-batch alternative becomes selectable only after placement completes");
        var locked=Obj(LayerProperties.View(results,context,gallery,false));Check(Json.Str(locked,"batchId")=="old" && !Json.Bool(locked,"canSelect"),"short PS write lease retains the exact alternatives while disabling selection");
        Check(Json.Bool(Obj(LayerProperties.View(results,context,gallery,true)),"canSelect"),"failed/cancelled job or released PS lease re-enables the existing choices");
        Console.WriteLine("RESULT: "+passed+" PASS / 0 FAIL");
    }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
}
