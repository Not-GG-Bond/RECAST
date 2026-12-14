using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

static class HostRetirementTests {
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    static int passed,failed;
    static void Check(bool value,string label){Console.WriteLine((value?"PASS ":"FAIL ")+label);if(value)passed++;else failed++;}
    static object Get(object value,string name){return value.GetType().GetField(name,F).GetValue(value);}
    static void Set(object value,string name,object field){value.GetType().GetField(name,F).SetValue(value,field);}
    static void Call(object value,string name){try{value.GetType().GetMethod(name,F).Invoke(value,null);}catch(TargetInvocationException ex){throw ex.InnerException;}}
    static bool DisposedClient(object value){try{((HttpClient)value).CancelPendingRequests();return false;}catch(ObjectDisposedException){return true;}}
    sealed class BrokenView:WebView2 {
        internal int Attempts;internal bool Broken=true;
        protected override void Dispose(bool disposing){if(disposing){Attempts++;if(Broken)throw new InvalidOperationException("fixture controller already unavailable");}base.Dispose(disposing);}
    }
    static FillBar Bar(string folder){Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",folder);return new FillBar(new EventWaitHandle(false,EventResetMode.AutoReset));}
    static void CleanupFailures(string root){
        string profile=Path.Combine(root,"faults");var bar=Bar(profile);
        var old=(WebView2)Get(bar,"web");var broken=new BrokenView();bar.Controls.Remove(old);Set(bar,"web",broken);bar.Controls.Add(broken);old.Dispose();
        bool childReleased=false,reentrantChildUntouched=false;var child=new Control();child.Disposed+=(s,e)=>childReleased=true;bar.Controls.Add(child);
        var planner=new CodexPromptPlanner(profile);Set(bar,"moveRepairPlanner",planner);
        var job=new CancellationTokenSource();var move=new CancellationTokenSource();int jobCalls=0,moveCalls=0;
        job.Token.Register(()=>{jobCalls++;bar.Dispose();Call(bar,"ReleaseResources");reentrantChildUntouched=!childReleased;throw new IOException("fixture job callback failure");});
        move.Token.Register(()=>{moveCalls++;throw new IOException("fixture move callback failure");});Set(bar,"job",job);Set(bar,"moveRepairStop",move);
        bool rest=false,popup=false,timer=false,drag=false;
        ((System.Windows.Forms.Timer)Get(bar,"restTimer")).Disposed+=(s,e)=>{rest=true;throw new IOException("fixture rest timer observer failure");};
        ((System.Windows.Forms.Timer)Get(bar,"popupFocusLossTimer")).Disposed+=(s,e)=>popup=true;
        ((System.Windows.Forms.Timer)Get(bar,"timer")).Disposed+=(s,e)=>{timer=true;throw new IOException("fixture timer observer failure");};
        ((System.Windows.Forms.Timer)Get(bar,"dragTimer")).Disposed+=(s,e)=>drag=true;
        var bridgeWait=new TaskCompletionSource<object>();((HashSet<TaskCompletionSource<object>>)Get(bar,"bridgeRequests")).Add(bridgeWait);
        var imageWait=new TaskCompletionSource<ProcessedImages>();((Dictionary<string,TaskCompletionSource<ProcessedImages>>)Get(bar,"normalizers")).Add("fixture",imageWait);
        var bridge=new PropertiesBridge(0,(p,d)=>Task.FromResult<object>(null));Set(bar,"propertiesBridge",bridge);
        var api=Get(bar,"api");Exception thrown=null;
        try{bar.Dispose();}catch(Exception ex){thrown=ex;}
        Check(thrown==null,"actual FillBar.Dispose survives independent cancellation/controller/timer failures");
        Check((bool)Get(bar,"closing") && (bool)Get(bar,"resourcesReleased"),"retirement closes bridge admissions before callbacks");
        Check(reentrantChildUntouched,"reentrant Dispose does not run base disposal halfway through release");
        Check(bridgeWait.Task.IsFaulted && bridgeWait.Task.Exception.ToString().Contains("正在关闭"),"pending bridge requests receive explicit shutdown error");
        Check(imageWait.Task.IsCanceled && ((Dictionary<string,TaskCompletionSource<ProcessedImages>>)Get(bar,"normalizers")).Count==0,"image waiters cancelled after earlier callback failures");
        Check(jobCalls==1 && moveCalls==1,"independent job and move cancellation both attempted exactly once");
        Check((bool)Get(planner,"disposed") && Get(bar,"moveRepairPlanner")==null,"move planner still disposed after its cancellation callback throws");
        Check((int)Get(bridge,"disposed")==1,"actual local bridge is disposed after earlier failures");
        Check(rest && popup && timer && drag,"all four actual timers reach Dispose despite failing observers");
        Check(DisposedClient(Get(api,"http")) && DisposedClient(Get(api,"downloads")),"both actual API HttpClients are released");
        Check(broken.Parent==null && broken.Attempts==1,"failed WebView disposal is detached and not repeated by base.Dispose");
        Check(childReleased && bar.IsDisposed,"base.Dispose still releases remaining controls and form");
        string log=File.Exists(Path.Combine(profile,"window.log"))?File.ReadAllText(Path.Combine(profile,"window.log")):"";
        foreach(string stage in new[]{"generation.cancel","move-repair.cancel","rest-timer.dispose","webview.dispose","timer.dispose"})Check(log.Contains("cleanup failed ["+stage+"]"),"distinct failure retained: "+stage);
        string before=log;Call(bar,"ReleaseResources");bar.Dispose();Call(bar,"ApplyAppearance");
        Check(broken.Attempts==1 && jobCalls==1 && moveCalls==1,"repeated release/dispose/appearance neither retries broken renderer nor repeats callbacks");
        Check(File.ReadAllText(Path.Combine(profile,"window.log"))==before,"repeated cleanup does not create recurring error noise");
        Check(!bar.IsHandleCreated && !broken.IsHandleCreated,"fault injection never creates or shows a native window");
        broken.Broken=false;broken.Dispose();bridge.Dispose();job.Dispose();move.Dispose();
    }
    static void Appearance(string root){
        string profile=Path.Combine(root,"appearance");var bar=Bar(profile);var web=(WebView2)Get(bar,"web");
        InterfacePreferences.Set(profile,"classic");InterfacePreferences.SetTheme(profile,"light");Call(bar,"ApplyAppearance");
        Check(bar.BackColor==Color.White && web.DefaultBackgroundColor==Color.White,"healthy classic/light appearance still applies");
        InterfacePreferences.SetTheme(profile,"dark");Call(bar,"ApplyAppearance");
        Check(bar.BackColor==Color.FromArgb(30,30,30) && web.DefaultBackgroundColor==bar.BackColor,"healthy theme can change repeatedly");
        InterfacePreferences.Set(profile,"ios");Call(bar,"ApplyAppearance");
        Check(web.DefaultBackgroundColor==Color.Transparent && !(bool)Get(bar,"closing"),"healthy rounded appearance remains enabled");
        Set(bar,"closing",true);InterfacePreferences.SetTheme(profile,"light");Call(bar,"ApplyAppearance");
        Check(bar.BackColor==Color.FromArgb(30,30,30),"closing appearance does not access or modify renderer surfaces");
        bar.Dispose();
        var retired=Bar(Path.Combine(root,"disposed-view"));var dead=(WebView2)Get(retired,"web");dead.Dispose();Call(retired,"ApplyAppearance");
        Check((bool)Get(retired,"closing") && (bool)Get(retired,"resourcesReleased"),"already-disposed renderer retires actual host through shared cleanup");
        Check(File.ReadAllText(Path.Combine(root,"disposed-view/window.log")).Contains("controller already disposed"),"dead-renderer retirement remains diagnostic");
        retired.Dispose();Check(!retired.IsHandleCreated,"appearance checks do not show host or contact Photoshop");
    }
    static void ConnectionErrors(){
        using(var bridge=new PropertiesBridge(0,(path,data)=>{throw new IOException("fixture actual connection unavailable");}))using(var client=new WebClient()){
            client.Headers["X-AI-Fill-Panel"]="1";client.Headers["Content-Type"]="application/json";
            string reply=client.UploadString("http://127.0.0.1:"+bridge.Port+"/v1/view","{\"panelRevision\":\""+PropertiesBridge.ExpectedPanelRuntime+"\"}");
            Check(reply.Contains("\"ok\":false") && reply.Contains("fixture actual connection unavailable"),"active actual bridge still reports connection failures instead of swallowing them");
        }
    }
    static void RetirementFailures(string root){
        string profile=Path.Combine(root,"retirement");var bar=Bar(profile);var stop=new CancellationTokenSource();int cancellations=0;
        stop.Token.Register(()=>{cancellations++;throw new IOException("fixture renderer retirement callback failure");});
        Set(bar,"job",stop);Set(bar,"moveRepairStop",stop);
        Call(bar,"RetireWebView");
        Check(bar.IsDisposed && (bool)Get(bar,"resourcesReleased"),"actual RetireWebView completes form disposal even if generation cancellation throws");
        Check(cancellations==1 && !(bool)Get(bar,"releasingResources"),"shared move/job cancellation runs once and release reentry guard clears");
        Check(File.ReadAllText(Path.Combine(profile,"window.log")).Contains("fixture renderer retirement callback failure"),"retirement cancellation error remains observable");
        Call(bar,"RetireWebView");bar.Dispose();stop.Dispose();
        Check(!bar.IsHandleCreated,"renderer retirement does not start Photoshop or create a visible window");
    }
    [STAThread]static int Main(string[] args){
        Environment.SetEnvironmentVariable("PSAIFILL_STARTUP_MODE","webview");Application.EnableVisualStyles();
        try{CleanupFailures(args[0]);Appearance(args[0]);RetirementFailures(args[0]);Task.Run((Action)ConnectionErrors).GetAwaiter().GetResult();}catch(Exception ex){Console.WriteLine("FAIL unexpected: "+ex);failed++;}
        Console.WriteLine("RESULT "+passed+" passed, "+failed+" failed; no Photoshop/browser/network generation");return failed==0?0:1;
    }
}
