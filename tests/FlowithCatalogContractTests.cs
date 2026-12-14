using System;
using System.Linq;
using System.Collections.Generic;
using PSAICanvas;
class FlowithCatalogContractTests {
    static int checks;
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);checks++;Console.WriteLine("PASS "+text);}
    static void Reject(Action action,string text){try{action();}catch{Check(true,text);return;}throw new Exception("Expected rejection: "+text);}
    static int Main(){try{
        var parsed=Json.Object(@"{""models"":[{""id"":""gemini-3.1-flash-image"",""kind"":""image"",""title"":""Nano Banana 2"",""supportsImageInput"":true,""supportedInputTypes"":[""image""],""supportedAspectRatios"":[""1:1"",""16:9""],""supportedImageSizes"":[""512"",""1k"",""2k"",""4k""],""estimatedCredits"":45},{""id"":""text"",""kind"":""text""}]}");
        Check(parsed["models"] is System.Collections.ArrayList,"fixture reproduces installed Dictionary deserialization as ArrayList");
        var models=FlowithCowork.CatalogModels(parsed);
        Check(models.Length==1&&models[0].id=="gemini-3.1-flash-image","real array contract yields Banana 2, not an empty model list or 2.1");
        var banana=models[0];Check(banana.supportsSizing&&banana.supportedAspectRatios.SequenceEqual(new[]{"1:1","16:9"})&&banana.supportedImageSizes.Contains("512"),"nested ArrayList sizing fields stay usable");
        Check(banana.maxReferenceImages==null&&banana.supportsImageInput==true,"missing limit remains nullable and explicit image support survives");
        FlowithJobs.ValidateInputs(banana,1);Check(true,"official supported image input without declared limit permits one PS source");
        Reject(()=>FlowithJobs.ValidateInputs(new FlowithModelInfo{supportsImageInput=false},1),"explicitly unsupported image input still rejects");
        Reject(()=>FlowithJobs.ValidateInputs(new FlowithModelInfo{supportsImageInput=true,maxReferenceImages=2},3),"declared image limit still rejects excess internal and user references");
        Reject(()=>FlowithCowork.EnforceCostProtection(new FlowithPreflightResult{estimatedCredits=45},false),"45-credit Banana 2 request remains blocked without paid authorization");
        Check(FlowithCowork.CatalogModels(Json.Object(@"{""models"":[]}")).Length==0,"empty catalogue remains distinguishable from successful parsing");
        ApiClient.ValidateSettings(new Dictionary<string,object>{{"generationChannel","flowith"},{"flowithModel",banana.id}});
        Check(true,"Flowith model selection requires no fixed canvas setting");
        string current="11111111-1111-4111-8111-111111111111";
        Check(FlowithCowork.CurrentTaskCanvas(new FlowithState{loggedIn=true,canvasId=current})==current,"current official canvas can be frozen only for task recovery");
        Reject(()=>FlowithCowork.CurrentTaskCanvas(new FlowithState{loggedIn=true}),"no current canvas gives an explicit pre-submit limitation instead of hidden old binding");
        Console.WriteLine("TOTAL "+checks+" focused assertions; offline only");return 0;
    }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
}
