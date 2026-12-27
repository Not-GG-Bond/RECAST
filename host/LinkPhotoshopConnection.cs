using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PSAICanvas {
internal sealed class LinkPhotoshopConnection {
    const string DefaultProgId="Photoshop.Application";
    readonly int processId;
    readonly DateTime processStart;
    readonly string executable;

    internal LinkPhotoshopConnection(string expectedSession){
        using(var process=AcquireSingleRunning()){
            processId=process.Id;
            processStart=process.StartTime;
            if(!string.IsNullOrEmpty(expectedSession) && expectedSession!=processId+"/"+processStart.ToUniversalTime().Ticks)
                throw new InvalidOperationException("Photoshop 会话已变化，请重新接收。");
            executable=process.MainModule.FileName;
        }
    }

    static InvalidOperationException Changed(){
        return new InvalidOperationException("请只运行一个 Photoshop 实例，再重新接收图片。");
    }

    internal static T SingleLive<T>(IEnumerable<T> candidates,Func<T,bool> confirmedExited) where T : class {
        T live=null;
        foreach(var candidate in candidates){
            bool exited;
            try{exited=confirmedExited(candidate);}
            catch{throw Changed();}
            if(exited)continue;
            if(live!=null)throw Changed();
            live=candidate;
        }
        if(live==null)throw Changed();
        return live;
    }

    internal static Process AcquireSingleRunning(){
        var processes=Process.GetProcessesByName("Photoshop");
        Process chosen=null;
        try{
            chosen=SingleLive(processes,p=>p.HasExited);
            return chosen;
        }finally{
            foreach(var process in processes)if(!object.ReferenceEquals(process,chosen))process.Dispose();
        }
    }

    internal void VerifyCurrent(){
        using(var process=AcquireSingleRunning()){
            if(process.Id!=processId || process.StartTime!=processStart)throw Changed();
        }
    }

    internal static bool MatchesServer(string command,string executable){
        if(string.IsNullOrWhiteSpace(command) || string.IsNullOrEmpty(executable))return false;
        string value=Environment.ExpandEnvironmentVariables(command).Trim();
        return StartsWithExecutable(value,executable) || StartsWithExecutable(value,"\""+executable+"\"");
    }

    static bool StartsWithExecutable(string command,string token){
        return command.StartsWith(token,StringComparison.OrdinalIgnoreCase)
            && (command.Length==token.Length || char.IsWhiteSpace(command[token.Length]));
    }

    static string ReadDefault(RegistryKey classes,string subKey){
        using(var key=classes.OpenSubKey(subKey))return key==null?null:key.GetValue(null) as string;
    }

    IEnumerable<string> RegisteredCandidates(RegistryKey classes){
        yield return DefaultProgId;
        foreach(string name in classes.GetSubKeyNames())
            if(name.StartsWith(DefaultProgId+".",StringComparison.OrdinalIgnoreCase))yield return name;
    }

    internal object Bind(){
        VerifyCurrent();
        COMException unavailable=null;
        var seen=new HashSet<Guid>();
        using(var classes=RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot,RegistryView.Registry64)){
            foreach(string progId in RegisteredCandidates(classes)){
                Guid classId;
                if(!Guid.TryParse(ReadDefault(classes,progId+@"\CLSID"),out classId) || !seen.Add(classId))continue;
                if(!MatchesServer(ReadDefault(classes,@"CLSID\"+classId.ToString("B")+@"\LocalServer32"),executable))continue;
                // GetActiveObject only attaches to the running object table.
                // Do not start a different installed version via COM activation.
                try{return Marshal.GetActiveObject(progId);}
                catch(COMException error){
                    if(unchecked((uint)error.ErrorCode)!=0x800401E3)throw;
                    unavailable=error;
                }
            }
        }
        if(unavailable!=null)throw unavailable;
        throw new InvalidOperationException("找不到当前 Photoshop 版本的自动化接口，未接收或插入图片。");
    }
}
}
