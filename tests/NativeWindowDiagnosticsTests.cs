using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using PSAICanvas;

class NativeWindowDiagnosticsTests {
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    static int checks;
    static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;Console.WriteLine("PASS: "+message);}
    static string Hex(IntPtr value){return "0x"+unchecked((ulong)value.ToInt64()).ToString("X",CultureInfo.InvariantCulture);}
    [STAThread]static void Main(){try{
        Check(NativeWindowDiagnostics.Describe(IntPtr.Zero)=="hwnd=0x0 exists=false","a null handle returns bounded metadata without invoking window APIs");
        Check(NativeWindowDiagnostics.Describe(new IntPtr(1)).Contains("exists=false"),"a stale or invalid handle does not throw");
        string sentinel="DO_NOT_LOG_TITLE_"+Guid.NewGuid().ToString("N");
        using(var form=new Form{Text=sentinel,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(-32000,-32000),Size=new Size(120,80)})
        using(var child=new Panel()){
            // Create only our own invisible HWNDs. No Show(), desktop capture,
            // external application lookup, reparenting, or DPI change occurs.
            IntPtr root=form.Handle;form.Controls.Add(child);IntPtr nested=child.Handle;
            string rootBefore=NativeWindowDiagnostics.Describe(root),childBefore=NativeWindowDiagnostics.Describe(nested);
            Check(rootBefore.Contains("exists=true") && childBefore.Contains("exists=true"),"our invisible WinForms windows expose live HWND metadata");
            Check(rootBefore.Contains("pid="+Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture)+" "),"the report identifies our own process");
            Check(rootBefore.Contains("tid="+GetCurrentThreadId().ToString(CultureInfo.InvariantCulture)+" "),"the report identifies the native window thread");
            Check(childBefore.Contains("parent="+Hex(root)+" "),"nested-window metadata preserves the exact native parent handle");
            foreach(string field in new[]{"style=0x","exStyle=0x","dpiContext=","awareness=","dpiMode=","dpi="})Check(rootBefore.Contains(field),"the report includes "+field.TrimEnd('='));
            Check(!rootBefore.Contains(sentinel) && !childBefore.Contains(sentinel),"window titles are excluded from diagnostic output");
            for(int index=0;index<100;index++){
                if(NativeWindowDiagnostics.Describe(root)!=rootBefore || NativeWindowDiagnostics.Describe(nested)!=childBefore)throw new Exception("Read-only diagnostics changed native window metadata.");
            }
            Check(true,"100 repeated reads leave parent, styles, and DPI unchanged");
            Check(!form.Visible && !child.Visible,"diagnostic reads never display the fixture windows");
            Console.WriteLine("ROOT: "+rootBefore);Console.WriteLine("CHILD: "+childBefore);
        }
        Console.WriteLine("Completed "+checks+" read-only native diagnostics checks without Photoshop or DPI setters.");
    }catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}}
}
