using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

// Actual packaged FillBar, native rest timer, bridge and WebView animation.
// Offscreen, nonactivating, isolated profile. A script gate prevents Tick from
// binding to Photoshop. No input is injected and no clipboard is accessed.
class TaskbarRestHostTests:Form {
    FillBar bar;WebView2 web;string folder;Stopwatch trialClock;
    double nativeStart=-1;int passed;
    static readonly BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
    protected override bool ShowWithoutActivation{get{return true;}}
    TaskbarRestHostTests(string path){folder=path;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Bounds=new Rectangle(-29000,-29000,20,20);Shown+=async delegate{await Run();};}
    object Get(string name){return typeof(FillBar).GetField(name,Flags).GetValue(bar);}
    void Set(string name,object value){typeof(FillBar).GetField(name,Flags).SetValue(bar,value);}
    void Invoke(string name,params object[] args){typeof(FillBar).GetMethod(name,Flags).Invoke(bar,args);}
    Task<string> Eval(string code){return web.CoreWebView2.ExecuteScriptAsync(code);}
    void Check(bool ok,string name){if(!ok)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
    void ResetDwell(){
        var legacy=typeof(FillBar).GetField("lastTaskbarInteraction",Flags);
        if(legacy!=null)legacy.SetValue(bar,DateTime.UtcNow);
        else {var policy=Get("taskbarRestPolicy");policy.GetType().GetMethod("Reset").Invoke(policy,null);}
    }
    async Task Run(){
        try{
            // Chromium normally suspends animation frames when the test HWND is outside the display.
            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS","--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-features=CalculateNativeWinOcclusion");
            Environment.SetEnvironmentVariable("RECAST_DATA_DIR",folder);
            Environment.SetEnvironmentVariable("RECAST_STARTUP_MODE","webview");
            Environment.SetEnvironmentVariable("RECAST_PROPERTIES_PORT","0");
            using(var gate=new PhotoshopScriptGate())using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset)){
                bar=new FillBar(signal);bar.Location=new Point(-28000,-28000);
                var timer=(System.Windows.Forms.Timer)Get("restTimer");timer.Stop();bar.Show();
                var ready=Stopwatch.StartNew();while(!(bool)Get("initialized") && ready.ElapsedMilliseconds<15000)await Task.Delay(20);
                Check((bool)Get("initialized"),"actual packaged taskbar initialized offscreen");
                ((System.Windows.Forms.Timer)Get("timer")).Stop();timer.Stop();web=(WebView2)Get("web");bar.Show();
                bar.VisibleChanged+=delegate{if(!bar.Visible && !bar.Disposing && !(bool)Get("closing"))bar.BeginInvoke((Action)(()=>{if(!bar.IsDisposed)bar.Show();}));};
                await Task.Delay(600);timer.Stop();Set("photoshop",Handle); // Offscreen fixture window stands in for PS. No PS automation.
                timer.Tick+=delegate{if(trialClock!=null && nativeStart<0 && ((bool)Get("taskbarResting") || true.Equals(Get("pendingResting")))) nativeStart=trialClock.Elapsed.TotalMilliseconds;};
                await Eval(@"window.qaErrors=[];window.addEventListener('error',e=>qaErrors.push(e.message));window.restTrace=null;document.addEventListener('taskbar-resting-change',()=>{
                    if(!window.restTrace || !window.aiFillResting.active())return;
                    const trace=restTrace;trace.started=performance.now()-trace.origin;
                    const animations=document.getElementById('taskbar-rest-bar').getAnimations();trace.durations=animations.map(a=>a.effect.getTiming().duration);
                    Promise.all(animations.map(a=>a.finished.catch(()=>{}))).then(()=>requestAnimationFrame(()=>{trace.complete=performance.now()-trace.origin;}));
                });");
                var trials=new List<object>();
                for(int n=0;n<5;n++){
                    Invoke("SetTaskbarResting",false);bar.Show();await Task.Delay(450);
                    Check(await Eval("!window.aiFillResting.active()") == "true", "full taskbar visible before idle");await Eval("window.restTrace={origin:performance.now(),started:null,complete:null};");
                    ResetDwell();nativeStart=-1;trialClock=Stopwatch.StartNew();timer.Start();
                    while(trialClock.ElapsedMilliseconds<3500){if((bool)Get("taskbarResting") && await Eval("restTrace.complete!==null")=="true")break;await Task.Delay(10);}
                    timer.Stop();Console.WriteLine("HOST "+Json.Encode(new{visible=bar.Visible,resting=Get("taskbarResting"),closing=Get("closing"),settings=Get("settingsExpanded"),dragging=Get("dragging"),resizing=Get("resizing"),location=bar.Location.ToString(),size=bar.Size.ToString(),focused=Get("focusGuard").GetType().GetProperty("IsFocused",Flags).GetValue(Get("focusGuard"),null)}));Check(nativeStart>=0,"native auto-collapse fired trial "+n);
                    var trace=Json.Object(await Eval("restTrace"));
                    Check(await Eval("qaErrors.length") == "0", "no WebView script errors");Check(trace["complete"]!=null,"real WebView collapse animation finished trial "+n);
                    var row=new{trial=n,nativeStartMs=nativeStart,webStartMs=trace["started"],webCompleteMs=trace["complete"],animationMs=trace["durations"]};
                    trials.Add(row);Console.WriteLine("TIMING "+Json.Encode(row));
                    Check(Convert.ToDouble(trace["complete"])-Convert.ToDouble(trace["started"])<350,"collapse completion is not delayed by another host/web wait");
                    if(BuildInfo.Version!="0.3.95")Check(nativeStart>=500 && nativeStart<800,"candidate collapses after fresh dwell without old one-second wait");
                }
                // Exercise the actual host guards; no OS focus or cursor moves.
                foreach(string field in new[]{"dragging","resizing","settingsExpanded","preparingUpdate"}){
                    Invoke("SetTaskbarResting",false);Set(field,true);ResetDwell();timer.Start();await Task.Delay(1150);
                    Check(!(bool)Get("taskbarResting"),field+" blocks the native idle timer");
                    Set(field,false);await Task.Delay(120);
                    if(BuildInfo.Version=="0.3.95")Console.WriteLine("BASELINE stale-after-"+field+"="+Get("taskbarResting"));
                    else {
                        Check(!(bool)Get("taskbarResting"),field+" release cannot reuse stale idle time");
                        var releaseWait=Stopwatch.StartNew();
                        while(!(bool)Get("taskbarResting") && releaseWait.ElapsedMilliseconds<1000)await Task.Delay(20);
                        Check((bool)Get("taskbarResting"),field+" release eventually collapses with fresh dwell");
                    }
                    timer.Stop();
                }
                // The native @ menu is outside the taskbar rectangle. It must
                // remain protected even though this fixture has no OS focus.
                var popup=new ReferenceMentionPopup(web,bar,()=>true);
                popup.Location=new Point(-30000,-30000);popup.Size=new Size(240,80);Set("referencePopup",popup);
                Invoke("SetTaskbarResting",false);popup.Show(bar);ResetDwell();timer.Start();await Task.Delay(1150);
                if(BuildInfo.Version=="0.3.95")Console.WriteLine("BASELINE native-reference-menu-collapsed="+Get("taskbarResting"));
                else Check(!(bool)Get("taskbarResting") && popup.Visible,"visible native reference menu protects the actual host");
                popup.Hide();await Task.Delay(120);
                if(BuildInfo.Version!="0.3.95")Check(!(bool)Get("taskbarResting"),"reference menu close cancels stale idle deadline");
                timer.Stop();Set("referencePopup",null);popup.Dispose();
                Invoke("SetTaskbarResting",false);ResetDwell();timer.Start();await Task.Delay(300);
                Invoke("SetTaskbarResting",true);Invoke("SetTaskbarResting",false);await Task.Delay(300);
                Check(!(bool)Get("taskbarResting"),"rapid restore discards the earlier idle deadline");timer.Stop();
                if(BuildInfo.Version!="0.3.95"){
                    Invoke("SetTaskbarResting",true);await Task.Delay(350);
                    await Eval(@"window.returnState=(extra)=>{
                        const data={status:'已保存',stage:'partial',batchId:'qa',batchTotal:2,batchLoaded:0,batchFailed:1,
                            pending:1,busy:false,taskbarResting:true,returnList:[],taskList:[],...extra};
                        chrome.webview.dispatchEvent(new MessageEvent('message',{data}));
                        const summary=document.querySelector('#taskbar-rest-bar .rest-summary');
                        return {label:summary.textContent,hide:document.getElementById('rest-retry').hidden,
                            fullHidden:document.getElementById('place').hidden};
                    };");
                    Check(await Eval("(()=>{const r=returnState({placementWait:'input'});return r.hide&&r.fullHidden&&r.label.includes('自动回填')&&r.label.includes('1 张生成失败');})()") == "true", "partial success needs no retry in either view");
                    Check(await Eval("document.getElementById('cancel').hidden && !document.querySelector('#taskbar-rest-bar .rest-summary').title.includes('重试')") == "true", "auto-wait never presents a disabled stop or a retry tooltip");
                    Check(await Eval("returnState({placementWait:'editing'}).label.includes('结束编辑后自动回填')") == "true", "input wait explains automatic resume");
                    Check(await Eval("returnState({placementWait:'crop'}).label.includes('裁剪')") == "true", "crop wait explains the actual blocker");
                    Check(await Eval("returnState({placementRunning:true}).label.includes('正在回填')") == "true", "placement running is visible");
                    Check(await Eval("(()=>{const r=returnState({placementPaused:true});return !r.hide&&!r.fullHidden&&r.label.includes('已暂停');})()") == "true", "pause retains recovery in both views");
                    Check(await Eval("(()=>{const r=returnState({pending:0,batchLoaded:1,batchId:''});return r.hide&&r.fullHidden&&r.label.includes('已回填 1/2 张')&&r.label.includes('1 张生成失败');})()") == "true", "successful image reports loaded despite another request failure");
                    Check(await Eval("qaErrors.length") == "0", "no errors while switching placement states");
                }
                File.WriteAllText(Path.Combine(folder,"timing.json"),Json.Encode(new{version=BuildInfo.Version,pollMs=timer.Interval,trials=trials,passed=passed}));
            }
            Console.WriteLine("RESULT "+passed+" PASS, 0 FAIL");
        }catch(Exception ex){Console.WriteLine("FAIL "+ex);Environment.ExitCode=1;}
        finally{if(bar!=null)bar.Dispose();Close();}
    }
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new TaskbarRestHostTests(Path.GetFullPath(args[0])));}
}
