using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PSAICanvas {
// Read-only HWND metadata. Do not add titles, document content, DPI setters,
// reparenting, messages, or process/window lifecycle operations here.
public static class NativeWindowDiagnostics {
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetWindowLongPtr64(IntPtr window,int index);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetWindowLong32(IntPtr window,int index);
    [DllImport("user32.dll")]static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
    [DllImport("user32.dll")]static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")]static extern bool AreDpiAwarenessContextsEqual(IntPtr first,IntPtr second);
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr window);

    public static string Describe(IntPtr window){
        var fields=new List<string>{"hwnd="+Hex(window)};
        try{
            bool exists=window!=IntPtr.Zero && IsWindow(window);
            fields.Add("exists="+(exists?"true":"false"));
            if(!exists)return string.Join(" ",fields.ToArray());
            uint pid;uint tid=GetWindowThreadProcessId(window,out pid);
            fields.Add("pid="+pid.ToString(CultureInfo.InvariantCulture));
            fields.Add("tid="+tid.ToString(CultureInfo.InvariantCulture));
            fields.Add("parent="+Hex(GetParent(window)));
            fields.Add("owner="+Hex(GetWindow(window,4)));
            fields.Add("style="+Style(window,-16));
            fields.Add("exStyle="+Style(window,-20));
            AddDpi(fields,window);
        }catch(EntryPointNotFoundException){fields.Add("native=unavailable");}
        catch(DllNotFoundException){fields.Add("native=unavailable");}
        catch(BadImageFormatException){fields.Add("native=unavailable");}
        catch(ExternalException){fields.Add("native=read-failed");}
        return string.Join(" ",fields.ToArray());
    }
    static void AddDpi(List<string> fields,IntPtr window){
        try{
            IntPtr context=GetWindowDpiAwarenessContext(window);
            fields.Add("dpiContext="+Hex(context));
            try{
                int awareness=GetAwarenessFromDpiAwarenessContext(context);
                fields.Add("awareness="+awareness.ToString(CultureInfo.InvariantCulture));
            }catch(EntryPointNotFoundException){fields.Add("awareness=unavailable");}
            try{fields.Add("dpiMode="+DpiMode(context));}
            catch(EntryPointNotFoundException){fields.Add("dpiMode=unavailable");}
        }catch(EntryPointNotFoundException){fields.Add("dpiContext=unavailable");fields.Add("awareness=unavailable");fields.Add("dpiMode=unavailable");}
        try{fields.Add("dpi="+GetDpiForWindow(window).ToString(CultureInfo.InvariantCulture));}
        catch(EntryPointNotFoundException){fields.Add("dpi=unavailable");}
    }
    static string DpiMode(IntPtr context){
        // DPI contexts are opaque handles. The documented equality API also
        // distinguishes Per-Monitor V2 and GDI-scaled unaware contexts.
        if(context==IntPtr.Zero)return "invalid";
        if(AreDpiAwarenessContextsEqual(context,new IntPtr(-5)))return "unaware-gdi-scaled";
        if(AreDpiAwarenessContextsEqual(context,new IntPtr(-4)))return "per-monitor-v2";
        if(AreDpiAwarenessContextsEqual(context,new IntPtr(-3)))return "per-monitor-v1";
        if(AreDpiAwarenessContextsEqual(context,new IntPtr(-2)))return "system";
        if(AreDpiAwarenessContextsEqual(context,new IntPtr(-1)))return "unaware";
        return "other";
    }
    static string Style(IntPtr window,int index){long value=IntPtr.Size==8?GetWindowLongPtr64(window,index).ToInt64():GetWindowLong32(window,index);return "0x"+unchecked((uint)value).ToString("X8",CultureInfo.InvariantCulture);}
    static string Hex(IntPtr value){return "0x"+unchecked((ulong)value.ToInt64()).ToString("X",CultureInfo.InvariantCulture);}
}
}
