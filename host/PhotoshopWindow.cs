using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PSAICanvas {
// Process.MainWindowHandle is a heuristic: during scripting a temporary progress
// window may be returned first. A taskbar must never become that window's child.
internal static class PhotoshopWindow {
    delegate bool EnumWindow(IntPtr window,IntPtr state);
    [DllImport("user32.dll")]static extern bool EnumWindows(EnumWindow callback,IntPtr state);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder name,int capacity);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr window,StringBuilder text,int capacity);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string name,string title);
    [DllImport("user32.dll")]static extern IntPtr SendMessageTimeout(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp,uint flags,uint timeout,out IntPtr result);
    internal static bool IsFloatingDocument(IntPtr foreground) {
        var name=new StringBuilder(80);
        return GetClassName(foreground,name,name.Capacity)!=0 && name.ToString()=="OWL.DocumentWindow";
    }
    internal static IDisposable ProtectFloatingDocument(IntPtr foreground) {
        if(!IsFloatingDocument(foreground))return null;
        uint pid;GetWindowThreadProcessId(foreground,out pid);
        IntPtr listener=FindWindowEx(new IntPtr(-3),IntPtr.Zero,"DesignFlowLink.DetachedDocument",pid.ToString());
        uint listenerPid;
        if(listener==IntPtr.Zero || GetWindowThreadProcessId(listener,out listenerPid)==0 || listenerPid!=pid)return null;
        IntPtr token;
        if(SendMessageTimeout(listener,0x8015,foreground,Find((int)pid,IntPtr.Zero),2,150,out token)==IntPtr.Zero || token==IntPtr.Zero)return null;
        return new FloatingReturn(listener,token);
    }
    sealed class FloatingReturn:IDisposable {
        readonly IntPtr listener,token;
        internal FloatingReturn(IntPtr listener,IntPtr token){this.listener=listener;this.token=token;}
        public void Dispose(){IntPtr ignored;SendMessageTimeout(listener,0x8016,token,IntPtr.Zero,2,150,out ignored);}
    }
    internal static string Title(IntPtr window){var text=new StringBuilder(2048);GetWindowText(window,text,text.Capacity);return text.ToString();}
    internal static bool IsMain(IntPtr window,int processId){
        if(window==IntPtr.Zero || !IsWindow(window))return false;
        uint pid;GetWindowThreadProcessId(window,out pid);if(pid!=(uint)processId)return false;
        var name=new StringBuilder(256);GetClassName(window,name,name.Capacity);
        return name.ToString()=="Photoshop";
    }
    internal static IntPtr Find(int processId,IntPtr previous){
        if(IsMain(previous,processId))return previous;
        IntPtr found=IntPtr.Zero;
        EnumWindows(delegate(IntPtr window,IntPtr state){if(!IsMain(window,processId))return true;found=window;return false;},IntPtr.Zero);
        return found;
    }
    internal static IntPtr Find(){
        foreach(var process in Process.GetProcessesByName("Photoshop"))using(process){var window=Find(process.Id,IntPtr.Zero);if(window!=IntPtr.Zero)return window;}
        return IntPtr.Zero;
    }
}
}
