using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using PSAICanvas;
class PhotoshopStartupTests {
    delegate IntPtr WindowProc(IntPtr h,uint m,IntPtr w,IntPtr l);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct WindowClass{public uint size,style;public WindowProc procedure;public int clsExtra,wndExtra;public IntPtr instance,icon,cursor,background;public string menu,className;public IntPtr smallIcon;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern ushort RegisterClassEx(ref WindowClass value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr CreateWindowEx(uint ex,string cls,string name,uint style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr data);
    [DllImport("user32.dll")]static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")]static extern bool EnableWindow(IntPtr window,bool enabled);
    [DllImport("user32.dll")]static extern IntPtr DefWindowProc(IntPtr h,uint m,IntPtr w,IntPtr l);
    static int passed;
    static void Check(bool condition,string name){if(!condition)throw new Exception(name);passed++;Console.WriteLine("PASS: "+name);}
    static void Reject(Action action,string name){bool rejected=false;try{action();}catch{rejected=true;}Check(rejected,name);}
    static void Main(string[] args){
        string profile=args[0];Directory.CreateDirectory(profile);
        Check(AutostartPreferences.Enabled(profile),"Fresh portable install defaults to automatic Photoshop startup");
        Check(!AutostartPreferences.Set(profile,false) && File.Exists(Path.Combine(profile,"autostart.disabled")),"Turning startup off persists the marker read by the native plugin");
        using(var held=new FileStream(Path.Combine(profile,"autostart.disabled"),FileMode.Open,FileAccess.Read,FileShare.None))Reject(()=>AutostartPreferences.Set(profile,true),"A locked startup preference reports failure instead of claiming it was enabled");
        Check(!AutostartPreferences.Enabled(profile),"Failed preference change keeps the previous disabled state");
        Check(AutostartPreferences.Set(profile,true) && !File.Exists(Path.Combine(profile,"autostart.disabled")),"Re-enabling startup removes the marker");
        var parsed=PhotoshopStartup.Parse(new[]{"--photoshop-pid","42","--photoshop-startup"});
        Check(parsed.Automatic && parsed.ProcessId==42,"Native automatic launch preserves the exact parent Photoshop process");
        Check(!PhotoshopStartup.Parse(new[]{"--photoshop-pid","42"}).Automatic && PhotoshopStartup.Parse(new string[0]).ProcessId==0,"Manual and legacy updater launches retain normal startup semantics");
        Reject(()=>PhotoshopStartup.Parse(new[]{"--photoshop-startup"}),"Automatic startup without a parent process is rejected");
        Reject(()=>PhotoshopStartup.Parse(new[]{"--photoshop-pid","0"}),"Invalid parent process is rejected before startup");
        Check(!PhotoshopStartup.WaitUntilReady(int.MaxValue,TimeSpan.FromMilliseconds(50)),"An exited or unknown parent cannot leave a waiting plugin host");
        int process=Process.GetCurrentProcess().Id;
        Check(!PhotoshopStartup.WaitUntilReady(process,TimeSpan.FromMilliseconds(100)),"A running Photoshop process without its main window is not ready");
        WindowProc callback=DefWindowProc;var cls=new WindowClass{size=(uint)Marshal.SizeOf(typeof(WindowClass)),procedure=callback,className="Photoshop"};
        if(RegisterClassEx(ref cls)==0)throw new Exception("Cannot register isolated readiness fixture");
        IntPtr window=CreateWindowEx(0,"Photoshop","AI Fill isolated startup fixture",0,0,0,10,10,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        if(window==IntPtr.Zero)throw new Exception("Cannot create isolated readiness fixture");
        try{
            EnableWindow(window,false);Check(!PhotoshopStartup.WaitUntilReady(process,TimeSpan.FromMilliseconds(300)),"Disabled main window waits for Photoshop modal startup to finish");
            EnableWindow(window,true);var clock=Stopwatch.StartNew();Check(PhotoshopStartup.WaitUntilReady(process,TimeSpan.FromSeconds(3)) && clock.ElapsedMilliseconds>=900,"Startup waits for a stable enabled Photoshop main window before initializing WebView");
        }finally{DestroyWindow(window);GC.KeepAlive(callback);}
        Console.WriteLine("RESULT: "+passed+" PASS / 0 FAIL");
    }
}
