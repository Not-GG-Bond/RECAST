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

class HiddenApiResponseTests {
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
                    var test=new HiddenApiResponseTests{output=args[1]};
                    try{await test.Run();Console.WriteLine("TOTAL "+test.checks+" PASS");}
                    catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}
                    finally{if(test.bar!=null)test.bar.Dispose();Application.ExitThread();}
                });
                Application.Run();
            }
        }
    }
    void Check(bool condition,string name){if(!condition)throw new Exception(name);checks++;Console.WriteLine("PASS: "+name);}
    async Task<string> Js(string code){
        if(!code.Contains("await "))return await web.ExecuteScriptAsync(code);
        await web.ExecuteScriptAsync("window.__testDone=false;window.__testError=null;void(async()=>{try{"+code+"}catch(e){__testError=e.message}finally{__testDone=true}})()");
        var limit=DateTime.UtcNow.AddSeconds(8);while(await web.ExecuteScriptAsync("window.__testDone")!="true"){if(DateTime.UtcNow>limit)throw new TimeoutException("fixture async script");await Task.Delay(20);}
        string error=await web.ExecuteScriptAsync("window.__testError");if(error!="null")throw new Exception(error);return "null";
    }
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
 if(['init','settings-read','settings','expand','ui-taskbar','popup-surfaces','api-responses','api-response-recover','normalized'].includes(m.command)){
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
        var wf=typeof(FillBar).GetField("web",Private);if(wf==null)throw new Exception("fixture reflection: web field missing");web=(WebView2)wf.GetValue(bar);if(web==null)throw new Exception("fixture reflection: web instance null");
        bool ready=false;
        web.CoreWebView2InitializationCompleted+=delegate{
            web.CoreWebView2.NavigationStarting+=delegate(object s,CoreWebView2NavigationStartingEventArgs e){if(!ready)e.Cancel=true;};
        };
        var im=typeof(FillBar).GetMethod("Initialize",Private);if(im==null)throw new Exception("fixture reflection: Initialize method missing");await (Task)im.Invoke(bar,null);
        await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(Gate);
        ready=true;web.CoreWebView2.Navigate("https://ps-ai-canvas.local/index.html");
        await Until("!!window.aiFillChannelBridge && window.aiFillChannelBridge.settings().imageModel==='gemini-nano-banana-2.1' && !document.getElementById('settings-open').disabled");
        Check(!bar.Visible,"diagnostic FillBar remains hidden: "+scenario);
        Console.WriteLine("READY: "+scenario);
    }

    static string Image {get {using(var bitmap=new Bitmap(32,32))using(var stream=new MemoryStream()){using(var g=Graphics.FromImage(bitmap))g.Clear(Color.Coral);bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);return "data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());}}}
    object Method(object o,string name,params object[] args){try{return o.GetType().GetMethod(name,Private).Invoke(o,args);}catch(TargetInvocationException e){throw e.InnerException;}}
    object Seed(string profile,string id,string scene,bool received){
        var journal=Activator.CreateInstance(typeof(FillBar).Assembly.GetType("PSAICanvas.ApiResponseJournal"),Private|BindingFlags.Public,null,new object[]{profile},null);
        var delivery=new Dictionary<string,object>{{"batchId",id},{"index",1},{"count",1},{"plan",Json.Encode(new GenerationPlan{width=32,height=32,paddedWidth=32,paddedHeight=32})},{"fullImage",true},{"reference",Image},{"mask",Image},{"output",Path.Combine(profile,"outputs")},{"meta",new Dictionary<string,object>{{"creationId",scene},{"docId",71},{"pixelWidth",32},{"pixelHeight",32},{"bounds",new[]{0,0,32,32}}}},{"settings",new Dictionary<string,object>{{"imageModel","fixture"},{"colorPreset","none"}}}};
        object batch=Method(journal,"Prepare",new object[]{new[]{delivery}});if(received)Method(journal,"Receive",batch,1,new[]{Image});return batch;
    }
    async Task Run(){
        await Start("api");string profile=Path.Combine(output,"api"),id=Guid.NewGuid().ToString("N"),creation=Guid.NewGuid().ToString("N"),empty=Guid.NewGuid().ToString("N");
        Seed(profile,id,"",true);Seed(profile,creation,"fixture-creation",true);Seed(profile,empty,"",false);
        await Js("window.__recoveryView=await aiFillChannelBridge.request('api-responses')");
        await CheckJs("__recoveryView.batches.length===1 && __recoveryView.batches[0].requestId==="+Json.Encode(id),"actual OnMessage list returns local taskbar receipts and excludes creation/no-response batches");
        await CheckJs("__recoveryView.batches[0].count===1 && __recoveryView.batches[0].received===1 && __recoveryView.batches[0].saved===0 && __recoveryView.batches[0].recoverable===1","actual host reports returned bytes separately from saved final images");
        await Js("document.getElementById('api-responses-refresh').click()");await Until("document.getElementById('api-responses-list').textContent.includes('恢复合成')");
        Check(true,"final packaged settings button lists response through actual OnMessage without a provider");
        foreach(string pair in new[]{creation+"|原创作对话",empty+"|尚无已返回","../bad|编号无效"}){
            var p=pair.Split('|');await Js("window.__recoveryError='';try{await aiFillChannelBridge.request('api-response-recover',{requestId:"+Json.Encode(p[0])+"})}catch(e){__recoveryError=e.message}");
            await CheckJs("__recoveryError.includes("+Json.Encode(p[1])+")","actual host rejects invalid recovery boundary: "+p[1]);
        }
        using(var busy=new CancellationTokenSource()){
            typeof(FillBar).GetField("job",Private).SetValue(bar,busy);
            await Js("window.__recoveryError='';try{await aiFillChannelBridge.request('api-response-recover',{requestId:"+Json.Encode(id)+"})}catch(e){__recoveryError=e.message}");
            await CheckJs("__recoveryError.includes('当前任务')","actual host defers recovery while original host is busy");
            typeof(FillBar).GetField("job",Private).SetValue(bar,null);
        }
        await Js("window.__recoveryView=await aiFillChannelBridge.request('api-responses')");
        await CheckJs("__recoveryView.batches[0].received===1 && __recoveryView.batches[0].saved===0","rejected recoveries do not consume or fabricate results");
        await Js("window.__savedResponse=await aiFillChannelBridge.request('api-response-recover',{requestId:"+Json.Encode(id)+"})");
        await CheckJs("__savedResponse.saved===1 && __savedResponse.recoverable===0","actual OnMessage recovery composes real Canvas and saves final result");
        Check(Directory.GetFiles(Path.Combine(profile,"outputs"),"*.png",SearchOption.AllDirectories).Length>0,"actual DeliverGenerated persists usable PNG through final WebView/host path");
        await Js("window.__savedResponse=await aiFillChannelBridge.request('api-response-recover',{requestId:"+Json.Encode(id)+"})");
        await CheckJs("__savedResponse.saved===1 && __savedResponse.recoverable===0","actual repeated recovery remains saved without provider or duplicate output");
        await CheckJs("!__apiAudit.forwarded.includes('generate')","actual bridge recovery never forwards provider generate");
        Check(!bar.Visible,"real diagnostic host remains hidden throughout response UI test");
        Console.WriteLine("LIMITS: final EXE + final source page actual WebMessage OnMessage list/reject/busy paths; recovery composition uses actual OnMessage and real Canvas; original model response synthetic; no PS/provider/clipboard/Main/Show");
    }
}
