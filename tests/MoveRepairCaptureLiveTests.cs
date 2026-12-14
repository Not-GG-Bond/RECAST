using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using PSAICanvas;

// Explicitly opt-in. Only opens/closes the two generated fixture PNGs.
class MoveRepairCaptureLiveTests {
    static object Run(string js){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{js});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    static int checks;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);checks++;}
    [STAThread]static void Main(string[] args){
        string folder=Path.GetFullPath(args[0]);int testDoc=0;object original=null;
        try{
            original=Run("return app.documents.length?app.activeDocument.id:0;");
            testDoc=Convert.ToInt32(Run("var d=app.open(new File("+Json.Encode(Path.Combine(folder,"fixture-before.png"))+"));d.name='AI Fill Move fixture TEST';return d.id;"));
            string identity=System.Diagnostics.Process.GetProcessesByName("Photoshop")[0].Id+"/"+Guid.NewGuid().ToString("N");
            var before=FillCapture.CaptureMoveRepair(folder,identity,false);File.WriteAllBytes(Path.Combine(folder,"captured-before.png"),before.png);
            Run("var d=app.activeDocument,t=app.open(new File("+Json.Encode(Path.Combine(folder,"fixture-layer-after.png"))+"));t.activeLayer.duplicate(d,ElementPlacement.PLACEATBEGINNING);t.close(SaveOptions.DONOTSAVECHANGES);app.activeDocument=d;d.activeLayer=d.layers[0];d.activeLayer.name='Moved product TEST';d.selection.select([[140,90],[200,90],[200,145],[140,145]]);var channel=d.channels.add();channel.name='Preserved test channel';d.activeChannels=d.componentChannels;return true;");
            string shape=Json.Encode(Run("var d=app.activeDocument,l=d.activeLayer;return {doc:d.id,layer:l.id,layers:d.layers.length,channels:d.channels.length,width:d.width.as('px'),height:d.height.as('px')};"));
            var after=FillCapture.CaptureMoveRepair(folder,identity,true);File.WriteAllBytes(Path.Combine(folder,"captured-after.png"),after.png);File.WriteAllBytes(Path.Combine(folder,"captured-layer.png"),after.layerPng);
            Check(before.documentId==testDoc&&after.documentId==testDoc&&after.layerId!=before.layerId,"real PS captures original document and a newly created cutout layer");
            Check(before.width==256&&before.height==192&&after.width==256&&after.height==192,"before and after retain full document pixel grid");
            Check(shape==Json.Encode(Run("var d=app.activeDocument,l=d.activeLayer;return {doc:d.id,layer:l.id,layers:d.layers.length,channels:d.channels.length,width:d.width.as('px'),height:d.height.as('px')};")),"capture preserves original active layer, layers, alpha channels and canvas size");
            Check(Convert.ToBoolean(Run("try{app.activeDocument.selection.bounds;return false;}catch(e){return true;}")),"after capture immediately deselects the captured visible selection");
            Check(FillCapture.MoveRepairStillCurrent(after,before.historyId),"real PS history identity accepts unchanged after frame and retained before history");
            var analysis=MoveRepairGeometry.Build(before.png,after.png,after.layerPng,Json.Encode(new{matched=true,objectCount=1,ambiguous=false,translationOnly=true,protectedSubjectsIncluded=false,sourceBox=new[]{.05,.08,.4,.55},destinationBox=new[]{.53,.43,.83,.82},source="产品原位",destination="产品新位",instruction="补原位并融合新位"}),CancellationToken.None);
            var a=new MoveRepairPixels(analysis.sourceMask);var b=new MoveRepairPixels(analysis.destinationMask);
            Check(a.Bytes[((35+5)*256+30+20)*4]==255&&b.Bytes[((95+5)*256+150+20)*4]==255,"real captured layer alpha matches product A and B at original coordinates");
            Check(a.Bytes[((35+21)*256+30+21)*4]==0&&b.Bytes[((95+21)*256+150+21)*4]==0,"real captured cutout interior holes remain protected");
            File.WriteAllBytes(Path.Combine(folder,"source-mask.png"),analysis.sourceMask);File.WriteAllBytes(Path.Combine(folder,"destination-mask.png"),analysis.destinationMask);
            Run("app.activeDocument.activeLayer.translate(UnitValue(1,'px'),UnitValue(0,'px'));return true;");
            Check(!FillCapture.MoveRepairStillCurrent(after,before.historyId),"real edit after capture invalidates outdated generation target");
            File.WriteAllText(Path.Combine(folder,"capture.json"),Json.Encode(new{before=before.target,after=after.target,checks=checks,kind="actual-PS-capture-and-geometry-only",imageGeneration=false}));
            Console.WriteLine("Checks: "+checks+"; actual Photoshop fixture only; no language/image model, no user document edits.");
        }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}
        finally{
            if(testDoc!=0)try{Run("for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id==="+testDoc+")app.documents[i].close(SaveOptions.DONOTSAVECHANGES);return true;");}catch(Exception e){Console.WriteLine("CLEANUP: "+e.Message);}
            if(original!=null && Convert.ToInt32(original)>0)try{Run("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+original+")app.activeDocument=app.documents[i];return true;");}catch{}
        }
    }
}
