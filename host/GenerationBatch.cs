using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace PSAICanvas {
public static class GenerationBatch {
    public static int Count(string value) {int count;if(!int.TryParse(value,out count) || count<1 || count>4)throw new Exception("生成数量请选择 1、2、3 或 4 张。");return count;}
    public static bool IsCountExplicit(string requestedCount,bool? explicitFlag) {
        int count=Count(requestedCount);
        // Older drafts did not distinguish the default single result from a
        // deliberate choice. Preserve existing multi-result choices.
        return explicitFlag.HasValue?explicitFlag.Value:count!=1;
    }
    public static int ResolveCount(string requestedCount,bool countExplicit,bool expanding,bool workflow) {
        int count=Count(requestedCount);
        return workflow || (expanding && !countExplicit)?4:count;
    }
    public static async Task Run(int count,Func<int,CancellationToken,Task> generate,CancellationToken token) {
        Count(count.ToString());
        if(generate==null)throw new ArgumentNullException("generate");
        // Compatibility for callers whose callback combines network and native
        // Photoshop work. New generation uses the two-phase overload below.
        for(int index=1;index<=count;index++){token.ThrowIfCancellationRequested();await generate(index,token);}
    }
    sealed class Outcome<T> {internal int Index;internal T Value;internal Exception Error;}
    static async Task Produce<T>(int index,Func<int,CancellationToken,Task<T>> request,CancellationToken token,Queue<Outcome<T>> ready,SemaphoreSlim available) {
        var result=new Outcome<T>{Index=index};
        try{token.ThrowIfCancellationRequested();result.Value=await request(index,token).ConfigureAwait(false);}
        catch(Exception ex){result.Error=ex;}
        lock(ready)ready.Enqueue(result);
        available.Release();
    }
    // Submit independent one-image requests together, including models that
    // ignore n. Only the consumer may compose/save/place and it runs one at a
    // time. The queue records actual completion order, even while a previous
    // result is being consumed. Every producer is observed before returning.
    public static async Task Run<T>(int count,Func<int,CancellationToken,Task<T>> request,Func<int,T,CancellationToken,Task> consume,CancellationToken token) {
        Count(count.ToString());
        if(request==null)throw new ArgumentNullException("request");
        if(consume==null)throw new ArgumentNullException("consume");
        token.ThrowIfCancellationRequested();
        using(var stop=CancellationTokenSource.CreateLinkedTokenSource(token))using(var available=new SemaphoreSlim(0,count)) {
            var ready=new Queue<Outcome<T>>();var producers=new Task[count];
            var failedIndices=new List<int>();var errors=new List<Exception>();Exception cancellation=null;
            for(int index=1;index<=count;index++)producers[index-1]=Produce(index,request,stop.Token,ready,available);
            for(int handled=0;handled<count;handled++) {
                // Cancellation also drains and observes all submitted requests.
                // Producers receive the linked token and always enqueue a result.
                await available.WaitAsync();Outcome<T> result;lock(ready)result=ready.Dequeue();
                if(stop.IsCancellationRequested)continue;
                if(result.Error!=null){failedIndices.Add(result.Index);errors.Add(new Exception("第 "+result.Index+" 张："+result.Error.Message,result.Error));continue;}
                try{await consume(result.Index,result.Value,stop.Token);}
                catch(OperationCanceledException ex){cancellation=ex;stop.Cancel();}
                catch(Exception ex){failedIndices.Add(result.Index);errors.Add(new Exception("第 "+result.Index+" 张："+ex.Message,ex));}
            }
            await Task.WhenAll(producers);
            token.ThrowIfCancellationRequested();
            if(cancellation!=null)ExceptionDispatchInfo.Capture(cancellation).Throw();
            if(errors.Count>0)throw new GenerationBatchException(failedIndices.ToArray(),errors.ToArray());
        }
    }
}
public sealed class GenerationBatchException : Exception {
    public int[] FailedIndices {get;private set;}
    internal GenerationBatchException(int[] indices,Exception[] errors):base(MessageFor(errors),errors.Length==1?errors[0]:(Exception)new AggregateException(errors)){FailedIndices=(int[])indices.Clone();}
    static string MessageFor(Exception[] errors){var messages=new string[errors.Length];for(int i=0;i<errors.Length;i++)messages[i]=errors[i].Message;return string.Join("；",messages);}
}
}
