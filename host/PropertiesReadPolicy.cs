using System;
using System.Runtime.InteropServices;
using System.Text;

namespace PSAICanvas {
// A pause between keys does not commit a Photoshop numeric field. Passive
// scripts must yield for the entire native editing session, not just input age.
internal enum PropertiesInteraction { Idle, Editing, Unknown }
internal static class PropertiesReadPolicy {
    internal static bool Defer(bool passive,uint idleMilliseconds,PropertiesInteraction interaction=PropertiesInteraction.Idle) {
        return passive && (idleMilliseconds < 350 || interaction!=PropertiesInteraction.Idle);
    }
    internal static bool PassiveContext(bool native,bool passive){return !native || passive;}
}

// Read-only Win32 inspection: no COM, UI Automation, text reads, input injection,
// focus transfer or polling timer. Called immediately before unsolicited COM.
internal static class PhotoshopEditingState {
    [StructLayout(LayoutKind.Sequential)]struct Rect {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]struct Gui {
        public int Size;public uint Flags;public IntPtr Active,Focus,Capture,Menu,Move,Caret;public Rect CaretRect;
    }
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint thread,ref Gui info);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder name,int count);
    static bool Owned(IntPtr window,uint photoshopPid){uint pid;return window!=IntPtr.Zero && GetWindowThreadProcessId(window,out pid)!=0 && pid==photoshopPid;}
    internal static PropertiesInteraction Classify(bool known,bool photoshopForeground,string focusClass,bool photoshopFocus,bool photoshopCaret,bool interacting) {
        if(!known)return PropertiesInteraction.Unknown;
        if(!photoshopForeground)return PropertiesInteraction.Idle;
        if(interacting || photoshopCaret)return PropertiesInteraction.Editing;
        if(!photoshopFocus || String.IsNullOrEmpty(focusClass))return PropertiesInteraction.Unknown;
        return focusClass.Equals("Edit",StringComparison.OrdinalIgnoreCase) || focusClass.StartsWith("RichEdit",StringComparison.OrdinalIgnoreCase)
            ? PropertiesInteraction.Editing : PropertiesInteraction.Idle;
    }
    // When the host is a native child, its WebView can own keyboard focus
    // while Photoshop remains the foreground window. Only trust our own child.
    internal static bool AllowsCrop(PropertiesInteraction state,bool taskbarFocus){
        return state==PropertiesInteraction.Idle || (state==PropertiesInteraction.Unknown && taskbarFocus);
    }
    [DllImport("user32.dll")]static extern bool IsChild(IntPtr parent,IntPtr child);
    // Only opted-in callers may accept focus on a verified taskbar child.
    // Capture, menu and Photoshop caret checks always take precedence.
    internal static PropertiesInteraction IndicatorFocus(PropertiesInteraction state,bool ownChild){
        return state==PropertiesInteraction.Unknown && ownChild ? PropertiesInteraction.Idle : state;
    }
    internal static PropertiesInteraction Inspect(uint photoshopPid){return Inspect(photoshopPid,IntPtr.Zero);}
    internal static PropertiesInteraction Inspect(uint photoshopPid,IntPtr taskbarRoot){
        if(photoshopPid==0)return PropertiesInteraction.Unknown;
        IntPtr foreground=GetForegroundWindow();uint pid;uint thread=GetWindowThreadProcessId(foreground,out pid);
        if(foreground==IntPtr.Zero || thread==0)return PropertiesInteraction.Unknown;
        if(pid!=photoshopPid)return PropertiesInteraction.Idle;
        var info=new Gui{Size=Marshal.SizeOf(typeof(Gui))};
        if(!GetGUIThreadInfo(thread,ref info))return PropertiesInteraction.Unknown;
        var name=new StringBuilder(128);GetClassName(info.Focus,name,name.Capacity);
        // GUI_INMOVESIZE / MENU / POPUP flags; capture also covers a held brush
        // stroke. A visible caret is not required: blink-off is still editing.
        var state=Classify(true,true,name.ToString(),Owned(info.Focus,photoshopPid),Owned(info.Caret,photoshopPid),
            (info.Flags & 30)!=0 || info.Capture!=IntPtr.Zero || info.Menu!=IntPtr.Zero || info.Move!=IntPtr.Zero);
        return IndicatorFocus(state,taskbarRoot!=IntPtr.Zero && info.Focus!=IntPtr.Zero &&
            (info.Focus==taskbarRoot || IsChild(taskbarRoot,info.Focus)));
    }
}
}
