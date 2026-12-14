using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PSAICanvas;

// Replay a recorded provider response on a disposable copy of its PS source.
class ScenePlacementTests {
    static object Ps(string script) {
        try { return typeof(Photoshop).GetMethod("RunWithoutRedraw", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null,new object[]{script}); }
        catch(TargetInvocationException e) { throw e.InnerException ?? e; }
    }
    [STAThread] static int Main(string[] args) {
        var folder=Path.GetFullPath(args[0]);
        var previous=Convert.ToInt32(Ps("return app.documents.length?app.activeDocument.id:0;"));
        var copy=Path.Combine(folder,"scene-"+Guid.NewGuid().ToString("N")+".png");
        File.Copy(args[1],copy);
        int doc=0;
        try {
            var meta=Json.Object(File.ReadAllText(Path.Combine(folder,"meta.json")));
            doc=Convert.ToInt32(Ps("return app.open(new File("+Json.Encode(copy)+")).id;"));
            meta["docId"]=doc;
            meta["docName"]=Path.GetFileName(copy);
            meta["sourceLayerId"]=Ps("return app.activeDocument.activeLayer.id;");
            if(args.Length>2 && args[2]=="--recapture"){
                var rect=File.ReadAllText(Path.Combine(folder,"selection.json"));
                Ps("app.activeDocument.selection.select("+rect+",SelectionType.REPLACE,0,false);return true;");
                var capture=FillCapture.CaptureForGeneration(folder,"auto","");
                File.WriteAllText(Path.Combine(folder,"meta.json"),Json.Encode(capture["meta"]));
                foreach(var key in new[]{"image","mask","preview"}){
                    string data=Json.Str(capture,key);
                    File.WriteAllBytes(Path.Combine(folder,(key=="image"?"source":key)+".png"),Convert.FromBase64String(data.Substring(data.IndexOf(',')+1)));
                }
                return 0;
            }
            var correction=Json.Array(Json.Object("{\"items\":"+File.ReadAllText(Path.Combine(folder,"correction.json"))+"}"),"items")[0] as Dictionary<string,object>;
            var bleed=correction["bleed"] as Dictionary<string,object>;
            if(bleed!=null) {
                var b=((IEnumerable)meta["bounds"]).Cast<object>().Select(Convert.ToDouble).ToArray();
                double x=Convert.ToDouble(bleed["targetX"]),y=Convert.ToDouble(bleed["targetY"]);
                meta["placementBounds"]=new[]{b[0]-x,b[1]-y,b[2]+x,b[3]+y};
            }
            FillCapture.Place(Path.Combine(folder,"patch.png"),meta);
            File.WriteAllBytes(Path.Combine(folder,"photoshop.png"),FillCapture.CaptureClipboard(folder).Png);
            return 0;
        } finally {
            Ps("var old="+previous+",id="+doc+";for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===id)app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===old)app.activeDocument=app.documents[i];return true;");
            File.Delete(copy);
        }
    }
}
