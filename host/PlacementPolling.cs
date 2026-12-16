using System;
using System.Collections.Generic;
using System.Linq;

namespace PSAICanvas {
// An unavailable target needs no synchronous COM read every UI tick. A new
// pending set or explicit placement bypasses this wait. No stale document list
// is used for the actual write: FillCapture.Place validates target and geometry.
internal sealed class PlacementPolling {
    // A click records intent, not permission to write. Keep it across unsafe
    // ticks and coalesce repeats. Only a matching pending result may use it.
    readonly HashSet<string> requested=new HashSet<string>();
    public bool Requested {get{return requested.Count!=0;}}
    public void Request(IEnumerable<string> pending){requested.UnionWith(pending);}
    public bool Includes(string id){return requested.Contains(id);}
    public void Prune(IEnumerable<string> pending){
        var live=new HashSet<string>(pending);
        requested.IntersectWith(live);
        foreach(var id in retries.Keys.Where(k=>!live.Contains(k)).ToArray())retries.Remove(id);
    }
    public bool Consume(IEnumerable<string> attempted){
        int before=requested.Count;requested.ExceptWith(attempted);return before!=requested.Count;
    }
    string key="";int failures;DateTime next;
    sealed class Retry { public int failures;public DateTime next; }
    readonly Dictionary<string,Retry> retries=new Dictionary<string,Retry>();
    public bool Due(string pending,DateTime now,bool explicitRequest=false){return explicitRequest || pending!=key || now>=next;}
    public void Wait(string pending,DateTime now){parkedDocument=0;if(pending!=key)failures=0;key=pending;failures=Math.Min(4,failures+1);next=now.AddSeconds(Math.Min(15,Math.Pow(2,failures)));}
    // An inactive target is parked until a document event or caption change.
    // A long fallback permits recovery from missed startup-panel notifications.
    int parkedDocument;
    public void WakeOnIdle(bool quiet){if(quiet && parkedDocument!=0)Ready();}
    public void Park(string pending,int activeId,DateTime now){
        key=pending;parkedDocument=activeId;failures=0;next=now.AddMinutes(2);
    }
    public bool ObserveDocument(int activeId,bool topologyChanged){
        if(parkedDocument==0 || (activeId==parkedDocument && !topologyChanged))return false;
        Ready();return true;
    }
    public void Ready(){parkedDocument=0;key="";failures=0;next=DateTime.MinValue;}
    // A broken file/layer must not monopolize the whole return queue. Prefer
    // ready results even for a manual retry; bypass backoff only if none exist.
    public string Next(IEnumerable<string> candidates,DateTime now,bool explicitRequest=false){
        var ids=candidates.ToArray();if(ids.Length==0)retries.Clear();
        foreach(var id in ids){Retry retry;if(!retries.TryGetValue(id,out retry) || now>=retry.next)return id;}
        return explicitRequest?ids.OrderBy(id=>retries[id].next).FirstOrDefault():null;
    }
    // Only item failures count. Host busy and user interaction use Wait/Park.
    public bool Failed(string id,DateTime now){
        requested.Remove(id);
        Retry retry;if(!retries.TryGetValue(id,out retry))retries[id]=retry=new Retry();
        if(++retry.failures>=3){Complete(id);return true;}
        retry.next=now.AddSeconds(Math.Pow(2,retry.failures));return false;
    }
    public void Complete(string id){requested.Remove(id);retries.Remove(id);Ready();}
}
}
