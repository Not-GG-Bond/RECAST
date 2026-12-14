using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PSAICanvas;

class StainlessWorkflowTests {
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    static object Ps(string code){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}catch(TargetInvocationException ex){throw ex.InnerException??ex;}}
    static object Host(FillBar host,string method,params object[] args){return typeof(FillBar).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(host,args);}
    static Bitmap Decode(string url){using(var stream=new MemoryStream(Convert.FromBase64String(url.Split(',')[1])))using(var image=new Bitmap(stream))return new Bitmap(image);}
    static void Rules(){
        var basic=new StainlessWorkflow("");var normal=Enumerable.Range(1,4).Select(i=>basic.Prompt(i,true)).ToArray();
        Check(normal.Distinct().Count()==4,"four directions have four distinct single-image prompts");
        Check(Enumerable.Range(1,4).Select(basic.Label).SequenceEqual(new[]{"镜面反射","通透去雾","自然平衡","高抛光"}),"four labels follow the user skill order");
        Check(normal.All(p=>p.Contains("只输出上面指定") && p.Contains("一张完整图片") && p.Contains("非不锈钢") && p.Contains("文字") && !p.Contains("输出 4 张")),"each request forbids collages and carries material and identity protection");
        Check(!basic.Relight && new StainlessWorkflow("重新打光，保留背景").Relight && !new StainlessWorkflow("不要重新打光").Relight,"only affirmative current instructions enable relighting");
        Check(new StainlessWorkflow("做成参考图这种光").Transfer && !new StainlessWorkflow("优化反射").Transfer,"explicit straight-light transfer is separated from default refinement");
        Check(basic.Prompt(1,false).Contains("选区与明确不锈钢表面的交集") && basic.Prompt(1,true).Contains("不是扩图补白"),"selection and full-image prompts enforce their respective scopes");
        var settings=new Dictionary<string,object>{{"imageModel","gemini-nano-banana-2.1"},{"imageProtocol","gemini"},{"resolution","auto"},{"refine",true},{"sendMask",false},{"extra","{\"quality\":\"high\",\"size\":\"old\",\"n\":8}"},{"colorPreset",ColorPreset.Id}};
        var snapshot=new Dictionary<string,object>(settings);basic.Configure(snapshot);
        Check(Json.Str(snapshot,"imageModel")=="seedream-5-pro" && Json.Str(snapshot,"imageProtocol")=="openai" && Json.Str(settings,"imageProtocol")=="gemini","workflow overrides only the request snapshot to Jimeng");
        Check(Json.Str(snapshot,"resolution")=="2K" && !Json.Bool(snapshot,"refine") && Json.Bool(snapshot,"sendMask") && Json.Str(snapshot,"colorPreset")==ColorPreset.Id,"automatic skill avoids implicit 4K, keeps the explicit preset and bypasses generic rewriting");
        var extra=Json.Object(Json.Str(snapshot,"extra"));Check(Json.Str(extra,"quality")=="high" && !extra.ContainsKey("size") && !extra.ContainsKey("n") && Json.Str(extra,"sequential_image_generation")=="disabled","extra fields cannot turn a direction into a multi-image or stale-size request");
        new StainlessWorkflow("输出4K").Configure(snapshot);Check(Json.Str(snapshot,"resolution")=="4K","explicit prompt can request 4K");
        snapshot["resolution"]="auto";new StainlessWorkflow("不要4K").Configure(snapshot);Check(Json.Str(snapshot,"resolution")=="2K","negative 4K request is not treated as enlargement permission");
        snapshot["resolution"]="4K";basic.Configure(snapshot);Check(Json.Str(snapshot,"resolution")=="4K","explicit 4K menu choice remains effective");
        Check(basic.Prompt(1,true).Contains("用户已明确选择 4K"),"explicit menu resolution is also reflected in the model prompt");
    }
    static void DreaminaRouting(){
        var model=new DesignFlowModel{id="local:dreamina:seedream_5.0_pro",channel="dreamina",upstreamModel="seedream_5.0_pro",supported=true,capabilities=new FlowithModelInfo{supportedImageSizes=new[]{"2K","4K"}}};
        var state=new DesignFlowState{available=true,models=new[]{new DesignFlowModel{id="cloud-old",channel="api",upstreamModel="seedream_5.0_pro",supported=true},model}};
        state.providers["dreamina"]=new Dictionary<string,object>{{"connected",true},{"authenticated",true}};
        foreach(string channel in new[]{"api","flowith","designflow"}){
            var original=new Dictionary<string,object>{{"generationChannel",channel},{"imageModel","ordinary"},{"flowithModel","ordinary-flowith"},{"designflowModel","ordinary-des"},{"resolution","auto"},{"extra","{}"},{"designflowSize","2K"},{"flowithSize","2k"},{"count",1}};
            string before=Json.Encode(original);var task=new Dictionary<string,object>(original);new StainlessWorkflow("重新打光").ConfigureDreamina(task,state);
            Check(Json.Str(task,"generationChannel")=="designflow" && Json.Str(task,"imageModel")==model.id && Json.Str(task,"designflowModel")==model.id,channel+" skill uses actual dreamina provider, never cloud name matching");
            Check(Json.Encode(original)==before,"ordinary "+channel+" settings and count preserved for skill removal");
            Check(GenerationBatch.ResolveCount("1",true,false,true)==4,"skill keeps four independent directions");
        }
        var four=new Dictionary<string,object>{{"generationChannel","flowith"},{"flowithSize","4k"},{"extra","{}"}};new StainlessWorkflow("").ConfigureDreamina(four,state);
        Check(Json.Str(four,"designflowSize")=="4K","skill honors active channel explicit 4K size");
        foreach(bool disconnected in new[]{true,false}){
            var bad=new DesignFlowState{available=true,models=disconnected?new[]{model}:new DesignFlowModel[0],providers=new Dictionary<string,object>(state.providers)};
            if(disconnected)bad.providers["dreamina"]=new Dictionary<string,object>{{"connected",false},{"authenticated",true}};
            bool stopped=false;try{new StainlessWorkflow("").ConfigureDreamina(new Dictionary<string,object>{{"extra","{}"}},bad);}catch(Exception){stopped=true;}
            Check(stopped,disconnected?"disconnected dreamina stops without fallback":"missing skill model stops without fallback");
        }
    }
    static void Native(string folder,string apiUrl){
        Directory.CreateDirectory(folder);Directory.CreateDirectory(Path.Combine(folder,"temp"));var docs=new List<int>();string old=Environment.GetEnvironmentVariable("PSAICANVAS_DATA_DIR");Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",folder);
        try {
            Dictionary<string,object> selected=null;
            foreach(bool select in new[]{false,true}){
                var session=(Dictionary<string,object>)Ps("var previous=app.documents.length?app.activeDocument.id:0,d=app.documents.add(UnitValue(256,'px'),UnitValue(128,'px'),72,'AI Fill stainless TEST',NewDocumentMode.RGB,DocumentFill.TRANSPARENT,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1'),c=new SolidColor();c.rgb.red=160;c.rgb.green=120;c.rgb.blue=100;d.selection.select([[0,0],[200,0],[200,128],[0,128]]);d.selection.fill(c);d.selection.deselect();"+(select?"d.selection.select([[64,32],[160,32],[160,96],[64,96]]);":"")+"return {original:previous,doc:d.id};");
                int id=Convert.ToInt32(session["doc"]);docs.Add(id);Dictionary<string,object> capture;
                try{capture=FillCapture.CaptureForGeneration(Path.Combine(folder,"temp"),"material","");}
                finally{Ps("var id="+session["original"]+";for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===id){app.activeDocument=app.documents[i];break;}return true;");}
                var meta=(Dictionary<string,object>)capture["meta"];
                Check(Json.Bool(meta,"global")==!select && !Json.Bool(meta,"autoExpand") && !Json.Bool(meta,"expand"),select?"material capture honors the selection rather than outpainting":"material capture treats transparent full image as refinement, not outpainting");
                using(var mask=Decode((string)capture["mask"]))Check(mask.GetPixel(90,50).A==0 && (select?mask.GetPixel(0,0).A==255:mask.GetPixel(0,0).A==0),"native material capture exports the exact editable mask");
                if(select){selected=capture;Check(Convert.ToBoolean(Ps("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+id+"){try{app.documents[i].selection.bounds;return false;}catch(e){return true;}}return false;")),"captured selection is released immediately after a successful read");}
            }
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset))using(var host=new FillBar(signal))using(var api=new ApiClient()) {
                Host(host,"LoadData");var results=(List<FillResult>)typeof(FillBar).GetField("results",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(host);
                var workflow=new StainlessWorkflow("重新打光，背景和产品结构保持原样");var settings=new Dictionary<string,object>{{"baseUrl",apiUrl},{"imageModel","gemini-nano-banana-2.1"},{"imageProtocol","gemini"},{"resolution","auto"},{"extra","{}"}};workflow.Configure(settings);
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                var batch=GenerationBatch.Run<string[]>(4,(i,token)=>Task.Run(()=>api.Generate(settings,"local-mock",workflow.Prompt(i,false),new[]{(string)selected["image"]},"2K",token,(string)selected["mask"])),(i,images,token)=>{
                    Check(images.Length==1,"Jimeng API returns one complete independent result for direction "+i);
                    string file="stainless-"+i+".png",path=Path.Combine(folder,"outputs",file);File.WriteAllBytes(path,Convert.FromBase64String(images[0].Split(',')[1]));
                    var meta=new Dictionary<string,object>((Dictionary<string,object>)selected["meta"]);meta["batchId"]="stainless-batch";meta["variant"]=i;meta["variantCount"]=4;meta["workflow"]=StainlessWorkflow.Id;meta["variantLabel"]=workflow.Label(i);meta["colorPreset"]="none";
                    BatchLayer.SetCanvas(meta,path,results.Count==0?null:results[0].Meta);results.Add(new FillResult{Id="steel-"+i,File=file,Meta=meta,Pending=true,Created=DateTime.Now.ToString("s")});
                    Host(host,"TryPlace",false,true);Check(!results.Last().Pending,"completed direction "+i+" loads while the other requests remain independent");
                    return Task.FromResult(true);
                },CancellationToken.None);
                var deadline=DateTime.UtcNow.AddSeconds(90);while(!batch.IsCompleted && DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(5);}if(!batch.IsCompleted)throw new Exception("Parallel native return timed out");batch.GetAwaiter().GetResult();
                int layer=Convert.ToInt32(results[0].Meta["layerId"]);Check(results.All(r=>Convert.ToInt32(r.Meta["layerId"])==layer),"all four material directions share a single result layer");
                int doc=Convert.ToInt32(results[0].Meta["docId"]);Check(Convert.ToInt32(Ps("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+doc+")return app.documents[i].layers.length;return 0;"))==2,"workflow creates only the original and one generated outer layer");
                var gallery=new VariantGallery(Path.Combine(folder,"outputs")).Build(results);Check(gallery.items.Select(item=>Json.Str(Json.Object(Json.Encode(item)),"label")).SequenceEqual(Enumerable.Range(1,4).Select(workflow.Label)),"properties gallery exposes all four direction names");
                Check(Directory.GetFiles(Path.Combine(folder,"outputs"),"*.psd").Length==1 && Directory.GetFiles(Path.Combine(folder,"outputs"),"*.psb").Length==0,"four parallel directions share exactly one PSD and create no variant PSBs");
                string[] containers=results.Select(r=>Json.Str(r.Meta,"containerFile")).ToArray();Check(BatchLayer.Apply(Path.Combine(folder,"outputs",results[0].File),results[0].Meta,layer,containers,true)==layer,"previous material direction can be selected on the same layer");
            }
        } finally {
            Ps("var previous=app.documents.length?app.activeDocument.id:0,ids=','+"+Json.Encode(docs)+".join(',')+',';for(var i=app.documents.length-1;i>=0;i--)if(ids.indexOf(','+app.documents[i].id+',')>=0)app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var j=0;j<app.documents.length;j++)if(app.documents[j].id===previous){app.activeDocument=app.documents[j];break;}return true;");
            Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",old);
        }
    }
    [STAThread]static void Main(string[] args){try{Rules();DreaminaRouting();if(args.Length>0 && args[0]=="--rules-only")return;Native(Path.GetFullPath(args[0]),args[1]);}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
}
