// Explicit opt-in regression for the user's named open image. All edits and
// snapshots run on a disposable duplicate; this test never saves the source.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using PSAICanvas;

class CurrentImageReturnTests {
    static object Run(string code) {
        try { return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code}); }
        catch(TargetInvocationException e) { throw e.InnerException??e; }
    }
    static void Check(bool value,string message) { if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message); }
    static void Snapshot(string folder,string name) { File.WriteAllBytes(Path.Combine(folder,name),FillCapture.CaptureClipboard(folder).Png); }
    [STAThread]static void Main(string[] args) {
        Dictionary<string,object> session=null;
        try {
            if(args.Length!=2)throw new ArgumentException("Expected artifact folder and exact source document name");
            string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
            session=(Dictionary<string,object>)Run("var name="+Json.Encode(args[1])+",source=null,previous=app.activeDocument;for(var i=0;i<app.documents.length;i++)if(app.documents[i].name===name){if(source)throw new Error('Ambiguous document name');source=app.documents[i];}if(!source)throw new Error('Named source is not open');app.activeDocument=source;var saved,layers,history,d;try{saved=source.saved;layers=source.layers.length;history=source.historyStates.length;d=source.duplicate('AI Fill current image roundtrip TEST',true);}catch(e){app.activeDocument=previous;throw e;}return {original:previous.id,source:source.id,saved:saved,layers:layers,history:history,test:d.id};");
            Snapshot(folder,"before.png");
            var captured=FillCapture.CaptureForGeneration(folder,"auto","Keep every original pixel");
            var meta=(Dictionary<string,object>)captured["meta"];
            Check(Json.Bool(meta,"global") && !Json.Bool(meta,"expand"),"the actual opaque image without a selection captures as a global edit");
            string data=Json.Str(captured,"image"),image=Path.Combine(folder,"raw-return.png");
            File.WriteAllBytes(image,PngColorProfile.AsSrgb(Convert.FromBase64String(data.Substring(data.IndexOf(',')+1))));
            meta["batchId"]=Guid.NewGuid().ToString("N");meta["variant"]=1;meta["variantCount"]=2;
            BatchLayer.SetCanvas(meta,image);
            int layer=BatchLayer.Apply(image,meta,0,new[]{Json.Str(meta,"containerFile")},true);
            Snapshot(folder,"after-raw.png");
            string graded=Path.Combine(folder,"graded-return.png");File.Copy(image,graded);ColorPreset.ApplyFile(graded);
            var second=new Dictionary<string,object>(meta);second["variant"]=2;BatchLayer.SetCanvas(second,graded,meta);
            Check(BatchLayer.Apply(graded,second,layer,new[]{Json.Str(meta,"containerFile")},true)==layer,"the preset variation reuses the same outer layer and PSD");
            Snapshot(folder,"after-preset.png");
            BatchLayer.Apply(image,meta,layer,new[]{Json.Str(meta,"containerFile")},true);
            Snapshot(folder,"after-switch-back.png");
            Check(Convert.ToInt32(Run("return app.activeDocument.layers.length;"))==2,"raw and preset variations add only one outer layer");
            File.WriteAllText(Path.Combine(folder,"session.json"),Json.Encode(new{session=session,meta=meta}));
        } catch(Exception e) { Console.WriteLine("FAIL: "+e);Environment.ExitCode=1; }
        finally {
            if(session!=null) {
                try {
                    Run("var s="+Json.Encode(session)+";for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===s.test)app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.original)app.activeDocument=app.documents[i];return true;");
                    Check(Convert.ToBoolean(Run("var s="+Json.Encode(session)+";for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.source){var d=app.documents[i],previous=app.activeDocument;try{app.activeDocument=d;return d.saved===s.saved && d.layers.length===s.layers && d.historyStates.length===s.history;}finally{app.activeDocument=previous;}}return false;")),"the user's source image keeps its saved state, layers and history");
                } catch(Exception e) { Console.WriteLine("FAIL: cleanup: "+e);Environment.ExitCode=1; }
            }
        }
    }
}
