using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PSAICanvas {
// Native crop preview rejects COM. Address the Return message to Photoshop's
// main message queue, never to the foreground application or WebView editor.
internal static class CropCommit {
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint message,IntPtr key,IntPtr flags);
    // The dirty star and the space before it are both optional. Require the
    // full native preview token, a zoom percent and the original document.
    internal static bool IsPreview(string title,string document) {
        if(string.IsNullOrEmpty(title) || string.IsNullOrEmpty(document) || !title.StartsWith(document+" @ ",StringComparison.Ordinal))return false;
        return Regex.IsMatch(title.Substring(document.Length),@"^ @ \s*\d+(?:[.,]\d+)?\s*%\s*[(（]\s*(?:裁剪预览|裁切预览|裁剪預覽|裁切預覽|Crop\s+Preview)\s*[,，]\s*[^()（）\r\n]+[)）]\s*\*?\s*$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }
    internal static bool TryCommit(IntPtr main,string document,Func<bool> allowed) {
        return Dispatch(main,document,allowed,null);
    }
    // Some native crop sessions keep the original layer caption. A rejected
    // COM read alone never qualifies: require a recent explicit crop command
    // and a previously observed crop tool in the very same document window.
    internal static bool CanUseToolProof(bool explicitCrop,bool rejected,bool sameWindow,string flags,string observed,string current,long ageMs){
        return explicitCrop && rejected && sameWindow && (flags=="01" || flags=="11") &&
            !String.IsNullOrEmpty(observed) && observed==current && ageMs>=0 && ageMs<=60000;
    }
    internal static bool CanDispatch(bool explicitCrop,bool originalWindow,bool safeFocus,bool stillCurrent,long elapsedMs){
        return explicitCrop && originalWindow && safeFocus && stillCurrent && elapsedMs>=0 && elapsedMs<3000;
    }
    internal static bool Dispatch(IntPtr main,string document,Func<bool> allowed,string verifiedCaption){
        return Finish(main,document,allowed,verifiedCaption,false);
    }
    internal static bool Finish(IntPtr main,string document,Func<bool> allowed,string verifiedCaption,bool cancel){
        if(main==IntPtr.Zero || String.IsNullOrEmpty(document) || (cancel && verifiedCaption!=null))return false;
        for(int i=0;i<2;i++){
            if(!IsWindowEnabled(main) || !allowed())return false;
            string title=PhotoshopWindow.Title(main);
            if(!IsPreview(title,document) && (verifiedCaption==null || title!=verifiedCaption || !title.StartsWith(document+" @ ",StringComparison.Ordinal)))return false;
        }
        var key=new IntPtr(cancel?27:13);int scan=cancel?0x00010001:0x001C0001;
        if(!PostMessage(main,0x100,key,new IntPtr(scan)))return false;
        PostMessage(main,0x101,key,new IntPtr(scan|unchecked((int)0xC0000000)));
        return true;
    }
}
}
