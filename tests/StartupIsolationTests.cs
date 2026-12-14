using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using PSAICanvas;

// Two deliberately fake, off-screen GUI processes. Never finds, scripts,
// opens, attaches to, or closes an actual Photoshop process or window.
class StartupIsolationTests {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")]static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
    [DllImport("user32.dll")]static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetParent(IntPtr child,IntPtr parent);
    [DllImport("user32.dll")]static extern IntPtr GetWindowLongPtrW(IntPtr window,int index);
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetWindowLongPtrW(IntPtr window,int index,IntPtr value);
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetLayeredWindowAttributes(IntPtr window,uint key,byte alpha,uint flags);
    [DllImport("kernel32.dll")]static extern void SetLastError(uint value);
    static string folder,role;
    static IntPtr originalForeground;
    static int exit;
    sealed class QuietForm:Form {
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{get{var value=base.CreateParams;value.ExStyle|=0x08000080;return value;}}
        internal QuietForm(string title){Text=title;ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;Bounds=new Rectangle(-28000,-28000,680,260);BackColor=Color.FromArgb(39,40,44);}
    }
    static object Window(IntPtr window){
        uint pid=0,thread=GetWindowThreadProcessId(window,out pid);IntPtr context=GetWindowDpiAwarenessContext(window);
        return new{handle=window.ToInt64(),pid=pid,thread=thread,valid=IsWindow(window),parent=GetParent(window).ToInt64(),dpiContext=context.ToInt64(),awareness=GetAwarenessFromDpiAwarenessContext(context),dpi=GetDpiForWindow(window)};
    }
    static void Log(string name,object detail){
        File.AppendAllText(Path.Combine(folder,role+".jsonl"),Json.Encode(new{utc=DateTime.UtcNow.ToString("o"),pid=Process.GetCurrentProcess().Id,role=role,phase=name,foreground=GetForegroundWindow().ToInt64(),originalForeground=originalForeground.ToInt64(),detail=detail})+Environment.NewLine);
    }
    static void Layered(Form form){
        long style=GetWindowLongPtrW(form.Handle,-20).ToInt64();SetLastError(0);SetWindowLongPtrW(form.Handle,-20,new IntPtr(style|0x80000));int styleError=Marshal.GetLastWin32Error();
        SetLastError(0);bool ok=SetLayeredWindowAttributes(form.Handle,0,92,2);int error=Marshal.GetLastWin32Error();Log("layered",new{ok=ok,error=error,styleError=styleError,window=Window(form.Handle)});
        if(!ok)throw new Exception("SetLayeredWindowAttributes failed: "+error);
    }
    static async Task Child(QuietForm form,string[] args){
        WebView2 web=null;
        try{
            IntPtr parent=new IntPtr(long.Parse(args[3]));bool attach=args[4]=="1",useWeb=args[5]=="1";string layered=args[6];uint parentPid=0;GetWindowThreadProcessId(parent,out parentPid);
            Log("child-shown",new{child=Window(form.Handle),parent=Window(parent),attach=attach,webview=useWeb,layered=layered});
            // A real browser controller, using local HTML with no HTTP, API,
            // Photoshop libraries or production page startup side effects.
            if(useWeb){
                web=new WebView2{Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(39,40,44)};form.Controls.Add(web);
                Log("webview-create-begin",new{child=Window(form.Handle)});
                var environment=await CoreWebView2Environment.CreateAsync(null,Path.Combine(folder,"webview"));await web.EnsureCoreWebView2Async(environment);
                web.CoreWebView2.NavigateToString("<!doctype html><html><body style='background:#27282c;color:white'><input value='Fake host isolation'><div id='test'>Local content only</div></body></html>");
                await Task.Delay(400);Log("webview-ready",new{child=Window(form.Handle),browserVersion=environment.BrowserVersionString});
            }
            if(layered=="before")Layered(form);
            if(attach){
                if(parentPid==0 || parentPid==Process.GetCurrentProcess().Id)throw new Exception("Expected a separate fake parent process");
                // The runner alone supplies this dummy HWND, from its private
                // ready.json. There is no discovery of external application HWNDs.
                using(var fake=Process.GetProcessById((int)parentPid))if(!string.Equals(fake.ProcessName,Process.GetCurrentProcess().ProcessName,StringComparison.OrdinalIgnoreCase))throw new Exception("Refusing a window outside the fake test executable");
                long style=GetWindowLongPtrW(form.Handle,-16).ToInt64();SetWindowLongPtrW(form.Handle,-16,new IntPtr((style&~0x80000000L)|0x40000000L));
                Log("attach-begin",new{child=Window(form.Handle),parent=Window(parent)});SetLastError(0);IntPtr previous=SetParent(form.Handle,parent);int error=Marshal.GetLastWin32Error();
                bool attached=GetParent(form.Handle)==parent;Log("attach-complete",new{attached=attached,error=error,previousParent=previous.ToInt64(),child=Window(form.Handle),parent=Window(parent)});
                if(!attached)throw new Exception("SetParent failed: "+error);form.Location=new Point(8,8);
            }
            if(layered=="after")Layered(form);
            // The reported production exit followed attachment by ~2 seconds.
            // Observe beyond that interval, while keeping these fake windows off-screen.
            await Task.Delay(3500);
            if(web!=null && web.CoreWebView2==null)throw new Exception("Browser controller disappeared");
            Log("observation-complete",new{child=Window(form.Handle),parent=Window(parent),parentAlive=IsWindow(parent),webview=web!=null});
        }catch(Exception error){exit=1;Log("failure",new{type=error.GetType().FullName,message=error.Message,stack=error.StackTrace});}
        finally{if(web!=null)web.Dispose();form.Close();}
    }
    [STAThread]static void Main(string[] args){
        role=args[0];folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);originalForeground=GetForegroundWindow();
        string dpi=args[2];IntPtr requested=new IntPtr(dpi=="v2"?-4:dpi=="system"?-2:-1);SetLastError(0);bool dpiSet=SetProcessDpiAwarenessContext(requested);int dpiError=Marshal.GetLastWin32Error();
        Log("start",new{requestedDpi=dpi,dpiSet=dpiSet,dpiError=dpiError});
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var form=new QuietForm(role=="parent"?"AI Fill FAKE parent only":"AI Fill FAKE child only")){
            var watchdog=new System.Windows.Forms.Timer{Interval=250};int ticks=0;
            watchdog.Tick+=delegate{
                ticks++;if(role=="parent" && File.Exists(Path.Combine(folder,"stop-parent")))form.Close();
                if(ticks>=160){exit=2;Log("watchdog",new{ticks=ticks});form.Close();}
            };watchdog.Start();
            if(role=="parent")form.Shown+=delegate{var data=new{pid=Process.GetCurrentProcess().Id,window=form.Handle.ToInt64(),info=Window(form.Handle)};File.WriteAllText(Path.Combine(folder,"ready.json"),Json.Encode(data));Log("parent-ready",data);};
            else form.Shown+=async delegate{await Child(form,args);};
            form.FormClosed+=delegate{Log("closed",new{exit=exit});};Application.Run(form);watchdog.Dispose();
        }
        Environment.ExitCode=exit;
    }
}
