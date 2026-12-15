using System;
using System.Diagnostics;

namespace PSAICanvas {
    // Centralizes the idle decision so the host and offscreen regression tests
    // use the same timing and guard rules.
    public sealed class TaskbarRestPolicy {
        public const int PollIntervalMilliseconds = 50;
        public const int IdleDelayMilliseconds = 500;

        public static bool StartCompact(bool enabled,bool pinned,bool settingsOpen){
            return enabled && !pinned && !settingsOpen;
        }
        // Focus may remain in a WebView button long after the mouse has left.
        // Keep a typing grace period, without permanently pinning the composer.
        public static bool Protect(bool pointerInside,bool interacting,bool focused,uint idleMs){
            return interacting || (pointerInside && idleMs<12000) || (focused && idleMs<8000);
        }
        readonly Func<double> milliseconds;
        double eligibleSince = -1;
        public TaskbarRestPolicy() : this(() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency) { }
        public TaskbarRestPolicy(Func<double> milliseconds) {
            if(milliseconds==null)throw new ArgumentNullException("milliseconds");
            this.milliseconds=milliseconds;
        }
        public void Reset(){eligibleSince=-1;}
        public bool Observe(bool protectedInteraction) {
            if(protectedInteraction){Reset();return false;}
            double now=milliseconds();
            if(eligibleSince<0 || now<eligibleSince){eligibleSince=now;return false;}
            return now-eligibleSince>=IdleDelayMilliseconds;
        }
    }
}
