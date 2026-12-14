using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

// Native HWNDs and the real chat WebView run only on an unswitched test desktop.
// Windows does not grant foreground activation there: only that one lookup is
// injected; ownership, timers, native alpha, session and local stdio remain real.
class CodexChatLifecycleTests : Form {
    [DllImport("user32.dll")]static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformation(IntPtr handle,int index,StringBuilder value,int count,out int needed);
    [DllImport("user32.dll",SetLastError=true)]static extern bool GetLayeredWindowAttributes(IntPtr window,out uint key,out byte alpha,out uint flags);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,uint message,IntPtr wparam,IntPtr lparam);
    delegate bool EnumWindow(IntPtr window,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint thread,EnumWindow visit,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder value,int size);
    static readonly BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    static readonly List<Exception> threadErrors=new List<Exception>();
    readonly string folder;
    CodexChatWindow chat;
    WebView2 web;
    CodexChatSession session;
    IntPtr logicalForeground;
    int passed;
    static string desktop;
    static object Field(object owner,string name){return owner.GetType().GetField(name,Private).GetValue(owner);}
    static object Invoke(object owner,string name,params object[] values){return owner.GetType().GetMethod(name,Private).Invoke(owner,values);}
    void Check(bool value,string name){if(!value)throw new Exception(name);passed++;Console.WriteLine("PASS: "+name);}
    static async Task Wait(Func<bool> predicate,string name,int timeout=8000){var clock=Stopwatch.StartNew();while(clock.ElapsedMilliseconds<timeout){if(predicate())return;await Task.Delay(20);}throw new Exception("Timed out: "+name);}
    static void RequirePrivateDesktop(){int needed;var name=new StringBuilder(240);if(!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,name,480,out needed)||name.ToString()!=desktop||!desktop.StartsWith("AI-Fill-Chat-Test-",StringComparison.Ordinal))throw new Exception("Refusing native chat tests outside the designated private desktop");}
    [STAThread]static void Main(string[] args){
        if(args.Length>0 && args[0]=="app-server"){FixtureServer();return;}
        desktop=args[2];
        using(var log=new StreamWriter(args[1],false,new UTF8Encoding(false)){AutoFlush=true}){
            Console.SetOut(log);
            try{RequirePrivateDesktop();Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);Application.ThreadException+=(sender,error)=>{threadErrors.Add(error.Exception);Console.WriteLine("THREAD-EXCEPTION: "+error.Exception);};Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new CodexChatLifecycleTests(args[0]));}
            catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}
        }
    }
    CodexChatLifecycleTests(string folder){this.folder=folder;Text="Private chat owner fixture";ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Location=new Point(20,20);ClientSize=new Size(1000,800);Shown+=async delegate{try{await Run();Console.WriteLine("RESULT: "+passed+" passed");}catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}finally{if(chat!=null)chat.Shutdown();Close();}};}
    async Task Eval(string code){await web.CoreWebView2.ExecuteScriptAsync(code);}
    async Task WaitUi(string expression){for(int i=0;i<400;i++){if(await web.CoreWebView2.ExecuteScriptAsync("Boolean("+expression+")")=="true")return;await Task.Delay(20);}throw new Exception("UI timeout: "+expression);}
    void Foreground(IntPtr window){logicalForeground=window;Invoke(chat,"RefreshFocus");}
    byte? NativeAlpha(){uint key,flags;byte alpha;return GetLayeredWindowAttributes(chat.Handle,out key,out alpha,out flags)&&(flags&2)!=0?(byte?)alpha:null;}
    async Task ExpectAlpha(byte alpha,string reason){await Wait(()=>NativeAlpha()==alpha,"native alpha "+alpha+" "+reason,2500);Check(NativeAlpha()==alpha,"native layered alpha "+alpha+": "+reason);}
    bool Owns(IntPtr window){return (bool)Invoke(chat,"HasForegroundFocus",window);}
    string Requests(){string path=Path.Combine(folder,"chat-workspace","lifecycle-requests.log");return File.Exists(path)?File.ReadAllText(path):"";}
    async Task Run(){
        RequirePrivateDesktop();Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"chat.json"),Json.Encode(new{executable=Application.ExecutablePath,messages=new object[0]}));
        chat=new CodexChatWindow(folder,text=>{});chat.StartPosition=FormStartPosition.Manual;chat.Location=new Point(80,80);
        typeof(CodexChatWindow).GetField("foregroundWindow",Private).SetValue(chat,(Func<IntPtr>)(()=>logicalForeground));
        Check(chat.Toggle(Handle) && chat.Visible,"first taskbar toggle opens the chat window");
        session=(CodexChatSession)Field(chat,"session");web=(WebView2)Field(chat,"web");
        await Wait(()=>web.CoreWebView2!=null,"real chat WebView");
        await WaitUi("document.getElementById('model')?.value==='lifecycle-fixture' && !document.getElementById('model').disabled");
        Check(true,"real chat frontend connects only to its isolated local mock subprocess");
        var rpc=Field(session,"rpc");var process=(Process)Field(rpc,"process");int processId=process.Id;IntPtr chatHandle=chat.Handle;
        Check(Owns(chatHandle) && Owns(web.Handle),"chat HWND and actual WebView child are active foreground members");
        Check(!Owns(Handle) && !Owns(IntPtr.Zero) && !Owns(new IntPtr(-123)),"Photoshop-owner fixture, null and invalid HWND do not activate chat");
        Foreground(chatHandle);await ExpectAlpha(255,"chat itself is foreground");
        Foreground(web.Handle);await ExpectAlpha(255,"actual WebView child is foreground");
        using(var dialog=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(700,100)})
        using(var nested=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(720,140)}){
            dialog.Show(chat);nested.Show(dialog);
            Check(Owns(dialog.Handle) && Owns(nested.Handle),"real owned and transitively owned native dialogs belong to chat");
            Foreground(nested.Handle);await ExpectAlpha(255,"owned dialog remains readable");
        }
        Foreground(Handle);await ExpectAlpha(245,"inactive conversation remains readable over Photoshop");
        SendMessage(chatHandle,0x200,IntPtr.Zero,new IntPtr(24|(24<<16)));await Task.Delay(300);
        Check(NativeAlpha()==245,"native hover message alone does not restore opacity");
        var sessionBefore=session;var webBefore=web;
        await Eval("document.getElementById('input').value='background-finite';document.getElementById('input').dispatchEvent(new Event('input'));document.getElementById('send').click();");
        await Wait(()=>session.Busy,"local streaming turn starts");
        Check(!chat.Toggle(Handle) && !chat.Visible && !chat.IsDisposed,"second taskbar toggle hides without disposing chat");
        await Wait(()=>!session.Busy,"reply completes while chat remains hidden");
        var saved=Json.Object(File.ReadAllText(Path.Combine(folder,"chat.json")));
        Check(!chat.Visible && Json.Array(saved,"messages").OfType<Dictionary<string,object>>().Any(m=>Json.Str(m,"role")=="assistant" && Json.Str(m,"text")=="finished in background"),"hidden window continues receiving and saving the completed reply");
        Check(!process.HasExited && process.Id==processId && !Requests().Contains("turn/interrupt"),"hide preserves the same local connection and does not interrupt its turn");
        Check(chat.Toggle(Handle) && chat.Visible,"third taskbar toggle reopens the existing chat");
        Check(chat.Handle==chatHandle && ReferenceEquals(sessionBefore,Field(chat,"session")) && ReferenceEquals(webBefore,Field(chat,"web")),"reopen reuses native window, session and WebView");
        await WaitUi("document.querySelector('.assistant .text')?.textContent==='finished in background' && document.getElementById('stop').hidden");
        Check(Requests().Split(new[]{"thread/start"},StringSplitOptions.None).Length==2,"reopening does not start an extra conversation");
        await Eval("document.getElementById('input').value='unsent Chinese draft 草稿';document.getElementById('input').dispatchEvent(new Event('input'));");
        await Wait(()=>Json.Str(Json.Object(File.ReadAllText(Path.Combine(folder,"chat.json"))),"draft")=="unsent Chinese draft 草稿","frontend draft reaches isolated profile");
        chat.Collapse();Check(!chat.Visible && !chat.IsDisposed,"explicit collapse preserves the live window");
        chat.Open(Handle);await WaitUi("document.getElementById('input').value==='unsent Chinese draft 草稿'");
        Check(true,"collapse and reopen preserve the unsent frontend draft");
        Check(!chat.MinimizeBox,"tool conversation does not expose a taskbarless minimize button");
        Rectangle originalBounds=chat.Bounds;
        chat.WindowState=FormWindowState.Minimized;
        Check(chat.Toggle(Handle) && chat.Visible && chat.WindowState==FormWindowState.Normal,"one toggle restores a minimized conversation instead of hiding it");
        Check(chat.Bounds==originalBounds,"restoring a minimized conversation preserves its normal bounds");
        SendMessage(chat.Handle,0x112,new IntPtr(0xf020),IntPtr.Zero);
        Check(!chat.Visible && chat.WindowState==FormWindowState.Normal,"native minimize command collapses without leaving a bottom-left title bar");
        Check(chat.Toggle(Handle),"one toggle reopens the conversation after a native minimize command");
        chat.Collapse();chat.Location=new Point(-32000,-32000);chat.Open(Handle);
        Check(Screen.FromControl(chat).WorkingArea.Contains(chat.Bounds),"offscreen saved placement returns fully inside the current work area");
        await WaitUi("document.getElementById('input').value==='unsent Chinese draft 草稿'");
        Check(ReferenceEquals(sessionBefore,Field(chat,"session")) && process.Id==processId,"placement recovery preserves the draft and the same connection");
        chat.Close();Check(!chat.Visible && !chat.IsDisposed,"native X close follows the same hide path");
        chat.Open(Handle);await WaitUi("document.getElementById('input').value==='unsent Chinese draft 草稿'");
        Check(Json.Str(Json.Object(File.ReadAllText(Path.Combine(folder,"chat.json"))),"draft")=="unsent Chinese draft 草稿","X close and reopen retain the saved and visible draft");
        Check(process.Id==processId && !process.HasExited,"all hide and reopen paths preserve one local subprocess");
        var notices=new List<string>();chat.Notice+=text=>notices.Add(text);
        await Eval("document.getElementById('input').value='background-finite';document.getElementById('input').dispatchEvent(new Event('input'));document.getElementById('send').click();");
        await Wait(()=>session.Busy && Convert.ToString(Field(session,"turnId")).Length>0,"second real local streaming turn starts");
        string temporary=Path.Combine(folder,"chat.json.tmp");
        using(var locked=new FileStream(temporary,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
            typeof(CodexChatWindow).GetField("lastSave",Private).SetValue(chat,DateTime.UtcNow.AddSeconds(-3));
            await Wait(()=>notices.Count==1,"busy timer reports the real exclusive-file-lock failure");
            Check(session.Busy && !process.HasExited && threadErrors.Count==0,"busy autosave failure keeps streaming alive without a UI-thread exception");
        }
        await Wait(()=>!session.Busy,"locked busy turn completes after the file is released");
        chat.Collapse();chat.Open(Handle);
        using(var locked=new FileStream(temporary,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
            Check(!chat.Toggle(Handle) && !chat.Visible && !chat.IsDisposed,"exclusive temporary-file lock cannot stop taskbar hide");
            chat.Open(Handle);chat.Close();await Task.Delay(120);
            Check(!chat.Visible && !chat.IsDisposed && notices.Count==2 && threadErrors.Count==0,"X close under the same I/O failure hides safely and avoids repeated error notices");
        }
        session.SetDraft("recovered after file lock");chat.Collapse();
        Check(Json.Str(Json.Object(File.ReadAllText(Path.Combine(folder,"chat.json"))),"draft")=="recovered after file lock","releasing the lock restores ordinary draft saving");
        Directory.CreateDirectory(temporary);
        try{
            chat.Open(Handle);chat.Close();await Task.Delay(120);
            Check(!chat.Visible && !chat.IsDisposed && notices.Count==3 && threadErrors.Count==0,"directory occupying the temporary-file path is handled as access failure without exiting");
        }finally{Directory.Delete(temporary);}
        session.SetDraft("recovered after access failure");chat.Collapse();chat.Open(Handle);
        Check(Json.Str(Json.Object(File.ReadAllText(Path.Combine(folder,"chat.json"))),"draft")=="recovered after access failure","removing the directory obstruction restores saving and re-arms notices");
        Foreground(chatHandle);await ExpectAlpha(255,"reactivating chat restores full opacity");
        var opacity=Field(chat,"windowOpacity");var opacityTimer=(System.Windows.Forms.Timer)Field(opacity,"timer");var updateTimer=(System.Windows.Forms.Timer)Field(chat,"updates");
        using(var locked=new FileStream(temporary,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
            chat.Shutdown();Check(notices.Count==4,"shutdown reports its final save failure without throwing");
        }
        Check(chat.IsDisposed && web.IsDisposed,"shutdown disposes native chat and its WebView");
        Check((bool)Field(opacity,"disposed") && !opacityTimer.Enabled && !updateTimer.Enabled && (bool)Field(session,"disposed"),"shutdown stops both timers and disposes opacity and session resources");
        await Task.Delay(250);
        Check(!chat.Toggle(Handle) && chat.IsDisposed,"post-shutdown toggle cannot recreate a window or restart timers");
        await Wait(()=>{try{return process.HasExited;}catch(InvalidOperationException){return true;}},"local subprocess shutdown");
        Check(true,"shutdown terminates only the test's own mock connection");
        using(var unopened=new CodexChatWindow(Path.Combine(folder,"unopened"),text=>{})){
            var unusedOpacity=Field(unopened,"windowOpacity");unopened.Shutdown();
            Check(unopened.IsDisposed && (bool)Field(unusedOpacity,"disposed"),"shutdown also disposes opacity on a chat that was never shown");
        }
        string racingFolder=Path.Combine(folder,"initialization-race");Directory.CreateDirectory(racingFolder);
        File.WriteAllText(Path.Combine(racingFolder,"chat.json"),Json.Encode(new{executable=Application.ExecutablePath,messages=new object[0]}));
        using(var racing=new CodexChatWindow(racingFolder,text=>{})){
            racing.Show();racing.Shutdown();await Task.Delay(350);
            Check(racing.IsDisposed && Field(Field(racing,"session"),"rpc")==null,"shutdown during asynchronous initialization cannot reconnect or recreate the disposed window");
        }
        string failingFolder=Path.Combine(folder,"initialization-failure");Directory.CreateDirectory(failingFolder);
        File.WriteAllText(Path.Combine(failingFolder,"chat.json"),Json.Encode(new{executable=Application.ExecutablePath,messages=new object[0]}));
        string browserVariable="WEBVIEW2_BROWSER_EXECUTABLE_FOLDER",oldBrowserFolder=Environment.GetEnvironmentVariable(browserVariable);
        string invalidBrowser=Path.Combine(failingFolder,"invalid-browser");Directory.CreateDirectory(invalidBrowser);File.WriteAllText(Path.Combine(invalidBrowser,"msedgewebview2.exe"),"This test fixture is not an executable.");
        try{
            Environment.SetEnvironmentVariable(browserVariable,invalidBrowser);
            using(var failing=new CodexChatWindow(failingFolder,text=>{}))
            using(var dialogWatch=new System.Windows.Forms.Timer{Interval=50}){
                int startupNotices=0,modalWindows=0;uint uiThread=GetCurrentThreadId();failing.Notice+=text=>startupNotices++;
                dialogWatch.Tick+=delegate{EnumThreadWindows(uiThread,(window,data)=>{var className=new StringBuilder(128);GetClassName(window,className,className.Capacity);if(className.ToString()=="#32770"){modalWindows++;SendMessage(window,0x10,IntPtr.Zero,IntPtr.Zero);}return true;},IntPtr.Zero);};
                dialogWatch.Start();failing.Show();await Wait(()=>failing.IsDisposed,"real asynchronous WebView initialization failure",12000);await Task.Delay(120);dialogWatch.Stop();
                Check(startupNotices==1 && modalWindows==0,"real asynchronous WebView failure reports one notice and opens no native modal dialog");
                Check(((WebView2)Field(failing,"web")).IsDisposed && (bool)Field(Field(failing,"windowOpacity"),"disposed") && !((System.Windows.Forms.Timer)Field(failing,"updates")).Enabled,"initialization failure still disposes WebView, opacity and update timer");
            }
        }finally{Environment.SetEnvironmentVariable(browserVariable,oldBrowserFolder);}
        Check(threadErrors.Count==0,"all injected I/O, access and initialization failures leave the UI thread exception-free");
    }
    static void FixtureServer(){
        Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);string line;string thread="lifecycle-thread";
        Action<string,object> evt=(method,data)=>Console.WriteLine(Json.Encode(new{method=method,@params=data}));
        while((line=Console.ReadLine())!=null){var request=Json.Object(line);string method=Json.Str(request,"method");object id=request.ContainsKey("id")?request["id"]:null;Action<object> reply=value=>Console.WriteLine(Json.Encode(new{id=id,result=value}));
            File.AppendAllText("lifecycle-requests.log",method+"\n");
            if(method=="initialize"){reply(new{userAgent="local-lifecycle-fixture"});continue;}
            if(method=="initialized")continue;
            if(method=="account/read"){reply(new{account=new{type="chatgpt"},requiresOpenaiAuth=true});continue;}
            if(method=="model/list"){reply(new{data=new[]{new{model="lifecycle-fixture",displayName="Local fixture",isDefault=true,inputModalities=new[]{"text"}}},nextCursor=(string)null});continue;}
            if(method=="skills/list"){reply(new{data=new object[0]});continue;}
            if(method=="thread/start" || method=="thread/resume"){reply(new{thread=new{id=thread}});continue;}
            if(method=="turn/start"){
                string turn=Guid.NewGuid().ToString("N");reply(new{turn=new{id=turn,status="inProgress"}});
                evt("turn/started",new{threadId=thread,turn=new{id=turn,status="inProgress"}});
                evt("item/agentMessage/delta",new{threadId=thread,turnId=turn,itemId="reply",delta="started"});
                Thread.Sleep(900);
                evt("item/completed",new{threadId=thread,turnId=turn,item=new{id="reply",type="agentMessage",text="finished in background"}});
                evt("turn/completed",new{threadId=thread,turn=new{id=turn,status="completed"}});continue;
            }
            if(id!=null)reply(new{});
        }
    }
}
