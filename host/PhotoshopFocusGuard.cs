using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PSAICanvas {
// Cross-process SetParent shares input queues. Photoshop's custom canvas can
// leave WebView focused after a click, so hand it the actual mouse destination.
internal sealed class PhotoshopFocusGuard:IDisposable {
    const int WhMouseLl=14;
    const int WmLButtonDown=0x0201,WmRButtonDown=0x0204,WmMButtonDown=0x0207,WmXButtonDown=0x020B;
    [StructLayout(LayoutKind.Sequential)]struct NativePoint {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]struct NativeRect {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]struct MouseData {public NativePoint Point;public uint MouseDataValue,Flags,Time;public IntPtr ExtraInfo;}
    [StructLayout(LayoutKind.Sequential)]struct NativeMessage {public IntPtr Window;public uint Message;public UIntPtr WParam;public IntPtr LParam;public uint Time;public NativePoint Point;public uint Private;}
    [StructLayout(LayoutKind.Sequential)]struct GuiThreadInfo {
        public int Size;public uint Flags;public IntPtr Active,Focus,Capture,MenuOwner,MoveSize,Caret;public NativeRect CaretRect;
    }
    delegate IntPtr MouseHook(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetWindowsHookEx(int id,MouseHook callback,IntPtr module,uint threadId);
    [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool PeekMessage(out NativeMessage message,IntPtr window,uint first,uint last,uint remove);
    [DllImport("user32.dll")]static extern int GetMessage(out NativeMessage message,IntPtr window,uint first,uint last);
    [DllImport("user32.dll")]static extern IntPtr DispatchMessage(ref NativeMessage message);
    [DllImport("user32.dll")]static extern bool PostThreadMessage(uint thread,uint message,IntPtr wparam,IntPtr lparam);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr window,uint flags);
    [DllImport("user32.dll")]static extern bool IsChild(IntPtr parent,IntPtr child);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder name,int count);
    [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint threadId,ref GuiThreadInfo info);
    [DllImport("user32.dll")]static extern IntPtr SetFocus(IntPtr window);

    readonly Control owner;
    readonly Func<IntPtr> photoshop;
    readonly Func<IntPtr> foregroundWindow;
    readonly MouseHook callback;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=100};
    readonly object hookGate=new object();
    readonly ManualResetEvent hookReady=new ManualResetEvent(false);
    IntPtr hook;
    Thread hookThread;
    uint hookThreadId;
    int clickSequence;
    volatile bool disposed;
    bool? focused;
    internal event Action<bool> FocusChanged;

    internal PhotoshopFocusGuard(Control owner,Func<IntPtr> photoshop,Func<IntPtr> foreground=null){
        if(owner==null)throw new ArgumentNullException("owner");if(photoshop==null)throw new ArgumentNullException("photoshop");
        this.owner=owner;this.photoshop=photoshop;foregroundWindow=foreground??new Func<IntPtr>(GetForegroundWindow);callback=OnMouse;
        owner.Disposed+=OwnerDisposed;timer.Tick+=delegate{RefreshFocus();};
    }
    internal bool Start(){
        if(disposed || owner.IsDisposed || !owner.IsHandleCreated)return false;
        lock(hookGate){if(hookThread==null){hookThread=new Thread(HookLoop){IsBackground=true,Name="RECAST mouse focus"};hookThread.Start();}}
        hookReady.WaitOne(1000);
        timer.Start();RefreshFocus();return hook!=IntPtr.Zero;
    }
    void HookLoop(){
        try{
            // This thread keeps pumping even while Photoshop COM blocks the UI.
            NativeMessage message;PeekMessage(out message,IntPtr.Zero,0,0,0);
            lock(hookGate){
                hookThreadId=GetCurrentThreadId();
                if(!disposed)hook=SetWindowsHookEx(WhMouseLl,callback,GetModuleHandle(null),0);
            }
            hookReady.Set();
            while(!disposed && hook!=IntPtr.Zero && GetMessage(out message,IntPtr.Zero,0,0)>0)DispatchMessage(ref message);
        }finally{
            lock(hookGate){if(hook!=IntPtr.Zero){UnhookWindowsHookEx(hook);hook=IntPtr.Zero;}hookThreadId=0;}
            hookReady.Set();
        }
    }
    [StructLayout(LayoutKind.Sequential)]struct LastInput {public uint Size,Time;}
    [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref LastInput input);
    // Keep the input path unchanged when no automatic placement is pending.
    internal readonly PlacementMotion Motion=new PlacementMotion();
    internal volatile bool WatchPlacement;
    static readonly int TimeOffset=(int)Marshal.OffsetOf(typeof(MouseData),"Time");
    IntPtr OnMouse(int code,IntPtr message,IntPtr data){
        try{
            int kind=message.ToInt32();
            if(code>=0 && WatchPlacement){
                var input=new LastInput{Size=8};
                bool hover=kind==0x0200 && GetLastInputInfo(ref input);
                Motion.Observe(unchecked((uint)Marshal.ReadInt32(data,TimeOffset)),hover,input.Time);
            }
            if(code>=0 && (kind==WmLButtonDown || kind==WmRButtonDown || kind==WmMButtonDown || kind==WmXButtonDown)){
                MouseData mouse=(MouseData)Marshal.PtrToStructure(data,typeof(MouseData));HandleClick(WindowFromPoint(mouse.Point));
            }
        }catch{}
        return CallNextHookEx(hook,code,message,data);
    }
    internal bool HandleClick(IntPtr target){
        int sequence=Interlocked.Increment(ref clickSequence);
        if(disposed || owner.IsDisposed || !owner.IsHandleCreated || !PhotoshopTarget(target,photoshop()))return false;
        try{
            owner.BeginInvoke((Action)delegate{if(!disposed && sequence==Thread.VolatileRead(ref clickSequence)){ReleaseTo(target);RefreshFocus();}});
            return true;
        }catch(InvalidOperationException){return false;}
    }
    internal bool ReleaseTo(IntPtr target){
        if(disposed || owner.IsDisposed || !owner.IsHandleCreated)return false;
        IntPtr ps=photoshop();
        if(foregroundWindow()!=ps || !AllowedTarget(target,ps) || !IsFocused)return false;
        // SetParent already joins the native input queues. Explicitly attaching
        // them again would reset modifier-key state, breaking Alt/Shift clicks.
        SetFocus(target);return !IsFocused;
    }
    bool AllowedTarget(IntPtr target,IntPtr ps){
        if(!PhotoshopTarget(target,ps) || !IsWindowEnabled(ps) || !IsWindowEnabled(target))return false;
        if(target==owner.Handle || IsChild(owner.Handle,target))return false;
        var name=new StringBuilder(64);GetClassName(target,name,name.Capacity);
        // A field or custom palette must manage its own native focus and selection.
        return name.ToString()!="#32768" && name.ToString()!="#32770" && !PhotoshopEditingState.PanelField(target);
    }
    static bool PhotoshopTarget(IntPtr target,IntPtr ps){
        if(ps==IntPtr.Zero || target==IntPtr.Zero || GetAncestor(target,2)!=ps)return false;
        uint targetPid,psPid;GetWindowThreadProcessId(target,out targetPid);GetWindowThreadProcessId(ps,out psPid);
        return targetPid!=0 && targetPid==psPid;
    }
    internal bool IsFocused {get{
        if(disposed || owner.IsDisposed || !owner.IsHandleCreated)return false;
        IntPtr ps=photoshop(),foreground=foregroundWindow();
        if(ps==IntPtr.Zero || (foreground!=ps && foreground!=owner.Handle))return false;
        uint pid;uint thread=GetWindowThreadProcessId(foreground,out pid);
        var info=new GuiThreadInfo{Size=Marshal.SizeOf(typeof(GuiThreadInfo))};
        return thread!=0 && GetGUIThreadInfo(thread,ref info) && (info.Focus==owner.Handle || IsChild(owner.Handle,info.Focus));
    }}
    internal void RefreshFocus(){
        if(disposed)return;bool next=IsFocused;if(focused==next)return;focused=next;
        var handler=FocusChanged;if(handler!=null)handler(next);
    }
    void OwnerDisposed(object sender,EventArgs args){Dispose();}
    public void Dispose(){
        if(disposed)return;disposed=true;Interlocked.Increment(ref clickSequence);timer.Stop();timer.Dispose();owner.Disposed-=OwnerDisposed;
        Thread worker;lock(hookGate){worker=hookThread;if(hookThreadId!=0)PostThreadMessage(hookThreadId,0x0012,IntPtr.Zero,IntPtr.Zero);}
        if(worker==null || (worker!=Thread.CurrentThread && worker.Join(500)))hookReady.Dispose();
    }
}
}
