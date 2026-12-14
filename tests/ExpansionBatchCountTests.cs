using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PSAICanvas;

class ExpansionBatchCountTests {
    static int passes;
    static void Check(bool condition,string label) {
        if(!condition)throw new Exception(label);
        passes++;Console.WriteLine("PASS: "+label);
    }
    static void Throws(Action action,string label) {
        bool failed=false;try{action();}catch{failed=true;}
        Check(failed,label);
    }
    static async Task Eventually(Func<bool> predicate,string label) {
        for(int wait=0;wait<3000;wait++) {
            if(predicate())return;
            await Task.Delay(1);
        }
        throw new Exception("Timed out: "+label);
    }
    static void Main() {
        try { Run().GetAwaiter().GetResult();Console.WriteLine(passes+" PASS, 0 FAIL"); }
        catch(Exception error) { Console.WriteLine("FAIL: "+error);Environment.ExitCode=1; }
    }
    static void Resolve(string request,bool explicitCount,bool expanding,bool workflow,int expected,string label) {
        int result=GenerationBatch.ResolveCount(request,explicitCount,expanding,workflow);
        Check(result==expected,label+" => "+result);
    }
    static async Task Run() {
        // Both transparent auto-expand and manual edge-fill use the same
        // `expanding` policy at this boundary.
        Resolve("1",false,true,false,4,"transparent auto-expand defaults to four results");
        Resolve("3",false,true,false,4,"manual edge-fill defaults to four results");
        foreach(string requested in new[]{"1","2","3","4"})
            Resolve(requested,true,true,false,int.Parse(requested),"explicit expansion count is honored: "+requested);
        Resolve("2",false,false,false,2,"ordinary fill retains its requested count");
        Resolve("3",true,false,false,3,"ordinary fill honors explicit count");
        Resolve("1",true,false,true,4,"skill workflow always uses four results");
        Resolve("2",false,true,true,4,"skill workflow remains four even when expansion is active");
        foreach(string invalid in new[]{null,"","0","5","-1","1.5","invalid"}) {
            string value=invalid;
            Throws(()=>GenerationBatch.ResolveCount(value,false,false,false),"reject invalid result count: "+(value??"null"));
            Throws(()=>GenerationBatch.ResolveCount(value,false,true,false),"expansion does not silently replace invalid count: "+(value??"null"));
            Throws(()=>GenerationBatch.ResolveCount(value,true,false,true),"workflow validates requested count before forcing four: "+(value??"null"));
        }

        Check(!GenerationBatch.IsCountExplicit("1",null),"legacy single result is inferred as not explicitly chosen");
        foreach(string legacy in new[]{"2","3","4"})
            Check(GenerationBatch.IsCountExplicit(legacy,null),"legacy multi-result choice is inferred as explicit: "+legacy);
        Check(GenerationBatch.IsCountExplicit("1",true),"stored explicit flag overrides legacy single-result inference");
        Check(!GenerationBatch.IsCountExplicit("4",false),"stored implicit flag overrides legacy multi-result inference");
        Check(GenerationBatch.ResolveCount("1",GenerationBatch.IsCountExplicit("1",null),true,false)==4,"legacy default-one expands to four");
        Check(GenerationBatch.ResolveCount("3",GenerationBatch.IsCountExplicit("3",null),true,false)==3,"legacy explicit-three remains three during expansion");

        await ResolvedExpansionStreamsFour();
    }
    static async Task ResolvedExpansionStreamsFour() {
        int count=GenerationBatch.ResolveCount("1",false,true,false);
        var gates=Enumerable.Range(0,count).Select(_=>new TaskCompletionSource<int>()).ToArray();
        var completed=new List<int>();var consumed=new List<int>();var sync=new object();int started=0,active=0,maximum=0;
        var firstConsumer=new TaskCompletionSource<bool>();var allowConsumer=new TaskCompletionSource<bool>();
        Task batch=GenerationBatch.Run<int>(count,(index,token)=>{
            started++;
            return gates[index-1].Task.ContinueWith(task=>{
                lock(sync)completed.Add(index);
                return task.GetAwaiter().GetResult();
            },token,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        },async(index,value,token)=>{
            bool first;
            lock(sync){active++;maximum=Math.Max(maximum,active);consumed.Add(index);first=consumed.Count==1;}
            if(value!=index)throw new Exception("Variant identity changed: "+index+"/"+value);
            if(first) {
                firstConsumer.TrySetResult(true);
                await allowConsumer.Task;
            }
            lock(sync)active--;
        },default(System.Threading.CancellationToken));

        Check(started==4 && !batch.IsCompleted,"resolved expansion count starts four independent requests before consuming results");
        gates[2].SetResult(3);
        await Eventually(()=>firstConsumer.Task.IsCompleted,"first result streams during other in-flight requests");
        lock(sync)Check(consumed.Count==1 && consumed[0]==3 && completed.Count==1,"first finished request is consumed immediately without waiting for its siblings");

        foreach(int index in new[]{1,4,2}) {
            gates[index-1].SetResult(index);
            await Eventually(()=>{lock(sync)return completed.Contains(index);},"independent request completes while native result handling is blocked: "+index);
            lock(sync)Check(consumed.Count==1 && active==1,"completed results wait for the single active consumer");
        }
        allowConsumer.SetResult(true);
        await batch;
        lock(sync){
            Check(completed.SequenceEqual(new[]{3,1,4,2}),"fixture completed independent requests in the controlled order");
            Check(consumed.SequenceEqual(completed),"each completed result is consumed promptly in completion order");
            Check(maximum==1 && active==0,"result consumption is serialized even when four requests finish in parallel");
        }
    }
}
