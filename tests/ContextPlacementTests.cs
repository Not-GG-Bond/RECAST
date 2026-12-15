using System;
using System.Drawing;
using PSAICanvas;
class ContextPlacementTests {
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);}
    static void Main(){
        DateTime now=DateTime.UtcNow;
        var q=new PlacementPolling();
        q.Park("B",11,now);q.WakeOnIdle(false);Check(!q.Due("B",now),"editing keeps parked batch asleep");
        q.WakeOnIdle(true);Check(q.Due("B",now),"idle wakes parked batch immediately");
        q.Park("B",11,now);
        Check(!q.ObserveDocument(11,false)&&!q.Due("B",now.AddSeconds(90)),"Editing the other canvas does not repeatedly query Photoshop");
        Check(q.Due("B",now.AddSeconds(121)),"Missing panel events have a recovery path");
        Check(q.ObserveDocument(12,false)&&q.Due("B",now),"Switching between same-named documents wakes by id");
        q.Park("B",11,now);Check(q.ObserveDocument(11,true)&&q.Due("B",now),"Closing a parked canvas triggers reconciliation");
        q.Park("B",11,now);Check(q.Due("B|C",now)&&q.Due("B",now,true),"New results and explicit retry bypass a parked batch");
        q.Wait("B",now);Check(!q.ObserveDocument(12,false)&&!q.Due("B",now),"Tool events don't bypass host busy backoff");
        foreach(int dpi in new[]{96,120,144,192}){
            var normal=new Size(900,400);var size=TaskbarSizing.RestingSize(dpi);
            var shift=TaskbarSizing.RestingShift(normal,size);
            Check(size.Height==40*dpi/96 && shift.Y+size.Height==normal.Height && size.Width==500*dpi/96,"Single row fixed bottom @"+dpi);
        }
    }
}
