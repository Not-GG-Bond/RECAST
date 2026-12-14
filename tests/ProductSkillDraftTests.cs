using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using PSAICanvas;

// Calls the real host draft boundary and atomic persistence without creating a
// Form/WebView/Photoshop or touching the user's profile.
class ProductSkillDraftTests {
    static int checks;
    static readonly BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);checks++;}
    static Dictionary<string,object> Normalize(FillBar bar,string json){
        return Json.Object(Json.Encode(typeof(FillBar).GetMethod("MoveRepairDraft",Flags).Invoke(bar,new object[]{Json.Object(json)})));
    }
    static Dictionary<string,object> Counts(Dictionary<string,object> draft){object saved;return draft.TryGetValue("productSkillCounts",out saved)?saved as Dictionary<string,object>:null;}
    static void Main(string[] args){
        try{
            string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
            var bar=(FillBar)FormatterServices.GetUninitializedObject(typeof(FillBar));
            var draft=Normalize(bar,"{\"prompt\":\"draft\",\"count\":\"4\",\"countExplicit\":true,\"workflow\":\"remove-product\",\"productSkillCounts\":{\"remove-product\":3,\"product-lighting\":1,\"move-repair\":4}}");
            var count=Counts(draft);
            Check(count!=null && Convert.ToInt32(count["remove-product"])==3,"real host preserves explicit skill quantity instead of stripping it");
            Check(Convert.ToInt32(count["product-lighting"])==1 && Convert.ToInt32(count["move-repair"])==4,"host preserves independent quantities for all three skills");
            Check(Json.Str(draft,"count")=="4" && Json.Bool(draft,"countExplicit"),"host keeps ordinary quantity separate");
            string file=Path.Combine(folder,"taskbar.json");
            typeof(FillBar).GetMethod("AtomicWrite",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{file,Json.Encode(draft)});
            var reopened=Json.Object(Json.Encode(typeof(FillBar).GetMethod("RestoreMoveRepairDraft",Flags).Invoke(bar,new object[]{Json.Object(File.ReadAllText(file))})));
            Check(Json.Encode(Counts(reopened))==Json.Encode(count),"real atomic host draft and ui-init normalization retain quantities");
            var legacy=Normalize(bar,"{\"count\":\"4\",\"workflow\":\"remove-product\"}");
            Check(Counts(legacy)!=null && Counts(legacy).Count==0,"legacy ordinary count cannot become a skill preference");
            var invalid=Counts(Normalize(bar,"{\"productSkillCounts\":{\"remove-product\":0,\"product-lighting\":\"4\",\"move-repair\":2.5,\"stainless\":1,\"constructor\":3}}"));
            Check(invalid!=null && invalid.Count==0,"host rejects corrupt counts, unknown skills and stainless override");
            Check(Counts(Normalize(bar,"{\"productSkillCounts\":[3,1,4]}" )).Count==0,"malformed array is not a skill dictionary");
            var untrusted=Normalize(bar,"{\"workflow\":\"move-repair\",\"moveRepairSession\":\"untrusted\",\"productSkillCounts\":{\"move-repair\":3}}");
            Check(Json.Str(untrusted,"workflow")=="" && Json.Str(untrusted,"moveRepairSession")=="" && Convert.ToInt32(Counts(untrusted)["move-repair"])==3,"quantity cannot authorize a movement baseline or bypass its host guard");
            Console.WriteLine("Checks: "+checks+"; actual host methods only, not Photoshop acceptance.");
        }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}
    }
}
