using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

// All HTTP is an in-memory handler. No Photoshop, GitHub, image API, credentials
// or user profile is accessed by this executable.
class UpdateServiceTests {
    static int passed;
    static string root;
    static readonly DateTime Epoch=new DateTime(2026,10,28,0,0,0,DateTimeKind.Utc);
    static void Check(bool value,string name){if(!value)throw new Exception(name);passed++;Console.WriteLine("PASS: "+name);}
    static Dictionary<string,object> View(UpdateService service){return UpdateJson.Deserialize<Dictionary<string,object>>(UpdateJson.Serialize(service.View()));}
    static string Text(Dictionary<string,object> value,string key){object item;return value.TryGetValue(key,out item)?Convert.ToString(item):"";}
    static bool Flag(Dictionary<string,object> value,string key){object item;return value.TryGetValue(key,out item)&&item is bool&&(bool)item;}
    static int Number(Dictionary<string,object> value,string key){return Convert.ToInt32(value[key]);}
    static async Task Restored(UpdateService service){await ((Task)typeof(UpdateService).GetField("restore",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(service));}
    static string Sha(byte[] bytes){using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
    static byte[] Utf(string value){return Encoding.UTF8.GetBytes(value);}
    static HttpResponseMessage Response(byte[] bytes){return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)};}
    static HttpResponseMessage Redirect(string location){var result=new HttpResponseMessage(HttpStatusCode.Redirect);result.Headers.Location=new Uri(location);return result;}
    static void WriteResult(Scenario fixture,string operationId=null,string error="fixture replacement was rolled back",bool ok=false,string target=null){Directory.CreateDirectory(Path.Combine(fixture.Profile,"updates"));File.WriteAllText(Path.Combine(fixture.Profile,"updates","last-result.json"),UpdateJson.Serialize(new{ok=ok,operationId=operationId??Guid.NewGuid().ToString("N"),target=target??fixture.App,error=error,hostStarted=true,updatedUtc=Epoch.ToString("o")}));}
    static async Task Wait(Func<bool> condition,string name){for(int i=0;i<300;i++){if(condition())return;await Task.Delay(10);}throw new Exception("Timed out: "+name);}
    sealed class Mock:HttpMessageHandler {
        internal readonly List<string> Calls=new List<string>();internal bool HasCredentials;
        internal Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> Reply;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){lock(Calls){Calls.Add(request.RequestUri.AbsoluteUri);HasCredentials|=request.Headers.Authorization!=null||request.Headers.Contains("x-api-key")||request.Headers.Contains("Cookie");}return Reply(request,token);}
        internal int Count(string ending){lock(Calls)return Calls.Count(x=>x.EndsWith(ending,StringComparison.Ordinal));}
    }
    sealed class Chunks:Stream {
        readonly byte[] bytes;readonly int maximum;readonly bool stall;int position;
        internal Chunks(byte[] bytes,int maximum=4096,bool stall=false){this.bytes=bytes;this.maximum=maximum;this.stall=stall;}
        public override bool CanRead{get{return true;}}public override bool CanWrite{get{return false;}}public override bool CanSeek{get{return false;}}public override long Length{get{throw new NotSupportedException();}}public override long Position{get{return position;}set{throw new NotSupportedException();}}
        public override int Read(byte[] buffer,int offset,int count){int actual=Math.Min(maximum,Math.Min(count,bytes.Length-position));Buffer.BlockCopy(bytes,position,buffer,offset,actual);position+=actual;return actual;}
        public override async Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token){if(stall&&position>0)await Task.Delay(Timeout.Infinite,token);await Task.Delay(1,token);return Read(buffer,offset,count);}
        public override void Flush(){}public override long Seek(long offset,SeekOrigin origin){throw new NotSupportedException();}public override void SetLength(long value){throw new NotSupportedException();}public override void Write(byte[] buffer,int offset,int count){throw new NotSupportedException();}
    }
    sealed class Scenario:IDisposable {
        internal readonly string App,Profile;internal readonly RSACryptoServiceProvider Key=new RSACryptoServiceProvider(2048);
        internal readonly Mock Http=new Mock();internal string Repository="example/ai-fill",Version="0.3.60",Tag="v0.3.60",PackageUrl="https://github.com/example/ai-fill/releases/download/v0.3.60/AI-Fill.zip";
        internal byte[] Zip,Manifest,Signature;internal DateTime Now=Epoch;internal bool BlockPackage;internal TaskCompletionSource<bool> PackageStarted=new TaskCompletionSource<bool>();internal TaskCompletionSource<bool> ReleasePackage=new TaskCompletionSource<bool>();
        internal Scenario(string name,bool configured=true){string folder=Path.Combine(root,name);App=Path.Combine(folder,"app");Profile=Path.Combine(folder,"profile");Directory.CreateDirectory(Path.Combine(App,"updates"));Key.PersistKeyInCsp=false;
            File.WriteAllText(Path.Combine(App,"updates","channel.json"),UpdateJson.Serialize(new{repository=configured?Repository:"",publicKeyXml=Key.ToXmlString(false)}));Build();Http.Reply=Reply;
        }
        internal void Build(string extra=null,long? announcedSize=null,string announcedHash=null){
            var payload=new byte[200000];new Random(42).NextBytes(payload);
            var files=new Dictionary<string,byte[]>{{"PSAIFill.exe",payload},{"AI Fill.8li",Utf("unchanged-native")},{"AI-Fill-Properties.ccx",Utf("unchanged-panel")},{"web/index.html",Utf("<p>updated</p>")}};
            using(var memory=new MemoryStream()){using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true)){foreach(var file in files){using(var stream=zip.CreateEntry(file.Key,CompressionLevel.NoCompression).Open())stream.Write(file.Value,0,file.Value.Length);}if(extra!=null)using(var stream=zip.CreateEntry(extra).Open()){var value=Utf("unexpected");stream.Write(value,0,value.Length);}}Zip=memory.ToArray();}
            Manifest=Utf(UpdateJson.Serialize(new{schema=1,version=Version,platform="windows-x64",packageUrl=PackageUrl,sha256=announcedHash??Sha(Zip),size=announcedSize??Zip.LongLength,notes="Fixture release notes",nativeSha256=Sha(files["AI Fill.8li"]),panelSha256=Sha(files["AI-Fill-Properties.ccx"]),files=files.ToDictionary(x=>x.Key,x=>Sha(x.Value))}));Signature=Utf(Convert.ToBase64String(Key.SignData(Manifest,CryptoConfig.MapNameToOID("SHA256"))));
        }
        internal byte[] Release(){return Utf(UpdateJson.Serialize(new{tag_name=Tag,draft=false,prerelease=false,body="Local mock notes",assets=new[]{new{name="AI-Fill-update.json",browser_download_url="https://github.com/"+Repository+"/releases/download/"+Tag+"/AI-Fill-update.json"},new{name="AI-Fill-update.json.sig",browser_download_url="https://github.com/"+Repository+"/releases/download/"+Tag+"/AI-Fill-update.json.sig"},new{name="AI-Fill.zip",browser_download_url=PackageUrl}}}));}
        internal async Task<HttpResponseMessage> Reply(HttpRequestMessage request,CancellationToken token){string uri=request.RequestUri.AbsoluteUri;if(uri.StartsWith("https://api.github.com/repos/",StringComparison.Ordinal))return Response(Release());if(uri.EndsWith("AI-Fill-update.json.sig",StringComparison.Ordinal))return Response(Signature);if(uri.EndsWith("AI-Fill-update.json",StringComparison.Ordinal))return Response(Manifest);if(uri==PackageUrl){PackageStarted.TrySetResult(true);if(BlockPackage){var cancelled=new TaskCompletionSource<bool>();using(token.Register(()=>cancelled.TrySetCanceled())){if(await Task.WhenAny(ReleasePackage.Task,cancelled.Task)!=ReleasePackage.Task)await cancelled.Task;}}return Response(Zip);}return new HttpResponseMessage(HttpStatusCode.NotFound);}
        internal UpdateService Service(){return new UpdateService(App,Profile,"0.3.59",Http,()=>Now);}
        public void Dispose(){Key.Dispose();}
    }
    static void Main(string[] args){root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);try{Run().GetAwaiter().GetResult();Console.WriteLine("RESULT: "+passed+" passed");}catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}}
    static async Task Run(){
        using(var fixture=new Scenario("fixed-release-source")){
            string channel=Path.Combine(fixture.App,"updates","channel.json");var bundled=UpdateJson.Object(File.ReadAllText(channel));bundled["repositoryLocked"]=true;File.WriteAllText(channel,UpdateJson.Serialize(bundled));
            Directory.CreateDirectory(Path.Combine(fixture.Profile,"updates"));File.WriteAllText(Path.Combine(fixture.Profile,"updates","settings.json"),UpdateJson.Serialize(new{repository="old/repository",autoCheck=false,autoDownload=false}));
            using(var service=fixture.Service()){
                await Restored(service);Check(service.Repository==fixture.Repository,"bundled fixed release source overrides a previously saved source");
                service.Configure("other/repository",false,true);Check(service.Repository==fixture.Repository&&!Flag(View(service),"autoCheck")&&Flag(View(service),"autoDownload"),"saving update preferences retains the built-in release source");
                Check(fixture.Http.Calls.Count==0,"reading and saving fixed update preferences makes no network requests");
            }
        }
        using(var fixture=new Scenario("unconfigured",false))using(var service=fixture.Service()){
            await Restored(service);await service.Check(false);await service.Check();var view=View(service);
            Check(fixture.Http.Calls.Count==0&&Text(view,"state")=="unconfigured","empty bundled source never performs network, including a manual check");
            Check(Flag(view,"autoCheck")&&Flag(view,"autoDownload")&&!Flag(view,"requiresPhotoshopExit"),"default background preferences do not require Photoshop exit before an update is staged");
            service.Configure("https://github.com/example/ai-fill.git/",false,false);view=View(service);
            Check(Text(view,"repository")=="example/ai-fill"&&!Flag(view,"autoCheck")&&!Flag(view,"autoDownload"),"configuration normalizes the GitHub source and returns saved preferences");
            string settings=File.ReadAllText(Path.Combine(fixture.Profile,"updates","settings.json"));bool rejected=false;try{service.Configure("https://evil.example/repo",true,true);}catch(ArgumentException){rejected=true;}
            Check(rejected&&File.ReadAllText(Path.Combine(fixture.Profile,"updates","settings.json"))==settings,"invalid repository cannot overwrite saved settings");
            await service.Check(false);Check(fixture.Http.Calls.Count==0,"autoCheck=false prevents automatic requests");
            fixture.Tag="v0.3.59";await service.Check();Check(Text(View(service),"state")=="latest"&&fixture.Http.Calls.Count==1,"manual check bypasses disabled automation and reports the current release");
        }
        using(var fixture=new Scenario("throttle"))using(var service=fixture.Service()){
            fixture.Tag="v0.3.59";await service.Check(false);await service.Check(false);Check(fixture.Http.Calls.Count==1,"automatic checks are throttled for six hours");
            fixture.Now=fixture.Now.AddHours(6);await service.Check(false);Check(fixture.Http.Calls.Count==2,"automatic check runs again at the six-hour boundary");await service.Check();Check(fixture.Http.Calls.Count==3,"manual check bypasses the six-hour throttle");
            Check(fixture.Http.Calls.All(x=>x=="https://api.github.com/repos/example/ai-fill/releases/latest")&&!fixture.Http.HasCredentials,"metadata uses the fixed public GitHub API and no provider or account credentials");
            using(var restored=fixture.Service()){await restored.Check(false);Check(fixture.Http.Calls.Count==3,"six-hour throttle persists across service restarts");}
        }
        using(var fixture=new Scenario("corrupt-source")){
            Directory.CreateDirectory(Path.Combine(fixture.Profile,"updates"));File.WriteAllText(Path.Combine(fixture.Profile,"updates","settings.json"),UpdateJson.Serialize(new{repository="https://evil.example/updates"}));using(var service=fixture.Service()){await service.Check(false);Check(Text(View(service),"state")=="unconfigured"&&fixture.Http.Calls.Count==0,"invalid persisted source disables updates without breaking plugin construction");}
        }
        using(var fixture=new Scenario("verified-download")){
            string savedZip;var service=fixture.Service();service.Configure(fixture.Repository,false,true);var observed=new List<int>();service.Changed+=()=>{lock(observed)observed.Add(Number(View(service),"progress"));};
            fixture.BlockPackage=true;Task checking=service.Check();await fixture.PackageStarted.Task;
            Check(!Flag(View(service),"readyToInstall")&&Text(View(service),"state")=="downloading"&&service.StagedZipPath=="","incomplete downloads never become installable");
            fixture.ReleasePackage.SetResult(true);await checking;var view=View(service);savedZip=service.StagedZipPath;
            Check(Flag(view,"readyToInstall")&&Text(view,"state")=="ready"&&Number(view,"progress")==100,"signed complete archive becomes ready only after full validation");
            Check(File.ReadAllBytes(savedZip).SequenceEqual(fixture.Zip)&&File.ReadAllBytes(service.StagedManifestPath).SequenceEqual(fixture.Manifest)&&File.ReadAllBytes(service.StagedSignaturePath).SequenceEqual(fixture.Signature),"staging preserves the exact signed manifest, signature and ZIP bytes");
            Check(!Directory.GetFiles(fixture.App,"*",SearchOption.AllDirectories).Any(x=>x.EndsWith("PSAIFill.exe",StringComparison.Ordinal)),"background download changes no installed plugin files");
            lock(observed)Check(observed.Contains(99)&&observed.Last()==100,"download progress measures received bytes and reserves completion for verification");
            fixture.Http.Reply=(request,token)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));await service.Check();
            Check(Flag(View(service),"readyToInstall")&&service.StagedZipPath==savedZip&&Text(View(service),"error").Length>0,"failed later checks preserve the previous verified ready package");
            fixture.Http.Reply=fixture.Reply;fixture.Version="0.3.61";fixture.Tag="v0.3.61";fixture.PackageUrl="https://github.com/example/ai-fill/releases/download/v0.3.61/AI-Fill.zip";fixture.Build();fixture.Zip[fixture.Zip.Length-1]^=1;await service.Check();
            Check(Flag(View(service),"readyToInstall")&&service.StagedZipPath==savedZip&&Text(View(service),"stagedVersion")=="0.3.60"&&Text(View(service),"latestVersion")=="0.3.61"&&Text(View(service),"error").Length>0,"failed newer download preserves the old valid stage and reports its version separately");
            service.Dispose();fixture.Http.Reply=fixture.Reply;
            using(var restored=fixture.Service()){await Restored(restored);Check(Flag(View(restored),"readyToInstall")&&restored.StagedZipPath==savedZip,"restart revalidates and restores a fully staged signed package without network");restored.Configure("different/repository",true,true);Check(!Flag(View(restored),"readyToInstall")&&restored.StagedZipPath==""&&File.Exists(savedZip),"changing source clears installable state while preserving the old archive");}
            using(var changed=fixture.Service()){await Restored(changed);Check(!Flag(View(changed),"readyToInstall"),"source changes also invalidate the old ready pointer across restart");}
        }
        using(var fixture=new Scenario("manual-download"))using(var service=fixture.Service()){
            service.Configure(fixture.Repository,true,false);await service.Check();Check(Text(View(service),"state")=="available"&&!Flag(View(service),"readyToInstall")&&fixture.Http.Count("AI-Fill.zip")==0,"autoDownload=false keeps verified releases available without fetching the ZIP");
            fixture.BlockPackage=true;Task first=service.Download(),second=service.Download();await fixture.PackageStarted.Task;fixture.ReleasePackage.SetResult(true);await Task.WhenAll(first,second);Check(Flag(View(service),"readyToInstall")&&fixture.Http.Count("AI-Fill.zip")==1,"concurrent manual downloads share one archive transfer");
        }
        using(var fixture=new Scenario("component-hashes"))using(var service=fixture.Service()){
            string native=Path.Combine(fixture.App,"AI Fill.8li"),panel=Path.Combine(fixture.App,"AI-Fill-Properties.ccx");File.WriteAllBytes(native,Utf("unchanged-native"));File.WriteAllBytes(panel,Utf("unchanged-panel"));
            await service.Check();Check(Flag(View(service),"readyToInstall")&&!Flag(View(service),"requiresPhotoshopExit")&&!service.RequiresPhotoshopExit,"ready update with identical native/plugin-panel hashes does not request Photoshop exit");
            Check(!Text(View(service),"status").Contains("退出 PS"),"host-only update status does not falsely request Photoshop exit");
            File.WriteAllBytes(native,Utf("changed-native"));Check(Flag(View(service),"requiresPhotoshopExit"),"changed native component hash requires Photoshop exit");
            File.WriteAllBytes(native,Utf("unchanged-native"));File.WriteAllBytes(panel,Utf("changed-panel"));Check(service.RequiresPhotoshopExit,"changed panel component hash requires Photoshop exit");
            File.Delete(panel);Check(service.RequiresPhotoshopExit,"missing installed panel requires Photoshop exit");
            File.WriteAllBytes(panel,Utf("unchanged-panel"));File.Delete(native);Check(service.RequiresPhotoshopExit,"missing installed native component requires Photoshop exit");
            service.Configure("new-owner/new-repo",true,true);Check(!service.RequiresPhotoshopExit,"clearing the ready update also clears the Photoshop-exit requirement");
        }
        using(var fixture=new Scenario("helper-failure-ready")){
            var initial=fixture.Service();await initial.Check();string zip=initial.StagedZipPath;initial.Dispose();fixture.Http.Calls.Clear();string failed=Guid.NewGuid().ToString("N");WriteResult(fixture,failed);
            using(var restored=fixture.Service()){
                await Restored(restored);var view=View(restored);
                Check(Text(view,"state")=="error"&&Text(view,"error").Contains("rolled back")&&Flag(view,"readyToInstall")&&restored.StagedZipPath==zip,"helper failure is shown after cache restoration without discarding the verified install package");
                await restored.Check(false);Check(fixture.Http.Calls.Count==0&&Text(View(restored),"state")=="error","automatic startup check cannot silently overwrite an unacknowledged installation failure");
                await restored.Check();Check(Text(View(restored),"state")=="ready"&&Text(View(restored),"error")==""&&Flag(View(restored),"readyToInstall"),"manual check acknowledges helper failure and resumes the verified update workflow");
            }
            using(var restarted=fixture.Service()){await Restored(restarted);Check(Text(View(restarted),"state")=="ready"&&Text(View(restarted),"error")=="","explicitly acknowledged helper failure does not reappear on a later restart");}
            WriteResult(fixture,error:"second operation failed");using(var latest=fixture.Service()){await Restored(latest);Check(Text(View(latest),"error")=="second operation failed","a later helper operation failure is still displayed after an earlier failure was acknowledged");}
        }
        using(var fixture=new Scenario("helper-failure-unconfigured",false)){
            WriteResult(fixture);using(var restored=fixture.Service()){await Restored(restored);Check(Text(View(restored),"state")=="error"&&!Flag(View(restored),"readyToInstall")&&fixture.Http.Calls.Count==0,"installation failure remains visible with an empty update source without accessing the network");await restored.Check();Check(Text(View(restored),"state")=="unconfigured"&&Text(View(restored),"error")==""&&fixture.Http.Calls.Count==0,"manual acknowledgement with an empty source remains entirely offline");}
        }
        using(var fixture=new Scenario("helper-failure-source-change",false)){
            WriteResult(fixture);using(var restored=fixture.Service()){await Restored(restored);restored.Configure("different/repository",true,true);await restored.Check(false);Check(Text(View(restored),"state")=="error"&&Text(View(restored),"error").Length>0&&fixture.Http.Calls.Count==0,"changing update source preserves an unacknowledged install failure until a deliberate retry");}
        }
        using(var fixture=new Scenario("helper-result-validation",false)){
            WriteResult(fixture,target:Path.Combine(fixture.App,"different-install"));using(var service=fixture.Service()){await Restored(service);Check(Text(View(service),"state")=="unconfigured","helper report for a different installation is ignored");}
            WriteResult(fixture,ok:true,error:"historical error");using(var service=fixture.Service()){await Restored(service);Check(Text(View(service),"error")=="","successful helper result does not surface a stale failure string");}
            WriteResult(fixture,error:new string('x',9000));using(var service=fixture.Service()){await Restored(service);Check(Text(View(service),"error").Length==8192,"valid helper error text is bounded before it reaches the interface");}
            string file=Path.Combine(fixture.Profile,"updates","last-result.json");
            foreach(string invalid in new[]{"{",new string(' ',65537),UpdateJson.Serialize(new{ok=false,operationId=Guid.NewGuid().ToString("N"),updatedUtc=Epoch.ToString("o"),error="missing target"}),UpdateJson.Serialize(new{ok="false",operationId=Guid.NewGuid().ToString("N"),target=fixture.App,updatedUtc=Epoch.ToString("o"),error="wrong boolean"})}){
                File.WriteAllText(file,invalid);using(var service=fixture.Service()){await Restored(service);Check(Text(View(service),"state")=="unconfigured"&&Text(View(service),"error")==""&&fixture.Http.Calls.Count==0,"malformed, oversized or incomplete helper status cannot break startup or trigger HTTP");}
            }
        }
        using(var fixture=new Scenario("byte-progress"))using(var service=fixture.Service()){
            var original=fixture.Http.Reply;fixture.Http.Reply=(request,token)=>request.RequestUri.AbsoluteUri==fixture.PackageUrl?Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(new Chunks(fixture.Zip))}):original(request,token);
            var progress=new List<int>();service.Changed+=()=>{var view=View(service);if(Text(view,"state")=="downloading")progress.Add(Number(view,"progress"));};await service.Check();
            Check(Flag(View(service),"readyToInstall")&&progress.Distinct().Count()>10&&progress.SequenceEqual(progress.OrderBy(x=>x)),"chunked transfer reports multiple increasing byte-based progress values without oscillation");
        }
        using(var fixture=new Scenario("truncated-stream"))using(var service=fixture.Service()){
            var original=fixture.Http.Reply;fixture.Http.Reply=(request,token)=>request.RequestUri.AbsoluteUri==fixture.PackageUrl?Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(new Chunks(fixture.Zip.Take(fixture.Zip.Length-1).ToArray()))}):original(request,token);
            await service.Check();Check(!Flag(View(service),"readyToInstall")&&Text(View(service),"error").Length>0,"unknown-length truncated transfer cannot publish an installable stage");
        }
        using(var fixture=new Scenario("body-timeout"))using(var service=fixture.Service()){
            var original=fixture.Http.Reply;fixture.Http.Reply=(request,token)=>request.RequestUri.AbsoluteUri==fixture.PackageUrl?Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(new Chunks(fixture.Zip,4096,true))}):original(request,token);service.OperationTimeout=TimeSpan.FromMilliseconds(100);
            await service.Check();Check(!Flag(View(service),"readyToInstall")&&Text(View(service),"error").Contains("超时"),"deadline also covers a package body stalled after response headers and first bytes");
            string staging=Path.Combine(fixture.Profile,"updates","staged");Check(!Directory.GetDirectories(staging,".download-*").Any(),"timed-out transfer removes its own incomplete staging directory");
        }
        using(var fixture=new Scenario("tampered-cache")){
            var service=fixture.Service();service.Configure(fixture.Repository,false,true);await service.Check();string zip=service.StagedZipPath;service.Dispose();byte[] bytes=File.ReadAllBytes(zip);bytes[bytes.Length-1]^=1;File.WriteAllBytes(zip,bytes);
            using(var restored=fixture.Service()){await Restored(restored);Check(!Flag(View(restored),"readyToInstall")&&restored.StagedZipPath=="","restart refuses a cached archive whose bytes changed after download");}
        }
        using(var fixture=new Scenario("missing-assets"))using(var service=fixture.Service()){
            fixture.Http.Reply=(request,token)=>Task.FromResult(Response(Utf(UpdateJson.Serialize(new{tag_name="v0.3.60",assets=new object[0]}))));await service.Check();Check(!Flag(View(service),"readyToInstall")&&fixture.Http.Calls.Count==1,"release without the required fixed manifest/signature assets is rejected");
        }
        using(var fixture=new Scenario("atomic-ready-failure"))using(var service=fixture.Service()){
            Directory.CreateDirectory(Path.Combine(fixture.Profile,"updates","ready.json"));await service.Check();string staging=Path.Combine(fixture.Profile,"updates","staged");Check(!Flag(View(service),"readyToInstall")&&Text(View(service),"error").Length>0&&Directory.GetDirectories(staging).Length==0,"failed atomic ready publication removes the new archive and never reports installable state");
        }
        using(var fixture=new Scenario("no-key")){
            File.WriteAllText(Path.Combine(fixture.App,"updates","channel.json"),UpdateJson.Serialize(new{repository=fixture.Repository,publicKeyXml=""}));using(var service=fixture.Service()){await service.Check();Check(!Flag(View(service),"readyToInstall")&&fixture.Http.Calls.Count==0,"missing pinned public key prevents every update HTTP request");}
        }
        await Reject("bad-signature",fixture=>fixture.Signature=Utf(Convert.ToBase64String(new byte[256])),"invalid manifest signature is rejected before ZIP download");
        await Reject("version-mismatch",fixture=>{fixture.Version="0.3.61";fixture.Build();},"signed manifest version must match the advertised release");
        await Reject("different-repository",fixture=>{fixture.PackageUrl="https://github.com/other/project/releases/download/v0.3.60/AI-Fill.zip";fixture.Build();},"signed package URLs remain bound to the configured repository");
        await Reject("oversize",fixture=>fixture.Build(announcedSize:513L*1024*1024),"service rejects a signed package exceeding 512 MiB");
        await Reject("zip-hash",fixture=>fixture.Zip[fixture.Zip.Length-1]^=1,"archive hash mismatch cannot become ready",true);
        await Reject("zip-extra",fixture=>fixture.Build("unexpected.txt"),"unlisted ZIP entries cannot become ready",true);
        using(var fixture=new Scenario("redirect-good"))using(var service=fixture.Service()){
            var original=fixture.Http.Reply;fixture.Http.Reply=(request,token)=>request.RequestUri.AbsoluteUri==fixture.PackageUrl?Task.FromResult(Redirect("https://release-assets.githubusercontent.com/github-production-release-asset/fixture?token=mock")):request.RequestUri.Host=="release-assets.githubusercontent.com"?Task.FromResult(Response(fixture.Zip)):original(request,token);
            await service.Check();Check(Flag(View(service),"readyToInstall")&&!fixture.Http.HasCredentials,"GitHub release asset CDN redirects work without forwarding credentials");
        }
        using(var fixture=new Scenario("redirect-hostile"))using(var service=fixture.Service()){
            var original=fixture.Http.Reply;fixture.Http.Reply=(request,token)=>request.RequestUri.AbsoluteUri==fixture.PackageUrl?Task.FromResult(Redirect("https://evil.example/download")):original(request,token);
            await service.Check();Check(!Flag(View(service),"readyToInstall")&&!fixture.Http.Calls.Any(x=>x.Contains("evil.example")),"untrusted redirects are rejected before the destination is contacted");
        }
        using(var fixture=new Scenario("timeout"))using(var service=fixture.Service()){
            fixture.Http.Reply=async(request,token)=>{await Task.Delay(Timeout.Infinite,token);return Response(new byte[0]);};service.OperationTimeout=TimeSpan.FromMilliseconds(60);await service.Check();Check(Text(View(service),"state")=="error"&&Text(View(service),"error").Contains("超时")&&!Flag(View(service),"readyToInstall"),"an end-to-end deadline cancels stalled checks and exposes a recoverable timeout");
        }
        using(var fixture=new Scenario("source-race"))using(var service=fixture.Service()){
            fixture.BlockPackage=true;Task checking=service.Check();await fixture.PackageStarted.Task;service.Configure("new-owner/new-repository",true,true);fixture.ReleasePackage.TrySetResult(true);await checking;Check(!Flag(View(service),"readyToInstall")&&Text(View(service),"repository")=="new-owner/new-repository"&&service.StagedZipPath=="","source change cancels an in-flight download and prevents stale readiness");
        }
        using(var fixture=new Scenario("dispose")){
            var service=fixture.Service();fixture.BlockPackage=true;Task checking=service.Check();await fixture.PackageStarted.Task;int changes=0;service.Changed+=()=>Interlocked.Increment(ref changes);service.Dispose();service.Dispose();int disposedChanges=changes;await checking;await Task.Delay(30);Check(changes==disposedChanges&&!Flag(View(service),"readyToInstall"),"disposal cancels work without late notifications or readiness");
        }
        using(var fixture=new Scenario("rollback"))using(var service=fixture.Service()){
            string backup=Path.Combine(fixture.Profile,"updates","backups",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(backup);string pointer=Path.Combine(fixture.Profile,"updates","last-install.json");File.WriteAllText(pointer,UpdateJson.Serialize(new{target=fixture.App,backupFolder=backup}));File.WriteAllText(Path.Combine(backup,"transaction.json"),UpdateJson.Serialize(new{Schema=1,Target=fixture.App,State="installed",Entries=new object[0]}));Check(service.CanRollback&&Flag(View(service),"canRollback"),"rollback availability follows a valid local helper transaction");
            File.WriteAllText(Path.Combine(backup,"transaction.json"),UpdateJson.Serialize(new{Schema=1,Target=fixture.App,State="failed"}));Check(!service.CanRollback,"failed transaction is not offered as a rollback");File.WriteAllText(Path.Combine(backup,"transaction.json"),UpdateJson.Serialize(new{Schema=1,Target=fixture.App,State="prepared"}));Check(!service.CanRollback,"prepared but uncommitted backup is not offered as a user rollback");File.WriteAllText(pointer,UpdateJson.Serialize(new{target=fixture.App,backupFolder=fixture.App}));Check(!service.CanRollback,"rollback pointer outside the dedicated backup tree is rejected");
        }
    }
    static async Task Reject(string name,Action<Scenario> alter,string message,bool downloaded=false){using(var fixture=new Scenario(name)){alter(fixture);using(var service=fixture.Service()){await service.Check();Check(!Flag(View(service),"readyToInstall")&&Text(View(service),"error").Length>0&&service.StagedZipPath=="",message);Check(fixture.Http.Count("AI-Fill.zip")== (downloaded?1:0),name+" fails at the expected verification stage");string staging=Path.Combine(fixture.Profile,"updates","staged");Check(!Directory.Exists(staging)||!Directory.GetDirectories(staging,".download-*").Any(),name+" leaves no incomplete stage directory");}}}
}
