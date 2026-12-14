// Compile-only during daytime. No auto-launcher or private-desktop entrypoint.
// Synthetic configuration only; run at an explicitly permitted desktop test time.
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
class NativeApiAudit : Form {
    readonly string output;FillBar bar;WebView2 web;
    protected override bool ShowWithoutActivation{get{return true;}}
    [STAThread]static void Main(string[] args){using(var log=new StreamWriter(args[2],false,new UTF8Encoding(false))){log.AutoFlush=true;Console.SetOut(log);Application.EnableVisualStyles();Application.Run(new NativeApiAudit(args[1]));}}
    NativeApiAudit(string path){output=path;ShowInTaskbar=false;Location=new Point(-20000,-20000);Load+=async delegate{try{await Run();}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}finally{if(bar!=null)bar.Dispose();Close();}};}
    void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    async Task<string> Js(string code){return await web.ExecuteScriptAsync(code);}
    async Task Until(string code){var stop=DateTime.UtcNow.AddSeconds(18);while(await Js("Boolean("+code+")")!="true"){if(DateTime.UtcNow>stop)throw new TimeoutException(code+"; UI="+await Js("document.getElementById('error')?.textContent"));await Task.Delay(50);}}
    async Task Open(){await Js("document.getElementById('settings-open').click()");await Until("!document.getElementById('settings').hidden && !!document.getElementById('settings-provider-cloud')");await Js("document.getElementById('settings-tab-0').click();document.getElementById('settings-provider-cloud').click()");bar.ClientSize=new Size(780,780);}
    async Task Input(string id,string value){await Js("document.getElementById('"+id+"').focus();document.getElementById('"+id+"').select()");Check(await Js("document.activeElement.id==="+Json.Encode(id))=="true","Input focus: "+id);
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText",Json.Encode(new{text=value}));
        Check(await Js("document.getElementById("+Json.Encode(id)+").value==="+Json.Encode(value))=="true","Input value: "+id); }
    async Task Submit(){
        Console.WriteLine("PRE_SUBMIT="+await Js("({storedModel:window.aiFillChannelBridge.settings().imageModel,formModel:document.getElementById('imageModel').value,active:document.activeElement.id,keyPresent:!!document.getElementById('apiKey').value})"));
        Check(await Js("document.getElementById('imageModel').value==='gemini-nano-banana-2.1'")=="true","submit retains model (not patched by fixture)");await Js("document.getElementById('settings-form').requestSubmit()");}
    async Task Run(){
        Environment.SetEnvironmentVariable("PSAIFILL_STARTUP_MODE","webview");Environment.SetEnvironmentVariable("PSAIFILL_PROPERTIES_PORT","0");Environment.SetEnvironmentVariable("PSAIFILL_VERIFY_FLOWITH_ONCE",null);
        foreach(string scenario in new[]{"missing-channel","flowith","designflow"}){
            string profile=Path.Combine(output,scenario);Directory.CreateDirectory(profile);Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",profile);
            var initial=new Dictionary<string,object>{{"baseUrl","https://example.invalid/v1"},{"imageModel","gemini-nano-banana-2.1"},{"imageProtocol","gemini"},{"extra","{}"},{"geminiExtra","{}"},{"remember",true},{"unrelated","keep"},{"flowithModel","fixture-flow"},{"designflowModel","fixture-des"}};
            if(scenario!="missing-channel")initial["generationChannel"]=scenario;
            File.WriteAllText(Path.Combine(profile,"settings.json"),Json.Encode(initial));
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset)){
                bar=new FillBar(signal);bar.Show();web=(WebView2)typeof(FillBar).GetField("web",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(bar);
                var stop=DateTime.UtcNow.AddSeconds(18);while(web.CoreWebView2==null){if(bar.IsDisposed||DateTime.UtcNow>stop)throw new Exception("Real FillBar failed to initialize");await Task.Delay(50);}
                await Until("!!window.aiFillChannelBridge && window.aiFillChannelBridge.settings().imageModel==='gemini-nano-banana-2.1' && !document.getElementById('settings-open').disabled");
                Console.WriteLine("INITIAL_SETTINGS="+await Js("({model:window.aiFillChannelBridge.settings().imageModel,settingsDisabled:document.getElementById('settings-open').disabled})"));
                await Open();
                Check(await Js("document.getElementById('imageModel').value==='gemini-nano-banana-2.1'")=="true",scenario+": stored model exists before any input");
                Check(await Js("['baseUrl','apiKey','remember','imageModel','imageProtocol'].every(id=>!document.getElementById(id).disabled)")=="true",scenario+": real FillBar settings fields editable");
                await Input("baseUrl","https://native-host.invalid/v1");await Input("apiKey","SYNTHETIC-ONLY-REAL-HOST-AUDIT");await Js("document.getElementById('remember').checked=true");
                await Submit();await Until("document.getElementById('settings').hidden");
                var saved=Json.Object(File.ReadAllText(Path.Combine(profile,"settings.json")));
                string expected=scenario=="missing-channel"?"api":scenario;
                Check(Json.Str(saved,"baseUrl")=="https://native-host.invalid/v1" && Json.Str(saved,"generationChannel")==expected && Json.Str(saved,"unrelated")=="keep",scenario+": actual OnMessage persists API fields and preserves generation channel");
                string credential=Path.Combine(profile,"credential.bin");byte[] bytes=File.ReadAllBytes(credential);
                Check(Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser))=="SYNTHETIC-ONLY-REAL-HOST-AUDIT",scenario+": actual host writes recoverable CurrentUser DPAPI credential");
                await Open();Check(await Js("document.getElementById('apiKey').value==='SYNTHETIC-ONLY-REAL-HOST-AUDIT'")=="true",scenario+": actual host reopen restores confirmed credential");
                await Input("baseUrl","https://will-fail.invalid/v1");
                using(var locked=new FileStream(Path.Combine(profile,"settings.json"),FileMode.Open,FileAccess.Read,FileShare.Read)){
                    await Submit();await Until("!document.getElementById('settings-form').inert && !document.getElementById('error').hidden");
                    Check(await Js("!document.getElementById('settings').hidden && document.getElementById('baseUrl').value==='https://will-fail.invalid/v1'")=="true",scenario+": real disk write rejection unlocks editor and retains draft");
                }
                Check(Json.Str(Json.Object(File.ReadAllText(Path.Combine(profile,"settings.json"))),"baseUrl")=="https://native-host.invalid/v1" && Convert.ToBase64String(File.ReadAllBytes(credential))==Convert.ToBase64String(bytes),scenario+": real failed commit retains prior settings and exact encrypted credential");
                await Submit();await Until("document.getElementById('settings').hidden");
                Check(Json.Str(Json.Object(File.ReadAllText(Path.Combine(profile,"settings.json"))),"baseUrl")=="https://will-fail.invalid/v1",scenario+": real host recovers after storage lock is removed");
                bar.Dispose();bar=null;
            }
        }
        Console.WriteLine("LIMITS: actual FillBar initialization, real WebMessage OnMessage, settings disk I/O and DPAPI; diagnostic WebView mode; execute only in an authorized desktop test window. No production Main, Photoshop attachment, Windows Ctrl+V, provider generation, installation or second physical PC tested.");
    }
}
