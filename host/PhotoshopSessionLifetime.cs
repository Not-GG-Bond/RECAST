using System;

namespace PSAICanvas {
// A WebView/native child belongs to one Photoshop lifetime. Never transplant
// its HWND/input queue into a replacement Photoshop process after a crash.
public sealed class PhotoshopSessionLifetime {
    string session="";
    bool ended;
    public bool Observe(string current) {
        if(ended)return false;
        if(session.Length==0){if(!string.IsNullOrEmpty(current))session=current;return true;}
        if(current!=session){ended=true;return false;}
        return true;
    }
}
}
