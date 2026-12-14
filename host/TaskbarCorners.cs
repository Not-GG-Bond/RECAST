using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PSAICanvas {
// Clip the WebView HWND as well as its layered owner. Clipping only the owner
// leaves the browser's rectangular surface visible at the excluded corners.
internal static class TaskbarCorners {
    [DllImport("user32.dll",SetLastError=true)]
    static extern int SetWindowRgn(IntPtr window,IntPtr region,bool redraw);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr value);
    sealed class ClipState {
        internal IntPtr handle;
        internal bool initialized;
        internal Region shape;
        internal void Reset(){if(shape!=null)shape.Dispose();shape=null;handle=IntPtr.Zero;initialized=false;}
    }
    static readonly ConditionalWeakTable<Control,ClipState> clips=new ConditionalWeakTable<Control,ClipState>();
    internal const float Radius=25;
    // Clip BOTH HWNDs to the visible surfaces, not the temporary popup viewport.
    // Excluded pixels neither paint the owner's opaque BackColor nor hit-test.
    internal static Region SurfaceRegion(RectangleF[] surfaces,float[] radii){
        var region=new Region();region.MakeEmpty();
        for(int i=0;i<surfaces.Length;i++){
            var box=surfaces[i];if(box.Width<=0 || box.Height<=0)continue;
            float diameter=Math.Min(Math.Max(0,radii[i])*2,Math.Min(box.Width,box.Height));
            if(diameter<=0){region.Union(box);continue;}
            using(var path=new GraphicsPath()){
                path.AddArc(box.Left,box.Top,diameter,diameter,180,90);
                path.AddArc(box.Right-diameter,box.Top,diameter,diameter,270,90);
                path.AddArc(box.Right-diameter,box.Bottom-diameter,diameter,diameter,0,90);
                path.AddArc(box.Left,box.Bottom-diameter,diameter,diameter,90,90);
                path.CloseFigure();region.Union(path);
            }
        }
        return region;
    }
    internal static void ApplyOwnerSurfaces(Control owner,Control content,RectangleF[] surfaces,float[] radii){
        using(var region=SurfaceRegion(surfaces,radii))SetRegion(owner,region.Clone());
        // The parent region clips descendant windows too. A stable child clip
        // avoids throwing away the WebView compositor's backing surface.
        SetRegion(content,null);
    }
    internal static void ApplySurfaces(Control owner,Control content,RectangleF[] surfaces,float[] radii){
        ApplySurfaces(owner,content,surfaces,radii,Point.Empty);
    }
    internal static void ApplySurfaces(Control owner,Control content,RectangleF[] surfaces,float[] radii,Point contentLocation){
        using(var region=SurfaceRegion(surfaces,radii)){
            SetRegion(owner,region.Clone());
            using(var translated=region.Clone()){
                translated.Translate(-contentLocation.X,-contentLocation.Y);
                SetRegion(content,translated.Clone());
            }
        }
    }
    internal static void Apply(Control owner,Control content,bool rounded,float scale){
        Set(owner,rounded?Radius*scale:0);
        Set(content,rounded?Radius*scale:0);
    }
    static void Set(Control control,float radius){
        Region next=null;
        var size=control.ClientSize;
        if(radius>0 && size.Width>0 && size.Height>0){
            float diameter=Math.Min(radius*2,Math.Min(size.Width,size.Height));
            using(var path=new GraphicsPath()){
                path.AddArc(0,0,diameter,diameter,180,90);
                path.AddArc(size.Width-diameter,0,diameter,diameter,270,90);
                path.AddArc(size.Width-diameter,size.Height-diameter,diameter,diameter,0,90);
                path.AddArc(0,size.Height-diameter,diameter,diameter,90,90);
                path.CloseFigure();next=new Region(path);
            }
        }
        SetRegion(control,next);
    }
    static void SetRegion(Control control,Region next){
        if(!control.IsHandleCreated){
            var old=control.Region;control.Region=next;if(old!=null)old.Dispose();return;
        }
        var state=clips.GetValue(control,delegate(Control owner){
            var clip=new ClipState();
            owner.HandleDestroyed+=delegate{clip.Reset();};
            owner.Disposed+=delegate{clip.Reset();};
            return clip;
        });
        bool same=state.initialized && state.handle==control.Handle && state.shape==null && next==null;
        if(state.initialized && state.handle==control.Handle && state.shape!=null && next!=null)
            using(var graphics=control.CreateGraphics())same=state.shape.Equals(next,graphics);
        if(same){if(next!=null)next.Dispose();return;}
        // Control.Region uses SetWindowRgn(..., redraw:true). Even with atomic
        // Bounds updates that requests an opaque erase while Chromium's new
        // surface is still being composited. Change only the native clip and
        // invalidate the completed geometry without erasing the backing plane.
        // Win32 takes ownership of the HRGN on success; keep a managed copy
        // solely for equality/lifetime, not a second Control.Region setter.
        if(control.Region!=null){var old=control.Region;control.Region=null;old.Dispose();}
        IntPtr region=IntPtr.Zero;
        try{
            if(next!=null)using(var graphics=control.CreateGraphics())region=next.GetHrgn(graphics);
            if(SetWindowRgn(control.Handle,region,false)==0)throw new Win32Exception(Marshal.GetLastWin32Error());
            region=IntPtr.Zero;
        }catch{if(next!=null)next.Dispose();throw;}
        finally{if(region!=IntPtr.Zero)DeleteObject(region);}
        state.Reset();state.shape=next;state.handle=control.Handle;state.initialized=true;
        TaskbarBoundsCommit.Invalidate(control);
    }
}
}
