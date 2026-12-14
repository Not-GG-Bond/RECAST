using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PSAICanvas {
// Native crop preview rejects COM. Address the Return message to Photoshop's
// main message queue, never to the foreground application or WebView editor.
internal static class CropCommit {
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint message,IntPtr key,IntPtr flags);
    internal static bool IsPreview(string title,string document) {
        if(string.IsNullOrEmpty(document) || !title.StartsWith(document+" @ ",StringComparison.Ordinal))return false;
        return Regex.IsMatch(title.Substring(document.Length),@"^ @ [^()]+\((裁剪预览|Crop Preview), [^()]+\) \*?$",RegexOptions.IgnoreCase);
    }
    internal static bool TryCommit(IntPtr main,string document,Func<bool> allowed) {
        if(main==IntPtr.Zero || !IsWindowEnabled(main) || !allowed() || !IsPreview(PhotoshopWindow.Title(main),document))return false;
        // Recheck at dispatch; a user switching document, opening a dialog or
        // holding a key/mouse button must leave the request waiting.
        if(!allowed() || !IsWindowEnabled(main) || !IsPreview(PhotoshopWindow.Title(main),document))return false;
        if(!PostMessage(main,0x100,new IntPtr(13),new IntPtr(0x001C0001)))return false;
        PostMessage(main,0x101,new IntPtr(13),new IntPtr(unchecked((int)0xC01C0001)));
        return true;
    }
}
}
