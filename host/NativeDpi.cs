using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PSAICanvas {
// Invoke once on the STA entry thread before EnableVisualStyles, any Form,
// HWND, or WebView. Every setter below targets this process only; none accepts
// a process handle or a Photoshop HWND. Never change the DPI mode on attach.
public static class NativeDpi {
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("shcore.dll")]static extern int SetProcessDpiAwareness(int awareness);
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")]static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")]static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")]static extern bool AreDpiAwarenessContextsEqual(IntPtr first,IntPtr second);
    [DllImport("shcore.dll")]static extern int GetProcessDpiAwareness(IntPtr process,out int awareness);
    static readonly object gate=new object();
    static string initialized;
    public static string Initialize(){
        lock(gate){
            if(initialized!=null)return initialized;
            var fields=new List<string>();
            bool diagnostic=false;
            try{diagnostic=StartupDiagnosticMode.FromEnvironment().IsDiagnostic;}
            catch(ArgumentException){fields.Add("startupMode=invalid");}
            bool requestedLegacy=string.Equals((Environment.GetEnvironmentVariable("RECAST_DIAGNOSTIC_DPI")??"").Trim(),"legacy",StringComparison.OrdinalIgnoreCase);
            bool legacy=diagnostic && requestedLegacy;
            fields.Add("requested="+(legacy?"legacy-unchanged":"per-monitor-v2"));
            fields.Add("diagnostic="+(diagnostic?"true":"false"));
            if(requestedLegacy && !diagnostic)fields.Add("legacyOverride=ignored-outside-diagnostics");
            if(legacy)fields.Add("initialization=skipped-for-diagnostic-control");else Enable(fields);
            ReadActual(fields);
            initialized=string.Join(" ",fields.ToArray());
            return initialized;
        }
    }
    static void Enable(List<string> fields){
        try{
            bool success=SetProcessDpiAwarenessContext(new IntPtr(-4));
            int error=success?0:Marshal.GetLastWin32Error();
            fields.Add("pmv2="+(success?"true":"false"));fields.Add("pmv2Error="+error.ToString(CultureInfo.InvariantCulture));
            // Access denied means the process mode was already established.
            // A thread override here would create a different DPI tree again.
            if(success || error==5)return;
        }catch(EntryPointNotFoundException){fields.Add("pmv2=unavailable");}
        catch(DllNotFoundException){fields.Add("pmv2=unavailable");}
        catch(BadImageFormatException){fields.Add("pmv2=unavailable");}
        catch(ExternalException){fields.Add("pmv2=read-failed");}
        try{
            int result=SetProcessDpiAwareness(2);
            fields.Add("perMonitorFallback=0x"+unchecked((uint)result).ToString("X8",CultureInfo.InvariantCulture));
            if(result==0 || result==unchecked((int)0x80070005))return;
        }catch(EntryPointNotFoundException){fields.Add("perMonitorFallback=unavailable");}
        catch(DllNotFoundException){fields.Add("perMonitorFallback=unavailable");}
        catch(BadImageFormatException){fields.Add("perMonitorFallback=unavailable");}
        catch(ExternalException){fields.Add("perMonitorFallback=read-failed");}
        try{
            bool success=SetProcessDPIAware();
            fields.Add("systemFallback="+(success?"true":"false"));
            fields.Add("systemError="+(success?0:Marshal.GetLastWin32Error()).ToString(CultureInfo.InvariantCulture));
        }catch(EntryPointNotFoundException){fields.Add("systemFallback=unavailable");}
        catch(DllNotFoundException){fields.Add("systemFallback=unavailable");}
        catch(BadImageFormatException){fields.Add("systemFallback=unavailable");}
        catch(ExternalException){fields.Add("systemFallback=read-failed");}
    }
    static void ReadActual(List<string> fields){
        try{
            IntPtr context=GetThreadDpiAwarenessContext();
            fields.Add("actualContext=0x"+unchecked((ulong)context.ToInt64()).ToString("X",CultureInfo.InvariantCulture));
            fields.Add("awareness="+GetAwarenessFromDpiAwarenessContext(context).ToString(CultureInfo.InvariantCulture));
            string mode="other";
            if(AreDpiAwarenessContextsEqual(context,new IntPtr(-4)))mode="per-monitor-v2";
            else if(AreDpiAwarenessContextsEqual(context,new IntPtr(-3)))mode="per-monitor-v1";
            else if(AreDpiAwarenessContextsEqual(context,new IntPtr(-2)))mode="system";
            else if(AreDpiAwarenessContextsEqual(context,new IntPtr(-5)))mode="unaware-gdi-scaled";
            else if(AreDpiAwarenessContextsEqual(context,new IntPtr(-1)))mode="unaware";
            fields.Add("mode="+mode);
        }catch(EntryPointNotFoundException){fields.Add("actualContext=unavailable");}
        catch(DllNotFoundException){fields.Add("actualContext=unavailable");}
        catch(BadImageFormatException){fields.Add("actualContext=unavailable");}
        catch(ExternalException){fields.Add("actualContext=read-failed");}
        try{
            int awareness;int result=GetProcessDpiAwareness(IntPtr.Zero,out awareness);
            fields.Add(result==0?"processAwareness="+awareness.ToString(CultureInfo.InvariantCulture):"processAwarenessError=0x"+unchecked((uint)result).ToString("X8",CultureInfo.InvariantCulture));
        }catch(EntryPointNotFoundException){fields.Add("processAwareness=unavailable");}
        catch(DllNotFoundException){fields.Add("processAwareness=unavailable");}
        catch(BadImageFormatException){fields.Add("processAwareness=unavailable");}
        catch(ExternalException){fields.Add("processAwareness=read-failed");}
    }
}
}
