using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

// Real FillBar/WebView2 bridge with an isolated profile and a protocol-only
// helper executable. No Photoshop process/window, Codex or HTTP is accessed.
public sealed class HostUpdateLifecycleTests:Form
{
    FillBar bar;
    WebView2 web;
    string profile,application;
    int passed,requestId;
    static BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
    public HostUpdateLifecycleTests(string folder){profile=folder;application=AppDomain.CurrentDomain.BaseDirectory;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Bounds=new Rectangle(-28000,-28000,20,20);Shown+=async delegate{await Run();};}
    protected override bool ShowWithoutActivation{get{return true;}}
    object Get(string name){return typeof(FillBar).GetField(name,flags).GetValue(bar);}
    void Set(string name,object value){typeof(FillBar).GetField(name,flags).SetValue(bar,value);}
    object Invoke(string name,params object[] args){try{return typeof(FillBar).GetMethod(name,flags).Invoke(bar,args);}catch(TargetInvocationException ex){throw ex.InnerException??ex;}}
    void Check(bool value,string name){if(!value)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
    async Task Reject(Func<Task> action,string name){try{await action();}catch(Exception){Check(true,name);return;}throw new Exception("Expected rejection: "+name);}
    async Task Handoff(){await (Task<object>)Invoke("PreparePluginUpdateCore",false);}
    async Task<Dictionary<string,object>> Bridge(string command,object data=null){
        string id="lifecycle-"+(++requestId);
        await web.CoreWebView2.ExecuteScriptAsync("chrome.webview.postMessage("+Json.Encode(new{id=id,command=command,data=data??new{}})+");");
        var timer=Stopwatch.StartNew();
        while(timer.ElapsedMilliseconds<6000){
            string json=await web.CoreWebView2.ExecuteScriptAsync("window.lifecycleReplies["+Json.Encode(id)+"]||null");
            if(json!="null")return Json.Object(json);
            await Task.Delay(25);
        }
        throw new Exception("bridge response timeout "+command);
    }
    async Task WaitScript(string expression){
        var timer=Stopwatch.StartNew();
        while(timer.ElapsedMilliseconds<6000){
            if(await web.CoreWebView2.ExecuteScriptAsync(expression)=="true")return;
            await Task.Delay(25);
        }
        throw new Exception("script condition timeout: "+expression+"; "+await web.CoreWebView2.ExecuteScriptAsync("JSON.stringify({resting:window.aiFillResting?.active(),focused:document.activeElement?.id,parent:document.getElementById('prompt')?.parentElement.className,errors:window.lifecycleErrors})"));
    }
    void StageFakePackage(){
        var service=(UpdateService)Get("pluginUpdates");
        Type stageType=typeof(UpdateService).GetNestedType("Stage",BindingFlags.NonPublic);object stage=Activator.CreateInstance(stageType,true);
        string folder=Path.Combine(profile,"updates","staged","fixture");Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"AI-Fill-update.zip"),"protocol fixture only");File.WriteAllText(Path.Combine(folder,"AI-Fill-update.json"),"{}");File.WriteAllText(Path.Combine(folder,"AI-Fill-update.json.sig"),"fixture");
        stageType.GetField("Folder",flags).SetValue(stage,folder);
        stageType.GetField("Repository",flags).SetValue(stage,"fixture/repo");
        var current=new Version(BuildInfo.Version);
        stageType.GetField("Manifest",flags).SetValue(stage,new UpdateManifest{Version=new Version(current.Major,current.Minor,current.Build+1).ToString(3),Sha256=new string('a',64),NativeSha256=new string('b',64),PanelSha256=new string('c',64)});
        typeof(UpdateService).GetField("ready",flags).SetValue(service,stage);
    }
    async Task Run(){
        try{
            Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",profile);Environment.SetEnvironmentVariable("PSAIFILL_STARTUP_MODE","webview");Environment.SetEnvironmentVariable("PSAIFILL_PROPERTIES_PORT","0");
            bar=new FillBar(new EventWaitHandle(false,EventResetMode.AutoReset));IntPtr handle=bar.Handle;
            await (Task)Invoke("Initialize");web=(WebView2)Get("web");
            ((System.Windows.Forms.Timer)Get("timer")).Stop();
            var ready=Stopwatch.StartNew();
            while(!(bool)Get("initialized") && ready.ElapsedMilliseconds<15000)await Task.Delay(25);
            Check((bool)Get("initialized"),"actual taskbar page initializes in isolated profile");
            await web.CoreWebView2.ExecuteScriptAsync("window.lifecycleReplies={};window.lifecycleUpdates=[];chrome.webview.addEventListener('message',e=>{if(e.data&&String(e.data.id||'').startsWith('lifecycle-'))window.lifecycleReplies[e.data.id]=e.data;if(e.data?.pluginUpdate)window.lifecycleUpdates.push(e.data.pluginUpdate);});");
            var editingSize=bar.Size;int editingWidth=(int)Get("composerWidth"),editingHeight=(int)Get("composerHeight");
            Invoke("SetTaskbarResting",true);await WaitScript("window.aiFillResting.active()");
            var restResponse=await Bridge("taskbar-rest-state");
            Check(Json.Bool((Dictionary<string,object>)restResponse["value"],"taskbarResting") && bar.Size==TaskbarSizing.RestingSize(bar.DeviceDpi),"native resting state and actual compact editor agree through the real bridge");
            await Bridge("resize",new{width=900,height=264,x=899,y=263,edge="se"});
            Check(!(bool)Get("resizing") && (int)Get("composerWidth")==editingWidth && (int)Get("composerHeight")==editingHeight,"a delayed expanded-window resize cannot overwrite compact or saved editing dimensions");
            await web.CoreWebView2.ExecuteScriptAsync("window.lifecycleErrors=[];window.addEventListener('error',e=>lifecycleErrors.push(e.message));document.getElementById('prompt').value='保留光标位置';document.getElementById('prompt').setSelectionRange(2,4);document.getElementById('prompt').click();");await WaitScript("!window.aiFillResting.active() && document.activeElement===document.getElementById('prompt')");
            Check(!(bool)Get("taskbarResting") && bar.Size==editingSize,"clicking the compact input restores native and web layout together");
            Check(await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('prompt').value==='保留光标位置' && document.getElementById('prompt').selectionStart===2 && document.getElementById('prompt').selectionEnd===4")=="true","real host expansion retains the unsent draft and selected text");
            string startupMarker=Path.Combine(profile,"autostart.disabled");
            Check(await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('autostart').checked")=="true" && !File.Exists(startupMarker),"real page defaults to automatic Photoshop startup");
            await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('autostart').click();");
            await WaitScript("!document.getElementById('autostart').disabled");
            Check(File.Exists(startupMarker) && !AutostartPreferences.Enabled(profile),"real switch persists disabled marker used by native launcher");
            Check(await web.CoreWebView2.ExecuteScriptAsync("!document.getElementById('autostart').checked")=="true" && !bar.IsDisposed,"disabling automatic startup leaves current taskbar running");
            var startupResponse=await Bridge("init");
            Check(!Json.Bool((Dictionary<string,object>)startupResponse["value"],"autostartEnabled"),"reopened settings receive the persisted startup preference");
            using(var locked=new FileStream(startupMarker,FileMode.Open,FileAccess.Read,FileShare.None)){
                await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('autostart').click();");
                await WaitScript("!document.getElementById('autostart').disabled");
                Check(await web.CoreWebView2.ExecuteScriptAsync("!document.getElementById('autostart').checked && document.getElementById('autostart-status').textContent.length>0")=="true","failed preference write restores switch and reports error on actual page");
                Check(File.Exists(startupMarker),"failed enable preserves existing disabled marker");
            }
            await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('autostart').click();");
            await WaitScript("!document.getElementById('autostart').disabled");
            Check(!File.Exists(startupMarker) && AutostartPreferences.Enabled(profile),"reenabling automatic startup removes native disabled marker");
            Check(await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('autostart').checked")=="true","real page recovers after preference failure");
            var response=await Bridge("update-state");Check(Json.Bool(response,"ok"),"actual update-state bridge responds");
            var value=(Dictionary<string,object>)response["value"];Check(Json.Str(value,"currentVersion")==BuildInfo.Version && Json.Str(value,"state")=="unconfigured","update bridge uses BuildInfo and empty repository remains offline");
            Check(bar.UpdateIdle,"idle host is update eligible");
            Set("capturingReference",true);Invoke("UpdateBridgeActivity");await Task.Delay(80);
            Check(await web.CoreWebView2.ExecuteScriptAsync("window.lifecycleUpdates.at(-1).installAllowed") == "false","busy transition pushes install-disabled state to actual page");
            Set("capturingReference",false);Invoke("UpdateBridgeActivity");await Task.Delay(80);
            Check(await web.CoreWebView2.ExecuteScriptAsync("window.lifecycleUpdates.at(-1).installAllowed") == "true","idle transition re-enables install state without a new update check");
            Set("capturingReference",true);Check(!bar.UpdateIdle,"capture blocks updates");Set("capturingReference",false);
            Set("placing",true);Check(!bar.UpdateIdle,"placement blocks updates");Set("placing",false);
            var token=new CancellationTokenSource();Set("job",token);Check(!bar.UpdateIdle,"generation blocks updates");Set("job",null);token.Dispose();
            using(new PhotoshopScriptGate())Check(!bar.UpdateIdle,"active script gate blocks updates without querying Photoshop");
            var results=(List<FillResult>)Get("results");results.Add(new FillResult{Pending=true,Meta=new Dictionary<string,object>()});Check(!bar.UpdateIdle,"pending return blocks updates");results.Clear();
            var normalizers=(Dictionary<string,TaskCompletionSource<ProcessedImages>>)Get("normalizers");normalizers.Add("fixture",new TaskCompletionSource<ProcessedImages>());Check(!bar.UpdateIdle,"pending normalization blocks updates");normalizers.Clear();
            Set("chatGenerationRequest",new TaskCompletionSource<object>());Check(!bar.UpdateIdle,"chat-driven image submission blocks updates");Set("chatGenerationRequest",null);
            Set("panelSetupBusy",true);Check(!bar.UpdateIdle,"properties registration blocks updates");Set("panelSetupBusy",false);
            var chat=new CodexChatWindow(profile,delegate{});Set("chat",chat);typeof(CodexChatWindow).GetField("activeOperations",flags).SetValue(chat,1);Check(!bar.UpdateIdle,"pending chat operation blocks updates");typeof(CodexChatWindow).GetField("activeOperations",flags).SetValue(chat,0);Check(bar.UpdateIdle,"completed chat operation restores idle gate");chat.Dispose();Set("chat",null);
            string image="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/X1sAAAAASUVORK5CYII=";
            File.WriteAllText(Path.Combine(profile,"chat.json"),Json.Encode(new{draft="unsent restored chat",messages=new object[0]}));
            string imagesFile=Path.Combine(profile,"chat-draft-images.json");File.WriteAllText(imagesFile,Json.Encode(new{images=new[]{new{name="original reference",dataUrl=image,source="canvas"}}}));
            chat=new CodexChatWindow(profile,delegate{});Set("chat",chat);
            var session=(CodexChatSession)typeof(CodexChatWindow).GetField("session",flags).GetValue(chat);
            // A completed connection task prevents any local Codex discovery or
            // subprocess startup while exercising the real chat page and ack.
            typeof(CodexChatSession).GetField("connecting",flags).SetValue(session,Task.FromResult(true));
            IntPtr chatHandle=chat.Handle;await (Task)typeof(CodexChatWindow).GetMethod("Initialize",flags).Invoke(chat,null);
            var chatWeb=(WebView2)typeof(CodexChatWindow).GetField("web",flags).GetValue(chat);
            var chatWait=Stopwatch.StartNew();
            while(chatWait.ElapsedMilliseconds<8000){if(await chatWeb.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('.attachment img').length===1")=="true" && !File.Exists(imagesFile))break;await Task.Delay(25);}
            Check(await chatWeb.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('.attachment img').length===1 && document.getElementById('input').value==='unsent restored chat'")=="true","actual chat restores unsent text and reference thumbnail");
            Check(!File.Exists(imagesFile),"frontend acknowledgement consumes update attachment checkpoint after rendering");
            typeof(CodexChatSession).GetField("connecting",flags).SetValue(session,null);
            typeof(CodexChatWindow).GetMethod("Post",flags).Invoke(chat,new[]{(object)new{chat=session.View()}});
            await chatWeb.CoreWebView2.ExecuteScriptAsync("document.getElementById('input').value='latest unsent chat';window.lifecycleChatReply=null;chrome.webview.addEventListener('message',e=>{if(e.data?.id==='frozen-chat-send')window.lifecycleChatReply=e.data;});");
            chat.SetUpdateLock(true);
            await chatWeb.CoreWebView2.ExecuteScriptAsync("chrome.webview.postMessage({id:'frozen-chat-send',command:'chat-send',data:{text:'must not send'}});");await Task.Delay(100);
            Check(await chatWeb.CoreWebView2.ExecuteScriptAsync("window.lifecycleChatReply?.ok===false")=="true" && !session.Busy,"queued chat send is rejected during update freeze");
            await chat.SaveForUpdate();
            Check(File.Exists(imagesFile) && File.ReadAllText(imagesFile).Contains("original reference"),"update saves current chat attachment order and identity");
            Check(File.ReadAllText(Path.Combine(profile,"chat.json")).Contains("latest unsent chat"),"update flushes latest chat text before debounce");
            chat.SetUpdateLock(false);Check(!File.Exists(imagesFile),"failed update unlock discards stale attachment checkpoint");
            response=await Bridge("update-install");Check(!Json.Bool(response,"ok") && !(bool)Get("preparingUpdate"),"diagnostic bridge cannot hand off a real update");
            // Exercise the private protocol core while all UI/timer callbacks
            // retain diagnostic webview mode and cannot read or attach to PS.
            StageFakePackage();
            await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('prompt').value='unsent update checkpoint';");
            await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('settings-open').click();document.getElementById('apiKey').value='unsaved-sensitive-key';");
            await Reject(Handoff,"unsaved API settings block handoff without losing form edits");
            Check(await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('apiKey').value==='unsaved-sensitive-key'")=="true","blocked update retains unsaved API key in the current form");
            string settingsPath=Path.Combine(profile,"settings.json");Check(!File.Exists(settingsPath) || !File.ReadAllText(settingsPath).Contains("unsaved-sensitive-key"),"update does not persist unsaved API credentials as plain text");
            await web.CoreWebView2.ExecuteScriptAsync("document.getElementById('settings-close').click();");
            foreach(string mode in new[]{"fail","mismatch","exit"}){
                File.WriteAllText(Path.Combine(application,"fake-helper-mode.txt"),mode);
                await Reject(Handoff,"helper "+mode+" leaves host running");
                Check(!bar.IsDisposed && bar.Enabled && !(bool)Get("preparingUpdate") && !(bool)Get("updateExitQueued"),"failed handshake restores interactive host "+mode);
                response=await Bridge("update-state");Check(Json.Bool(response,"ok"),"bridge remains available after helper "+mode);
            }
            File.WriteAllText(Path.Combine(application,"fake-helper-mode.txt"),"late");bar.UpdateHandshakeTimeout=TimeSpan.FromMilliseconds(250);
            await Reject(Handoff,"late helper readiness does not close host");
            await Task.Delay(4200);
            Check(File.ReadAllText(Path.Combine(profile,"mock-accepted.txt"))=="not-accepted","late ready handshake never receives install acknowledgement");
            bar.UpdateHandshakeTimeout=TimeSpan.FromSeconds(30);
            File.WriteAllText(Path.Combine(application,"fake-helper-mode.txt"),"ready");await Handoff();
            Check((bool)Get("preparingUpdate") && (bool)Get("updateExitQueued") && !bar.IsDisposed,"verified handoff queues host exit only after ready");
            var plan=UpdateJson.Object(File.ReadAllText(Path.Combine(profile,"mock-plan.json")));
            using(var current=Process.GetCurrentProcess())Check(UpdateJson.String(plan,"parentPid","")==current.Id.ToString() && UpdateJson.String(plan,"parentStartTicks","")==current.StartTime.ToUniversalTime().Ticks.ToString(),"plan identifies exact host PID and start time");
            string runner=Path.GetDirectoryName(UpdateJson.String(plan,"readyFile",""));
            Check(File.Exists(Path.Combine(runner,"AI-Fill-Updater.exe")) && !runner.StartsWith(application,StringComparison.OrdinalIgnoreCase),"helper runs from private profile copy rather than locked release location");
            Check(File.Exists(UpdateJson.String(plan,"acceptanceFile","")),"matching readiness gets explicit host acceptance");
            Check(File.ReadAllText(Path.Combine(profile,"taskbar.json")).Contains("unsent update checkpoint"),"latest unsent taskbar text is saved before handoff");
            Check(Json.Bool(Json.Object(File.ReadAllText(Path.Combine(profile,"updates","ui-restore.json"))),"pending"),"child UI state checkpoint persists for replacement host");
            Set("preparingUpdate",false);Set("updateExitQueued",false);bar.Enabled=true;
            var held=new ManualResetEvent(false);var release=new ManualResetEvent(false);
            var thread=new Thread(delegate(){using(var mutex=new Mutex(false,UpdatePackage.LockName(application))){mutex.WaitOne();held.Set();release.WaitOne();mutex.ReleaseMutex();}});thread.Start();held.WaitOne();
            try{Check(Program.UpdateInProgress(application),"startup detects active installation mutex");}finally{release.Set();thread.Join();held.Dispose();release.Dispose();}
            Check(!Program.UpdateInProgress(application),"startup permits host after installation mutex releases");
            Console.WriteLine("RESULT "+passed+" PASS, 0 FAIL");
        }catch(Exception ex){Console.WriteLine("FAIL "+ex);Environment.ExitCode=1;}
        finally{if(bar!=null)bar.Dispose();Close();}
    }
    [STAThread]public static void Main(string[] args){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new HostUpdateLifecycleTests(Path.GetFullPath(args[0])));}
}
