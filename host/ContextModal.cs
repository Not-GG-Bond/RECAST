using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace PSAICanvas {
// Only a deliberate click can request one of these native actions. Photoshop's
// Esc preference can commit a type edit, so never approximate Cancel with Esc.
internal static class ContextModal {
    internal static string[] Labels(string tool,string command){
        switch(tool+"/"+command){
            case "text/confirmEdit":return new[]{"点按可提交对文字图层所做的编辑","提交当前编辑","Commit any current edits"};
            case "text/cancelEdit":return new[]{"点按可取消对文字图层所做的编辑","取消当前编辑","Cancel any current edits"};
            case "transform/confirmEdit":return new[]{"提交变换 (Enter)","提交变换(Enter)","Commit transform (Enter)"};
            case "transform/cancelEdit":return new[]{"取消变换(Esc)","取消变换 (Esc)","Cancel transform (Esc)"};
            case "transform/flipX":return new[]{"水平翻转","Flip Horizontal"};
            case "transform/flipY":return new[]{"垂直翻转","Flip Vertical"};
            case "transform/turnLeft":return new[]{"逆时针旋转","Rotate counterclockwise"};
            case "transform/turnRight":return new[]{"顺时针旋转","Rotate clockwise"};
            default:return new string[0];
        }
    }
    static bool Matches(AutomationElement element,int pid,string[] labels){
        var info=element.Current;
        return info.ProcessId==pid && info.IsEnabled && !info.IsOffscreen && info.ControlType==ControlType.Button &&
            (labels.Contains(info.Name) || labels.Contains(info.HelpText));
    }
    internal static bool TryInvoke(IntPtr window,int pid,string tool,string action,Func<bool> valid){
        var labels=Labels(tool,action);if(labels.Length==0 || !valid())return false;
        var root=AutomationElement.FromHandle(window);
        if(root==null || root.Current.ProcessId!=pid)return false;
        var candidates=root.FindAll(TreeScope.Descendants,new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty,pid),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
            new PropertyCondition(AutomationElement.IsEnabledProperty,true),
            new PropertyCondition(AutomationElement.IsOffscreenProperty,false)));
        AutomationElement found=null;bool hasConfirm=false;
        foreach(AutomationElement item in candidates){
            if(Matches(item,pid,Labels(tool,"confirmEdit")))hasConfirm=true;
            if(!Matches(item,pid,labels))continue;
            if(found!=null)return false;
            found=item;
        }
        if(!hasConfirm || found==null || !Matches(found,pid,labels))return false;
        // Windows' generic InvokePattern proxy may synthesize input to focus a
        // button. Use only a real, uniquely identified child HWND, with no
        // focus change, mouse/keyboard injection, or blind retry on timeout.
        IntPtr child=new IntPtr(found.Current.NativeWindowHandle),result;uint owner;
        var type=new StringBuilder(128);
        if(child==IntPtr.Zero || GetClassName(child,type,type.Capacity)==0 ||
            !(type.ToString()=="Button" || type.ToString().StartsWith("WindowsForms10.BUTTON.",StringComparison.Ordinal)) ||
            !valid() || !IsChild(window,child) || GetWindowThreadProcessId(child,out owner)==0 || owner!=(uint)pid ||
            !IsWindowEnabled(child) || !IsWindowVisible(child) || !Matches(found,pid,labels) || !valid())return false;
        return SendMessageTimeout(child,0x00F5,IntPtr.Zero,IntPtr.Zero,0x22,450,out result)!=IntPtr.Zero;
    }
    [DllImport("user32.dll")]static extern bool IsChild(IntPtr parent,IntPtr child);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,StringBuilder type,int capacity);
    [DllImport("user32.dll")]static extern IntPtr SendMessageTimeout(IntPtr hwnd,uint message,IntPtr wp,IntPtr lp,uint flags,uint timeout,out IntPtr result);
}
}
