using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

class SharedThemeVisualTests : Form {
    readonly string root,folder;
    readonly WebView2 taskbar=new WebView2{Dock=DockStyle.Left,Width=620},chat=new WebView2{Dock=DockStyle.Fill};
    protected override bool ShowWithoutActivation{get{return true;}}
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.Run(new SharedThemeVisualTests(args[0]));}
    SharedThemeVisualTests(string path){root=Path.GetFullPath(path);folder=Path.Combine(root,"test-results","shared-theme-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Location=new Point(-32000,-32000);ClientSize=new Size(1240,720);Controls.Add(chat);Controls.Add(taskbar);Load+=async delegate{try{await Run();}catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}finally{Close();}};}
    void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    async Task<string> Eval(WebView2 view,string script){return await view.CoreWebView2.ExecuteScriptAsync(script);}
    async Task Until(WebView2 view,string script){for(int i=0;i<300;i++){if(await Eval(view,"Boolean("+script+")")=="true")return;await Task.Delay(20);}throw new Exception("Timeout: "+script);}
    void Broadcast(object value){string json=Json.Encode(value);taskbar.CoreWebView2.PostWebMessageAsJson(json);chat.CoreWebView2.PostWebMessageAsJson(json);}
    void Message(WebView2 view,CoreWebView2WebMessageReceivedEventArgs e){
        var message=Json.Object(e.WebMessageAsJson);var data=CodexRpc.GetObject(message,"data");object value=true;
        switch(Json.Str(message,"command")){
            case "ui-init":value=new{appearance=InterfacePreferences.Get(folder),theme=InterfacePreferences.GetTheme(folder)};break;
            case "ui-theme":string theme=InterfacePreferences.SetTheme(folder,Json.Str(data,"theme"));Broadcast(new{uiTheme=theme});break;
            case "ui-appearance":string appearance=InterfacePreferences.Set(folder,Json.Str(data,"appearance"));Broadcast(new{uiAppearance=appearance});break;
            case "init":value=new{settings=new{baseUrl="https://example.com/v1",imageModel="gemini-nano-banana-2.1",imageProtocol="gemini",resolution="auto"},models=ModelCatalog.Presets,panel=new{pinned=true}};break;
            case "chat-init":value=new{connected=true,busy=false,status="就绪",model="fixture",effort="",models=new object[0],messages=new[]{new{id="fixture",role="assistant",text="保留这条回复"}},skills=new object[0]};break;
        }
        view.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(message,"id"),ok=true,value=value}));
    }
    async Task Initialize(WebView2 view,CoreWebView2Environment environment,string page){await view.EnsureCoreWebView2Async(environment);view.CoreWebView2.SetVirtualHostNameToFolderMapping("ps-ai-canvas.local",Path.Combine(root,"web"),CoreWebView2HostResourceAccessKind.DenyCors);view.CoreWebView2.WebMessageReceived+=(s,e)=>Message(view,e);view.Source=new Uri("https://ps-ai-canvas.local/"+page);}
    async Task CheckGlass(){
        await taskbar.CoreWebView2.CallDevToolsProtocolMethodAsync("Performance.enable","{}");
        await Eval(taskbar,File.ReadAllText(Path.Combine(root,"tests","glass_pixels.js")));
        taskbar.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{glassOrigin=new[]{0,0}}));
        for(int document=1;document<=3;document++){
            int period=document==1?64:16;
            string jpeg=(await Eval(taskbar,@"(() => {
                window.glassSample=null;
                const c=document.createElement('canvas');c.width=c.height=1024;
                const ctx=c.getContext('2d');ctx.fillStyle='"+(document==3?"blue":"black")+@"';ctx.fillRect(0,0,1024,1024);
                if("+(document<3?"true":"false")+@"){
                    ctx.fillStyle='white';for(let n=0;n<2048;n+="+period+@"){
                        ctx.beginPath();ctx.moveTo(n,0);ctx.lineTo(n+"+(period/2)+@",0);
                        ctx.lineTo(n-1024+"+(period/2)+@",1024);ctx.lineTo(n-1024,1024);ctx.fill();
                    }
                }
                return c.toDataURL('image/jpeg',.98).split(',')[1];
            })()")).Trim('"');
            taskbar.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{canvasMaterial=new{id=document,width=1024,height=1024,
                view=new[]{0,0,1024,1024},matrix=new[]{1,0,0,1,0,0},jpeg=jpeg}}));
            await Until(taskbar,"window.glassSample?.document==="+document);
            Console.WriteLine("GLASS_PIXELS: fixture "+document+" "+await Eval(taskbar,"window.glassSample"));
            if(document==1){
                Check(await Eval(taskbar,"glassSample.span>35 && glassSample.span<120 && glassSample.rimShift>=3 && glassSample.rimShift<16")=="true","Low-frequency canvas structure remains visible through a dense body, with a measurable refracting rim");
                await Eval(taskbar,"window.glassBroadSpan=glassSample.span");
            }else if(document==2){
                Check(await Eval(taskbar,"glassSample.span<glassBroadSpan*.45")=="true","Frosting attenuates fine background lines by more than 55 percent versus broad structure");
            }else{
                Check(await Eval(taskbar,"glassSample.blue>55 && glassSample.span<5")=="true","Changing the real canvas updates the glass colour without leaving stripes from the previous document");
            }
        }
        await Eval(taskbar,"document.getElementById('skills-open').click()");await Until(taskbar,"document.querySelector('#composer-skills-panel > .canvas-glass')!==null");
        await Eval(taskbar,"window.previousGlass=document.querySelector('#composer-skills-panel > .canvas-glass');document.getElementById('skills-open').click()");
        await Until(taskbar,"!!document.querySelector('.motion-exit[data-taskbar-glass] > .canvas-glass')");
        Check(await Eval(taskbar,"document.querySelector('.motion-exit > .canvas-glass')===previousGlass")=="true","Menu closing reuses its actual refracting material instead of fading a flat replacement");
        await Task.Delay(350);
        Check(await Eval(taskbar,"!previousGlass.isConnected && !document.querySelector('.motion-exit')")=="true","Closing completes without leaving a stale material overlay");
        // Pixel readbacks synchronize the GPU and materially change timing.
        // Remove that probe before profiling normal renderer submission.
        await Eval(taskbar,"restoreGlassPixelProbe();aiFillGlass.metrics.cpuMs.length=0;aiFillGlass.metrics.maxCpuMs=0;");
        Console.WriteLine("WEBVIEW_PERFORMANCE_BEFORE: "+await taskbar.CoreWebView2.CallDevToolsProtocolMethodAsync("Performance.getMetrics","{}"));
        int uploads=Convert.ToInt32(await Eval(taskbar,"aiFillGlass.metrics.uploads"));
        await Eval(taskbar,"window.glassFocus=document.getElementById('prompt');glassFocus.focus();window.glassInput=glassFocus.value;");
        for(int i=0;i<90;i++){
            taskbar.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{glassOrigin=new[]{i%45,0}}));
            if(i%9==0)await Eval(taskbar,"document.getElementById('skills-open').click()");
            await Task.Delay(16);
        }
        await Eval(taskbar,"document.getElementById('composer-skills-panel').hidden=true;");await Task.Delay(350);
        Console.WriteLine("WEBVIEW_PERFORMANCE_AFTER: "+await taskbar.CoreWebView2.CallDevToolsProtocolMethodAsync("Performance.getMetrics","{}"));
        Console.WriteLine("GLASS_SUBMISSION: "+await Eval(taskbar,"(()=>{let m=aiFillGlass.metrics,a=m.cpuMs.slice().sort((a,b)=>a-b);return {frames:m.frames,draws:m.draws,uploads:m.uploads,p50:a[Math.floor(a.length*.5)],p95:a[Math.floor(a.length*.95)],max:m.maxCpuMs}})()"));
        Check(await Eval(taskbar,"document.getElementById('prompt')===glassFocus && glassFocus.value===glassInput && !document.querySelector('.motion-exit')")=="true","Offscreen bridge movement and reversing menus preserve the editor and draft and retire their overlays");
        await Eval(taskbar,"glassFocus.focus();");
        taskbar.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{glassOrigin=new[]{0,0}}));await Task.Delay(60);
        Check(await Eval(taskbar,"document.activeElement===glassFocus")=="true","Background material movement alone never changes DOM input focus");
        Check(Convert.ToInt32(await Eval(taskbar,"aiFillGlass.metrics.uploads"))<=uploads+10,"Moving the taskbar reuses background textures instead of encoding/uploading each frame");
        taskbar.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{canvasMaterial=new{clear=true}}));
        await Until(taskbar,"!document.body.classList.contains('canvas-glass-active')");
    }
    async Task Run(){
        var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(folder,"webview"));await Initialize(taskbar,environment,"index.html");await Initialize(chat,environment,"chat.html");
        await Until(taskbar,"document.getElementById('theme') && document.documentElement.dataset.theme==='dark'");await Until(chat,"document.querySelector('.message') && document.documentElement.dataset.theme==='dark'");
        await CheckGlass();
        await Eval(taskbar,"window.savedPrompt=document.getElementById('prompt');savedPrompt.value='保留任务栏要求';savedPrompt.dispatchEvent(new Event('input'));document.getElementById('settings-open').click();");
        await Eval(chat,"window.savedInput=document.getElementById('input');savedInput.value='保留聊天草稿';savedInput.dispatchEvent(new Event('input'));window.savedMessage=document.querySelector('.message');(async()=>{const c=document.createElement('canvas');c.width=40;c.height=30;c.getContext('2d').fillRect(0,0,40,30);const d=new DataTransfer();d.items.add(new File([await new Promise(r=>c.toBlob(r))],'reference.png',{type:'image/png'}));document.dispatchEvent(new ClipboardEvent('paste',{clipboardData:d,bubbles:true,cancelable:true}));})();");
        await Until(chat,"document.querySelectorAll('.attachment').length===1");await Eval(chat,"window.savedAttachment=document.querySelector('.attachment');");
        await Eval(taskbar,"document.getElementById('theme').click();");
        await Until(taskbar,"document.documentElement.dataset.theme==='light'");await Until(chat,"document.documentElement.dataset.theme==='light'");
        Check(InterfacePreferences.GetTheme(folder)=="light","Taskbar theme switch persists one preference and reaches the live chat WebView");
        Check(await Eval(chat,"savedInput===document.getElementById('input') && savedInput.value==='保留聊天草稿' && savedMessage===document.querySelector('.message') && savedAttachment===document.querySelector('.attachment')")=="true","Shared light switch preserves actual chat draft, transcript and attached image elements");
        await Eval(chat,"document.getElementById('theme').click();");await Until(taskbar,"document.documentElement.dataset.theme==='dark' && document.getElementById('theme').textContent==='☀'");
        Check(InterfacePreferences.GetTheme(folder)=="dark","Chat theme button reaches the already open taskbar and its header button");
        Check(await Eval(taskbar,"savedPrompt===document.getElementById('prompt') && savedPrompt.value==='保留任务栏要求' && !document.getElementById('settings').hidden")=="true","Chat-driven dark switch preserves the taskbar draft and current settings page");
        await Eval(taskbar,"document.getElementById('theme').click();");
        InterfacePreferences.Set(folder,"classic");Broadcast(new{uiAppearance="classic"});
        await Until(taskbar,"document.documentElement.dataset.ui==='classic' && document.documentElement.dataset.theme==='light'");await Until(chat,"document.documentElement.dataset.ui==='classic' && document.documentElement.dataset.theme==='light'");
        Check(await Eval(taskbar,"getComputedStyle(document.documentElement).colorScheme==='light' && getComputedStyle(document.getElementById('prompt')).color==='rgb(36, 37, 42)' && getComputedStyle(document.getElementById('baseUrl')).color==='rgb(38, 54, 78)'")=="true","Classic style remains readable with the same shared light preference");
        Check(await Eval(chat,"getComputedStyle(document.documentElement).colorScheme==='light' && !document.getElementById('ui-appearance') && savedInput.value==='保留聊天草稿' && savedAttachment===document.querySelector('.attachment')")=="true","Chat follows classic/light without adding a style selector or losing its image");
    }
}
