using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace PSAICanvas {
internal enum PhotoshopDiagnosticOperation { Auto, Placement, Indicator }
internal enum PhotoshopDiagnosticStage {
    GateAcquired, Connected, FloatingReady, GuardReady, ScriptBegin,
    ScriptComplete, GuardLeaseReleased, Decoded, CleanupComplete,
    DocumentsChecked, PreparationBegin, PreparationComplete, SessionValidated,
    PlacementBegin, PlacementComplete, ResultSaved
}
// No scripts, prompts, paths, credentials or image bytes enter this log.
internal sealed class PhotoshopDiagnostics : IDisposable {
    readonly string folder,id,operation;
    readonly Stopwatch elapsed=Stopwatch.StartNew();
    readonly List<string> stages=new List<string>();
    static readonly object writeGate=new object();
    long previousStageMs;
    bool disposed;
    string state="interrupted";
    internal PhotoshopDiagnostics(PhotoshopDiagnosticOperation kind=PhotoshopDiagnosticOperation.Auto){
        folder=Environment.GetEnvironmentVariable("RECAST_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RECAST");
        id=Guid.NewGuid().ToString("N").Substring(0,8);
        if(kind==PhotoshopDiagnosticOperation.Indicator){operation="CanvasIndicator";return;}
        var frame=new StackTrace(false).GetFrames().Select(f=>f.GetMethod()).FirstOrDefault(m=>m.DeclaringType!=null && m.DeclaringType.Namespace=="PSAICanvas" && m.DeclaringType!=typeof(Photoshop) && m.DeclaringType!=typeof(PhotoshopDiagnostics) && !(m.DeclaringType==typeof(FillCapture) && (m.Name=="Run" || m.Name=="RunSnapshot")));
        operation=kind==PhotoshopDiagnosticOperation.Placement?"Placement":frame==null?"script":frame.DeclaringType.Name+"."+frame.Name;
        // Buffer one final record; never fsync just to begin a read-only poll.
    }
    // Fixed enum labels only. Buffer stages until disposal: no disk flush in
    // the middle of a COM transaction and no script/error/image data in traces.
    internal void Stage(PhotoshopDiagnosticStage stage){
        if(disposed)throw new ObjectDisposedException("PhotoshopDiagnostics");
        if(!Enum.IsDefined(typeof(PhotoshopDiagnosticStage),stage))throw new ArgumentOutOfRangeException("stage");
        long now=elapsed.ElapsedMilliseconds;
        stages.Add("stage="+stage+" stageMs="+(now-previousStageMs)+" elapsedMs="+now);
        previousStageMs=now;
    }
    internal void Complete(){state="complete";}
    internal void Failed(){state="failed";}
    internal void Deferred(){state="deferred";}
    void Write(string value){
        try{
            lock(writeGate){
            Directory.CreateDirectory(folder);string path=Path.Combine(folder,"photoshop-operations.log");
            if(File.Exists(path) && new FileInfo(path).Length>256*1024)File.Copy(path,path+".previous",true);
            if(File.Exists(path) && new FileInfo(path).Length>256*1024)File.WriteAllText(path,"");
            using(var file=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.ReadWrite))using(var writer=new StreamWriter(file)){
                var processes=Process.GetProcessesByName("Photoshop");
                try{writer.WriteLine(DateTime.Now.ToString("s")+" "+id+" "+operation+" "+value+" elapsedMs="+elapsed.ElapsedMilliseconds+" ps="+string.Join(",",processes.Select(p=>p.Id.ToString()).ToArray()));writer.Flush();}
                finally{foreach(var process in processes)process.Dispose();}
            }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public void Dispose(){if(disposed)return;disposed=true;Write(string.Join(" ",stages.ToArray())+" "+state);}
}
}
