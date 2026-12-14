using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PSAICanvas;
class ReturnRoundtripTests {
    static object Run(string code){try{return typeof(Photoshop).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    [STAThread]static void Main(string[] args){try{Test(Path.GetFullPath(args[0]));}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
    static void Test(string folder){Directory.CreateDirectory(folder);var session=(Dictionary<string,object>)Run("var old=app.documents.length?app.activeDocument.id:0,d=app.documents.add(UnitValue(320,'px'),UnitValue(240,'px'),300,'AI Fill return color TEST',NewDocumentMode.RGB,DocumentFill.WHITE);d.colorProfileType=ColorProfile.WORKING;var p=d.colorProfileName;var c=new SolidColor();c.rgb.red=190;c.rgb.green=80;c.rgb.blue=65;d.selection.selectAll();d.selection.fill(c);d.colorProfileType=ColorProfile.NONE;return {original:old,test:d.id,working:p};");
        try{
            Console.WriteLine("Working profile: "+session["working"]);
            var capture=FillCapture.Capture(folder);var meta=(Dictionary<string,object>)capture["meta"];
            string png=Path.Combine(folder,"roundtrip-"+Guid.NewGuid().ToString("N")+".png");string data=(string)capture["image"];
            File.WriteAllBytes(png,PngColorProfile.AsSrgb(Convert.FromBase64String(data.Substring(data.IndexOf(',')+1))));
            string sample="var d=app.activeDocument,c=d.colorSamplers.add([UnitValue(120,'px'),UnitValue(100,'px')]),v=c.color.rgb,o={r:v.red,g:v.green,b:v.blue};c.remove();return o;";
            var before=(Dictionary<string,object>)Run(sample);BatchLayer.SetCanvas(meta,png);meta["variant"]=1;meta["variantCount"]=4;
            int layer=BatchLayer.Apply(png,meta,0,new[]{Json.Str(meta,"containerFile")},true);var after=(Dictionary<string,object>)Run(sample);
            double delta=new[]{"r","g","b"}.Max(k=>Math.Abs(Convert.ToDouble(before[k])-Convert.ToDouble(after[k])));
            Console.WriteLine("Before: "+Json.Encode(before)+" After: "+Json.Encode(after));
            if(delta>1.1)throw new Exception("Untagged document no-op color roundtrip changed RGB by "+delta);
            Console.WriteLine("PASS: untagged source / actual working RGB / 300 dpi / nested batch smart-object no-op preserves color");
        }finally{Run("var s="+Json.Encode(session)+";for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===s.test || app.documents[i].name==='AI Fill Variant')app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.original)app.activeDocument=app.documents[i];return true;");}
    }
}
