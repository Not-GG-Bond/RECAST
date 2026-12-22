using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PSAICanvas {
public sealed partial class CodexChatWindow : Form {
    readonly WebView2 web=new WebView2();
    readonly CodexChatSession session;
    readonly string folder;
    readonly Action<ChatPromptTransfer> usePrompt;
    readonly Action<string> appearanceChanged;
    readonly Action<string> themeChanged;
    readonly Func<ChatPromptTransfer,Task<object>> generatePrompt;
    readonly Func<Task<object>> captureCurrent;
    readonly Func<Task<object>> copyCurrent;
    readonly Timer updates=new Timer{Interval=80};
    readonly TaskbarOpacity windowOpacity;
    internal Func<IntPtr> foregroundWindow=GetForegroundWindow;
    volatile bool dirty;
    bool ready,shutdown,resourcesReleased,saveFailed,preparingForUpdate;
    int activeOperations;
    public bool Busy {get{return session.Busy || creationBusy || creationResultBusy || activeOperations!=0;}}
    bool? focused,creationFillAvailable;
    public event Action<string> Notice;
    DateTime lastSave=DateTime.UtcNow;
    string postedConversation="";
    IntPtr photoshopOwner;
    Rectangle normalBounds;
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr SetWindowLongPtr(IntPtr window,int index,IntPtr value);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern bool IsChild(IntPtr parent,IntPtr child);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr window,uint flags);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    public CodexChatWindow(string dataFolder,Action<ChatPromptTransfer> promptAction,Action<string> appearanceAction=null,Func<ChatPromptTransfer,Task<object>> generationAction=null,Action<string> themeAction=null,Func<Task<object>> captureCurrentAction=null,Func<Task<object>> copyCurrentAction=null,Func<string,System.Collections.Generic.Dictionary<string,object>,Task<object>> creationAction=null,Func<bool> creationWriteBusyAction=null) {
        folder=dataFolder;usePrompt=promptAction;appearanceChanged=appearanceAction;generatePrompt=generationAction;themeChanged=themeAction;captureCurrent=captureCurrentAction;
        copyCurrent=copyCurrentAction;creationHost=creationAction;creationWriteBusy=creationWriteBusyAction;creationStore=new CreationStore(folder);
        Text="创作 · RECAST";MinimumSize=new Size(480,480);ClientSize=new Size(900,720);
        ShowInTaskbar=false;ShowIcon=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterScreen;BackColor=Color.FromArgb(30,30,30);
        windowOpacity=new TaskbarOpacity(this,true,TaskbarOpacity.ReadingAlpha);
        LocationChanged+=delegate{RememberBounds();};SizeChanged+=delegate{RememberBounds();};
        HandleCreated+=delegate{AttachOwner();BeginInvoke((Action)AttachOwner);};
        Activated+=delegate{RefreshFocus();};
        Deactivate+=delegate{RefreshFocus();};
        VisibleChanged+=delegate{RefreshFocus();};
        web.Dock=DockStyle.Fill;web.DefaultBackgroundColor=BackColor;web.AllowExternalDrop=true;InitializeDesignFlowSplit();
        session=new CodexChatSession(folder,action=>{if(!IsDisposed && IsHandleCreated)try{BeginInvoke(action);}catch(InvalidOperationException){}});
        session.FirstBody+=delegate{if(ready && Visible){Post(new{chat=CreationChatView()});dirty=false;}};
        session.Changed+=delegate{dirty=true;};
        updates.Tick+=delegate{
            RefreshFocus();PollCreationResults();
            bool fillAvailable=!creationResultBusy && !session.Busy && !(creationWriteBusy!=null && creationWriteBusy());
            if(creationFillAvailable!=fillAvailable){creationFillAvailable=fillAvailable;dirty=true;}
            if(dirty && ready){dirty=false;Post(new{chat=CreationChatView(postedConversation!=session.ConversationId)});postedConversation=session.ConversationId;}
            if(session.Busy && (DateTime.UtcNow-lastSave).TotalSeconds>2){lastSave=DateTime.UtcNow;SaveQuietly();}
        };
        Load+=async delegate{updates.Start();await Initialize();};
        FormClosing+=delegate(object sender,FormClosingEventArgs e){if(!shutdown && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Collapse();}};
    }
    async Task Initialize() {
        try {
            var environment=await WebViewRuntime.Create(Path.Combine(folder,"webview"));
            if(shutdown || IsDisposed)return;
            await web.EnsureCoreWebView2Async(environment);
            if(shutdown || IsDisposed)return;
            web.CoreWebView2.SetVirtualHostNameToFolderMapping("recast-panel.local",Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"web"),CoreWebView2HostResourceAccessKind.DenyCors);
            web.CoreWebView2.Settings.AreDevToolsEnabled=false;web.CoreWebView2.Settings.AreDefaultContextMenusEnabled=false;
            web.CoreWebView2.NewWindowRequested+=delegate(object s,CoreWebView2NewWindowRequestedEventArgs e){e.Handled=true;};
            web.CoreWebView2.NavigationStarting+=delegate(object s,CoreWebView2NavigationStartingEventArgs e){if(e.Uri!="https://recast-panel.local/chat.html")e.Cancel=true;};
            web.CoreWebView2.WebMessageReceived+=Message;
            web.Source=new Uri("https://recast-panel.local/chat.html");
        }catch(Exception ex){if(shutdown || IsDisposed)return;ReportNotice("Codex 对话无法打开："+ex.Message);Shutdown();}
    }
    void Post(object value){if(shutdown || IsDisposed || web.IsDisposed)return;try{if(web.CoreWebView2!=null)web.CoreWebView2.PostWebMessageAsJson(Json.Encode(value));}catch(InvalidOperationException){Shutdown();}}
    async void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e) {
        if(e.Source!="https://recast-panel.local/chat.html")return;
        string id="";
        activeOperations++;
        try {
            var message=Json.Object(e.WebMessageAsJson);id=Json.Str(message,"id");var data=CodexRpc.GetObject(message,"data")??new System.Collections.Generic.Dictionary<string,object>();object value=true;
            if(preparingForUpdate && Json.Str(message,"command")!="chat-draft")throw new Exception("插件正在准备更新，请稍后重试。");
            switch(Json.Str(message,"command")) {
                case "designflow-toggle":value=await ToggleDesignFlow();break;
                case "ui-init":value=new{appearance=InterfacePreferences.Get(folder),theme=InterfacePreferences.GetTheme(folder)};break;
                case "ui-appearance":string appearance=InterfacePreferences.Set(folder,Json.Str(data,"appearance"));if(appearanceChanged!=null)appearanceChanged(appearance);UpdateAppearance(appearance);break;
                case "ui-theme":string theme=InterfacePreferences.SetTheme(folder,Json.Str(data,"theme"));if(themeChanged!=null)themeChanged(theme);UpdateTheme(theme);break;
                case "chat-capture-current":
                    if(creationHost==null) {
                        if(captureCurrent==null)throw new Exception("请从新版 RECAST 任务栏打开对话框。");
                        var captured=Json.Object(Json.Encode(await captureCurrent()));captured["source"]="upload";value=captured;
                    } else {
                        if(string.IsNullOrEmpty(CreationProjectNow().Scene.captureFile))await CreationCommand("creation-capture",new System.Collections.Generic.Dictionary<string,object>{{"kind","current"}});
                        var currentScene=CreationProjectNow().Scene;value=new{name=currentScene.targetName,dataUrl=Json.Str(creationStore.Capture(currentScene.captureFile),"image")};
                    }
                    break;
                case "chat-copy-current":
                    if(copyCurrent==null)throw new Exception("请从新版 RECAST 任务栏打开对话框。");
                    value=await copyCurrent();break;
                case "preview-image":
                    string previewName=Json.Str(data,"name"),previewData=Json.Str(data,"dataUrl");
                    if(Json.Str(data,"messageId").Length>0)previewData=session.PreviewImage(Json.Str(data,"messageId"),Convert.ToInt32(data["index"]),out previewName);
                    else if(Json.Str(data,"referenceFile").Length>0)previewData=session.PreviewFixedReference(Json.Str(data,"referenceFile"),out previewName);
                    value=ImagePreviewWindow.ShowImage(this,folder,previewName,previewData);break;
                case "chat-init":if(creationHost!=null)creationConfiguration=await creationHost("configuration",new System.Collections.Generic.Dictionary<string,object>());ready=true;value=InitialView();ConnectQuietly();break;
                case "chat-first-paint":session.MarkPaint(Json.Str(data,"id"),Convert.ToInt64(data["time"]));break;
                case "chat-send":
                    // The production window is opened with the RECAST creation host,
                    // but keep the window usable as a standalone Codex conversation
                    // for diagnostics, recovery, and embedded host tests.
                    if(creationHost!=null)await CreationSend(data);
                    else {
                        long clickedMs=0;long.TryParse(Convert.ToString(data.ContainsKey("clickedMs")?data["clickedMs"]:0),out clickedMs);
                        await session.Send(Json.Str(data,"text"),Json.Str(data,"model"),Json.Array(data,"images"),Json.Str(data,"effort"),Json.Str(data,"skillPath"),null,clickedMs);
                    }
                    ClearUpdateImages();break;
                case "creation-recover":case "creation-retry-discussion":case "creation-retry-planning":case "creation-restore-request":case "creation-review":case "creation-capture":case "creation-next":case "creation-select-scene":case "creation-select-version":case "creation-rules":case "creation-remove-reference":case "creation-generate":case "creation-fill":case "creation-refresh":value=await CreationCommand(Json.Str(message,"command"),data);break;
                case "chat-reference-unpin":session.UnpinReference(Convert.ToInt32(data["number"]),Json.Str(data,"referenceFile"));value=CreationChatView();break;
                case "chat-skill":session.SetSkill(Json.Str(data,"path"));break;
                case "chat-skill-visibility":session.SetSkillVisibility(Json.Str(data,"path"),Json.Bool(data,"included"),Json.Bool(data,"all"));value=CreationChatView();break;
                case "chat-skills-refresh":await session.RefreshSkills();break;
                case "chat-options":session.SetOptions(Json.Str(data,"model"),Json.Str(data,"effort"));break;
                case "chat-stop":if(creationResultCancellation!=null)creationResultCancellation.Cancel();if(creationReviewCancellation!=null)creationReviewCancellation.Cancel();if(creationCancellation!=null)creationCancellation.Cancel();if(creationBusy && creationHost!=null)await creationHost("cancel",new System.Collections.Generic.Dictionary<string,object>{{"sceneId",activeCreationSceneId}});await session.Stop();break;
                case "chat-new":
                case "chat-switch":
                    if(session.Busy)throw new Exception("当前连接正在处理，请稍后切换。");
                    SaveCreationDraft(new Dictionary<string,object>{{"draft",Json.Str(data,"text")},{"draftImages",Json.Array(data,"images")}});
                    session.SetDraft(Json.Str(data,"text"));session.SetDraftImages(Json.Array(data,"images"));
                    if(Json.Str(message,"command")=="chat-new")session.NewConversation();else session.SwitchConversation(Json.Str(data,"conversationId"));
                    ClearUpdateImages();value=CreationChatView(true);break;
                case "chat-rename":RequireIdle();session.RenameConversation(Json.Str(data,"conversationId"),Json.Str(data,"title"));value=CreationChatView(true);break;
                case "chat-remove":
                    if(session.Busy || creationBusy)throw new Exception("请先停止当前回复，再整理对话。");
                    if(Json.Str(data,"conversationId")==session.ConversationId){session.SetDraft(Json.Str(data,"text"));session.SetDraftImages(Json.Array(data,"images"));}
                    session.RemoveConversation(Json.Str(data,"conversationId"));ClearUpdateImages();value=CreationChatView(true);break;
                case "chat-restore":RequireIdle();session.RestoreConversation(Json.Str(data,"conversationId"));value=CreationChatView(true);break;
                case "chat-delete":RequireIdle();session.DeleteRemovedConversation(Json.Str(data,"conversationId"));value=CreationChatView(true);break;
                case "chat-reconnect":await session.Reconnect();break;
                case "chat-path":
                case "chat-browse-path":
                    if(session.Busy || creationBusy)throw new Exception("请先停止当前回复。");
                    bool browsePath=Json.Str(message,"command")=="chat-browse-path";
                    if(browsePath) {
                        using(var dialog=new OpenFileDialog{Title="选择本机 Codex 可执行文件",Filter="Codex (codex.exe)|codex.exe",CheckFileExists=true}) {
                            if(dialog.ShowDialog(this)==DialogResult.OK)value=dialog.FileName;
                        }
                    } else {
                        var codexPath=Json.Str(data,"path");
                        if(!Path.IsPathRooted(codexPath) || !String.Equals(Path.GetFileName(codexPath),"codex.exe",StringComparison.OrdinalIgnoreCase) || !File.Exists(codexPath))
                            throw new Exception("请选择本机存在的 codex.exe。");
                        await session.Reconnect(codexPath);
                    }break;
                case "chat-draft":
                    if(data.ContainsKey("conversationId") && Json.Str(data,"conversationId")!=session.ConversationId)throw new Exception("对话已切换，旧草稿未覆盖当前对话。");
                    var draftData=new Dictionary<string,object>(data);draftData["draft"]=Json.Str(data,"text");if(data.ContainsKey("images"))draftData["draftImages"]=data["images"];
                    if(SaveCreationDraft(draftData)){if(data.ContainsKey("images"))session.SetDraftImages(Json.Array(data,"images"));session.SetDraft(Json.Str(data,"text"));}break;
                case "chat-update-draft-restored":ClearUpdateImages();break;
                case "chat-pin":TopMost=Json.Bool(data,"pinned");value=TopMost;break;
                case "chat-use":
                    if(usePrompt==null)throw new Exception("当前对话未连接 RECAST 任务栏。");
                    usePrompt(session.Transfer(Json.Str(data,"messageId"),Json.Str(data,"selectedText")));break;
                case "chat-generate":
                    var transfer=session.Transfer(Json.Str(data,"messageId"),Json.Str(data,"selectedText"));
                    if(generatePrompt!=null)value=await generatePrompt(transfer);
                    else value=await CreationCommand("creation-generate",data);
                    break;
                case "chat-copy":Clipboard.SetText(Json.Str(data,"text"));break;
                case "chat-link":
                    Uri link;if(!Uri.TryCreate(Json.Str(data,"url"),UriKind.Absolute,out link) || (link.Scheme!="https" && link.Scheme!="http"))throw new Exception("仅支持打开 HTTP 或 HTTPS 链接。");
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link.AbsoluteUri){UseShellExecute=true});break;
                default:throw new Exception("未知的聊天操作。");
            }
            Post(new{id=id,ok=true,value=value});
        }catch(Exception ex){Post(new{id=id,ok=false,error=ex.Message});}
        finally{activeOperations--;}
    }
    async void ConnectQuietly(){activeOperations++;try{await session.Connect();}catch{}finally{activeOperations--;dirty=true;}}
    object InitialView(){
        var view=Json.Object(Json.Encode(CreationChatView(true)));postedConversation=session.ConversationId;
        try{
            string path=Path.Combine(folder,"chat-draft-images.json");
            if(File.Exists(path) && new FileInfo(path).Length<=48L*1024*1024){
                var saved=Json.Object(File.ReadAllText(path,System.Text.Encoding.UTF8));
                var images=Json.Array(saved,"images");
                foreach(var raw in images){var image=raw as System.Collections.Generic.Dictionary<string,object>;if(image==null)throw new InvalidDataException("对话草稿附图无效。");ApiClient.ValidateReferenceImage(Json.Str(image,"dataUrl"));}
                view["draftImages"]=images;
            }
        }catch(Exception){/* A broken attachment checkpoint cannot block normal chat startup. */}
        return view;
    }
    void ClearUpdateImages(){string path=Path.Combine(folder,"chat-draft-images.json");if(File.Exists(path))File.Delete(path);}
    public void SetUpdateLock(bool locked){preparingForUpdate=locked;Enabled=!locked;if(!locked)try{ClearUpdateImages();}catch(IOException ex){ReportSaveFailure(ex);}catch(UnauthorizedAccessException ex){ReportSaveFailure(ex);}}
    public async Task SaveForUpdate(){
        if(Busy)throw new Exception("请等待当前对话操作完成后再更新。");
        if(web.CoreWebView2!=null){
            string json=await web.CoreWebView2.ExecuteScriptAsync("(()=>{if(typeof window.aiFillUpdateSnapshot==='function')return window.aiFillUpdateSnapshot();const e=document.getElementById('input');return{text:e?e.value:''}})()");
            var draft=Json.Object(json);if(Json.Bool(draft,"busy"))throw new Exception("对话窗口仍在导入图片或处理输入，请完成后再更新。");
            session.SetDraft(Json.Str(draft,"text"));
            if(draft.ContainsKey("images")){
                string path=Path.Combine(folder,"chat-draft-images.json"),temp=path+".tmp";
                session.SetDraftImages(Json.Array(draft,"images"));
                File.WriteAllText(temp,Json.Encode(new{images=Json.Array(draft,"images")}),System.Text.Encoding.UTF8);
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            }
        }
        session.Save();
    }
    public void UpdateAppearance(string appearance){Post(new{uiAppearance=appearance});}
    public void UpdateTheme(string theme){
        ImagePreviewWindow.UpdateTheme(theme);
        ThemeDesignFlow(theme);
        bool light=theme=="light";BackColor=light?Color.White:Color.FromArgb(30,30,30);web.DefaultBackgroundColor=BackColor;Post(new{uiTheme=theme});
    }
    public void UpdateGeneration(object state){Post(new{imageGeneration=state});}
    void AttachOwner(){if(IsHandleCreated && photoshopOwner!=IntPtr.Zero && IsWindow(photoshopOwner))SetWindowLongPtr(Handle,-8,photoshopOwner);}
    internal bool HasForegroundFocus(IntPtr foreground){
        if(!Visible || !IsHandleCreated || foreground==IntPtr.Zero || !IsWindow(foreground))return false;
        IntPtr window=Handle;
        if(foreground==window || IsChild(window,foreground))return true;
        // Owned file dialogs remain clear while the user interacts with them.
        // Walking owners from the foreground window excludes Photoshop itself.
        IntPtr root=GetAncestor(foreground,2);
        for(int i=0;root!=IntPtr.Zero && i<32;i++,root=GetWindow(root,4))if(root==window)return true;
        return false;
    }
    internal void RefreshFocus(){if(shutdown || IsDisposed)return;bool active=HasForegroundFocus(foregroundWindow());if(focused==active)return;focused=active;windowOpacity.SetActive(active);}
    public void Open(){Open(photoshopOwner);}
    void RememberBounds(){if(Visible && WindowState==FormWindowState.Normal && Bounds.Width>=MinimumSize.Width && Bounds.Height>=MinimumSize.Height && Bounds.X>-30000 && Bounds.Y>-30000)normalBounds=Bounds;}
    void RestorePlacement(){
        bool minimized=WindowState==FormWindowState.Minimized;
        if(minimized)WindowState=FormWindowState.Normal;
        if(WindowState!=FormWindowState.Normal)return;
        Rectangle bounds=minimized && !normalBounds.IsEmpty?normalBounds:Bounds;
        var work=Screen.FromRectangle(bounds).WorkingArea;
        if(Rectangle.Intersect(bounds,work).Width<Math.Min(120,bounds.Width) || Rectangle.Intersect(bounds,work).Height<Math.Min(80,bounds.Height))work=Screen.FromHandle(photoshopOwner).WorkingArea;
        int width=Math.Min(Math.Max(MinimumSize.Width,bounds.Width),work.Width),height=Math.Min(Math.Max(MinimumSize.Height,bounds.Height),work.Height);
        Bounds=new Rectangle(Math.Max(work.Left,Math.Min(bounds.Left,work.Right-width)),Math.Max(work.Top,Math.Min(bounds.Top,work.Bottom-height)),width,height);
    }
    protected override void WndProc(ref System.Windows.Forms.Message message){
        if(message.Msg==0x112 && (message.WParam.ToInt64()&0xfff0)==0xf020){Collapse();return;}
        base.WndProc(ref message);
    }
    public void Open(IntPtr owner){if(shutdown || IsDisposed)return;photoshopOwner=owner;RestorePlacement();UpdateTheme(InterfacePreferences.GetTheme(folder));Show();RestorePlacement();RememberBounds();AttachOwner();Activate();RefreshFocus();}
    void ReportNotice(string message){var handler=Notice;if(handler!=null)handler(message);}
    void ReportSaveFailure(Exception error){if(!saveFailed)ReportNotice("聊天记录暂未保存，会话仍保留："+error.Message);saveFailed=true;}
    void SaveQuietly(){try{session.Save();saveFailed=false;}catch(IOException ex){ReportSaveFailure(ex);}catch(UnauthorizedAccessException ex){ReportSaveFailure(ex);}}
    public void Collapse(){if(shutdown || IsDisposed)return;RememberBounds();Hide();SaveQuietly();}
    public bool Toggle(IntPtr owner){if(shutdown || IsDisposed)return false;if(Visible && WindowState!=FormWindowState.Minimized){Collapse();return false;}Open(owner);return Visible;}
    public void Shutdown(){if(shutdown)return;if(creationResultCancellation!=null)creationResultCancellation.Cancel();if(creationReviewCancellation!=null)creationReviewCancellation.Cancel();if(creationCancellation!=null)creationCancellation.Cancel();shutdown=true;Close();if(!IsDisposed)Dispose();}
    protected override void Dispose(bool disposing){
        try{
            if(disposing && !resourcesReleased){
                resourcesReleased=true;shutdown=true;if(creationResultCancellation!=null)creationResultCancellation.Cancel();if(creationReviewCancellation!=null)creationReviewCancellation.Cancel();if(creationCancellation!=null)creationCancellation.Cancel();if(creationPlanner!=null)creationPlanner.Dispose();if(creationReviewPlanner!=null)creationReviewPlanner.Dispose();updates.Stop();updates.Dispose();windowOpacity.Dispose();
                try{session.Dispose();}catch(IOException ex){ReportSaveFailure(ex);}catch(UnauthorizedAccessException ex){ReportSaveFailure(ex);}
            }
        }finally{base.Dispose(disposing);}
    }
}
}
