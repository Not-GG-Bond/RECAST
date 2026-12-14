using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
// Standalone, current-user account broker. Never starts Photoshop/WebView/DesignFlow.
// The default listener is loopback only. Remote use requires an authenticated private
// tunnel or HTTPS; no LAN listener, router/firewall change or public proxy is created.
public static class FlowithAccountService {
    internal static bool Direct;
    static readonly string Profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RECAST");
    static string Key { get {return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(Profile,"flowith-service-key.bin")),null,DataProtectionScope.CurrentUser));} }
    internal static bool TryRemote(IList<string> args,int timeout,CancellationToken token,out string output){
        output=null;string file=Path.Combine(Profile,"flowith-service-client.json");
        if(Direct || !File.Exists(file))return false;
        var config=Json.Object(File.ReadAllText(file));var url=new Uri(FlowithServiceCredentials.ValidateEndpoint(Json.Str(config,"endpoint")));
        if(url.Scheme!="https" && !(url.Scheme=="http" && url.IsLoopback))throw new Exception("Flowith 账号服务只能通过本机连接或 HTTPS 访问。");
        var values=args.ToList();var refs=new List<string>();string outDir=null;
        for(int i=0;i<values.Count-1;i++){
            if(values[i]=="--ref"){refs.Add(ApiClient.DataUrl(File.ReadAllBytes(values[i+1])));values[++i]="@reference:"+(refs.Count-1);}
            else if(values[i]=="--out"){outDir=values[i+1];values[++i]="@output";}
        }
        using(var client=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false})){
            client.Timeout=TimeSpan.FromMilliseconds(timeout+10000);
            var request=new HttpRequestMessage(HttpMethod.Post,new Uri(url,"/v1/command"));
            // Legacy master key is local-only; portable clients use their own
            // separately revocable credential imported on the receiving machine.
            bool configuredClient=Json.Str(config,"credentialFile").Length>0;
            if(!configuredClient&&!url.IsLoopback)throw new Exception("跨电脑连接需要独立客户端凭据，请先导入；不能复制本机服务密钥。");
            request.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",configuredClient?FlowithServiceCredentials.ClientKey(Profile,config):Key);
            request.Content=new StringContent(Json.Encode(new{args=values,references=refs}),Encoding.UTF8,"application/json");
            var response=client.SendAsync(request,token).GetAwaiter().GetResult();
            if(!response.IsSuccessStatusCode)throw new Exception("Flowith 账号服务不可用或授权失败；没有改用本地账号或付费通道。");
            var result=Json.Object(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            if(!Json.Bool(result,"ok"))throw new FlowithOperationException(Json.Str(result,"errorCode"),Json.Str(result,"error","Flowith 账号服务操作失败；未自动重试。"));
            output=Json.Str(result,"output");
            if(outDir!=null){
                var saved=Json.Object(output);Directory.CreateDirectory(outDir);int n=0;
                foreach(var image in Json.Array(saved,"saved").OfType<Dictionary<string,object>>()){
                    string data=Json.Str(image,"dataUrl");byte[] body=ApiClient.ReferenceBytes(data);
                    string target=Path.Combine(outDir,"service-result-"+(++n)+".png");
                    File.WriteAllBytes(target,body);image.Remove("dataUrl");image["file"]=target;
                }
                output=Json.Encode(saved);
            }
            return true;
        }
    }
    public static void Run(){
        Direct=true;
        using(var singleton=new Mutex(false,"Local\\RECASTFlowithService-"+Environment.UserName)){
            if(!singleton.WaitOne(0))return;
            var config=Json.Object(File.ReadAllText(Path.Combine(Profile,"flowith-service.json")));
            string account=Json.Str(config,"accountId"),key=Key;
            Guid id;if(!Guid.TryParse(account,out id)||key.Length<40)throw new Exception("账号服务尚未安全配置。");
            var listener=new TcpListener(IPAddress.Loopback,35869);listener.Start(8);
            File.WriteAllText(Path.Combine(Profile,"flowith-service-health.json"),Json.Encode(new{pid=System.Diagnostics.Process.GetCurrentProcess().Id,version=BuildInfo.Version,loopback=true,started=DateTime.UtcNow.ToString("o")}));
            while(true){var client=listener.AcceptTcpClient();Task.Run(()=>Handle(client,key,account));}
        }
    }
    static bool Equal(string a,string b){var x=Encoding.UTF8.GetBytes(a??"");var y=Encoding.UTF8.GetBytes(b??"");int d=x.Length^y.Length;for(int i=0;i<x.Length&&i<y.Length;i++)d|=x[i]^y[i];return d==0;}
    static async Task Handle(TcpClient client,string key,string account){using(client){
        var stream=client.GetStream();int code=200;object response;
        try{using(var timeout=new CancellationTokenSource(30000)){
            var header=new MemoryStream();byte[] one=new byte[1];int state=0;
            while(state!=4){int n=await stream.ReadAsync(one,0,1,timeout.Token);if(n==0)return;header.WriteByte(one[0]);if(header.Length>8192)throw new Exception("Invalid request");state=one[0]==(state%2==0?13:10)?state+1:one[0]==13?1:0;}
            var lines=Encoding.ASCII.GetString(header.ToArray()).Split(new[]{"\r\n"},StringSplitOptions.None);var h=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var line in lines.Skip(1)){int c=line.IndexOf(':');if(c>0){string name=line.Substring(0,c).Trim();if(h.ContainsKey(name))throw new Exception("Invalid request");h[name]=line.Substring(c+1).Trim();}}
            string authorization=h.ContainsKey("Authorization")?h["Authorization"]:"";
            bool authenticated=Equal(authorization,"Bearer "+key)||(authorization.StartsWith("Bearer ",StringComparison.Ordinal)&&FlowithServiceCredentials.Authorized(Profile,authorization.Substring(7)));
            if(lines[0]!="POST /v1/command HTTP/1.1"||!authenticated||h.ContainsKey("Origin")||h.ContainsKey("Transfer-Encoding")){code=403;throw new Exception("Access denied");}
            int length;if(!h.ContainsKey("Content-Length")||!int.TryParse(h["Content-Length"],out length)||length<2||length>96*1024*1024)throw new Exception("Invalid request");
            byte[] body=new byte[length];int offset=0;while(offset<length){int n=await stream.ReadAsync(body,offset,length-offset,timeout.Token);if(n==0)return;offset+=n;}
            var data=Json.Object(Encoding.UTF8.GetString(body));var args=Json.Array(data,"args").Select(Convert.ToString).ToList();
            response=await Task.Run(()=>Execute(args,Json.Array(data,"references").Select(Convert.ToString).ToArray(),account));
        }}catch(Exception ex){var known=ex as FlowithOperationException;response=new{ok=false,errorCode=known==null?"SERVICE_REQUEST_FAILED":known.Code,error=known==null?"Flowith 账号服务请求未完成或准入被拒；未转积分、未重提。请检查原任务或账号连接。":known.Message};}
        try{byte[] bytes=Encoding.UTF8.GetBytes(Json.Encode(response));byte[] head=Encoding.ASCII.GetBytes("HTTP/1.1 "+code+" OK\r\nContent-Type: application/json\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: "+bytes.Length+"\r\n\r\n");await stream.WriteAsync(head,0,head.Length);await stream.WriteAsync(bytes,0,bytes.Length);}catch(IOException){}
    }}
    // Whitelisted CLI operations only. Client paths never reach the server filesystem.
    internal static object Execute(List<string> args,string[] references,string account){
        if(args.Count==0||args.Count>100||args.Any(a=>a==null||a.Length>200000))throw new Exception("Invalid request");
        string op=args[0];if(!new[]{"whoami","models","credits","unlimited-precheck","image","look","save"}.Contains(op))throw new Exception("Unsupported operation");
        bool dry=args.Contains("--dry-run"),image=op=="image";
        int binding=args.IndexOf("--bound-account");
        if(binding>=0 && (binding+1>=args.Count||args[binding+1]!=account))throw new Exception("Account mismatch");
        if(binding<0)args.AddRange(new[]{"--bound-account",account});
        if(op=="unlimited-precheck" && Arg(args,"--user-id")!=account)throw new Exception("Account mismatch");
        if(image&&!dry&&(Arg(args,"--n")!="1"||!args.Contains("--no-wait")||(!args.Contains("--unlimited")&&!args.Contains("--credit-budget"))))throw new Exception("Explicit free or authorized-credit single requests only");
        var allowed=new[]{"--json","--quiet","--full","--canvas","--model","--channel","--n","--user-id","--ratio","--size","--ref","--dry-run","--bound-account","--unlimited","--credit-budget","--title","--group","--no-wait","--kind","--out"};
        if(args.Any(a=>a.StartsWith("--")&&!allowed.Contains(a)))throw new Exception("Unsupported flag");
        string dir=Path.Combine(Profile,"flowith-service-work",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try{
            var files=FlowithJobs.WriteReferences(dir,references);
            for(int i=0;i<args.Count-1;i++){
                if(args[i]=="--ref"){int n;if(!int.TryParse(args[i+1].Replace("@reference:",""),out n)||n<0||n>=files.Length)throw new Exception("Invalid reference");args[++i]=files[n];}
                else if(args[i]=="--out"){if(args[i+1]!="@output")throw new Exception("Invalid output");args[++i]=Path.Combine(dir,"output");Directory.CreateDirectory(args[i]);}
            }
            if(image&&!dry){
                string marker=Arg(args,"--title");Guid id;if(!marker.StartsWith("RECAST-",StringComparison.Ordinal)||!Guid.TryParseExact(marker.Substring("RECAST-".Length),"N",out id))throw new Exception("Invalid durable request id");
                string journal=Path.Combine(Profile,"flowith-service-requests");Directory.CreateDirectory(journal);
                // CreateNew: a timeout/replayed request cannot submit the same card twice.
                using(var f=new FileStream(Path.Combine(journal,id.ToString("N")+".json"),FileMode.CreateNew,FileAccess.Write,FileShare.Read)){
                    var bytes=Encoding.UTF8.GetBytes(Json.Encode(new{state="submitting",canvas=Arg(args,"--canvas"),marker=marker,created=DateTime.UtcNow.ToString("o")}));f.Write(bytes,0,bytes.Length);
                }
            }
            string result=FlowithCowork.Run(args,image&&!dry?180000:op=="save"?120000:60000);
            if(op=="save"){
                var data=Json.Object(result);var output=Path.Combine(dir,"output")+Path.DirectorySeparatorChar;
                foreach(var item in Json.Array(data,"saved").OfType<Dictionary<string,object>>()){
                    string file=Path.GetFullPath(Json.Str(item,"file"));if(!file.StartsWith(output,StringComparison.OrdinalIgnoreCase))throw new Exception("Invalid saved path");
                    item.Remove("file");item["dataUrl"]=ApiClient.DataUrl(File.ReadAllBytes(file));
                }result=Json.Encode(data);
            }
            return new{ok=true,output=result};
        }finally{try{Directory.Delete(dir,true);}catch(IOException){}}
    }
    static string Arg(List<string> a,string key){int n=a.IndexOf(key);return n>=0&&n+1<a.Count?a[n+1]:"";}
}
}
