// Synthetic documents only; no provider calls and no user artwork mutations.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PSAICanvas;

class FoodWorkflowNativeTests {
    static int checks;
    static void Check(bool value,string text){if(!value)throw new Exception(text);checks++;Console.WriteLine("PASS: "+text);}
    static object Ps(string code){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}catch(TargetInvocationException error){throw error.InnerException??error;}}
    static object Host(FillBar host,string method,params object[] args){try{return typeof(FillBar).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(host,args);}catch(TargetInvocationException error){throw error.InnerException??error;}}
    static Bitmap Decode(string url){using(var stream=new MemoryStream(Convert.FromBase64String(url.Split(',')[1])))using(var image=new Bitmap(stream))return new Bitmap(image);}
    static string State(){return Json.Encode(Ps(@"var ids=[],selection=null,layer=0;for(var i=0;i<app.documents.length;i++)ids.push(app.documents[i].id);if(app.documents.length){layer=app.activeDocument.activeLayer.id;try{var s=app.activeDocument.selection.bounds;selection=[s[0].as('px'),s[1].as('px'),s[2].as('px'),s[3].as('px')];}catch(noSelection){}}return {documents:ids,active:app.documents.length?app.activeDocument.id:0,layer:layer,selection:selection};"));}
    static void Native(string folder,string apiUrl){
        Directory.CreateDirectory(folder);Directory.CreateDirectory(Path.Combine(folder,"temp"));
        var docs=new List<int>();string original=State();File.WriteAllText(Path.Combine(folder,"state-before.json"),original);var initial=Json.Object(original);int originalId=Convert.ToInt32(initial["active"]);batchCompleted=false;
        string old=Environment.GetEnvironmentVariable("PSAICANVAS_DATA_DIR");Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",folder);
        try {
            Dictionary<string,object> full=null;
            foreach(bool selected in new[]{false,true}){
                int id=Convert.ToInt32(Ps("var d=app.documents.add(UnitValue(256,'px'),UnitValue(128,'px'),72,'AI Fill food TEST',NewDocumentMode.RGB,DocumentFill.TRANSPARENT,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1'),c=new SolidColor();c.rgb.red=160;c.rgb.green=120;c.rgb.blue=100;d.selection.select([[0,0],[200,0],[200,128],[0,128]]);d.selection.fill(c);d.selection.deselect();"+(selected?"d.selection.select([[64,32],[160,32],[160,96],[64,96]]);":"")+"return d.id;"));
                docs.Add(id);Dictionary<string,object> capture;
                Console.WriteLine("STEP: native food "+(selected?"selection":"full-image")+" snapshot");
                try{capture=FillCapture.CaptureForGeneration(Path.Combine(folder,"temp"),"material","");}
                finally{Ps("var id="+originalId+";for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===id){app.activeDocument=app.documents[i];break;}return true;");}
                var meta=(Dictionary<string,object>)capture["meta"];
                Check(Json.Bool(meta,"global")==!selected && Json.Bool(meta,"selection")==selected,"food capture correctly distinguishes "+(selected?"selected":"full-image")+" scope");
                Check(!Json.Bool(meta,"expand") && !Json.Bool(meta,"autoExpand"),"transparent food image is never mistaken for outpainting: "+selected);
                using(var mask=Decode((string)capture["mask"]))Check(mask.GetPixel(90,50).A==0 && (selected?mask.GetPixel(0,0).A==255:mask.GetPixel(0,0).A==0),"native food mask keeps the exact editable/protected areas: "+selected);
                using(var image=Decode((string)capture["image"]))Check(image.Width==Convert.ToInt32(meta["pixelWidth"]) && image.Height==Convert.ToInt32(meta["pixelHeight"]) && image.GetPixel(image.Width-1,50).A==0,"food source capture retains context geometry and source transparency: "+selected);
                if(selected)Check(Convert.ToBoolean(Ps("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+id+"){try{app.documents[i].selection.bounds;return false;}catch(e){return true;}}return false;")),"food selection is released immediately after a successful snapshot");
                else full=capture;
            }
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var host=new FillBar(signal))using(var api=new ApiClient()) {
                Host(host,"LoadData");var results=(List<FillResult>)typeof(FillBar).GetField("results",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(host);
                var workflow=new FoodWorkflow("牛排去塑料感，保留锅具、手柄、蒜瓣和黄油原样");
                var saved=new Dictionary<string,object>{{"baseUrl",apiUrl},{"imageModel","seedream-5-pro"},{"imageProtocol","openai"},{"resolution","auto"},{"extra","{}"},{"colorPreset",ColorPreset.Id}};
                var settings=new Dictionary<string,object>(saved);workflow.ValidateCapability();workflow.Configure(settings);
                Check(Json.Str(settings,"imageModel")=="gemini-nano-banana-2.1" && Json.Str(settings,"imageProtocol")=="gemini" && Json.Str(settings,"colorPreset")=="none" && Json.Str(saved,"imageModel")=="seedream-5-pro" && Json.Str(saved,"colorPreset")==ColorPreset.Id,"food dispatch uses Banana 2.1 and disables only the copied request's tone preset");
                var captureMeta=(Dictionary<string,object>)full["meta"];
                var plan=GenerationPlan.Create(settings,Convert.ToInt32(captureMeta["pixelWidth"]),Convert.ToInt32(captureMeta["pixelHeight"]));
                Check(plan.label=="4K" && Json.Str((Dictionary<string,object>)((Dictionary<string,object>)Json.Object(Json.Str(settings,"geminiExtra"))["generationConfig"])["imageConfig"],"imageSize")=="4K" && Json.Str(saved,"resolution")=="auto","native food dispatch plans 4K by default without modifying ordinary resolution");
                var order=new List<int>();
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                var batch=GenerationBatch.Run<string[]>(3,(i,token)=>Task.Run(()=>api.Generate(settings,"local-mock",workflow.Prompt(i,true)+"\n[local-native-candidate:"+i+"]",new[]{(string)full["image"]},plan.size,token,(string)full["mask"])),(i,images,token)=>{
                    Check(images.Length==1,"food API returns one independent image for candidate "+i);
                    string file="food-"+i+".png",path=Path.Combine(folder,"outputs",file);File.WriteAllBytes(path,Convert.FromBase64String(images[0].Split(',')[1]));
                    var meta=new Dictionary<string,object>((Dictionary<string,object>)full["meta"]);
                    meta["batchId"]="food-batch";meta["variant"]=i;meta["variantCount"]=3;meta["workflow"]=FoodWorkflow.Id;meta["variantLabel"]=workflow.Label(i);meta["colorPreset"]="none";meta["foodProcessing"]="gemini-image-edit";
                    BatchLayer.SetCanvas(meta,path,results.Count==0?null:results[0].Meta);
                    results.Add(new FillResult{Id="food-"+i,File=file,Meta=meta,Pending=true,Instruction=FoodWorkflow.Name+" · "+workflow.Label(i),Created=DateTime.Now.ToString("s")});
                    Host(host,"TryPlace",false,true);
                    if(results.Last().Pending)throw new Exception("food candidate "+i+" remains pending: "+Convert.ToString(typeof(FillBar).GetField("phase",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(host)));
                    Check(!results.Last().Pending,"food candidate "+i+" is really loaded before its consumer completes");
                    order.Add(i);
                    if(order.Count==1)Check(i==2 && !batchCompleted,"candidate 2 loads while the server still holds the other two results");
                    // The server releases remaining responses only after this actual
                    // placement notification; merely receiving one API response cannot pass.
                    using(var client=new WebClient())client.DownloadString(apiUrl.TrimEnd('/')+"/placed?variant="+i);
                    return Task.FromResult(true);
                },CancellationToken.None);
                var deadline=DateTime.UtcNow.AddSeconds(100);while(!batch.IsCompleted && DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(5);}if(!batch.IsCompleted)throw new Exception("Food progressive return timed out");batch.GetAwaiter().GetResult();batchCompleted=true;
                Check(results.Count==3 && order.Count==3 && order[0]==2,"the requested three food candidates are preserved in actual completion order");
                int layer=Convert.ToInt32(results[0].Meta["layerId"]),doc=Convert.ToInt32(results[0].Meta["docId"]);
                Check(results.All(r=>Convert.ToInt32(r.Meta["layerId"])==layer),"three food candidates share one outer result layer");
                Check(Convert.ToInt32(Ps("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+doc+")return app.documents[i].layers.length;return 0;"))==2,"food batch adds exactly one result layer to its test document");
                Check(results.All(r=>Json.Str(r.Meta,"workflow")==FoodWorkflow.Id && Json.Str(r.Meta,"foodProcessing")=="gemini-image-edit" && Json.Str(r.Meta,"colorPreset")=="none"),"food metadata records image edit explicitly and never claims dedicated super-resolution");
                Check(Directory.GetFiles(Path.Combine(folder,"outputs"),"*.psd").Length==1 && Directory.GetFiles(Path.Combine(folder,"outputs"),"*.psb").Length==0,"three food candidates use one shared PSD and no per-candidate PSBs");
                var gallery=new VariantGallery(Path.Combine(folder,"outputs")).Build(results);
                Check(gallery.items.Select(item=>Json.Str(Json.Object(Json.Encode(item)),"label")).OrderBy(x=>x).SequenceEqual(Enumerable.Range(1,3).Select(workflow.Label).OrderBy(x=>x)),"properties gallery exposes all three food repair labels");
                string[] containers=results.Select(r=>Json.Str(r.Meta,"containerFile")).ToArray();
                Check(BatchLayer.Apply(Path.Combine(folder,"outputs",results[0].File),results[0].Meta,layer,containers,true)==layer,"a previous food candidate switches on the same native result layer");
            }
        } finally {
            try{Ps("var ids=','+"+Json.Encode(docs)+".join(',')+',';for(var i=app.documents.length-1;i>=0;i--)if(ids.indexOf(','+app.documents[i].id+',')>=0)app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var j=0;j<app.documents.length;j++)if(app.documents[j].id==="+originalId+"){app.activeDocument=app.documents[j];break;}return true;");}
            finally{Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",old);}
            string restored=State();File.WriteAllText(Path.Combine(folder,"state-after.json"),restored);
            Check(restored==original,"only isolated food documents were closed; original document IDs, active layer and selection bounds are unchanged");
        }
    }
    static bool batchCompleted;
    [STAThread]static void Main(string[] args){try{Native(Path.GetFullPath(args[0]),args[1]);Console.WriteLine("RESULT: "+checks+" PASS / 0 FAIL");}catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
}
