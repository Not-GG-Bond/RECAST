using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Drawing;

namespace PSAICanvas {
// A native child keeps Photoshop as the foreground top-level application while
// WebView2 owns keyboard focus. An owned popup deactivates Photoshop's selection.
internal static class PhotoshopPanelHost {
    [StructLayout(LayoutKind.Sequential)]internal struct Point {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]struct Rect {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetParent(IntPtr child,IntPtr parent);
    [DllImport("kernel32.dll")]static extern void SetLastError(uint error);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr child);
    [DllImport("user32.dll")]static extern IntPtr GetWindowLongPtrW(IntPtr window,int index);
    [DllImport("user32.dll")]static extern IntPtr SetWindowLongPtrW(IntPtr window,int index,IntPtr value);
    [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr window,ref Point point);
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr window,ref Point point);
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    internal static bool Attach(IntPtr child,IntPtr photoshop) {
        if(IsAttached(child,photoshop))return true;
        long style=GetWindowLongPtrW(child,-16).ToInt64();
        SetWindowLongPtrW(child,-16,new IntPtr((style & ~0x80000000L)|0x40000000L));
        SetLastError(0);SetParent(child,photoshop);
        if(GetParent(child)==photoshop)return true;
        SetWindowLongPtrW(child,-16,new IntPtr(style));return false;
    }
    internal static bool IsAttached(IntPtr child,IntPtr photoshop){return IsWindow(child) && GetParent(child)==photoshop && (GetWindowLongPtrW(child,-16).ToInt64() & 0x40000000L)!=0;}
    internal static System.Drawing.Point ClientPosition(IntPtr photoshop,int x,int y) {var point=new Point {X=x,Y=y};ScreenToClient(photoshop,ref point);return new System.Drawing.Point(point.X,point.Y);}
    internal static Rectangle ClientScreenBounds(IntPtr photoshop){Rect rect;var point=new Point();if(!GetClientRect(photoshop,out rect) || !ClientToScreen(photoshop,ref point))return Rectangle.Empty;return new Rectangle(point.X,point.Y,rect.Right-rect.Left,rect.Bottom-rect.Top);}
    internal static System.Drawing.Point ClampPosition(Rectangle client,Rectangle work,Size panel,System.Drawing.Point desired){
        var visible=Rectangle.Intersect(client,work);if(visible.IsEmpty)visible=client;
        int left=visible.Left+8,top=visible.Top+8;
        return new System.Drawing.Point(Math.Max(left,Math.Min(Math.Max(left,visible.Right-panel.Width-8),desired.X)),Math.Max(top,Math.Min(Math.Max(top,visible.Bottom-panel.Height-8),desired.Y)));
    }
    internal static bool RelatedWindow(IntPtr foreground,IntPtr photoshop,IntPtr panel){
        var visit=new Queue<IntPtr>();var seen=new HashSet<IntPtr>();visit.Enqueue(foreground);
        while(visit.Count>0 && seen.Count<32){var window=visit.Dequeue();if(window==IntPtr.Zero || !seen.Add(window))continue;if(window==photoshop || window==panel)return true;visit.Enqueue(GetParent(window));visit.Enqueue(GetWindow(window,4));}
        return false;
    }
    // WinForms Visible can remain true after Photoshop or Windows hides the HWND.
    // Explicit native show repairs that state without activating the parent app.
    internal static void Front(IntPtr child){
        Rect panel;
        if(IsWindowVisible(child) && (GetWindowLongPtrW(child,-16).ToInt64() & 0x40000000L)!=0 && GetWindowRect(child,out panel)){
            bool covered=false;
            for(var above=GetWindow(child,3);above!=IntPtr.Zero;above=GetWindow(above,3)){
                Rect rect;
                if(IsWindowVisible(above) && GetWindowRect(above,out rect) && rect.Left<panel.Right && rect.Right>panel.Left && rect.Top<panel.Bottom && rect.Bottom>panel.Top){covered=true;break;}
            }
            if(!covered)return;
        }
        SetWindowPos(child,IntPtr.Zero,0,0,0,0,0x0053);
    }
    internal static void Hide(IntPtr child){ShowWindow(child,0);}
}
}
