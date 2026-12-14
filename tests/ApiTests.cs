using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;
class ApiTests {
    static void Assert(bool value,string name) { if(!value)throw new Exception("FAIL: "+name); Console.WriteLine("PASS: "+name); }
    static void Main(string[] args) { Run(args).GetAwaiter().GetResult(); }
    static async Task Run(string[] args) {
        var settings=new Dictionary<string,object> { {"baseUrl",args[0]}, {"imageModel","image-test"}, {"textModel","vision-test"}, {"extra","{}"} };
        string png=System.IO.File.ReadAllText(args[1]);
        var defaults=new Dictionary<string,object>();ModelCatalog.ApplyDefaults(defaults);
        Assert(Json.Str(defaults,"imageModel")=="gemini-nano-banana-2.1" && Json.Str(defaults,"imageProtocol")=="gemini" && Json.Str(defaults,"baseUrl")=="https://api.juaihub.cn/v1","screenshot provider and default model");
        Assert(ModelCatalog.Presets.Length==6 && ModelCatalog.Find(ModelCatalog.Banana3).protocol=="gemini","six presets include directory-confirmed Banana 3");
        defaults["baseUrl"]=args[0];defaults["remember"]=true;defaults["extra"]="{\"quality\":\"high\"}";
        foreach(var preset in ModelCatalog.Presets) {
            ModelCatalog.Select(defaults,preset.id);
            Assert(Json.Str(defaults,"imageModel")==preset.id && Json.Str(defaults,"imageProtocol")==preset.protocol && Json.Bool(defaults,"remember") && Json.Str(defaults,"baseUrl")==args[0] && Json.Str(defaults,"extra").Contains("high"),"preset changes protocol and preserves saved settings: "+preset.label);
        }
        using(var api=new ApiClient()) {
            var output=await api.Generate(settings,"test-only-secret","test prompt",new string[0],"",CancellationToken.None);
            Assert(output.Length==1 && output[0].StartsWith("data:image/png;base64,"),"JSON generation and base64 response");
            output=await api.Generate(settings,"test-only-secret","test prompt",new[] {png},"1024x1024",CancellationToken.None);
            Assert(output.Length==1,"single-reference multipart edit");
            output=await api.Generate(settings,"test-only-secret","test prompt",new[] {png,png},"",CancellationToken.None);
            Assert(output.Length==1,"multiple-reference multipart edit");
            output=await api.Generate(settings,"test-only-secret","test prompt",new[] {png},"",CancellationToken.None,png);
            Assert(output.Length==1,"selection mask multipart edit");
            string refined=await api.Refine(settings,"test-only-secret","test prompt",new[] {png},CancellationToken.None);
            Assert(refined.Length>0,"multimodal prompt refinement");
            settings["generationPath"]="/image-url";
            output=await api.Generate(settings,"test-only-secret","test prompt",new string[0],"",CancellationToken.None);
            Assert(output.Length==1,"image URL download without API authorization");
            settings["generationPath"]="/unauthorized";
            bool hidden=false;
            try { await api.Generate(settings,"test-only-secret","test prompt",new string[0],"",CancellationToken.None); }
            catch(Exception ex) { hidden=ex.Message.Contains("401") && !ex.Message.Contains("test-only-secret"); }
            Assert(hidden,"HTTP error hides key");
            settings["generationPath"]="/empty";
            bool unsupported=false;
            try { await api.Generate(settings,"","test prompt",new string[0],"",CancellationToken.None); }
            catch(Exception ex) { unsupported=ex.Message.Contains("data[]"); }
            Assert(unsupported,"unsupported async response is reported");
            settings["generationPath"]="/slow";bool cancelled=false;
            using(var cts=new CancellationTokenSource(100)) {
                try { await api.Generate(settings,"","test prompt",new string[0],"",cts.Token); }
                catch(OperationCanceledException) { cancelled=true; }
            }
            Assert(cancelled,"request cancellation");
            settings.Remove("generationPath");
            ModelCatalog.Select(settings,"gpt-image-2.5-sunburst");settings["resolution"]="4K";
            foreach(var dimensions in new[]{new[]{1000,1000},new[]{1000,700},new[]{700,1000}}){
                var explicitPlan=GenerationPlan.Create(settings,dimensions[0],dimensions[1]);
                output=await api.Generate(settings,"test-only-secret","explicit-resolution test prompt",new[]{png},explicitPlan.size,CancellationToken.None);
                Assert(output.Length==1,"GPT explicit 4K pixels, quality and output requirement reach multipart HTTP: "+explicitPlan.size);
            }
            settings.Remove("resolution");settings["extra"]="{}";
            foreach(var preset in ModelCatalog.Presets) {
                if(preset.protocol!="openai")continue;
                ModelCatalog.Select(settings,preset.id);
                output=await api.Generate(settings,"test-only-secret","test prompt",new string[0],"",CancellationToken.None);
                Assert(output.Length==1,"GPT preset request: "+preset.label);
            }
            settings["geminiExtra"]="{\"generationConfig\":{\"temperature\":0.4},\"n\":99,\"prompt\":\"raw\"}";
            foreach(var preset in ModelCatalog.Presets) {
                if(preset.protocol!="gemini")continue;
                ModelCatalog.Select(settings,preset.id);
                output=await api.Generate(settings,"test-only-secret","test prompt",new[] {png},"",CancellationToken.None);
                Assert(output.Length==1,"Gemini native JSON, auth, path, image response: "+preset.label);
            }
            string mask;
            using(var bitmap=new Bitmap(2,2,PixelFormat.Format32bppArgb))using(var stream=new MemoryStream()) {
                bitmap.SetPixel(0,0,Color.FromArgb(0,0,0,0));bitmap.SetPixel(1,0,Color.FromArgb(255,0,0,0));
                bitmap.SetPixel(0,1,Color.FromArgb(128,0,0,0));bitmap.SetPixel(1,1,Color.FromArgb(192,0,0,0));
                bitmap.Save(stream,ImageFormat.Png);mask=ApiClient.DataUrl(stream.ToArray());
            }
            output=await api.Generate(settings,"test-only-secret","test prompt",new[] {png},"",CancellationToken.None,mask);
            Assert(output.Length==1,"Gemini opaque selection guide preserves editable and feathered pixels");
            output=await api.Generate(settings,"test-only-secret","rectangle test prompt",new[]{png},"",CancellationToken.None,mask,"x=[2,8), y=[3,9)");
            Assert(output.Length==1,"Gemini hard rectangle uses source coordinates without an extra guide image");
            settings["geminiExtra"]="{\"generationConfig\":{\"temperature\":0.4,\"imageConfig\":{\"imageSize\":\"4K\",\"aspectRatio\":\"4:3\"}}}";
            output=await api.Generate(settings,"test-only-secret","test prompt",new[]{png},"",CancellationToken.None);
            Assert(output.Length==1,"Gemini explicit 4K and aspect reach the HTTP request");
            string previousGemini=Json.Str(settings,"geminiExtra");
            settings["geminiExtra"]="{\"generationConfig\":{\"temperature\":0.4}}";
            var plan=GenerationPlan.Create(settings,2752,1536);
            output=await api.Generate(settings,"test-only-secret","auto-2k test prompt",new[]{png},plan.size,CancellationToken.None);
            Assert(output.Length==1 && plan.label=="2K","2752x1536 automatic plan sends a real 2K 16:9 HTTP request");
            settings["geminiExtra"]=previousGemini;
            ModelCatalog.Select(settings,"seedream-5-pro");
            output=await api.Generate(settings,"test-only-secret","test prompt",new[] {png},"",CancellationToken.None);
            Assert(output.Length==1,"Seedream reference edit uses JSON generations route");
            output=await api.Generate(settings,"test-only-secret","test prompt",new[] {png},"",CancellationToken.None,mask);
            Assert(output.Length==1,"Seedream selection guide and local-mask workflow");
            output=await api.Generate(settings,"test-only-secret","test prompt",new[]{png},"4K",CancellationToken.None);
            Assert(output.Length==1,"Seedream explicit 4K reaches JSON generation request");
            ModelCatalog.Select(settings,"gemini-3-pro-image-preview");
            output=await api.Generate(settings,"test-only-secret","snake test prompt",new[] {png},"",CancellationToken.None);
            Assert(output.Length==1,"Gemini snake_case image response and ignored thought parts");
            foreach(string phrase in new[] {"text-only","blocked"}) {
                bool reported=false;
                try { await api.Generate(settings,"test-only-secret",phrase+" test prompt",new[] {png},"",CancellationToken.None); }
                catch(Exception ex) { reported=ex.Message.Contains("Gemini") && !ex.Message.Contains("test-only-secret"); }
                Assert(reported,"Gemini "+phrase+" response reported without key");
            }
            foreach(string baseUrl in new[] {"https://example.com/v1","https://example.com","https://example.com/v1beta"}) {
                var route=new Dictionary<string,object>(settings);route["baseUrl"]=baseUrl;
                Assert(ApiClient.GeminiEndpoint(route).AbsoluteUri=="https://example.com/v1beta/models/gemini-3-pro-image-preview:generateContent","Gemini version prefix normalized");
            }
            settings["geminiPath"]="/unauthorized";hidden=false;
            try { await api.Generate(settings,"test-only-secret","test prompt",new[] {png},"",CancellationToken.None); }
            catch(Exception ex) { hidden=ex.Message.Contains("401") && !ex.Message.Contains("test-only-secret"); }
            Assert(hidden,"Gemini HTTP error hides key");
            settings["geminiPath"]="/slow";cancelled=false;
            using(var cts=new CancellationTokenSource(100)) {
                try { await api.Generate(settings,"test-only-secret","test prompt",new[] {png},"",cts.Token); }
                catch(OperationCanceledException) { cancelled=true; }
            }
            Assert(cancelled,"Gemini cancellation");
            settings.Remove("geminiPath");
            string refA=File.ReadAllText(args[2]),refB=File.ReadAllText(args[3]);
            var refs=new[]{new ReferenceInput{Name="product.png",DataUrl=refA,Role="identity",Note="exact product"},new ReferenceInput{Name="material.png",DataUrl=refB,Role="style",Note="use metal"}};
            string selectionContextPrompt=SelectionContext.AppendInstruction("selection-context test prompt",2,3);
            Assert(selectionContextPrompt.Contains("图片2是本次 Photoshop 整张画布的低分辨率场景定位图") && selectionContextPrompt.Contains("图片3是从图片1选区附近截取并放大的原始局部图") && selectionContextPrompt.Contains("没有任何彩色标记") && selectionContextPrompt.Contains("不得原样保留空白") && !selectionContextPrompt.Contains("橙红色"),"selection context prompt clearly maps the full canvas and unmarked detail crop without color annotations");
            foreach(string model in new[]{"gpt-image-2.5-sunburst","gemini-nano-banana-2.1","seedream-5-pro"}) {
                ModelCatalog.Select(settings,model);
                output=await api.Generate(settings,"test-only-secret",selectionContextPrompt,new[]{png,refA,refB},"",CancellationToken.None,mask);
                Assert(output.Length==1,"full-scene and native detail context images keep stable order with mask: "+model);
            }
            string guide=ReferenceInput.Guide("multi-reference test prompt",refs);
            string[] inputs=new[]{png,refA,refB};
            foreach(string model in new[]{"gpt-image-2.5-sunburst","gemini-nano-banana-2.1","seedream-5-pro"}) {
                ModelCatalog.Select(settings,model);
                output=await api.Generate(settings,"test-only-secret",guide,inputs,"",CancellationToken.None,mask);
                Assert(output.Length==1,"HTTP received exact base/reference bytes, input order, role guidance and mask: "+model);
            }
            refs[0].MentionId=7;refs[1].MentionId=12;
            guide=ReferenceInput.Guide("multi-reference test prompt @当前画面 @参考图7 @参考图12",refs);
            foreach(string model in new[]{"gpt-image-2.5-sunburst","gemini-nano-banana-2.1","seedream-5-pro"}) {
                ModelCatalog.Select(settings,model);
                output=await api.Generate(settings,"test-only-secret",guide,inputs,"",CancellationToken.None,mask);
                Assert(output.Length==1,"HTTP maps current canvas and stable @ mentions to distinct ordered image bytes: "+model);
            }
            refined=await api.Refine(settings,"test-only-secret",guide,inputs,CancellationToken.None);
            Assert(refined.Length>0,"refinement receives all actual reference images");
            guide=ReferenceInput.Guide("current-base-only test prompt @当前画面",new ReferenceInput[0]);
            foreach(string model in new[]{"gpt-image-2.5-sunburst","gemini-nano-banana-2.1","seedream-5-pro"}) {
                ModelCatalog.Select(settings,model);
                output=await api.Generate(settings,"test-only-secret",guide,new[]{png},"",CancellationToken.None,mask);
                Assert(output.Length==1,"HTTP current canvas mention uses only the base image and trailing selection mask: "+model);
            }
            refined=await api.Refine(settings,"test-only-secret",guide,new[]{png},CancellationToken.None);
            Assert(refined.Length>0,"refinement current canvas mention maps to the one actual base image");
            foreach(string address in new[] {"http://example.com","https://user:password@example.com","file:///c:/secret"}) {
                bool rejected=false;try { ApiClient.ValidateUrl(address); }catch { rejected=true; }Assert(rejected,"reject invalid endpoint");
            }
        }
    }
}
