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
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr window);
    internal static bool EditorClass(string name){
        return !String.IsNullOrEmpty(name) && (name.Equals("Edit",StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("RichEdit",StringComparison.OrdinalIgnoreCase) || name.StartsWith("ComboBox",StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("WindowsForms10.EDIT.",StringComparison.OrdinalIgnoreCase) || name=="msctls_updown32");
    }
    // PSViewC is shared by the painting surface and custom field containers.
    // Never treat a panel as a canvas just because the caret is between blinks.
    internal static bool PanelClass(string name){
        return name=="OWL.ControlBar" || name=="OWL.ControlBarContainer" || name=="OWL.Palette";
    }
    internal static bool PanelField(IntPtr window){
        var name=new StringBuilder(128);
        for(int level=0;level<8 && window!=IntPtr.Zero;level++,window=GetParent(window)){
            if(GetClassName(window,name,name.Capacity)==0)return true;
            string current=name.ToString();
            if(EditorClass(current) || PanelClass(current))return true;
            if(current=="OWL.Document" || current=="OWL.DocumentWindow" || current=="Photoshop")return false;
        }
        return false;
    }
    internal static PropertiesInteraction Classify(bool known,bool photoshopForeground,string focusClass,bool photoshopFocus,bool photoshopCaret,bool interacting) {
        if(!known)return PropertiesInteraction.Unknown;
        if(!photoshopForeground)return PropertiesInteraction.Idle;
        if(interacting || photoshopCaret)return PropertiesInteraction.Editing;
        if(!photoshopFocus || String.IsNullOrEmpty(focusClass))return PropertiesInteraction.Unknown;
        return EditorClass(focusClass) || PanelClass(focusClass)
            ? PropertiesInteraction.Editing : PropertiesInteraction.Idle;
    }
    // When the host is a native child, its WebView can own keyboard focus
    // while Photoshop remains the foreground window. Only trust our own child.
    internal static bool AllowsCrop(PropertiesInteraction state,bool taskbarFocus){
        return state==PropertiesInteraction.Idle || (state==PropertiesInteraction.Unknown && taskbarFocus);
    }
    delegate bool EnumWindowsProc(IntPtr hWnd,IntPtr lParam);
    [DllImport("user32.dll")]static extern bool EnumWindows(EnumWindowsProc callback,IntPtr lParam);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rect rect);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr window,StringBuilder text,int count);
    // Detect Photoshop icon-dock flyouts (Character, Paragraph, History, Brush, etc.),
    // floating tool palettes, and native menus without touching COM. Skip RECAST's own panel.
    internal static bool HasVisiblePopup(IntPtr main,uint photoshopPid){
        if(photoshopPid==0)return false;
        bool found=false;
        var title=new StringBuilder(128);
        EnumWindows((h,l)=>{
            if(h==main || !IsWindowVisible(h))return true;
            uint pid;GetWindowThreadProcessId(h,out pid);
            if(pid!=photoshopPid)return true;
            Rect r;if(!GetWindowRect(h,out r) || (r.Right-r.Left)<24 || (r.Bottom-r.Top)<24)return true;
            title.Length=0;GetWindowText(h,title,title.Capacity);
            if(title.ToString().IndexOf("RECAST",StringComparison.OrdinalIgnoreCase)>=0)return true;
            found=true;return false;
        },IntPtr.Zero);
        return found;
    }
    [DllImport("user32.dll")]static extern bool IsChild(IntPtr parent,IntPtr child);
    // Only opted-in callers may accept focus on a verified taskbar child.
    // Capture, menu and Photoshop caret checks always take precedence.
    internal static PropertiesInteraction IndicatorFocus(PropertiesInteraction state,bool ownChild){
        return state==PropertiesInteraction.Unknown && ownChild ? PropertiesInteraction.Idle : state;
    }
    // After Enter/Escape the options bar can keep keyboard focus on its
    // container indefinitely. Only a fully idle, non-editor container may
    // resume placement. Passive PS reads keep the stricter panel rule.
    internal static bool ReleasedOptionsBar(string focus,string parent,uint idle){
        return idle>=2500 && focus=="PSViewC" && parent=="OWL.ControlBar";
    }
    static bool ReleasedOptionsBar(IntPtr focus,uint idle){
        if(idle<2500 || focus==IntPtr.Zero)return false;
        var child=new StringBuilder(128);var parent=new StringBuilder(128);
        return GetClassName(focus,child,128)>0 && GetClassName(GetParent(focus),parent,128)>0 && ReleasedOptionsBar(child.ToString(),parent.ToString(),idle);
    }
    internal static bool BackgroundIdle(IntPtr main,uint photoshopPid,uint idle=0){
        uint owner;uint thread=GetWindowThreadProcessId(main,out owner);
        var info=new Gui{Size=Marshal.SizeOf(typeof(Gui))};
        if(thread==0 || owner!=photoshopPid || !GetGUIThreadInfo(thread,ref info))return false;
        if((info.Flags & 30)!=0 || info.Capture!=IntPtr.Zero || info.Menu!=IntPtr.Zero || info.Move!=IntPtr.Zero || info.Caret!=IntPtr.Zero)return false;
        return info.Focus==IntPtr.Zero || !PanelField(info.Focus) || ReleasedOptionsBar(info.Focus,idle);
    }
    internal static PropertiesInteraction Inspect(uint photoshopPid){return Inspect(photoshopPid,IntPtr.Zero);}
    internal static PropertiesInteraction Inspect(uint photoshopPid,IntPtr taskbarRoot,uint idle=0){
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
        if(state==PropertiesInteraction.Idle && PanelField(info.Focus) && !ReleasedOptionsBar(info.Focus,idle))return PropertiesInteraction.Editing;
        return IndicatorFocus(state,taskbarRoot!=IntPtr.Zero && info.Focus!=IntPtr.Zero &&
            (info.Focus==taskbarRoot || IsChild(taskbarRoot,info.Focus)));
    }
}
}
