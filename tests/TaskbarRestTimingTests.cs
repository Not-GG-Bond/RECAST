using System;
using PSAICanvas;

class TaskbarRestTimingTests {
    static int passed;
    static void Check(bool value,string name){if(!value)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
    static void Main(){
        Check(TaskbarRestPolicy.StartCompact(true,false,false),"auto-rest starts directly in capsule");
        Check(!TaskbarRestPolicy.StartCompact(false,false,false),"manual opt-out stays expanded");
        Check(!TaskbarRestPolicy.StartCompact(true,true,false),"pinned composer stays expanded");
        Check(!TaskbarRestPolicy.StartCompact(true,false,true),"restored settings stay visible");
        Check(TaskbarRestPolicy.Protect(true,false,false,9999),"hover keeps composer open");
        Check(TaskbarRestPolicy.Protect(false,true,false,9999),"menu interaction stays open");
        Check(TaskbarRestPolicy.Protect(false,false,true,1500),"typing grace even with pointer outside");
        Check(!TaskbarRestPolicy.Protect(false,false,true,8000),"stale focus no longer pins composer");
        Check(!TaskbarRestPolicy.Protect(false,false,false,0),"moving across Photoshop panels counts as leaving");
        Check(!TaskbarRestPolicy.Protect(true,false,true,12000),"stationary pointer eventually allows auto rest");
        Check(TaskbarRestPolicy.Protect(false,true,true,30000),"active IME stays protected");
        double clock=0;var policy=new TaskbarRestPolicy(()=>clock);
        Check(!policy.Observe(false),"leaving starts a fresh idle dwell");
        clock=499;Check(!policy.Observe(false),"idle delay does not begin early");
        clock=500;Check(policy.Observe(false),"collapse is eligible at 500ms");
        foreach(var guard in new[]{"input/IME focus","pointer inside","close button","reference popup/menu","settings","drag","resize","update","hidden window"}){
            clock+=100;Check(!policy.Observe(true),guard+" cancels pending dwell");
            clock+=10000;Check(!policy.Observe(true),guard+" stays protected during long operation");
            clock+=50;Check(!policy.Observe(false),guard+" release starts fresh");
            clock+=499;Check(!policy.Observe(false),guard+" release retains grace period");
            clock+=1;Check(policy.Observe(false),guard+" release collapses at new deadline");
        }
        for(int i=0;i<100;i++){
            policy.Reset();clock+=5;Check(!policy.Observe(false),"restore starts fresh "+i);
            clock+=450;Check(!policy.Observe(false),"short leave stays open "+i);
            Check(!policy.Observe(true),"return cancels previous leave "+i);
            clock+=200;Check(!policy.Observe(false),"return cannot trigger old deadline "+i);
        }
        Console.WriteLine("RESULT "+passed+" PASS, 0 FAIL");
    }
}
