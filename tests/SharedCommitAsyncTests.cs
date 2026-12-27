using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

// Only the Photoshop boundary and display guard are faked. The production
// BatchLayer async method, file replacement, sharing retries and JSON run here.
// No window, COM connection or Photoshop process is created.
namespace PSAICanvas {
public sealed class PhotoshopRedrawScope:IDisposable {
    public static int Active;
    public static IDisposable Begin(){Active++;return new PhotoshopRedrawScope();}
    public void Dispose(){Active--;}
}
public static partial class Photoshop {
    public static Func<string,object> Handler;
    static object RunWithoutRedraw(string script){using(PhotoshopRedrawScope.Begin())return Handler(script);}
}
}
class SharedCommitAsyncTests {
    sealed class Pump:SynchronizationContext {
        readonly ConcurrentQueue<Action> queue=new ConcurrentQueue<Action>();
        public int Heartbeats;
        public override void Post(SendOrPostCallback cb,object state){queue.Enqueue(()=>cb(state));}
        public void Until(Task task,int limit=4000){
            var timer=Stopwatch.StartNew();
            while(!task.IsCompleted){
                Action work;while(queue.TryDequeue(out work))work();Heartbeats++;
                if(timer.ElapsedMilliseconds>limit)throw new Exception("Continuation did not resume on STA pump");
                Thread.Sleep(2);
            }
        }
    }
    static int passed,owner,calls,expectedGuard=1;
    static string folder,image,container,pending,fail;
    static bool noCommit;
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);passed++;}
    static string Variable(string script,string key){return Json.Serializer().Deserialize<string>(Regex.Match(script,@"\b"+key+@"=(""(?:\\.|[^""\\])*"")").Groups[1].Value);}
    static Dictionary<string,object> Meta(){return new Dictionary<string,object>{{"layerMode","single"},{"containerFormat","psd-comps"},{"containerFile","batch-variants.psd"},{"containerCompName","AI Fill 2"},{"containerWidth",100},{"containerHeight",60},{"docId",4},{"docName","A"},{"variant",2}};}
    static void Reset(){calls=0;fail="";pending="";noCommit=false;File.WriteAllText(container,"old PSD");File.WriteAllText(image,"generated original");}
    static object Script(string script){
        Check(Thread.CurrentThread.ManagedThreadId==owner && Thread.CurrentThread.GetApartmentState()==ApartmentState.STA,"Photoshop script "+(calls+1)+" stays on originating STA");
        Check(PhotoshopRedrawScope.Active==expectedGuard,"Script has the expected guard lease depth");
        calls++;
        Check(Variable(script,"imagePath")==image && Variable(script,"containerPath")==container && script.Contains("layerId=42,") && script.Contains("displayCompName=\"AI Fill 1\""),"Result file, existing layer and displayed choice remain bound");
        if(calls==1){
            if(fail=="prepare")throw new InvalidOperationException("prepare failed");
            if(noCommit)return new Dictionary<string,object>{{"layerId",42},{"compId",1}};
            pending=Variable(script,"temporaryPath");File.WriteAllText(pending,"new PSD");
            return new Dictionary<string,object>{{"requiresCommit",true}};
        }
        Check(calls==2 && script.StartsWith("var commitReady=true;") && File.ReadAllText(container)=="new PSD","Final script runs once after the atomic replacement");
        if(fail=="apply")throw new InvalidOperationException("apply failed");
        return new Dictionary<string,object>{{"layerId",42},{"compId",2}};
    }
    static Task<int> Start(Dictionary<string,object> meta,CancellationToken token=default(CancellationToken),Func<bool> valid=null){return BatchLayer.ApplyAsync(image,meta,42,new[]{"batch-variants.psd"},true,"AI Fill 1",token,valid);}
    static Exception Error(Task t){try{t.GetAwaiter().GetResult();return null;}catch(Exception e){return e;}}
    [STAThread]static void Main(string[] args){try{
        owner=Thread.CurrentThread.ManagedThreadId;var pump=new Pump();SynchronizationContext.SetSynchronizationContext(pump);
        folder=Path.Combine(Path.GetFullPath(args[0]),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        image=Path.Combine(folder,"result.png");container=Path.Combine(folder,"batch-variants.psd");Photoshop.Handler=Script;
        Reset();var meta=Meta();Task<int> task;
        task=BatchLayer.ApplyAsync(image,meta,0,new[]{"batch-variants.psd"},true,"AI Fill 1",CancellationToken.None,()=>true);
        pump.Until(task);Check(Error(task) is InvalidDataException && calls==0 && File.ReadAllText(container)=="old PSD","Unknown existing PSD is not overwritten by initial placement");
        var timer=Stopwatch.StartNew();
        using(var locked=new FileStream(container,FileMode.Open,FileAccess.Read,FileShare.Read)){
            task=Start(meta);Check(!task.IsCompleted && timer.ElapsedMilliseconds<180,"Locked PSD yields control before bounded disk retries finish");
            Check(PhotoshopRedrawScope.Active==0,"No screenshot guard lease spans the disk wait");
            int postedMessages=0;pump.Post(_=>postedMessages++,null);
            var heartbeat=Task.Delay(120);pump.Until(heartbeat);
            Console.WriteLine("OBSERVED: locked wait taskComplete="+task.IsCompleted+" heartbeats="+pump.Heartbeats+" calls="+calls+" elapsed="+timer.ElapsedMilliseconds+" error="+(task.IsCompleted?Convert.ToString(Error(task)):"pending"));
            Check(!task.IsCompleted && postedMessages==1 && calls==1,"STA processes messages while the real file lock remains held");
        }
        pump.Until(task);Check(task.Result==42 && (int)meta["containerCompId"]==2 && calls==2,"Same layer and variant metadata complete after short lock release");
        Check(!File.Exists(pending) && File.ReadAllText(image)=="generated original","Successful commit cleans temporary file and preserves source image");

        Reset();using(var locked=new FileStream(container,FileMode.Open,FileAccess.Read,FileShare.Read)){
            task=Start(Meta());pump.Until(task);Check(Error(task) is IOException && calls==1,"Permanent sharing failure never invokes the final Photoshop script");
        }
        Check(File.ReadAllText(container)=="old PSD" && File.ReadAllText(image)=="generated original" && !File.Exists(pending),"Permanent lock keeps old container and incoming original, removes temporary PSD");

        Reset();using(var cancel=new CancellationTokenSource())using(var locked=new FileStream(container,FileMode.Open,FileAccess.Read,FileShare.Read)){
            task=Start(Meta(),cancel.Token);cancel.Cancel();timer.Restart();pump.Until(task);
            Check(Error(task) is OperationCanceledException && timer.ElapsedMilliseconds<220 && calls==1,"Cancellation interrupts sharing retry without final Photoshop write");
        }
        Check(File.ReadAllText(container)=="old PSD" && !File.Exists(pending),"Cancelled commit preserves old container and removes temporary file");

        Reset();using(var editing=new FileStream(container,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)){
            task=Start(Meta());pump.Until(Task.Delay(75));
            editing.Seek(0,SeekOrigin.End);editing.WriteByte(33);editing.Flush();pump.Until(task);
            Check(Error(task) is InvalidDataException && calls==1,"User edit during sharing retry aborts before final Photoshop script");
        }
        Check(File.ReadAllText(container)=="old PSD!" && !File.Exists(pending),"Concurrent edit is preserved; only the pending file is retired");
        Reset();bool valid=true;using(var locked=new FileStream(container,FileMode.Open,FileAccess.Read,FileShare.Read)){
            task=Start(Meta(),CancellationToken.None,()=>valid);valid=false;
        }
        pump.Until(task);Check(Error(task) is OperationCanceledException && calls==1 && File.ReadAllText(container)=="new PSD","Host/result invalidated during disk phase skips PS but retains committed candidates for retry");

        Reset();using(var cancel=new CancellationTokenSource()){
            cancel.Cancel();bool cancelled=false;try{Start(Meta(),cancel.Token);}catch(OperationCanceledException){cancelled=true;}
            Check(cancelled && calls==0,"Pre-cancelled placement never enters Photoshop");
        }
        Reset();bool invalid=false;try{Start(Meta(),CancellationToken.None,()=>false);}catch(OperationCanceledException){invalid=true;}
        Check(invalid && calls==0,"Invalid initial host/result lease never enters Photoshop");
        Reset();fail="prepare";task=Start(Meta());pump.Until(task);Check(Error(task) is InvalidOperationException && calls==1 && File.ReadAllText(container)=="old PSD","Preparation failure preserves old container and original error");
        Reset();fail="apply";task=Start(Meta());pump.Until(task);Check(Error(task) is InvalidOperationException && calls==2 && File.ReadAllText(container)=="new PSD" && !File.Exists(pending),"Final PS failure retains atomically committed candidates for safe retry");
        Reset();noCommit=true;task=Start(Meta());Check(task.IsCompleted && task.Result==42 && calls==1 && File.ReadAllText(container)=="old PSD","Switching an existing comp does not queue a disk commit");
        Reset();expectedGuard=2;Check(BatchLayer.Apply(image,Meta(),42,new[]{"batch-variants.psd"},true,"AI Fill 1")==42 && calls==2,"Legacy synchronous entry still completes on the same STA");
        Check(PhotoshopRedrawScope.Active==0,"All guard leases released after success, cancellation and failures");
        Console.WriteLine("RESULT: "+passed+" PASS / 0 FAIL");
    }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
}
