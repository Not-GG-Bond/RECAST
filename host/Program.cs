using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PSAICanvas {
static class Program {
    internal static string DpiInitialization;
    internal static string ShowEventName { get { return "Local\\RECASTShow-"+Environment.UserName; } }
    internal static bool UpdateInProgress(string application) {
        using(var gate=new Mutex(false,UpdatePackage.LockName(application))){
            bool acquired=false;
            try{try{acquired=gate.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}return !acquired;}
            finally{if(acquired)gate.ReleaseMutex();}
        }
    }
    [STAThread] static void Main() {
        var cli=Environment.GetCommandLineArgs();if(cli.Length==4&&cli[1]=="--flowith-client-config"){FlowithServiceCredentials.Command(cli[2],cli[3]);return;}
        if(Environment.GetCommandLineArgs().Contains("--flowith-service")){FlowithAccountService.Run();return;}
        PhotoshopStartup launch;
        try{launch=PhotoshopStartup.Parse(Environment.GetCommandLineArgs().Skip(1));}catch(ArgumentException){return;}
        string launchFolder=Environment.GetEnvironmentVariable("RECAST_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RECAST");
        if(launch.Automatic){
            if(!AutostartPreferences.Enabled(launchFolder))return;
            PhotoshopStartup.Log(launchFolder,"Photoshop requested startup; version="+BuildInfo.Version+" pid="+launch.ProcessId);
            if(!PhotoshopStartup.WaitUntilReady(launch.ProcessId,TimeSpan.FromMinutes(3))){PhotoshopStartup.Log(launchFolder,"Startup cancelled: Photoshop exited or was not ready.");return;}
            if(!AutostartPreferences.Enabled(launchFolder))return;
            PhotoshopStartup.Log(launchFolder,"Photoshop main window ready; starting taskbar.");
        }
        using(var startupGate=new Mutex(false,UpdatePackage.LockName(AppDomain.CurrentDomain.BaseDirectory))){
        bool startupAcquired=false;
        try{startupAcquired=startupGate.WaitOne(0);}catch(AbandonedMutexException){startupAcquired=true;}
        if(!startupAcquired)return;
        bool first;Mutex singleton;
        bool diagnostic=StartupDiagnosticMode.FromEnvironment().IsDiagnostic;
        string instanceSuffix=diagnostic?"-diag-"+UpdatePackage.LockName(launchFolder).Substring(UpdatePackage.LockName(launchFolder).LastIndexOf('-')+1):"";
        string showEvent=ShowEventName+instanceSuffix;
        try{singleton=new Mutex(true,"Local\\RECAST-"+Environment.UserName+instanceSuffix,out first);}
        finally{startupGate.ReleaseMutex();}
        DpiInitialization=NativeDpi.Initialize();
        using(var mutex=singleton) {
            if(!first) { if(!launch.Automatic)try { using(var signal=EventWaitHandle.OpenExisting(showEvent))signal.Set(); }catch{}return; }
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,showEvent)) {
                Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException+=delegate(object sender,ThreadExceptionEventArgs e){
                    try{string dataFolder=Environment.GetEnvironmentVariable("RECAST_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RECAST");Directory.CreateDirectory(dataFolder);File.AppendAllText(Path.Combine(dataFolder,"startup.log"),DateTime.Now.ToString("s")+" UI exception: "+SafeLog.Error(e.Exception)+Environment.NewLine);}catch(IOException){}catch(UnauthorizedAccessException){}
                    Application.ExitThread();
                };
                try { using(var lifetime=new PanelApplicationContext(new FillBar(signal,launch.ProcessId)))Application.Run(lifetime); }
                catch(Exception ex) { File.AppendAllText(Path.Combine(Path.GetTempPath(),"RECAST-startup.log"),DateTime.Now+" "+SafeLog.Error(ex)+Environment.NewLine); }
            }
        }
        }
    }
}
public sealed class FillResult {
    public string Id { get;set; }
    public string File { get;set; }
    public string OutputDirectory { get;set; }
    public Dictionary<string,object> Meta { get;set; }
    public bool Pending { get;set; }
    public bool Selected { get;set; }
    public string Instruction { get;set; }
    public string Prompt { get;set; }
    public string Created { get;set; }
}
sealed class ProcessedImages {
    public string[] Images,LayerMasks;
    public string Mask,DetailAnchor,SelectionContext;
    public Dictionary<string,object> Context;
    public object[] Corrections,ColorStages;
    public int Width,Height,EffectiveWidth,EffectiveHeight;
}
public sealed partial class FillBar : Form {
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size,Time; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr handle,out uint pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr handle,out Rect rect);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr handle);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr handle,StringBuilder text,int count);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtrW(IntPtr handle,int index,IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtrW(IntPtr handle,int index);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool MoveFileEx(string existing,string destination,uint flags);
    readonly string folder=Environment.GetEnvironmentVariable("RECAST_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RECAST");
    readonly StartupDiagnosticMode startupMode=StartupDiagnosticMode.FromEnvironment();
    readonly WebView2 web=new WebView2();
    readonly PhotoshopFocusGuard focusGuard;
    readonly TaskbarOpacity taskbarOpacity;
    readonly TaskbarCloseButton taskbarClose;
    readonly ApiClient api=new ApiClient();
    readonly EventWaitHandle signal;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer { Interval=900 };
    readonly System.Windows.Forms.Timer dragTimer=new System.Windows.Forms.Timer { Interval=16 };
    readonly System.Windows.Forms.Timer restTimer=new System.Windows.Forms.Timer { Interval=TaskbarRestPolicy.PollIntervalMilliseconds };
    readonly Dictionary<string,TaskCompletionSource<ProcessedImages>> normalizers=new Dictionary<string,TaskCompletionSource<ProcessedImages>>();
    CanvasImageProcessor imageProcessor;
    readonly object normalizationLogLock=new object();
    UpdateService pluginUpdates;
    bool preparingUpdate,updateExitQueued;
    Dictionary<string,object> restoredUpdateUi;
    bool? lastPostedUpdateIdle;
    DateTime nextUpdateCheck=DateTime.UtcNow.AddSeconds(15);
    internal TimeSpan UpdateHandshakeTimeout=TimeSpan.FromSeconds(30);
    List<FillResult> results=new List<FillResult>();
    VariantGallery gallery;
    ReferenceMentionPopup referencePopup;
    object mentionPreview;
    string mentionPreviewTitle="";
    CodexChatWindow chat;
    string chatGenerationId="";
    TaskCompletionSource<object> chatGenerationRequest;
    PropertiesBridge propertiesBridge;
    NativePropertiesWindow nativeProperties;
    readonly object bridgeRequestsLock=new object();
    readonly HashSet<TaskCompletionSource<object>> bridgeRequests=new HashSet<TaskCompletionSource<object>>();
    object bridgeActivitySnapshot=new{busy=false,capturingReference=false,placing=false,photoshopExecuting=false,pending=0,stage="idle",taskbarWidth=0,taskbarHeight=0};
    bool resourcesReleased,releasingResources;
    string galleryBatchId="";
    string panelSetupStatus="内置生成方案已随 RECAST 插件自带，无需安装其它插件。";
    Dictionary<string,object> settings=new Dictionary<string,object>();
    readonly SettingsSaveReceipts settingsSaveReceipts=new SettingsSaveReceipts();
    string apiKey="",phase="选区内修改 · 无选区自动补全透明空白";
    string stage="idle";
    // Each async flow owns its counters. Out-of-band UI callbacks see the active batch.
    sealed class RunState {
        public string resolutionInfo="",currentBatchId="",batchFailure="",label="",step="capture",document="",targetLabel="";
        public readonly string key=Guid.NewGuid().ToString("N");
        public int client,batchCurrent,batchTotal,batchSaved;
        public readonly GenerationProgress generationProgress=new GenerationProgress();
        public readonly Stopwatch jobClock=new Stopwatch();
        public CancellationTokenSource source;
        public bool captured,waiting,parallel,userStopped;
    }
    readonly AsyncLocal<RunState> flow=new AsyncLocal<RunState>();
    readonly List<RunState> runs=new List<RunState>();
    readonly SemaphoreSlim slots=new SemaphoreSlim(2,2);
    readonly Dictionary<string,object> recoveryDrafts=new Dictionary<string,object>();
    string ReferenceSnapshot(string receipt){return FilePath("refs-"+Guid.ParseExact(receipt,"N").ToString("N")+".bin");}
    void StoreSnapshot(string receipt,ReferenceInput[] refs){
        if(refs.Length==0)return;
        var data=refs.Select(r=>new{dataUrl=r.DataUrl,name=r.Name,note=r.Note,role=r.Role,source=r.Source,mentionId=r.MentionId}).ToArray();
        var bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Encode(data)),Encoding.UTF8.GetBytes(receipt),DataProtectionScope.CurrentUser);
        AtomicCommit(ReferenceSnapshot(receipt),tmp=>File.WriteAllBytes(tmp,bytes));
    }
    void ForgetDraft(string receipt){
        if(!recoveryDrafts.Remove(receipt))return;
        SaveRunDrafts();
        try{File.Delete(ReferenceSnapshot(receipt));}catch(Exception e){WindowStateLog("reference cleanup: "+SafeLog.Error(e));}
    }
    void SaveRunDrafts(){
        // Prompt metadata only. Never persist account settings or repeat a paid request.
        string file=FilePath("running-drafts.bin");
        byte[] bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Encode(recoveryDrafts)),null,DataProtectionScope.CurrentUser);
        AtomicCommit(file,tmp=>File.WriteAllBytes(tmp,bytes));
    }
    static string ModelKey(Dictionary<string,object> s){
        string channel=Json.Str(s,"generationChannel","api");
        return channel+":"+Json.Str(s,"apiProfileId")+":"+Json.Str(s,channel=="api"?"imageModel":channel+"Model");
    }
    static void RememberModelOptions(Dictionary<string,object> old,Dictionary<string,object> next){
        string before=ModelKey(old),after=ModelKey(next);if(before==after)return;
        var memory=old.ContainsKey("modelPreferences")?Json.Object(Json.Encode(old["modelPreferences"])):new Dictionary<string,object>();
        string c=Json.Str(old,"generationChannel","api"),n=Json.Str(next,"generationChannel","api");
        var snapshot=new Dictionary<string,object>();
        foreach(string k in new[]{c+"Count",c+"CountExplicit",c=="api"?"resolution":c+"Size"})if(old.ContainsKey(k))snapshot[k]=old[k];
        memory[before]=snapshot;next["modelPreferences"]=memory;
        if(!memory.ContainsKey(after))return;
        var known=Json.Object(Json.Encode(memory[after]));
        if(known.ContainsKey(n+"Count")){next[n+"Count"]=GenerationBatch.Count(Json.Str(known,n+"Count")).ToString();next[n+"CountExplicit"]=Json.Bool(known,n+"CountExplicit");}
        if(n=="api" && known.ContainsKey("resolution") && ModelCatalog.SupportsResolutionTiers(Json.Str(next,"imageModel"),Json.Str(next,"imageProtocol")))next["resolution"]=known["resolution"];
    }
    void ReadRunDrafts(){
        string file=FilePath("running-drafts.bin");if(!File.Exists(file))return;
        try{var stored=Json.Object(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser)));
            foreach(var pair in stored)recoveryDrafts[pair.Key]=pair.Value;
        }catch(Exception){WindowStateLog("interrupted task metadata unavailable");}
    }
    object[] Interrupted(){return recoveryDrafts.Where(p=>!runs.Any(r=>r.key==p.Key)).Select(p=>p.Value).ToArray();}
    RunState lastRun=new RunState();
    RunState DisplayRun {get{return runs.FirstOrDefault()??lastRun;}}
    RunState CurrentRun {get{return flow.Value??DisplayRun;}}
    CancellationTokenSource singleJob;
    CancellationTokenSource job {get{return runs.Count>0?runs[0].source:singleJob;}set{singleJob=value;}}
    bool AcceptsNext {get{return singleJob==null && runs.Count<4 && runs.All(r=>r.parallel && r.captured);}}
    void StopAllRuns(){foreach(var r in runs.ToArray())r.source.Cancel();if(singleJob!=null)singleJob.Cancel();}
    string resolutionInfo {get{return CurrentRun.resolutionInfo;}set{CurrentRun.resolutionInfo=value;}}
    int batchCurrent {get{return CurrentRun.batchCurrent;}set{CurrentRun.batchCurrent=value;}}
    int batchTotal {get{return CurrentRun.batchTotal;}set{CurrentRun.batchTotal=value;}}
    int batchSaved {get{return CurrentRun.batchSaved;}set{CurrentRun.batchSaved=value;}}
    string currentBatchId {get{return CurrentRun.currentBatchId;}set{CurrentRun.currentBatchId=value;}}
    string batchFailure {get{return CurrentRun.batchFailure;}set{CurrentRun.batchFailure=value;}}
    GenerationProgress generationProgress {get{return CurrentRun.generationProgress;}}
    Stopwatch jobClock {get{return CurrentRun.jobClock;}}
    IntPtr photoshop=IntPtr.Zero;
    int photoshopPid;
    readonly PhotoshopSessionLifetime photoshopLifetime=new PhotoshopSessionLifetime();
    bool userHidden,closing,initialized,placing,positioned,embedded,pinned,dragging,resizing,capturingReference,focusGuardStarted;
    int composerWidth=TaskbarSizing.DefaultWidth,composerHeight=TaskbarSizing.DefaultHeight;
    bool editorExpanded;
    bool composingText,taskbarResting,autoRest=true;
    readonly TaskbarRestPolicy taskbarRestPolicy=new TaskbarRestPolicy();
    readonly System.Windows.Forms.Timer popupFocusLossTimer=new System.Windows.Forms.Timer { Interval=90 };
    Size normalTaskbarSize=new Size(TaskbarSizing.DefaultWidth,TaskbarSizing.DefaultHeight);
    Size resizeStartSize;
    Point resizeOrigin;
    string resizeEdge="e";
    string lastWindowState="";
    Point offset;
    Point dragPointer,dragPosition;
    DateTime lastPlacement=DateTime.MinValue;
    readonly PlacementPolling placementPolling=new PlacementPolling();
    string PendingPlacementKey(){return string.Join("|",results.Where(r=>r.Pending).Select(r=>r.Id).OrderBy(id=>id).ToArray());}
    bool settingsExpanded,referencesExpanded,optionsExpanded,modelMenuExpanded,popupPointerInteraction;
    int optionsOffsetDeltaY;
    int optionsTopExtension,optionsViewportHeight;
    bool committingTaskbarBounds;
    bool taskbarRenderPlane;
    int taskbarRenderTop,taskbarRenderContentHeight;
    int restTransitionSerial;
    bool? pendingResting;
    RectangleF[] popupSurfaces;
    float[] popupSurfaceRadii;
    // The options popup temporarily makes the native WebView taller and moves
    // it upward. Keep persistence in the user's real taskbar coordinate space;
    // the transient popup offset must never become the next session's anchor.
    Point PanelOffsetForPersistence(){
        // Both the quantity panel and the model picker share one temporary
        // native viewport.  The UI flag can already be cleared by the time
        // a drag/pin/resize save arrives, so use the actual transient
        // geometry as the source of truth.
        if(optionsViewportHeight==0 || optionsOffsetDeltaY==0)return offset;
        return new Point(offset.X,offset.Y-optionsOffsetDeltaY);
    }
    bool cornerToolsEnabled=true,cornerToolsLight;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override void OnShown(EventArgs e) { base.OnShown(e);if(!initialized)Hide(); }
    protected override void OnHandleDestroyed(EventArgs e){
        WindowStateLog("native handle destroyed; recreating="+RecreatingHandle+"; closing="+closing);
        if(initialized && !RecreatingHandle && !closing){
            closing=true;ReleaseResources();
            WindowStateLog("retiring destroyed WebView host; reopen RECAST in the current Photoshop session");
            Application.ExitThread();
        }
        base.OnHandleDestroyed(e);
    }
    protected override void OnFormClosing(FormClosingEventArgs e) {
        // WinForms classifies a direct WM_CLOSE on this native child as
        // TaskManagerClosing; SC_CLOSE / Close() arrive as UserClosing.
        bool nativeClose=e.CloseReason==CloseReason.UserClosing || e.CloseReason==CloseReason.TaskManagerClosing;
        if(!closing && initialized && nativeClose && Process.GetProcessesByName("Photoshop").Length>0){e.Cancel=true;WindowStateLog("ignored native close; use the taskbar hide button");}
        base.OnFormClosing(e);
    }
    // Load/OnShown happen after CreateWindowEx. A hidden-start flag and
    // ShowWithoutActivation alone cannot prevent activation during creation.
    // Retire this guard in place only after the initialized HWND is attached;
    // keeping it permanently would break normal popup keyboard activation.
    bool startupNoActivate=true;
    protected override CreateParams CreateParams { get { var p=base.CreateParams;p.ExStyle|=0x80;if(startupNoActivate)p.ExStyle|=0x08000000;return p; } }
    void CompleteStartupActivation(){
        if(!startupNoActivate || !IsHandleCreated)return;
        var style=GetWindowLongPtrW(Handle,-20).ToInt64();
        SetWindowLongPtrW(Handle,-20,new IntPtr(style & ~0x08000000L));
        startupNoActivate=false;
    }
    public FillBar(EventWaitHandle signal,int sourceProcessId=0) {
        this.signal=signal;
        if(sourceProcessId>0)using(var source=Process.GetProcessById(sourceProcessId)){photoshopPid=source.Id;photoshopLifetime.Observe(PhotoshopSession(source));}
        startupMode.ValidateProfile(Environment.GetEnvironmentVariable("RECAST_DATA_DIR"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RECAST"));
        taskbarOpacity=new TaskbarOpacity(this,startupMode.UseOpacity);
        taskbarClose=new TaskbarCloseButton(this,HideTaskbar);
        focusGuard=new PhotoshopFocusGuard(this,delegate{return photoshop;});
        popupFocusLossTimer.Tick+=delegate{
            popupFocusLossTimer.Stop();
            bool focused=focusGuard.IsFocused;
            bool protectedPopup=!focused && popupPointerInteraction && (optionsExpanded || modelMenuExpanded);
            if(!focused && !protectedPopup){if(referencePopup!=null)referencePopup.Dismiss();if(!dragging && !resizing){CloseOptionsViewportForWindowAction();CollapseEditor();}}
            Post(new{taskbarFocused=focused,popupInteractionProtected=protectedPopup});
        };
        focusGuard.FocusChanged+=delegate(bool active){
            taskbarOpacity.SetActive(true);taskbarRestPolicy.Reset();
            if(active){popupFocusLossTimer.Stop();Post(new{taskbarFocused=true,popupInteractionProtected=false});return;}
            // FocusGuard polls on a timer; give the WebView's pointerdown
            // message one short UI-loop turn to arrive before collapsing a
            // scrollbar popup. A genuine app switch still closes promptly.
            if(optionsExpanded || modelMenuExpanded){popupFocusLossTimer.Stop();popupFocusLossTimer.Start();return;}
            if(referencePopup!=null)referencePopup.Dismiss();if(!dragging && !resizing){CloseOptionsViewportForWindowAction();CollapseEditor();}
            Post(new{taskbarFocused=false,popupInteractionProtected=false});
        };
        Text="DesignFlow Link";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
        Width=TaskbarSizing.DefaultWidth;Height=264;MinimumSize=new Size(TaskbarSizing.MinimumWidth,100);StartPosition=FormStartPosition.Manual;
        BackColor=Color.FromArgb(30,30,30);web.Dock=DockStyle.Fill;web.DefaultBackgroundColor=BackColor;web.AllowExternalDrop=true;if(startupMode.UseWebView)Controls.Add(web);
        Directory.CreateDirectory(folder);Directory.CreateDirectory(Path.Combine(folder,"temp"));Directory.CreateDirectory(Path.Combine(folder,"outputs"));
        WindowStateLog("startup mode="+startupMode.Name+" diagnostic="+startupMode.IsDiagnostic);
        WindowStateLog("native DPI "+Program.DpiInitialization);
        Load += async delegate { await Initialize(); };
        timer.Tick += Tick;
        restTimer.Tick+=delegate{ObserveTaskbarRest();ObserveTaskbarClose();PlacementPulse();ObserveCanvasIndicators();};restTimer.Start();
        SizeChanged += delegate{ApplyAppearance();};
        RegionChanged += delegate{SurfaceTrace("clip");};
        VisibleChanged += delegate{SurfaceTrace("visible");};
        LocationChanged+=delegate{if(!committingTaskbarBounds)PostMaterialOrigin();};
        web.SizeChanged += delegate{ApplyAppearance();};
        web.HandleCreated += delegate{ApplyAppearance();};
        DpiChanged += delegate{ApplyAppearance();};
        web.DpiChangedAfterParent += delegate{ApplyAppearance();};
        dragTimer.Tick += delegate{if(resizing)MoveResize();else MoveDrag();if(GetAsyncKeyState(1)>=0){dragging=false;resizing=false;dragTimer.Stop();SavePanelState();if(!focusGuard.IsFocused)CollapseEditor();}};
        FormClosed += delegate(object sender,FormClosedEventArgs e) {WindowStateLog("closed: "+e.CloseReason);ReleaseResources();};
    }
    // UI messages arrive in order. Preserve that order on the thread pool,
    // including a clear following a large import or a read during reload.
    Task referenceIO=Task.FromResult(true);
    Task SaveReferences(Dictionary<string,object> snapshot){
        var task=referenceIO.ContinueWith(_=>ReferenceDraft.Save(folder,snapshot),TaskScheduler.Default);
        referenceIO=task;return task;
    }
    Task<object[]> LoadReferences(){
        var task=referenceIO.ContinueWith(_=>ReferenceDraft.Load(folder),TaskScheduler.Default);
        referenceIO=task;return task;
    }
    void ReleaseResources(){
        lock(bridgeRequestsLock){
            if(resourcesReleased)return;
            resourcesReleased=true;releasingResources=true;closing=true;
        }
        try{
            ReleaseResource("bridge.waiters",()=>{lock(bridgeRequestsLock){foreach(var request in bridgeRequests)request.TrySetException(new Exception("RECAST 正在关闭，请稍后重试。"));bridgeRequests.Clear();}});
            ReleaseResource("timer.stop",()=>timer.Stop());
            ReleaseResource("drag-timer.stop",()=>dragTimer.Stop());
            ReleaseResource("generation.cancel",()=>{StopAllRuns();});
            ReleaseResource("layer-studio",()=>{if(layerStudio!=null && !layerStudio.IsDisposed)layerStudio.Dispose();});
            DisposeMoveRepair();
            ReleaseResource("image.processor",()=>{if(imageProcessor!=null)imageProcessor.Dispose();});
            ReleaseResource("image.waiters",()=>{foreach(var completion in normalizers.Values.ToArray())completion.TrySetCanceled();normalizers.Clear();});
            ReleaseResource("link.receive",()=>EndLinkReceive());
            ReleaseResource("properties.bridge",()=>{if(propertiesBridge!=null)propertiesBridge.Dispose();});
            ReleaseResource("properties.window",()=>{if(nativeProperties!=null)nativeProperties.Dispose();});
            ReleaseResource("chat",()=>{if(chat!=null)chat.Shutdown();});
            ReleaseResource("reference-draft",()=>{if(!referenceIO.IsCompleted && !referenceIO.Wait(3000))WindowStateLog("reference checkpoint still busy at shutdown");});
            ReleaseResource("reference-popup",()=>{if(referencePopup!=null)referencePopup.Dispose();});
            ReleaseResource("taskbar-close",()=>{if(taskbarClose!=null)taskbarClose.Dispose();});
            ReleaseResource("updates",()=>{if(pluginUpdates!=null)pluginUpdates.Dispose();});
            ReleaseResource("focus-guard",()=>{if(focusGuard!=null)focusGuard.Dispose();});
            ReleaseResource("opacity",()=>{if(taskbarOpacity!=null)taskbarOpacity.Dispose();});
            ReleaseResource("rest-timer.stop",()=>restTimer.Stop());
            ReleaseResource("rest-timer.dispose",()=>restTimer.Dispose());
            ReleaseResource("popup-timer.stop",()=>popupFocusLossTimer.Stop());
            ReleaseResource("popup-timer.dispose",()=>popupFocusLossTimer.Dispose());
            ReleaseResource("api",()=>api.Dispose());
            // A dead controller may throw before WebView2 marks itself disposed.
            // Detach only during shutdown so Form.Dispose cannot retry the same
            // broken child and abort disposal of its remaining controls.
            ReleaseResource("webview.detach",()=>{if(web.Parent!=null)web.Parent.Controls.Remove(web);});
            ReleaseResource("webview.dispose",()=>web.Dispose());
            ReleaseResource("timer.dispose",()=>timer.Dispose());
            ReleaseResource("drag-timer.dispose",()=>dragTimer.Dispose());
        }finally{releasingResources=false;}
    }
    void ReleaseResource(string step,Action release){
        try{release();}
        catch(Exception ex){WindowStateLog("cleanup failed ["+step+"]: "+SafeLog.Error(ex));}
    }
    protected override void Dispose(bool disposing){if(disposing){if(releasingResources)return;ReleaseResources();}base.Dispose(disposing);}
    string materialWindowTitle="";
    int materialViewRevision;
    void UpdateBridgeActivity(){
        if(photoshop!=IntPtr.Zero && !placing && !capturingReference && !PhotoshopScriptGate.Executing){
            var title=PhotoshopWindow.Title(photoshop);
            if(title!=materialWindowTitle){
                bool switched=DocumentTitleKey(title)!=DocumentTitleKey(materialWindowTitle);
                materialWindowTitle=title;materialViewRevision++;
                if(switched && initialized)Post(new{canvasMaterial=new{clear=true}});
            }
        }
        int pendingCount=results.Count(r=>r.Pending);
        if(focusGuard.WatchPlacement!=(pendingCount>0)){
            focusGuard.Motion.Reset();focusGuard.WatchPlacement=pendingCount>0;
            TraceReturn(pendingCount>0?"pending":"idle");
        }
        Volatile.Write(ref bridgeActivitySnapshot,new{busy=job!=null,capturingReference=capturingReference,placing=placing,photoshopExecuting=PhotoshopScriptGate.Executing,pending=pendingCount,stage=stage,returnWait=pendingCount>0?returnWait:"",taskbarWidth=Width,taskbarHeight=Height,materialViewRevision=materialViewRevision});
        if(pluginUpdates!=null && !closing && lastPostedUpdateIdle!=UpdateIdle){lastPostedUpdateIdle=UpdateIdle;PostPluginUpdate();}
    }
    string FilePath(string name) { return Path.Combine(folder,name); }
    string ResultPath(FillResult result) { return ResultStorage.PathFor(FilePath("outputs"),result); }
    void WindowStateLog(string state){if(lastWindowState==state)return;lastWindowState=state;try{string path=FilePath("window.log");if(File.Exists(path) && new FileInfo(path).Length>256*1024)File.WriteAllText(path,"");File.AppendAllText(path,DateTime.Now.ToString("s")+" "+state+Environment.NewLine);}catch(IOException){}catch(UnauthorizedAccessException){}}
    internal static void AtomicWrite(string file,string text) {
        AtomicCommit(file,temp=>File.WriteAllText(temp,text,Encoding.UTF8));
    }
    internal static void AtomicCommit(string file,Action<string> writeTemp) {
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            writeTemp(temp);
            if(!File.Exists(file)){File.Move(temp,file);return;}
            try{File.Replace(temp,file,null);}
            catch(IOException){
                // Same-volume atomic rename is a fallback for ReplaceFile's
                // metadata-merge failure. Never delete the committed file:
                // a sharing violation must leave the old settings intact.
                if(!MoveFileEx(temp,file,9))throw new IOException("无法保存插件设置。",new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
            }
        }finally{if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    void SurfaceTrace(string reason){
        if(!initialized || closing)return;
        try{
            string path=FilePath("taskbar-surface.log");
            if(File.Exists(path) && new FileInfo(path).Length>128*1024)File.WriteAllText(path,"");
            File.AppendAllText(path,DateTime.Now.ToString("HH:mm:ss.fff")+" "+reason+" visible="+Visible+" resting="+taskbarResting+" options="+optionsExpanded+" model="+modelMenuExpanded+" bounds="+Bounds+" web="+web.Bounds+Environment.NewLine);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void SavePanelState(){try{var persisted=PanelOffsetForPersistence();AtomicWrite(FilePath("panel.json"),Json.Encode(new{autoRest=autoRest,pinned=pinned,positioned=positioned,x=persisted.X,y=persisted.Y,composerWidth=composerWidth,composerHeight=composerHeight}));}catch(IOException){WindowStateLog("could not save taskbar position");}catch(UnauthorizedAccessException){WindowStateLog("could not save taskbar position");}}
    bool CloseOptionsViewportForWindowAction(){
        if(!optionsExpanded && !modelMenuExpanded && optionsViewportHeight==0 && optionsOffsetDeltaY==0)return false;
        modelMenuExpanded=false;
        if(optionsOffsetDeltaY!=0)offset.Y-=optionsOffsetDeltaY;
        optionsExpanded=false;optionsOffsetDeltaY=0;optionsTopExtension=0;optionsViewportHeight=0;popupSurfaces=null;
        ResizeTaskbar();
        Post(new{optionsViewportExpanded=false,optionsMenuViewportOpen=false,modelMenuViewportOpen=false,optionsContentHeight=editorExpanded?Height:composerHeight,optionsContentTop=0,closeOptions=true});
        if(initialized)Tick(null,EventArgs.Empty);
        return true;
    }
    void SetPopupViewport(bool nextExpanded){
        if(pendingResting.HasValue)return; // finish the painted rest transition first
        // The caller updates its own menu flag before entering here.  Read
        // the committed native geometry instead of those new flags so an
        // open/close transition is detected in both directions.
        bool wasExpanded=optionsViewportHeight>0 || optionsOffsetDeltaY!=0;
        if(composerHeight>0 && !editorExpanded && wasExpanded!=nextExpanded && nextExpanded){
            Rectangle oldScreenBounds=RectangleToScreen(ClientRectangle);
            int oldTaskbarHeight=Height;
            var popupArea=Rectangle.Intersect(PhotoshopPanelHost.ClientScreenBounds(photoshop),Screen.FromHandle(photoshop).WorkingArea);
            if(popupArea.IsEmpty)popupArea=Screen.FromHandle(photoshop).WorkingArea;
            int topSpace=Math.Max(0,oldScreenBounds.Top-popupArea.Top-8),bottomSpace=Math.Max(0,popupArea.Bottom-oldScreenBounds.Bottom-8);
            // Model selection is an independent surface. Its usable height is
            // based on the work area, rather than the 170px composer height;
            // the quantity/options sheet keeps the compact legacy viewport.
            int popupContentHeight=modelMenuExpanded?Math.Max(composerHeight,620):composerHeight;
            int desiredHeight=TaskbarSizing.PopupViewportHeight(popupContentHeight,Math.Max(popupContentHeight,popupArea.Height-16));
            var geometry=TaskbarSizing.PopupViewport(oldTaskbarHeight,desiredHeight,topSpace,bottomSpace);
            optionsTopExtension=geometry.TopExtension;
            optionsOffsetDeltaY=-optionsTopExtension;
            optionsViewportHeight=oldTaskbarHeight+geometry.Height;
            popupSurfaces=null;
            offset.Y+=optionsOffsetDeltaY;
        }else if(optionsViewportHeight>0 && wasExpanded && !nextExpanded){
            offset.Y-=optionsOffsetDeltaY;optionsOffsetDeltaY=0;optionsTopExtension=0;optionsViewportHeight=0;popupSurfaces=null;
        }
        ResizeTaskbar();
        Post(new{optionsViewportExpanded=optionsViewportHeight>0,optionsContentHeight=editorExpanded?Height:composerHeight,optionsContentTop=optionsTopExtension,optionsAnchor="top",modelMenuViewportOpen=modelMenuExpanded,optionsMenuViewportOpen=optionsExpanded});
        Tick(null,EventArgs.Empty);
    }
    void MoveResize(){
        if(!resizing)return;
        var visible=Rectangle.Intersect(PhotoshopPanelHost.ClientScreenBounds(photoshop),Screen.FromHandle(photoshop).WorkingArea);
        var available=visible.IsEmpty?new Size(TaskbarSizing.MaximumWidth,TaskbarSizing.MaximumHeight):new Size(visible.Width-16,visible.Height-16);
        var next=TaskbarSizing.ResizeBounds(new Rectangle(resizeOrigin,resizeStartSize),resizeEdge,new Point(Cursor.Position.X-dragPointer.X,Cursor.Position.Y-dragPointer.Y),available);
        composerWidth=next.Width;composerHeight=next.Height;ResizeTaskbar();
        if(!visible.IsEmpty){var position=PhotoshopPanelHost.ClampPosition(visible,Screen.FromHandle(photoshop).WorkingArea,Size,next.Location);Location=embedded?PhotoshopPanelHost.ClientPosition(photoshop,position.X,position.Y):position;Rect rect;if(GetWindowRect(photoshop,out rect)){offset=new Point(position.X-rect.Left,position.Y-rect.Top);positioned=true;}}
    }
    void MoveDrag(){
        if(!dragging || pinned)return;Rect rect;if(!GetWindowRect(photoshop,out rect))return;
        Point cursor=Cursor.Position;
        var desired=new Point(dragPosition.X+cursor.X-dragPointer.X,dragPosition.Y+cursor.Y-dragPointer.Y);
        var client=embedded?PhotoshopPanelHost.ClientScreenBounds(photoshop):new Rectangle(rect.Left,rect.Top,rect.Right-rect.Left,rect.Bottom-rect.Top);
        Point position=PhotoshopPanelHost.ClampPosition(client,Screen.FromHandle(photoshop).WorkingArea,Size,desired);
        Location=embedded?PhotoshopPanelHost.ClientPosition(photoshop,position.X,position.Y):position;
        Point restingShift=taskbarResting?TaskbarSizing.RestingShift(normalTaskbarSize,Size):Point.Empty;
        offset=new Point(position.X-rect.Left-restingShift.X,position.Y-rect.Top-restingShift.Y);positioned=true;
    }
    ProfileFile<Dictionary<string,object>> configFile;
    ProfileFile<List<FillResult>> historyFile;
    readonly List<FillResult> unavailableResults=new List<FillResult>();
    void SetPreference(string key,object value){
        var next=new Dictionary<string,object>(settings);next[key]=value;
        configFile.SaveChecked(Json.Encode(next));settings=next;
    }
    void LoadData() {
        ReadRunDrafts();
        configFile=new ProfileFile<Dictionary<string,object>>(FilePath("settings.json"),ProfileData.Settings,AtomicWrite,WindowStateLog);
        bool damagedHistory=false;
        historyFile=new ProfileFile<List<FillResult>>(FilePath("results.json"),text=>{
            bool damaged;var parsed=ProfileData.ReadHistory(text,out damaged);
            if(damaged && !damagedHistory){
                AtomicWrite(FilePath("results.damaged-"+Guid.NewGuid().ToString("N")+".json"),text);
                damagedHistory=true;
            }
            return parsed;
        },AtomicWrite,WindowStateLog,items=>items.Count==0);
        // A backup may reference an older API host. Never attach the current key to it.
        settings=configFile.Load(settings,ProfileData.RecoverSettings);
        ModelCatalog.ApplyDefaults(settings);
        try{if(File.Exists(FilePath("panel.json"))){var panel=Json.Object(File.ReadAllText(FilePath("panel.json")));pinned=Json.Bool(panel,"pinned");autoRest=Json.Bool(panel,"autoRest",true);composerWidth=TaskbarSizing.Width(Convert.ToInt32(Json.Str(panel,"composerWidth",TaskbarSizing.DefaultWidth.ToString())));composerHeight=TaskbarSizing.Height(Convert.ToInt32(Json.Str(panel,"composerHeight",TaskbarSizing.DefaultHeight.ToString())));int x=Convert.ToInt32(panel["x"]),y=Convert.ToInt32(panel["y"]);if(Math.Abs((long)x)<200000 && Math.Abs((long)y)<200000){offset=new Point(x,y);positioned=Json.Bool(panel,"positioned");}}}catch(Exception ex){WindowStateLog("panel read: "+SafeLog.Error(ex));}
        try { if(Json.Bool(settings,"remember") && File.Exists(FilePath("credential.bin")))apiKey=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FilePath("credential.bin")),null,DataProtectionScope.CurrentUser)); }catch(Exception ex){WindowStateLog("credential read: "+SafeLog.Error(ex));phase="已保存的密钥无法读取，请在设置中重新填写。";}
        var history=historyFile.Load(new List<FillResult>(),ProfileData.RecoverHistory);
        bool stoppedOnLoad=false,stopWriteFailed=false;
        foreach(var item in history){
            bool available=File.Exists(ResultPath(item));
            if(item.Pending && (Json.Bool(item.Meta,"placementStarted") || !available)){
                PendingPlacement.Stop(item,"needs-review");stoppedOnLoad=true;
            }
            if(available)results.Add(item);
            else unavailableResults.Add(item);
        }
        if(PendingPlacement.NormalizeSharedQueue(history))stoppedOnLoad=true;
        // Persist the stop even if every output is temporarily offline. A file
        // appearing later does not prove its contents are safe to auto-place.
        if(stoppedOnLoad){
            try{historyFile.Save(history);}
            catch(Exception error){stopWriteFailed=true;WindowStateLog("placement stop checkpoint: "+SafeLog.Error(error));}
        }
        var restored=results.LastOrDefault(r=>r.Pending)??results.LastOrDefault(PendingPlacement.Paused);
        if(restored!=null){
            lastRun.currentBatchId=VariantGallery.BatchKey(restored);
            var group=results.Where(r=>VariantGallery.BatchKey(r)==lastRun.currentBatchId).ToArray();
            lastRun.batchSaved=group.Length;lastRun.batchTotal=Math.Max(group.Length,Convert.ToInt32(Json.Str(restored.Meta,"variantCount","1")));
            phase=restored.Pending?"有生成结果待自动载入原文档":"有回填失败的结果已暂停，可在任务中重试";stage=restored.Pending?"waiting":"partial";
        }

        if(restored==null && history.Any(r=>Json.Str(r.Meta,"placementState")=="needs-review"))phase="历史结果需核对 · 为避免重复写入已暂停回填";
        if(damagedHistory && !historyFile.Blocked){
            phase=restored==null || !restored.Pending?"已隔离损坏的记录，原文件已保留":"已隔离损坏的记录，其余结果继续自动回填";
            stage=restored==null?"saved":restored.Pending?"waiting":"partial";
        }
        if(historyFile.Recovered){phase="已从备份恢复历史，未自动回填，请核对结果。";stage="saved";}
        if(stopWriteFailed)phase="已暂停可疑回填，但未能保存暂停状态，请检查历史目录写入权限。";
        if(configFile.Recovered)phase="已从备份恢复设置，请核对接口地址并重新填写密钥。";
        if(configFile.Blocked || historyFile.Blocked){phase=(configFile.Blocked?"设置":"历史记录")+"无法读取，已保留原文件。请检查权限或恢复备份后重启插件。";stage="error";}
    }
    void SaveResults() {
        if(results.Count==0)return;
        if(unavailableResults.Count==0){historyFile.Save(results);return;}
        var ids=new HashSet<string>(results.Select(r=>r.Id));
        historyFile.Save(results.Concat(unavailableResults.Where(r=>!ids.Contains(r.Id))).ToList());
    }
    VariantGalleryView GalleryView(string batchId=null){
        if(gallery==null)gallery=new VariantGallery(FilePath("outputs"));
        var view=gallery.Build(results,batchId??galleryBatchId);galleryBatchId=view.batchId;return view;
    }
    bool PropertiesLocked {get{return capturingReference || placing || PhotoshopScriptGate.Executing || (job!=null && (stage=="capture" || stage=="canvas"));}}
    object PropertiesView(Dictionary<string,object> context){if(gallery==null)gallery=new VariantGallery(FilePath("outputs"));var view=Json.Object(Json.Encode(LayerProperties.View(results,context,gallery,!PropertiesLocked)));view["uiAppearance"]=InterfacePreferences.Get(folder);view["uiTheme"]=InterfacePreferences.GetTheme(folder);return view;}
    Dictionary<string,object> lastPropertiesContext;
    DateTime propertiesContextReadAt=DateTime.MinValue;
    string lastPropertiesPsTitle="";
    bool wasOwnPropertiesForeground;
    object ReadPropertiesContext(bool passive=true,bool force=false){
        if(!initialized || PropertiesLocked)return new{contextPending=true};
        if(!startupMode.AllowPhotoshopReads)return null;
        // Network generation is not a Photoshop transaction. Never poll DoJavaScript
        // periodically while the user works in Photoshop (it flickers PS's contextual taskbar).
        // Only query ActiveLayerInfo on explicit force, first load, PS window title change,
        // or when focus enters the RECAST Properties window.
        IntPtr foreground=GetForegroundWindow();
        bool ownProperties=nativeProperties!=null && nativeProperties.OwnsForeground(foreground);
        bool enteredProperties=ownProperties && !wasOwnPropertiesForeground;
        wasOwnPropertiesForeground=ownProperties;
        if(foreground==Handle || ownProperties || PhotoshopRedrawScope.PhotoshopForeground(foreground,photoshop,(uint)photoshopPid)){
            string psTitle=PhotoshopWindow.Title(photoshop)??"";
            bool titleChanged=psTitle.Length>0 && psTitle!=lastPropertiesPsTitle;
            bool needRead=force || lastPropertiesContext==null || titleChanged || enteredProperties;
            if(!needRead)return lastPropertiesContext;
            if(passive && !ownProperties && (sceneModal || canvasRead!=null || !IsWindowEnabled(photoshop) || (lastPropertiesContext!=null && PropertiesReadPolicy.Defer(true,IdleMilliseconds())) || !PhotoshopEditingState.CanReadActiveLayer((uint)photoshopPid)))return new{contextDeferred=true};
            if(ownProperties && (sceneModal || canvasRead!=null || !IsWindowEnabled(photoshop)))return lastPropertiesContext??(object)new{contextPending=true};
            try{lastPropertiesContext=FillCapture.ActiveLayerInfo();propertiesContextReadAt=DateTime.UtcNow;lastPropertiesPsTitle=psTitle;}
            catch(PhotoshopBusyException){return lastPropertiesContext??(object)new{contextPending=true};}
            return lastPropertiesContext;
        }
        return lastPropertiesContext??(object)new{contextPending=true};
    }
    Task<object> PropertiesRequest(string path,Dictionary<string,object> data){
        var task=new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock(bridgeRequestsLock){
            if(closing || IsDisposed){task.SetException(new Exception("RECAST 正在关闭，请稍后重试。"));return task.Task;}
            bridgeRequests.Add(task);
        }
        try{BeginInvoke((Action)async delegate{bool propertiesWrite=false;try{
            if(task.Task.IsCompleted)return;
            if(closing || IsDisposed)throw new Exception("RECAST 正在关闭，请稍后重试。");
            if(preparingUpdate && path!="/v1/view")throw new Exception("插件正在准备更新，请稍后重试。");
            var context=data.ContainsKey("context")?data["context"] as Dictionary<string,object>:null;
            if(path=="/v1/material"){
                if(!initialized || web.CoreWebView2==null)throw new Exception("界面准备中");
                if(data.ContainsKey("viewRevision") && Convert.ToInt32(data["viewRevision"])!=materialViewRevision)throw new Exception("画布视图已变化");
                PostMaterialOrigin();Post(new{canvasMaterial=data});task.TrySetResult(true);return;
            }
            if(path=="/v1/context" && data.ContainsKey("displayRequest")){
                task.TrySetResult(await DisplayRequest(data));return;
            }
            if(path=="/v1/context" && data.ContainsKey("canvasSignal")){
                ReceiveCanvasSignal(data);task.TrySetResult(true);return;
            }
            if(path=="/v1/context"){
                bool native=Json.Str(data,"panelRevision")==PropertiesBridge.NativeCandidateRuntime;
                // Legacy panels did not label timer refreshes. When a panel
                // explicitly sends passive:false (user clicked a variant card),
                // honor it immediately so clicking never drops behind input-idle defer.
                bool explicitPassive=data.ContainsKey("passive");
                bool passive=explicitPassive?Json.Bool(data,"passive",true):PropertiesReadPolicy.PassiveContext(native,false);
                task.TrySetResult(ReadPropertiesContext(passive,!passive));return;
            }
            if(path=="/v1/view"){
                // Cached UXP runtimes send generation:true without a context.
                // Resolve their actual layer instead of replacing it with the
                // newest batch. Never make that unbound batch a selectable view.
                if(context==null){var read=ReadPropertiesContext(true);if(read==null){task.TrySetResult(PropertiesView(null));return;}context=read as Dictionary<string,object>;
                    if(context==null){var waiting=Json.Object(Json.Encode(PropertiesView(lastPropertiesContext)));waiting["canSelect"]=false;waiting["contextPending"]=true;waiting["hint"]="正在等待 PS 就绪…";task.TrySetResult(waiting);return;}}
                var layerView=Json.Object(Json.Encode(PropertiesView(context)));
                if(PropertiesLocked){layerView["contextPending"]=true;layerView["hint"]="正在等待 PS 就绪…";}
                string runtime=Json.Str(data,"panelRevision");
                if(job!=null && (runtime=="paged-cards-0145" || runtime=="static-cards-0344")){
                    layerView["canSelect"]=false;layerView["hint"]="PS 缓存的旧属性栏在生成期间无法切换；请空闲后重新加载新版属性栏。";
                }
                task.TrySetResult(layerView);return;
            }
            if(path=="/v1/preview"){
                // Resolve a known result only. No paths supplied by the panel,
                // no Photoshop reads, document activation or selection writes.
                var previewResult=results.FirstOrDefault(r=>r.Id==Json.Str(data,"resultId") && !r.Pending);
                if(previewResult==null)throw new Exception("这个方案的预览尚未就绪。");
                string previewFile=ResultPath(previewResult);var previewMeta=new Dictionary<string,object>(previewResult.Meta);
                if(Json.Bool(data,"unprotected") && Json.Bool(previewMeta,"hasFullOutpaint")){
                    previewFile=Path.ChangeExtension(previewFile,".full.png");
                    if(!File.Exists(previewFile))throw new Exception("完整扩图已移动或删除。");
                }
                if(Json.Bool(data,"original")){
                    task.TrySetResult(await Task.Run(()=>VariantPreview.OriginalPreview(previewFile,previewMeta)));return;
                }
                task.TrySetResult(await Task.Run(()=>VariantPreview.FullPreview(previewFile,previewMeta)));return;
            }
            if(path=="/v1/reuse"){
                if(!initialized)throw new Exception("RECAST 正在准备界面，请稍候。");
                var reuseResult=results.FirstOrDefault(r=>r.Id==Json.Str(data,"resultId"));
                if(reuseResult==null)throw new Exception("找不到该方案的提示词记录。");
                string text=(reuseResult.Instruction??"").Trim();
                if(text.Length==0)throw new Exception("该方案没有记录可复用的提示词。");
                if(taskbarResting){taskbarResting=false;ResizeTaskbar();}
                Post(new{reusePrompt=text,reuseModel=Json.Str(reuseResult.Meta,"requestedModel")});
                task.TrySetResult(new{ok=true});return;
            }
            if(path=="/v1/upscale4k"){
                if(!initialized)throw new Exception("RECAST 正在准备界面，请稍候。");
                if(!startupMode.AllowPaidRequests)throw new Exception("启动隔离测试不提交生图或付费请求。");
                if(capturingReference || placing || !AcceptsNext)throw new Exception("已有读图、载入或生成任务正在执行，请稍后再试。");
                var baseResult=results.FirstOrDefault(r=>r.Id==Json.Str(data,"resultId") && !r.Pending);
                if(baseResult==null || PendingPlacement.Detached(baseResult))throw new Exception("找不到可安全升 4K 的方案，请先检查回填状态。");
                string baseFile=ResultPath(baseResult);
                if(!File.Exists(baseFile))throw new Exception("该方案图片已移动或删除，无法升 4K。");
                byte[] baseBytes=File.ReadAllBytes(baseFile);
                int baseW,baseH;
                using(var ms=new MemoryStream(baseBytes,false))using(var img=System.Drawing.Image.FromStream(ms,false,true)){baseW=img.Width;baseH=img.Height;}
                var upMeta=new Dictionary<string,object>(baseResult.Meta);
                upMeta["global"]=true;upMeta["expand"]=false;upMeta["autoExpand"]=false;upMeta["selection"]=false;
                upMeta["pixelWidth"]=baseW;upMeta["pixelHeight"]=baseH;
                foreach(string k in new[]{"batchId","variant","variantCount","layerId","containerFile","containerCompName","containerCompId","fullCompId","containerSelectedComp","layerMode","containerFormat","placementState","autoClaimed","sharedRevision","creationId"})upMeta.Remove(k);
                string inheritedMask=Path.GetFileName(VariantPreview.RequireMask(ResultPath(baseResult),baseResult.Meta));
                if(inheritedMask.Length>0){
                    if(!String.Equals(Path.GetDirectoryName(Path.GetFullPath(baseFile)).TrimEnd(Path.DirectorySeparatorChar),ResultStorage.DirectoryFor(settings,folder).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))
                        throw new Exception("已切换结果目录，无法安全继承原蒙版。请先切回原结果目录，未提交升 4K。");
                    upMeta["inheritedLayerMaskFile"]=inheritedMask;
                }
                string emptyMask;
                using(var editable=new System.Drawing.Bitmap(Math.Max(1,Math.Min(baseW,64)),Math.Max(1,Math.Min(baseH,64))))
                using(var ms=new MemoryStream()){editable.Save(ms,System.Drawing.Imaging.ImageFormat.Png);emptyMask=ApiClient.DataUrl(ms.ToArray());}
                var frozen=new Dictionary<string,object>{{"meta",upMeta},{"image",ApiClient.DataUrl(baseBytes)},{"mask",emptyMask},{"preview",""}};
                var upSettings=new Dictionary<string,object>(settings);
                upSettings["resolution"]="4K";upSettings["flowithSize"]="4k";upSettings["designflowSize"]="4K";
                string origInst=string.IsNullOrWhiteSpace(baseResult.Instruction)?"":baseResult.Instruction.Trim();
                string upPrompt="保持当前画面的主体结构、构图、色彩、光影和标识细节完全不变，仅进行 4K 超清质感精修，大幅提升材质纹理清晰度、微细节与边缘锐度，不新增或删改任何原有内容。"+(origInst.Length>0?"（原创作意图参考："+origInst+"）":"");
                var upData=new Dictionary<string,object>{{"prompt",upPrompt},{"mode","auto"},{"count","1"},{"countExplicit",true},{"promptMode","direct"}};
                var _=RunGeneration(upData,frozen,"",null,upSettings,null,default(CancellationToken),null).ContinueWith(t=>{
                    if(t.IsFaulted && t.Exception!=null)try{BeginInvoke((Action)(()=>Status("升 4K 失败："+t.Exception.GetBaseException().Message,"error")));}catch{}
                });
                task.TrySetResult(new{started=true,resolution="4K"});return;
            }
            if(!initialized)throw new Exception("RECAST 正在准备界面，请稍候。");
            if(!startupMode.AllowPhotoshopReads)throw new Exception("启动隔离测试不访问 Photoshop 文档。");
            if(PropertiesLocked)throw new Exception("PS 正在读图或载入，完成后即可切换方案。");
            // Hold the same placement lease across validation, container update
            // and result bookkeeping, including COM's STA message pumping.
            CheckManualSwitch();
            propertiesWrite=true;placing=true;UpdateBridgeActivity();
            var current=FillCapture.ActiveLayerInfo();
            var chosen=LayerProperties.Choose(results,context,current,Json.Str(data,"resultId"));
            if(!File.Exists(ResultPath(chosen)))throw new Exception("方案文件已移动或删除，未改动画面。");
            string batch=VariantGallery.BatchKey(chosen);
            var siblings=results.Where(r=>VariantGallery.BatchKey(r)==batch).ToArray();
            var meta=new Dictionary<string,object>(chosen.Meta);meta["expectedContext"]=current;foreach(string k in new[]{"docId","docName","docWidth","docHeight"})meta[k]=current[k];
            if(BatchLayer.Single(chosen.Meta)){
                bool raw=Json.Bool(data,"unprotected") && Json.Bool(meta,"hasFullOutpaint");
                string choiceFile=ResultPath(chosen);
                if(raw){choiceFile=Path.ChangeExtension(choiceFile,".full.png");meta["containerCompName"]=Json.Str(meta,"containerCompName")+" Full";}
                if(!File.Exists(choiceFile))throw new Exception("扩图文件已移动或删除。原图层未更改。");
                BatchLayer.Apply(choiceFile,meta,Convert.ToInt32(current["layerId"]),LayerProperties.AllowedFiles(siblings),append:raw?null:VariantGallery.AppendInputs(chosen,siblings,ResultPath));
                // A recovered standalone result acquires its comp lazily. Keep
                // that identity, without replacing its original document target.
                if(meta.ContainsKey("containerCompId"))chosen.Meta[raw?"fullCompId":"containerCompId"]=meta["containerCompId"];
            }
            else FillCapture.SelectVariant(meta,siblings.Where(PendingPlacement.Loaded).Select(r=>new Dictionary<string,object>{{"id",r.Id},{"file",r.File},{"layerId",r.Meta.ContainsKey("layerId")?r.Meta["layerId"]:0}}).ToArray(),chosen.Id);
            BatchLayer.RecordRevision(siblings,ResultPath(chosen),chosen.Meta);
            PendingPlacement.Applied(chosen);
            LayerProperties.RememberChoice(siblings,chosen,current,Json.Bool(data,"unprotected"));
            foreach(var sibling in siblings)sibling.Selected=sibling.Id==chosen.Id;SaveResults();
            propertiesContextReadAt=DateTime.MinValue;
            var selectedContext=FillCapture.ActiveLayerInfo();lastPropertiesContext=selectedContext;propertiesContextReadAt=DateTime.UtcNow;lastPropertiesPsTitle=PhotoshopWindow.Title(photoshop)??"";
            placing=false;propertiesWrite=false;UpdateBridgeActivity();
            if(job==null)Status("已切换到方案 "+VariantGallery.Number(chosen),"complete");
            task.TrySetResult(PropertiesView(selectedContext));
        }catch(Exception ex){task.TrySetException(ex);}finally{if(propertiesWrite){placing=false;lastPropertiesContext=null;propertiesContextReadAt=DateTime.MinValue;UpdateBridgeActivity();}lock(bridgeRequestsLock)bridgeRequests.Remove(task);}});}
        catch(InvalidOperationException){lock(bridgeRequestsLock)bridgeRequests.Remove(task);task.TrySetException(new Exception("RECAST 正在关闭，请稍后重试。"));}
        return task.Task;
    }
    void CheckManualSwitch(){
        if(sceneModal || composingText || (photoshop!=IntPtr.Zero && !IsWindowEnabled(photoshop)))throw new Exception("请先结束输入或关闭 Photoshop 对话框，再切换方案。");
    }
    VariantGalleryView SelectVariant(string resultId){
        CheckManualSwitch();
        if(!startupMode.AllowPhotoshopReads)throw new Exception("启动隔离测试不访问 Photoshop 文档。");
        if(capturingReference || (job!=null && stage!="generate" && stage!="download"))throw new Exception("PS 正在读图或载入，请稍后再切换方案。");
        var selected=results.FirstOrDefault(r=>r.Id==resultId);if(selected==null)throw new Exception("找不到这个方案。");
        if(PendingPlacement.Detached(selected))throw new Exception("原文档已关闭，已停止回填；生成图片保留在结果目录中。");
        if(!PendingPlacement.Selectable(selected))throw new Exception("请等待首张方案回填完成。");
        string session=Json.Str(selected.Meta,"photoshopSession");
        if(session.Length>0 && !Process.GetProcessesByName("Photoshop").Any(ps=>PhotoshopSession(ps)==session))throw new Exception("原 Photoshop 会话已结束，图片保留在结果目录。");
        var siblings=results.Where(r=>PendingPlacement.Selectable(r) && VariantGallery.BatchKey(r)==VariantGallery.BatchKey(selected)).ToArray();
        var entries=siblings.Select(r=>new Dictionary<string,object>{{"id",r.Id},{"file",r.File},{"layerId",r.Meta.ContainsKey("layerId")?r.Meta["layerId"]:0}}).ToArray();
        if(BatchLayer.Single(selected.Meta)){
            var binding=siblings.FirstOrDefault(r=>PendingPlacement.Loaded(r) && r.Meta.ContainsKey("layerId"));
            if(binding==null || Convert.ToInt32(binding.Meta["layerId"])<=0)throw new Exception("未找到已回填的结果层，请先检查首张回填状态。");
            int layerId=Convert.ToInt32(binding.Meta["layerId"]);
            BatchLayer.Apply(ResultPath(selected),selected.Meta,layerId,LayerProperties.AllowedFiles(siblings),append:VariantGallery.AppendInputs(selected,siblings,ResultPath));
            BatchLayer.RecordRevision(siblings,ResultPath(selected),selected.Meta);
            PendingPlacement.Applied(selected);
            foreach(var sibling in siblings){sibling.Selected=sibling.Id==selected.Id;sibling.Meta["layerId"]=layerId;}
        }else{
            var resolved=FillCapture.SelectVariant(selected.Meta,entries,selected.Id);
            foreach(var sibling in siblings){sibling.Selected=sibling.Id==selected.Id;if(resolved.ContainsKey(sibling.Id))sibling.Meta["layerId"]=resolved[sibling.Id];}
        }
        LayerProperties.RememberChoice(siblings,selected,selected.Meta);
        SaveResults();if(job==null)Status("已切换到方案 "+VariantGallery.Number(selected)+" · 在属性中比较","complete");else Status();return GalleryView(VariantGallery.BatchKey(selected));
    }
    async Task Initialize() {
        try {
            LoadData();
            InitializeUpdates();
            // Pick the initial native size before WebView requests the first layout.
            taskbarResting=TaskbarRestPolicy.StartCompact(autoRest,pinned,settingsExpanded);
            WindowStateLog("startup data loaded");
            ResizeTaskbar();
            ApplyAppearance();
            int bridgePort=PropertiesBridge.DefaultPort;string configuredPort=Environment.GetEnvironmentVariable("RECAST_PROPERTIES_PORT");if(configuredPort!=null)bridgePort=int.Parse(configuredPort);
            UpdateBridgeActivity();
            try{propertiesBridge=new PropertiesBridge(bridgePort,PropertiesRequest,()=>InterfacePreferences.Get(folder),()=>Volatile.Read(ref bridgeActivitySnapshot),()=>InterfacePreferences.GetTheme(folder));}catch(System.Net.Sockets.SocketException){WindowStateLog("properties panel port unavailable");}
            WindowStateLog("startup bridge ready");
            if(!startupMode.UseWebView)return;
            var environment=await WebViewRuntime.Create(FilePath("webview"));
            WindowStateLog("startup WebView environment ready");
            await web.EnsureCoreWebView2Async(environment);
            WindowStateLog("startup WebView controller ready");
            web.CoreWebView2.SetVirtualHostNameToFolderMapping("recast-panel.local",Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"web"),CoreWebView2HostResourceAccessKind.DenyCors);
            web.CoreWebView2.Settings.AreDevToolsEnabled=false;web.CoreWebView2.Settings.AreDefaultContextMenusEnabled=false;
            web.CoreWebView2.NewWindowRequested += delegate(object s,CoreWebView2NewWindowRequestedEventArgs e) { e.Handled=true; };
            web.CoreWebView2.NavigationStarting += delegate(object s,CoreWebView2NavigationStartingEventArgs e) { if(!e.Uri.StartsWith("https://recast-panel.local/",StringComparison.OrdinalIgnoreCase))e.Cancel=true; };
            web.CoreWebView2.WebMessageReceived += OnMessage;
            web.Source=new Uri("https://recast-panel.local/index.html");
            WindowStateLog("startup page navigation begun");
            StartFlowithVerification();
            timer.Start();Tick(null,EventArgs.Empty);
        }catch(Exception ex){File.AppendAllText(FilePath("startup.log"),DateTime.Now+" initialize: "+SafeLog.Error(ex)+Environment.NewLine);closing=true;Close();}
    }
    void PostMaterialOrigin(){
        if(!initialized || !web.IsHandleCreated)return;
        var p=web.PointToScreen(Point.Empty);Post(new{glassOrigin=new[]{p.X,p.Y},taskbarRenderPlane=taskbarRenderPlane,taskbarRenderContentTop=taskbarRenderTop,taskbarRenderContentHeight=taskbarRenderContentHeight,taskbarRenderRestLeft=(normalTaskbarSize.Width-TaskbarSizing.RestingSize(DeviceDpi).Width)/2,taskbarRenderRestTop=taskbarRenderTop+taskbarRenderContentHeight-TaskbarSizing.RestingSize(DeviceDpi).Height,taskbarRenderRestWidth=TaskbarSizing.RestingSize(DeviceDpi).Width,taskbarRenderRestHeight=TaskbarSizing.RestingSize(DeviceDpi).Height});
    }
    void Post(object value) {
        if(closing || IsDisposed)return;
        if(web.IsDisposed){RetireWebView();return;}
        try{if(web.CoreWebView2!=null)web.CoreWebView2.PostWebMessageAsJson(Json.Encode(value));}
        catch(InvalidOperationException ex){WindowStateLog("WebView post failed: "+SafeLog.Error(ex));RetireWebView();}
    }
    void InitializeUpdates(){
        pluginUpdates=new UpdateService(AppDomain.CurrentDomain.BaseDirectory,folder,BuildInfo.Version);
        pluginUpdates.Changed+=delegate{
            if(closing || IsDisposed || !IsHandleCreated)return;
            try{BeginInvoke((Action)PostPluginUpdate);}catch(InvalidOperationException){}
        };
        try{
            string path=FilePath("updates/ui-restore.json");
            if(File.Exists(path)){
                var restored=Json.Object(File.ReadAllText(path,Encoding.UTF8));
                if(Json.Bool(restored,"pending") && String.Equals(UpdatePackage.FullPath(Json.Str(restored,"target")),UpdatePackage.FullPath(AppDomain.CurrentDomain.BaseDirectory),StringComparison.OrdinalIgnoreCase)){
                    restoredUpdateUi=restored;settingsExpanded=Json.Bool(restored,"settingsExpanded");
                    restored["pending"]=false;AtomicWrite(path,Json.Encode(restored));
                }
            }
        }catch(Exception){WindowStateLog("update UI restore checkpoint unavailable; keeping current state");}
    }
    CodexChatWindow EnsureChat(){
        if(chat==null || chat.IsDisposed){
            chat=new CodexChatWindow(folder,transfer=>{Post(new{promptFromChat=transfer.Prompt,referencesFromChat=transfer.References});},ChangeAppearance,GenerateFromChat,ChangeTheme,CaptureCurrentReference,CopyCurrentCanvas,CreationAction,()=>PropertiesLocked);
            chat.Notice+=notice=>Status(notice);
            chat.VisibleChanged+=delegate{Post(new{chatVisible=chat!=null && !chat.IsDisposed && chat.Visible});};
        }
        return chat;
    }
    internal bool UpdateIdle {
        get{return !closing && referenceIO.IsCompleted && job==null && !capturingReference && !placing && !PhotoshopScriptGate.Executing &&
            !results.Any(r=>r.Pending) && normalizers.Count==0 && chatGenerationRequest==null &&
            (chat==null || chat.IsDisposed || !chat.Busy);}
    }
    object PluginUpdateView(){
        var view=pluginUpdates==null?new Dictionary<string,object>{{"currentVersion",BuildInfo.Version},{"state","unconfigured"},{"status","更新服务尚未就绪"}}:Json.Object(Json.Encode(pluginUpdates.View()));
        // Display names are separate from the monotonic identifiers used by
        // UpdateService, signed manifests and rollback verification.
        string updateStatus=Json.Str(view,"status");
        foreach(string key in new[]{"currentVersion","latestVersion","stagedVersion"}){
            string internalVersion=Json.Str(view,key),label=BuildInfo.Display(internalVersion);
            view[key]=label;if(internalVersion.Length>0)updateStatus=updateStatus.Replace(internalVersion,label);
        }
        view["status"]=updateStatus;
        view["idle"]=UpdateIdle;view["installAllowed"]=UpdateIdle && !preparingUpdate;
        if(preparingUpdate){view["state"]="installing";view["status"]="正在验证安装包并准备重载插件…";}
        return view;
    }
    void PostPluginUpdate(){Post(new{pluginUpdate=PluginUpdateView()});}
    void RequireUpdateIdle(){
        if(!UpdateIdle)throw new Exception("请等待生图、回填、读图和聊天完成，并处理待载入结果后再更新。插件不会中断这些任务。");
    }
    async Task SaveUpdateDrafts(){
        SaveResults();SavePanelState();
        if(web.CoreWebView2!=null){
            string json=await web.CoreWebView2.ExecuteScriptAsync("(()=>{if(typeof window.aiFillUpdateSnapshot==='function')return window.aiFillUpdateSnapshot();const p=document.getElementById('prompt'),c=document.getElementById('count'),m=document.getElementById('mode'),w=document.getElementById('workflow');return{prompt:p?p.value:'',count:c?(c.dataset.requestedCount||c.value):'1',countExplicit:!!(c&&c.dataset.countExplicit==='true'),mode:m?m.value:'auto',workflow:w?w.value:''}})()");
            var draft=Json.Object(json);
            if(Json.Bool(draft,"busy"))throw new Exception("输入框仍在导入或处理图片，请完成后再更新。");
            if(Json.Bool(draft,"unsavedSettings"))throw new Exception("API 设置页有尚未保存的修改，请先保存设置后再安装更新。");
            AtomicWrite(FilePath("taskbar.json"),Json.Encode(MoveRepairDraft(draft)));
            if(draft.ContainsKey("references"))await SaveReferences(draft);
        }
        if(chat!=null && !chat.IsDisposed)await chat.SaveForUpdate();
    }
    async Task<object> PreparePluginUpdate(bool rollback){
        if(startupMode.IsDiagnostic)throw new Exception("启动隔离模式不能安装或回退真实插件。");
        return await PreparePluginUpdateCore(rollback);
    }
    async Task<object> PreparePluginUpdateCore(bool rollback){
        if(preparingUpdate)throw new Exception("插件更新已在准备中，请稍候。");
        if(pluginUpdates==null)throw new Exception("更新服务尚未就绪。");
        RequireUpdateIdle();
        string target=UpdatePackage.FullPath(AppDomain.CurrentDomain.BaseDirectory),stagePath,manifestPath=null;
        if(rollback){
            if(!pluginUpdates.CanRollback)throw new Exception("暂无可用的上一版备份。");
            var previous=UpdateJson.Object(File.ReadAllText(UpdatePackage.ChildPath(folder,"updates/last-install.json"),Encoding.UTF8));
            stagePath=UpdateJson.String(previous,"backupFolder",null);
        }else{
            stagePath=pluginUpdates.StagedZipPath;manifestPath=pluginUpdates.StagedManifestPath;
            if(String.IsNullOrEmpty(stagePath) || String.IsNullOrEmpty(manifestPath))throw new Exception("请先下载并验证更新包。");
        }
        preparingUpdate=true;Enabled=false;if(chat!=null && !chat.IsDisposed)chat.SetUpdateLock(true);
        dragging=false;resizing=false;dragTimer.Stop();PostPluginUpdate();
        try{
            await SaveUpdateDrafts();RequireUpdateIdle();
            string helper=UpdatePackage.ChildPath(target,"updates/RECAST-Updater.exe");
            if(!File.Exists(helper))throw new FileNotFoundException("插件包缺少独立更新程序，请重新解压完整插件包。");
            string operation=Guid.NewGuid().ToString("N"),runner=UpdatePackage.ChildPath(folder,"updates/runner/"+operation);
            Directory.CreateDirectory(runner);
            string copied=UpdatePackage.ChildPath(runner,"RECAST-Updater.exe"),planFile=UpdatePackage.ChildPath(runner,"plan.json"),readyFile=UpdatePackage.ChildPath(runner,"ready.json"),acceptanceFile=UpdatePackage.ChildPath(runner,"accepted.json");
            File.Copy(helper,copied,false);
            if(!UpdatePackage.HashEquals(UpdatePackage.FileHash(helper),UpdatePackage.FileHash(copied)))throw new IOException("独立更新程序复制校验失败。");
            using(var current=Process.GetCurrentProcess()){
                File.WriteAllText(planFile,UpdateJson.Serialize(new{target=target,profile=folder,stage=stagePath,manifest=manifestPath,
                    publicKeyXml=pluginUpdates.PublicKeyXml,repositoryUrl=pluginUpdates.Repository,parentPid=current.Id,
                    parentStartTicks=current.StartTime.ToUniversalTime().Ticks,rollback=rollback,readyFile=readyFile,
                    operationId=operation,acceptanceFile=acceptanceFile,waitForPhotoshopExit=true}),new UTF8Encoding(false));
            }
            // Run a private helper copy: the installed helper itself may be one
            // of the files in the signed update package and must remain unlocked.
            using(var helperProcess=Process.Start(new ProcessStartInfo(copied,"--plan \""+planFile+"\""){
                WorkingDirectory=runner,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden})){
                if(helperProcess==null)throw new IOException("无法启动独立更新程序。");
                var wait=Stopwatch.StartNew();
                while(!File.Exists(readyFile)){
                    if(helperProcess.HasExited)throw new IOException("独立更新程序在验证完成前退出，当前插件保持运行。");
                    if(closing || IsDisposed)throw new OperationCanceledException("插件窗口已关闭，未确认更新交接。");
                    if(wait.Elapsed>=UpdateHandshakeTimeout)throw new TimeoutException("独立更新程序验证超时，当前插件保持运行；稍后重试。");
                    await Task.Delay(150);
                }
                UpdatePackage.RejectReparsePoints(readyFile);
                if(new FileInfo(readyFile).Length>65536)throw new InvalidDataException("更新握手内容无效。");
                var ready=UpdateJson.Object(File.ReadAllText(readyFile,Encoding.UTF8));
                if(UpdateJson.String(ready,"operationId","")!=operation)throw new InvalidDataException("更新握手标识不匹配，当前插件保持运行。");
                if(UpdateJson.String(ready,"ok","")!="True")throw new IOException(UpdateJson.String(ready,"error","更新准备失败，当前插件保持运行。"));
                RequireUpdateIdle();
                var restore=new Dictionary<string,object>{{"pending",true},{"target",target},{"settingsExpanded",settingsExpanded},{"chatVisible",chat!=null && !chat.IsDisposed && chat.Visible}};
                if(chat!=null && !chat.IsDisposed){restore["chatX"]=chat.Left;restore["chatY"]=chat.Top;restore["chatWidth"]=chat.Width;restore["chatHeight"]=chat.Height;restore["chatPinned"]=chat.TopMost;}
                AtomicWrite(FilePath("updates/ui-restore.json"),Json.Encode(restore));
                AtomicWrite(acceptanceFile,UpdateJson.Serialize(new{operationId=operation,accept=true}));
                updateExitQueued=true;
                var view=Json.Object(Json.Encode(PluginUpdateView()));
                view["status"]=UpdateJson.String(ready,"waitingPhotoshop","")=="True"?"已验证更新。插件将退出；请保存作品并手动关闭 Photoshop，随后自动安装。":"已验证更新，正在重载插件…";
                return view;
            }
        }catch{
            preparingUpdate=false;Enabled=true;if(chat!=null && !chat.IsDisposed)chat.SetUpdateLock(false);
            PostPluginUpdate();throw;
        }
    }
    void ExitForPluginUpdate(){
        if(!updateExitQueued || !preparingUpdate || closing)return;
        closing=true;timer.Stop();dragTimer.Stop();
        WindowStateLog("verified update helper owns installation; closing host without closing Photoshop");
        try{if(chat!=null && !chat.IsDisposed)chat.Shutdown();Hide();Close();}finally{Application.ExitThread();}
    }
    void RetireWebView(){
        if(closing)return;closing=true;
        WindowStateLog("WebView unavailable; retiring the old host");
        try{ReleaseResources();Close();}finally{Application.ExitThread();}
    }
    void ApplyAppearance(){
        if(committingTaskbarBounds || closing || resourcesReleased || Disposing || IsDisposed)return;
        if(studioOpen){layerStudio.ClipWidgets();return;}
        if(web.IsDisposed){WindowStateLog("WebView appearance skipped: controller already disposed");RetireWebView();return;}
        bool rounded=InterfacePreferences.Get(folder)!="classic";
        cornerToolsEnabled=rounded;cornerToolsLight=InterfacePreferences.GetTheme(folder)=="light";
        var background=cornerToolsLight?Color.White:Color.FromArgb(30,30,30);
        if(BackColor!=background)BackColor=background;
        var webBackground=rounded?Color.Transparent:BackColor;
        try{if(web.DefaultBackgroundColor!=webBackground)web.DefaultBackgroundColor=webBackground;}
        catch(InvalidOperationException ex){WindowStateLog("WebView appearance failed: "+SafeLog.Error(ex));RetireWebView();return;}
        if(rounded && taskbarRenderPlane){
            // The composer is native geometry, never an optional asynchronous DOM
            // measurement. A late portal measurement must not clip it out.
            var surfaces=new List<RectangleF>();var radii=new List<float>();
            surfaces.Add(new RectangleF(0,taskbarResting?0:optionsTopExtension,ClientSize.Width,taskbarResting?ClientSize.Height:taskbarRenderContentHeight));radii.Add(25f*DeviceDpi/96f);
            if(!taskbarResting && optionsViewportHeight>0 && popupSurfaces!=null){surfaces.AddRange(popupSurfaces);radii.AddRange(popupSurfaceRadii);}
            // Keep Chromium's child clip fixed. Only the containing HWND owns
            // hit-test surfaces. Changing both regions invalidates the whole
            // redirected browser on each portal update.
            TaskbarCorners.ApplyOwnerSurfaces(this,web,surfaces.ToArray(),radii.ToArray());
        }else if(rounded && optionsViewportHeight>0){
            var surfaces=popupSurfaces??new[]{new RectangleF(0,optionsTopExtension,ClientSize.Width,composerHeight)};
            var radii=popupSurfaces==null?new[]{18f*DeviceDpi/96f}:popupSurfaceRadii;
            TaskbarCorners.ApplySurfaces(this,web,surfaces,radii);
        }else TaskbarCorners.Apply(this,web,rounded,DeviceDpi/96f);
    }
    void ResizeTaskbar(){
        if(studioOpen){FitStudio();return;}
        taskbarOpacity.SetReadingSurface(editorExpanded || settingsExpanded);
        taskbarOpacity.SetActive(true);
        bool composer=InterfacePreferences.Get(folder)!="classic";
        int popupHeight=optionsViewportHeight;
        var size=new Size(composer?composerWidth:820,settingsExpanded?640:composer?Math.Max(composerHeight,(optionsExpanded || modelMenuExpanded)?popupHeight:0):referencesExpanded?174:100);
        if(editorExpanded && composer && !settingsExpanded){var work=Screen.FromHandle(photoshop).WorkingArea;var visible=Rectangle.Intersect(PhotoshopPanelHost.ClientScreenBounds(photoshop),work);if(visible.IsEmpty)visible=work;size=TaskbarSizing.Expanded(composerWidth,composerHeight,visible.Width-16,visible.Height-16);}
        normalTaskbarSize=size;
        var minimumSize=taskbarResting?Size.Empty:new Size(composer?TaskbarSizing.MinimumWidth:620,100);
        var windowSize=taskbarResting?TaskbarSizing.RestingSize(DeviceDpi):size;
        // A popup changes BOTH the top and the height. Setting Size here and
        // Location in the next Tick exposes a short window at the old popup
        // top (and synchronously paints its empty background). Commit one
        // final rectangle instead; defer dock layout and clipping until it is
        // in place. The same path is used by editor/resting transitions.
        Point location=TaskbarLocation(windowSize);
        // Keep Chromium's render plane and composer coordinates unchanged
        // while opening/closing popups. The native viewport clips/translates
        // this already-painted plane; it no longer resizes the browser and
        // waits for a second, asynchronous CSS reflow on every menu click.
        bool plane=composer && !settingsExpanded && photoshop!=IntPtr.Zero;
        Rectangle contentBounds=new Rectangle(Point.Empty,windowSize);
        int contentTop=0,contentHeight=editorExpanded?size.Height:composerHeight;
        if(plane){
            var area=Rectangle.Intersect(PhotoshopPanelHost.ClientScreenBounds(photoshop),Screen.FromHandle(photoshop).WorkingArea);
            if(area.IsEmpty)area=Screen.FromHandle(photoshop).WorkingArea;
            var clientOrigin=PhotoshopPanelHost.ClientScreenBounds(photoshop).Location;
            var nativeScreen=embedded?new Point(clientOrigin.X+location.X,clientOrigin.Y+location.Y):location;
            var restShift=taskbarResting?TaskbarSizing.RestingShift(size,windowSize):Point.Empty;
            contentTop=Math.Max(0,Math.Min(Math.Max(0,area.Height-contentHeight),nativeScreen.Y-restShift.Y+optionsTopExtension-area.Top));
            contentBounds=new Rectangle(-restShift.X,optionsTopExtension-contentTop-restShift.Y,size.Width,Math.Max(contentHeight,area.Height));
        }
        bool renderChanged=taskbarRenderPlane!=plane || taskbarRenderTop!=contentTop || taskbarRenderContentHeight!=contentHeight;
        taskbarRenderPlane=plane;taskbarRenderTop=contentTop;taskbarRenderContentHeight=contentHeight;
        if((embedded?TaskbarBoundsCommit.ChildBounds(this):Bounds)!=new Rectangle(location,windowSize) || web.Bounds!=contentBounds || renderChanged){
            committingTaskbarBounds=true;SuspendLayout();
            try{
                // Setting a nonzero minimum on the 40px resting HWND first
                // grows it at its OLD location before our atomic rectangle.
                if(MinimumSize!=Size.Empty)MinimumSize=Size.Empty;
                web.Dock=plane?DockStyle.None:DockStyle.Fill;
                if(plane){
                    TaskbarBoundsCommit.Set(this,new Rectangle(location,windowSize));
                    TaskbarBoundsCommit.Set(web,contentBounds);
                }else{
                    SetBounds(location.X,location.Y,windowSize.Width,windowSize.Height,BoundsSpecified.All);
                    web.Bounds=contentBounds;
                }
                // Native-parented Forms still have Control.Parent == null.
                // MinimumSize's setter re-applies their screen-coordinate
                // Bounds as parent-client coordinates, moving the whole bar
                // again and erasing it. Custom resize already clamps through
                // TaskbarSizing; retain the WinForms minimum only off-plane.
                if(!plane && MinimumSize!=minimumSize)MinimumSize=minimumSize;
            }
            finally{ResumeLayout(true);committingTaskbarBounds=false;}
            ApplyAppearance();
            if(plane)TaskbarBoundsCommit.Invalidate(this);
            PostMaterialOrigin();SurfaceTrace("geometry");
        }
    }
    Point TaskbarLocation(Size size){
        Rect rect;
        if(dragging || resizing || !positioned || photoshop==IntPtr.Zero || !GetWindowRect(photoshop,out rect))return Location;
        var work=Screen.FromHandle(photoshop).WorkingArea;
        var shift=taskbarResting?TaskbarSizing.RestingShift(normalTaskbarSize,size):Point.Empty;
        var desired=new Point(rect.Left+offset.X+shift.X,rect.Top+offset.Y+shift.Y);
        var client=embedded?PhotoshopPanelHost.ClientScreenBounds(photoshop):new Rectangle(rect.Left,rect.Top,rect.Right-rect.Left,rect.Bottom-rect.Top);
        var clamped=PhotoshopPanelHost.ClampPosition(client,work,size,desired);
        return embedded?PhotoshopPanelHost.ClientPosition(photoshop,clamped.X,clamped.Y):clamped;
    }
    void ObserveTaskbarRest(){
        if(studioOpen || pinned || !autoRest || photoshop==IntPtr.Zero || closing || !initialized || !Visible ||
            taskbarResting || settingsExpanded || dragging || resizing || preparingUpdate){taskbarRestPolicy.Reset();return;}
        // Leaving for the layers panel, ruler, toolbar or another application
        // also counts. Never require a particular Photoshop canvas class.
        IntPtr front=GetForegroundWindow();bool foreground=front==photoshop || front==Handle;
        bool inside=foreground && RectangleToScreen(ClientRectangle).Contains(Cursor.Position);
        bool interacting=foreground && composingText || popupPointerInteraction && (optionsExpanded || modelMenuExpanded) ||
            foreground && taskbarClose.Visible || (referencePopup!=null && referencePopup.Visible);
        bool focused=foreground && focusGuard.IsFocused;
        if(taskbarRestPolicy.Observe(TaskbarRestPolicy.Protect(inside,interacting,focused,IdleMilliseconds())))SetTaskbarResting(true);
    }
    void HideTaskbar(){CloseOptionsViewportForWindowAction();userHidden=true;taskbarClose.Hide();Hide();}
    void ObserveTaskbarClose(){
        if(studioOpen)return;
        bool allowed=initialized && !closing && Visible && !settingsExpanded && !dragging && !resizing && !preparingUpdate && cornerToolsEnabled;
        allowed=allowed && PhotoshopPanelHost.RelatedWindow(GetForegroundWindow(),photoshop,Handle);
        taskbarClose.Observe(photoshop,allowed,cornerToolsLight,Cursor.Position);
    }
    void SetTaskbarResting(bool resting){
        if(studioOpen)return;
        if(closing || (pendingResting.HasValue?pendingResting.Value:taskbarResting)==resting || (resting && (settingsExpanded || dragging || resizing || popupPointerInteraction && (optionsExpanded || modelMenuExpanded))))return;
        if(resting)CloseOptionsViewportForWindowAction();
        // Prepare the target DOM on the already allocated render plane, while
        // retaining the previous surface. Do not expose a resized empty HWND.
        if(taskbarRenderPlane && initialized){
            pendingResting=resting;int serial=++restTransitionSerial;
            Post(new{taskbarRestPrepare=resting,taskbarRestSerial=serial});
            return;
        }
        CommitTaskbarResting(resting);
    }
    void CommitTaskbarResting(bool resting){
        pendingResting=null;taskbarResting=resting;taskbarRestPolicy.Reset();
        if(resting){if(referencePopup!=null)referencePopup.Dismiss();Post(new{taskbarFocused=false});}
        ResizeTaskbar();Post(new{taskbarResting=resting,taskbarRestCommitted=restTransitionSerial});
        if(resting)indicatorVisit.Reset();
        if(!resting && (optionsExpanded || modelMenuExpanded))SetPopupViewport(true);
        if(initialized)Tick(null,EventArgs.Empty);
    }
    void CompleteTaskbarRest(int serial){
        if(pendingResting.HasValue && serial==restTransitionSerial)
            CommitTaskbarResting(pendingResting.Value);
    }
    void PublishPopupSurfaces(Dictionary<string,object> data){
        if(optionsViewportHeight<=0)return;
        float vw=Convert.ToSingle(data["viewportWidth"]),vh=Convert.ToSingle(data["viewportHeight"]);
        if(vw<=0 || vh<=0 || Single.IsNaN(vw) || Single.IsNaN(vh) || Single.IsInfinity(vw) || Single.IsInfinity(vh))return;
        float sx=web.ClientSize.Width/vw,sy=web.ClientSize.Height/vh;
        if(Math.Abs(sx-sy)>=.03f)return;
        var boxes=new List<RectangleF>();var radii=new List<float>();
        foreach(var item in Json.Array(data,"surfaces").Take(12)){
            var surface=item as Dictionary<string,object>;if(surface==null)continue;
            boxes.Add(new RectangleF(web.Left+Convert.ToSingle(surface["x"])*sx,web.Top+Convert.ToSingle(surface["y"])*sy,Convert.ToSingle(surface["width"])*sx,Convert.ToSingle(surface["height"])*sy));
            radii.Add(Convert.ToSingle(surface["radius"])*sx);
        }
        if(boxes.Count==0)return;
        popupSurfaces=boxes.ToArray();popupSurfaceRadii=radii.ToArray();ApplyAppearance();
    }
    void CollapseEditor(){
        if(!editorExpanded || closing)return;
        CloseOptionsViewportForWindowAction();
        editorExpanded=false;ResizeTaskbar();Post(new{editorExpanded=false});
        // Preserve the compact dimensions, draft and PS-relative anchor.
        if(initialized)Tick(null,EventArgs.Empty);
    }
    void ChangeAppearance(string appearance){SetTaskbarResting(false);InterfacePreferences.Set(folder,appearance);ResizeTaskbar();ApplyAppearance();Post(new{uiAppearance=appearance});if(chat!=null && !chat.IsDisposed)chat.UpdateAppearance(appearance);}
    void ChangeTheme(string theme){theme=InterfacePreferences.SetTheme(folder,theme);ApplyAppearance();ImagePreviewWindow.UpdateTheme(theme);if(referencePopup!=null)referencePopup.SetTheme(theme);if(nativeProperties!=null && !nativeProperties.IsDisposed)nativeProperties.UpdateTheme(theme);Post(new{uiTheme=theme});if(chat!=null && !chat.IsDisposed)chat.UpdateTheme(theme);}
    async Task<object> CaptureCurrentReference(){
        if(preparingUpdate)throw new Exception("插件正在准备更新，请稍后重试。");
        if(capturingReference || placing || job!=null || chatGenerationRequest!=null)throw new Exception("PS 正在读图、生成或载入，请完成后再添加当前画面。");
        if(closing)throw new Exception("RECAST 正在关闭。");
        capturingReference=true;
        try{await Task.Yield();var image=FillCapture.CaptureReference(FilePath("temp"));RememberMentionPreview(Json.Str(image,"dataUrl"));return image;}
        finally{capturingReference=false;UpdateBridgeActivity();}
    }
    async Task<object> CopyCurrentCanvas(){
        if(preparingUpdate)throw new Exception("插件正在准备更新，请稍后重试。");
        if(!initialized)throw new Exception("RECAST 尚未就绪，请稍后再复制。");
        if(!startupMode.AllowPhotoshopReads)throw new Exception("启动隔离测试不访问 Photoshop 文档。");
        if(capturingReference || placing || job!=null || chatGenerationRequest!=null || PhotoshopScriptGate.Executing)throw new Exception("PS 正在读图、生成或载入，请完成后再复制画面。");
        if(closing)throw new Exception("RECAST 正在关闭。");
        capturingReference=true;UpdateBridgeActivity();
        try{await Task.Yield();return CanvasClipboard.Copy(FilePath("temp"));}
        finally{capturingReference=false;UpdateBridgeActivity();}
    }
    Task<object> PreviewCurrentCanvas(){
        // Autocomplete is a read of our memory only. Duplicating Photoshop's
        // document here changes active windows/focus and can flash on each @.
        string title=DocumentTitleKey(PhotoshopWindow.Title(photoshop));
        return Task.FromResult(title==mentionPreviewTitle?mentionPreview:null);
    }
    void RememberMentionPreview(string image){
        if(string.IsNullOrEmpty(image))return;
        try{using(var stream=new MemoryStream(Convert.FromBase64String(image.Substring(image.IndexOf(',')+1))))using(var source=Image.FromStream(stream)){
            double fit=Math.Min(1,256.0/Math.Max(source.Width,source.Height));
            using(var bitmap=new Bitmap(Math.Max(1,(int)Math.Round(source.Width*fit)),Math.Max(1,(int)Math.Round(source.Height*fit)))){
                using(var graphics=Graphics.FromImage(bitmap)){graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;graphics.DrawImage(source,0,0,bitmap.Width,bitmap.Height);}
                using(var output=new MemoryStream()){bitmap.Save(output,System.Drawing.Imaging.ImageFormat.Png);mentionPreview=new{dataUrl=ApiClient.DataUrl(output.ToArray())};mentionPreviewTitle=DocumentTitleKey(PhotoshopWindow.Title(photoshop));}
            }
        }}catch(ArgumentException){}catch(FormatException){}catch(ExternalException){}
    }
    void PresentReferenceMentions(Dictionary<string,object> data){
        if(closing || preparingUpdate)return;
        if(referencePopup==null){
            referencePopup=new ReferenceMentionPopup(web,this,()=>focusGuard.IsFocused);
            referencePopup.Picked+=(session,id)=>Post(new{referenceMentionPick=new{session=session,mentionId=id}});
            referencePopup.Hovered+=(session,id)=>Post(new{referenceMentionHover=new{session=session,mentionId=id}});
            referencePopup.Dismissed+=session=>Post(new{referenceMentionDismiss=session});
        }
        referencePopup.UpdateMenu(data,InterfacePreferences.GetTheme(folder));
    }
    void SetupProperties(){panelSetupStatus="内置生成方案已随 RECAST 插件自带，无需安装其它插件。";Post(new{panelSetupStatus=panelSetupStatus});}
    void OpenNativeProperties(){
        if(nativeProperties==null || nativeProperties.IsDisposed){
            nativeProperties=new NativePropertiesWindow(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"properties"),Path.Combine(folder,"properties-webview"),PropertiesRequest,
                ()=>Task.FromResult<object>(new{ok=true,version=BuildInfo.Version,nativePropertiesProtocol=1,uiAppearance=InterfacePreferences.Get(folder),uiTheme=InterfacePreferences.GetTheme(folder),activity=Volatile.Read(ref bridgeActivitySnapshot)}),InterfacePreferences.GetTheme(folder));
            var created=nativeProperties;
            nativeProperties.InitializationFailed+=delegate(Exception error){created.Dispose();Status("生成方案窗口未能加载："+error.Message+"，可重新点击属性按钮重试。","error");};
        }
        propertiesContextReadAt=DateTime.MinValue;lastPropertiesPsTitle="";
        if(!PropertiesLocked && startupMode.AllowPhotoshopReads && !sceneModal && canvasRead==null){
            try{lastPropertiesContext=FillCapture.ActiveLayerInfo();propertiesContextReadAt=DateTime.UtcNow;lastPropertiesPsTitle=PhotoshopWindow.Title(photoshop)??"";}catch{}
        }
        nativeProperties.Open(photoshop);
    }
    async Task<object> GenerateFromChat(ChatPromptTransfer transfer){
        if(preparingUpdate)throw new Exception("插件正在准备更新，请稍后重试。");
        if(!initialized || web.CoreWebView2==null)throw new Exception("RECAST 任务栏尚未就绪，请稍后重试。");
        if(capturingReference || job!=null || placing || chatGenerationRequest!=null)throw new Exception("已有读图、生图或载入任务，请完成后再试。");
        if(string.IsNullOrWhiteSpace(transfer.Prompt))throw new Exception("请先选择或整理好生图提示词。");
        var completion=new TaskCompletionSource<object>();string id=Guid.NewGuid().ToString("N");
        chatGenerationId=id;chatGenerationRequest=completion;userHidden=false;Tick(null,EventArgs.Empty);
        Post(new{promptFromChat=transfer.Prompt,referencesFromChat=transfer.References,generateFromChat=id});
        try{await Task.WhenAny(completion.Task,Task.Delay(15000));if(!completion.Task.IsCompleted)throw new Exception("任务栏未响应，未提交生图请求，请重试。");return await completion.Task;}
        finally{if(chatGenerationRequest==completion){chatGenerationRequest=null;chatGenerationId="";}}
    }
    void CompleteChatGeneration(string id,string error=null){
        if(id.Length==0 || id!=chatGenerationId || chatGenerationRequest==null || chatGenerationRequest.Task.IsCompleted)return;
        if(error==null)chatGenerationRequest.SetResult(new{accepted=true});else chatGenerationRequest.SetException(new Exception(error));
    }
    CancellationTokenSource publishedJob;
    string publishedJobId="";
    string placingBatch="";
    string VisibleBatch(){
        string id=DisplayRun.currentBatchId;
        if(id.Length>0 || job!=null || stage=="error" || stage=="cancelled")return id;
        var last=results.LastOrDefault(r=>r.Pending);
        return last==null?"":VariantGallery.BatchKey(last);
    }
    // A background return can update the queue but never replace the selected run's message.
    void ReturnStatus(string text,string nextStage){
        if(job!=null && stage=="place" && batchTotal>1 && batchSaved<batchTotal){
            Status("已载入 "+batchSaved+"/"+batchTotal+" 张 · 其余方案生成中…","generate");return;
        }
        if(job!=null || (placingBatch.Length>0 && VisibleBatch().Length>0 && placingBatch!=VisibleBatch()) || stage=="error" || stage=="cancelled")Status();
        else Status(text,nextStage);
    }
    internal static string LinkTargetLabel(IDictionary<string,object> meta){
        string label=String.Join(" / ",new[]{"docName","sourceBoardName","sourceLayerName"}.Select(k=>Json.Str(meta,k)).Where(x=>!String.IsNullOrWhiteSpace(x)));
        return label+(Json.Bool(meta,"selection")?" · 选区":"");
    }
    void Status(string text=null,string nextStage=null) {
        if(!Object.ReferenceEquals(job,publishedJob)){
            publishedJob=job;publishedJobId=job==null?"":Guid.NewGuid().ToString("N");
        }
        var own=flow.Value;
        if(own!=null && runs.Contains(own)){
            if(text!=null)own.label=text;if(nextStage!=null)own.step=nextStage;
        }
        var visible=DisplayRun;
        if(runs.Count>0){phase=visible.label;stage=visible.step;}
        else {if(text!=null)phase=text;if(nextStage!=null)stage=nextStage;}
        UpdateBridgeActivity();
        string batch=VisibleBatch();
        var waiting=results.Where(r=>r.Pending || PendingPlacement.Paused(r)).ToArray();
        var local=waiting.Where(r=>VariantGallery.BatchKey(r)==batch).ToArray();
        var returns=waiting.GroupBy(VariantGallery.BatchKey).Select(g=>new{
            id=g.Key,document=Json.Str(g.First().Meta,"docName"),count=g.Count(),created=g.First().Created,
            paused=g.Count(PendingPlacement.Paused),running=placing && placingBatch==g.Key,queued=g.Any(r=>placementPolling.Includes(r.Id))
        }).ToArray();
        // Use only this job's snapshot, never the foreground document or another queue entry.
        var shown=batch.Length==0?new FillResult[0]:results.Where(r=>VariantGallery.BatchKey(r)==batch).ToArray();
        var picked=shown.FirstOrDefault(r=>r.Selected && PendingPlacement.Loaded(r));
        string label=shown.Length>0?LinkTargetLabel(shown[0].Meta):visible.targetLabel;
        Post(new { linkTarget=label,linkQueued=visible.waiting,linkCached=shown.Count(PendingPlacement.Cached),
            linkSelected=picked==null?0:VariantGallery.Number(picked),linkCreation=shown.Any(r=>Json.Str(r.Meta,"creationId").Length>0),
            linkReview=shown.Any(r=>Json.Str(r.Meta,"placementState")==PendingPlacement.NeedsReview),
            placementWait=local.Any(r=>r.Pending)?returnWait:"",placementComplete=stage=="complete" && local.Length==0 && results.Any(r=>VariantGallery.BatchKey(r)==batch && PendingPlacement.Loaded(r)),placementStopped=stage=="saved" && results.Any(r=>VariantGallery.BatchKey(r)==batch && PendingPlacement.Detached(r)),returnList=returns,acceptsNext=AcceptsNext,taskList=runs.Select(r=>new{client=r.client,id=r.key,document=r.document,waiting=r.waiting,percent=r.generationProgress.Percent}).ToArray(),status=phase,stage=stage,placementPaused=local.Length>0 && local.All(PendingPlacement.Paused),placementQueued=local.Any(r=>placementPolling.Includes(r.Id)),placementRunning=placing && placingBatch==batch && local.Length>0,batchId=batch,jobId=publishedJobId,taskbarResting=taskbarResting,chatVisible=chat!=null && !chat.IsDisposed && chat.Visible,resolutionInfo=visible.resolutionInfo,batchCurrent=visible.batchCurrent,batchTotal=visible.batchTotal,batchSaved=visible.batchSaved,batchFailed=visible.generationProgress.Failed,batchLoaded=shown.Count(PendingPlacement.Loaded),progressId=visible.generationProgress.Id,progressDone=visible.generationProgress.Done,progressTotal=visible.generationProgress.Total,progressPercent=visible.generationProgress.Percent,elapsedSeconds=(int)visible.jobClock.Elapsed.TotalSeconds,busy=job!=null,pending=local.Length,saved=results.Count });
        if(chat!=null && !chat.IsDisposed)chat.UpdateGeneration(new{status=phase,stage=stage,busy=job!=null,pending=local.Length});
    }
    uint IdleMilliseconds() { var input=new LastInput {Size=(uint)Marshal.SizeOf(typeof(LastInput))};return GetLastInputInfo(ref input)?unchecked((uint)Environment.TickCount-input.Time):0; }
    static string DocumentTitleKey(string title) {
        int at=title.LastIndexOf(" @ ",StringComparison.Ordinal);
        return at>0?title.Substring(0,at):"";
    }
    static string PhotoshopSession(Process process){return process.Id+"/"+process.StartTime.ToUniversalTime().Ticks;}
    void ReconcilePending(Dictionary<string,object>[] documents,string session) {
        foreach(var pair in slotsByMarker.ToArray()){
            if(documents.Any(d=>Convert.ToInt32(d["docId"])==Convert.ToInt32(pair.Value.proof["doc"]) && Json.Str(d,"docName")==Json.Str(pair.Value.proof,"name")))continue;
            if(offer!=null && Json.Str(offer,"lease")==pair.Value.lease)offer=null;
            slotsByMarker.Remove(pair.Key);
        }
        string batch=VisibleBatch();
        var before=results.Where(r=>r.Pending && VariantGallery.BatchKey(r)==batch).ToArray();
        if(PendingPlacement.Reconcile(results,documents,session)==0)return;
        placementPolling.Prune(results.Where(r=>r.Pending).Select(r=>r.Id));
        try{SaveResults();}catch(Exception e){WindowStateLog("placement reconciliation: "+SafeLog.Error(e));}
        if(job==null && before.Any(r=>!r.Pending) && !before.Any(r=>r.Pending)){
            bool resized=before.Any(r=>Json.Str(r.Meta,"placementState")=="size-changed");
            bool invalid=before.Any(r=>Json.Str(r.Meta,"placementState")=="needs-review");
            Status((invalid?"文档信息不完整":resized?"画布尺寸已变化":"原文档已关闭")+" · 已停止回填，图片保存在“结果”目录","saved");
        }else Status();
    }
    CaptureAccess CaptureAccessNow(string originalTitle) {
        if(verificationCapture!=null)return verificationCapture();
        var ps=Process.GetProcessesByName("Photoshop").FirstOrDefault(p=>PhotoshopWindow.Find(p.Id,photoshop)!=IntPtr.Zero);
        if(ps==null)throw new Exception("Photoshop 已关闭，任务尚未提交到生图接口。");
        IntPtr foreground=GetForegroundWindow();uint foregroundPid;GetWindowThreadProcessId(foreground,out foregroundPid);
        if(foreground!=Handle && foregroundPid!=(uint)ps.Id && (chat==null || chat.IsDisposed || foreground!=chat.Handle))return CaptureAccess.OtherApp;
        if(originalTitle.Length>0 && DocumentTitleKey(PhotoshopWindow.Title(PhotoshopWindow.Find(ps.Id,photoshop)))!=originalTitle)return CaptureAccess.DifferentDocument;
        var windowClass=new StringBuilder(100);GetClassName(foreground,windowClass,100);
        if(!IsWindowEnabled(PhotoshopWindow.Find(ps.Id,photoshop)) || windowClass.ToString()=="#32770" || windowClass.ToString()=="#32768")return CaptureAccess.Dialog;
        if(new[] {1,2,4,13,16,17,18,27,32}.Any(key=>GetAsyncKeyState(key)<0))return CaptureAccess.InputHeld;
        return CaptureAccess.Ready;
    }
    void Tick(object sender,EventArgs args) {
        try { TickCore(); } catch(InvalidOperationException ex) { WindowStateLog("tick: "+SafeLog.Error(ex)); } catch(System.ComponentModel.Win32Exception ex) { WindowStateLog("tick: "+SafeLog.Error(ex)); }
    }
    Task<string> canvasRead;
    readonly CanvasIndicatorVisit indicatorVisit=new CanvasIndicatorVisit();
    string canvasTitle,canvasFlags,canvasLabel;
    DateTime canvasObservedAt;
    bool CanvasEditing(bool allowTaskbar=false,uint placementIdle=0){
        if(PhotoshopEditingState.Inspect((uint)photoshopPid,allowTaskbar?Handle:IntPtr.Zero,placementIdle)!=PropertiesInteraction.Idle)return true;
        string caption=PhotoshopWindow.Title(photoshop);
        return CropCommit.IsPreview(caption,DocumentTitleKey(caption));
    }
    IntPtr canvasWindow;
    DateTime nextCanvasPoll;
    int canvasActions;
    void PublishCanvasFlags(string flags,string layerLabel=""){
        string next=flags=="--"?"":(canvasTitle??"")+layerLabel+(flags!=null && flags[0]=='1'?" · 选区":"");
        if(canvasFlags==flags && next==canvasLabel)return;
        canvasFlags=flags;canvasLabel=next;
        Post(new{canvasLabel=next,canvasDocument=flags==null?(bool?)null:flags!="--",canvasSelection=flags==null?(bool?)null:flags[0]=='1',canvasCrop=flags!=null && flags[1]=='1'});
    }
    bool previewIndicator,sceneModal;
    int canvasRevision,lastSceneDocument,lastSceneCount;
    DateTime lastSceneAt;
    // Only document identity, interaction safety and the two generation flags.
    void ReceiveCanvasSignal(Dictionary<string,object> data){
        bool wasModal=sceneModal;
        sceneModal=Json.Bool(data,"modal");
        canvasRevision++;
        if(wasModal && !sceneModal)indicatorVisit.Reset();
        int activeId;
        if(sceneModal || !Int32.TryParse(Json.Str(data,"activeId"),out activeId) || activeId<0)return;
        lastSceneAt=DateTime.UtcNow;lastSceneDocument=activeId;
        int count;if(Int32.TryParse(Json.Str(data,"docCount"),out count))lastSceneCount=count;
        if(placementPolling.ObserveDocument(activeId,Json.Bool(data,"topologyChanged")))lastPlacement=DateTime.MinValue;
        if(placing || capturingReference || previewIndicator)return;
        if(activeId==0){PublishCanvasFlags("--");return;}
        if(Json.Str(data,"docName")!=canvasTitle)return;
        string flags=Json.Str(data,"flags");
        if(flags=="00" || flags=="10" || flags=="01" || flags=="11")PublishCanvasFlags(flags);
    }
    DateTime nextIndicatorCheck;
    // The existing UI timer watches the native caption. Never run a Photoshop
    // script to detect a visible crop preview: Photoshop rejects COM there.
    void ObserveCanvasIndicators(){
        if(closing || preparingUpdate || !initialized || !Visible || userHidden || startupMode.IsDiagnostic || !startupMode.AllowPhotoshopReads ||
            photoshop==IntPtr.Zero || settingsExpanded || studioOpen || dragging || resizing || DateTime.UtcNow<nextIndicatorCheck)return;
        nextIndicatorCheck=DateTime.UtcNow.AddMilliseconds(100);
        IntPtr window=GetForegroundWindow();uint pid;
        if(window==IntPtr.Zero || GetWindowThreadProcessId(window,out pid)==0 || pid!=(uint)photoshopPid ||
            (window!=photoshop && !PhotoshopWindow.IsFloatingDocument(window)) || !IsWindowEnabled(window) || !IsWindowEnabled(photoshop))return;
        if(canvasActions!=0 || PhotoshopScriptGate.Executing || !AcceptsNext || placing || capturingReference)return;
        string title;
        if(UpdateCanvasCaption(window,PhotoshopWindow.Title(window),out title))return;
        // The native title is safe to observe on the canvas. DoJavaScript is
        // not: even a read can make Photoshop dismiss its contextual taskbar.
        var taskbar=Handle;
        if(!indicatorVisit.Observe(CanvasIndicatorVisit.PointerOver(taskbar)) || sceneModal)return;
        if(canvasRead!=null || DateTime.UtcNow<nextCanvasPoll || GetAsyncKeyState(1)<0)return;
        var input=new LastInput{Size=(uint)Marshal.SizeOf(typeof(LastInput))};
        if(!GetLastInputInfo(ref input) || IdleMilliseconds()<350)return;
        if(PhotoshopEditingState.Inspect(pid,taskbar)!=PropertiesInteraction.Idle)return;
        indicatorVisit.Consume();
        RefreshCanvasContext(window,title,input,pid,taskbar);
    }
    bool UpdateCanvasCaption(IntPtr window,string caption,out string title){
        title=DocumentTitleKey(caption);
        bool changed=canvasWindow!=window || canvasTitle!=title;
        canvasWindow=window;canvasTitle=title;
        if(CropCommit.IsPreview(caption,title)){
            // Caption evidence is display-only. Do not let it become stale
            // tool proof for a later transform or an unrelated COM rejection.
            indicatorVisit.Reset();previewIndicator=true;canvasObservedAt=DateTime.MinValue;
            PublishCanvasFlags("01");return true;
        }
        if(changed || previewIndicator){
            if(changed){lastSceneDocument=0;canvasRevision++;placementPolling.Ready();lastPlacement=DateTime.MinValue;}
            previewIndicator=false;indicatorVisit.Reset();nextCanvasPoll=DateTime.MinValue;
            canvasObservedAt=DateTime.MinValue;PublishCanvasFlags(null);
        }
        return false;
    }
    async void RefreshCanvasContext(IntPtr window,string title,LastInput input,uint processId,IntPtr taskbar) {
        Func<bool> current=()=>{
            var now=new LastInput{Size=(uint)Marshal.SizeOf(typeof(LastInput))};
            if(!GetLastInputInfo(ref now) || now.Time!=input.Time || window!=GetForegroundWindow() || !IsWindowEnabled(window) ||
                !CanvasIndicatorVisit.PointerOver(taskbar) || PhotoshopEditingState.Inspect(processId,taskbar)!=PropertiesInteraction.Idle)return false;
            string caption=PhotoshopWindow.Title(window);
            return title==DocumentTitleKey(caption) && !CropCommit.IsPreview(caption,title);
        };
        try {
            nextCanvasPoll=DateTime.UtcNow.AddMilliseconds(500);
            int observed=canvasRevision;
            canvasRead=Task.Run(()=>Photoshop.InspectCanvasState(window,current));
            string snapshot=await canvasRead;
            if(String.IsNullOrEmpty(snapshot))return;
            string[] parts=snapshot.Split('|');string flags=parts[0],layerLabel="";
            if(parts.Length==3 && Uri.UnescapeDataString(parts[1])==title)layerLabel=" / "+Uri.UnescapeDataString(parts[2]);
            if(closing || IsDisposed || preparingUpdate || previewIndicator || window!=canvasWindow || title!=canvasTitle ||
                (flags!="00" && flags!="01" && flags!="10" && flags!="11" && flags!="--") || !current())return;
            if(observed!=canvasRevision || sceneModal)return;
            canvasObservedAt=DateTime.UtcNow;PublishCanvasFlags(flags,layerLabel);
        } catch(Exception){
            nextCanvasPoll=DateTime.UtcNow.AddSeconds(2);
        } finally {canvasRead=null;}
    }
    static bool UsesPhotoshop(string command){
        switch(command){
            case "link-arm":case "link-apply":case "generate":case "select-variant":case "capture-current-reference":case "copy-current-canvas":
            case "layer-studio":case "banana-native":case "properties-open":case "properties-docked-open":return true;
            default:return false;
        }
    }
    void TickCore() {
        if(closing || preparingUpdate)return;
        UpdateBridgeActivity();
        if(pluginUpdates!=null && !startupMode.IsDiagnostic && Environment.GetEnvironmentVariable("RECAST_DATA_DIR")==null && DateTime.UtcNow>=nextUpdateCheck){nextUpdateCheck=DateTime.UtcNow.AddMinutes(10);pluginUpdates.Check(false);}
        if(initialized && !startupMode.IsDiagnostic && imageProcessor==null && !closing && !IsDisposed){try{imageProcessor=new CanvasImageProcessor(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"web"),FilePath("image-processing"),NormalizationLog);}catch{}}
        if(PhotoshopScriptGate.Executing)return;
        if(signal.WaitOne(0))userHidden=false;
        if(startupMode.IsDiagnostic && (startupMode.Name=="bridge" || startupMode.Name=="webview")){
            if(Visible)Hide();
            if(startupMode.UseWebView && initialized)WindowStateLog("startup isolated WebView ready without Photoshop attachment");
            return;
        }
        var sessions=Process.GetProcessesByName("Photoshop");
        var ps=sessions.FirstOrDefault(p=>p.Id==photoshopPid)??sessions.FirstOrDefault(p=>PhotoshopWindow.Find(p.Id,photoshop)!=IntPtr.Zero)??sessions.FirstOrDefault();
        if(!photoshopLifetime.Observe(ps==null?"":PhotoshopSession(ps))){
            WindowStateLog("Photoshop session ended; retiring the old native window without reattachment");
            closing=true;timer.Stop();dragTimer.Stop();
            StopAllRuns();
            ReconcilePending(new Dictionary<string,object>[0],"");
            try{Hide();Close();}finally{Application.ExitThread();}return;
        }
        if(ps==null){if(initialized){ReconcilePending(new Dictionary<string,object>[0],"");if(job==null)Hide();}return;}
        IntPtr mainWindow=PhotoshopWindow.Find(ps.Id,photoshop);
        if(mainWindow==IntPtr.Zero){if(Visible)Hide();WindowStateLog("Photoshop process alive; waiting for its main window");return;}
        if(!initialized){WindowStateLog("startup waiting for page initialization before native attachment");return;}
        if((photoshop!=mainWindow || (startupMode.AttachAsChild && !PhotoshopPanelHost.IsAttached(Handle,mainWindow))) && !IsWindowEnabled(mainWindow)){WindowStateLog("startup waiting for Photoshop to finish its modal command before native attachment");return;}
        if(photoshop!=mainWindow || (startupMode.AttachAsChild && !PhotoshopPanelHost.IsAttached(Handle,mainWindow))){photoshop=mainWindow;photoshopPid=ps.Id;WindowStateLog("startup attaching native window; host="+NativeWindowDiagnostics.Describe(Handle)+"; Photoshop="+NativeWindowDiagnostics.Describe(mainWindow));embedded=startupMode.AttachAsChild && PhotoshopPanelHost.Attach(Handle,photoshop);int attachError=Marshal.GetLastWin32Error();if(!embedded)SetWindowLongPtrW(Handle,-8,photoshop);taskbarOpacity.Refresh();ApplyAppearance();WindowStateLog((embedded?"attached to Photoshop ":"owned popup fallback ")+photoshop.ToInt64()+"; attachError="+attachError+"; host="+NativeWindowDiagnostics.Describe(Handle)+"; Photoshop="+NativeWindowDiagnostics.Describe(mainWindow));}
        CompleteStartupActivation();
        if(startupMode.UseFocusGuard && !focusGuardStarted){focusGuardStarted=true;if(!focusGuard.Start())WindowStateLog("mouse focus guard unavailable");}
        IntPtr foreground=GetForegroundWindow();uint foregroundPid;GetWindowThreadProcessId(foreground,out foregroundPid);
        // Embedded children stay inside Photoshop's own z-order. Focus changes,
        // menus and IME popups do not require hiding this child window.
        bool related=foregroundPid==(uint)photoshopPid || foregroundPid==(uint)Process.GetCurrentProcess().Id || PhotoshopPanelHost.RelatedWindow(foreground,photoshop,Handle);
        bool show=initialized && !userHidden && !IsIconic(photoshop) && (embedded || related);
        Rect rect;
        if(studioOpen)FitStudio();
        else if(!dragging && !resizing && GetWindowRect(photoshop,out rect)){
            if(!positioned){offset=new Point(Math.Max(10,(rect.Right-rect.Left-normalTaskbarSize.Width)/2),Math.Max(80,rect.Bottom-rect.Top-(taskbarResting?normalTaskbarSize.Height+24:165)));positioned=true;}
            var location=TaskbarLocation(Size);
            if(embedded){
                var current=TaskbarBoundsCommit.ChildBounds(this);
                if(current.Location!=location){TaskbarBoundsCommit.Set(this,new Rectangle(location,current.Size));TaskbarBoundsCommit.Invalidate(this);}
            }else if(Location!=location)Location=location;
        }
        if(show){if(!Visible)Show();PhotoshopPanelHost.Front(Handle);if(referencePopup!=null)referencePopup.BringForward();WindowStateLog("shown");}
        else{if(Visible)Hide();PhotoshopPanelHost.Hide(Handle);WindowStateLog(userHidden?"hidden by user":IsIconic(photoshop)?"hidden while Photoshop minimized":!initialized?"initializing":"hidden popup fallback while another app is active");}
        if(show && restoredUpdateUi!=null){
            var restored=restoredUpdateUi;restoredUpdateUi=null;
            if(Json.Bool(restored,"chatVisible")){
                var restoredChat=EnsureChat();restoredChat.Open(photoshop);
                int width,height,x,y;
                if(Int32.TryParse(Json.Str(restored,"chatWidth"),out width) && Int32.TryParse(Json.Str(restored,"chatHeight"),out height) && Int32.TryParse(Json.Str(restored,"chatX"),out x) && Int32.TryParse(Json.Str(restored,"chatY"),out y)){
                    var area=Screen.FromHandle(photoshop).WorkingArea;
                    width=Math.Max(restoredChat.MinimumSize.Width,Math.Min(area.Width,width));height=Math.Max(restoredChat.MinimumSize.Height,Math.Min(area.Height,height));
                    restoredChat.Bounds=new Rectangle(Math.Max(area.Left,Math.Min(area.Right-width,x)),Math.Max(area.Top,Math.Min(area.Bottom-height,y)),width,height);
                }
                restoredChat.TopMost=Json.Bool(restored,"chatPinned");
            }
        }
        if(slotsByMarker.Count>0)SweepUnusedSlot();
        if(job!=null || results.Any(r=>r.Pending))Status();
        PlacementPulse();
    }
    // Reuse the existing UI timer only while work is pending. No extra PS reads
    // on the idle path. Failed COM attempts still use PlacementPolling backoff.
    void PlacementPulse(){
        if(!focusGuard.WatchPlacement || !startupMode.AllowPhotoshopReads || !initialized || !focusGuardStarted ||
            closing || preparingUpdate || IsDisposed || placing || photoshop==IntPtr.Zero ||
            (DateTime.UtcNow-lastPlacement).TotalMilliseconds<PlacementPolicy.PollMilliseconds)return;
        TryPlace();
    }
    bool RequestPlacement(string batch,bool stop){
        if(!stop && (linkInbox!=null || results.Exists(r=>VariantGallery.BatchKey(r)==batch && Json.Str(r.Meta,"placementState")==PendingPlacement.NeedsReview)))
            throw new InvalidOperationException("请先结束图片接收或核对 PS 中的写入结果，未安排重试。");
        var group=results.Where(r=>(r.Pending || PendingPlacement.Paused(r)) && VariantGallery.BatchKey(r)==batch).ToArray();
        if(placing || group.Length==0){Status();return false;}
        // Keep the original dictionaries and all queue intents until the atomic
        // history write succeeds. A failed stop must survive a reload unchanged.
        var changed=group.Where(r=>stop || PendingPlacement.Paused(r)).Select(r=>new{row=r,r.Pending,r.Selected,r.Meta}).ToArray();
        if(changed.Length>0){
            try{
                foreach(var old in changed){
                    var r=old.row;r.Meta=new Dictionary<string,object>(old.Meta);
                    if(stop)PendingPlacement.Stop(r,"user-stopped");
                    else {
                        VariantPreview.RequireMask(ResultPath(r),r.Meta);
                        r.Meta.Remove("placementState");r.Meta.Remove("placementStoppedAt");r.Pending=true;
                        if(BatchLayer.Shared(r.Meta) && !Json.Bool(r.Meta,"autoClaimed"))PendingPlacement.ClaimFirst(r,results.Where(x=>x!=r));
                    }
                }
                SaveResults();
            }catch(Exception error){
                foreach(var old in changed){old.row.Pending=old.Pending;old.row.Selected=old.Selected;old.row.Meta=old.Meta;}
                Status();if(error is InvalidDataException)throw;throw new IOException((stop?"停止未生效":"重试未生效")+"，无法保存回填状态，请检查磁盘空间和写入权限。",error);
            }
        }
        if(stop)placementPolling.Prune(results.Where(r=>r.Pending).Select(r=>r.Id));
        else if(group.Any(r=>r.Pending)){placementPolling.Request(group.Where(r=>r.Pending).Select(r=>r.Id));placementPolling.Ready();lastPlacement=DateTime.MinValue;}
        else {Status("已恢复为可选方案，请在属性中切换。","saved");return true;}
        if(job==null && batch==DisplayRun.currentBatchId)Status(stop?"已停止此组回填 · 图片仍保存在结果目录":"已安排回填 · 等待 PS 空闲",stop?"saved":"waiting");
        else Status();
        return true;
    }
    string returnWait="";
    readonly Stopwatch returnClock=new Stopwatch();
    void TraceReturn(string reason){
        if(reason==returnWait)return;
        returnWait=reason;
        if(reason=="pending"){returnClock.Restart();lastPlacement=DateTime.MinValue;}
        if(!returnClock.IsRunning)return;
        // Only timing and fixed reason codes. No image, document or input data.
        try{
            string path=FilePath("return-wait.log");
            if(File.Exists(path) && new FileInfo(path).Length>128*1024)File.WriteAllText(path,"");
            File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff")+" ms="+returnClock.ElapsedMilliseconds+" "+reason+Environment.NewLine);
        }catch(IOException){}catch(UnauthorizedAccessException){}
        if(reason=="idle"){returnClock.Stop();returnWait="";}
    }
    static bool HoldingInput(){
        return new[]{1,2,4,5,6,13,16,17,18,27,32}.Any(k=>GetAsyncKeyState(k)<0);
    }
    uint ReturnIdle(bool filterMotion){
        var input=new LastInput{Size=(uint)Marshal.SizeOf(typeof(LastInput))};
        if(!GetLastInputInfo(ref input))return 0;
        return PlacementMotion.Elapsed(unchecked((uint)Environment.TickCount),focusGuard.Motion.LastAction(input.Time,filterMotion));
    }
    static readonly uint HostProcessId=(uint)Process.GetCurrentProcess().Id;
    bool ExternalWindow(IntPtr front){
        uint owner;
        return front!=IntPtr.Zero && GetWindowThreadProcessId(front,out owner)!=0 && owner!=(uint)photoshopPid &&
            owner!=HostProcessId && IsWindowEnabled(front);
    }
    bool SafeReturnNow(bool manual){return ReturnBlock(manual)==null;}
    string ReturnBlock(bool manual){
        if(sceneModal || !IsWindowEnabled(photoshop))return "modal";
        if(composingText)return "editing";
        if(ReturnInFlight)return "preview";
        if(capturingReference || canvasRead!=null || canvasActions!=0 || runs.Any(r=>!r.captured) || PhotoshopScriptGate.Executing)return "canvas-read";
        if(pendingResting.HasValue || dragging || resizing || settingsExpanded || optionsExpanded || modelMenuExpanded || popupPointerInteraction || studioOpen)return "interaction";
        IntPtr front=GetForegroundWindow();
        bool external=ExternalWindow(front);
        if(!external && front!=photoshop && front!=Handle && (front==IntPtr.Zero || front!=canvasWindow || !PhotoshopWindow.IsFloatingDocument(front)))return "dialog";
        if(!external && IsIconic(photoshop))return "minimized";
        uint idle=ReturnIdle(!external);
        if(HoldingInput())return "input";
        if(!PlacementPolicy.CanPlace(external?FillForeground.Other:front==Handle?FillForeground.Taskbar:FillForeground.Photoshop,false,idle))return external?"other-app":"input";
        if(external && !PhotoshopEditingState.BackgroundIdle(photoshop,(uint)photoshopPid,idle))return "editing";
        if(PhotoshopEditingState.Inspect((uint)photoshopPid,(manual || taskbarResting)?Handle:IntPtr.Zero,idle)!=PropertiesInteraction.Idle)return "editing";
        string caption=PhotoshopWindow.Title(photoshop);
        if(CropCommit.IsPreview(caption,DocumentTitleKey(caption)))return "crop";
        return null;
    }
    async void TryPlace() {
        if(placing || closing || IsDisposed || !results.Any(r=>r.Pending))return;
        lastPlacement=DateTime.UtcNow;
        string blocked;
        try{blocked=ReturnBlock(placementPolling.Requested);}
        catch(InvalidOperationException){TraceReturn("interaction");return;}
        catch(System.ComponentModel.Win32Exception){TraceReturn("interaction");return;}
        if(blocked!=null){
            TraceReturn(blocked);
            if(placementPolling.Requested && blocked=="crop" && job==null && stage!="waiting")ReturnStatus("请先完成或取消裁剪，再自动回填","waiting");
            return;
        }
        var stamp=new LastInput{Size=(uint)Marshal.SizeOf(typeof(LastInput))};
        var front=GetForegroundWindow();var bar=Handle;var main=photoshop;var pid=(uint)photoshopPid;
        bool external=ExternalWindow(front);
        bool sampled=GetLastInputInfo(ref stamp);
        uint initialAction=focusGuard.Motion.LastAction(stamp.Time,!external);
        Func<bool> quietNow=()=>{
            var now=new LastInput{Size=stamp.Size};
            if(!sampled || !GetLastInputInfo(ref now) || !IsWindowEnabled(main))return false;
            uint action=focusGuard.Motion.LastAction(now.Time,!external);
            uint idle=PlacementMotion.Elapsed(unchecked((uint)Environment.TickCount),action);
            return (external ? ExternalWindow(front) && PhotoshopEditingState.BackgroundIdle(main,pid,idle) : !IsIconic(main)) &&
                PlacementPolicy.CrossCanvas(idle,initialAction==action,front==GetForegroundWindow(),HoldingInput()) &&
                PhotoshopEditingState.Inspect(pid,bar,idle)==PropertiesInteraction.Idle && !sceneModal && !closing && !preparingUpdate;
        };
        bool quiet=quietNow();
        if(external && !quiet){TraceReturn("other-app");return;}
        placementPolling.WakeOnIdle(quiet);
        if(preparingUpdate)return;
        if(capturingReference || placing || !results.Any(r=>r.Pending))return;
        // Validate before any eager COM hint or candidate conversion. This also
        // covers results received after startup, without touching other batches.
        var invalid=results.Where(r=>r.Pending && !PendingPlacement.ValidTarget(r)).ToArray();
        if(invalid.Length>0){
            foreach(var row in invalid)PendingPlacement.Stop(row,"needs-review");
            try{SaveResults();}catch(Exception e){WindowStateLog("invalid target: "+SafeLog.Error(e));}
            Status("已隔离文档信息不完整的结果，图片仍保存在本机",results.Any(r=>r.Pending)?"waiting":"saved");
        }
        placementPolling.Prune(results.Where(r=>r.Pending).Select(r=>r.Id));
        if(!results.Any(r=>r.Pending))return;
        bool explicitRequest=placementPolling.Requested;
        var target=results.FirstOrDefault(r=>r.Pending && placementPolling.Includes(r.Id));
        string targetBatch=target==null?"":VariantGallery.BatchKey(target);
        string pendingKey=PendingPlacementKey();
        if(!placementPolling.Due(pendingKey,DateTime.UtcNow))return;
        placingBatch=explicitRequest?targetBatch:VariantGallery.BatchKey(results.First(r=>r.Pending));
        placing=true;lastPlacement=DateTime.UtcNow;TraceReturn("checking");
        PhotoshopDiagnostics timing=null;FillResult attempted=null;
        try {
            // While editing A, a recent event can identify a background job
            // without a COM round trip on A. This hint can only defer work.
            // UXP rechecks both live documents before accepting any pixels.
            var process=Process.GetProcessById(photoshopPid);
            int observed=lastSceneDocument;
            if(!quiet && !explicitRequest && slotsByMarker.Count>0 && observed>0 && DateTime.UtcNow-lastSceneAt<TimeSpan.FromSeconds(45) &&
                !results.Any(r=>r.Pending && Convert.ToInt32(r.Meta["docId"])==observed)){
                var session=PhotoshopSession(process);
                foreach(var candidate in results.Where(r=>r.Pending && Json.Str(r.Meta,"photoshopSession")==session &&
                    slotsByMarker.ContainsKey(Json.Str(r.Meta,"displaySlot"))).OrderBy(VariantGallery.Number).ToArray()){
                    await PrepareDisplay(candidate,observed);
                    if(closing || IsDisposed)return;
                    if(offer==null || Convert.ToInt32(offer["active"])!=observed)continue;
                    if(lastSceneDocument==observed)placementPolling.Park(pendingKey,observed,DateTime.UtcNow);
                    ReturnStatus("结果已保存 · 等待操作间隙自动回填","waiting");return;
                }
            }
            // Zero-COM cross-document guard: while the user is actively working
            // on another document in Photoshop (B), never poll DocumentsInfo()
            // or steal focus/input to switch back to A. Pre-pack any ready
            // shared PSD containers offline and wait until the user switches
            // back to A (woken immediately by UpdateCanvasCaption) or leaves PS.
            if(!external && !explicitRequest){
                string activeTitle=DocumentTitleKey(PhotoshopWindow.Title(photoshop));
                if(activeTitle.Length>0){
                    var pendingAll=results.Where(r=>r.Pending).ToArray();
                    bool anyMatchesActive=pendingAll.Any(r=>string.Equals(Json.Str(r.Meta,"docName"),activeTitle,StringComparison.OrdinalIgnoreCase));
                    if(!anyMatchesActive && pendingAll.Length>0){
                        foreach(var batchGroup in pendingAll.Where(r=>BatchLayer.Single(r.Meta) && BatchLayer.Shared(r.Meta)).GroupBy(VariantGallery.BatchKey)){
                            var firstRow=batchGroup.First();
                            var batchSiblings=results.Where(r=>VariantGallery.BatchKey(r)==batchGroup.Key).ToArray();
                            var prepackRows=batchSiblings.Where(s=>(s.Pending || PendingPlacement.Loaded(s)) && !ColorPreset.Required(s.Meta) && File.Exists(ResultPath(s)) && Json.Str(s.Meta,"containerCompName").Length>0).OrderBy(VariantGallery.Number).ToArray();
                            if(prepackRows.Length==0)continue;
                            string prepackSig=string.Join(",",prepackRows.Select(s=>s.Id));
                            if(Json.Str(firstRow.Meta,"_offlinePrepackSig")==prepackSig)continue;
                            var variants=prepackRows.Select(s=>{
                                var b=Json.Array(s.Meta,s.Meta.ContainsKey("placementBounds")?"placementBounds":"bounds");
                                return new SharedVariantInput{CompName=Json.Str(s.Meta,"containerCompName"),VariantNumber=VariantGallery.Number(s),ImagePath=ResultPath(s),ImageBounds=b.Length==4?new[]{Convert.ToDouble(b[0]),Convert.ToDouble(b[1]),Convert.ToDouble(b[2]),Convert.ToDouble(b[3])}:null};
                            }).ToList();
                            var bindingRow=batchSiblings.FirstOrDefault(r=>r.Meta.ContainsKey("layerId"));
                            int bLayerId=bindingRow==null?0:Convert.ToInt32(bindingRow.Meta["layerId"]);
                            var pref=LayerProperties.PlacementChoice(batchSiblings,firstRow,bLayerId);
                            try{
                                if(await BatchLayer.PrepareOfflineAsync(ResultPath(firstRow),firstRow.Meta,variants,LayerProperties.PreferredComp(pref,firstRow,bLayerId)))
                                    firstRow.Meta["_offlinePrepackSig"]=prepackSig;
                            }catch{}
                            if(closing || IsDisposed)return;
                        }
                        string waitDoc=Json.Str(pendingAll[0].Meta,"docName");
                        placementPolling.Wait(pendingKey,DateTime.UtcNow);
                        TraceReturn("other-doc-deferred");
                        ReturnStatus("结果已就绪 · 切回「"+waitDoc+"」自动载入","waiting");
                        return;
                    }
                }
            }
            if(!SafeReturnNow(explicitRequest))throw new OperationCanceledException();
            if(front!=GetForegroundWindow())throw new OperationCanceledException();
            if(external)Photoshop.ReturnPermit.Value=quietNow;
            else Photoshop.ReturnPermit.Value=()=>{
                uint idle=ReturnIdle(true);
                return front==GetForegroundWindow() && IsWindowEnabled(main) && !closing && !preparingUpdate && !sceneModal &&
                    !HoldingInput() && (front==bar || idle>=PlacementPolicy.StrokeGap) && PhotoshopEditingState.Inspect(pid,bar,idle)==PropertiesInteraction.Idle;
            };
            // Even read-only DoJavaScript temporarily hides PS's contextual
            // taskbar. Shield just the live query, never the wait between polls.
            Dictionary<string,object>[] documents;
            using(var snapshot=external?null:PhotoshopRedrawScope.Begin())documents=FillCapture.DocumentsInfo();
            ReconcilePending(documents,PhotoshopSession(process));
            if(!results.Any(r=>r.Pending))return;
            var matching=results.Where(r=>r.Pending && documents.Any(d=>Convert.ToInt32(r.Meta["docId"])==Convert.ToInt32(d["docId"]) && Json.Str(r.Meta,"docName")==Json.Str(d,"docName"))).ToList();
            if(matching.Count==0){placementPolling.Wait(pendingKey,DateTime.UtcNow);ReturnStatus("结果已保存 · 等待原文档可用后自动载入","waiting");return;}
            var active=PendingPlacement.Eligible(matching,documents,PhotoshopSession(process),quiet);
            if(active.Length==0){
                TraceReturn("quiet-gap");
                var current=documents.FirstOrDefault(d=>Json.Bool(d,"active"));
                if(current==null)placementPolling.Wait(pendingKey,DateTime.UtcNow);
                else {
                    int activeId=Convert.ToInt32(current["docId"]);
                    placementPolling.Park(pendingKey,activeId,DateTime.UtcNow);
                    foreach(var candidate in matching.Where(r=>Json.Str(r.Meta,"displaySlot").Length>0).OrderBy(VariantGallery.Number)){
                        await PrepareDisplay(candidate,activeId);
                        if((offer!=null && Convert.ToInt32(offer["active"])==activeId) || closing || IsDisposed)break;
                    }
                }
                var shown=matching.FirstOrDefault(r=>slotsByMarker.Values.Any(s=>s.shown && s.result==r));
                if(shown!=null)ReturnStatus("预览已写入「"+Json.Str(shown.Meta,"docName")+"」· 智能对象待整理","waiting");
                else if(offer!=null)ReturnStatus("结果已保存 · 等待操作间隙自动回填","waiting");
                else ReturnStatus("结果已保存 · 等待 PS 空闲后自动回填","waiting");return;
            }
            var compatible=active.Where(r=>documents.Any(d=>Convert.ToInt32(r.Meta["docId"])==Convert.ToInt32(d["docId"]) && (!r.Meta.ContainsKey("docWidth") || (Convert.ToInt32(r.Meta["docWidth"])==Convert.ToInt32(d["docWidth"]) && Convert.ToInt32(r.Meta["docHeight"])==Convert.ToInt32(d["docHeight"]))))).ToArray();
            if(compatible.Length==0){placementPolling.Wait(pendingKey,DateTime.UtcNow);ReturnStatus("画布尺寸已变化，恢复原尺寸后自动回填","waiting");return;}
            if(quiet && !explicitRequest)compatible=compatible.OrderBy(r=>r.Created,StringComparer.Ordinal).ToArray();
            // Give manual requests priority only among eligible results. A busy
            // background target cannot starve an unrelated foreground return.
            var requested=compatible.Where(r=>placementPolling.Includes(r.Id)).ToArray();
            explicitRequest=requested.Length>0;
            string nextResult=placementPolling.Next((explicitRequest?requested:compatible).Select(r=>r.Id),DateTime.UtcNow,explicitRequest);
            if(nextResult==null){ReturnStatus("结果已保存 · 暂不可用的方案稍后重试载入","waiting");return;}
            var result=attempted=compatible.First(r=>r.Id==nextResult);
            placingBatch=VariantGallery.BatchKey(result);
            var focused=documents.First(d=>Json.Bool(d,"active"));
            bool background=!PendingPlacement.ActiveTarget(result,focused);
            TraceReturn(external?"external-idle":background?"cross-canvas":"active-canvas");
            if(background || external){
                if(!quietNow())throw new OperationCanceledException();
                Photoshop.ReturnPermit.Value=quietNow;
            }
            // Waiting polls do not create another placement log. The separate
            // DocumentsInfo diagnostic already measures that read transaction.
            timing=new PhotoshopDiagnostics(PhotoshopDiagnosticOperation.Placement);timing.Deferred();
            timing.Stage(PhotoshopDiagnosticStage.DocumentsChecked);
            // Polling a waiting document does not change its display. Only
            // protect the transaction once an actual placement can start.
            timing.Stage(PhotoshopDiagnosticStage.PreparationBegin);
            // Detect off-line results before touching a PS layer, changing the
            // selection or creating any history entries in the user's document.
            if(!File.Exists(ResultPath(result)))throw new FileNotFoundException("结果文件暂不可用，请恢复文件后重试。");
            if(ColorPreset.Required(result.Meta)) {
                ReturnStatus("正在应用我的调色预设…","compose");
                string preparedPath=ResultPath(result);int presetDocument=Convert.ToInt32(focused["docId"]);
                // Zero-COM cross-document guard: while the user is actively working
            // on another document in Photoshop (B), never poll DocumentsInfo()
            // or steal focus/input to switch back to A. Pre-pack any ready
            // shared PSD containers offline and wait until the user switches
            // back to A (woken immediately by UpdateCanvasCaption) or leaves PS.
            if(!external && !explicitRequest){
                string activeTitle=DocumentTitleKey(PhotoshopWindow.Title(photoshop));
                if(activeTitle.Length>0){
                    var pendingAll=results.Where(r=>r.Pending).ToArray();
                    bool anyMatchesActive=pendingAll.Any(r=>string.Equals(Json.Str(r.Meta,"docName"),activeTitle,StringComparison.OrdinalIgnoreCase));
                    if(!anyMatchesActive && pendingAll.Length>0){
                        foreach(var batchGroup in pendingAll.Where(r=>BatchLayer.Single(r.Meta) && BatchLayer.Shared(r.Meta)).GroupBy(VariantGallery.BatchKey)){
                            var firstRow=batchGroup.First();
                            var batchSiblings=results.Where(r=>VariantGallery.BatchKey(r)==batchGroup.Key).ToArray();
                            var prepackRows=batchSiblings.Where(s=>(s.Pending || PendingPlacement.Loaded(s)) && !ColorPreset.Required(s.Meta) && File.Exists(ResultPath(s)) && Json.Str(s.Meta,"containerCompName").Length>0).OrderBy(VariantGallery.Number).ToArray();
                            if(prepackRows.Length==0)continue;
                            string prepackSig=string.Join(",",prepackRows.Select(s=>s.Id));
                            if(Json.Str(firstRow.Meta,"_offlinePrepackSig")==prepackSig)continue;
                            var variants=prepackRows.Select(s=>{
                                var b=Json.Array(s.Meta,s.Meta.ContainsKey("placementBounds")?"placementBounds":"bounds");
                                return new SharedVariantInput{CompName=Json.Str(s.Meta,"containerCompName"),VariantNumber=VariantGallery.Number(s),ImagePath=ResultPath(s),ImageBounds=b.Length==4?new[]{Convert.ToDouble(b[0]),Convert.ToDouble(b[1]),Convert.ToDouble(b[2]),Convert.ToDouble(b[3])}:null};
                            }).ToList();
                            var bindingRow=batchSiblings.FirstOrDefault(r=>r.Meta.ContainsKey("layerId"));
                            int bLayerId=bindingRow==null?0:Convert.ToInt32(bindingRow.Meta["layerId"]);
                            var pref=LayerProperties.PlacementChoice(batchSiblings,firstRow,bLayerId);
                            try{
                                if(await BatchLayer.PrepareOfflineAsync(ResultPath(firstRow),firstRow.Meta,variants,LayerProperties.PreferredComp(pref,firstRow,bLayerId)))
                                    firstRow.Meta["_offlinePrepackSig"]=prepackSig;
                            }catch{}
                            if(closing || IsDisposed)return;
                        }
                        string waitDoc=Json.Str(pendingAll[0].Meta,"docName");
                        placementPolling.Wait(pendingKey,DateTime.UtcNow);
                        TraceReturn("other-doc-deferred");
                        ReturnStatus("结果已就绪 · 切回「"+waitDoc+"」自动载入","waiting");
                        return;
                    }
                }
            }
            if(!SafeReturnNow(explicitRequest))throw new OperationCanceledException();
                await Task.Run(()=>ColorPreset.ApplyFile(preparedPath,presetDocument));result.Meta["colorPresetApplied"]=true;
                if(gallery!=null)gallery.Invalidate(ResultPath(result));SaveResults();
            }
            timing.Stage(PhotoshopDiagnosticStage.PreparationComplete);
            // File preparation may yield while PS closes or the queued result
            // is withdrawn. Never enter COM using a pre-await process snapshot.
            if(closing || IsDisposed || preparingUpdate || !result.Pending)return;
            var currentProcess=process;
            if(currentProcess.HasExited || currentProcess.Id!=photoshopPid ||
                Json.Str(result.Meta,"photoshopSession").Length>0 && Json.Str(result.Meta,"photoshopSession")!=PhotoshopSession(currentProcess)){
                ReturnStatus("结果已保存 · 原Photoshop会话已结束，未载入其它会话","waiting");return;
            }
            // Zero-COM cross-document guard: while the user is actively working
            // on another document in Photoshop (B), never poll DocumentsInfo()
            // or steal focus/input to switch back to A. Pre-pack any ready
            // shared PSD containers offline and wait until the user switches
            // back to A (woken immediately by UpdateCanvasCaption) or leaves PS.
            if(!external && !explicitRequest){
                string activeTitle=DocumentTitleKey(PhotoshopWindow.Title(photoshop));
                if(activeTitle.Length>0){
                    var pendingAll=results.Where(r=>r.Pending).ToArray();
                    bool anyMatchesActive=pendingAll.Any(r=>string.Equals(Json.Str(r.Meta,"docName"),activeTitle,StringComparison.OrdinalIgnoreCase));
                    if(!anyMatchesActive && pendingAll.Length>0){
                        foreach(var batchGroup in pendingAll.Where(r=>BatchLayer.Single(r.Meta) && BatchLayer.Shared(r.Meta)).GroupBy(VariantGallery.BatchKey)){
                            var firstRow=batchGroup.First();
                            var batchSiblings=results.Where(r=>VariantGallery.BatchKey(r)==batchGroup.Key).ToArray();
                            var prepackRows=batchSiblings.Where(s=>(s.Pending || PendingPlacement.Loaded(s)) && !ColorPreset.Required(s.Meta) && File.Exists(ResultPath(s)) && Json.Str(s.Meta,"containerCompName").Length>0).OrderBy(VariantGallery.Number).ToArray();
                            if(prepackRows.Length==0)continue;
                            string prepackSig=string.Join(",",prepackRows.Select(s=>s.Id));
                            if(Json.Str(firstRow.Meta,"_offlinePrepackSig")==prepackSig)continue;
                            var variants=prepackRows.Select(s=>{
                                var b=Json.Array(s.Meta,s.Meta.ContainsKey("placementBounds")?"placementBounds":"bounds");
                                return new SharedVariantInput{CompName=Json.Str(s.Meta,"containerCompName"),VariantNumber=VariantGallery.Number(s),ImagePath=ResultPath(s),ImageBounds=b.Length==4?new[]{Convert.ToDouble(b[0]),Convert.ToDouble(b[1]),Convert.ToDouble(b[2]),Convert.ToDouble(b[3])}:null};
                            }).ToList();
                            var bindingRow=batchSiblings.FirstOrDefault(r=>r.Meta.ContainsKey("layerId"));
                            int bLayerId=bindingRow==null?0:Convert.ToInt32(bindingRow.Meta["layerId"]);
                            var pref=LayerProperties.PlacementChoice(batchSiblings,firstRow,bLayerId);
                            try{
                                if(await BatchLayer.PrepareOfflineAsync(ResultPath(firstRow),firstRow.Meta,variants,LayerProperties.PreferredComp(pref,firstRow,bLayerId)))
                                    firstRow.Meta["_offlinePrepackSig"]=prepackSig;
                            }catch{}
                            if(closing || IsDisposed)return;
                        }
                        string waitDoc=Json.Str(pendingAll[0].Meta,"docName");
                        placementPolling.Wait(pendingKey,DateTime.UtcNow);
                        TraceReturn("other-doc-deferred");
                        ReturnStatus("结果已就绪 · 切回「"+waitDoc+"」自动载入","waiting");
                        return;
                    }
                }
            }
            if(!SafeReturnNow(explicitRequest))throw new OperationCanceledException();
            var displayProof=DisplayProof(result);
            timing.Stage(PhotoshopDiagnosticStage.SessionValidated);
            // Shared PSD preparation restores the original document before
            // awaiting its disk commit. Keep guards scoped to its COM scripts;
            // holding this outer screenshot would freeze the canvas while no
            // Photoshop work is running. The placement lease remains held.
            bool sharedAsync=BatchLayer.Single(result.Meta) && BatchLayer.Shared(result.Meta);
            using(var returnFrame=sharedAsync?null:PhotoshopRedrawScope.Begin()) {
            if(!sharedAsync)timing.Stage(PhotoshopDiagnosticStage.GuardReady);
            ReturnStatus("正在自动载入结果图层…","place");
            string batchId=Json.Str(result.Meta,"batchId");
            var siblings=results.Where(r=>VariantGallery.BatchKey(r)==VariantGallery.BatchKey(result)).ToArray();
            timing.Stage(PhotoshopDiagnosticStage.PlacementBegin);
            // A crash or failed history write after a successful PS operation must
            // not cause an automatic second placement on the next host start.
            result.Meta["placementStarted"]=true;
            SaveResults();
            List<FillResult> mergedPending=new List<FillResult>{result};
            if(BatchLayer.Single(result.Meta)) {
                var binding=siblings.FirstOrDefault(r=>r.Meta.ContainsKey("layerId"));
                int layerId=binding==null?0:Convert.ToInt32(binding.Meta["layerId"]);
                var preferred=LayerProperties.PlacementChoice(siblings,result,layerId);
                List<SharedVariantInput> offlineVariants=null;
                if(BatchLayer.Shared(result.Meta)){
                    int targetDocId=Convert.ToInt32(result.Meta["docId"]);
                    string targetDocName=Json.Str(result.Meta,"docName");
                    var extraPending=siblings.Where(s=>s.Id!=result.Id && s.Pending &&
                        Convert.ToInt32(s.Meta["docId"])==targetDocId && Json.Str(s.Meta,"docName")==targetDocName &&
                        !ColorPreset.Required(s.Meta) && File.Exists(ResultPath(s)) && Json.Str(s.Meta,"containerCompName").Length>0).ToArray();
                    if(extraPending.Length>0){
                        mergedPending.AddRange(extraPending);
                    }
                    var mergedIds=new HashSet<string>(mergedPending.Select(m=>m.Id));
                    var readySiblings=siblings.Where(s=>mergedIds.Contains(s.Id) || (!s.Pending && PendingPlacement.Loaded(s))).OrderBy(VariantGallery.Number).ToArray();
                    if(readySiblings.All(s=>File.Exists(ResultPath(s)) && Json.Str(s.Meta,"containerCompName").Length>0)){
                        offlineVariants=readySiblings.Select(s=>{
                            var b=Json.Array(s.Meta,s.Meta.ContainsKey("placementBounds")?"placementBounds":"bounds");
                            return new SharedVariantInput{CompName=Json.Str(s.Meta,"containerCompName"),VariantNumber=VariantGallery.Number(s),ImagePath=ResultPath(s),ImageBounds=b.Length==4?new[]{Convert.ToDouble(b[0]),Convert.ToDouble(b[1]),Convert.ToDouble(b[2]),Convert.ToDouble(b[3])}:null};
                        }).ToList();
                    }else if(extraPending.Length>0){
                        mergedPending=new List<FillResult>{result};
                    }
                }
                layerId=await BatchLayer.ApplyAsync(ResultPath(result),result.Meta,layerId,LayerProperties.AllowedFiles(siblings),background,LayerProperties.PreferredComp(preferred,result,layerId),CancellationToken.None,()=>!closing && !IsDisposed && !preparingUpdate && result.Pending && !currentProcess.HasExited && SafeReturnNow(explicitRequest),displayProof,offlineVariants);
                if(preferred!=null && !BatchLayer.Shared(result.Meta)){
                    try{BatchLayer.Apply(ResultPath(preferred),new Dictionary<string,object>(preferred.Meta),layerId,LayerProperties.AllowedFiles(siblings),background);}
                    catch(Exception e){preferred=null;WindowStateLog("selection after placement: "+SafeLog.Error(e));}
                }
                // More candidates may have landed during the asynchronous disk commit.
                if(sharedAsync)siblings=results.Where(r=>VariantGallery.BatchKey(r)==VariantGallery.BatchKey(result) && !PendingPlacement.Detached(r)).ToArray();
                foreach(var sibling in siblings){sibling.Selected=sibling.Id==(preferred??result).Id;sibling.Meta["layerId"]=layerId;}
                if(mergedPending.Count>1){
                    foreach(var mp in mergedPending){
                        if(mp.Id==result.Id)continue;
                        mp.Meta["containerCompId"]=100000+VariantGallery.Number(mp);
                        mp.Meta.Remove("_offlinePrepackSig");
                    }
                }
                BatchLayer.RecordRevision(siblings,ResultPath(result),result.Meta);
                result.Meta.Remove("_offlinePrepackSig");
            }else{result.Meta["layerId"]=FillCapture.Place(ResultPath(result),result.Meta,background,displayProof);result.Selected=VariantGallery.Number(result)==1;}
            propertiesContextReadAt=DateTime.MinValue;
            foreach(var mp in mergedPending){mp.Pending=false;mp.Meta.Remove("placementStarted");placementPolling.Complete(mp.Id);}
            TraceReturn("loaded");
            timing.Stage(PhotoshopDiagnosticStage.PlacementComplete);
            try{SaveResults();CompleteDisplay(result,displayProof);}
            catch(Exception persist){
                WindowStateLog("post-placement: "+SafeLog.Error(persist));
                ReturnStatus("已回填 · 历史或预览更新失败，请勿重复载入","partial");return;
            }
            timing.Stage(PhotoshopDiagnosticStage.ResultSaved);
            foreach(var mp in mergedPending){
                int v=VariantGallery.Number(mp);
                if(batchId.Length>0 && batchId==currentBatchId && v>=1 && v<=(generationProgress.Total-2)/4)
                    generationProgress.Complete("load",v);
            }
            if(batchId==currentBatchId && result.Meta.ContainsKey("nativeWidth"))resolutionInfo=ResolutionText(result.Meta);
            string returnedWarning=Json.Str(result.Meta,"resolutionWarning");
            if(batchId==currentBatchId && batchFailure.Length>0)ReturnStatus(BatchFailureStatus(),"partial");
            else if(siblings.Any(r=>r.Pending))ReturnStatus("已回填 "+siblings.Count(PendingPlacement.Loaded)+"/"+siblings.Length+" 张 · 其余方案自动回填中","waiting");
            else if(siblings.Any(PendingPlacement.Paused))ReturnStatus("部分方案已回填 · 失败的方案已暂停，可在任务中重试","partial");
            else ReturnStatus(returnedWarning.Length>0?returnedWarning+" · 已保留并载入结果":batchId.Length>0 && Convert.ToInt32(result.Meta["variantCount"])>1?"已回填 · 其他方案在属性中按需切换":"已自动载入独立图层 · 原图保留","complete");
        }if(!sharedAsync)timing.Stage(PhotoshopDiagnosticStage.GuardLeaseReleased);timing.Complete();}
        catch(OperationCanceledException){
            if(timing!=null)timing.Deferred();
            if(closing || IsDisposed || preparingUpdate)return;
            TraceReturn("interrupted");
            if(explicitRequest)placementPolling.Wait(pendingKey,DateTime.UtcNow);
            ReturnStatus("等待操作结束后自动回填","waiting");
        }
        catch(PhotoshopBusyException){TraceReturn("ps-busy");placementPolling.Wait(pendingKey,DateTime.UtcNow);if(timing!=null)timing.Deferred();ReturnStatus("结果已保存 · PS 忙碌，稍后自动重试载入","waiting");}
        catch(PhotoshopOutcomeUnknownException){
            if(timing!=null)timing.Failed();
            if(attempted==null){placementPolling.Wait(pendingKey,DateTime.UtcNow);ReturnStatus("暂时无法核对 PS 文档，稍后重查","waiting");return;}
            attempted.Meta.Remove("placementStarted");
            PendingPlacement.Stop(attempted,"needs-review");
            placementPolling.Complete(attempted.Id);
            try{SaveResults();}catch(Exception persist){WindowStateLog("uncertain placement: "+SafeLog.Error(persist));}
            ReturnStatus("无法确认是否已回填 · 已停止自动重试，请先检查原结果层","partial");return;
        }
        catch(Exception ex){
            if(attempted!=null && !attempted.Pending && !PendingPlacement.Detached(attempted)){
                WindowStateLog("placement display: "+SafeLog.Error(ex));
                ReturnStatus("已回填 · 进度显示暂未更新","partial");return;
            }
            TraceReturn("placement-error");
            if(timing!=null)timing.Failed();
            if(attempted==null)placementPolling.Wait(pendingKey,DateTime.UtcNow);
            else if(ex.Message.Contains("LINK_TARGET:") || ex.Message.Contains("LINK_MASK:") || placementPolling.Failed(attempted.Id,DateTime.UtcNow)){
                attempted.Meta.Remove("placementStarted");
                PendingPlacement.Stop(attempted,PendingPlacement.RetryPaused);
                try{SaveResults();}
                catch(Exception persist){
                    WindowStateLog("pause placement: "+SafeLog.Error(persist));
                    ReturnStatus("已暂停此结果，无法保存状态，请检查磁盘空间和写入权限","partial");return;
                }
                ReturnStatus("回填已暂停 · 可在任务中重试 · "+ex.Message,"partial");return;
            }
            ReturnStatus("回填未完成 · "+ex.Message,"waiting");
        }
        finally{
            Photoshop.ReturnPermit.Value=null;
            if(attempted!=null && attempted.Pending && attempted.Meta.Remove("placementStarted")){
                try{SaveResults();}catch(Exception e){WindowStateLog("placement lease: "+SafeLog.Error(e));}
            }
            if(timing!=null)timing.Dispose();placing=false;placingBatch="";Status();
        }
    }
    string BatchFailureStatus() {
        var batch=results.Where(r=>Json.Str(r.Meta,"batchId")==currentBatchId).ToArray();
        return "已载入 "+batch.Count(PendingPlacement.Loaded)+"/"+batchTotal+" 张；"+batchFailure+(batch.Any(r=>r.Pending)?" · 已保存方案仍会自动载入。":"");
    }
    static string ResolutionText(Dictionary<string,object> meta) {
        int w=Convert.ToInt32(meta["pixelWidth"]),h=Convert.ToInt32(meta["pixelHeight"]),ew=Convert.ToInt32(meta["effectiveWidth"]),eh=Convert.ToInt32(meta["effectiveHeight"]);
        string warning=GenerationPlan.ResolutionWarning(Json.Str(meta,"requestedResolution"),Convert.ToInt32(meta["nativeWidth"]),Convert.ToInt32(meta["nativeHeight"]));
        return "返回 "+meta["nativeWidth"]+"×"+meta["nativeHeight"]+" · 回填 "+w+"×"+h+((ew<w || eh<h)?" · 含放大，建议缩小选区":"")+(warning.Length>0?" · "+warning:"");
    }
    internal static bool RetainColorStages(bool fullImage,bool stainless,string workflowId){return fullImage && (stainless || ProductWorkflow.Supports(workflowId));}
    async Task<ProcessedImages> ProcessImages(string operation,string[] images,string mask,GenerationPlan plan,string reference=null,bool autoExpand=false,bool fullImage=false,CancellationToken cancellation=default(CancellationToken),bool retainColorStages=false,bool separateLayerMask=false) {
        cancellation.ThrowIfCancellationRequested();
        if(closing || IsDisposed)throw new OperationCanceledException("插件已关闭，图片处理已停止。");
        string id=Guid.NewGuid().ToString("N");var clock=System.Diagnostics.Stopwatch.StartNew();var completion=new TaskCompletionSource<ProcessedImages>();normalizers[id]=completion;
        NormalizationLog(id,"send",new{operation=operation,fullImage=fullImage,autoExpand=autoExpand,separateLayerMask=separateLayerMask,imageCount=images==null?0:images.Length,imageLengths=(images??new string[0]).Select(x=>x==null?0:x.Length).ToArray(),maskLength=mask==null?0:mask.Length,referenceLength=reference==null?0:reference.Length,width=plan.width,height=plan.height});
        using(var wait=CancellationTokenSource.CreateLinkedTokenSource(cancellation)) {
            try {
                if(imageProcessor==null || imageProcessor.IsUnavailable){if(imageProcessor!=null)imageProcessor.Dispose();imageProcessor=new CanvasImageProcessor(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"web"),FilePath("image-processing"),NormalizationLog);}
                var processing=imageProcessor.ProcessAsync(id,new { normalizeId=id,operation=operation,images=images,mask=mask,reference=reference,plan=plan,width=plan.width,height=plan.height,autoExpand=autoExpand,fullImage=fullImage,retainColorStages=retainColorStages,separateLayerMask=separateLayerMask },wait.Token);
                var finished=await Task.WhenAny(processing,Task.Delay(60000,wait.Token));
                cancellation.ThrowIfCancellationRequested();
                if(finished!=processing){NormalizationLog(id,"timeout",new{elapsedMs=clock.ElapsedMilliseconds});throw new Exception("结果合成超时，未修改 PS 原图。");}
                var processed=ReadProcessedImages(await processing);completion.TrySetResult(processed);NormalizationLog(id,"complete",new{elapsedMs=clock.ElapsedMilliseconds,width=processed.Width,height=processed.Height,effectiveWidth=processed.EffectiveWidth,effectiveHeight=processed.EffectiveHeight});return processed;
            }catch(ObjectDisposedException){
                // A normal shutdown disposes the renderer while its reply is in
                // flight. Preserve genuine disposal errors on a live host.
                if(closing || IsDisposed || cancellation.IsCancellationRequested)throw new OperationCanceledException(cancellation);
                throw;
            }finally{
                wait.Cancel();normalizers.Remove(id);
                // The linked token cancels only this job on the independent renderer.
            }
        }
    }
    static ProcessedImages ReadProcessedImages(Dictionary<string,object> data){
        string error=Json.Str(data,"error");if(error.Length>0)throw new Exception(error);
        return new ProcessedImages {Images=Json.Array(data,"images").Select(Convert.ToString).ToArray(),LayerMasks=Json.Array(data,"layerMasks").Select(Convert.ToString).ToArray(),Mask=Json.Str(data,"mask"),DetailAnchor=Json.Str(data,"detailAnchor"),SelectionContext=Json.Str(data,"selectionContext"),Context=data.ContainsKey("context")?data["context"] as Dictionary<string,object>:null,Corrections=Json.Array(data,"corrections"),ColorStages=Json.Array(data,"colorStages"),Width=Convert.ToInt32(data["width"]),Height=Convert.ToInt32(data["height"]),EffectiveWidth=Convert.ToInt32(data["effectiveWidth"]),EffectiveHeight=Convert.ToInt32(data["effectiveHeight"])};
    }
    void NormalizationLog(string id,string phase,object detail){try{lock(normalizationLogLock){var path=FilePath("normalization.log");if(File.Exists(path)&&new FileInfo(path).Length>1024*1024)File.WriteAllText(path,"");File.AppendAllText(path,DateTime.UtcNow.ToString("o")+" "+SafeLog.Normalization(id,phase,detail)+Environment.NewLine);}}catch{}}
    async Task DeliverGenerated(int index,string[] images,CancellationToken token,Dictionary<string,object> delivery){
        var plan=Json.Serializer().Deserialize<GenerationPlan>(Json.Str(delivery,"plan"));
        var meta=(Dictionary<string,object>)delivery["meta"];var snapshot=(Dictionary<string,object>)delivery["settings"];
        string reference=Json.Str(delivery,"reference"),mask=Json.Str(delivery,"mask"),batchId=Json.Str(delivery,"batchId"),batchOutputDirectory=Json.Str(delivery,"output");
        string instruction=Json.Str(delivery,"instruction"),promptMode=Json.Str(delivery,"promptMode");
        bool expanding=Json.Bool(delivery,"expanding"),fullImage=Json.Bool(delivery,"fullImage");int count=Convert.ToInt32(delivery["count"]);
        var workflow=Json.Bool(delivery,"workflow")?new StainlessWorkflow(Json.Str(delivery,"userPrompt")):null;
        var productWorkflow=ProductWorkflow.Supports(Json.Str(delivery,"workflowId"))?new ProductWorkflow(Json.Str(delivery,"workflowId"),Json.Str(delivery,"userPrompt")):null;
        var priorResult=results.FirstOrDefault(r=>Json.Str(r.Meta,"batchId")==batchId && Json.Str(r.Meta,"variant")==index.ToString());
        if(priorResult!=null && ResultAvailable(priorResult))return;
                        string currentPrompt=Json.Str(delivery,"prompt");batchCurrent=batchSaved+1;
                        generationProgress.Complete("response",index);
                        Status(fullImage?"正在合成全图方案 "+index+"/"+count+"…":"正在匹配方案 "+index+"/"+count+" 的位置和选区边缘…","compose");
                        bool retainColorStages=RetainColorStages(fullImage,workflow!=null,Json.Str(delivery,"workflowId"));
                        bool separateLayerMask=!fullImage && !expanding && Json.Bool(meta,"selection") && workflow==null && Json.Str(meta,"creationId").Length==0;
                        var composed=await ProcessImages("compose",images.Take(1).ToArray(),mask,plan,reference,expanding,fullImage,token,retainColorStages,separateLayerMask);
                        generationProgress.Complete("compose",index);
                        var resultMeta=new Dictionary<string,object>(meta);
                        resultMeta["requestedResolution"]=plan.label;resultMeta["requestedAspect"]=plan.aspect;resultMeta["requestedModel"]=Json.Str(snapshot,"imageModel");
                        resultMeta["nativeWidth"]=composed.Width;resultMeta["nativeHeight"]=composed.Height;resultMeta["effectiveWidth"]=composed.EffectiveWidth;resultMeta["effectiveHeight"]=composed.EffectiveHeight;
                        resultMeta["resolutionWarning"]=GenerationPlan.ResolutionWarning(plan.label,composed.Width,composed.Height);
                        resultMeta["batchId"]=batchId;resultMeta["variant"]=index;resultMeta["variantCount"]=count;
                        resultMeta["colorPreset"]=ColorPreset.Selected(snapshot);
                        if(plan.applyUserPreset)resultMeta["colorPresetApplied"]=true;
                        resultMeta["promptMode"]=promptMode;
                        if(Json.Str(delivery,"understandingModel").Length>0){resultMeta["understandingModel"]=delivery["understandingModel"];resultMeta["understandingEffort"]=delivery["understandingEffort"];}
                        if(workflow!=null){resultMeta["workflow"]=StainlessWorkflow.Id;resultMeta["variantLabel"]=workflow.Label(Convert.ToInt32(Json.Str(delivery,"taskIndex",index.ToString())));}
                        if(productWorkflow!=null){resultMeta["workflow"]=productWorkflow.Id;resultMeta["variantLabel"]=productWorkflow.Label(Convert.ToInt32(Json.Str(delivery,"taskIndex",index.ToString())));}
                        if(Json.Str(delivery,"workflowId")==MoveRepairSession.WorkflowId){resultMeta["workflow"]=MoveRepairSession.WorkflowId;resultMeta["variantLabel"]="移动修复 · 方案 "+Json.Str(delivery,"taskIndex",index.ToString());}
                        if(delivery.ContainsKey("candidateRequestId")){resultMeta["candidateRequestId"]=delivery["candidateRequestId"];resultMeta["candidateSlot"]=delivery["candidateSlot"];}
                        resultMeta["mappingVersion"]=2;if(composed.Corrections.Length>0)resultMeta["correction"]=composed.Corrections[0];
                        if(expanding && composed.Corrections.Length>0){
                            var correction=composed.Corrections[0] as Dictionary<string,object>;
                            var bleed=correction!=null && correction.ContainsKey("bleed")?correction["bleed"] as Dictionary<string,object>:null;
                            if(bleed!=null){
                                double bx=Convert.ToDouble(bleed["targetX"]),by=Convert.ToDouble(bleed["targetY"]);var bounds=Json.Array(meta,"bounds");
                                if(bounds.Length!=4 || double.IsNaN(bx) || double.IsNaN(by) || bx<=0 || by<=0 || bx>Math.Max(8,plan.width) || by>Math.Max(8,plan.height))throw new Exception("扩图外沿合成参数无效。");
                                resultMeta["placementBounds"]=new[]{Convert.ToDouble(bounds[0])-bx,Convert.ToDouble(bounds[1])-by,Convert.ToDouble(bounds[2])+bx,Convert.ToDouble(bounds[3])+by};
                            }
                        }
                        resolutionInfo=ResolutionText(resultMeta);
                        string patch=composed.Images[0];
                        if(!patch.StartsWith("data:image/png;base64,"))throw new Exception("选区结果格式无效。");
                        byte[] bytes=Convert.FromBase64String(patch.Substring(patch.IndexOf(',')+1));
                        if(bytes.Length>80*1024*1024)throw new Exception("生成图片超过 80 MB。");
                        string resultId=priorResult!=null?priorResult.Id:DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
                        string resultInstruction=workflow!=null?"不锈钢优化 · "+workflow.Label(Convert.ToInt32(Json.Str(delivery,"taskIndex",index.ToString()))):instruction;
                        if(productWorkflow!=null)resultInstruction=productWorkflow.Label(Convert.ToInt32(Json.Str(delivery,"taskIndex",index.ToString())));
                        if(Json.Str(delivery,"workflowId")==MoveRepairSession.WorkflowId)resultInstruction="移动修复 · 方案 "+Json.Str(delivery,"taskIndex",index.ToString());
                        if((workflow!=null || productWorkflow!=null) && Json.Str(delivery,"userPrompt").Length>0)resultInstruction+="\n"+Json.Str(delivery,"userPrompt");
                        var savedResult=new FillResult {Id=resultId,File=resultId+".png",Meta=resultMeta,Pending=Json.Str(meta,"creationId").Length==0,Instruction=resultInstruction,Prompt=currentPrompt,Created=DateTime.Now.ToString("s")};
                        string imageFile=ResultStorage.SavePng(FilePath("outputs"),batchOutputDirectory,savedResult,PngColorProfile.AsSrgb(bytes));
                        if(separateLayerMask || resultMeta.ContainsKey("inheritedLayerMaskFile")){
                            resultMeta["requiresLayerMask"]=true;
                            string maskPath=Path.ChangeExtension(imageFile,".mask.png");
                            // A recovered PNG may have an orphaned older mask. Never
                            // display that mask as if it belonged to the new result.
                            if(File.Exists(maskPath))maskPath=Path.ChangeExtension(imageFile,"."+Guid.NewGuid().ToString("N")+".mask.png");
                            string temporary=maskPath+"."+Guid.NewGuid().ToString("N")+".tmp";
                            resultMeta["layerMaskFile"]=Path.GetFileName(maskPath);
                            try{
                                if(separateLayerMask){
                                    string encoded=composed.LayerMasks==null?null:composed.LayerMasks.FirstOrDefault();
                                    if(string.IsNullOrEmpty(encoded) || !encoded.StartsWith("data:image/png;base64,",StringComparison.Ordinal))throw new InvalidDataException("未收到独立蒙版");
                                    File.WriteAllBytes(temporary,Convert.FromBase64String(encoded.Substring(encoded.IndexOf(',')+1)));
                                }else{
                                    string inherited=Json.Str(resultMeta,"inheritedLayerMaskFile");
                                    if(Path.GetFileName(inherited)!=inherited || !inherited.EndsWith(".mask.png",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                                    resultMeta["inheritedMaskGrid"]=true;
                                    File.Copy(Path.Combine(Path.GetDirectoryName(imageFile),inherited),temporary);
                                }
                                File.Move(temporary,maskPath);
                                VariantPreview.RequireMask(imageFile,resultMeta);
                            }catch(Exception err){
                                PendingPlacement.Stop(savedResult,PendingPlacement.RetryPaused);
                                WindowStateLog("layer mask save: "+SafeLog.Error(err));
                            }finally{resultMeta.Remove("inheritedLayerMaskFile");try{if(File.Exists(temporary))File.Delete(temporary);}catch(IOException){}}
                        }
                        // Preserve the untouched model output for every local
                        // composition, including feathered and expanded edits.
                        byte[] rawOriginal=null;
                        if(!fullImage){
                            rawOriginal=ResultStorage.OriginalBytes(images[0]);
                            resultMeta["originalFile"]=ResultStorage.SaveOriginalBytes(imageFile,rawOriginal);
                            if(!retainColorStages)rawOriginal=null;
                        }
                        if(retainColorStages){
                            var stageData=composed.ColorStages!=null && composed.ColorStages.Length>0?composed.ColorStages[0] as Dictionary<string,object>:null;
                            var evidence=await Task.Run(()=>ResultStorage.SaveColorStages(imageFile,images[0],stageData,ColorPreset.Selected(snapshot),plan.applyUserPreset,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"web","user-color-v1.png"),rawOriginal));
                            rawOriginal=null;
                            resultMeta["colorStages"]=evidence;
                            var original=evidence["raw"] as Dictionary<string,object>;
                            if(original!=null && Json.Str(original,"status")=="saved")resultMeta["originalFile"]=original["file"];
                        }
                        if(count>1 && Json.Str(meta,"creationId").Length==0){var first=results.FirstOrDefault(r=>Json.Str(r.Meta,"batchId")==batchId);BatchLayer.SetCanvas(resultMeta,imageFile,first==null?null:first.Meta);}
                        if(expanding && plan.smartOutpaint && !plan.manualEdgeFill && BatchLayer.Shared(resultMeta)){
                            // Save the unmasked output on exactly the same padded grid for layer comps.
                            try{
                                var alternate=Json.Serializer().Deserialize<GenerationPlan>(Json.Str(delivery,"plan"));
                                alternate.unmaskedOutpaint=true;alternate.applyUserPreset=false;
                                var full=await ProcessImages("compose",images.Take(1).ToArray(),mask,alternate,reference,true,false,token);
                                var unmasked=ResultStorage.OriginalBytes(full.Images[0]);
                                string alternatePath=Path.ChangeExtension(imageFile,".full.png");
                                using(var target=new FileStream(alternatePath,FileMode.CreateNew,FileAccess.Write))target.Write(unmasked,0,unmasked.Length);
                                resultMeta["hasFullOutpaint"]=true;
                            }catch(Exception err){WindowStateLog("outpaint alternate unavailable: "+SafeLog.Error(err));}
                        }
                        if(priorResult!=null && !PendingPlacement.Paused(savedResult)){
                            foreach(string key in new[]{"layerId","creationFilled","placementState","autoClaimed","sharedRevision","containerFile","containerCompName","containerLayerId","containerSelectedComp"})if(priorResult.Meta.ContainsKey(key))savedResult.Meta[key]=priorResult.Meta[key];
                            savedResult.Pending=priorResult.Pending;savedResult.Selected=priorResult.Selected;
                        }
                        if(priorResult==null)PendingPlacement.ClaimFirst(savedResult,results.Concat(unavailableResults));
                        if(priorResult!=null){savedResult.Created=priorResult.Created;results[results.IndexOf(priorResult)]=savedResult;}else results.Add(savedResult);
                        SaveResults();batchSaved++;generationProgress.Complete("save",index);
                        if(PendingPlacement.Cached(savedResult))generationProgress.Complete("load",index);
                        Status("已保存 "+batchSaved+"/"+count+" 张"+(Json.Str(meta,"creationId").Length>0?" · 在创作中选择结果后回填":PendingPlacement.Paused(savedResult)?" · 蒙版异常，回填已暂停":PendingPlacement.Cached(savedResult)?" · 已缓存，可在属性中切换":" · 等待回填"),Json.Str(meta,"creationId").Length>0?"saved":"place");
                        // Only this serialized consumer composes or touches PS;
                        // other requests keep running while the result is placed.
                        Tick(null,EventArgs.Empty);
    }
    async void OnMessage(object sender,CoreWebView2WebMessageReceivedEventArgs e) {
        if(!e.Source.StartsWith("https://recast-panel.local/",StringComparison.OrdinalIgnoreCase))return;
        string id="",chatRequestId="",command="",settingsOperationId="";
        try {
            var message=Json.Object(e.WebMessageAsJson);id=Json.Str(message,"id");
            var data=message.ContainsKey("data")?message["data"] as Dictionary<string,object>:null;if(data==null)data=new Dictionary<string,object>();
            object value=null;
            command=Json.Str(message,"command");
            if(command=="settings")settingsOperationId=Json.Str(data,"operationId");
            if(command=="normalize-trace")NormalizationLog(Json.Str(data,"normalizeId"),Json.Str(data,"phase"),data);
            if(command=="normalize-trace")return;
            if(preparingUpdate && command!="taskbar-rest-ready" && command!="update-state" && command!="ui-taskbar" && command!="reference-draft")throw new Exception("插件正在准备更新，请稍后重试。");
            if(canvasRead!=null && UsesPhotoshop(command)){
                // Let a read-only probe release the shared script gate before a user action.
                var probe=canvasRead;canvasActions++;
                try {
                    if(await Task.WhenAny(probe,Task.Delay(1500))!=probe)throw new Exception("Photoshop 暂时未响应，本次操作尚未提交。");
                    if(closing || preparingUpdate || IsDisposed)return;
                } finally {canvasActions--;}
            }
            switch(command) {
            case "prepare-ui-reload":
                if(!settingsExpanded || studioOpen || dragging || resizing)throw new Exception("请在插件更新页刷新界面。");
                RequireUpdateIdle();preparingUpdate=true;
                try {
                    await SaveUpdateDrafts();RequireUpdateIdle();
                    value=true;
                } finally {preparingUpdate=false;}
                break;
            case "api-profile-test":value=await ApiProfiles.Test(data);break;
            case "api-ping":value=await ApiDiagnosticsService.PingAsync(Json.Str(data,"baseUrl"),settings);break;
            case "usage-stats":value=UsageStatsService.Compute(results,DateTime.Now);break;
            case "custom-skills-list":
                value=new{skills=CustomSkills.Load(folder).ToArray()};
                break;
            case "custom-skills-save":
                value=new{skills=CustomSkills.Upsert(folder,data).ToArray()};
                break;
            case "custom-skills-delete":
                value=new{skills=CustomSkills.Delete(folder,Json.Str(data,"id")).ToArray()};
                break;
            case "team-config-export":
                value=new{bundleJson=Json.Encode(CustomSkills.ExportTeamBundle(folder,settings))};
                break;
            case "team-config-import":{
                var imported=CustomSkills.ImportTeamBundle(folder,Json.Str(data,"bundleJson"),settings);
                if(Json.Bool(imported,"updatedEndpoint"))configFile.SaveChecked(Json.Encode(settings));
                value=imported;
                break;
            }
            case "env-check":
                value=await Task.Run(()=>EnvironmentCheck.Run(folder,Json.Str(settings,"outputDirectory"),settings,apiKey));
                break;
            case "api-profile-lock":
            case "api-profile-unlock":value=ApiProfiles.Credential(command,data);break;
            case "settings-read":
                // Recovery reads do not repeat init's popup disposal, UPI
                // registration, or startup status side effects.
                var readReferences=await LoadReferences();if(closing || IsDisposed)return;
                value=new {settings=settings,autostartEnabled=AutostartPreferences.Enabled(folder),defaultOutputDirectory=FilePath("outputs"),apiKey=apiKey,models=ModelCatalog.For(settings),panel=new{pinned=pinned,autoRest=autoRest},interrupted=Interrupted(),references=readReferences,pluginUpdate=PluginUpdateView(),referencePopup=true};break;
            case "init":
                if(referencePopup!=null){referencePopup.Dispose();referencePopup=null;}
                bool currentTaskbar=Json.Str(data,"pageRelease")==BuildInfo.Version && Json.Str(data,"taskbarStyle")=="current";
                WindowStateLog("startup page init received; taskbar release="+(currentTaskbar?BuildInfo.Version:"unverified"));
                var initialReferences=await LoadReferences();if(closing || IsDisposed)return;
                initialized=true;value=new {settings=settings,autostartEnabled=AutostartPreferences.Enabled(folder),defaultOutputDirectory=FilePath("outputs"),apiKey=apiKey,models=ModelCatalog.For(settings),panel=new{pinned=pinned,autoRest=autoRest},interrupted=Interrupted(),references=initialReferences,pluginUpdate=PluginUpdateView(),referencePopup=true};Status();PostPluginUpdate();break;
            case "cloud-api-import":
                if(job!=null || capturingReference || placing)throw new Exception("请等待当前任务结束后更新云端模型目录。");
                var directInput=new Dictionary<string,object>(settings);
                var directSettings=await Task.Run(()=>{string cli=DesignFlow.Locate(Json.Str(directInput,"designflowCli"));return ModelCatalog.ImportDirect(directInput,DesignFlow.Run(new[]{"model","ls"},cli),DesignFlowMigration.ConfigAddress(cli));});
                if(job!=null || capturingReference || placing || Json.Encode(settings)!=Json.Encode(directInput))throw new Exception("设置或任务已变化，未覆盖模型目录。");
                configFile.SaveChecked(Json.Encode(directSettings));settings=directSettings;value=new{settings=settings,models=ModelCatalog.For(settings)};break;
            case "designflow-state":value=await Task.Run(()=>DesignFlow.ReadState(Json.Str(settings,"designflowCli")));break;
            case "designflow-migrate":
                if(job!=null || capturingReference || placing)throw new Exception("请等待当前任务结束后合并模型入口。");
                var migrationInput=new Dictionary<string,object>(settings);
                var migrationState=await Task.Run(()=>DesignFlow.ReadState(Json.Str(migrationInput,"designflowCli")));
                var migrationSettings=await Task.Run(()=>DesignFlowMigration.Prepare(migrationInput,migrationState,DesignFlowMigration.ConfigAddress(DesignFlow.Locate(Json.Str(migrationInput,"designflowCli")))));
                if(job!=null || capturingReference || placing || Json.Encode(settings)!=Json.Encode(migrationInput))throw new Exception("设置或任务已变化，未覆盖；请重新检查连接。");
                configFile.SaveChecked(Json.Encode(migrationSettings));settings=migrationSettings;value=settings;break;
            case "designflow-settings":
                if(job!=null || capturingReference || placing)throw new Exception("请先等待当前任务结束。");
                var desSettings=new Dictionary<string,object>(settings);
                foreach(string field in new[]{"designflowAspect","designflowSize","designflowCanvas","designflowCli"})if(data.ContainsKey(field))desSettings[field]=data[field];
                if(Json.Str(desSettings,"designflowCli").Length>0)DesignFlow.Locate(Json.Str(desSettings,"designflowCli"));
                if(Json.Str(desSettings,"generationChannel")=="designflow"){
                    var desState=await Task.Run(()=>DesignFlow.ReadState(Json.Str(desSettings,"designflowCli")));
                    desSettings=DesignFlow.SelectModel(desSettings,Json.Str(desSettings,"designflowModel"),Json.Str(settings,"designflowCount","1"),desState);
                }
                if(job!=null || capturingReference || placing)throw new Exception("请先等待当前任务结束。");
                configFile.SaveChecked(Json.Encode(desSettings));settings=desSettings;value=settings;break;
            case "designflow-cli-path":
                using(var desDialog=new OpenFileDialog{Title="选择 DesignFlow 官方命令程序",Filter="DesignFlow CLI|designflow.exe",CheckFileExists=true}){if(desDialog.ShowDialog(this)==DialogResult.OK)value=DesignFlow.Locate(desDialog.FileName);}break;
            case "designflow-jobs":value=new DesignFlowJobs(folder).List();break;
            case "designflow-recover":
                historyFile.RequireWritable();
                if(job!=null || capturingReference || placing)throw new Exception("请先等待当前任务结束。");
                var desRecoverStore=new DesignFlowJobs(folder);var desRecoverJob=desRecoverStore.Load(Json.Str(data,"requestId"));
                job=new CancellationTokenSource(TimeSpan.FromMinutes(10));
                try{
                    if(desRecoverJob.deliveries==null || desRecoverJob.deliveries.Length!=desRecoverJob.expected)throw new Exception("原任务缺少回填信息，未重新提交。");
                    currentBatchId=Json.Str(desRecoverJob.deliveries[0],"batchId");int requestedDesCount=GenerationBatch.Count(Json.Str(desRecoverJob.deliveries[0],"count",desRecoverJob.expected.ToString()));batchTotal=requestedDesCount*Math.Max(1,desRecoverJob.generationBatchSize);batchSaved=results.Count(r=>Json.Str(r.Meta,"batchId")==currentBatchId);generationProgress.Start(requestedDesCount);generationProgress.IncludeCandidates(batchTotal);generationProgress.Complete("capture");generationProgress.Complete("prepare");Status("只查询 DesignFlow 原任务，不重新提交…","generate");
                    var recoveredDes=await Task.Run(()=>desRecoverStore.Recover(desRecoverJob,job.Token));
                    await DeliverDesignFlowCandidates(desRecoverStore,desRecoverJob,recoveredDes,job.Token);
                    Status("DesignFlow 原任务已取回，结果已进入现有回填流程。","complete");value=true;
                }finally{job.Dispose();job=null;Status();}break;
            case "flowith-state":
                var flowithState=await Task.Run(()=>FlowithCowork.ReadState(Json.Str(settings,"flowithAccountId")));
                if(flowithState.loggedIn && String.IsNullOrWhiteSpace(Json.Str(settings,"flowithAccountId")) && !String.IsNullOrWhiteSpace(flowithState.userId)){
                    SetPreference("flowithAccountId",flowithState.userId);
                    flowithState.message += " 已绑定此账号。";
                }
                RememberCreationCatalog(flowithState);value=flowithState;break;
            case "flowith-free-state":
                string freeAccount=Json.Str(settings,"flowithAccountId");
                int freeCount=GenerationBatch.Count(Json.Str(data,"count","1"));
                value=FlowithFreeCapabilities.Read(freeAccount,freeCount,Json.Str(settings,"flowithModel"));break;
            case "flowith-free-mode":
                if(job!=null || placing || capturingReference)throw new Exception("请先等待当前任务结束。");
                if(Json.Str(settings,"generationChannel")!="flowith")throw new Exception("请先选择 Flowith 模型。");
                bool freeEnabled=Json.Bool(data,"enabled");
                string freeModel=Json.Str(settings,"flowithModel"),freeIdentity=Json.Str(settings,"flowithAccountId"),freeQuantity=Json.Str(settings,"flowithCount","1");
                if(freeEnabled)await Task.Run(()=>FlowithCowork.VerifyIndependentUnlimited(freeModel,GenerationBatch.Count(freeQuantity),freeIdentity));
                if(Json.Str(settings,"generationChannel")!="flowith" || freeModel!=Json.Str(settings,"flowithModel") || freeIdentity!=Json.Str(settings,"flowithAccountId") || freeQuantity!=Json.Str(settings,"flowithCount","1"))throw new Exception("模型或账号已变化，请重新开启免费模式。");
                if(job!=null || placing || capturingReference)throw new Exception("请先等待当前任务结束。");
                SetPreference("flowithFreeMode",freeEnabled);value=settings;break;
            case "flowith-settings":
                if(job!=null || placing || capturingReference)throw new Exception("请先等待当前任务结束。");
                var fs=new Dictionary<string,object>(settings);
                foreach(string field in new[]{"generationChannel","flowithModel","flowithAspect","flowithSize","flowithCount","apiCount"})if(data.ContainsKey(field))fs[field]=data[field];
                fs.Remove("flowithCanvas");
                if(data.ContainsKey("flowithModel") || data.ContainsKey("flowithAspect") || data.ContainsKey("flowithSize")){
                    var catalog=await Task.Run(()=>FlowithCowork.ReadState(Json.Str(settings,"flowithAccountId")));RememberCreationCatalog(catalog);var selected=(catalog.models??new FlowithModelInfo[0]).FirstOrDefault(m=>m.id==Json.Str(fs,"flowithModel"));
                    if(job!=null || placing || capturingReference)throw new Exception("请先等待当前任务结束。");
                    if(selected==null || !selected.supportsSizing)throw new Exception("Flowith 当前模型未提供可用的比例/尺寸目录，请重新选择模型。");
                    string aspect=Json.Str(fs,"flowithAspect","auto"),size=Json.Str(fs,"flowithSize","2k");
                    if(aspect!="auto" && !selected.supportedAspectRatios.Contains(aspect))throw new Exception("所选 Flowith 模型不支持该画幅比例。");
                    string[] offered=selected.supportedImageSizes;
                    if(selected.sizesByAspect!=null && aspect!="auto" && selected.sizesByAspect.ContainsKey(aspect))offered=selected.sizesByAspect[aspect];
                    if(!String.Equals(size,"auto",StringComparison.OrdinalIgnoreCase) && !offered.Contains(size,StringComparer.OrdinalIgnoreCase))throw new Exception("所选 Flowith 模型不支持该尺寸与画幅组合。");
                    fs["flowithAspect"]=aspect;fs["flowithSize"]=String.Equals(size,"auto",StringComparison.OrdinalIgnoreCase)?"auto":offered.First(t=>String.Equals(t,size,StringComparison.OrdinalIgnoreCase));
                }
                ApiClient.ValidateSettings(fs);configFile.SaveChecked(Json.Encode(fs));settings=fs;value=settings;break;
            case "channel-count":
                if(!AcceptsNext)throw new Exception("请在当前任务完成后调整生成数量。");
                string countChannel=Json.Str(data,"channel","api");string countDraft=Json.Str(data,"count","1");GenerationBatch.Count(countDraft);
                if(countChannel!="api" && countChannel!="flowith" && countChannel!="designflow")throw new Exception("生图渠道无效。");
                var countSettings=new Dictionary<string,object>(settings);
                countSettings[countChannel+"Count"]=countDraft;countSettings[countChannel+"CountExplicit"]=true;
                configFile.SaveChecked(Json.Encode(countSettings));settings=countSettings;value=settings;break;
            case "flowith-login":
                if(job!=null)throw new Exception("请先等待当前任务结束。");
                value=await Task.Run(()=>FlowithCowork.Login());
                var afterLogin=await Task.Run(()=>FlowithCowork.ReadState(Json.Str(settings,"flowithAccountId")));
                if(!afterLogin.loggedIn)throw new Exception(afterLogin.message);
                break;
            case "api-responses":
                var responseStore=new ApiResponseJournal(folder);
                var apiHistory=results.Select(r=>new{key=Json.Str(r.Meta,"batchId")+":"+Json.Str(r.Meta,"variant"),path=ResultPath(r)}).ToArray();
                value=await Task.Run(()=>{
                    var warnings=new List<string>();
                    var available=apiHistory.Where(r=>File.Exists(r.path)).Select(r=>r.key).Distinct().ToArray();
                    var records=responseStore.Batches(warnings).Where(b=>b.deliveries.All(d=>Json.Str(CodexRpc.GetObject(d,"meta"),"creationId").Length==0)).ToArray();
                    var batches=records.Where(b=>Enumerable.Range(1,b.deliveries.Length).Any(i=>!available.Contains(b.batchId+":"+i))).Select(b=>responseStore.View(b,available)).ToArray();
                    return new{batches=batches,warnings=warnings,cacheBytes=records.Sum(record=>responseStore.LocalBytes(record))};
                });break;
            case "api-response-recover":
                historyFile.RequireWritable();
                if(job!=null || capturingReference || placing)throw new Exception("请先等待当前任务结束。");
                var localStore=new ApiResponseJournal(folder);var localBatch=localStore.Load(Json.Str(data,"requestId"));
                if(localBatch.deliveries.Any(d=>Json.Str(CodexRpc.GetObject(d,"meta"),"creationId").Length>0))throw new Exception("请在原创作对话中恢复此结果。");
                job=new CancellationTokenSource(TimeSpan.FromMinutes(10));
                try{
                    Status("正在核对原请求，不会重新生图","prepare");
                    if(!await Task.Run(()=>localStore.Downloads(localBatch).Length>0 || localStore.Received(localBatch).Length>0))throw new Exception("缺少可用原图或回执，已保留原记录。未重新提交。");
                    var errors=new List<string>();await RecoverApiResponses(localStore,localBatch,job.Token,errors);
                    var savedKeys=results.Where(ResultAvailable).Select(r=>Json.Str(r.Meta,"batchId")+":"+Json.Str(r.Meta,"variant")).Distinct().ToArray();
                    var localView=await Task.Run(()=>localStore.View(localBatch,savedKeys));int saved=Convert.ToInt32(localView["saved"]);
                    string responseMessage="原请求已保存 "+saved+"/"+localBatch.deliveries.Length+" 张；"+(saved<localBatch.deliveries.Length?"未返回或未能合成的方案仍保留未完成状态；":"")+"未重新生图。"+(errors.Count>0?string.Join("；",errors):"");
                    Status(responseMessage,results.Any(r=>r.Pending && VariantGallery.BatchKey(r)==localBatch.batchId)?"waiting":"saved");localView["message"]=responseMessage;value=localView;
                }
                finally{job.Dispose();job=null;Status();}break;
            case "flowith-jobs":value=new FlowithJobs(folder).List();break;
            case "flowith-recover":
                historyFile.RequireWritable();
                if(job!=null || capturingReference || placing)throw new Exception("请先等待当前任务结束。");
                var recoverStore=new FlowithJobs(folder);var recoverJob=recoverStore.Load(Json.Str(data,"requestId"));
                if(recoverJob.state=="delivered"){value=true;break;}
                job=new CancellationTokenSource(TimeSpan.FromMinutes(10));
                try{
                    var delivery=recoverJob.delivery;if(delivery==null)throw new Exception("原任务缺少回填上下文，未重新提交。");
                    currentBatchId=Json.Str(delivery,"batchId");batchTotal=Convert.ToInt32(delivery["count"]);batchSaved=results.Count(r=>Json.Str(r.Meta,"batchId")==currentBatchId);generationProgress.Start(batchTotal);Status("只查询 Flowith 原任务，不重复提交…","generate");
                    var recovered=await Task.Run(()=>recoverStore.Recover(recoverJob.requestId,job.Token));
                    await recoverStore.DeliverRecovered(recoverJob.requestId,recovered,job.Token,candidate=>DeliverGenerated(candidate.index,new[]{candidate.image},job.Token,candidate.delivery));
                    recoverJob=recoverStore.Load(recoverJob.requestId);
                    bool recoveryPending=results.Any(r=>r.Pending&&Json.Str(r.Meta,"batchId")==currentBatchId);
                    string recoveryMessage=recoverJob.state=="partial-failed"?"成功图片已保存；失败方案已记录，未重新生成":recoverJob.state=="partial-pending"?"已完成图片已保存，其余仍可恢复原任务":recoveryPending?"原任务结果已保存 · 等待自动载入":"原任务结果已保存 · 未重新提交";
                    Status(recoveryMessage,recoveryPending?"waiting":"complete");value=new{message=recoveryMessage,state=recoverJob.state};
                }finally{job.Dispose();job=null;Status();}break;
            case "startup-setting":value=AutostartPreferences.Set(folder,Json.Bool(data,"enabled"));break;
            case "update-state":value=PluginUpdateView();break;
            case "update-config":if(pluginUpdates==null)throw new Exception("更新服务尚未就绪。");pluginUpdates.Configure(Json.Str(data,"repository"),Json.Bool(data,"autoCheck"),Json.Bool(data,"autoDownload"));value=PluginUpdateView();break;
            case "update-check":if(pluginUpdates==null)throw new Exception("更新服务尚未就绪。");await pluginUpdates.Check();value=PluginUpdateView();break;
            case "update-download":if(pluginUpdates==null)throw new Exception("更新服务尚未就绪。");await pluginUpdates.Download();value=PluginUpdateView();break;
            case "update-install":value=await PreparePluginUpdate(false);break;
            case "update-rollback":value=await PreparePluginUpdate(true);break;
            case "reference-draft":await SaveReferences(data);value=true;break;
            case "layer-studio":OpenLayerStudio();value=true;break;
            case "banana-native":value=await BananaNative(data);break;
            case "capture-current-reference":value=await CaptureCurrentReference();break;
            case "preview-current-canvas":value=await PreviewCurrentCanvas();break;
            case "reference-mentions":PresentReferenceMentions(data);return;
            case "taskbar-rest-ready":
                CompleteTaskbarRest(Convert.ToInt32(data["serial"]));
                value=true;break;
            case "taskbar-restore":SetTaskbarResting(false);value=true;break;
            case "taskbar-rest-state":value=new{taskbarResting=taskbarResting};break;
            case "editor-toggle":
                CloseOptionsViewportForWindowAction();
                SetTaskbarResting(false);
                editorExpanded=!editorExpanded;dragging=false;resizing=false;dragTimer.Stop();ResizeTaskbar();Tick(null,EventArgs.Empty);Post(new{editorExpanded=editorExpanded});value=new{expanded=editorExpanded};break;
            case "preview-image":
                var preview=Json.Str(data,"source")=="current"?(Dictionary<string,object>)await CaptureCurrentReference():data;
                value=ImagePreviewWindow.ShowImage(this,folder,Json.Str(preview,"name"),Json.Str(preview,"dataUrl"));break;
            case "copy-current-canvas":value=await CopyCurrentCanvas();break;
            case "clipboard-reference":value=ClipboardReference.Read(int.MaxValue);break;
            case "resize":
                if(InterfacePreferences.Get(folder)!="classic" && !settingsExpanded && !taskbarResting){
                    bool closedPopup=CloseOptionsViewportForWindowAction();
                    dragging=false;resizing=true;resizeStartSize=Size;resizeOrigin=PointToScreen(Point.Empty);resizeEdge=TaskbarSizing.ResizeEdge(Json.Str(data,"edge",Json.Str(data,"axes")=="xy"?"se":"e"));dragPointer=Cursor.Position;
                    double surfaceWidth=Convert.ToDouble(data["width"]),surfaceHeight=Convert.ToDouble(data["height"]);
                    // Closing a menu can restore the compact height before this
                    // message arrives. In that case use the current screen cursor
                    // rather than remapping a point from the old, taller surface.
                    if(!closedPopup && surfaceWidth>0 && surfaceHeight>0 && Math.Abs(surfaceHeight*web.ClientSize.Width/surfaceWidth-web.ClientSize.Height)<=2)dragPointer=web.PointToScreen(new Point((int)Math.Round(Convert.ToDouble(data["x"])*web.ClientSize.Width/surfaceWidth),(int)Math.Round(Convert.ToDouble(data["y"])*web.ClientSize.Height/surfaceHeight)));
                    MoveResize();dragTimer.Start();
                }value=true;break;
            case "resize-reset":CloseOptionsViewportForWindowAction();editorExpanded=false;Post(new{editorExpanded=false});composerWidth=TaskbarSizing.DefaultWidth;composerHeight=TaskbarSizing.DefaultHeight;ResizeTaskbar();SavePanelState();value=true;break;
            case "resize-step":CloseOptionsViewportForWindowAction();if(Json.Str(data,"axis")=="y")composerHeight=TaskbarSizing.Height(composerHeight+Math.Sign(Convert.ToInt32(data["direction"]))*20);else{int oldWidth=composerWidth;composerWidth=TaskbarSizing.Width(composerWidth+Math.Sign(Convert.ToInt32(data["direction"]))*20);composerHeight=TaskbarSizing.LinkedHeight(oldWidth,composerHeight,composerWidth);}ResizeTaskbar();SavePanelState();value=true;break;
            case "ui-composing":composingText=Json.Bool(data,"active");taskbarRestPolicy.Reset();value=true;break;
            case "ui-init":composingText=false;canvasFlags=null;indicatorVisit.Reset();nextCanvasPoll=DateTime.MinValue;PostMaterialOrigin();object taskbar=null;try{if(File.Exists(FilePath("taskbar.json")))taskbar=Json.Object(File.ReadAllText(FilePath("taskbar.json")));}catch(Exception ex){WindowStateLog("taskbar draft read failed: "+SafeLog.Error(ex));}taskbar=RestoreMoveRepairDraft(taskbar);value=new{appearance=InterfacePreferences.Get(folder),theme=InterfacePreferences.GetTheme(folder),panelSetupStatus=panelSetupStatus,editorExpanded=editorExpanded,taskbarResting=taskbarResting,taskbar=taskbar};break;
            case "ui-appearance":ChangeAppearance(Json.Str(data,"appearance"));value=true;break;
            case "ui-theme":ChangeTheme(Json.Str(data,"theme"));value=true;break;
            case "ui-taskbar":AtomicWrite(FilePath("taskbar.json"),Json.Encode(MoveRepairDraft(data)));value=true;break;
            case "panel-setup":SetupProperties();value=true;break;
            case "properties-open":
                if(startupMode.IsDiagnostic)throw new Exception("隔离测试不打开真实 Photoshop 面板。");
                OpenNativeProperties();value=true;break;
            case "properties-docked-open":
                if(startupMode.IsDiagnostic)throw new Exception("隔离测试不打开真实 Photoshop 面板。");
                OpenNativeProperties();value=true;break;
            case "chat-open":
                if(startupMode.IsDiagnostic)throw new Exception("启动隔离测试不调用 Codex 对话。");
                CollapseEditor();
                EnsureChat();
                value=new{visible=chat.Toggle(photoshop)};Status();break;
            case "chat-generation-reject":CompleteChatGeneration(Json.Str(data,"chatRequestId"),Json.Str(data,"error","任务栏未能开始生图。"));value=true;break;
            case "select-model":
                if(!AcceptsNext || placing || capturingReference)throw new Exception("请在当前任务完成后切换模型。");
                string selectedChannel=Json.Str(data,"channel","api");
                FlowithModelInfo[] selectedCatalog=null;
                if(selectedChannel=="flowith")selectedCatalog=(await Task.Run(()=>FlowithCowork.ReadState(Json.Str(settings,"flowithAccountId")))).models;
                if(!AcceptsNext || placing || capturingReference)throw new Exception("请在当前任务完成后切换模型。");
                var routedSettings=selectedChannel=="designflow"?DesignFlow.SelectModel(settings,Json.Str(data,"model"),Json.Str(data,"count","1"),await Task.Run(()=>DesignFlow.ReadState(Json.Str(settings,"designflowCli")))):FlowithCowork.SelectModel(settings,selectedChannel,Json.Str(data,"model"),Json.Str(data,"count",Json.Str(settings,Json.Str(settings,"generationChannel","api")+"Count","1")),selectedCatalog);
                if(!AcceptsNext || placing || capturingReference)throw new Exception("请在当前任务完成后切换模型。");
                if(data.ContainsKey("countExplicit"))routedSettings[Json.Str(settings,"generationChannel","api")+"CountExplicit"]=Json.Bool(data,"countExplicit");
                RememberModelOptions(settings,routedSettings);
                configFile.SaveChecked(Json.Encode(routedSettings));settings=routedSettings;value=settings;break;
            case "select-resolution":
                if(!AcceptsNext)throw new Exception("请在当前任务完成后切换清晰度。");
                string resolution=Json.Str(data,"resolution");if(!new[]{"auto","2K","4K","default"}.Contains(resolution))throw new Exception("无效的清晰度。");
                if((resolution=="2K" || resolution=="4K") && !ModelCatalog.SupportsResolutionTiers(Json.Str(settings,"imageModel"),Json.Str(settings,"imageProtocol")))throw new Exception("此模型尚未适配 2K/4K 档位，请用自动或平台默认；自定义尺寸可在接口参数中填写。");
                SetPreference("resolution",resolution);value=settings;break;
            case "select-mask":
                if(job!=null || placing || capturingReference)throw new Exception("当前任务结束后即可调整蒙版。");
                if(!data.ContainsKey("enabled") || !(data["enabled"] is bool))throw new Exception("蒙版设置无效。");
                SetPreference("sendMask",Json.Bool(data,"enabled"));value=settings;break;
            case "select-color-preset":
                if(job!=null)throw new Exception("请在当前任务完成后切换调色预设。");
                var presetSettings=new Dictionary<string,object>(settings);presetSettings["colorPreset"]=Json.Str(data,"colorPreset","none");ColorPreset.Selected(presetSettings);
                configFile.SaveChecked(Json.Encode(presetSettings));settings=presetSettings;value=settings;break;
            case "settings":
                settingsSaveReceipts.Run(Json.Str(data,"operationId"),()=>{
                var next=(Dictionary<string,object>)data["settings"];string nextKey=Json.Str(data,"apiKey");
                // Older pages sent a key only for the active API provider.
                // New pages explicitly distinguish unchanged and cleared keys.
                bool apiKeyChanged=data.ContainsKey("apiKeyChanged")?Json.Bool(data,"apiKeyChanged"):Json.Str(next,"generationChannel","api")=="api";
                ApiSettingsPersistence.Validate(settings,next,apiKeyChanged);
                ColorPreset.Selected(next);
                next["outputDirectory"]=ResultStorage.Normalize(Json.Str(next,"outputDirectory"));
                ResultStorage.Prepare(next,folder);
                configFile.RequireWritable();
                string savedApiKey=ApiSettingsPersistence.Save(folder,settings,next,apiKey,nextKey,apiKeyChanged,configFile.SaveChecked);
                settings=next;apiKey=savedApiKey;
                });value=true;break;
            case "expand":
                if(Json.Bool(data,"open") || Json.Bool(data,"optionsOpen"))SetTaskbarResting(false);
                settingsExpanded=Json.Bool(data,"open");referencesExpanded=Json.Bool(data,"referencesOpen");
                optionsExpanded=Json.Bool(data,"optionsOpen");
                SetPopupViewport(optionsExpanded || modelMenuExpanded);value=true;break;
            case "model-menu-viewport":
                if(Json.Bool(data,"open"))SetTaskbarResting(false);
                modelMenuExpanded=Json.Bool(data,"open");
                SetPopupViewport(optionsExpanded || modelMenuExpanded);value=true;break;
            case "popup-surfaces":
                PublishPopupSurfaces(data);
                return;
            case "popup-pointer-state":
                popupPointerInteraction=Json.Bool(data,"active");
                // If Chromium lost pointerup while its scrollbar was captured,
                // the web side releases the temporary focus guard on timeout.
                // Reconcile the missed focus-loss then; ordinary blur remains
                // immediate, while a completed scrollbar gesture keeps its menu.
                if(!popupPointerInteraction && Json.Bool(data,"timedOut") && !focusGuard.IsFocused && (optionsExpanded || modelMenuExpanded)){
                    if(!dragging && !resizing){CloseOptionsViewportForWindowAction();CollapseEditor();}
                    Post(new{taskbarFocused=false,popupInteractionProtected=false});
                }
                value=true;break;
            case "link-arm":value=await ArmLinkReceive();break;
            case "link-route":value=RouteLinkReceive(Json.Str(data,"ticket"),Json.Str(data,"route"));break;
            case "link-release":value=CancelLinkReceive(Json.Str(data,"ticket"));break;
            case "link-apply":value=await ApplyLinkReceive(Json.Str(data,"ticket"));break;
            case "variants":value=GalleryView(Json.Str(data,"batchId",galleryBatchId));break;
            case "select-variant":
                if(placing || capturingReference || PhotoshopScriptGate.Executing)throw new Exception("PS 正在处理画面，请稍后重试。");
                if(data.ContainsKey("batchId") && (currentBatchId!=Json.Str(data,"batchId") || !results.Any(r=>r.Id==Json.Str(data,"resultId") && VariantGallery.BatchKey(r)==currentBatchId)))throw new Exception("已切换任务，请重新选择方案。");
                placing=true;UpdateBridgeActivity();
                try{value=SelectVariant(Json.Str(data,"resultId"));}finally{placing=false;lastPropertiesContext=null;UpdateBridgeActivity();}
                break;
            case "hide":HideTaskbar();value=true;break;
            case "auto-rest":autoRest=Json.Bool(data,"enabled",true);taskbarRestPolicy.Reset();SavePanelState();value=true;break;
            case "pin":
                CloseOptionsViewportForWindowAction();
                pinned=Json.Bool(data,"pinned");dragging=false;resizing=false;dragTimer.Stop();
                Rect pinRect;if(GetWindowRect(photoshop,out pinRect)){var position=PointToScreen(Point.Empty);offset=new Point(position.X-pinRect.Left,position.Y-pinRect.Top);positioned=true;}
                SavePanelState();value=new{pinned=pinned};break;
            case "drag":
                if(!pinned){
                    bool closedPopup=CloseOptionsViewportForWindowAction();
                    dragPosition=PointToScreen(Point.Empty);dragPointer=Cursor.Position;
                    // The async WebView message may arrive after a quick drag has
                    // already moved the pointer. Preserve the actual press point.
                    if(!closedPopup && data.ContainsKey("width") && data.ContainsKey("height")){
                        double width=Convert.ToDouble(data["width"]),height=Convert.ToDouble(data["height"]);
                        if(width>0 && height>0)dragPointer=web.PointToScreen(new Point((int)Math.Round(Convert.ToDouble(data["x"])*web.ClientSize.Width/width),(int)Math.Round(Convert.ToDouble(data["y"])*web.ClientSize.Height/height)));
                    }
                    resizing=false;dragging=true;MoveDrag();dragTimer.Start();
                }value=true;break;
            case "choose-output-directory":
                using(var dialog=new FolderBrowserDialog {Description="选择生成图片的结果保存目录",ShowNewFolderButton=true}) {
                    dialog.SelectedPath=ResultStorage.DirectoryFor(new Dictionary<string,object>{{"outputDirectory",Json.Str(data,"directory")}},folder);
                    value=dialog.ShowDialog(this)==DialogResult.OK?dialog.SelectedPath:null;
                }break;
            case "outputs":
                string outputDirectory=ResultStorage.DirectoryFor(settings,folder);Directory.CreateDirectory(outputDirectory);
                Process.Start(new ProcessStartInfo(outputDirectory){UseShellExecute=true});value=true;break;
            case "place":if(!startupMode.AllowPhotoshopReads)throw new Exception("启动隔离测试不访问 Photoshop 文档。");value=RequestPlacement(Json.Str(data,"batchId",VisibleBatch()),Json.Bool(data,"stop"));break;
            case "cancel":
                if(data.ContainsKey("jobId") && (!Object.ReferenceEquals(job,publishedJob) || Json.Str(data,"jobId")!=publishedJobId)){
                    Status();value=false;break;
                }
                if(job==null){Status();value=false;break;}if(runs.Count>0)runs[0].userStopped=true;job.Cancel();StopMoveRepair();Status();value=true;break;
            case "move-repair-begin":value=await BeginMoveRepair();break;
            case "move-repair-leave":LeaveMoveRepair();value=true;break;
            case "normalized":
                string normalizeId=Json.Str(data,"normalizeId");TaskCompletionSource<ProcessedImages> task;
                NormalizationLog(normalizeId,"ack",new{error=Json.Str(data,"error"),imageCount=Json.Array(data,"images").Length,width=Json.Str(data,"width"),height=Json.Str(data,"height"),payloadLength=e.WebMessageAsJson.Length});
                if(normalizers.TryGetValue(normalizeId,out task)) {
                    string error=Json.Str(data,"error");
                    if(error.Length>0)task.TrySetException(new Exception(error));else task.TrySetResult(new ProcessedImages {Images=Json.Array(data,"images").Select(Convert.ToString).ToArray(),Mask=Json.Str(data,"mask"),DetailAnchor=Json.Str(data,"detailAnchor"),SelectionContext=Json.Str(data,"selectionContext"),Context=data.ContainsKey("context")?data["context"] as Dictionary<string,object>:null,Corrections=Json.Array(data,"corrections"),ColorStages=Json.Array(data,"colorStages"),Width=Convert.ToInt32(data["width"]),Height=Convert.ToInt32(data["height"]),EffectiveWidth=Convert.ToInt32(data["effectiveWidth"]),EffectiveHeight=Convert.ToInt32(data["effectiveHeight"])});
                }value=true;break;
            case "restore-references":
                string referenceReceipt=Json.Str(data,"receipt");
                if(!recoveryDrafts.ContainsKey(referenceReceipt) || runs.Any(r=>r.key==referenceReceipt))throw new Exception("任务已变化，请重新选择。");
                value=await Task.Run(()=>Json.Serializer().Deserialize<object[]>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(ReferenceSnapshot(referenceReceipt)),Encoding.UTF8.GetBytes(referenceReceipt),DataProtectionScope.CurrentUser))));break;
            case "forget-interrupted":
                string receipt=Json.Str(data,"receipt");
                if(!runs.Any(r=>r.key==receipt))ForgetDraft(receipt);
                value=true;break;
            case "cancel-queued":
                var targetRun=runs.FirstOrDefault(r=>r.key==Json.Str(data,"idRun"));
                if(targetRun!=null){targetRun.userStopped=true;targetRun.source.Cancel();}value=targetRun!=null;break;
            case "generate":if(linkInbox!=null || linkApplying)throw new InvalidOperationException("请先结束接收图片，未提交生成。");
                value=Json.Str(data,"workflow")==MoveRepairSession.WorkflowId?await RunMoveRepair(data):await RunGeneration(data);
                break;
            default:throw new Exception("未知操作。");
            }
            Post(new {id=id,ok=true,value=value,settingsOperationId=settingsOperationId});
            if(updateExitQueued)BeginInvoke((Action)ExitForPluginUpdate);
        }catch(OperationCanceledException){Status(stage=="canvas" || stage=="capture"?"已停止等待读图 · 尚未提交生图请求":"已停止 · 已保存 "+batchSaved+"/"+batchTotal+" 张"+(batchSaved>0?"，稍后自动载入":"")+" · 服务商已提交的任务仍可能计费","cancelled");Post(new {id=id,ok=false,error=phase});}
        catch(Exception ex){WindowStateLog((command=="generate"?"generation":command=="settings"?"settings":"panel command")+" failed: "+SafeLog.Error(ex));string error=ex.Message;if(apiKey.Length>0)error=error.Replace(apiKey,"[密钥已隐藏]");CompleteChatGeneration(chatRequestId,error);if(command.StartsWith("link-",StringComparison.Ordinal)){Post(new{id=id,ok=false,error=error});return;}if(job==null)Status(error,command=="generate" && batchSaved>0 && batchFailure.Length>0?"partial":"error");else Status();Post(new {id=id,ok=false,error=error,settingsOperationId=settingsOperationId});}
    }
}
}
