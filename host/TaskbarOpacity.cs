using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PSAICanvas {
// Apply opacity to the native window subtree so the Photoshop canvas remains
// visible behind WebView. CSS opacity would only expose WebView's dark surface.
internal sealed class TaskbarOpacity : IDisposable {
    const int ExStyle=-20, Layered=0x80000;
    const uint Alpha=2;
    internal const byte IdleAlpha=210;
    internal const byte ReadingAlpha=245;
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr window,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW",SetLastError=true)] static extern IntPtr SetWindowLongPtr(IntPtr window,int index,IntPtr value);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetLayeredWindowAttributes(IntPtr window,uint key,byte alpha,uint flags);
    [DllImport("user32.dll",SetLastError=true)] static extern bool GetLayeredWindowAttributes(IntPtr window,out uint key,out byte alpha,out uint flags);
    readonly Control owner;
    readonly bool enabled;
    readonly Timer timer=new Timer{Interval=16};
    readonly Stopwatch clock=new Stopwatch();
    byte current=255,start=255,target=255;
    byte idleAlpha;
    bool active=true;
    bool disposed;
    internal byte CurrentAlpha { get { return current; } }
    internal TaskbarOpacity(Control owner,bool enabled=true,byte idleAlpha=IdleAlpha) {
        if(owner==null)throw new ArgumentNullException("owner");
        this.owner=owner;this.enabled=enabled;this.idleAlpha=idleAlpha;owner.HandleCreated+=HandleCreated;timer.Tick+=Tick;
        if(owner.IsHandleCreated)Apply();
    }
    void HandleCreated(object sender,EventArgs args){
        Apply(true);
        // Form completes its own layered-style bookkeeping after this event.
        // Reapply once it and any synchronous reparenting have finished.
        try{owner.BeginInvoke((Action)delegate{Apply(true);});}catch(InvalidOperationException){}
    }
    internal void Refresh(){Apply(true);}
    internal void SetReadingSurface(bool reading){idleAlpha=reading?ReadingAlpha:IdleAlpha;SetActive(active);}
    internal void SetActive(bool active) {
        this.active=active;
        if(disposed || !enabled)return;
        byte next=active?(byte)255:idleAlpha;
        if(next==target){if(!timer.Enabled)Apply();return;}
        start=current;target=next;clock.Restart();timer.Start();
    }
    void Tick(object sender,EventArgs args) {
        double t=Math.Min(1,clock.Elapsed.TotalMilliseconds/160.0);
        double ease=1-Math.Pow(1-t,3);
        current=(byte)Math.Round(start+(target-start)*ease);Apply();
        if(t>=1){timer.Stop();clock.Stop();}
    }
    void Apply(){Apply(false);}
    void Apply(bool force) {
        if(disposed || !enabled || owner.IsDisposed || !owner.IsHandleCreated)return;
        IntPtr window=owner.Handle;
        long style=GetWindowLongPtr(window,ExStyle).ToInt64();
        bool layered=(style&Layered)!=0;
        if(!layered)SetWindowLongPtr(window,ExStyle,new IntPtr(style|Layered));
        // Focus/size notifications often repeat the same state. Reapplying
        // layered attributes invalidates the entire embedded WebView surface.
        // Read the actual HWND state so external style repairs still work.
        uint key,flags;byte alpha;
        if(!force && layered && GetLayeredWindowAttributes(window,out key,out alpha,out flags) && key==0 && alpha==current && flags==Alpha)return;
        SetLayeredWindowAttributes(window,0,current,Alpha);
    }
    public void Dispose() {
        if(disposed)return;current=255;Apply();disposed=true;owner.HandleCreated-=HandleCreated;
        timer.Stop();timer.Dispose();clock.Stop();
    }
}
}
