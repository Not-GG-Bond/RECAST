using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

class UpdatesInterfaceTests : Form {
    readonly string root, output;
    readonly bool settingsSnapshotOnly;
    readonly WebView2 web = new WebView2 { Dock = DockStyle.Fill };
    readonly Dictionary<string, object> view = new Dictionary<string, object> {
        {"currentVersion", "0.3.59"}, {"repository", ""}, {"autoCheck", false}, {"autoDownload", false},
        {"state", "unconfigured"}, {"status", ""}, {"latestVersion", ""}, {"notes", ""},
        {"progress", 0}, {"readyToInstall", false}, {"canRollback", false}, {"error", ""}, {"requiresPhotoshopExit", false}
    };
    readonly List<string> commands = new List<string>();
    string downloadId;
    object[] draftImages;
    int passed, apiSettingsWrites, installRequests, rollbackRequests, draftRestoreAcks;
    bool failCheck, failRestoreAck;
    protected override bool ShowWithoutActivation { get { return true; } }
    [STAThread] static void Main(string[] args) { Application.EnableVisualStyles(); Application.Run(new UpdatesInterfaceTests(args[0], args[1], args.Contains("--settings-snapshot-only"))); }
    UpdatesInterfaceTests(string source, string artifacts, bool snapshotOnly) {
        root = Path.GetFullPath(source); output = Path.GetFullPath(artifacts);
        settingsSnapshotOnly = snapshotOnly;
        StartPosition = FormStartPosition.Manual; Location = new Point(-32000, -32000); ShowInTaskbar = false;
        ClientSize = new Size(520, 640); Controls.Add(web);
        Load += async delegate { try { await Run(); } catch (Exception ex) { Console.WriteLine("FAIL: " + ex); Environment.ExitCode = 1; } finally { Close(); } };
    }
    async void Message(object sender, CoreWebView2WebMessageReceivedEventArgs e) {
        var message = Json.Object(e.WebMessageAsJson); string command = Json.Str(message, "command"), id = Json.Str(message, "id"); object value = true;
        if (command.StartsWith("update-")) {
            commands.Add(command);
            if (!id.StartsWith("updates-")) throw new Exception("Update message ID collided with the API bridge");
            if (command == "update-config") {
                var data = (Dictionary<string, object>)message["data"];
                foreach (string key in new[] { "repository", "autoCheck", "autoDownload" }) view[key] = data[key];
                view["state"] = Json.Str(view, "repository").Length == 0 ? "unconfigured" : "idle";
            } else if (command == "update-check") {
                await Task.Delay(100);
                if (failCheck) { view["state"] = "error"; view["error"] = "测试：GitHub 暂时不可用"; Reply(id, view, false, "测试：GitHub 暂时不可用"); return; }
                view["state"] = "available"; view["latestVersion"] = "0.3.60"; view["notes"] = "<img src=x onerror=alert(1)>\n改进更新体验，保留用户设置。"; view["canRollback"] = true; view["error"] = "";
            } else if (command == "update-download") {
                downloadId = id; view["state"] = "downloading"; view["progress"] = 0; Push(); return;
            } else if (command == "update-install") { installRequests++; view["state"] = "installing"; }
            else if (command == "update-rollback") { rollbackRequests++; view["state"] = "idle"; view["currentVersion"] = "0.3.59"; view["readyToInstall"] = false; }
            value = view;
        } else if (command == "init") value = new { settings = new { baseUrl = "https://example.invalid/v1", imageModel = "gemini-nano-banana-2.1", imageProtocol = "gemini", resolution = "auto", colorPreset = "none" }, models = ModelCatalog.Presets, panel = new { pinned = false }, references = draftImages };
        else if (command == "ui-init") value = new { appearance = "ios", theme = "dark", panelSetupStatus = "本地测试属性面板", taskbar = new { prompt = "保留图1与图2", count = "2", countExplicit = true, mode = "auto", workflow = "" } };
        else if (command == "chat-init") value = ChatState(false);
        else if (command == "chat-update-draft-restored") { draftRestoreAcks++; if(failRestoreAck){Reply(id,null,false,"本地测试：草稿恢复确认暂时失败");return;} }
        else if (command == "settings") apiSettingsWrites++;
        else if (command == "generate" || command.Contains("capture-current") || command.Contains("copy-current") || command.Contains("clipboard")) throw new Exception("Unexpected external action: " + command);
        Reply(id, value);
    }
    void Reply(string id, object value, bool ok = true, string error = "") { web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new { id = id, ok = ok, value = value, error = error })); }
    object ChatState(bool busy) { return new { connected = true, busy = busy, status = busy ? "本地回复测试" : "已就绪", draft = "已恢复图1与图2", draftImages = draftImages, model = "fixture-model", effort = "medium", models = new[] { new { model = "fixture-model", displayName = "Fixture model", defaultReasoningEffort = "medium", supportedReasoningEfforts = new[] { new { reasoningEffort = "medium" } } } }, messages = new object[0], skills = new object[0] }; }
    void Push() { web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new { pluginUpdate = view })); }
    async Task<string> Eval(string code) { return await web.CoreWebView2.ExecuteScriptAsync(code); }
    async Task Check(string code, string label) { if (await Eval("Boolean(" + code + ")") != "true") throw new Exception(label + " errors=" + await Eval("JSON.stringify(uiErrors)")); passed++; Console.WriteLine("PASS: " + label); }
    void Check(bool value, string label) { if (!value) throw new Exception(label); passed++; Console.WriteLine("PASS: " + label); }
    async Task Until(string code) { for (int i = 0; i < 250; i++) { if (await Eval("Boolean(" + code + ")") == "true") return; await Task.Delay(20); } throw new Exception("Readiness timeout: " + code + " errors=" + await Eval("JSON.stringify(uiErrors)")); }
    async Task Mouse(string selector) {
        await Eval("document.querySelector(" + Json.Encode(selector) + ").scrollIntoView({block:'center'});"); await Task.Delay(30);
        var p = Json.Object(await Eval("(()=>{const r=document.querySelector(" + Json.Encode(selector) + ").getBoundingClientRect();return{x:r.x+r.width/2,y:r.y+r.height/2}})()")); double x = Convert.ToDouble(p["x"]), y = Convert.ToDouble(p["y"]);
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", Json.Encode(new { type = "mousePressed", x = x, y = y, button = "left", clickCount = 1 }));
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", Json.Encode(new { type = "mouseReleased", x = x, y = y, button = "left", clickCount = 1 })); await Task.Delay(35);
    }
    async Task SavePreview(string name) {
        await Eval("document.querySelector('#plugin-updates').scrollIntoView({block:'center'});"); await Task.Delay(100);
        using (var stream = File.Create(Path.Combine(output, name + ".png"))) await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
    }
    async Task AuditUnsavedSettingsSnapshot() {
        await Mouse("#settings-open");await Until("!document.querySelector('#settings').hidden");
        await Check("window.aiFillUpdateSnapshot().unsavedSettings===false", "Opening saved API settings leaves the update snapshot clean");
        await Eval("document.querySelector('#baseUrl').value='https://changed.example.invalid/v1';document.querySelector('#baseUrl').dispatchEvent(new Event('input',{bubbles:true}));");
        await Check("window.aiFillUpdateSnapshot().unsavedSettings===true", "Editing one API value marks the update snapshot as having unsaved settings");
        await Mouse("#settings-form > .footer button[type=submit]");await Until("document.querySelector('#settings').hidden");
        await Mouse("#settings-open");await Until("!document.querySelector('#settings').hidden");
        Check(apiSettingsWrites==1 && await Eval("window.aiFillUpdateSnapshot().unsavedSettings===false&&document.querySelector('#baseUrl').value==='https://changed.example.invalid/v1'")=="true", "Saving and reopening preserves the API value and clears the unsaved-settings flag");
    }
    async Task Run() {
        string image; using(var bitmap=new Bitmap(4,4)) using(var drawing=Graphics.FromImage(bitmap)) using(var stream=new MemoryStream()) { drawing.Clear(Color.SteelBlue); bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png); image="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray()); }
        draftImages = new object[] { new { name="Draft A", dataUrl=image, width=4, height=4, bytes=100, source="upload", mentionId=1, role="auto", note="first" }, new { name="Draft B", dataUrl=image, width=4, height=4, bytes=100, source="upload", mentionId=2, role="auto", note="second" } };
        var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(output, "profile")); await web.EnsureCoreWebView2Async(env);
        await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.uiErrors=[];window.addEventListener('error',e=>uiErrors.push(e.message));window.addEventListener('unhandledrejection',e=>uiErrors.push(String(e.reason)));");
        web.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local", Path.Combine(root, "web"), CoreWebView2HostResourceAccessKind.DenyCors);
        web.CoreWebView2.WebMessageReceived += Message; web.Source = new Uri("https://ps-ai-canvas.local/index.html");
        await Until("document.getElementById('updates-current')?.textContent==='v0.3.59' && document.getElementById('model')?.options.length>0");
        await Until("typeof window.aiFillUpdateSnapshot==='function' && !window.aiFillUpdateSnapshot().busy && window.aiFillUpdateSnapshot().references.length===2");
        if(settingsSnapshotOnly){await AuditUnsavedSettingsSnapshot();Console.WriteLine("PASS: "+passed+" focused actual WebView settings-snapshot assertions; local bridge only");return;}
        await Check("(()=>{const s=window.aiFillUpdateSnapshot();return s.prompt==='保留图1与图2'&&s.count==='2'&&s.countExplicit===true&&s.mode==='auto'&&s.workflow===''&&s.references[0].name==='Draft A'&&s.references[1].name==='Draft B'&&s.references.every(r=>r.dataUrl.startsWith('data:image/png;base64,'))})()", "Taskbar update snapshot retains the full unsent prompt, quantity, scope and ordered image bytes");
        await Check("(()=>{const s=window.aiFillUpdateSnapshot();s.references[0].name='changed copy';return window.aiFillUpdateSnapshot().references[0].name==='Draft A'})()", "Taskbar snapshot returns attachment copies without changing live references");
        await Eval("document.querySelector('#prompt').value='尚未失焦的新提示词';document.querySelector('#count').dataset.requestedCount='3';");
        await Check("window.aiFillUpdateSnapshot().prompt==='尚未失焦的新提示词'&&window.aiFillUpdateSnapshot().count==='3'", "Taskbar update snapshot captures the latest input and requested quantity before a blur or draft timer");
        await Eval("delete document.querySelector('#count').dataset.requestedCount;");
        await Mouse("#settings-open"); await Until("!document.getElementById('settings').hidden");await Mouse("#settings-tab-2");
        await Check("document.querySelector('#updates-status').textContent.includes('更新通道') && document.querySelector('#updates-check').disabled && document.querySelector('#updates-latest').hidden", "Empty release source clearly remains unconfigured instead of claiming the latest version");
        Check(commands.SequenceEqual(new[] { "update-state" }), "Page initialization performs no check, download, installation or real network request");
        foreach (string ui in new[] { "ios", "classic" }) foreach (string theme in new[] { "dark", "light" }) foreach (int width in new[] { 460, 520, 820, 1200 }) {
            ClientSize = new Size(width, 640); web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new { uiAppearance = ui, uiTheme = theme })); await Task.Delay(40);
            // The classic taskbar has its own pre-existing minimum width. Check the
            // updater card locally there; iOS must also fit the entire document.
            await Check(@"(()=>{const card=document.querySelector('#plugin-updates'),r=card.getBoundingClientRect();return card.scrollWidth<=card.clientWidth+1 && (document.documentElement.dataset.ui==='classic'||document.documentElement.scrollWidth<=innerWidth) && r.left>=0 && r.right<=innerWidth && Array.from(card.querySelectorAll('input,button')).every(e=>{const b=e.getBoundingClientRect();return b.left>=r.left-1&&b.right<=r.right+1&&b.width>=(e.type==='checkbox'?12:19)}) && Array.from(card.querySelectorAll('button')).every(e=>e.type==='button');})()", ui + " " + theme + " update controls fit " + width + "px without submitting the API form");
            if (width == 460 || width == 820) await SavePreview("updates-" + ui + "-" + theme + "-" + width);
        }
        ClientSize = new Size(520, 640); web.CoreWebView2.PostWebMessageAsJson("{\"uiAppearance\":\"ios\",\"uiTheme\":\"dark\"}"); await Task.Delay(40);
        await Check("!document.querySelector('#updates-repository') && !document.querySelector('.updates-source')", "Update source has no editable publishing-page field");
        view["repository"]="fixture/ai-fill";view["state"]="idle";Push();await Task.Delay(40);
        await Eval("document.querySelector('#updates-auto-check').checked=true;document.querySelector('#updates-auto-check').dispatchEvent(new Event('change',{bubbles:true}));document.querySelector('#updates-auto-download').checked=true;document.querySelector('#updates-auto-download').dispatchEvent(new Event('change',{bubbles:true}));");
        await Mouse("#updates-save");await Until("!document.querySelector('#updates-check').disabled");
        Check(Json.Str(view,"repository")=="fixture/ai-fill"&&Json.Bool(view,"autoCheck")&&Json.Bool(view,"autoDownload")&&apiSettingsWrites==0,"Saving update preferences retains the built-in source and unrelated API settings");
        await Mouse("#updates-check"); await Eval("document.querySelector('#updates-check').click();"); await Until("!document.querySelector('#updates-download').disabled");
        Check(commands.Count(c => c == "update-check") == 1, "Repeated check interaction retains a single in-flight request");
        await Check("document.querySelector('#updates-notes').textContent.startsWith('<img') && document.querySelectorAll('#updates-notes img, #updates-notes script').length===0", "Release notes remain inert plain text in the actual browser");
        view["idle"]=false;view["installAllowed"]=false;Push();await Task.Delay(50);
        await Check("!document.querySelector('#updates-check').disabled&&!document.querySelector('#updates-download').disabled&&document.querySelector('#updates-rollback').disabled&&document.querySelector('#updates-install-note').textContent.includes('等待当前')", "Active plugin tasks preserve check/download access while blocking rollback");
        view["idle"]=true;view["installAllowed"]=true;Push();await Until("!document.querySelector('#updates-rollback').disabled");
        await Mouse("#updates-download"); await Until("document.querySelector('#plugin-updates').dataset.state==='downloading'");
        view["progress"] = 42.5; Push(); await Until("document.querySelector('#updates-percent').textContent==='42.5%'");
        view["progress"] = 19; Push(); await Task.Delay(200);
        await Check("document.querySelector('#updates-percent').textContent==='42.5%' && document.querySelector('#updates-progress').getAttribute('aria-valuenow')==='42.5' && getComputedStyle(document.querySelector('#updates-progress-fill')).animationName==='none'", "Numeric download progress stays at the received value and never loops or moves backwards");
        await SavePreview("updates-ios-dark-downloading");
        view["state"] = "ready"; view["progress"] = 100; view["readyToInstall"] = true; view["requiresPhotoshopExit"] = true; Push(); Reply(downloadId, view);
        await Until("!document.querySelector('#updates-install').disabled"); await Task.Delay(150);
        Check(installRequests == 0, "A ready package never installs without a click");
        view["idle"]=false;view["installAllowed"]=false;Push();await Task.Delay(50);
        await Eval("document.querySelector('#updates-install').click();document.querySelector('#updates-rollback').click();");
        await Check("document.querySelector('#updates-install').disabled&&document.querySelector('#updates-rollback').disabled&&!document.querySelector('#updates-check').disabled", "A busy push blocks installation and rollback without disabling manual checks");
        Check(installRequests==0&&rollbackRequests==0,"Blocked install and rollback controls emit no native commands");
        view["idle"]=true;view["installAllowed"]=true;Push();await Until("!document.querySelector('#updates-install').disabled&&!document.querySelector('#updates-rollback').disabled");
        await Check("!document.querySelector('#updates-install-note').textContent.includes('等待当前')", "An idle push restores both explicit actions and clears the waiting instruction");
        await Check("document.querySelector('#updates-install').textContent.includes('重载插件') && document.querySelector('#updates-install-note').textContent.includes('关闭 Photoshop') && document.querySelector('#updates-install-note').textContent.includes('保留')", "Installation describes reload, required Photoshop exit and retained user data");
        await SavePreview("updates-ios-dark-ready"); await Mouse("#updates-install"); await Until("document.querySelector('#updates-dialog').open"); await Mouse("#updates-confirm"); await Until("document.querySelector('#plugin-updates').dataset.state==='installing'");
        Check(installRequests == 1, "Only explicit installation invokes the fixture installer");
        view["state"] = "latest"; view["currentVersion"] = "0.3.60"; view["readyToInstall"] = false; view["requiresPhotoshopExit"] = false; Push(); await Until("!document.querySelector('#updates-rollback').disabled");
        await Mouse("#updates-rollback"); await Until("document.querySelector('#updates-dialog').open"); await Mouse("#updates-confirm"); await Until("document.querySelector('#updates-current').textContent==='v0.3.59'");
        Check(rollbackRequests == 1, "Rollback reaches the dedicated fixture command and updates the returned version");
        failCheck = true; await Mouse("#updates-check"); await Until("!document.querySelector('#updates-error').hidden && !document.querySelector('#updates-check').disabled");
        await Check("document.querySelector('#updates-error').textContent.includes('GitHub 暂时不可用') && !document.querySelector('#updates-repository')", "Failed check shows its error, preserves the source and enables retry");
        await Eval("document.querySelector('#updates-auto-download').checked=false;document.querySelector('#updates-auto-download').dispatchEvent(new Event('change',{bubbles:true}));");view["state"]="available";view["error"]="";Push();await Task.Delay(50);
        await Check("!document.querySelector('#updates-auto-download').checked && document.querySelector('#updates-check').disabled", "Background pushes retain unsaved auto-update preferences");
        await Check("uiErrors.length===0", "Integrated update card and existing settings complete without browser errors");
        Check(apiSettingsWrites == 0, "All updater interactions preserve the separate API form and issue no Photoshop, image generation or clipboard operations");
        web.Source=new Uri("https://ps-ai-canvas.local/chat.html");
        await Until("typeof window.aiFillUpdateSnapshot==='function'&&!window.aiFillUpdateSnapshot().busy&&document.querySelectorAll('.attachment').length===2");
        await Check("(()=>{const s=window.aiFillUpdateSnapshot();return s.text==='已恢复图1与图2'&&s.images.length===2&&s.images[0].name==='Draft A'&&s.images[1].name==='Draft B'&&s.images.every(r=>r.dataUrl.startsWith('data:image/png;base64,'))})()", "Conversation restores the saved full image draft and returns it in the update snapshot");
        Check(draftRestoreAcks==1,"Restoring an update image draft acknowledges completion exactly once");
        await Check("(()=>{const s=window.aiFillUpdateSnapshot();s.images[0].name='changed copy';return window.aiFillUpdateSnapshot().images[0].name==='Draft A'})()", "Conversation update snapshot copies attachments without mutating its composer");
        await Eval("document.querySelector('#input').value='新的未发送内容';document.querySelector('.attachment:nth-child(2) button').click();");
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new { chat=ChatState(true) }));await Until("window.aiFillUpdateSnapshot().busy");
        await Check("window.aiFillUpdateSnapshot().text==='新的未发送内容'&&window.aiFillUpdateSnapshot().images.length===1&&document.querySelectorAll('.attachment').length===1", "Later chat pushes never overwrite newly typed text or restore an image the user removed");
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new { chat=ChatState(false) }));await Until("!window.aiFillUpdateSnapshot().busy");
        await Check("window.aiFillUpdateSnapshot().text==='新的未发送内容'&&window.aiFillUpdateSnapshot().images[0].name==='Draft A'&&uiErrors.length===0", "Conversation idle snapshot retains the latest text and image order after background state changes");
        Check(draftRestoreAcks==1,"Ordinary busy/idle chat pushes never repeat the restored-draft acknowledgement");
        failRestoreAck=true;web.CoreWebView2.Reload();
        await Until("typeof window.aiFillUpdateSnapshot==='function'&&window.aiFillUpdateSnapshot().images?.length===2&&document.querySelector('#notice').textContent.includes('恢复确认暂时失败')");
        Check(draftRestoreAcks==2,"A new document acknowledges its restored checkpoint once even when the native acknowledgement fails");
        await Check("window.aiFillUpdateSnapshot().images[0].name==='Draft A'&&window.aiFillUpdateSnapshot().images[1].name==='Draft B'&&document.querySelectorAll('.attachment').length===2&&uiErrors.length===0", "Acknowledgement failure reports the error without losing restored images or raising an unhandled rejection");
        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new { chat=ChatState(false) }));await Task.Delay(50);
        Check(draftRestoreAcks==2,"A normal push after acknowledgement failure does not retry or resurrect a checkpoint");
        Console.WriteLine("PASS: " + passed + " actual WebView update assertions; all release/installer responses are local fixtures");
    }
}
