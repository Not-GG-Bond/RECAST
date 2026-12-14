using System;
using System.Threading;

namespace PSAICanvas {
// STA message pumping can re-enter the host while a synchronous COM script is
// using temporary documents. Nested Photoshop scripts must be deferred.
public sealed class PhotoshopScriptGate : IDisposable {
    static int executing;
    bool disposed;
    public static bool Executing {get{return Thread.VolatileRead(ref executing)!=0;}}
    public PhotoshopScriptGate() {
        if(Interlocked.CompareExchange(ref executing,1,0)!=0)
            throw new PhotoshopBusyException(new InvalidOperationException("Photoshop script already running"));
    }
    public void Dispose(){if(disposed)return;disposed=true;Interlocked.Exchange(ref executing,0);}
}
}
