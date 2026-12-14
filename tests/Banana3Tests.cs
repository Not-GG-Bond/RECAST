using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class Banana3Tests {
    static void Check(bool value,string name){if(!value)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);}
    static string Image(bool mask){using(var image=new Bitmap(4,3)){using(var g=Graphics.FromImage(image))g.Clear(mask?Color.Black:Color.Coral);if(mask){image.SetPixel(0,0,Color.Transparent);image.SetPixel(2,1,Color.Transparent);}using(var s=new MemoryStream()){image.Save(s,ImageFormat.Png);return ApiClient.DataUrl(s.ToArray());}}}
    static void Main(string[] args){Run(args).GetAwaiter().GetResult();}
    static async Task Run(string[] args){
        var saved=new Dictionary<string,object>{{"baseUrl",args[0]},{"generationChannel","flowith"},{"flowithModel","keep-flowith"},{"imageModel","keep-api"},{"remember",true},{"resolution","auto"}};
        var raw=Json.Object("{\"apiModels\":[{\"kind\":\"image\",\"channel\":\"api\",\"id\":\"directory-only\",\"upstreamModelId\":\"gemini-nano-banana-3\",\"label\":\"Banana 3\",\"payloadAdapter\":\"banana\",\"capabilityProfile\":\"banana-3\"}]}");
        var task=ModelCatalog.ImportDirect(saved,raw,args[0]);
        Check(Json.Str(saved,"imageModel")=="keep-api" && !saved.ContainsKey("apiModelCatalog"),"directory import does not mutate saved settings");
        var model=ModelCatalog.For(task).Single();
        Check(model.id==ModelCatalog.Banana3 && model.label=="Banana 3" && model.protocol=="gemini" && model.capabilityProfile=="banana-3","real upstream ID, label, adapter and capability profile survive import");
        ModelCatalog.Select(task,ModelCatalog.Banana3);
        Check(Json.Str(task,"generationChannel")=="flowith" && Json.Str(task,"flowithModel")=="keep-flowith" && Json.Bool(task,"remember"),"selection preserves channel, other model and remember option");
        task["generationChannel"]="api";
        Check(ApiClient.GeminiEndpoint(task).AbsolutePath=="/v1beta/models/gemini-nano-banana-3:generateContent","actual model ID reaches native endpoint without duplicate v1");
        var fresh=new Dictionary<string,object>{{"imageModel",ModelCatalog.Banana3}};ModelCatalog.ApplyDefaults(fresh);
        Check(Json.Str(fresh,"imageProtocol")=="gemini" && Json.Str(fresh,"imageModel")==ModelCatalog.Banana3,"missing protocol resolves actual Banana 3 without changing model");
        Check(!ModelCatalog.HasLegacyBananaFrame(ModelCatalog.Banana3),"unpublished Banana 3 pixel geometry is not copied from older models");
        Check(ModelPriceInfo.FromModel(new Dictionary<string,object>{{"id",ModelCatalog.Banana3}},"api").State==ModelPriceState.Unknown,"unknown API price is not labelled free or credits");
        task["geminiExtra"]="{\"generationConfig\":{\"temperature\":0.4,\"imageConfig\":{\"aspectRatio\":\"16:9\"}},\"customGateway\":\"keep\"}";
        var plan=GenerationPlan.Create(task,2752,1536);
        Check(plan.label=="4K" && plan.paddedWidth==2752 && plan.paddedHeight==1548,"unverified native frame uses explicit conservative fallback, not a false 2K contract");
        Check(Json.Str(task,"geminiExtra").Contains("customGateway") && Json.Str(task,"geminiExtra").Contains("0.4"),"automatic planning preserves custom Gemini parameters");
        task["resolution"]="default";task["geminiExtra"]="{\"generationConfig\":{\"temperature\":0.4,\"imageConfig\":{\"aspectRatio\":\"3:2\",\"imageSize\":\"1K\"}},\"customGateway\":\"keep\"}";
        plan=GenerationPlan.Create(task,600,400);
        Check(plan.label=="1K" && plan.paddedWidth==600 && plan.paddedHeight==400,"platform-default retains explicit custom size and aspect");
        string source=Image(false),mask=Image(true);
        var labels=ObjectLabel.Parse("{\"objects\":[{\"name\":\"紫筷\",\"box\":[260,140,720,760]},{\"name\":\"无效\",\"box\":[0,2,40,1200]}]}");
        Check(labels.Count==1 && ObjectLabel.Match(labels,new Rectangle(145,260,615,465))=="紫筷" && ObjectLabel.Match(labels,new Rectangle(1,1,15,15))=="","name matching ignores invalid and unrelated boxes");
        using(var patch=new Bitmap(4,3)){
            patch.SetPixel(1,1,Color.Red);var inverse=ObjectEdit.MaskUrl(patch);
            using(var data=new MemoryStream(ApiClient.ReferenceBytes(inverse)))using(var pic=new Bitmap(data))Check(pic.GetPixel(1,1).A==0 && pic.GetPixel(0,0).A==255,"only the selected pixels are editable");
            ObjectEdit.ApplyOutput(patch,source);
            Check(patch.GetPixel(1,1).ToArgb()==Color.Coral.ToArgb() && patch.GetPixel(0,0).A==0,"generated edit retains patch alpha");
        }
        using(var api=new ApiClient()){
            var studio=await api.LayerFiles(task,"banana3-fixture-key","studio-test",source,AppDomain.CurrentDomain.BaseDirectory,CancellationToken.None);
            try{
                bool rejected=false;
                try{ApiClient.CheckLayers(studio,301,197);}catch(Exception ex){rejected=ex.Message.Contains("2 到 6");}
                Check(rejected,"studio sends separate prompt and rejects a single composite");
                using(var fg=new Bitmap(301,197)){fg.SetPixel(2,2,Color.Blue);fg.Save(Path.Combine(studio,"02.png"),ImageFormat.Png);}
                Check(ApiClient.CheckLayers(studio,301,197).Length==2,"opaque background and one transparent object");
            }finally{Directory.Delete(studio,true);}
            var result=await api.Generate(task,"banana3-fixture-key","masked-edit",new[]{source,source},"",CancellationToken.None,mask);
            Check(result.Length==1,"actual adapter parses inline_data response");
            using(var bytes=new MemoryStream(Convert.FromBase64String(result[0].Substring(result[0].IndexOf(',')+1))))using(var image=new Bitmap(bytes))Check(image.Width==301 && image.Height==197,"returned image keeps actual pixel geometry, not requested size");
            int consumed=0;
            await GenerationBatch.Run<string[]>(2,async(index,token)=>await api.Generate(task,"banana3-fixture-key","batch-"+index,new[]{source},"",token),(index,images,token)=>{Check(images.Length==1,"single-image result delivered for task "+index);consumed++;return Task.FromResult(0);},CancellationToken.None);
            Check(consumed==2,"two requested images use two existing single-image producers");
            task["resolution"]="4K";plan=GenerationPlan.Create(task,600,400);
            result=await api.Generate(task,"banana3-fixture-key","explicit-tier",new[]{source},"",CancellationToken.None,mask,"rectangle coordinates");
            Check(plan.label=="4K" && result.Length==1,"explicit 4K reaches same adapter and coordinate edit path");
            bool failed=false;try{await api.Generate(task,"banana3-fixture-key","no-image",new string[0],"",CancellationToken.None);}catch(Exception e){failed=e.Message.Contains("Gemini") && !e.Message.Contains("banana3-fixture-key");}
            Check(failed,"blocked image response reports model error without leaking key");
            using(var stop=new CancellationTokenSource()){stop.Cancel();bool cancelled=false;try{await api.Generate(task,"banana3-fixture-key","cancelled",new string[0],"",stop.Token);}catch(OperationCanceledException){cancelled=true;}Check(cancelled,"cancelled request is not silently resubmitted");}
        }
        Check(Json.Str(saved,"generationChannel")=="flowith" && Json.Str(saved,"imageModel")=="keep-api","full test leaves original selection untouched");
    }
}
