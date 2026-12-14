using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Disposable fixture only: never starts, closes or attaches to Photoshop/Codex.
class ProcessLifetimeProbe {
    [StructLayout(LayoutKind.Sequential)] struct Basic { public long PerProcess,PerJob;public uint Flags;public UIntPtr Min,Max;public uint Count;public UIntPtr Affinity;public uint Priority,Scheduling; }
    [StructLayout(LayoutKind.Sequential)] struct Io { public ulong A,B,C,D,E,F; }
    [StructLayout(LayoutKind.Sequential)] struct Limits { public Basic Basic;public Io Io;public UIntPtr ProcessMemory,JobMemory,PeakProcess,PeakJob; }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Startup { public uint cb;public string Reserved,Desktop,Title;public uint X,Y,Width,Height,CharsX,CharsY,Fill,Flags;public ushort Show,ReservedSize;public IntPtr Reserved2,Input,Output,Error; }
    [StructLayout(LayoutKind.Sequential)] struct Info { public IntPtr Process,Thread;public uint Pid,Tid; }
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr a,string name);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job,int kind,ref Limits data,int size);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool IsProcessInJob(IntPtr process,IntPtr job,out bool value);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool CreateProcess(string app,StringBuilder command,IntPtr pa,IntPtr ta,bool inherit,uint flags,IntPtr env,string cwd,ref Startup startup,out Info info);
    [DllImport("kernel32.dll")] static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle,uint ms);
    static string Exe {get{return Process.GetCurrentProcess().MainModule.FileName;}}
    static string Quote(string text){return "\""+text+"\"";}
    static void Require(bool ok,string message){if(!ok)throw new Exception(message+" Win32="+Marshal.GetLastWin32Error());}
    static void WaitFile(string file){var clock=Stopwatch.StartNew();while(!File.Exists(file)){if(clock.ElapsedMilliseconds>10000)throw new Exception("Fixture timeout");Thread.Sleep(30);}}
    [STAThread] static int Main(string[] args){try{
        if(args[0]=="--worker") {File.WriteAllText(args[1],Process.GetCurrentProcess().Id.ToString());for(int i=0;i<600 && !File.Exists(args[1]+".stop");i++)Thread.Sleep(50);return 0;}
        if(args[0]=="--broker") {
            dynamic windows=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));
            object location=0,root=0;int hwnd;dynamic desktop=null,view=null,shell=null;
            try{desktop=windows.FindWindowSW(ref location,ref root,8,out hwnd,1);view=desktop.Document;shell=view.Application;
                shell.ShellExecute(Exe,"--worker "+Quote(args[1]),Path.GetDirectoryName(Exe),"open",0);WaitFile(args[1]);Thread.Sleep(30000);
            }finally{foreach(object value in new object[]{shell,view,desktop,windows})if(value!=null)Marshal.ReleaseComObject(value);}return 0;
        }
        string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
        using(var log=new StreamWriter(Path.Combine(folder,"lifetime.log"),false,new UTF8Encoding(false))){log.AutoFlush=true;
            foreach(bool broker in new[]{false,true}){
                string ready=Path.Combine(folder,broker?"broker.ready":"direct.ready");IntPtr job=CreateJobObject(IntPtr.Zero,null);Info child=new Info();
                Require(job!=IntPtr.Zero,"create job");
                try{var limits=new Limits();limits.Basic.Flags=0x2000;Require(SetInformationJobObject(job,9,ref limits,Marshal.SizeOf(limits)),"set limits");
                    var startup=new Startup();startup.cb=(uint)Marshal.SizeOf(startup);
                    Require(CreateProcess(Exe,new StringBuilder(Quote(Exe)+(broker?" --broker ":" --worker ")+Quote(ready)),IntPtr.Zero,IntPtr.Zero,false,0x08000004,IntPtr.Zero,folder,ref startup,out child),"create fixture");
                    Require(AssignProcessToJobObject(job,child.Process),"assign fixture");ResumeThread(child.Thread);WaitFile(ready);
                    using(var worker=Process.GetProcessById(int.Parse(File.ReadAllText(ready)))){
                        bool belongs;Require(IsProcessInJob(worker.Handle,job,out belongs),"query membership");
                        log.WriteLine((broker?"broker":"direct")+" inherits test job="+belongs);
                        CloseHandle(job);job=IntPtr.Zero;Thread.Sleep(150);
                        bool alive=!worker.HasExited;log.WriteLine((broker?"broker":"direct")+" survives job close="+alive);
                        File.WriteAllText(ready+".stop","");if(alive)Require(worker.WaitForExit(2000),"fixture cleanup");
                        Require(broker?!belongs&&alive:belongs&&!alive,"unexpected lifetime");
                    }
                }finally{if(job!=IntPtr.Zero)CloseHandle(job);if(child.Thread!=IntPtr.Zero)CloseHandle(child.Thread);if(child.Process!=IntPtr.Zero)CloseHandle(child.Process);}
            }
            log.WriteLine("PASS: shell broker fixture survives command job cleanup; direct child does not");
        }return 0;
    }catch(Exception e){File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"lifetime-error.txt"),e.ToString());return 1;}}
}
