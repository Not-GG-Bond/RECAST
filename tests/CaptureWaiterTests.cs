using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;
class CaptureWaiterTests {
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static void Main(){Test().GetAwaiter().GetResult();}
    static async Task Test(){
        int attempts=0,notices=0;
        string result=await CaptureWaiter.Capture(()=>{if(++attempts<3)throw new PhotoshopBusyException(null);return "committed canvas";},()=>CaptureAccess.Ready,text=>notices++,CancellationToken.None,1);
        Check(result=="committed canvas" && attempts==3 && notices==2,"pending crop resumes the same request after Photoshop becomes ready");
        attempts=0;int commits=0;
        result=await CaptureWaiter.Capture(()=>{if(++attempts<4)throw new PhotoshopBusyException(null);return "new crop canvas";},()=>CaptureAccess.Ready,text=>{},CancellationToken.None,1,()=>{commits++;return true;});
        Check(result=="new crop canvas" && commits==1 && attempts==4,"successful crop confirmation is dispatched once; capture waits for committed geometry");
        attempts=0;commits=0;int frames=0;
        result=await CaptureWaiter.Capture(()=>{attempts++;Check(frames>=4,"read only after native preview exits");return "new";},()=>CaptureAccess.Ready,text=>frames++,CancellationToken.None,1,()=>{commits++;return true;},()=>frames<4);
        Check(commits==1 && attempts==1,"preflight commits once before any capture, even on slow previews");
        attempts=commits=frames=0;
        result=await CaptureWaiter.Capture(()=>{attempts++;return "new";},()=>frames<2?CaptureAccess.InputHeld:CaptureAccess.Ready,text=>frames++,CancellationToken.None,1,()=>{Check(frames>=2,"never dispatch while dragging");commits++;return true;},()=>frames<3);
        Check(attempts==1 && commits==1,"resume on release");
        attempts=0;commits=0;CaptureAccess afterBusy=CaptureAccess.Ready;
        result=await CaptureWaiter.Capture(()=>{if(++attempts==1){afterBusy=CaptureAccess.Dialog;throw new PhotoshopBusyException(null);}return "safe canvas";},()=>afterBusy,text=>afterBusy=CaptureAccess.Ready,CancellationToken.None,1,()=>{commits++;return true;});
        Check(commits==0 && result=="safe canvas","a dialog appearing after the busy call prevents crop confirmation");
        attempts=0;bool failed=false;
        try{await CaptureWaiter.Capture<int>(()=>{attempts++;throw new InvalidOperationException("capture script failed");},()=>CaptureAccess.Ready,text=>{},CancellationToken.None,1);}catch(InvalidOperationException){failed=true;}
        Check(failed && attempts==1,"capture script failures are surfaced without retrying mutations");
        foreach(var state in new[]{CaptureAccess.OtherApp,CaptureAccess.DifferentDocument,CaptureAccess.Dialog,CaptureAccess.InputHeld}) {
            attempts=0;notices=0;commits=0;CaptureAccess current=state;
            result=await CaptureWaiter.Capture(()=>{attempts++;return "original document";},()=>current,text=>{notices++;current=CaptureAccess.Ready;},CancellationToken.None,1,()=>{commits++;return true;});
            Check(result=="original document" && notices==1 && attempts==1 && commits==0,"capture waits without confirming anything: "+state);
        }
        attempts=0;bool cancelled=false;
        using(var cts=new CancellationTokenSource()) {
            try{await CaptureWaiter.Capture<int>(()=>{attempts++;throw new PhotoshopBusyException(null);},()=>CaptureAccess.Ready,text=>cts.Cancel(),cts.Token,1);}catch(OperationCanceledException){cancelled=true;}
        }
        Check(cancelled && attempts==1,"waiting crop can be cancelled before any image is submitted");
        Check(Photoshop.IsRejectedCall(new COMException("",unchecked((int)0x80010001))) && Photoshop.IsRejectedCall(new COMException("",unchecked((int)0x8001010A))) && !Photoshop.IsRejectedCall(new COMException("",unchecked((int)0x80004005))),"only COM rejected-call errors qualify for safe retry");
    }
}
