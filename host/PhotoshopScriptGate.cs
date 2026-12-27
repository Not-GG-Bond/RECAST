using System;
using System.Threading;

namespace PSAICanvas {
// STA message pumping can re-enter the host while a synchronous COM script is
// using temporary documents. Nested Photoshop scripts must be deferred.
public sealed class PhotoshopScriptGate : IDisposable {
    static int executing;
    // Synchronous COM scripts only. Never own this thread-affine mutex across an await.
    internal const string SharedName=@"Local\DesignFlow.Link.Photoshop.Script.v1";
    Mutex shared;
    bool disposed;
    public static bool Executing {get{return Thread.VolatileRead(ref executing)!=0;}}
    public PhotoshopScriptGate() {
        if(Interlocked.CompareExchange(ref executing,1,0)!=0)
            throw new PhotoshopBusyException(new InvalidOperationException("Photoshop script already running"));
        try {
            shared=new Mutex(false,SharedName);
            try {
                if(!shared.WaitOne(0))throw new PhotoshopBusyException(new InvalidOperationException("Photoshop script already running in another client"));
            } catch(AbandonedMutexException) {
                // The owner died mid-script. Do not execute this request as a retry.
                shared.ReleaseMutex();
                throw new PhotoshopOutcomeUnknownException();
            }
        } catch {
            if(shared!=null)shared.Dispose();
            Interlocked.Exchange(ref executing,0);throw;
        }
    }
    public void Dispose(){
        if(disposed)return;disposed=true;
        try{shared.ReleaseMutex();}finally{shared.Dispose();Interlocked.Exchange(ref executing,0);}
    }
}
}
