using System;
using PSAICanvas;
class GenerationProgressTests {
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    static void Main(){
        for(int count=1;count<=4;count++){
            var p=new GenerationProgress();p.Start(count);int last=0;
            Check(p.Percent==0,"batch "+count+" starts at zero");
            p.Complete("capture");p.Complete("prepare");
            int waiting=p.Percent;System.Threading.Thread.Sleep(30);
            Check(p.Percent==waiting,"API waiting time does not invent progress");
            for(int i=1;i<=count;i++){
                foreach(string step in new[]{"response","compose","save","load"}){
                    p.Complete(step,i);int done=p.Done;p.Complete(step,i);
                    Check(p.Done==done && p.Percent>=last && (p.Percent<100 || i==count && step=="load"),"batch "+count+" image "+i+" "+step+" counts once and never completes early");last=p.Percent;
                }
            }
            Check(p.Percent==100,"all images loaded completes batch "+count);
            string old=p.Id;p.Start(1);Check(p.Id!=old && p.Percent==0,"new task resets progress identity");
        }
        var reordered=new GenerationProgress();reordered.Start(2);reordered.Complete("capture");reordered.Complete("prepare");
        foreach(int i in new[]{1,2})foreach(string step in new[]{"response","compose","save"})reordered.Complete(step,i);
        Check(reordered.Percent==80,"saved batch remains incomplete until Photoshop loads both images");
        reordered.Complete("load",2);Check(reordered.Percent==90,"out of order placement advances one image");
        reordered.Complete("load",1);Check(reordered.Percent==100,"delayed placement finishes progress");
        var partial=new GenerationProgress();partial.Start(2);partial.Complete("capture");partial.Complete("prepare");
        foreach(string step in new[]{"response","compose","save"})partial.Complete(step,1);
        partial.Fail(2);partial.Fail(2);
        Check(partial.Percent==90 && partial.Failed==1,"terminal failure resolves only its own work and leaves saved sibling pending");
        partial.Complete("load",1);
        Check(partial.Percent==100 && partial.Failed==1,"late placement finishes a partial batch without hiding its failure");
        partial.Start(1);Check(partial.Failed==0 && partial.Percent==0,"next batch clears prior failure state");
        for(int resolved=1;resolved<=4;resolved++) {
            var detected=new GenerationProgress();detected.Start(4);
            Check(detected.Done==0 && detected.Percent==0,"range detection leaves progress at zero before resolving count "+resolved);
            if(resolved!=4)detected.Start(resolved);
            detected.Complete("capture");detected.Complete("prepare");
            Check(detected.Total==2+4*resolved && detected.Done==2 && detected.Percent>0,"resolved count "+resolved+" advances capture and prepare against the final total");
        }
    }
}
