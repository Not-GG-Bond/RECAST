using System;
using System.Collections.Generic;

namespace PSAICanvas {
// Counts resolved work, never elapsed time or an invented server percentage.
public sealed class GenerationProgress {
    readonly HashSet<string> completed=new HashSet<string>();
    readonly HashSet<int> failed=new HashSet<int>();
    public string Id { get; private set; }
    public int Total { get; private set; }
    public int Done { get { return completed.Count; } }
    public int Failed { get { return failed.Count; } }
    public int Percent { get { return Total==0?0:Done*100/Total; } }
    public void Start(int count) {
        if(count<1 || count>4)throw new ArgumentOutOfRangeException("count");
        Id=Guid.NewGuid().ToString("N");Total=2+4*count;completed.Clear();failed.Clear();
    }
    public void Complete(string step,int index=0) {
        bool shared=step=="capture" || step=="prepare";
        if(Total==0 || (!shared && step!="response" && step!="compose" && step!="save" && step!="load") || (shared?index!=0:index<1 || index>(Total-2)/4))throw new ArgumentException("Invalid generation milestone.");
        completed.Add(step+":"+index);
    }
    // A submitted task may yield a fixed group of up to four candidates.
    // Preserve completed capture/preparation work when that group is expanded.
    public void IncludeCandidates(int count) {
        if(Total==0 || count<(Total-2)/4 || count>16)throw new ArgumentOutOfRangeException("count");
        Total=2+4*count;
    }
    public void Fail(int index) {
        if(Total==0 || index<1 || index>(Total-2)/4)throw new ArgumentException("Invalid failed variant.");
        failed.Add(index);
        // A terminal error resolves this variant's remaining stages. The UI
        // reports failures separately; 100% must not imply all images loaded.
        foreach(string step in new[]{"response","compose","save","load"})Complete(step,index);
    }
}
}
