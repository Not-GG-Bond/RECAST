using System;
using System.Collections.Generic;
using PSAICanvas;

class FoodWorkflowTests {
    static int checks;
    static void Check(bool value,string text){if(!value)throw new Exception(text);checks++;Console.WriteLine("PASS: "+text);}
    static Dictionary<string,object> ImageConfig(Dictionary<string,object> settings){return (Dictionary<string,object>)((Dictionary<string,object>)Json.Object(Json.Str(settings,"geminiExtra"))["generationConfig"])["imageConfig"];}
    static void Main(){try{
        var basic=new FoodWorkflow("");
        Check(!basic.Naturalize && !basic.UpscaleOnly && !basic.RequiresSuperResolution,"empty food skill uses fidelity repair, not a fabricated SR operation");
        Check(new FoodWorkflow("更自然，去AI感").Naturalize && new FoodWorkflow("去掉塑料感").Naturalize && new FoodWorkflow("不要塑料感").Naturalize,"naturalness and named artificial defects select naturalization");
        Check(!new FoodWorkflow("不要去AI感，只做降噪").Naturalize && !new FoodWorkflow("无需自然化").Naturalize,"negative mode requests keep fidelity repair");
        foreach(string text in new[]{"4K","只要4K","保真放大到4K","仅做超分","只做高清放大","4K高清"}){
            var pure=new FoodWorkflow(text);Check(pure.UpscaleOnly && pure.RequiresSuperResolution,"pure enlargement cannot route to image generation: "+text);
            bool blocked=false;try{pure.Prompt(1,true);}catch(Exception error){blocked=error.Message.Contains("专用") && error.Message.Contains("不能替代");}
            Check(blocked,"unverified SR capability fails explicitly before a generation prompt: "+text);
        }
        var sr=new FoodWorkflow("4K超清修复");
        Check(sr.RequiresSuperResolution && !sr.UpscaleOnly,"named Jimeng super-clear repair requires its own capability even with a repair word");
        foreach(string text in new[]{"不做超分，只修复压缩噪点","不要进行超清修复，只修复食材","不用 image_super_resolution，只降噪"})
            Check(!new FoodWorkflow(text).RequiresSuperResolution,"negative SR requirements do not block ordinary food repair: "+text);
        Check(!new FoodWorkflow("修复牛排后输出4K").UpscaleOnly,"repair plus output size never silently skips the repair stage");
        Check(new FoodWorkflow("修复牛排后输出4K").FourK && !new FoodWorkflow("不要4K，保留原尺寸修复").FourK,"positive and negative 4K requirements are distinguished");
        string ordinaryGemini="{\"generationConfig\":{\"temperature\":0.2,\"imageConfig\":{\"aspectRatio\":\"16:9\",\"imageSize\":\"2K\",\"personGeneration\":\"allow_adult\"}},\"safetySettings\":[]}";
        var settings=new Dictionary<string,object>{{"imageModel","seedream-5-pro"},{"imageProtocol","openai"},{"resolution","auto"},{"refine",true},{"sendMask",false},{"colorPreset","user-color-20261027-v1"},{"extra","{\"size\":\"old\",\"n\":4,\"quality\":\"high\"}"},{"geminiExtra",ordinaryGemini}};
        var copy=new Dictionary<string,object>(settings);basic.Configure(copy);
        Check(Json.Str(copy,"imageModel")=="gemini-nano-banana-2.1" && Json.Str(copy,"imageProtocol")=="gemini","food repair uses the authorized 4K-capable Banana 2.1 model and native Gemini protocol");
        Check(!Json.Bool(copy,"refine") && Json.Bool(copy,"sendMask") && Json.Str(copy,"colorPreset")=="none","food request preserves fixed policy, exact mask guide and avoids remembered tone preset");
        Check(Json.Str(settings,"imageModel")=="seedream-5-pro" && Json.Str(settings,"imageProtocol")=="openai" && Json.Str(settings,"colorPreset")=="user-color-20261027-v1" && Json.Bool(settings,"refine") && Json.Str(settings,"geminiExtra")==ordinaryGemini,"request configuration never changes the original ordinary-generation model, protocol, prompt policy or nested settings");
        var geminiExtra=Json.Object(Json.Str(copy,"geminiExtra"));var generation=(Dictionary<string,object>)geminiExtra["generationConfig"];var imageConfig=ImageConfig(copy);
        Check(!imageConfig.ContainsKey("aspectRatio") && !imageConfig.ContainsKey("imageSize"),"food clears remembered aspect and size so the current Photoshop capture controls the frame");
        Check(Convert.ToDouble(generation["temperature"])==0.2 && Json.Str(imageConfig,"personGeneration")=="allow_adult" && geminiExtra.ContainsKey("safetySettings"),"food sanitization preserves unrelated generation and image settings");
        Check(Json.Str(copy,"resolution")=="4K" && Json.Str(settings,"resolution")=="auto","food repair defaults to the 4K generation tier without changing the ordinary preference");
        foreach(string ordinary in new[]{"auto","2K","4K","default"}){
            var ordinarySettings=new Dictionary<string,object>(settings);ordinarySettings["resolution"]=ordinary;
            var foodSettings=new Dictionary<string,object>(ordinarySettings);basic.Configure(foodSettings);
            Check(Json.Str(foodSettings,"resolution")=="4K" && Json.Str(ordinarySettings,"resolution")==ordinary,"food defaults to 4K independently of ordinary tier: "+ordinary);
        }
        foreach(string requested in new[]{"auto","2K","4K","default"}){
            var foodSettings=new Dictionary<string,object>(settings);basic.Configure(foodSettings,requested);
            Check(Json.Str(foodSettings,"resolution")==requested && Json.Str(settings,"resolution")=="auto","an explicit food-local tier is respected without saving an ordinary preference: "+requested);
        }
        var smallPlan=GenerationPlan.Create(copy,800,600);
        Check(smallPlan.label=="4K" && smallPlan.aspect=="4:3" && Json.Str(ImageConfig(copy),"imageSize")=="4K" && Json.Str(ImageConfig(copy),"aspectRatio")=="4:3","a small food source still requests native Gemini 4K at its own frame instead of a stale remembered ratio");
        var portraitSettings=new Dictionary<string,object>(settings);basic.Configure(portraitSettings);var portraitPlan=GenerationPlan.Create(portraitSettings,1792,2400);
        Check(portraitPlan.label=="4K" && portraitPlan.aspect=="3:4" && portraitPlan.paddedWidth==1792 && portraitPlan.paddedHeight==2400 && portraitPlan.left==0 && portraitPlan.top==0 && Json.Str(ImageConfig(portraitSettings),"imageSize")=="4K" && Json.Str(settings,"geminiExtra")==ordinaryGemini,"portrait food keeps its native 1792x2400 frame without padding or crop, requests 4K and leaves ordinary 16:9/2K settings untouched");
        var manualSize=new Dictionary<string,object>(settings);basic.Configure(manualSize,"2K");
        Check(GenerationPlan.Create(manualSize,800,600).label=="2K" && Json.Str(ImageConfig(manualSize),"imageSize")=="2K" && Json.Str(settings,"resolution")=="auto","a deliberate food-local 2K choice reaches Gemini request planning without changing ordinary settings");
        var platformDefault=new Dictionary<string,object>(settings);basic.Configure(platformDefault,"default");var defaultPlan=GenerationPlan.Create(platformDefault,800,600);
        Check(defaultPlan.label=="平台默认" && !ImageConfig(platformDefault).ContainsKey("imageSize"),"food platform-default override cannot accidentally reuse an ordinary remembered image tier");
        bool invalidResolution=false;try{basic.Configure(new Dictionary<string,object>(settings),"8K");}catch(Exception){invalidResolution=true;}
        Check(invalidResolution,"unsupported food-local resolution is rejected");
        var explicitSize=new Dictionary<string,object>(settings);new FoodWorkflow("修复牛排后输出4K").Configure(explicitSize);
        Check(Json.Str(explicitSize,"resolution")=="4K" && Json.Str(settings,"resolution")=="auto","repair with explicit 4K requests the native image tier without changing the ordinary preference");
        new FoodWorkflow("修复牛排后输出4K").Configure(explicitSize,"2K");
        Check(Json.Str(explicitSize,"resolution")=="4K","an explicit 4K prompt takes priority over a lower food-local tier");
        new FoodWorkflow("不要4K，保留原尺寸修复").Configure(explicitSize,"2K");
        Check(Json.Str(explicitSize,"resolution")=="2K","a negated 4K mention does not override the selected food-local tier");
        string global=basic.Prompt(1,true),selected=basic.Prompt(2,false);
        Check(global.Contains("本次用户选择全图") && global.Contains("先在完整底图中识别食材") && !global.Contains("未建立选区"),"global user choice asks the image model to recognize food without requiring a manual selection");
        Check(selected.Contains("选区与明确食材表面的交集") && selected.Contains("选区内的非食材也不得改变"),"an existing selection narrows the allowed food region");
        foreach(string word in new[]{"锅柄","铆钉","手部","文字","颜色","材质","倒影","贝柱","牛排","蒜瓣","黄油","香草","无证据不造细节"})
            Check(global.Contains(word),"bundled prompt keeps the skill's protection/detail rule: "+word);
        Check(!global.Contains("[食材类型]") && !global.Contains("[明确缺陷或蒙版区域]") && !new FoodWorkflow("更真实").Prompt(1,true).Contains("[食材名称]"),"prompt templates contain resolved scope text rather than author placeholders");
        Check(new FoodWorkflow("只处理牛排的压缩噪点").Prompt(1,true).Contains("只处理牛排的压缩噪点"),"current prompt is retained as an additional food requirement");
        Check(global.Contains("一张完整修复图") && global.Contains("不能把 4K 生成尺寸称为非语义超分"),"prompt produces one full result and does not claim an unsupported upscale capability");
        bool invalid=false;try{basic.Label(0);}catch(ArgumentOutOfRangeException){invalid=true;}Check(invalid,"invalid result index is rejected");
        Console.WriteLine("RESULT: "+checks+" PASS / 0 FAIL");
    }catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
}
