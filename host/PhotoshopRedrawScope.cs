using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PSAICanvas {
// Preserve the visible frame while a synchronous script switches temporary
// documents. The shield owns its message loop: COM can block the calling STA
// without preventing paint or cleanup. Never disable Photoshop/GPU redraw.
internal sealed class PhotoshopRedrawScope : IDisposable {
    delegate void ForegroundEvent(IntPtr hook,uint kind,IntPtr window,int objectId,int childId,uint thread,uint time);
    [StructLayout(LayoutKind.Sequential)]struct Rect {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]struct Point {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]struct PixelSize {public int Width,Height;}
    [StructLayout(LayoutKind.Sequential,Pack=1)]struct Blend {public byte Op,Flags,Alpha,Format;}
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr window,ref Point point);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr window,uint flag);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,ForegroundEvent callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr value);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")]static extern bool UpdateLayeredWindow(IntPtr window,IntPtr destination,ref Point position,ref PixelSize size,IntPtr source,ref Point origin,uint color,ref Blend blend,uint flags);
    [DllImport("dwmapi.dll")]static extern int DwmFlush();
    [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);
    static readonly object gate=new object();
    static readonly object traceGate=new object();
    static readonly Dictionary<IntPtr,Shield> shields=new Dictionary<IntPtr,Shield>();
    readonly Shield shield;
    int disposed;
    internal IntPtr Window {get{return shield==null?IntPtr.Zero:shield.Window;}}
    static void Trace(string message){
        // Lifecycle/handles only: never record prompts, titles, paths or pixels.
        try{lock(traceGate){
            string folder=Environment.GetEnvironmentVariable("RECAST_DATA_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RECAST");
            Directory.CreateDirectory(folder);string file=Path.Combine(folder,"screen-guard.log");
            if(File.Exists(file) && new FileInfo(file).Length>128*1024){File.Copy(file,file+".previous",true);File.WriteAllText(file,"");}
            File.AppendAllText(file,DateTime.Now.ToString("s")+" "+message+Environment.NewLine);
        }}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static bool Above(IntPtr upper,IntPtr lower){for(var w=GetWindow(lower,3);w!=IntPtr.Zero;w=GetWindow(w,3))if(w==upper)return true;return false;}
    static bool OccludesCanvas(IntPtr window,out Rect rect){
        int cloaked;rect=new Rect();
        if(!IsWindowVisible(window) || IsIconic(window) || (DwmGetWindowAttribute(window,14,out cloaked,4)==0 && cloaked!=0))return false;
        // The transparent, non-activating handwriting overlay spans an entire
        // monitor while idle. Its bounding box is not an occluded rectangle.
        const int passThroughLayer=0x08080020;
        if((GetWindowLong(window,-20)&passThroughLayer)==passThroughLayer)return false;
        return GetWindowRect(window,out rect);
    }
    internal static bool RelatedForeground(IntPtr foreground,IntPtr root){
        if(root==IntPtr.Zero)return false;
        var seen=new HashSet<IntPtr>();
        for(var current=foreground;current!=IntPtr.Zero && seen.Count<32 && seen.Add(current);){
            var top=GetAncestor(current,2);
            if(current==root || top==root || GetAncestor(current,3)==root)return true;
            // Explicit owner traversal also covers WinForms owned popups, whose
            // GA_ROOTOWNER can remain the popup rather than its native owner.
            current=GetWindow(top==IntPtr.Zero?current:top,4);
        }
        return false;
    }
    internal static bool PhotoshopForeground(IntPtr foreground,IntPtr root,uint pid){
        // Detached document/progress windows need not have Photoshop's main
        // window in their owner chain. They still belong to the same server.
        uint foregroundPid;
        return RelatedForeground(foreground,root) || (foreground!=IntPtr.Zero && GetWindowThreadProcessId(foreground,out foregroundPid)!=0 && foregroundPid==pid);
    }
    sealed class Frame:Form {
        Bitmap image;
        protected override bool ShowWithoutActivation{get{return true;}}
        // Layered + transparent lets input pass across process/thread boundaries;
        // HTTRANSPARENT alone only searches the same UI thread.
        protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x080800A0;return p;}}
        // Keep WinForms' managed TopMost state in sync with the native band;
        // Show/Hide and message-loop startup otherwise may reset native-only
        // SetWindowPos changes after a successful readiness check.
        internal Frame(Bitmap image){this.image=image;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);}
        internal static Bitmap EnsureOpaque(Bitmap source) {
            // CopyFromScreen / PrintWindow into a 32bppArgb bitmap can leave
            // alpha bytes as 0 on Windows DWM. GetHbitmap(Color.Black) blends
            // alpha=0 against black, turning the entire shield into a black
            // frame. Force every pixel to opaque alpha=255 before HBITMAP creation.
            var opaque = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppPArgb);
            var rect = new Rectangle(0, 0, source.Width, source.Height);
            var srcData = source.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var dstData = opaque.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try {
                int rowBytes = source.Width * 4;
                byte[] buffer = new byte[rowBytes];
                for (int y = 0; y < source.Height; y++) {
                    Marshal.Copy(IntPtr.Add(srcData.Scan0, y * srcData.Stride), buffer, 0, rowBytes);
                    for (int i = 3; i < rowBytes; i += 4) buffer[i] = 255;
                    Marshal.Copy(buffer, 0, IntPtr.Add(dstData.Scan0, y * dstData.Stride), rowBytes);
                }
            } finally {
                source.UnlockBits(srcData);
                opaque.UnlockBits(dstData);
            }
            return opaque;
        }
        internal bool PreparePixels(Rectangle bounds){
            // Commit the complete frame before ShowWindow. Showing an opaque
            // layered HWND and then waiting for WM_PAINT exposed a black frame
            // during document/alpha-channel switches on fast compositors.
            IntPtr screen=GetDC(IntPtr.Zero),memory=IntPtr.Zero,bitmap=IntPtr.Zero,previous=IntPtr.Zero;
            Bitmap opaque=null;
            try{
                if(screen==IntPtr.Zero)return false;
                memory=CreateCompatibleDC(screen);if(memory==IntPtr.Zero)return false;
                opaque=EnsureOpaque(image);
                bitmap=opaque.GetHbitmap(Color.Black);previous=SelectObject(memory,bitmap);
                var position=new Point{X=bounds.X,Y=bounds.Y};var origin=new Point();
                var size=new PixelSize{Width=opaque.Width,Height=opaque.Height};var blend=new Blend{Alpha=255};
                return UpdateLayeredWindow(Handle,screen,ref position,ref size,memory,ref origin,0,ref blend,2);
            }finally{if(previous!=IntPtr.Zero)SelectObject(memory,previous);if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);if(opaque!=null)opaque.Dispose();if(memory!=IntPtr.Zero)DeleteDC(memory);if(screen!=IntPtr.Zero)ReleaseDC(IntPtr.Zero,screen);}
        }
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing && image!=null){image.Dispose();image=null;}}
        protected override void OnPaintBackground(PaintEventArgs e){}
        protected override void OnPaint(PaintEventArgs e){if(image!=null)e.Graphics.DrawImageUnscaled(image,0,0);}
        protected override void WndProc(ref Message m){if(m.Msg==0x84){m.Result=new IntPtr(-1);return;}if(m.Msg==0x21){m.Result=new IntPtr(3);return;}base.WndProc(ref m);}
    }
    sealed class Shield {
        readonly IntPtr root;
        readonly uint pid;
        readonly Rectangle bounds;
        readonly Rect rootBounds;
        readonly int settleMilliseconds;
        readonly Func<bool> remainVisible;
        readonly bool followRoot;
        readonly Stopwatch elapsed=Stopwatch.StartNew();
        Bitmap image;
        IntPtr window;
        int leases=1;
        long releasedAt;
        bool ready,closing;
        readonly List<Rectangle> excluded=new List<Rectangle>();
        readonly List<Rectangle> previousExcluded=new List<Rectangle>();
        internal IntPtr Window {get{return Interlocked.CompareExchange(ref window,IntPtr.Zero,IntPtr.Zero);}}
        internal Shield(IntPtr root,uint pid,Bitmap image,Rectangle bounds,Rect rootBounds,int settleMilliseconds,Func<bool> remainVisible,bool followRoot){
            this.root=root;this.pid=pid;this.image=image;this.bounds=bounds;this.rootBounds=rootBounds;this.settleMilliseconds=settleMilliseconds;this.remainVisible=remainVisible;
            this.followRoot=followRoot;
        }
        internal bool Acquire(){if(closing || !RootUnchanged()){closing=true;return false;}leases++;return true;}
        internal void Start(){var thread=new Thread(Run){IsBackground=true,Name="RECAST snapshot shield"};thread.SetApartmentState(ApartmentState.STA);thread.Start();}
        internal void WaitReady(){
            // Pumping host callbacks here could re-enter a Photoshop transaction.
            lock(gate){var waiting=Stopwatch.StartNew();while(!ready && waiting.ElapsedMilliseconds<2500)Monitor.Wait(gate,100);if(!ready)closing=true;}
        }
        internal void Release(){lock(gate){if(leases>0 && --leases==0)releasedAt=elapsed.ElapsedMilliseconds;}}
        bool RootUnchanged(){
            uint owner;Rect current;
            // Photoshop may disable its root while its noninteractive progress
            // popup runs. Do not uncover a live script on that transient state.
            return IsWindow(root) && GetWindowThreadProcessId(root,out owner)!=0 && owner==pid && IsWindowVisible(root) && !IsIconic(root) && GetWindowRect(root,out current) && current.Left==rootBounds.Left && current.Top==rootBounds.Top && current.Right==rootBounds.Right && current.Bottom==rootBounds.Bottom;
        }
        void SyncForeground(Frame frame){
            // Losing focus is a visibility change, not the end of a transaction.
            // COM Open/Place and recorder/IME popups can change it more than once
            // in a single return. Keep the ORIGINAL frame for a later resume.
            bool show=remainVisible==null || remainVisible();
            lock(gate){
            if(closing)return;
            if(followRoot){
                // Moving this window behind a foreground app lets Photoshop
                // raise its document over it for one compositor frame. Keep
                // only the exposed Photoshop area in a click-through window.
                excluded.Clear();
                for(var w=GetWindow(root,3);w!=IntPtr.Zero;w=GetWindow(w,3)){
                    uint id;Rect r;
                    if(w==frame.Handle || GetWindowThreadProcessId(w,out id)==0 || id==pid || !OccludesCanvas(w,out r))continue;
                    var area=Rectangle.Intersect(bounds,Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom));
                    if(area.Width<=0 || area.Height<=0)continue;
                    area.Offset(-bounds.X,-bounds.Y);excluded.Add(area);
                }
                if(!System.Linq.Enumerable.SequenceEqual(excluded,previousExcluded)){
                    Region region=null;
                    if(excluded.Count>0){
                        region=new Region(new Rectangle(0,0,bounds.Width,bounds.Height));
                        foreach(var area in excluded)region.Exclude(area);
                    }
                    frame.Region=region;
                    previousExcluded.Clear();previousExcluded.AddRange(excluded);
                }
                show=true;
            }
            if(!show){if(frame.Visible){frame.Hide();Trace("suspended root="+root+" frame="+frame.Handle);}return;}
            if(!frame.TopMost)frame.TopMost=true;
            if(!frame.Visible){
                SetWindowPos(frame.Handle,new IntPtr(-1),bounds.X,bounds.Y,bounds.Width,bounds.Height,0x0010);
                frame.Show();SetWindowPos(frame.Handle,new IntPtr(-1),bounds.X,bounds.Y,bounds.Width,bounds.Height,0x0050);
                Trace("resumed root="+root+" frame="+frame.Handle);
            }else{
                IntPtr foreground=GetAncestor(GetForegroundWindow(),2);
                bool covered=(GetWindowLong(frame.Handle,-20)&8)==0 || !Above(frame.Handle,root) || (foreground!=IntPtr.Zero && foreground!=frame.Handle && PhotoshopForeground(foreground,root,pid) && !Above(frame.Handle,foreground));
                if(covered)SetWindowPos(frame.Handle,new IntPtr(-1),0,0,0,0,0x0013);
            }
            }
        }
        void Run(){
            Frame frame=null;System.Windows.Forms.Timer timer=null;
            IntPtr focusHook=IntPtr.Zero;ForegroundEvent focusCallback=null;
            try{
                lock(gate){if(closing)return;}
                if(!RootUnchanged())return;
                frame=new Frame(image);image=null;frame.Bounds=bounds;
                if(!frame.PreparePixels(bounds))return;
                timer=new System.Windows.Forms.Timer{Interval=25};
                timer.Tick+=delegate{
                    bool close;
                    lock(gate){
                        // Live scripts have no wall-clock expiry. A 10 s cutoff
                        // exposed slow mask/save operations before completion.
                        close=closing || (leases==0 && elapsed.ElapsedMilliseconds-releasedAt>=settleMilliseconds);
                        if(close)closing=true;
                    }
                    if(!close && RootUnchanged()){SyncForeground(frame);return;}
                    lock(gate){closing=true;}
                    Trace("closing root="+root+" frame="+frame.Handle+" released="+close);
                    try{DwmFlush();}catch(DllNotFoundException){}
                    frame.Close();
                };
                SyncForeground(frame);
                lock(gate){
                    // Startup may finish after WaitReady timed out. Never show
                    // a late frame; background focus alone does not invalidate it.
                    if(closing || !RootUnchanged())return;
                    try{DwmFlush();}catch(DllNotFoundException){}
                    Interlocked.Exchange(ref window,frame.Handle);
                    timer.Start();ready=true;Monitor.PulseAll(gate);
                }
                // Foreground events are handled by this independent message
                // loop even while Photoshop blocks the caller's STA. A timer
                // remains as fallback, and never closes an in-flight lease just
                // because another application temporarily became foreground.
                focusCallback=delegate{
                    try{if(!closing && RootUnchanged())SyncForeground(frame);}
                    catch(Exception error){Trace("focus callback failed="+error.GetType().Name);}
                };
                focusHook=SetWinEventHook(3,3,IntPtr.Zero,focusCallback,0,0,0);
                Trace("ready root="+root+" frame="+frame.Handle+" visible="+frame.Visible+" hook="+(focusHook!=IntPtr.Zero));
                // Application.Run(frame) would show a deliberately suspended
                // form. An explicit context retains the hidden frame instead.
                using(var context=new ApplicationContext()){
                    frame.FormClosed+=delegate{context.ExitThread();};Application.Run(context);
                }
            }catch(Exception error){Trace("guard failed="+error.GetType().Name);}
            finally{
                if(focusHook!=IntPtr.Zero)UnhookWinEvent(focusHook);
                GC.KeepAlive(focusCallback);
                if(timer!=null){timer.Stop();timer.Dispose();}
                if(frame!=null){frame.Close();frame.Dispose();}
                if(image!=null){image.Dispose();image=null;}
                Interlocked.Exchange(ref window,IntPtr.Zero);
                lock(gate){closing=true;ready=true;Shield current;if(shields.TryGetValue(root,out current) && object.ReferenceEquals(current,this))shields.Remove(root);Monitor.PulseAll(gate);}
            }
        }
    }

    internal PhotoshopRedrawScope(IntPtr root,uint pid,int settleMilliseconds=160):this(root,pid,null,settleMilliseconds){}
    // Supplied bitmaps keep tests independent of desktop capture. The optional
    // predicate simulates visibility changes without activating other apps.
    internal PhotoshopRedrawScope(IntPtr root,uint pid,Bitmap suppliedFrame,int settleMilliseconds=160,Func<bool> remainVisible=null) {
        Bitmap image=suppliedFrame;uint owner;Rect rootBounds;
        GetWindowThreadProcessId(root,out owner);
        if(root==IntPtr.Zero || owner!=pid || !IsWindowVisible(root) || !IsWindowEnabled(root) || IsIconic(root) || !GetWindowRect(root,out rootBounds)){if(image!=null)image.Dispose();return;}
        lock(gate){
            Shield existing;
            // Nested and immediately consecutive scripts share the original
            // frame, including the short post-release compositor delay.
            if(shields.TryGetValue(root,out existing) && existing.Acquire()){
                shield=existing;if(image!=null)image.Dispose();
            }else{
                var origin=new Point();
                if(!ClientToScreen(root,ref origin)){if(image!=null)image.Dispose();return;}
                if(image==null){
                    Rect client;if(!GetClientRect(root,out client) || client.Right<1 || client.Bottom<1 || (long)client.Right*client.Bottom>64000000)return;
                    try{
                        image=new Bitmap(client.Right,client.Bottom,PixelFormat.Format32bppRgb);
                        using(var graphics=Graphics.FromImage(image)){
                            if(PhotoshopForeground(GetForegroundWindow(),root,pid)){
                                graphics.CopyFromScreen(origin.X,origin.Y,0,0,image.Size,CopyPixelOperation.SourceCopy);
                            }else{
                                // Capture Photoshop itself while occluded. A desktop copy here
                                // would later expose the unrelated foreground application.
                                var dc=graphics.GetHdc();
                                bool captured;
                                try{captured=PrintWindow(root,dc,3);}finally{graphics.ReleaseHdc(dc);}
                                if(!captured){image.Dispose();return;}
                                // Some GPU canvases print black. Preserve their actual
                                // visible pixels, excluding every higher visible window.
                                using(var visible=new Region(new Rectangle(origin.X,origin.Y,image.Width,image.Height))){
                                    for(var w=GetWindow(root,3);w!=IntPtr.Zero;w=GetWindow(w,3)){
                                        Rect higher;
                                        if(OccludesCanvas(w,out higher))
                                            visible.Exclude(Rectangle.FromLTRB(higher.Left,higher.Top,higher.Right,higher.Bottom));
                                    }
                                    using(var identity=new System.Drawing.Drawing2D.Matrix()){
                                        foreach(var area in visible.GetRegionScans(identity)){
                                            var r=Rectangle.Round(area);
                                            graphics.CopyFromScreen(r.X,r.Y,r.X-origin.X,r.Y-origin.Y,r.Size,CopyPixelOperation.SourceCopy);
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch{if(image!=null)image.Dispose();return;}
                    remainVisible=delegate{var foreground=GetForegroundWindow();return foreground==IntPtr.Zero || PhotoshopForeground(foreground,root,pid);};
                }
                shield=new Shield(root,pid,image,new Rectangle(origin.X,origin.Y,image.Width,image.Height),rootBounds,Math.Max(0,settleMilliseconds),remainVisible,suppliedFrame==null);
                shields[root]=shield;
                try{shield.Start();}catch{shields.Remove(root);image.Dispose();return;}
            }
        }
        shield.WaitReady();
    }
    internal static PhotoshopRedrawScope Begin() {
        foreach(var process in Process.GetProcessesByName("Photoshop"))using(process){var window=PhotoshopWindow.Find(process.Id,IntPtr.Zero);if(window!=IntPtr.Zero)return new PhotoshopRedrawScope(window,(uint)process.Id);}
        return new PhotoshopRedrawScope(IntPtr.Zero,0);
    }
    public void Dispose(){if(Interlocked.Exchange(ref disposed,1)==0 && shield!=null)shield.Release();}
}
}
