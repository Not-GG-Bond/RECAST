using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PSAICanvas {
public sealed class FlowithModelInfo {
    public string id { get; set; }
    public string title { get; set; }
    public string[] supportedAspectRatios { get; set; }
    public string[] supportedImageSizes { get; set; }
    public Dictionary<string,string[]> sizesByAspect { get; set; }
    public bool supportsSizing { get; set; }
    public int? maxReferenceImages { get; set; }
    public decimal? estimatedCredits { get; set; }
    public bool? supportsImageInput { get; set; }
    public int generationBatchSize { get; set; }
}

public sealed class GenerationPlan {
    public int width,height,paddedWidth,paddedHeight,left,top;
    // Validate the local frame, never the height of the parent PSB. Unknown
    // provider dimensions are still checked by compose and SetCanvas on return.
    public void CheckPlacementSize(bool expand,bool shared,bool documentGrid){
        int w=width,h=height;
        if(!documentGrid){
            var pair=(size??"").Split('x');int a,b;
            if(pair.Length!=2 || !int.TryParse(pair[0],out a) || !int.TryParse(pair[1],out b) || a<1 || b<1)return;
            w=Math.Max(1,(int)Math.Floor(a*(double)width/paddedWidth+.5));h=Math.Max(1,(int)Math.Floor(b*(double)height/paddedHeight+.5));
        }
        long x=w+(expand?2L*(long)Math.Ceiling(2.0*w/width):0),y=h+(expand?2L*(long)Math.Ceiling(2.0*h/height):0);
        int limit=shared?30000:32767;
        if(x>limit || y>limit || x*y>64000000)throw new Exception("当前处理范围含扩边超过单边 "+limit+" 或 6400 万像素，未提交。请改用局部选区或较小输出。");
    }
    public bool sourceSize,material,manualEdgeFill,applyUserPreset,smartOutpaint,objectEdit,unmaskedOutpaint;
    public double outpaintOverlap;
    public double selectionFeatherFraction;
    public double selectionContextFraction;
    // Frozen from the original user request, not the generated API wrapper or
    // the prompt box at return time. Legacy journals lack this opt-in proof.
    public string colorMatchIntent;
    internal void ConfigureRequestColorIntent(Dictionary<string,object> request,string instruction,bool creation,bool moveRepair){
        if(creation || moveRepair){
            object original;
            // These paths replace prompt with internal/model-written text.
            // An explicitly empty move request means no creative colour change;
            // missing proof is different and must not opt old work into matching.
            if(request==null || !request.TryGetValue("colorIntentUserRequest",out original) || !(original is string) || (creation && ((string)original).Length==0)){
                colorMatchIntent="unverified-intent";return;
            }
            ConfigureColorIntent((string)original);return;
        }
        ConfigureColorIntent(instruction);
    }
    public void ConfigureColorIntent(string userRequest){
        // Process user turns in order. A later explicit withdrawal restores
        // matching; a bare "generate" keeps the last effective direction.
        bool lighting=false,grading=false;
        const string light=@"暖光|冷光|变暖|变冷|色温|白平衡|曝光|重新.{0,3}(?:打光|布光)|改变.{0,4}光|夕阳|日落|黄昏|夜景|golden\s+hour|\b(?:lighting|relight|exposure|sunset|sunrise)\b|white\s+balance|(?:warm|cool)\s+(?:light|tone)";
        const string grade=@"暖调|暖色调|冷调|冷色调|调色|黑白|灰度|单色调|black[\s-]+and[\s-]+white|\b(?:sepia|monochrome|gr[ae]yscale)\b|colo[u]?r\s+grad";
        // A named scene grade is different from an object's intrinsic colour.
        // Require an explicit scene target or a standalone grading instruction;
        // "make the logo blue" must retain the ordinary cast-correction policy.
        const string palette=@"(?:青橙|蓝橙|蓝绿|青蓝|(?:深|浅|淡|暗|亮)?(?:蓝|青|红|橙|黄|绿|紫|粉|棕|褐|金|银))";
        const string namedGrade=palette+@"(?:色调|色系|调|(?:色的?|的)?色彩风格)(?!味)|\b(?:teal[\s-]+(?:and[\s-]+)?orange|blue|teal|cyan|orange|green|red|purple|pink|gold|yellow|brown)(?:\s+colo[u]?r)?[\s-]+(?:tones?|palette|colo[u]?r\s+scheme|look)\b";
        foreach(string raw in Regex.Split(userRequest??"","[，,。；;！!\\r\\n]|但是|但要|而是|并且|并|同时|\\bbut\\b|\\band\\s+(?=(?:keep|preserve|maintain|change|add|make|relight)\\b)",RegexOptions.IgnoreCase)){
            string clause=raw;
            if(Regex.IsMatch(clause,@"(?:恢复|还原|回到|重置).{0,8}(?:原图|原始|原来).{0,8}(?:色|光|白平衡|曝光)|\b(?:restore|revert|reset).{0,20}original.{0,20}(?:colo[u]?r|light|tone|white\s+balance|exposure)",RegexOptions.IgnoreCase)){
                lighting=false;grading=false;continue;
            }
            var rejected=Regex.Match(clause,@"(?:取消|撤销|不要(?:再)?|不再|no\s+longer|cancel|undo|do\s+not|don't)\s*(?<direction>.+)$",RegexOptions.IgnoreCase);
            if(rejected.Success && HasNamedSceneGrade(rejected.Groups["direction"].Value,palette,namedGrade))grading=false;
            string withdraw=@"(?:取消|撤销|不再(?:使用|需要|采用)?|不要(?:再)?(?:使用|采用|用)?|no\s+longer(?:\s+use)?|cancel|undo)\s*(?:the\s+)?(?:整体|全图|全局)?(?:"+light+"|"+grade+"|"+namedGrade+@")(?:了|模式|效果)?";
            clause=Regex.Replace(clause,withdraw,m=>{
                if(Regex.IsMatch(m.Value,light,RegexOptions.IgnoreCase))lighting=false;
                if(Regex.IsMatch(m.Value,grade+"|"+namedGrade,RegexOptions.IgnoreCase))grading=false;
                return "";
            },RegexOptions.IgnoreCase);
            if(Regex.IsMatch(clause,@"(?:保持|保留|维持).{0,8}(?:原图|原始).{0,8}(?:颜色|色彩|色调)|\b(?:keep|preserve|maintain).{0,12}original\s+(?:colo[u]?r|tone)",RegexOptions.IgnoreCase)){lighting=false;grading=false;continue;}
            clause=Regex.Replace(clause,@"(?:不要|不需要|禁止|避免|不可|无需|不想|不能|不改变|不调整|不改|不加|别|do\s+not|don't|without|\bno\b).*$","",RegexOptions.IgnoreCase);
            if(Regex.IsMatch(clause,@"(?:保持|保留|维持).{0,12}(?:光|色|白平衡|曝光|明暗)|\b(?:keep|preserve|maintain)\s+(?:the\s+)?(?:(?:current|original|existing)\s+)?(?:(?:warm|cool)\s+)?(?:light|colo[u]?r|tone|white\s+balance|exposure)",RegexOptions.IgnoreCase))continue;
            lighting|=Regex.IsMatch(clause,light,RegexOptions.IgnoreCase);
            grading|=Regex.IsMatch(clause,grade,RegexOptions.IgnoreCase) || HasNamedSceneGrade(clause,palette,namedGrade);
        }
        colorMatchIntent=lighting||grading?"creative-lighting":"preserve-original";
    }
    static bool HasNamedSceneGrade(string clause,string palette,string namedGrade){
        const string scene=@"(?:全图|全局|(?:^|请|希望|想要|需要|把|将)\s*整体|整(?:张|幅|个)(?:画面|图片|照片|图像|图)|(?:画面|场景|图片|照片|图像)(?:整体)?)";
        const string change=@"(?:调整为|调整成|调成|调为|改成|改为|变成|转成|转为|采用|使用|呈现|营造|做成|处理成)";
        // No arbitrary words between scene and action: "画面里的锅改成蓝色调"
        // is an object request, not permission to override the scene colours.
        string target=scene+@"(?:的)?(?:色彩风格|色调|配色)?\s*(?:都|统一|重新)?\s*";
        string standalone=@"^\s*(?:请|帮我|希望|想要)?\s*(?:"+change+@")?\s*(?:一种|一个)?\s*(?:"+namedGrade+@")\s*$";
        string chinese=target+@"(?:"+change+@")?\s*(?:一种|一个)?\s*(?:"+namedGrade+@")|"+target+change+@"\s*"+palette+@"色\s*$";
        string english=@"\b(?:(?:whole|entire|full)\s+)?(?:image|scene|photo|picture|frame)\s+(?:(?:to|into|in|with)\s+)?(?:an?\s+)?(?:"+namedGrade+@")|^\s*(?:please\s+)?(?:use|apply|adopt)\s+(?:an?\s+)?(?:"+namedGrade+@")\s*$";
        return Regex.IsMatch(clause,standalone+"|"+chinese+"|"+english,RegexOptions.IgnoreCase);
    }
    public void ConfigureCapturedSelection(Dictionary<string,object> meta){
        // Context is expanded for the model; return geometry is the captured
        // authored mask (including any PS feather), never a forced 10% blend.
        selectionFeatherFraction=0;
        selectionContextFraction=Json.Bool(meta,"selection") && !Json.Bool(meta,"global") && !Json.Bool(meta,"autoExpand")?.1:0;
    }
    public string[] canvasEdges;
    public string size="",label="平台默认",aspect="";
    static readonly string[] ratios={"1:1","2:3","3:2","3:4","4:3","4:5","5:4","9:16","16:9","21:9"};
    // Banana's tiers are per-aspect pixel budgets, not a 2048px long-edge cap.
    // Source: https://ai.google.dev/gemini-api/docs/image-generation
    static readonly int[,] banana1K={{1024,1024},{848,1264},{1264,848},{896,1200},{1200,896},{928,1152},{1152,928},{768,1376},{1376,768},{1584,672}};
    static readonly int[,] banana2K={{2048,2048},{1696,2528},{2528,1696},{1792,2400},{2400,1792},{1856,2304},{2304,1856},{1536,2752},{2752,1536},{3168,1344}};
    static int NativeAspectIndex(string model,string aspect) {
        return ModelCatalog.HasLegacyBananaFrame(model)?Array.IndexOf(ratios,aspect):-1;
    }
    static string AutoGeminiSize(string model,string aspect,int width,int height,double outputRatio) {
        int index=NativeAspectIndex(model,aspect);
        if(index>=0) {
            if(width<=banana1K[index,0] && height<=banana1K[index,1])return "1K";
            if((width<=banana2K[index,0] && height<=banana2K[index,1]) || Math.Min(width,height)<=1600)return "2K";
            return "4K";
        }
        // Unknown model/aspect contracts keep the conservative compatibility rule.
        double maxDim=Math.Max(Math.Max(width,height*outputRatio),Math.Max(height,width/outputRatio));
        if(maxDim<=1024)return "1K";
        if(maxDim<=2048 || Math.Min(width,height)<=1600)return "2K";
        return "4K";
    }
    static string AutoRemoteSize(string[] allowedSizes,string aspect,int width,int height,double outputRatio) {
        int index=Array.IndexOf(ratios,aspect);
        string desired;
        if(index>=0) {
            if(width<=banana1K[index,0] && height<=banana1K[index,1])desired="1K";
            else if((width<=banana2K[index,0] && height<=banana2K[index,1]) || Math.Min(width,height)<=1600)desired="2K";
            else desired="4K";
        } else {
            double maxDim=Math.Max(Math.Max(width,height*outputRatio),Math.Max(height,width/outputRatio));
            if(maxDim<=1024)desired="1K";
            else if(maxDim<=2048 || Math.Min(width,height)<=1600)desired="2K";
            else desired="4K";
        }
        string[] order=desired=="1K"?new[]{"1K","2K","4K"}:desired=="2K"?new[]{"2K","4K","1K"}:new[]{"4K","2K","1K"};
        foreach(string candidate in order) {
            string match=allowedSizes.FirstOrDefault(s=>String.Equals(s,candidate,StringComparison.OrdinalIgnoreCase));
            if(match!=null)return match;
        }
        return allowedSizes[0];
    }
    static double Ratio(string value) {var p=value.Split(':');double a,b;if(p.Length!=2 || !double.TryParse(p[0],out a) || !double.TryParse(p[1],out b) || a<=0 || b<=0 || double.IsInfinity(a/b) || double.IsNaN(a/b))throw new Exception("生成宽高比无效。");return a/b;}
    static Dictionary<string,object> Object(Dictionary<string,object> parent,string key) {
        object raw;if(!parent.TryGetValue(key,out raw)){var created=new Dictionary<string,object>();parent[key]=created;return created;}
        var value=raw as Dictionary<string,object>;if(value==null)throw new Exception(key+" 需要是 JSON 对象。");return value;
    }
    public static GenerationPlan Create(Dictionary<string,object> settings,int width,int height,FlowithModelInfo flowithModel=null) {
        var plan=new GenerationPlan {width=width,height=height};double ratio=(double)width/height,outputRatio=ratio;
        string resolution=Json.Str(settings,"resolution","auto"),model=Json.Str(settings,"imageModel");
        if(!new[]{"auto","1K","2K","4K","default"}.Contains(resolution))throw new Exception("请选择自动、1K、2K、4K 或平台默认清晰度。");
        string level=resolution;int nativeAspect=-1;
        string remoteChannel=Json.Str(settings,"generationChannel","api"),remotePrefix=remoteChannel=="designflow"?"designflow":"flowith";
        if(remoteChannel=="flowith" || remoteChannel=="designflow") {
            if(flowithModel==null || flowithModel.supportedAspectRatios==null || flowithModel.supportedAspectRatios.Length==0 || flowithModel.supportedImageSizes==null || flowithModel.supportedImageSizes.Length==0)throw new Exception("当前渠道模型未提供可用的比例/尺寸目录，请检查连接或换模型。");
            string configuredSize=Json.Str(settings,remotePrefix+"Size",remotePrefix=="designflow"?"2K":"2k");
            bool autoSize=String.Equals(configuredSize,"auto",StringComparison.OrdinalIgnoreCase);
            plan.aspect=Json.Str(settings,remotePrefix+"Aspect","auto");
            if(plan.aspect=="auto"){
                var offered=flowithModel.supportedAspectRatios.Where(r=>!String.Equals(r,"auto",StringComparison.OrdinalIgnoreCase)).Where(r=>autoSize || flowithModel.sizesByAspect==null || !flowithModel.sizesByAspect.ContainsKey(r) || flowithModel.sizesByAspect[r].Contains(configuredSize)).ToArray();
                if(offered.Length==0)throw new Exception("当前渠道模型不支持所选尺寸，请重新选择。");
                plan.aspect=offered.OrderBy(r=>Math.Abs(Math.Log(Ratio(r)/ratio))).First();
            }
            outputRatio=Ratio(plan.aspect);
            string[] allowedSizes;
            if(!flowithModel.supportedAspectRatios.Contains(plan.aspect))throw new Exception("当前渠道模型不支持比例 "+plan.aspect+"，请重新选择。");
            if(flowithModel.sizesByAspect==null || !flowithModel.sizesByAspect.TryGetValue(plan.aspect,out allowedSizes))allowedSizes=flowithModel.supportedImageSizes;
            if(autoSize){
                plan.size=AutoRemoteSize(allowedSizes,plan.aspect,width,height,outputRatio);
            } else {
                plan.size=configuredSize;
                if(!allowedSizes.Contains(plan.size))throw new Exception("当前渠道模型的 "+plan.aspect+" 比例不支持尺寸 "+plan.size+"，请重新选择。");
            }
            plan.label=plan.size.ToUpperInvariant();
        } else if(Json.Str(settings,"imageProtocol")=="gemini") {
            var extra=Json.Object(Json.Str(settings,"geminiExtra","{}"));var generation=Object(extra,"generationConfig");var config=Object(generation,"imageConfig");
            plan.aspect=Json.Str(config,"aspectRatio");if(plan.aspect.Length==0)plan.aspect=ratios.OrderBy(r=>Math.Abs(Math.Log(Ratio(r)/ratio))).First();
            outputRatio=Ratio(plan.aspect);config["aspectRatio"]=plan.aspect;
            // Compare the captured axes directly: native Banana dimensions have
            // rounded ratios, e.g. 2752x1536 instead of exact nominal 16:9.
            if(resolution=="auto")level=AutoGeminiSize(model,plan.aspect,width,height,outputRatio);
            if(resolution!="default")config["imageSize"]=level;
            plan.label=Json.Str(config,"imageSize","平台默认");settings["geminiExtra"]=Json.Encode(extra);
            nativeAspect=NativeAspectIndex(model,plan.aspect);
        } else if(model=="gpt-image-2.5-sunburst") {
            // The gateway was verified with real 4096px square/landscape edits.
            // Explicit tiers must override a stale custom/default pixel size.
            var extra=Json.Object(Json.Str(settings,"extra","{}"));
            if(resolution=="2K" || resolution=="4K"){
                bool four=resolution=="4K";int longer=four?4096:2048,shorter=four?2736:1360;
                plan.size=ratio>1.2?longer+"x"+shorter:ratio<1/1.2?shorter+"x"+longer:longer+"x"+longer;
            }else plan.size=Json.Str(extra,"size");
            if(plan.size.Length==0 && resolution!="default")plan.size=ratio>1.2?"1536x1024":ratio<1/1.2?"1024x1536":"1024x1024";
            if(!extra.ContainsKey("quality") && resolution!="default")extra["quality"]="high";
            settings["extra"]=Json.Encode(extra);plan.label=resolution=="2K" || resolution=="4K"?resolution:plan.size.Length>0?plan.size:"平台默认";
            var parts=plan.size.Split('x');int w,h;if(parts.Length==2 && int.TryParse(parts[0],out w) && int.TryParse(parts[1],out h) && w>0 && h>0)outputRatio=(double)w/h;
        } else if(model=="seedream-5-pro") {
            if(resolution=="auto")level=Math.Max(width,height)>2048?"4K":"2K";
            else if(resolution=="1K")level="2K";
            plan.size=resolution=="default"?"":level;plan.label=plan.size.Length>0?plan.size:"平台默认";
        } else if(resolution=="1K" || resolution=="2K" || resolution=="4K") {
            throw new Exception("自定义模型请在高级参数填写平台支持的分辨率，清晰度选择“平台默认”或“自动”。");
        }
        plan.paddedWidth=width;plan.paddedHeight=height;
        if(nativeAspect>=0) {
            // The API's aspect is a label; the actual frame uses rounded native
            // dimensions. Treating 2752x1536 as exact 16:9 adds 12 gray rows,
            // which then get cropped and stretched during return placement.
            // Both 2K and 4K share this integer ratio. Integer arithmetic also
            // prevents an exact native frame growing by a floating-point pixel.
            long frameWidth=banana2K[nativeAspect,0],frameHeight=banana2K[nativeAspect,1];
            if(frameWidth*height>frameHeight*width)plan.paddedWidth=(int)((height*frameWidth+frameHeight-1)/frameHeight);
            else plan.paddedHeight=(int)((width*frameHeight+frameWidth-1)/frameWidth);
        } else if(outputRatio>ratio)plan.paddedWidth=(int)Math.Ceiling(height*outputRatio);else plan.paddedHeight=(int)Math.Ceiling(width/outputRatio);
        if(plan.paddedWidth>32767 || plan.paddedHeight>32767 || (long)plan.paddedWidth*plan.paddedHeight>64000000)throw new Exception("适配模型画幅后超过单边 32767 或 6400 万像素，请缩小选区或分区域修改。");
        plan.left=(plan.paddedWidth-width)/2;plan.top=(plan.paddedHeight-height)/2;
        return plan;
    }
    public static string ResolutionWarning(string requested,int width,int height) {
        int edge=requested=="4K"?3840:requested=="2K"?1920:requested=="1K"?768:0;
        long area=requested=="4K"?8000000:requested=="2K"?3000000:500000;
        if(edge==0 || (Math.Max(width,height)>=edge && (long)width*height>=area))return "";
        return "未达到请求 "+requested+" · 接口实际返回 "+width+"×"+height;
    }
}
}
