using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
class PanelRuntimeTests {
    delegate bool EnumWindow(IntPtr window,IntPtr state);
    [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr parent,EnumWindow callback,IntPtr state);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")]static extern IntPtr SetParent(IntPtr window,IntPtr parent);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll")]static extern bool EnableWindow(IntPtr window,bool enable);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr window,StringBuilder text,int count);
    [DllImport("user32.dll")]static extern IntPtr SendMessageTimeout(IntPtr window,uint message,IntPtr wparam,IntPtr lparam,uint flags,uint timeout,out IntPtr result);
    static void Check(bool value,string name){Console.WriteLine((value?"PASS: ":"FAIL: ")+name);if(!value)throw new Exception(name);}
    static IntPtr Panel(IntPtr parent,int pid){IntPtr found=IntPtr.Zero;EnumChildWindows(parent,delegate(IntPtr window,IntPtr state){uint owner;GetWindowThreadProcessId(window,out owner);if(owner==(uint)pid && GetParent(window)==parent){var text=new StringBuilder(100);GetWindowText(window,text,100);if(text.ToString().StartsWith("AI Fill"))found=window;}return true;},IntPtr.Zero);return found;}
    static bool WaitFor(Func<bool> ready,int timeout=5000){var elapsed=Stopwatch.StartNew();while(elapsed.ElapsedMilliseconds<timeout){if(ready())return true;System.Threading.Thread.Sleep(100);}return false;}
    class TemporaryParent:Form {protected override bool ShowWithoutActivation {get{return true;}}}
    [STAThread]static void Main(string[] args){try{Run(Path.GetFullPath(args[0]));}catch(Exception ex){Console.WriteLine("FAIL: "+ex.Message);Environment.Exit(1);}}
    static void Run(string root){
        Check(Process.GetProcessesByName("PSAIFill").Length==0,"no user plugin is running during isolated runtime test");
        var photoshop=Process.GetProcessesByName("Photoshop").First(p=>p.MainWindowHandle!=IntPtr.Zero);
        string profile=Path.Combine(root,"test-results","panel-runtime-profile");Directory.CreateDirectory(profile);
        string log=Path.Combine(profile,"window.log");if(File.Exists(log))File.Delete(log);
        File.WriteAllText(Path.Combine(profile,"settings.json"),"{\"baseUrl\":\"http://127.0.0.1:1/v1\",\"imageModel\":\"image-test\"}");File.WriteAllText(Path.Combine(profile,"results.json"),"[]");
        string executable=Path.Combine(root,"dist","AI-Fill","PSAIFill.exe");
        var start=new ProcessStartInfo(executable){UseShellExecute=false,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Path.GetDirectoryName(executable)};start.EnvironmentVariables["PSAICANVAS_DATA_DIR"]=profile;
        using(var host=Process.Start(start))try{
            IntPtr panel=IntPtr.Zero;
            Check(WaitFor(()=>{if(host.HasExited)return false;panel=Panel(photoshop.MainWindowHandle,host.Id);return panel!=IntPtr.Zero && IsWindowVisible(panel);},15000),"real taskbar stays visible inside Photoshop across foreground changes");
            EnableWindow(panel,false);
            ShowWindow(panel,0);Check(!IsWindowVisible(panel),"reproduce a native hide of the isolated taskbar");
            Check(WaitFor(()=>IsWindowVisible(panel)),"real taskbar recovers native visibility on the next timer tick");
            IntPtr result;SendMessageTimeout(panel,0x10,IntPtr.Zero,IntPtr.Zero,2,1000,out result);
            Check(WaitFor(()=>!host.HasExited && File.Exists(log) && File.ReadAllText(log).Contains("ignored native close")),"native close is intercepted and logged instead of terminating the taskbar");
            Check(IsWindowVisible(panel),"taskbar remains visible after native close");
            using(var reopen=Process.Start(start))Check(reopen.WaitForExit(5000) && !host.HasExited,"opening again signals the existing taskbar instead of creating a second host");
            Check(WaitFor(()=>IsWindowVisible(panel)),"single-instance reopen keeps the existing window visible");
            using(var temporary=new TemporaryParent{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-32000,-32000)}){
                temporary.Show();SetParent(panel,temporary.Handle);
                temporary.Dispose();
            }
            Check(WaitFor(()=>host.HasExited,15000),"destroying the native parent retires the old WebView process instead of transplanting disposed controls");
            using(var fresh=Process.Start(start))try{
                Check(WaitFor(()=>{if(fresh.HasExited)return false;panel=Panel(photoshop.MainWindowHandle,fresh.Id);return panel!=IntPtr.Zero && IsWindowVisible(panel);},15000),"opening again creates a fresh working taskbar after native parent destruction");
            }finally{if(!fresh.HasExited){fresh.Kill();fresh.WaitForExit(5000);}}
        }finally{if(!host.HasExited){host.Kill();host.WaitForExit(5000);}}
    }
}
