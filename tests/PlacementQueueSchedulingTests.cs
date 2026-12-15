using System;
using PSAICanvas;
class PlacementQueueSchedulingTests {
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    static void Main(){
        var q=new PlacementPolling();var now=new DateTime(2026,12,12,0,0,0,DateTimeKind.Utc);
        q.Request(new[]{"a","b"});q.Request(new[]{"a","b"});
        Check(q.Requested,"Unsafe ticks retain manual retry");
        Check(q.Consume(new[]{"a","b","c"}) && !q.Consume(new[]{"a","b"}),"Repeated clicks give one retry even when another result arrives");
        q.Request(new[]{"a"});
        Check(!q.Consume(new[]{"other"}) && !q.Requested,"Unrelated future work cannot inherit a retry");
        Check(q.Next(new[]{"broken","good"},now)=="broken","Initial result ordering is preserved");
        q.Failed("broken",now);
        Check(q.Next(new[]{"broken","good"},now)=="good","A failed result cannot starve a later ready result");
        Check(q.Next(new[]{"broken","good"},now,true)=="good","Manual retry also prefers a ready result");
        q.Complete("good");
        Check(q.Next(new[]{"broken"},now)==null,"Successful sibling does not erase another result backoff");
        Check(q.Next(new[]{"broken"},now,true)=="broken","Explicit retry can retry the only waiting result");
        Check(q.Next(new[]{"broken"},now.AddSeconds(2))=="broken","Failed result becomes eligible without recreating the queue");
        q.Failed("broken",now.AddSeconds(2));
        Check(q.Next(new[]{"broken","new"},now.AddSeconds(2))=="new","Newly completed image bypasses an older result backoff");
        q.Failed("new",now.AddSeconds(3));
        Check(q.Next(new[]{"broken","new"},now.AddSeconds(3),true)=="new","Manual retry chooses earliest recovery when every result is waiting");
        Check(q.Next(new string[0],now)==null,"Empty queues are harmless");
        Check(q.Next(new[]{"broken"},now)=="broken","Removed identities cannot retain stale backoff if later reintroduced");
        q.Wait("pending",now);
        Check(!q.Due("pending",now.AddSeconds(1)) && q.Due("new-pending",now) && q.Due("pending",now,true),"Photoshop busy backoff still gates the whole host but new work and explicit retry bypass it");
    }
}
