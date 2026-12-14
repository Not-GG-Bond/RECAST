using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace PSAICanvas {
public static class AutostartPreferences {
    public static bool Enabled(string folder){return !File.Exists(Path.Combine(folder,"autostart.disabled"));}
    public static bool Set(string folder,bool enabled){
        Directory.CreateDirectory(folder);string path=Path.Combine(folder,"autostart.disabled");
        if(enabled)File.Delete(path);else File.WriteAllText(path,"Disabled by RECAST settings. Delete this file to enable automatic Photoshop startup.");
        return Enabled(folder);
    }
}
public sealed class PhotoshopStartup {
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr window);
    public bool Automatic {get;private set;}
    public int ProcessId {get;private set;}
    public static PhotoshopStartup Parse(IEnumerable<string> arguments){
        var args=arguments.ToArray();var result=new PhotoshopStartup{Automatic=args.Contains("--photoshop-startup")};
        for(int i=0;i<args.Length-1;i++)if(args[i]=="--photoshop-pid"){
            int id;if(!int.TryParse(args[i+1],out id) || id<1)throw new ArgumentException("Photoshop process ID is invalid.");result.ProcessId=id;
        }
        if(result.Automatic && result.ProcessId==0)throw new ArgumentException("Automatic startup requires a Photoshop process ID.");
        return result;
    }
    public static bool WaitUntilReady(int processId,TimeSpan timeout){
        try{
            using(var parent=Process.GetProcessById(processId)){
                if(!string.Equals(parent.ProcessName,"Photoshop",StringComparison.OrdinalIgnoreCase))return false;
                var clock=Stopwatch.StartNew();int stable=0;IntPtr previous=IntPtr.Zero;
                while(clock.Elapsed<timeout){
                    if(parent.HasExited)return false;
                    var window=PhotoshopWindow.Find(processId,IntPtr.Zero);
                    bool ready=window!=IntPtr.Zero && IsWindowEnabled(window);
                    stable=ready?(window==previous?stable+1:1):0;previous=window;
                    if(stable>=5)return true;
                    Thread.Sleep(250);
                }
            }
        }catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        return false;
    }
    public static void Log(string folder,string message){
        try{Directory.CreateDirectory(folder);string path=Path.Combine(folder,"autostart.log");if(File.Exists(path) && new FileInfo(path).Length>64*1024)File.WriteAllText(path,"");File.AppendAllText(path,DateTime.Now.ToString("s")+" "+message+Environment.NewLine);}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
}
