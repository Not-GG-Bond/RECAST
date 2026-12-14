using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;

class MoveRepairPreparedRetryTests {
    static int checks,analysis,submits;
    static string profile;
    static byte[] before,after,sourceMask,destinationMask;
    static void Check(bool value,string name){if(!value)throw new Exception(name);checks++;Console.WriteLine("PASS: "+name);}
    static byte[] Png(Color color){using(var b=new Bitmap(4,4))using(var g=Graphics.FromImage(b))using(var s=new MemoryStream()){g.Clear(color);b.Save(s,ImageFormat.Png);return s.ToArray();}}
    static byte[] Mask(int x){using(var b=new Bitmap(4,4))using(var g=Graphics.FromImage(b))using(var s=new MemoryStream()){g.Clear(Color.Black);g.FillRectangle(Brushes.White,x,1,1,2);b.Save(s,ImageFormat.Png);return s.ToArray();}}
    static MoveRepairFrame Frame(bool original){return new MoveRepairFrame{photoshopSession="isolated-session",documentId=17,layerId=original?1:2,width=4,height=4,historyId=original?"before":"after",png=original?before:after,target=new Dictionary<string,object>{{"docId",17},{"sourceLayerId",original?1:2}}};}
    static Task<MoveRepairWork> Prepare(MoveRepairSession session){return session.Prepare(Frame(false),new MoveRepairEvidence{generateRequested=true,operationId=Guid.NewGuid().ToString("N"),beforeHistoryId="before",afterHistoryId="after"},new Dictionary<string,object>{{"imageModel","isolated-model"}},(images,token)=>{analysis++;return Task.FromResult(new MoveRepairAnalysis{matched=true,source="A",destination="B",instruction="repair",sourceMask=sourceMask,destinationMask=destinationMask});},()=>true,CancellationToken.None);}
    static async Task Rejected(Func<Task> action,string name){try{await action();}catch{Check(true,name);return;}throw new Exception(name);}
    static async Task Case(bool cancel){
        var session=MoveRepairSession.Begin(profile,Frame(true));var initial=session.Read();var work=await Prepare(session);int start=submits;
        using(var stop=new CancellationTokenSource()){
            if(cancel)stop.Cancel();
            await Rejected(()=>session.Submit(work,()=>!cancel?false:true,(w,t)=>{submits++;return Task.FromResult(true);},stop.Token),cancel?"cancel before submission is rejected":"changed after identity is rejected before submission");
        }
        Check(submits==start&&!session.Read().submissionStarted,"no provider call or uncertain submission recorded");
        var reopened=MoveRepairSession.Open(profile,session.Id);int analyzed=analysis;
        var retry=await Prepare(reopened);
        Check(analysis==analyzed+1&&reopened.Read().state=="prepared","explicit caller Prepare can retry an unsubmitted prepared session");
        Check(retry.beforeImage==work.beforeImage&&reopened.Read().beforeSha256==initial.beforeSha256&&reopened.Read().beforeHistoryId=="before","retry retains original before image and history");
        await reopened.Submit(retry,()=>true,(w,t)=>{submits++;return Task.FromResult(true);},CancellationToken.None);
        Check(submits==start+1&&reopened.Read().state=="generated","retry submits exactly once with valid current target");
        await Rejected(()=>Prepare(reopened),"generated session remains non-replayable");
        Check(submits==start+1,"generated retry rejection cannot generate again");
    }
    static async Task Run(){
        await Case(true);await Case(false);
        var session=MoveRepairSession.Begin(profile,Frame(true));var work=await Prepare(session);int start=submits;
        await Rejected(()=>session.Submit(work,()=>true,(w,t)=>{submits++;throw new IOException("ack lost");},CancellationToken.None),"provider failure after boundary remains unknown");
        var reopened=MoveRepairSession.Open(profile,session.Id);
        Check(reopened.Read().submissionStarted&&reopened.Read().state=="generation-unknown","unknown remote submission is durable");
        await Rejected(()=>Prepare(reopened),"unknown generation cannot be prepared again");
        await Rejected(()=>reopened.Submit(work,()=>true,(w,t)=>{submits++;return Task.FromResult(true);},CancellationToken.None),"unknown generation cannot be submitted again");
        Check(submits==start+1,"unknown recovery never calls provider again");
        var live=MoveRepairSession.Begin(profile,Frame(true));var ready=await Prepare(live);var gate=new TaskCompletionSource<bool>();
        var running=live.Submit(ready,()=>true,(w,t)=>gate.Task,CancellationToken.None);
        await Rejected(()=>Task.Run(()=>MoveRepairSession.Open(profile,live.Id)),"live submission lease cannot be reopened to bypass boundary");
        gate.SetResult(true);await running;
        Check(live.Read().state=="generated","live submission completes without retry corruption");
    }
    static void Main(){profile=Path.Combine(Path.GetTempPath(),"move-prepared-retry-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(profile);before=Png(Color.Red);after=Png(Color.Green);sourceMask=Mask(0);destinationMask=Mask(2);
        try{Run().GetAwaiter().GetResult();Console.WriteLine("Checks: "+checks+"; no Photoshop, network, window or user profile.");}
        catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}finally{Directory.Delete(profile,true);}
    }
}
