using System;
using System.Runtime.InteropServices;

namespace PSAICanvas {
// The canvas may remain idle for hours, and a WebView may retain keyboard
// focus after the user leaves. Only an actual visit can request an indicator.
internal sealed class CanvasIndicatorVisit {
    [StructLayout(LayoutKind.Sequential)]struct NativePoint {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]struct Rect {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")]static extern bool IsChild(IntPtr parent,IntPtr child);
    internal static bool PointerOver(IntPtr taskbar){
        NativePoint point;Rect rect;
        if(taskbar==IntPtr.Zero || !GetCursorPos(out point) || !GetWindowRect(taskbar,out rect) ||
           point.X<rect.Left || point.X>=rect.Right || point.Y<rect.Top || point.Y>=rect.Bottom)return false;
        var hit=WindowFromPoint(point);
        return hit==taskbar || (hit!=IntPtr.Zero && IsChild(taskbar,hit));
    }
    bool consumed;
    internal bool Observe(bool inside){
        if(!inside)Reset();
        return inside && !consumed;
    }
    internal void Consume(){consumed=true;}
    internal void Reset(){consumed=false;}
}
}
