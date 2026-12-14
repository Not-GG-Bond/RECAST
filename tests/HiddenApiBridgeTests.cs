// Real packaged FillBar/OnMessage; no Show(), production Main, PS or system input.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

class HiddenApiBridgeTests {
    static readonly BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
    string output;FillBar bar;WebView2 web;int checks;
    [STAThread]static void Main(string[] args){
        using(var log=new StreamWriter(args[0],false,new UTF8Encoding(false))){
            log.AutoFlush=true;Console.SetOut(log);
            Environment.SetEnvironmentVariable("PSAIFILL_STARTUP_MODE","webview");
            Environment.SetEnvironmentVariable("PSAIFILL_PROPERTIES_PORT","0");
            Environment.SetEnvironmentVariable("PSAIFILL_VERIFY_FLOWITH_ONCE",null);
            Application.EnableVisualStyles();
            using(var pump=new Control()){
                var handle=pump.Handle;
                pump.BeginInvoke((Action)async delegate{
                    var test=new HiddenApiBridgeTests{output=args[1]};
                    try{await test.Run();Console.WriteLine("TOTAL "+test.checks+" PASS");}
                    catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}
                    finally{if(test.bar!=null)test.bar.Dispose();Application.ExitThread();}
                });
                Application.Run();
            }
        }
    }
    void Check(bool condition,string name){if(!condition)throw new Exception(name);checks++;Console.WriteLine("PASS: "+name);}
    Task<string> Js(string code){return web.ExecuteScriptAsync(code);}
    async Task CheckJs(string condition,string name){Check(await Js("Boolean("+condition+")")=="true",name);}
    async Task Until(string code){var until=DateTime.UtcNow.AddSeconds(19);while(await Js("Boolean("+code+")")!="true"){
        if(DateTime.UtcNow>until)throw new TimeoutException(code+"; ui="+await Js("({error:document.getElementById('error')?.textContent,status:document.getElementById('status')?.textContent,model:window.aiFillChannelBridge?.settings()?.imageModel,formModel:document.getElementById('imageModel')?.value})"));
        await Task.Delay(50);
    }}
    async Task Open(){await Js("document.getElementById('settings-open').click()");await Until("!document.getElementById('settings').hidden && !!document.getElementById('settings-provider-cloud')");await Js("document.getElementById('settings-tab-0').click();document.getElementById('settings-provider-cloud').click()");}
    async Task Input(string id,string value){
        await Js("document.getElementById("+Json.Encode(id)+").focus();document.getElementById("+Json.Encode(id)+").select()");
        await CheckJs("document.activeElement.id==="+Json.Encode(id),"native DOM focus: "+id);
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText",Json.Encode(new{text=value}));
        await CheckJs("document.getElementById("+Json.Encode(id)+").value==="+Json.Encode(value),"native text input: "+id);
    }
    const string Gate=@"
window.__apiAudit={mode:'normal',forwarded:[],blocked:[],responses:0};
const rawPost=chrome.webview.postMessage.bind(chrome.webview), rawAdd=chrome.webview.addEventListener.bind(chrome.webview);
chrome.webview.postMessage=m=>{
 if(['init','settings-read','settings','expand','ui-taskbar','popup-surfaces'].includes(m.command)){
   if(m.command==='settings' && __apiAudit.mode==='silent')return;
   __apiAudit.forwarded.push(m.command);rawPost(m);
 }else __apiAudit.blocked.push(m.command);
};
chrome.webview.addEventListener=(type,listener,...rest)=>rawAdd(type,type==='message'?e=>{
 if(e.data?.settingsOperationId){__apiAudit.responses++;
   if(__apiAudit.mode==='drop')return;
   if(__apiAudit.mode==='late'){setTimeout(()=>listener(e),9000);return;}
 }
 listener(e);
}:listener,...rest);
";
    async Task Start(string scenario){
        string profile=Path.Combine(output,scenario);Directory.CreateDirectory(profile);Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",profile);
        var initial=new Dictionary<string,object>{{"baseUrl","https://example.invalid/v1"},{"imageModel","gemini-nano-banana-2.1"},{"imageProtocol","gemini"},{"extra","{}"},{"geminiExtra","{}"},{"remember",true},{"unrelated","keep"},{"flowithModel","fixture-flow"},{"designflowModel","fixture-des"}};
        if(scenario!="missing-channel")initial["generationChannel"]=scenario;
        File.WriteAllText(Path.Combine(profile,"settings.json"),Json.Encode(initial));
        bar=new FillBar(new EventWaitHandle(false,EventResetMode.AutoReset));
        var handle=bar.Handle;
        web=(WebView2)typeof(FillBar).GetField("web",Private).GetValue(bar);
        bool ready=false;
        web.CoreWebView2InitializationCompleted+=delegate{
            web.CoreWebView2.NavigationStarting+=delegate(object s,CoreWebView2NavigationStartingEventArgs e){if(!ready)e.Cancel=true;};
        };
        await (Task)typeof(FillBar).GetMethod("Initialize",Private).Invoke(bar,null);
        await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(Gate);
        ready=true;web.CoreWebView2.Navigate("https://ps-ai-canvas.local/index.html");
        await Until("!!window.aiFillChannelBridge && window.aiFillChannelBridge.settings().imageModel==='gemini-nano-banana-2.1' && !document.getElementById('settings-open').disabled");
        Check(!bar.Visible,"diagnostic FillBar remains hidden: "+scenario);
        Console.WriteLine("READY: "+scenario);
    }
    async Task Run(){
        foreach(string scenario in new[]{"missing-channel","api","flowith","designflow"}){
            await Start(scenario);string profile=Path.Combine(output,scenario),path=Path.Combine(profile,"settings.json"),credential=Path.Combine(profile,"credential.bin");
            await Open();
            await CheckJs("['baseUrl','apiKey','remember','imageModel','imageProtocol'].every(id=>!document.getElementById(id).disabled)",scenario+": API fields editable independently of selected channel");
            await CheckJs("document.getElementById('imageModel').value==='gemini-nano-banana-2.1'",scenario+": initialization retains stored model");
            await Input("baseUrl","https://native-host.invalid/v1");await Input("apiKey","SYNTHETIC-ONLY-REAL-HOST-AUDIT");
            await Js("document.getElementById('settings-form').requestSubmit()");await Until("document.getElementById('settings').hidden");
            var saved=Json.Object(File.ReadAllText(path));
            Check(Json.Str(saved,"baseUrl")=="https://native-host.invalid/v1" && Json.Str(saved,"generationChannel")== (scenario=="missing-channel"?"api":scenario) && Json.Str(saved,"unrelated")=="keep",scenario+": actual OnMessage commits settings without switching channel");
            byte[] bytes=File.ReadAllBytes(credential);
            Check(Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser))=="SYNTHETIC-ONLY-REAL-HOST-AUDIT",scenario+": actual DPAPI credential is recoverable");
            await Open();await CheckJs("document.getElementById('apiKey').value==='SYNTHETIC-ONLY-REAL-HOST-AUDIT'",scenario+": reopen retains confirmed key");
            await Input("baseUrl","https://will-fail.invalid/v1");
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                await Js("document.getElementById('settings-form').requestSubmit()");await Until("!document.getElementById('settings-form').inert && !document.getElementById('error').hidden");
                await CheckJs("!document.getElementById('settings').hidden && document.getElementById('baseUrl').value==='https://will-fail.invalid/v1'",scenario+": failed disk commit unlocks and retains draft");
            }
            Check(Json.Str(Json.Object(File.ReadAllText(path)),"baseUrl")=="https://native-host.invalid/v1" && Convert.ToBase64String(File.ReadAllBytes(credential))==Convert.ToBase64String(bytes),scenario+": failed commit preserves prior settings and credential");
            await Js("document.getElementById('settings-form').requestSubmit()");await Until("document.getElementById('settings').hidden");
            Check(Json.Str(Json.Object(File.ReadAllText(path)),"baseUrl")=="https://will-fail.invalid/v1",scenario+": retry commits after real lock removed");
            if(scenario=="api"){
                await Open();await Js("__apiAudit.mode='drop';document.getElementById('baseUrl').value='https://lost-reply.invalid/v1';document.getElementById('apiKey').value='SYNTHETIC-SECOND-KEY';document.getElementById('settings-form').requestSubmit()");
                await Until("!document.getElementById('settings-form').inert && document.getElementById('error').textContent.includes('不代表保存失败')");
                Check(Json.Str(Json.Object(File.ReadAllText(path)),"baseUrl")=="https://lost-reply.invalid/v1","lost reply does not imply failed real disk commit");
                await Js("document.getElementById('settings-close').click()");await Until("document.getElementById('settings').hidden");await Open();
                await CheckJs("document.getElementById('baseUrl').value==='https://lost-reply.invalid/v1' && document.getElementById('apiKey').value==='SYNTHETIC-SECOND-KEY'","reopening unresolved save displays submitted values, not obsolete settings/key");
                var committed=File.GetLastWriteTimeUtc(path);await Js("__apiAudit.mode='normal';document.getElementById('baseUrl').value='https://new-draft.invalid/v1';document.getElementById('settings-form').requestSubmit()");
                await Until("!document.getElementById('settings-form').inert && document.querySelector('#settings-form [type=submit]').textContent==='保存设置'");
                Check(File.GetLastWriteTimeUtc(path)==committed,"receipt replay does not reapply settings");
                await CheckJs("!document.getElementById('settings').hidden && document.getElementById('baseUrl').value==='https://new-draft.invalid/v1'","receipt replay preserves newer draft");
                await Js("__apiAudit.mode='late';document.getElementById('settings-form').requestSubmit()");
                await Until("!document.getElementById('settings-form').inert && document.getElementById('error').textContent.includes('不代表保存失败')");
                await Js("document.getElementById('baseUrl').value='https://after-timeout.invalid/v1'");
                await Until("document.querySelector('#settings-form [type=submit]').textContent==='保存设置'");
                await CheckJs("!document.getElementById('settings').hidden && document.getElementById('baseUrl').value==='https://after-timeout.invalid/v1'","late actual-host receipt does not replace or close new draft");
                Check(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(credential),null,DataProtectionScope.CurrentUser))=="SYNTHETIC-SECOND-KEY","confirmation and later save never restore obsolete credential");
                await Js("__apiAudit.mode='silent';document.getElementById('settings-form').requestSubmit()");
                await Until("!document.getElementById('settings-form').inert && document.getElementById('error').textContent.includes('不代表保存失败')");
                await Js("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");await Until("document.getElementById('settings').hidden");
                Check(Json.Str(Json.Object(File.ReadAllText(path)),"baseUrl")=="https://new-draft.invalid/v1","wholly silent request leaves stored settings unchanged and dialog escapable");
            }
            Check(!bar.Visible,"no test action shows native window: "+scenario);
            Console.WriteLine("BRIDGE_COUNTS="+await Js("({forwarded:__apiAudit.forwarded,blocked:__apiAudit.blocked})"));
            bar.Dispose();bar=null;
        }
        Console.WriteLine("LIMITS: exact packaged assets and host bridge, hidden diagnostic mode, synthetic files/key, no provider requests or Photoshop, no system clipboard or physical second PC.");
    }
}
