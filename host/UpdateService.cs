using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
// This client owns no Photoshop, image-provider or account credentials. Only a
// verified, completely downloaded archive becomes an installable staged update.
public sealed class UpdateService : IDisposable {
    const long MaximumPackage=512L*1024*1024;
    readonly object gate=new object();
    readonly string application,updates,settingsFile,readyFile,currentVersion,publicKeyXml;
    readonly bool repositoryLocked;
    readonly HttpClient http;
    readonly Func<DateTime> clock;
    readonly Task restore;
    CancellationTokenSource cancellation=new CancellationTokenSource();
    Task operation;
    bool checking;
    internal TimeSpan OperationTimeout=TimeSpan.FromMinutes(10);
    int generation,operationGeneration=-1;
    bool autoCheck=true,autoDownload=true,disposed;
    string repository="",sourceId=Guid.NewGuid().ToString("N"),state="idle",status="尚未检查更新",latestVersion="",notes="",error="",startupFailureId="",acknowledgedFailureId="";
    int progress;
    DateTime lastCheck=DateTime.MinValue;
    Candidate candidate;
    Stage ready;
    sealed class Candidate {internal string Repository;internal int Generation;internal UpdateManifest Manifest;internal byte[] Json,Signature;}
    sealed class Stage {internal string Folder,Repository;internal UpdateManifest Manifest;}
    public event Action Changed;
    public UpdateService(string appFolder,string profile,string version):this(appFolder,profile,version,CreateHandler(),()=>DateTime.UtcNow){}
    internal UpdateService(string appFolder,string profile,string version,HttpMessageHandler handler,Func<DateTime> utcNow){
        application=Path.GetFullPath(appFolder);updates=Path.Combine(Path.GetFullPath(profile),"updates");settingsFile=Path.Combine(updates,"settings.json");readyFile=Path.Combine(updates,"ready.json");currentVersion=version;clock=utcNow??(()=>DateTime.UtcNow);
        UpdatePackage.CompareVersions(version,version);
        var channel=Read(Path.Combine(application,"updates","channel.json"));publicKeyXml=Get(channel,"publicKeyXml");
        repositoryLocked=Boolean(channel,"repositoryLocked",false);
        var saved=Read(settingsFile);try{repository=NormalizeRepository(!repositoryLocked&&saved.ContainsKey("repository")?Get(saved,"repository"):Get(channel,"repository",Get(channel,"repositoryUrl")));}catch(ArgumentException ex){repository="";error=ex.Message;}
        autoCheck=Boolean(saved,"autoCheck",true);autoDownload=Boolean(saved,"autoDownload",true);sourceId=Get(saved,"sourceId",sourceId);
        acknowledgedFailureId=Get(saved,"acknowledgedFailureId");
        DateTime parsed;if(DateTime.TryParse(Get(saved,"lastCheckUtc"),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out parsed))lastCheck=parsed.ToUniversalTime();
        if(repository.Length==0){state="unconfigured";status=error.Length==0?"请先配置 GitHub 更新仓库":"更新源配置无效，请重新配置";}
        http=new HttpClient(handler,true){Timeout=TimeSpan.FromMinutes(10),MaxResponseContentBufferSize=2*1024*1024};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RECAST/"+version);http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        http.DefaultRequestHeaders.CacheControl=new CacheControlHeaderValue{NoCache=true,NoStore=true};
        restore=Task.Run(()=>{RestoreReady();RestoreLastResult();});
    }
    static HttpMessageHandler CreateHandler(){ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;return new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate};}
    static Dictionary<string,object> Read(string path){try{var value=UpdateJson.Deserialize<Dictionary<string,object>>(File.ReadAllText(path,Encoding.UTF8));return value==null?new Dictionary<string,object>():new Dictionary<string,object>(value,StringComparer.OrdinalIgnoreCase);}catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}return new Dictionary<string,object>();}
    static string Get(IDictionary<string,object> value,string key,string fallback=""){object item;return value!=null&&value.TryGetValue(key,out item)&&item!=null?Convert.ToString(item,CultureInfo.InvariantCulture):fallback;}
    static bool Boolean(IDictionary<string,object> value,string key,bool fallback){object item;return value.TryGetValue(key,out item)&&item is bool?(bool)item:fallback;}
    static IEnumerable<Dictionary<string,object>> Objects(IDictionary<string,object> value,string key){object raw;var list=value.TryGetValue(key,out raw)?raw as IEnumerable:null;return list==null?Enumerable.Empty<Dictionary<string,object>>():list.Cast<object>().OfType<Dictionary<string,object>>();}
    static string NormalizeRepository(string value){
        value=(value??"").Trim().TrimEnd('/');if(value.Length==0)return "";
        if(value.StartsWith("https://github.com/",StringComparison.OrdinalIgnoreCase))value=value.Substring(19);
        if(value.EndsWith(".git",StringComparison.OrdinalIgnoreCase))value=value.Substring(0,value.Length-4);
        if(!Regex.IsMatch(value,@"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/[A-Za-z0-9][A-Za-z0-9_.-]{0,99}\z")||value.EndsWith("/.",StringComparison.Ordinal)||value.EndsWith("/..",StringComparison.Ordinal))throw new ArgumentException("更新仓库请填写 owner/repo 或对应的 GitHub HTTPS 地址。");
        return value;
    }
    static void AtomicText(string file,string text){UpdatePackage.RejectReparsePoints(file);Directory.CreateDirectory(Path.GetDirectoryName(file));string temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllText(temporary,text,new UTF8Encoding(false));if(File.Exists(file))File.Replace(temporary,file,null);else File.Move(temporary,file);}finally{if(File.Exists(temporary))File.Delete(temporary);}}
    void SaveSettings(){AtomicText(settingsFile,UpdateJson.Serialize(new{repository=repository,autoCheck=autoCheck,autoDownload=autoDownload,lastCheckUtc=lastCheck==DateTime.MinValue?"":lastCheck.ToString("o",CultureInfo.InvariantCulture),sourceId=sourceId,acknowledgedFailureId=acknowledgedFailureId}));}
    void Notify(){Action changed;lock(gate){if(disposed)return;changed=Changed;}if(changed!=null)changed();}
    bool Current(int own){lock(gate)return !disposed&&own==generation;}
    void Change(int own,Action action){lock(gate){if(disposed||own!=generation)return;action();}Notify();}
    public string Repository {get{lock(gate)return repository;}}
    public string PublicKeyXml {get{return publicKeyXml;}}
    public string StagedZipPath {get{lock(gate)return ready==null?"":Path.Combine(ready.Folder,"RECAST-update.zip");}}
    public string StagedManifestPath {get{lock(gate)return ready==null?"":Path.Combine(ready.Folder,"RECAST-update.json");}}
    public string StagedSignaturePath {get{lock(gate)return ready==null?"":Path.Combine(ready.Folder,"RECAST-update.json.sig");}}
    public bool RequiresPhotoshopExit {get{lock(gate){if(ready==null)return false;try{
        string native=Path.Combine(application,"RECAST.8li"),panel=Path.Combine(application,"properties","native.html");
        return !File.Exists(native)||!File.Exists(panel)||!UpdatePackage.HashEquals(UpdatePackage.FileHash(native),ready.Manifest.NativeSha256);
    }catch(IOException){}catch(UnauthorizedAccessException){}return true;}}}
    public bool CanRollback {get{
        try{var pointer=Read(Path.Combine(updates,"last-install.json"));string backup=Get(pointer,"backupFolder"),target=Get(pointer,"target");if(backup.Length==0||!SamePath(target,application))return false;string root=Path.Combine(updates,"backups");backup=Path.GetFullPath(backup);Guid id;if(!SamePath(Path.GetDirectoryName(backup),root)||!Guid.TryParseExact(Path.GetFileName(backup),"N",out id)||!Directory.Exists(backup)||Redirected(root,backup))return false;var record=Read(Path.Combine(backup,"transaction.json"));return Get(record,"schema")=="1"&&SamePath(Get(record,"target"),application)&&Get(record,"state")=="installed";}catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}return false;
    }}
    public object View(){lock(gate)return new{currentVersion=currentVersion,repository=repository,autoCheck=autoCheck,autoDownload=autoDownload,status=status,state=state,latestVersion=latestVersion,stagedVersion=ready==null?"":ready.Manifest.Version,notes=notes,progress=progress,readyToInstall=ready!=null,canRollback=CanRollback,error=error,requiresPhotoshopExit=RequiresPhotoshopExit};}
    public object Configure(string repo,bool check,bool download){
        repo=repositoryLocked?repository:NormalizeRepository(repo);
        lock(gate){if(disposed)throw new ObjectDisposedException("UpdateService");string oldRepository=repository,oldSource=sourceId;bool oldCheck=autoCheck,oldDownload=autoDownload;DateTime oldLast=lastCheck;bool changed=!string.Equals(repo,repository,StringComparison.OrdinalIgnoreCase);
            repository=repo;autoCheck=check;autoDownload=download;if(changed){sourceId=Guid.NewGuid().ToString("N");lastCheck=DateTime.MinValue;}
            try{SaveSettings();}catch{repository=oldRepository;sourceId=oldSource;autoCheck=oldCheck;autoDownload=oldDownload;lastCheck=oldLast;throw;}
            if(changed){generation++;cancellation.Cancel();cancellation.Dispose();cancellation=new CancellationTokenSource();operation=null;candidate=null;ready=null;latestVersion="";notes="";progress=0;if(startupFailureId.Length==0){error="";state=repo.Length==0?"unconfigured":"idle";status=repo.Length==0?"请先配置 GitHub 更新仓库":"更新仓库已保存";}}
        }Notify();return View();
    }
    public Task Check(bool manual=true){
        lock(gate){if(disposed)return Task.FromResult(false);if(operation!=null)return operation;if(!manual&&(!autoCheck||repository.Length==0))return Task.FromResult(false);int own=generation;CancellationToken token=cancellation.Token;operationGeneration=own;checking=true;operation=Run(value=>CheckCore(manual,own,value),own,token);return operation;}
    }
    public Task Download(){lock(gate){if(disposed)return Task.FromResult(false);if(operation!=null)return checking?AfterCheck(operation,generation):operation;int own=generation;CancellationToken token=cancellation.Token;operationGeneration=own;checking=false;operation=Run(value=>DownloadCore(own,value),own,token);return operation;}}
    async Task AfterCheck(Task checking,int own){await checking.ConfigureAwait(false);if(Current(own))await Download().ConfigureAwait(false);}
    async Task Run(Func<CancellationToken,Task> action,int own,CancellationToken token){await Task.Yield();using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)){deadline.CancelAfter(OperationTimeout);try{await restore.ConfigureAwait(false);if(Current(own))await action(deadline.Token).ConfigureAwait(false);}catch(OperationCanceledException){if(!token.IsCancellationRequested)Failure(own,"更新请求超时，请稍后重试。");}catch(Exception ex){Failure(own,ex.Message);}finally{lock(gate){if(operationGeneration==own)operation=null;}}}}
    void Failure(int own,string message){Change(own,()=>{error=message;state=ready==null?"error":"ready";status=ready==null?"更新未完成："+message:"已下载的更新仍保留；本次检查或下载失败";});}
    void AcknowledgeStartupFailure(int own){lock(gate){if(disposed||own!=generation||startupFailureId.Length==0)return;string previous=acknowledgedFailureId;acknowledgedFailureId=startupFailureId;try{SaveSettings();}catch{acknowledgedFailureId=previous;throw;}startupFailureId="";error="";state=ready!=null?"ready":repository.Length==0?"unconfigured":"idle";status=ready!=null?"已验证的更新已下载，等待安装":repository.Length==0?"请先配置 GitHub 更新仓库":"尚未检查更新";}Notify();}
    async Task CheckCore(bool manual,int own,CancellationToken token){
        if(manual)AcknowledgeStartupFailure(own);
        string source;lock(gate){if(!manual&&startupFailureId.Length>0)return;source=repository;if(source.Length==0){state="unconfigured";status="请先配置 GitHub 更新仓库";return;}DateTime now=clock().ToUniversalTime();if(!manual&&now>=lastCheck&&now-lastCheck<TimeSpan.FromHours(6))return;lastCheck=now;SaveSettings();}
        if(string.IsNullOrWhiteSpace(publicKeyXml))throw new Exception("更新渠道尚未配置签名公钥。");
        Change(own,()=>{state="checking";status="正在后台检查更新…";error="";progress=0;});
        byte[] releaseBytes=await Bytes(new Uri("https://api.github.com/repos/"+source+"/releases/latest"),2*1024*1024,false,token).ConfigureAwait(false);
        var release=UpdateJson.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(releaseBytes));if(Boolean(release,"draft",false)||Boolean(release,"prerelease",false))throw new Exception("更新渠道未提供正式版本。");
        string tag=Get(release,"tag_name"),version=tag.StartsWith("v",StringComparison.OrdinalIgnoreCase)?tag.Substring(1):tag;
        if(UpdatePackage.CompareVersions(version,currentVersion)<=0){Change(own,()=>{candidate=null;latestVersion=version;state=ready==null?"latest":"ready";status=ready==null?"当前已是最新版本":"已验证的更新已下载，等待安装";notes=Limit(Get(release,"body"),32768);});return;}
        var assets=Objects(release,"assets").ToArray();string manifestUrl=Asset(assets,"RECAST-update.json",source),signatureUrl=Asset(assets,"RECAST-update.json.sig",source);
        byte[] json=await Bytes(new Uri(manifestUrl),1024*1024,true,token).ConfigureAwait(false),signature=await Bytes(new Uri(signatureUrl),16384,true,token).ConfigureAwait(false);
        var manifest=UpdatePackage.VerifyManifest(json,signature,publicKeyXml);UpdatePackage.ValidateReleaseUrl(manifest.PackageUrl,"https://github.com/"+source);
        if(UpdatePackage.CompareVersions(manifest.Version,version)!=0||manifest.Size<=0||manifest.Size>MaximumPackage)throw new Exception("更新清单与发布版本或大小不一致。");
        if(!assets.Any(asset=>Get(asset,"browser_download_url")==manifest.PackageUrl))throw new Exception("更新包不是此版本发布的附件。");
        var next=new Candidate{Repository=source,Generation=own,Manifest=manifest,Json=json,Signature=signature};bool download=false;
        Change(own,()=>{candidate=next;latestVersion=manifest.Version;notes=Limit(string.IsNullOrEmpty(manifest.Notes)?Get(release,"body"):manifest.Notes,32768);error="";bool cached=ready!=null&&ready.Manifest.Sha256==manifest.Sha256&&ready.Manifest.Version==manifest.Version;state=cached?"ready":"available";status=cached?"已验证的更新已下载，等待安装":"发现新版本 "+manifest.Version;progress=cached?100:0;download=autoDownload&&!cached;});
        if(download)await DownloadCore(own,token).ConfigureAwait(false);
    }
    static string Limit(string text,int size){return text.Length<=size?text:text.Substring(0,size);}
    static string Asset(IEnumerable<Dictionary<string,object>> assets,string name,string source){var matches=assets.Where(asset=>Get(asset,"name")==name).ToArray();if(matches.Length!=1)throw new Exception("版本缺少唯一的更新清单或签名附件。");string url=Get(matches[0],"browser_download_url");UpdatePackage.ValidateReleaseUrl(url,"https://github.com/"+source);return url;}
    async Task DownloadCore(int own,CancellationToken token){
        AcknowledgeStartupFailure(own);
        Candidate next;lock(gate){next=candidate;if(next==null&&ready!=null)return;if(next==null||next.Generation!=own)throw new Exception("请先检查并验证新版本。");if(ready!=null&&ready.Manifest.Sha256==next.Manifest.Sha256&&ready.Manifest.Version==next.Manifest.Version)return;}
        string root=Path.Combine(updates,"staged"),working=Path.Combine(root,".download-"+Guid.NewGuid().ToString("N")),committed="";bool published=false;UpdatePackage.RejectReparsePoints(root);Directory.CreateDirectory(working);
        try{
            Change(own,()=>{state="downloading";status="正在后台下载更新…";progress=0;error="";});
            string zip=Path.Combine(working,"RECAST-update.zip");await DownloadFile(new Uri(next.Manifest.PackageUrl),zip,next.Manifest.Size,own,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();UpdatePackage.ValidateArchive(zip,next.Manifest);
            File.WriteAllBytes(Path.Combine(working,"RECAST-update.json"),next.Json);File.WriteAllBytes(Path.Combine(working,"RECAST-update.json.sig"),next.Signature);
            token.ThrowIfCancellationRequested();if(!Current(own))return;
            committed=Path.Combine(root,next.Manifest.Version+"-"+Guid.NewGuid().ToString("N"));Directory.Move(working,committed);
            lock(gate){if(disposed||own!=generation)return;AtomicText(readyFile,UpdateJson.Serialize(new{repository=repository,sourceId=sourceId,folder=committed}));ready=new Stage{Folder=committed,Repository=repository,Manifest=next.Manifest};published=true;state="ready";status="更新已下载并验证，等待安装";progress=100;error="";}Notify();
        }finally{CleanupStage(working);if(!published&&committed.Length>0)CleanupStage(committed);}
    }
    static void CleanupStage(string folder){if(Directory.Exists(folder))try{UpdatePackage.RejectReparsePoints(folder);Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    async Task DownloadFile(Uri uri,string file,long expected,int own,CancellationToken token){
        using(var response=await Response(uri,true,token).ConfigureAwait(false)){
            long? content=response.Content.Headers.ContentLength;if(content.HasValue&&content.Value!=expected)throw new Exception("更新包的下载大小与签名清单不一致。");
            using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true)){
                byte[] buffer=new byte[81920];long received=0;int count,last=-1;
                while((count=await input.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0){received+=count;if(received>expected||received>MaximumPackage)throw new Exception("更新包超过签名清单允许的大小。");await output.WriteAsync(buffer,0,count,token).ConfigureAwait(false);int value=(int)(received*99/expected);if(value!=last){last=value;Change(own,()=>{progress=value;});}}
                if(received!=expected)throw new Exception("更新包未完整下载，请重试。");await output.FlushAsync(token).ConfigureAwait(false);
            }
        }
    }
    async Task<byte[]> Bytes(Uri uri,int maximum,bool redirects,CancellationToken token){using(var response=await Response(uri,redirects,token).ConfigureAwait(false)){
        if(response.Content.Headers.ContentLength>maximum)throw new Exception("更新响应超过允许的大小。");using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))using(var output=new MemoryStream()){byte[] buffer=new byte[16384];int count;while((count=await input.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))>0){if(output.Length+count>maximum)throw new Exception("更新响应超过允许的大小。");output.Write(buffer,0,count);}return output.ToArray();}
    }}
    async Task<HttpResponseMessage> Response(Uri uri,bool redirects,CancellationToken token){
        for(int attempt=0;attempt<6;attempt++){
            using(var request=new HttpRequestMessage(HttpMethod.Get,uri)){
                var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);int code=(int)response.StatusCode;
                if(code>=300&&code<400){Uri location=response.Headers.Location;response.Dispose();if(!redirects||location==null||attempt==5)throw new Exception("更新渠道返回了不允许的重定向。");uri=location.IsAbsoluteUri?location:new Uri(uri,location);if(uri.Scheme!="https"||uri.Port!=443||!string.IsNullOrEmpty(uri.UserInfo)||!(uri.Host=="github.com"||uri.Host=="release-assets.githubusercontent.com"||uri.Host=="objects.githubusercontent.com"||uri.Host=="github-releases.githubusercontent.com"))throw new Exception("更新下载被重定向到不受信任的地址。");continue;}
                if(!response.IsSuccessStatusCode){response.Dispose();throw new Exception("GitHub 更新请求失败（HTTP "+code+"）。");}return response;
            }
        }throw new Exception("更新渠道重定向过多。");
    }
    static bool SamePath(string left,string right){return left.Length>0&&string.Equals(Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar),Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase);}
    static bool Inside(string root,string child){return Path.GetFullPath(child).StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);}
    static bool Redirected(string root,string child){for(string path=Path.GetFullPath(child);Inside(root,path)||SamePath(path,root);path=Path.GetDirectoryName(path)){if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return true;if(SamePath(path,root))break;}return false;}
    void RestoreReady(){
        int own;string source,identity;lock(gate){own=generation;source=repository;identity=sourceId;}if(source.Length==0||string.IsNullOrWhiteSpace(publicKeyXml))return;
        try{
            var saved=Read(readyFile);string folder=Get(saved,"folder");if(Get(saved,"sourceId")!=identity||!string.Equals(Get(saved,"repository"),source,StringComparison.OrdinalIgnoreCase)||folder.Length==0)return;
            string root=Path.Combine(updates,"staged");folder=Path.GetFullPath(folder);if(!Inside(root,folder)||Redirected(root,folder))return;
            var manifest=UpdatePackage.VerifyManifest(File.ReadAllBytes(Path.Combine(folder,"RECAST-update.json")),File.ReadAllBytes(Path.Combine(folder,"RECAST-update.json.sig")),publicKeyXml);UpdatePackage.ValidateReleaseUrl(manifest.PackageUrl,"https://github.com/"+source);if(UpdatePackage.CompareVersions(manifest.Version,currentVersion)<=0)return;UpdatePackage.ValidateArchive(Path.Combine(folder,"RECAST-update.zip"),manifest);
            Change(own,()=>{ready=new Stage{Folder=folder,Repository=source,Manifest=manifest};latestVersion=manifest.Version;notes=Limit(manifest.Notes??"",32768);state="ready";status="已验证的更新已下载，等待安装";progress=100;});
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}catch(CryptographicException){}catch(Exception){/* Invalid cache is never offered for installation. */}
    }
    void RestoreLastResult(){
        int own;lock(gate)own=generation;
        try{
            string file=Path.Combine(updates,"last-result.json");UpdatePackage.RejectReparsePoints(file);byte[] bytes;
            using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(input.Length<=0||input.Length>65536)return;bytes=new byte[(int)input.Length];int offset=0,count;
                while(offset<bytes.Length&&(count=input.Read(bytes,offset,bytes.Length-offset))>0)offset+=count;if(offset!=bytes.Length)return;
            }
            var saved=UpdateJson.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(bytes));if(saved==null)return;
            object ok;Guid id;DateTime when;string operationId=Get(saved,"operationId");
            if(!saved.TryGetValue("ok",out ok)||!(ok is bool)||(bool)ok||!SamePath(Get(saved,"target"),application)||!Guid.TryParseExact(operationId,"N",out id)||!DateTime.TryParse(Get(saved,"updatedUtc"),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out when))return;
            string message=Limit(Get(saved,"error").Trim(),8192);if(message.Length==0)message="上次插件安装或回退失败，请重新检查更新。";
            Change(own,()=>{if(operationId==acknowledgedFailureId)return;startupFailureId=operationId;state="error";error=message;status="上次插件安装或回退失败："+message;});
        }catch(Exception){/* A missing, malformed or inaccessible helper report cannot prevent host startup. */}
    }
    public void Dispose(){lock(gate){if(disposed)return;disposed=true;generation++;cancellation.Cancel();Changed=null;}http.Dispose();cancellation.Dispose();}
}
}
