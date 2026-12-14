using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PSAICanvas;
class GenerationBatchTests {
    static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static void Main(){Run().GetAwaiter().GetResult();}
    static async Task Run(){
        foreach(int count in new[]{1,2,3,4}) {
            var saved=new List<int>();
            await GenerationBatch.Run(count,async(index,token)=>{await Task.Yield();saved.Add(index);},CancellationToken.None);
            Check(saved.Count==count && saved[0]==1 && saved[count-1]==count,"exact sequential independent requests: "+count);
        }
        foreach(string invalid in new[]{"0","5","-1","1.5","invalid"}) {
            bool rejected=false;try{GenerationBatch.Count(invalid);}catch{rejected=true;}Check(rejected,"reject invalid count: "+invalid);
        }
        var streamed=new List<int>();var started=new List<int>();
        var gates=new[]{new TaskCompletionSource<bool>(),new TaskCompletionSource<bool>(),new TaskCompletionSource<bool>()};
        Task stream=GenerationBatch.Run(3,async(index,token)=>{started.Add(index);await gates[index-1].Task;streamed.Add(index);},CancellationToken.None);
        Check(started.Count==1 && streamed.Count==0 && !stream.IsCompleted,"three-variant batch awaits the first independent request");
        for(int i=0;i<3;i++){
            gates[i].SetResult(true);
            for(int wait=0;wait<100 && (streamed.Count<i+1 || (i<2 && started.Count<i+2));wait++)await Task.Delay(1);
            Check(streamed.Count==i+1 && streamed[i]==i+1,"three-variant result is delivered before the batch completes: "+(i+1));
            if(i<2)Check(started.Count==i+2 && !stream.IsCompleted,"three-variant requests stay sequential while saved results are available");
        }
        await stream;
        var completed=new List<int>();int submitted=0;
        try{await GenerationBatch.Run(4,(index,token)=>{submitted++;if(index==3)throw new Exception("mock failure");completed.Add(index);return Task.FromResult(true);},CancellationToken.None);}catch(Exception ex){Check(ex.Message=="mock failure","original request failure preserved");}
        Check(submitted==3 && completed.Count==2,"failure keeps saved variants and never submits later requests");
        completed.Clear();submitted=0;
        try{await GenerationBatch.Run(3,(index,token)=>{submitted++;if(index==2)throw new Exception("three-result failure");completed.Add(index);return Task.FromResult(true);},CancellationToken.None);}catch(Exception ex){Check(ex.Message=="three-result failure","three-variant request failure preserves the original error");}
        Check(submitted==2 && completed.Count==1 && completed[0]==1,"three-variant failure preserves the first saved result and never submits the third");
        foreach(int count in new[]{3,4})using(var cts=new CancellationTokenSource()){
            submitted=0;
            try{await GenerationBatch.Run(count,(index,token)=>{submitted++;cts.Cancel();return Task.FromResult(true);},cts.Token);}catch(OperationCanceledException){}
            Check(submitted==1,"cancel does not submit remaining variants: "+count);
        }
        using(var cts=new CancellationTokenSource()){
            submitted=0;cts.Cancel();
            try{await GenerationBatch.Run(3,(index,token)=>{submitted++;return Task.FromResult(true);},cts.Token);}catch(OperationCanceledException){}
            Check(submitted==0,"a cancelled three-variant batch submits no API requests");
        }
        await ParallelRequests();
    }
    static async Task Eventually(Func<bool> ready){for(int wait=0;wait<3000;wait++){if(ready())return;await Task.Delay(1);}throw new Exception("parallel batch test timed out");}
    static async Task ParallelRequests(){
        foreach(int count in new[]{1,2,3,4}){
            int started=0,saved=0;var release=new TaskCompletionSource<bool>();
            Task batch=GenerationBatch.Run(count,async(index,token)=>{started++;await release.Task;return index;},(index,value,token)=>{Check(index==value,"parallel request retains variant identity: "+count+"/"+index);saved++;return Task.FromResult(true);},CancellationToken.None);
            Check(started==count && saved==0 && !batch.IsCompleted,"all independent requests start before the first result: "+count);
            release.SetResult(true);await batch;Check(saved==count,"all parallel results are consumed exactly once: "+count);
        }
        var gates=new[]{new TaskCompletionSource<int>(),new TaskCompletionSource<int>(),new TaskCompletionSource<int>(),new TaskCompletionSource<int>()};
        var consumerGate=new TaskCompletionSource<bool>();var order=new List<int>();int active=0,maximum=0,finished=0;
        Task streaming=GenerationBatch.Run(4,(index,token)=>gates[index-1].Task,async(index,value,token)=>{
            active++;maximum=Math.Max(maximum,active);order.Add(index);Check(value==index*10,"completion queue preserves the original image identity: "+index);
            if(index==2)await consumerGate.Task;active--;finished++;
        },CancellationToken.None);
        gates[1].SetResult(20);await Eventually(()=>order.Count==1);
        Check(order[0]==2 && finished==0 && !streaming.IsCompleted,"a later-numbered result streams immediately while other API calls are still running");
        gates[3].SetResult(40);gates[0].SetResult(10);gates[2].SetResult(30);
        Check(order.Count==1 && maximum==1,"completed API calls cannot overlap a blocked native result consumer");
        consumerGate.SetResult(true);await streaming;
        Check(string.Join(",",order)=="2,4,1,3" && maximum==1 && finished==4,"queued results retain actual completion order and native work remains serialized");
        foreach(bool consumerFailure in new[]{false,true}){
            var delivered=new List<int>();int requests=0;GenerationBatchException failure=null;
            try{
                await GenerationBatch.Run(4,(index,token)=>{requests++;if(index==2 && !consumerFailure)throw new Exception("request failure");return Task.FromResult(index);},(index,value,token)=>{if(index==2 && consumerFailure)throw new Exception("consume failure");delivered.Add(index);return Task.FromResult(true);},CancellationToken.None);
            }catch(GenerationBatchException ex){failure=ex;}
            Check(requests==4 && delivered.Count==3 && delivered.Contains(1)&&delivered.Contains(3)&&delivered.Contains(4),"one "+(consumerFailure?"consumer":"API")+" failure does not prevent other successful variants from being saved");
            Check(failure!=null && failure.FailedIndices.Length==1 && failure.FailedIndices[0]==2 && failure.Message.Contains(consumerFailure?"consume failure":"request failure"),"batch error identifies the failed variant after preserving siblings");
        }
        GenerationBatchException several=null;int successful=0;
        try{await GenerationBatch.Run(4,(index,token)=>{if(index==1 || index==3)throw new Exception("failure "+index);return Task.FromResult(index);},(index,value,token)=>{successful++;return Task.FromResult(true);},CancellationToken.None);}catch(GenerationBatchException ex){several=ex;}
        Check(successful==2 && several!=null && several.FailedIndices.Length==2 && several.Message.Contains("failure 1")&&several.Message.Contains("failure 3"),"multiple independent request failures are observed and reported after all successes");
        using(var stop=new CancellationTokenSource()){
            int started=0,cancelled=0,consumed=0;Task cancelledBatch=GenerationBatch.Run(4,async(index,token)=>{started++;try{await Task.Delay(10000,token);return index;}catch(OperationCanceledException){Interlocked.Increment(ref cancelled);throw;}},(index,value,token)=>{consumed++;return Task.FromResult(true);},stop.Token);
            Check(started==4,"cancellation test has four real in-flight waits");stop.Cancel();bool observed=false;try{await cancelledBatch;}catch(OperationCanceledException){observed=true;}
            Check(observed && cancelled==4 && consumed==0,"user cancellation reaches and observes every submitted request without later native work");
        }
        using(var stop=new CancellationTokenSource()){
            int started=0;stop.Cancel();bool cancelled=false;
            try{await GenerationBatch.Run(4,(index,token)=>{started++;return Task.FromResult(index);},(index,value,token)=>Task.FromResult(true),stop.Token);}catch(OperationCanceledException){cancelled=true;}
            Check(cancelled && started==0,"a pre-cancelled parallel batch submits no network calls");
        }
    }
}
