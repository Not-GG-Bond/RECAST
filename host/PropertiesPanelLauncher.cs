using System;
using System.Runtime.InteropServices;
namespace PSAICanvas {
internal static class PropertiesPanelLauncher {
    [DllImport("user32.dll",SetLastError=true)]static extern bool PostMessage(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr window);
    internal static void Open(IntPtr photoshop,int command){
        if(!IsWindow(photoshop))throw new Exception("Photoshop 窗口已关闭，请重新打开插件。");
        if(command==0 || command<Int16.MinValue || command>UInt16.MaxValue)throw new Exception("RECAST 属性尚未注册，请在设置里重新检查属性面板。");
        // UXP entries have dynamic, signed menu IDs. Resolve the installed entry
        // each time, then dispatch it through Photoshop's own menu handler.
        if(!PostMessage(photoshop,0x0111,new IntPtr(unchecked((ushort)command)),IntPtr.Zero))throw new Exception("未能打开 RECAST 属性，请稍后再试。");
    }
}
}
