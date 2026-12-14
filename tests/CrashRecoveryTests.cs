using System;
using System.Threading;
using PSAICanvas;

class CrashRecoveryTests {
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static void Main(){try{
        var session=new PhotoshopSessionLifetime();
        Check(session.Observe("") && session.Observe("100/first"),"startup may wait for the first Photoshop session");
        Check(session.Observe("100/first"),"ordinary ticks keep the same Photoshop session alive");
        Check(!session.Observe("") && !session.Observe("100/first"),"a closed Photoshop session can never revive its old native window");
        session=new PhotoshopSessionLifetime();session.Observe("100/first");
        Check(!session.Observe("101/second"),"a fast crash and restart without an empty process snapshot retires the old host");
        session=new PhotoshopSessionLifetime();session.Observe("100/first");
        Check(!session.Observe("100/second"),"a reused Windows PID is identified by Photoshop start time");
        Check(!PhotoshopScriptGate.Executing,"script gate starts idle");
        using(var outer=new PhotoshopScriptGate()){
            Check(PhotoshopScriptGate.Executing,"outer script owns the gate");
            bool rejected=false;try{using(var nested=new PhotoshopScriptGate()){} }catch(PhotoshopBusyException){rejected=true;}
            Check(rejected && PhotoshopScriptGate.Executing,"nested STA script is deferred without releasing the outer script gate");
            bool workerRejected=false;var worker=new Thread(delegate(){try{using(var nested=new PhotoshopScriptGate()){} }catch(PhotoshopBusyException){workerRejected=true;}});worker.Start();worker.Join();
            Check(workerRejected && PhotoshopScriptGate.Executing,"a concurrent script cannot enter the Photoshop temporary document");
        }
        Check(!PhotoshopScriptGate.Executing,"script gate releases on completion");
        try{using(var gate=new PhotoshopScriptGate())throw new Exception("test");}catch(Exception){}
        Check(!PhotoshopScriptGate.Executing,"script gate releases after a failed script");
        var final=new PhotoshopScriptGate();final.Dispose();using(var next=new PhotoshopScriptGate()){final.Dispose();Check(PhotoshopScriptGate.Executing,"double disposal cannot release a newer operation's gate");}
    }catch(Exception ex){Console.WriteLine("FAIL: "+ex.Message);Environment.ExitCode=1;}}
}
