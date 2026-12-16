using System;
using System.Threading;

namespace PSAICanvas {
// The existing mouse thread publishes a pair of ticks, never coordinates or keys.
// A missing/stale sample falls back to Windows' unfiltered input timestamp.
internal sealed class PlacementMotion {
    long pair;
    internal void Reset(){Interlocked.Exchange(ref pair,0);}
    internal void Observe(uint tick,bool hover,uint previousInput){
        long before=Interlocked.Read(ref pair);
        uint previousMouse=unchecked((uint)(before>>32));
        // A button, wheel or intervening non-mouse input breaks the hover chain.
        uint action=hover && before!=0 && (previousInput==previousMouse || previousInput==tick)
            ? unchecked((uint)before) : tick;
        Interlocked.Exchange(ref pair,unchecked(((long)tick<<32)|action));
    }
    internal uint LastAction(uint raw,bool photoshop){
        long snapshot=Interlocked.Read(ref pair);
        if(!photoshop || snapshot==0 || unchecked((uint)(snapshot>>32))!=raw)return raw;
        return unchecked((uint)snapshot);
    }
    internal static uint Elapsed(uint now,uint input){
        uint delta=unchecked(now-input);
        return delta>Int32.MaxValue?0:delta;
    }
}
}
