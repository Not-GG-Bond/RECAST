using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace PSAICanvas {
public sealed class DesignFlowModel {
    public string id,title,channel,reason,upstreamModel,payloadAdapter,kind;
    public FlowithModelInfo capabilities;
    public Dictionary<string,object> pricing;
    public bool supported;
}
public sealed class DesignFlowState {
    public bool available;
    public bool headlessCanvasSupported;
    public string defaultCanvasId;
    public string message,version,endpoint;
    public string[] capabilities=new string[0];
    public object[] canvases=new object[0];
    public DesignFlowModel[] models=new DesignFlowModel[0];
    public Dictionary<string,object> providers=new Dictionary<string,object>();
}
public sealed class DesignFlowException : Exception {
    public readonly Dictionary<string,object> Response;
    public DesignFlowException(Dictionary<string,object> response):base(ErrorMessage(response)){Response=response;}
    static string ErrorMessage(Dictionary<string,object> response){
        var error=DesignFlow.Object(response,"error");
        return "DesignFlow："+Json.Str(error,"message","命令未完成，未自动重试。")+
            (Json.Str(error,"code")=="CREDIT_LIMIT"?"；零积分保护保持开启。需要无限模式时请使用已验证的独立 Flowith 渠道。":"");
    }
}
/// <summary>Only the official native CLI performs canvas and generation operations.</summary>
public static class DesignFlow {
    internal static Func<IList<string>,CancellationToken,string> Runner;
    public static Dictionary<string,object> Object(Dictionary<string,object> value,string key){object raw;return value!=null && value.TryGetValue(key,out raw) && raw is Dictionary<string,object>?(Dictionary<string,object>)raw:new Dictionary<string,object>();}
    static string[] Strings(Dictionary<string,object> value,string key){return Json.Array(value,key).Select(Convert.ToString).Where(s=>!String.IsNullOrWhiteSpace(s)).Distinct().ToArray();}
    public static string Locate(string configured=null){
        if(!String.IsNullOrWhiteSpace(configured)){
            string explicitPath=Path.GetFullPath(configured);
            if(!File.Exists(explicitPath) || !String.Equals(Path.GetFileName(explicitPath),"designflow.exe",StringComparison.OrdinalIgnoreCase))throw new Exception("请选择官方 designflow.exe 命令程序。");
            return explicitPath;
        }
        foreach(var p in Process.GetProcessesByName("designflow-desktop"))using(p)try{
            string candidate=Path.Combine(Path.GetDirectoryName(p.MainModule.FileName),"designflow.exe");if(File.Exists(candidate))return candidate;
        }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
        foreach(string dir in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator))try{
            string candidate=Path.Combine(dir.Trim(' ','"'),"designflow.exe");if(File.Exists(candidate))return Path.GetFullPath(candidate);
        }catch(ArgumentException){}
        throw new Exception("未找到 DesignFlow。请先启动 DesignFlow，或在插件设置里选择官方 designflow.exe。");
    }
    internal static string Quote(string value){
        var b=new StringBuilder("\"");int slashes=0;
        foreach(char c in value??""){if(c=='\\'){slashes++;continue;}if(c=='"'){b.Append('\\',slashes*2+1).Append('"');slashes=0;continue;}if(slashes>0){b.Append('\\',slashes);slashes=0;}b.Append(c);}
        if(slashes>0)b.Append('\\',slashes*2);return b.Append('"').ToString();
    }
    public static Dictionary<string,object> Run(IList<string> arguments,string path=null,CancellationToken token=default(CancellationToken),int timeout=45000){
        token.ThrowIfCancellationRequested();string output,errorOutput=null;int exitCode=0;
        if(Runner!=null)output=Runner(arguments,token);
        else {
            var info=new ProcessStartInfo{FileName=Locate(path),Arguments=String.Join(" ",arguments.Select(Quote)),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            // Do not let another program's Flowith mode/environment alter the native CLI contract.
            foreach(string key in new[]{"FLOWITH_UNLIMITED_MODE","FLOWITH_UNLIMITED_CHANNEL","FLOWITH_CANVAS","FLOWITH_EXPECTED_USER_ID"})info.EnvironmentVariables.Remove(key);
            using(var process=Process.Start(info)){
                var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();var clock=Stopwatch.StartNew();
                while(!process.WaitForExit(100))if(token.IsCancellationRequested || clock.ElapsedMilliseconds>timeout){
                    try{process.Kill();}catch(InvalidOperationException){}
                    token.ThrowIfCancellationRequested();throw new Exception("DesignFlow 等待超时；如已提交，请恢复原任务，不会自动重提。");
                }
                output=stdout.GetAwaiter().GetResult();errorOutput=stderr.GetAwaiter().GetResult();exitCode=process.ExitCode;
            }
        }
        Dictionary<string,object> response;
        try{response=Json.Object(output);}catch{response=null;}
        // The official CLI sends failed-command envelopes to stderr. Accept
        // only a structured failure there, never a success or raw diagnostics.
        if(response==null && exitCode!=0){
            Dictionary<string,object> failure=null;
            try{failure=Json.Object(errorOutput??"");}catch{}
            object ok;
            if(failure!=null && Json.Str(failure,"schemaVersion")=="1" &&
               failure.TryGetValue("ok",out ok) && ok is bool && !(bool)ok)
                throw new DesignFlowException(failure);
        }
        if(response==null)throw new Exception("DesignFlow 未返回有效 JSON，请检查官方命令程序；如已提交，请查询原任务，不要重复提交。");
        if(Json.Str(response,"schemaVersion")!="1")throw new Exception("DesignFlow 命令契约不兼容，执行结果尚未确认；如已提交，请查询原任务，不要重复提交。");
        if(!Json.Bool(response,"ok"))throw new DesignFlowException(response);
        if(exitCode!=0)throw new Exception("DesignFlow 命令未成功退出，执行结果尚未确认；如已提交，请查询原任务，不要重复提交。");
        return Object(response,"data");
    }
    public static DesignFlowState ReadState(string path=null){
        var state=new DesignFlowState();
        try{
            var version=Run(new[]{"version"},path);state.version=Json.Str(version,"desktopVersion",Json.Str(version,"version"));
            state.endpoint=Endpoint(Json.Str(version,"endpoint"));
            var connection=Run(new[]{"canvas","current"},path);
            state.headlessCanvasSupported=Json.Bool(connection,"headlessCanvasSupported") || Json.Bool(Object(connection,"capabilities"),"headlessCanvas");
            state.defaultCanvasId=Json.Str(Object(connection,"boundTarget"),"canvasId",Json.Str(Object(connection,"sessionTarget"),"canvasId"));
            state.canvases=Json.Array(connection,"activeCanvases");
            if(state.headlessCanvasSupported)state.canvases=SavedCanvases(state.canvases,Run(new[]{"canvas","ls"},path));
            var directory=Run(new[]{"model","ls"},path);state.models=NormalizeModels(directory,state.version);state.providers=ProviderStates(directory);
            // Refresh the official command contract on each connection, not a
            // hardcoded desktop version allowlist. Models/specs are refreshed too.
            string incompatibility=ContractIssue(Run(new[]{"schema"},path));
            if(incompatibility.Length==0)state.capabilities=new[]{"generate","count","refs","zero-budget-preflight","async-recovery","asset-download"};
            else foreach(var model in state.models){model.supported=false;model.reason=incompatibility;}
            state.available=true;state.message="DesignFlow "+state.version+" · "+state.models.Count(m=>m.supported)+" 个可设置模型"+(state.headlessCanvasSupported?" · 支持后台画布任务。":"。")+"即梦按账号实际积分规则生成。";
            if(incompatibility.Length>0)state.message="DesignFlow "+state.version+" 已连接，但"+incompatibility+" 其他渠道不受影响。";
        }catch(Exception ex){state.message=ex.Message;}
        return state;
    }
    internal static string ContractIssue(Dictionary<string,object> schema){
        Func<Dictionary<string,object>,string,Dictionary<string,object>> command=(parent,name)=>Json.Array(parent,"subcommands").OfType<Dictionary<string,object>>().FirstOrDefault(c=>Json.Str(c,"name")==name)??new Dictionary<string,object>();
        var generate=command(command(schema,"node"),"generate");
        var flags=Strings(generate,"flags");
        var required=new[]{"prompt","model","ratio","size","count","ref","request-id","max-credits","dry-run","no-wait"};
        if(required.Any(f=>!flags.Contains(f)))return "生图接口缺少必要的预算/参数能力，已禁用 DES 提交。";
        if(!Strings(command(command(schema,"operation"),"wait"),"flags").Contains("timeout") ||
           !Strings(command(command(schema,"node"),"show"),"flags").Contains("node-id") ||
           !new[]{"asset-id","out","overwrite"}.All(f=>Strings(command(command(schema,"asset"),"download"),"flags").Contains(f)))return "结果恢复或下载接口不兼容，已禁用 DES 提交。";
        return "";
    }
    public static Dictionary<string,object> ProviderStates(Dictionary<string,object> directory){
        var result=new Dictionary<string,object>();
        Action<string,Dictionary<string,object>> add=(id,provider)=>{
            if(provider==null || (id!="dreamina" && id!="libtv"))return;
            var state=new Dictionary<string,object>();
            foreach(string key in new[]{"authenticated","available","connected"})if(provider.ContainsKey(key)&&provider[key] is bool)state[key]=provider[key];
            foreach(string key in new[]{"remainingCredits","creditBalance"}){
                decimal balance;
                if(decimal.TryParse(Json.Str(provider,key),System.Globalization.NumberStyles.AllowDecimalPoint,System.Globalization.CultureInfo.InvariantCulture,out balance)&&balance>=0){state["remainingCredits"]=balance;break;}
            }
            result[id]=state;
        };
        foreach(var provider in Json.Array(directory,"providers").OfType<Dictionary<string,object>>())add(Json.Str(provider,"provider"),provider);
        foreach(var entry in Object(directory,"providers"))add(entry.Key,entry.Value as Dictionary<string,object>);
        return result;
    }
    internal static DesignFlowModel[] NormalizeModels(Dictionary<string,object> directory,string version=""){
        return new[]{"apiModels","localModels"}.SelectMany(k=>Json.Array(directory,k)).OfType<Dictionary<string,object>>().Where(m=>Json.Str(m,"kind","image")=="image" && Json.Str(m,"channel")!="flowith").Select(m=>{
            var ratios=Strings(m,"ratios").Where(r=>r!="auto" && ValidRatio(r)).ToArray();var sizes=Strings(m,"sizes");
            bool matrix=Json.Bool(m,"usesSizeMatrix");
            var model=new DesignFlowModel{id=Json.Str(m,"id"),title=Json.Str(m,"label",Json.Str(m,"displayName",Json.Str(m,"id"))),channel=Json.Str(m,"channel"),upstreamModel=Json.Str(m,"upstreamModelId",Json.Str(m,"upstreamModel")),payloadAdapter=Json.Str(m,"payloadAdapter"),kind=Json.Str(m,"kind","image")};
            model.pricing=ModelCatalog.PublicPrice(m,true);
            foreach(string key in new[]{"pricing","price"})foreach(var pair in ModelCatalog.PublicPrice(Object(m,key),true))
                if(!model.pricing.ContainsKey(pair.Key))model.pricing[pair.Key]=pair.Value;
            int? references=m.ContainsKey("maxReferences") && m["maxReferences"]!=null?(int?)Convert.ToInt32(m["maxReferences"]):null;
            // DES 0.7.22 omits API sizing from `model ls`. These are its official
            // UiFormControls capability profiles/On ratios, verified against the
            // running 0.7.22 app. Never apply this fallback to an untested version
            // or use display names to infer the submission channel.
            if(model.channel=="api" && version=="0.7.22" && ratios.Length==0 && sizes.Length==0 && !matrix){
                var adapter=model.payloadAdapter;var profile=Json.Str(m,"capabilityProfile","auto");
                var profiles=new[]{"auto","banana-2","banana-2.1","banana-pro","gpt-image-2","gpt-image-2.6","seedream","generic"};
                if(profiles.Contains(profile) && new[]{"banana","gpt-image","new-api-json-edit"}.Contains(adapter)){
                    var basic=new[]{"1:1","4:3","3:4","5:4","4:5","3:2","2:3","16:9","9:16","21:9","9:21"};
                    bool banana=adapter=="banana";
                    string upstream=(model.upstreamModel??"").Trim().ToLowerInvariant();
                    bool pro=profile=="banana-pro" || (profile=="auto" && System.Text.RegularExpressions.Regex.IsMatch(upstream,@"banana[-_]?pro|bananapro|gemini-3(?:[.-]|$).*pro.*image"));
                    bool extended=banana && (profile=="banana-2" || profile=="banana-2.1" || (profile=="auto" && System.Text.RegularExpressions.Regex.IsMatch(upstream,@"gemini-3[.]1-flash-image|gemini-nano-banana-2[.]1|nano-banana-2|banana2(?:[.]1)?$")));
                    bool explicitStandard=new[]{"gpt-image-2","gpt-image-2.6","seedream"}.Contains(profile);
                    ratios=extended?basic.Where(r=>r!="9:21").Concat(new[]{"1:4","4:1","1:8","8:1"}).ToArray():banana&&!pro&&!explicitStandard?basic.Where(r=>r!="9:21").ToArray():basic;
                    sizes=new[]{"1K","2K","4K"};references=references??(banana&&!explicitStandard?14:16);
                }
            }
            model.supported=ratios.Length>0 && sizes.Length>0 && !matrix;
            model.reason=model.supported?"":matrix?"官方 CLI 未公布逐比例尺寸表，此模型暂不可提交。":"官方 CLI 未公布完整图片尺寸/比例，此模型暂不可提交。";
            int batch;int.TryParse(Json.Str(m,"generationBatchSize","1"),out batch);if(batch<1||batch>4)batch=1;
            model.capabilities=new FlowithModelInfo{id=model.id,title=model.title,supportedAspectRatios=ratios,supportedImageSizes=sizes,supportsSizing=model.supported,maxReferenceImages=references,supportsImageInput=null,generationBatchSize=batch};return model;
        }).Where(m=>m.id.Length>0 && new[]{"api","dreamina","libtv"}.Contains(m.channel)).GroupBy(m=>m.channel+":"+m.id).Select(g=>g.First()).ToArray();
    }
    static bool ValidRatio(string value){double a,b;var parts=value.Split(':');return parts.Length==2 && Double.TryParse(parts[0],out a)&&Double.TryParse(parts[1],out b)&&a>0&&b>0&&!Double.IsInfinity(a/b)&&!Double.IsNaN(a/b);}
    public static string Endpoint(string endpoint){
        Uri uri;if(!Uri.TryCreate(endpoint,UriKind.Absolute,out uri) || !uri.IsLoopback || uri.Scheme!="http" || uri.UserInfo.Length>0 || uri.Query.Length>0 || uri.AbsolutePath!="/")throw new Exception("DesignFlow 未提供可信的本机页面地址，请先启动新版 DesignFlow。");
        return uri.GetLeftPart(UriPartial.Authority);
    }
    public static string Canvas(DesignFlowState state,string selected){
        var online=state.canvases.OfType<Dictionary<string,object>>().Where(c=>Json.Bool(c,"online")).ToArray();
        if(!String.IsNullOrEmpty(selected)){
            if(state.canvases.OfType<Dictionary<string,object>>().Any(c=>Json.Str(Object(c,"target"),"canvasId")==selected && (state.headlessCanvasSupported || Json.Bool(c,"online"))))return selected;
            throw new Exception(state.headlessCanvasSupported?"所选 DesignFlow 画布未在当前工作区找到，请重新检查任务画布；未切换其他画布。":"所选 DesignFlow 画布不在线，请在设置中重新选择；未切换其他画布。");
        }
        if(state.headlessCanvasSupported && !String.IsNullOrEmpty(state.defaultCanvasId))return state.defaultCanvasId;
        if(online.Length==0 && state.headlessCanvasSupported){
            var saved=state.canvases.OfType<Dictionary<string,object>>().ToArray();
            if(saved.Length==1)return Json.Str(Object(saved[0],"target"),"canvasId");
            throw new Exception("请在插件渠道设置中选择任务画布，无需在 DesignFlow 打开它；未自动改用其他画布。");
        }
        if(online.Length!=1)throw new Exception(online.Length==0?"当前 DesignFlow 不支持后台画布，请更新 DesignFlow 或选择在线画布。":"有多个 DesignFlow 画布在线，请在插件设置中选择本次目标。");
        return Json.Str(Object(online[0],"target"),"canvasId");
    }
    internal static string ResolveTaskCanvas(DesignFlowState state,string selected,string path,CancellationToken token){
        // An explicit user choice stays explicit. Otherwise ask the official CLI
        // to resolve its default, even when no canvas window/session is open.
        // Reading one node neither changes the global target nor edits a canvas.
        if(!String.IsNullOrEmpty(selected))return Canvas(state,selected);
        var resolved=Run(new[]{"--non-interactive","node","ls","--limit","1"},path,token);
        string id=Json.Str(Object(resolved,"target"),"canvasId");
        if(id.Length==0)throw new Exception("DesignFlow 未返回默认后台任务目标，尚未提交生成。请检查 DesignFlow 工作区连接。");
        return id;
    }
    internal static object[] SavedCanvases(object[] active,Dictionary<string,object> listing){
        var result=active.OfType<Dictionary<string,object>>().ToList();
        var saved=Json.Array(listing,"rootCanvases").OfType<Dictionary<string,object>>().Concat(Json.Array(listing,"projects").OfType<Dictionary<string,object>>().SelectMany(p=>Json.Array(p,"canvases").OfType<Dictionary<string,object>>()));
        foreach(var canvas in saved){string id=Json.Str(canvas,"id");if(id.Length==0 || result.Any(c=>Json.Str(Object(c,"target"),"canvasId")==id))continue;
            result.Add(new Dictionary<string,object>{{"online",false},{"title",Json.Str(canvas,"title",id)},{"target",new Dictionary<string,object>{{"canvasId",id}}}});
        }
        return result.Cast<object>().ToArray();
    }
    public static Dictionary<string,object> SelectModel(Dictionary<string,object> current,string model,string count,DesignFlowState state){
        GenerationBatch.Count(count);var selected=state.models.FirstOrDefault(m=>m.id==model);
        if(!state.available || selected==null)throw new Exception(state.message??"DesignFlow 模型不可用。");
        if(!selected.supported)throw new Exception(selected.reason);
        var next=new Dictionary<string,object>(current);next[Json.Str(current,"generationChannel","api")+"Count"]=count;
        next["generationChannel"]="designflow";next["designflowModel"]=model;
        string aspect=Json.Str(next,"designflowAspect","auto"),size=Json.Str(next,"designflowSize","2K");
        if(aspect!="auto"&&!selected.capabilities.supportedAspectRatios.Contains(aspect))aspect="auto";
        next["designflowAspect"]=aspect;next["designflowSize"]=String.Equals(size,"auto",StringComparison.OrdinalIgnoreCase)?"auto":(selected.capabilities.supportedImageSizes.FirstOrDefault(s=>String.Equals(s,size,StringComparison.OrdinalIgnoreCase))??selected.capabilities.supportedImageSizes[0]);
        ApiClient.ValidateSettings(next);return next;
    }
    internal static List<string> GenerateArgs(string canvas,string prompt,string model,string ratio,string size,int count,IEnumerable<string> refs,string requestId,bool dryRun){
        var args=new List<string>{"--canvas-id",canvas,"--non-interactive","node","generate","--prompt",prompt,"--model",model,"--ratio",ratio,"--size",size,"--count",GenerationBatch.Count(count.ToString()).ToString(),"--request-id",requestId};
        if(!UsesAccountCredits(model))args.AddRange(new[]{"--max-credits","0"});
        foreach(string file in refs)args.AddRange(new[]{"--ref",file});args.Add(dryRun?"--dry-run":"--no-wait");return args;
    }
    internal static bool UsesAccountCredits(string model){return model!=null && (model.StartsWith("local:dreamina:",StringComparison.Ordinal)||model.StartsWith("local:libtv:",StringComparison.Ordinal));}
    internal static void ZeroBudget(Dictionary<string,object> preview){
        // Missing/rounded/unknown prices are not a free-mode entitlement. The native
        // CLI must explicitly return a zero estimate for the exact submitted request.
        var estimate=preview.ContainsKey("estimatedCredits")?preview:Object(preview,"budget");
        var value=FlowithCowork.Credits(estimate,"estimatedCredits");
        if(!value.HasValue || value.Value!=0 || Json.Array(estimate,"unknownPricingModels").Length>0)throw new Exception("DesignFlow 未确认本次请求为零积分，已在上传和提交前停止。无限生图可继续使用独立 Flowith 渠道。");
    }
}
}
