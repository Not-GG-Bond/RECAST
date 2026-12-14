using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PSAICanvas {
// An independent STA and browser profile keep Canvas decoding/readback off the
// taskbar's UI thread. The page uses the same HTMLImage/Canvas algorithm.
public sealed class CanvasImageProcessor : IDisposable {
    const string Page="https://recast-panel.local/image-processing.html";
    readonly string webFolder,dataFolder;
    readonly Action<string,string,object> diagnostic;
    readonly TaskCompletionSource<bool> ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly ConcurrentDictionary<string,TaskCompletionSource<Dictionary<string,object>>> pending=new ConcurrentDictionary<string,TaskCompletionSource<Dictionary<string,object>>>();
    readonly Thread thread;
    readonly TaskCompletionSource<bool> stopped=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    Form window;WebView2 web;ApplicationContext loop;
    int disposed,broken;ulong navigation;
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    public bool IsUnavailable{get{return Volatile.Read(ref disposed)!=0 || Volatile.Read(ref broken)!=0;}}
    public Task Stopped{get{return stopped.Task;}}
    public CanvasImageProcessor(string webFolder,string dataFolder,Action<string,string,object> diagnostic=null){
        this.webFolder=Path.GetFullPath(webFolder);this.dataFolder=Path.GetFullPath(dataFolder);this.diagnostic=diagnostic;
        if(!File.Exists(Path.Combine(this.webFolder,"image-processing.html")))throw new FileNotFoundException("图片处理组件缺失，请重新安装完整插件。");
        thread=new Thread(Run){IsBackground=true,Name="RECAST image processing"};thread.SetApartmentState(ApartmentState.STA);thread.Start();
    }
    void Log(string id,string phase,object data){if(diagnostic!=null)try{diagnostic(id,phase,data);}catch{}}
    void Run(){
        try{
            if(IsUnavailable)return;
            window=new Form{ShowInTaskbar=false,Location=new Point(-32000,-32000),ClientSize=new Size(820,300)};
            web=new WebView2{Dock=DockStyle.Fill};window.Controls.Add(web);
            var hwnd=window.Handle;var child=web.Handle;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            loop=new ApplicationContext();window.BeginInvoke((Action)(async()=>{try{await Initialize();}catch(Exception ex){Fail(ex);}}));
            Application.Run(loop);
        }catch(Exception ex){Fail(ex);}
        finally{
            Fail(new ObjectDisposedException("CanvasImageProcessor"));
            try{if(web!=null)web.Dispose();}catch(Exception ex){Log("","processor-cleanup-failed",new{resource="web",error=ex.Message});}
            try{if(window!=null)window.Dispose();}catch(Exception ex){Log("","processor-cleanup-failed",new{resource="window",error=ex.Message});}
            try{if(loop!=null)loop.Dispose();}catch(Exception ex){Log("","processor-cleanup-failed",new{resource="loop",error=ex.Message});}
            stopped.TrySetResult(true);
        }
    }
    async Task Initialize(){
        if(IsUnavailable){loop.ExitThread();return;}
        var env=await WebViewRuntime.Create(dataFolder);
        if(IsUnavailable){loop.ExitThread();return;}
        await web.EnsureCoreWebView2Async(env);
        if(IsUnavailable){loop.ExitThread();return;}
        web.CoreWebView2.SetVirtualHostNameToFolderMapping("recast-panel.local",webFolder,CoreWebView2HostResourceAccessKind.DenyCors);
        web.CoreWebView2.NavigationStarting+=(s,e)=>{if(e.Uri!=Page){e.Cancel=true;return;}navigation=e.NavigationId;};
        web.CoreWebView2.NavigationCompleted+=(s,e)=>{if(e.NavigationId==navigation&&!e.IsSuccess)Fail(new IOException("图片处理页面载入失败："+e.WebErrorStatus));};
        web.CoreWebView2.NewWindowRequested+=(s,e)=>{e.Handled=true;};
        web.CoreWebView2.DownloadStarting+=(s,e)=>{e.Cancel=true;};
        web.CoreWebView2.PermissionRequested+=(s,e)=>{e.State=CoreWebView2PermissionState.Deny;};
        web.CoreWebView2.ProcessFailed+=(s,e)=>{Fail(new IOException("图片处理进程中断："+e.ProcessFailedKind));};
        web.CoreWebView2.WebMessageReceived+=Message;
        web.Source=new Uri(Page);
    }
    void Message(object sender,CoreWebView2WebMessageReceivedEventArgs e){
        try{
            if(e.Source!=Page || IsUnavailable)return;
            var message=Json.Object(e.WebMessageAsJson);string command=Json.Str(message,"command");
            if(command=="image-processing-ready"){
                if(Convert.ToInt32(message["protocol"])!=1)throw new IOException("图片处理协议版本不匹配。");
                bool shown=window.Visible||IsWindowVisible(window.Handle);
                Log("","processor-ready",new{visible=shown,thread=Thread.CurrentThread.ManagedThreadId});
                if(shown)throw new IOException("图片处理窗口意外显示。");
                ready.TrySetResult(true);return;
            }
            var data=message.ContainsKey("data")?message["data"] as Dictionary<string,object>:null;
            if(command=="normalize-trace"){if(data!=null)Log(Json.Str(data,"normalizeId"),Json.Str(data,"phase"),data);return;}
            if(command!="normalized" || data==null)return;
            string id=Json.Str(data,"normalizeId");TaskCompletionSource<Dictionary<string,object>> completion;
            if(pending.TryRemove(id,out completion))completion.TrySetResult(data);
            else Log(id,"late-result-discarded",new{});
        }catch(Exception ex){Fail(ex);}
    }
    void Fail(Exception error){
        bool first=Interlocked.Exchange(ref broken,1)==0;ready.TrySetException(error);
        foreach(var entry in pending){TaskCompletionSource<Dictionary<string,object>> completion;if(pending.TryRemove(entry.Key,out completion))completion.TrySetException(error);}
        if(first)Log("","processor-unavailable",new{error=error.Message});
        StopLoop();
    }
    void StopLoop(){
        try{if(window!=null && window.IsHandleCreated)window.BeginInvoke((Action)(()=>{if(loop!=null)loop.ExitThread();}));}
        catch(Exception ex){Log("","processor-stop-failed",new{error=ex.Message});}
    }
    void Post(Action action){
        if(IsUnavailable)throw new ObjectDisposedException("CanvasImageProcessor");
        window.BeginInvoke((Action)(()=>{if(!IsUnavailable)action();}));
    }
    public async Task<Dictionary<string,object>> ProcessAsync(string id,object message,CancellationToken cancellation){
        cancellation.ThrowIfCancellationRequested();
        using(var waiting=CancellationTokenSource.CreateLinkedTokenSource(cancellation)){
            var finished=await Task.WhenAny(ready.Task,Task.Delay(8000,waiting.Token)).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            if(finished!=ready.Task){var error=new TimeoutException("图片处理组件初始化超时，可稍后重试。");Fail(error);throw error;}
            await ready.Task.ConfigureAwait(false);waiting.Cancel();
        }
        var completion=new TaskCompletionSource<Dictionary<string,object>>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(!pending.TryAdd(id,completion))throw new InvalidOperationException("图片处理请求编号重复。");
        using(cancellation.Register(()=>{
            TaskCompletionSource<Dictionary<string,object>> item;
            if(pending.TryRemove(id,out item))item.TrySetCanceled();
            try{Post(()=>web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{cancelNormalizationId=id})));}catch(Exception ex){Log(id,"cancel-notification-failed",new{error=ex.Message});}
        })){
            try{
                cancellation.ThrowIfCancellationRequested();
                Post(()=>{
                    if(completion.Task.IsCompleted)return;
                    try{web.CoreWebView2.PostWebMessageAsJson(Json.Encode(message));}
                    catch(Exception ex){TaskCompletionSource<Dictionary<string,object>> item;if(pending.TryRemove(id,out item))item.TrySetException(ex);}
                });
                return await completion.Task.ConfigureAwait(false);
            }finally{TaskCompletionSource<Dictionary<string,object>> item;pending.TryRemove(id,out item);}
        }
    }
    public void Dispose(){
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        Fail(new ObjectDisposedException("CanvasImageProcessor"));
    }
}
}
