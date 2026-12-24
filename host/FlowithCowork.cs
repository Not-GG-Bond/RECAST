using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Web.Script.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
public sealed class FlowithState {
    public bool available { get; set; }
    public bool loggedIn { get; set; }
    public string canvasId { get; set; }
    public string userId { get; set; }
    public FlowithModelInfo[] models { get; set; }
    public string message { get; set; }
}

public sealed class FlowithPreflightResult {
    public int jobs { get; set; }
    public decimal? estimatedCredits { get; set; }
    public string model { get; set; }
}
public sealed class FlowithOperationException : Exception {
    public readonly string Code;
    public FlowithOperationException(string code,string message):base(message){Code=code;}
}

/// <summary>Runs the pinned upstream canvas-cowork CLI. No Flowith HTTP protocol is reimplemented here.</summary>
public static class FlowithCowork {
    // This is the channel selected by the verified DesignFlow 0.7.22 adapter;
    // RECAST must still pass the live Flowith entitlement precheck before using it.
    internal const string UnlimitedChannel = "channel1";
    static readonly JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = 128 * 1024 * 1024 };

    static string BaseDirectory { get { return AppDomain.CurrentDomain.BaseDirectory; } }
    static string CliPath { get { return Path.Combine(BaseDirectory, "flowith-cowork", "scripts", "index.ts"); } }
    static string NodePath {
        get {
            string bundled = Path.Combine(BaseDirectory, "flowith-runtime", "node.exe");
            if (File.Exists(bundled)) return bundled;
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string directory in path.Split(Path.PathSeparator)) {
                string candidate = Path.Combine(directory.Trim(' ', '"'), "node.exe");
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }
    }
    static string FlowithSharedHome { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".flowith"); } }
    static string FlowithPrivateHome { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RECAST","flowith"); } }
    static string FlowithHome { get { return File.Exists(Path.Combine(FlowithPrivateHome,"canvas-session.json"))?FlowithPrivateHome:FlowithSharedHome; } }
    internal static Func<IList<string>,CancellationToken,string> Runner;

    static string Quote(string value) {
        if (value == null) value = "";
        var b = new StringBuilder("\""); int slashes = 0;
        foreach (char c in value) {
            if (c == '\\') { slashes++; continue; }
            if (c == '"') { b.Append('\\', slashes * 2 + 1).Append('"'); slashes = 0; continue; }
            if (slashes > 0) { b.Append('\\', slashes); slashes = 0; }
            b.Append(c);
        }
        if (slashes > 0) b.Append('\\', slashes * 2);
        return b.Append('"').ToString();
    }
    internal static string Run(IList<string> args, int timeoutMilliseconds = 30000, bool openWindow = false, CancellationToken token=default(CancellationToken)) {
        if(Runner!=null)return Runner(args,token);
        string serviceOutput;
        if(FlowithAccountService.TryRemote(args,timeoutMilliseconds,token,out serviceOutput))return serviceOutput;
        string node = NodePath;
        if (string.IsNullOrEmpty(node)) throw new Exception("Flowith 渠道需要 Node.js 22.18 或更新版本；当前安装包未找到可用运行时。");
        if (!File.Exists(CliPath)) throw new Exception("Flowith 官方 Cowork 工具未随插件安装完整。");
        bool unlimited=args.Contains("--unlimited");
        int accountIndex=args.IndexOf("--bound-account");string boundAccount=accountIndex>=0&&accountIndex+1<args.Count?args[accountIndex+1]:null;
        ValidatePaidSubmission(args);
        int budgetIndex=args.IndexOf("--credit-budget");
        var cliArgs=args.Where((a,i)=>a!="--unlimited" && a!="--bound-account" && a!="--credit-budget" && !(accountIndex>=0&&i==accountIndex+1) && !(budgetIndex>=0&&i==budgetIndex+1)).ToList();
        var info = new ProcessStartInfo { FileName = node, Arguments = Quote(CliPath) + " " + string.Join(" ", cliArgs.Select(Quote)), WorkingDirectory = BaseDirectory, UseShellExecute = false, CreateNoWindow = !openWindow, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        info.EnvironmentVariables["FLOWITH_HOME"] = args.Count>0 && args[0]=="login"?FlowithPrivateHome:FlowithHome;
        info.EnvironmentVariables["FLOWITH_AGENT"] = "ai-fill";
        // Account-only connection follows the official session, never an inherited fixed canvas.
        info.EnvironmentVariables.Remove("FLOWITH_CANVAS");
        info.EnvironmentVariables["FLOWITH_UNLIMITED_MODE"]=unlimited?"1":"0";
        info.EnvironmentVariables.Remove("FLOWITH_UNLIMITED_CHANNEL");info.EnvironmentVariables.Remove("FLOWITH_EXPECTED_USER_ID");
        if(!String.IsNullOrWhiteSpace(boundAccount))info.EnvironmentVariables["FLOWITH_EXPECTED_USER_ID"]=boundAccount;
        if(unlimited)info.EnvironmentVariables["FLOWITH_UNLIMITED_CHANNEL"]=UnlimitedChannel;
        int exitCode;
        string output = RunProcess(info, timeoutMilliseconds, token, out exitCode);
        if (exitCode != 0) {
            // A nonzero image/wait exit may still contain cards (partial results).
            try{if(ParseObject(output).ContainsKey("cards"))return output;}catch{}
            throw CommandFailure(output);
        }
        return output;
    }
    internal static FlowithOperationException CommandFailure(string output) {
        string code="",message="";
        try {var error=ParseObject(output);code=Json.Str(error,"error");message=Json.Str(error,"message");}catch{}
        // Only expose a known category; raw upstream errors can contain session
        // details or signed URLs. Keep an unavailable network distinct from auth.
        if(message.IndexOf("fetch failed",StringComparison.OrdinalIgnoreCase)>=0 || code=="UND_ERR_CONNECT_TIMEOUT")
            return new FlowithOperationException("NETWORK_UNAVAILABLE","Flowith 网络连接失败，无法读取目录或核验费用；请检查网络连接。未改用积分通道或重复提交。");
        return new FlowithOperationException(code,code=="NOT_LOGGED_IN"?"请先连接 Flowith 账号。":code=="UNLIMITED_NOT_ELIGIBLE"?"此模型没有当前账号的无限权益。":"Flowith Cowork 操作失败；未自动重试。");
    }
    internal static string RunProcess(ProcessStartInfo info,int timeoutMilliseconds,CancellationToken token,out int exitCode) {
        // The official Cowork CLI writes UTF-8 JSON. Set the reader encoding before
        // process.Start so Chinese prompts cannot corrupt the JSON response.
        info.StandardOutputEncoding=Encoding.UTF8;
        info.StandardErrorEncoding=Encoding.UTF8;
        using (var process = new Process { StartInfo = info }) {
            process.Start();
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            var clock=Stopwatch.StartNew();
            while(!process.WaitForExit(100))if(token.IsCancellationRequested || clock.ElapsedMilliseconds>timeoutMilliseconds){
                try{process.Kill();}catch{} token.ThrowIfCancellationRequested();
                throw new Exception("Flowith 操作超时；状态不确定，未重复提交。请恢复查询原任务。");
            }
            string output = stdout.GetAwaiter().GetResult();
            stderr.GetAwaiter().GetResult();
            exitCode=process.ExitCode;
            return output;
        }
    }
    internal static Dictionary<string,object> ParseObject(string json) {
        var value = Json.Object(json);
        if (value == null) throw new Exception("Flowith Cowork 返回的数据格式无效。");
        return value;
    }
    static string[] CliArgs(params string[] values) { return values; }

    public static FlowithState ReadState(string expectedUserId=null) {
        if (NodePath == null || !File.Exists(CliPath)) return new FlowithState { available = false, message = "未找到随插件安装的 Flowith 运行组件。" };
        bool loggedIn = false; string canvas = null;string userId=null;
        try {
            var who = ParseObject(Run(CliArgs("whoami", "--json"), 20000));
            loggedIn = true;
            userId=Json.Str(who,"userId");
            if (who.ContainsKey("canvas")){var value=Convert.ToString(who["canvas"]);Guid id;if(Guid.TryParse(value,out id))canvas=id.ToString();else {var last=(value??"").TrimEnd('/').Split('/').Last();if(Guid.TryParse(last,out id))canvas=id.ToString();}}
        } catch (Exception ex) {
            if (!ex.Message.Contains("NOT_LOGGED_IN") && !ex.Message.Contains("连接 Flowith"))
                return new FlowithState { available = true, loggedIn = false, message = ex.Message };
        }
        if(loggedIn && !string.IsNullOrWhiteSpace(expectedUserId) && !String.Equals(expectedUserId,userId,StringComparison.OrdinalIgnoreCase))
            return new FlowithState {available=true,loggedIn=false,userId=userId,models=new FlowithModelInfo[0],message="当前 Flowith 登录账号与插件已绑定账号不一致。为避免换号生图，已停止；请在此账号登录或明确重新绑定。"};
        var result = new FlowithState { available = true, loggedIn = loggedIn, canvasId = canvas, userId=userId, models = new FlowithModelInfo[0], message = loggedIn ? "Flowith 已连接；生成前核验免费权益或积分费用。" : "尚未连接 Flowith。" };
        try {
            var catalog = ParseObject(Run(CliArgs("models", "image", "--json", "--full"), 30000));
            result.models = CatalogModels(catalog);
            if(result.models.Length==0)result.message="Flowith 模型目录未返回可用图片模型，请检查连接后重试。";
        } catch (Exception ex) { result.message = "已读取连接状态，但模型目录暂不可用：" + ex.Message; }
        return result;
    }

    public static string Login() {
        // Called only from the user's explicit Connect button.
        Run(CliArgs("login", "--json"), 10 * 60 * 1000);return "Flowith 已连接。";
    }

    public static string CurrentTaskCanvas(FlowithState state) {
        Guid canvas;
        if(state==null || !state.loggedIn)throw new Exception("请先连接 Flowith 账号。");
        if(!Guid.TryParse(state.canvasId,out canvas))throw new Exception("Flowith 官方会话暂时没有当前画布；本版为保证任务可恢复，尚不自动新建画布。无需在插件中绑定画布，当前未提交生成。");
        return canvas.ToString();
    }

    public static Dictionary<string,object> SelectModel(Dictionary<string,object> current,string channel,string model,string leavingCount,FlowithModelInfo[] catalog) {
        if(channel!="api" && channel!="flowith")throw new Exception("生图渠道无效。");
        int count;if(!int.TryParse(leavingCount,out count) || count<1 || count>4)throw new Exception("生成数量请选择 1–4 张。");
        var next=new Dictionary<string,object>(current);
        next[Json.Str(current,"generationChannel","api")+"Count"]=leavingCount;
        if(channel=="api") {
            if(model!="custom")ModelCatalog.Select(next,model);
        } else {
            var selected=(catalog??new FlowithModelInfo[0]).FirstOrDefault(m=>m.id==model && m.supportsSizing);
            if(selected==null)throw new Exception("Flowith 当前模型不可用，请检查连接后重试。");
            next["flowithModel"]=model;
            string aspect=Json.Str(next,"flowithAspect","auto"),size=Json.Str(next,"flowithSize","2k");
            if(aspect!="auto" && !selected.supportedAspectRatios.Contains(aspect))aspect="auto";
            string[] sizes=selected.supportedImageSizes;
            if(selected.sizesByAspect!=null && selected.sizesByAspect.ContainsKey(aspect))sizes=selected.sizesByAspect[aspect];
            next["flowithAspect"]=aspect;next["flowithSize"]=String.Equals(size,"auto",StringComparison.OrdinalIgnoreCase)?"auto":(sizes.FirstOrDefault(s=>String.Equals(s,size,StringComparison.OrdinalIgnoreCase))??sizes.FirstOrDefault(s=>String.Equals(s,"1k",StringComparison.OrdinalIgnoreCase))??sizes[0]);
        }
        next["generationChannel"]=channel;
        ApiClient.ValidateSettings(next);
        return next;
    }

    internal static FlowithModelInfo[] CatalogModels(Dictionary<string,object> catalog) {
        return Json.Array(catalog,"models").OfType<Dictionary<string,object>>().Where(m=>Json.Str(m,"kind")=="image").Select(NormalizeModel).ToArray();
    }
    internal static FlowithModelInfo NormalizeModel(Dictionary<string,object> m) {
        var ratios=Strings(m,"supportedAspectRatios");var sizes=Strings(m,"supportedImageSizes");
        var byAspect=new Dictionary<string,string[]>();object raw;
        var matrix=m.TryGetValue("sizeMatrix",out raw)?raw as Dictionary<string,object>:null;
        var rows=matrix!=null && matrix.TryGetValue("sizes",out raw)?raw as Dictionary<string,object>:null;
        if(rows!=null && rows.Count>0){
            var declaredRatios=Strings(matrix,"ratios");var declaredSizes=Strings(matrix,"resolutions");
            foreach(var pair in rows){
                var row=pair.Value as Dictionary<string,object>;if(row==null)continue;
                if(declaredRatios.Length>0 && !declaredRatios.Contains(pair.Key))continue;
                var tiers=row.Where(p=>!string.IsNullOrWhiteSpace(Convert.ToString(p.Value)) && (declaredSizes.Length==0 || declaredSizes.Contains(p.Key,StringComparer.OrdinalIgnoreCase))).Select(p=>p.Key.ToLowerInvariant()).ToArray();
                if(tiers.Length>0)byAspect[pair.Key]=tiers;
            }
            ratios=byAspect.Keys.ToArray();sizes=byAspect.Values.SelectMany(v=>v).Distinct().ToArray();
        }
        // `auto` is a UI/default mode, not a numeric frame. Do not feed it to
        // GenerationPlan's aspect-ratio distance calculation.
        ratios=ratios.Where(r=>!String.Equals(r,"auto",StringComparison.OrdinalIgnoreCase)).ToArray();
        bool supports=ratios.Length>0 && sizes.Length>0;
        return new FlowithModelInfo {id=Json.Str(m,"id"),title=Json.Str(m,"title"),supportedAspectRatios=ratios,supportedImageSizes=sizes,sizesByAspect=byAspect,supportsSizing=supports,
            maxReferenceImages=Number(m,"maxReferenceImages"),estimatedCredits=Credits(m,"estimatedCredits"),supportsImageInput=Boolean(m,"supportsImageInput")};
    }

    public static FlowithPreflightResult Preflight(string prompt, string model, string ratio, string size, int count, IEnumerable<string> references, string canvas=null) {
        if (count < 1 || count > 4) throw new Exception("Flowith 生成数量请选择 1–4 张。");
        var args = ImageArgs(prompt,model,ratio,size,count,references,canvas);args.Add("--dry-run");
        var data = ParseObject(Run(args, 60000));
        int jobs = data.ContainsKey("jobs") ? Convert.ToInt32(data["jobs"]) : -1;
        decimal? credits = Credits(data,"estimatedCredits");
        if (jobs != count) throw new Exception("Flowith 预检数量与任务数量不一致，已阻止提交。");
        if (!data.ContainsKey("model") || !String.Equals(Convert.ToString(data["model"]).Split(',')[0].Trim(), model, StringComparison.Ordinal)) throw new Exception("Flowith 预检模型与所选模型不一致，已阻止提交。");
        return new FlowithPreflightResult { jobs = jobs, estimatedCredits = credits, model = model };
    }
    public static void VerifyUnlimited(string model,int count,string accountId){
        if(string.IsNullOrWhiteSpace(accountId))throw new Exception("Flowith 账号尚未绑定，未上传图片或提交任务。");
        var args=new List<string>{"unlimited-precheck","--model",model,"--channel",UnlimitedChannel,"--n",count.ToString(),"--user-id",accountId,"--json","--quiet"};
        var result=ParseObject(Run(args,30000));
        if(Json.Bool(result,"eligible")!=true || Json.Str(result,"precheck")!="passed" || Json.Str(result,"channel")!=UnlimitedChannel || Json.Str(result,"model")!=model || Convert.ToInt32(result["count"])!=count)
            throw new Exception("Flowith 无限权益预检与请求参数不一致，已在上传前停止。");
    }
    // The outer batch is multiple independent n=1 requests, including skills.
    // A stale/free entitlement failure is not permission to switch to credits.
    internal static void VerifyIndependentUnlimited(string model,int count,string accountId){
        if(count<1 || count>4)throw new Exception("Flowith 生成数量请选择 1–4 张。");
        VerifyUnlimited(model,1,accountId);
    }
    internal static bool UseCredits(string model,int count,string accountId,bool freeEnabled){
        if(count<1 || count>4)throw new Exception("Flowith 生成数量请选择 1–4 张。");
        if(!freeEnabled)return true;
        try{
            VerifyIndependentUnlimited(model,count,accountId);
            return false;
        }catch(FlowithOperationException ex){
            // Prefer unlimited free channel when the current account is eligible;
            // automatically fall back to normal paid credits when not eligible.
            if(ex.Code=="UNLIMITED_NOT_ELIGIBLE")return true;
            throw;
        }
    }
    internal static bool PreflightIndependentBatch(IEnumerable<string> prompts,string model,string ratio,string size,int count,IEnumerable<string> references,string accountId,bool freeEnabled,CancellationToken token){
        token.ThrowIfCancellationRequested();
        bool paid=UseCredits(model,count,accountId,freeEnabled);
        foreach(string prompt in prompts.Distinct()){
            token.ThrowIfCancellationRequested();
            var preview=Preflight(prompt,model,ratio,size,1,references);
            if(paid)EnforceCostProtection(preview,true);
        }
        token.ThrowIfCancellationRequested();return paid;
    }
    internal static void ValidatePaidSubmission(IList<string> args){
        if(args.Count==0 || args[0]!="image" || args.Contains("--dry-run"))return;
        int budgetIndex=args.IndexOf("--credit-budget");
        if(args.Contains("--unlimited")){if(budgetIndex>=0)throw new Exception("Flowith 免费与积分模式不能混用。");return;}
        decimal budget;
        if(budgetIndex<0 || budgetIndex+1>=args.Count || !decimal.TryParse(args[budgetIndex+1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out budget) || budget<=0)
            throw new Exception("Flowith 积分请求缺少已授权费用上限，未提交。");
        var previewArgs=args.Where((a,i)=>a!="--credit-budget" && i!=budgetIndex+1 && a!="--no-wait").ToList();previewArgs.Add("--dry-run");
        var data=ParseObject(Run(previewArgs,60000));decimal? cost=Credits(data,"estimatedCredits");
        if(!cost.HasValue || cost.Value<=0 || cost.Value>budget)throw new Exception("Flowith 实时费用未知或超过已授权上限，已停止，未提交。");
    }
    internal static List<string> ImageArgs(string prompt,string model,string ratio,string size,int count,IEnumerable<string> refs,string canvas){
        var args=new List<string>{"image",prompt??"","--model",model??"","--ratio",ratio??"1:1","--size",size??"2k","--n",count.ToString(),"--json","--quiet"};
        if(!string.IsNullOrEmpty(canvas))args.AddRange(new[]{"--canvas",canvas});
        foreach(string reference in refs??Enumerable.Empty<string>())args.AddRange(new[]{"--ref",reference});return args;
    }
    internal static decimal? Credits(Dictionary<string,object> value,string key){
        object raw;decimal result;
        if(!value.TryGetValue(key,out raw)||raw==null||raw is bool)return null;
        return decimal.TryParse(Convert.ToString(raw,System.Globalization.CultureInfo.InvariantCulture),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out result)&&result>=0?(decimal?)result:null;
    }

    public static void EnforceCostProtection(FlowithPreflightResult result, bool allowCredits) {
        if (result == null || !result.estimatedCredits.HasValue) throw new Exception("Flowith 未提供可信的费用估算；已阻止上传参考图和提交任务。");
        if(result.estimatedCredits.Value<0)throw new Exception("Flowith 费用估算无效，已阻止提交。");
        // d59d24a rounds the sum before emitting JSON. A reported zero therefore
        // cannot prove a free plan: even a positive fractional estimate can become 0.
        if(result.estimatedCredits.Value==0)throw new Exception("Flowith 预检返回 0 credits，但官方工具会先四舍五入费用；这不能证明无限模式或免费权益。已在上传前阻止任务。需要确认账号权益或使用已证实免费的模型后再试。");
        if (result.estimatedCredits.Value > 0 && !allowCredits) throw new Exception("Flowith 此请求预估需要 " + result.estimatedCredits.Value + " 积分；当前为免费模式，未提交。需要付费时请在模型菜单明确选择积分模式。");
    }

    static string[] Strings(Dictionary<string,object> value,string key) { return Json.Array(value,key).Select(Convert.ToString).ToArray(); }
    static int? Number(Dictionary<string,object> value,string key) { int n;return value.ContainsKey(key) && int.TryParse(Convert.ToString(value[key]),out n)?(int?)n:null; }
    static bool? Boolean(Dictionary<string,object> value,string key) { bool b;return value.ContainsKey(key) && bool.TryParse(Convert.ToString(value[key]),out b)?(bool?)b:null; }
}
}
