using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PSAICanvas {
// The embedded Form is parented with SetParent, rather than Control.Parent.
// Apply native parent-client bounds directly, and defer repaint until its
// browser and clip have reached the same final geometry.
internal static class TaskbarBoundsCommit {
    [StructLayout(LayoutKind.Sequential)]struct Rect {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]struct Point {public int X,Y;}
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr window,ref Point point);
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")]
    static extern bool RedrawWindow(IntPtr window,IntPtr rect,IntPtr region,uint flags);
    internal static Rectangle ChildBounds(Control control){
        Rect rect;
        if(!control.IsHandleCreated || !GetWindowRect(control.Handle,out rect))return control.Bounds;
        var point=new Point {X=rect.Left,Y=rect.Top};
        var parent=GetParent(control.Handle);
        if(parent!=IntPtr.Zero)ScreenToClient(parent,ref point);
        return new Rectangle(point.X,point.Y,rect.Right-rect.Left,rect.Bottom-rect.Top);
    }
    internal static void Set(Control control,Rectangle bounds){
        if(!control.IsHandleCreated){control.Bounds=bounds;return;}
        // NOZORDER | NOREDRAW | NOACTIVATE | NOOWNERZORDER. No hiding,
        // activation, WebView recreation, or WM_SETREDRAW visibility changes.
        if(!SetWindowPos(control.Handle,IntPtr.Zero,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x021C))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    internal static void Invalidate(Control control){
        // Paint the completed child/owner geometry, without requesting an
        // opaque owner background erase between the two window updates.
        if(control.IsHandleCreated)RedrawWindow(control.Handle,IntPtr.Zero,IntPtr.Zero,0x0081);
    }
}
}
