using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Drawing;
using PSAICanvas;
class GenerationCaptureTests {
    static int passed;
    static int testDocument;
    static object Run(string script){
        if(testDocument>0)script="if(app.documents.length!==1||app.activeDocument.id!=="+testDocument+")throw Error('test document changed');"+script;
        try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{script});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);passed++;Console.WriteLine("PASS: "+text);}
    static void Select(){Run("app.activeDocument.selection.select([[48,32],[150,35],[140,100],[50,100]]);return true;");}
    static string Selection(){return Json.Encode(Run("var d=app.activeDocument;try{var s=d.selection.bounds;return [s[0].as('px'),s[1].as('px'),s[2].as('px'),s[3].as('px')];}catch(e){return null;}"));}
    static Bitmap Decode(string value){return new Bitmap(new MemoryStream(Convert.FromBase64String(value.Split(',')[1])));}
    static string State(){return Json.Encode(Run("var d=app.activeDocument;return {id:d.id,count:app.documents.length,layers:d.layers.length,active:d.activeLayer.id,history:d.historyStates.length,channels:d.channels.length,saved:d.saved,width:d.width.as('px'),height:d.height.as('px')};"));}
    [STAThread]static void Main(string[] args){Dictionary<string,object> session=null;string folder=Path.GetFullPath(args[0]);Directory.CreateDirectory(folder);
        try{
            session=(Dictionary<string,object>)Run("if(app.documents.length)throw Error('Please close all Photoshop documents before running this test');var previous=0,d=app.documents.add(UnitValue(256,'px'),UnitValue(160,'px'),72,'RECAST-META-IMAGEPATH-BACKGROUND',NewDocumentMode.RGB,DocumentFill.WHITE);return {previous:previous,test:d.id};");
            testDocument=Convert.ToInt32(session["test"]);
            Select();string selection=Selection();FillCapture.Capture(folder);
            Check(Selection()==selection,"ordinary snapshot preserves original selection");
            FillCapture.CaptureReference(folder);Check(Selection()==selection,"current-image reference capture preserves original selection");
            bool failed=false;try{FillCapture.CaptureForGeneration(Path.Combine(folder,"missing","folder"),"fill","");}catch{failed=true;}
            Check(failed && Selection()==selection,"failed export keeps original selection intact");
            var stale=(Dictionary<string,object>)Run("var r=new ActionReference();r.putEnumerated(charIDToTypeID('HstS'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));return {docId:app.activeDocument.id,captureHistoryId:executeActionGet(r).getInteger(stringIDToTypeID('ID'))};");
            Run("app.activeDocument.selection.select([[3,3],[20,3],[20,18],[3,18]]);return true;");string changed=Selection();
            typeof(FillCapture).GetMethod("ReleaseCapturedSelection",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{stale});
            Check(Selection()==changed,"new user selection made between capture and completion is never cleared");
            foreach(string mode in new[]{"fill","auto"}){
                Select();var captured=FillCapture.CaptureForGeneration(folder,mode,"");
                var meta=(Dictionary<string,object>)captured["meta"];
                Check(!Json.Bool(meta,"expand") && Json.Str(captured,"mask").StartsWith("data:image/png;base64,"),"blank "+mode+" prompt captures selection and mask successfully");
                Check(Selection()=="null","successful generation capture immediately clears source selection in "+mode+" mode");
                string patch=Path.Combine(folder,"patch.png");File.WriteAllBytes(patch,Convert.FromBase64String(Json.Str(captured,"image").Split(',')[1]));
                Run("app.activeDocument.selection.select([[8,8],[30,8],[30,23],[8,23]]);return true;");string later=Selection();
                FillCapture.Place(patch,meta,true);Check(Selection()==later,"placement preserves selection created after capture in "+mode+" mode");File.Delete(patch);
            }
            Run("app.activeDocument.selection.deselect();app.activeDocument.flatten();return true;");
            string intact=State();Dictionary<string,object> globalCapture=null;
            foreach(string prompt in new[]{"","整体改为冷色调"}){
                var whole=FillCapture.CaptureForGeneration(folder,"auto",prompt);var meta=(Dictionary<string,object>)whole["meta"];
                globalCapture=whole;
                Check(Json.Bool(meta,"global") && !Json.Bool(meta,"expand") && !Json.Bool(meta,"autoExpand") && !Json.Bool(meta,"selection"),"opaque canvas without selection uses full-image editing: "+(prompt.Length==0?"blank prompt":"typed prompt"));
                Check(Json.Encode(meta["bounds"])=="[0,0,256,160]","full-image edit retains exact original canvas bounds");
                using(var mask=Decode(Json.Str(whole,"mask")))using(var image=Decode(Json.Str(whole,"image"))){
                    bool full=mask.Width==256 && mask.Height==160 && image.Width==256 && image.Height==160;
                    for(int y=0;y<mask.Height && full;y++)for(int x=0;x<mask.Width;x++)if(mask.GetPixel(x,y).A!=0){full=false;break;}
                    Check(full,"full-image mask allows editing every pixel, including all four edges");
                }
                Check(State()==intact && Selection()=="null","global capture preserves source history, layers, channels and absence of selection");
            }
            string fullFile=Path.Combine(folder,"full-return.png");
            using(var image=new Bitmap(512,320)){using(var graphics=Graphics.FromImage(image))graphics.Clear(Color.CornflowerBlue);using(var stream=new MemoryStream()){image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);File.WriteAllBytes(fullFile,PngColorProfile.AsSrgb(stream.ToArray()));}}
            int fullLayer=FillCapture.Place(fullFile,(Dictionary<string,object>)globalCapture["meta"],true);File.Delete(fullFile);
            var returned=(Dictionary<string,object>)Run("var d=app.activeDocument,r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),"+fullLayer+");var t=executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform'));return {layers:d.layers.length,left:t.getDouble(0),top:t.getDouble(1),right:t.getDouble(4),bottom:t.getDouble(5)};");
            Check(Convert.ToInt32(returned["layers"])==2 && Selection()=="null","full-image result loads as one new layer without creating a source selection");
            Check(Math.Abs(Convert.ToDouble(returned["left"]))<.05 && Math.Abs(Convert.ToDouble(returned["top"]))<.05 && Math.Abs(Convert.ToDouble(returned["right"])-256)<.05 && Math.Abs(Convert.ToDouble(returned["bottom"])-160)<.05,"higher-resolution full-image result aligns to all four original canvas edges");
            Run("var d=app.activeDocument;d.flatten();d.backgroundLayer.isBackgroundLayer=false;d.selection.select([[40,30],[100,30],[100,90],[40,90]]);d.selection.clear();d.selection.deselect();return true;");
            var hole=FillCapture.CaptureForGeneration(folder,"auto","");
            var holeMeta=(Dictionary<string,object>)hole["meta"];
            Check(Json.Bool(holeMeta,"global") && !Json.Bool(holeMeta,"autoExpand"),"internal transparency after deselect is a full-image edit");
            using(var mask=Decode(Json.Str(hole,"mask")))Check(mask.GetPixel(0,0).A==0 && mask.GetPixel(80,60).A==0 && mask.GetPixel(255,159).A==0,"corner and cleared interior are equally editable");
            Run("app.activeDocument.resizeCanvas(UnitValue(320,'px'),UnitValue(240,'px'),AnchorPosition.MIDDLECENTER);return true;");
            string expandedState=State();var expansion=FillCapture.CaptureForGeneration(folder,"auto","");var expanded=(Dictionary<string,object>)expansion["meta"];
            Check(Json.Bool(expanded,"expand") && Json.Bool(expanded,"autoExpand") && !Json.Bool(expanded,"global"),"transparent expanded canvas retains automatic outpainting");
            using(var mask=Decode(Json.Str(expansion,"mask")))Check(mask.GetPixel(0,0).A==0 && mask.GetPixel(160,120).A==255,"outpainting mask fills blank border and protects existing image");
            Check(State()==expandedState && Selection()=="null","expansion capture preserves the original document");
            Select();var selected=FillCapture.CaptureForGeneration(folder,"auto","调整选区");var selectedMeta=(Dictionary<string,object>)selected["meta"];
            Check(Json.Bool(selectedMeta,"selection") && !Json.Bool(selectedMeta,"global") && !Json.Bool(selectedMeta,"expand"),"explicit pixel selection takes priority over transparent canvas edges");
            Check(Directory.GetFiles(folder).Length==0,"all image and mask temporary files cleaned up");
        }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}
        finally{
            testDocument=0;
            if(session!=null)try{Run("var s="+Json.Encode(session)+";for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===s.test && app.documents[i].name==='RECAST-META-IMAGEPATH-BACKGROUND')app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.previous){app.activeDocument=app.documents[i];break;}return true;");Check(Convert.ToBoolean(Run("return !app.documents.length || app.activeDocument.id==="+session["previous"]+";")),"isolated test closed and original user document restored");}catch(Exception e){Console.WriteLine("FAIL cleanup: "+e);Environment.ExitCode=1;}
        }
        Console.WriteLine(passed+" checks passed");
    }
}
