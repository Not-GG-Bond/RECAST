using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PSAICanvas;

// Run each case in a fresh executable process; the production helper is
// intentionally idempotent and must never change DPI after HWND creation.
class NativeDpiTests {
    delegate bool EnumWindow(IntPtr window,IntPtr state);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint thread,EnumWindow callback,IntPtr state);
    [DllImport("user32.dll")]static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")]static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
    [DllImport("user32.dll")]static extern bool AreDpiAwarenessContextsEqual(IntPtr first,IntPtr second);
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    static int checks;
    static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;Console.WriteLine("PASS: "+message);}
    [STAThread]static void Main(string[] args){try{
        string mode=args.Length==0?"default":args[0];
        if(mode!="default" && mode!="legacy" && mode!="ignored-legacy" && mode!="already-system" && mode!="explicit-full-legacy")throw new Exception("Unknown isolated DPI test mode");
        Environment.SetEnvironmentVariable("PSAIFILL_STARTUP_MODE",mode=="legacy"?"child":mode=="explicit-full-legacy"?"full":null);
        Environment.SetEnvironmentVariable("PSAIFILL_DIAGNOSTIC_DPI",mode=="legacy" || mode=="ignored-legacy" || mode=="explicit-full-legacy"?"legacy":null);
        int windows=0;EnumThreadWindows(GetCurrentThreadId(),delegate(IntPtr window,IntPtr state){windows++;return true;},IntPtr.Zero);
        Check(windows==0,"initialization runs before any HWND exists on the entry thread");
        if(mode=="already-system")Check(SetProcessDpiAwarenessContext(new IntPtr(-2)),"fixture establishes system awareness only in its own fresh process");
        IntPtr original=GetThreadDpiAwarenessContext();
        string result=NativeDpi.Initialize();
        Console.WriteLine("DPI: "+result);
        IntPtr expected=mode=="legacy" || mode=="explicit-full-legacy" || mode=="already-system"?original:new IntPtr(-4);
        Check(AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(),expected),"the helper establishes the expected entry-thread DPI context");
        if(mode=="legacy" || mode=="explicit-full-legacy")Check(result.Contains("requested=legacy-unchanged") && !result.Contains("pmv2="),"only an explicit diagnostic mode retains the legacy control context without a setter call");
        if(mode=="ignored-legacy")Check(result.Contains("legacyOverride=ignored-outside-diagnostics") && result.Contains("mode=per-monitor-v2"),"production ignores a leftover diagnostic legacy flag");
        if(mode=="already-system")Check(result.Contains("pmv2Error=5") && !result.Contains("Fallback="),"an already established DPI mode is reported without a fallback or thread override");
        Check(NativeDpi.Initialize()==result,"repeated pre-HWND initialization returns the cached result");
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var form=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-32000,-32000),Size=new Size(100,80)}){
            IntPtr window=form.Handle;
            Check(AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(window),expected),"the newly created invisible WinForms HWND inherits the initialized DPI mode");
            Check(GetDpiForWindow(window)>0,"the new HWND reports a valid window DPI");
            Environment.SetEnvironmentVariable("PSAIFILL_DIAGNOSTIC_DPI","legacy");Environment.SetEnvironmentVariable("PSAIFILL_STARTUP_MODE","child");
            Check(NativeDpi.Initialize()==result && AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(window),expected),"repeated initialization after HWND creation never reconfigures DPI even when diagnostic flags change");
            Check(!form.Visible,"the DPI fixture never displays or activates a window");
        }
        Console.WriteLine("Completed "+checks+" "+mode+" DPI checks; no Photoshop lookup or external process DPI change.");
    }catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
}
