using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using PSAICanvas;
class CanvasReferenceCaptureTests {
    static int passes;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);passes++;Console.WriteLine("PASS: "+name);}
    static object Run(string body){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{body});}catch(TargetInvocationException ex){throw ex.InnerException??ex;}}
    static string State(){return Json.Encode(Run(@"var d=app.activeDocument,channels=[],selected=[],b=null;for(var i=0;i<d.activeChannels.length;i++)channels.push(d.activeChannels[i].name);try{var r=new ActionReference();r.putProperty(charIDToTypeID('Prpr'),stringIDToTypeID('targetLayersIDs'));r.putEnumerated(charIDToTypeID('Dcmn'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));var list=executeActionGet(r).getList(stringIDToTypeID('targetLayersIDs'));for(var i=0;i<list.count;i++)selected.push(list.getReference(i).getIdentifier());}catch(ignore){}try{var s=d.selection.bounds;b=[s[0].as('px'),s[1].as('px'),s[2].as('px'),s[3].as('px')];}catch(ignore){}return {doc:d.id,count:app.documents.length,layer:d.activeLayer.id,layers:d.layers.length,selected:selected,channels:channels,selection:b,histories:d.historyStates.length,saved:d.saved,tool:app.currentTool,units:String(app.preferences.rulerUnits),dialogs:String(app.displayDialogs)};"));}
    [STAThread] static void Main(string[] args){try{Test(Path.GetFullPath(args[0]));Console.WriteLine(passes+" PASS, 0 FAIL");}catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}}
    static void Test(string folder){
        Directory.CreateDirectory(folder);Dictionary<string,object> session=null;
        try{
            session=(Dictionary<string,object>)Run(@"var previous=app.documents.length?app.activeDocument.id:0,units=app.preferences.rulerUnits,dialogs=app.displayDialogs;var d=app.documents.add(UnitValue(512,'px'),UnitValue(320,'px'),72,'AI Fill reference CAPTURE TEST',NewDocumentMode.RGB,DocumentFill.TRANSPARENT),c=new SolidColor();function fill(r,g,b){c.rgb.red=r;c.rgb.green=g;c.rgb.blue=b;d.selection.fill(c);}d.selection.selectAll();fill(60,120,180);var base=d.activeLayer;var visible=d.artLayers.add();d.selection.select([[256,0],[512,0],[512,320],[256,320]]);fill(30,180,90);var hidden=d.artLayers.add();d.selection.selectAll();fill(230,20,20);hidden.visible=false;d.activeLayer=visible;d.selection.select([[10,15],[40,15],[40,45],[10,45]]);var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),base.id);var a=new ActionDescriptor();a.putReference(charIDToTypeID('null'),r);a.putEnumerated(stringIDToTypeID('selectionModifier'),stringIDToTypeID('selectionModifierType'),stringIDToTypeID('addToSelection'));a.putBoolean(charIDToTypeID('MkVs'),false);executeAction(charIDToTypeID('slct'),a,DialogModes.NO);return {previous:previous,test:d.id,units:String(units),dialogs:String(dialogs)};");
            string before=State();var reference=FillCapture.CaptureReference(folder);Check(State()==before,"full capture preserves source document, multi-layer selection, pixel selection, history, tool and preferences");
            Check(Convert.ToInt32(reference["width"])==512 && Convert.ToInt32(reference["height"])==320,"snapshot covers entire canvas despite 30x30 selection");
            Check(Json.Str(reference,"source")=="current" && Json.Str(reference,"name").Contains("CAPTURE TEST"),"capture supplies current-source marker and document name");
            var bytes=Convert.FromBase64String(Json.Str(reference,"dataUrl").Split(',')[1]);
            using(var stream=new MemoryStream(bytes))using(var image=new Bitmap(stream)){
                var left=image.GetPixel(100,180);var right=image.GetPixel(400,180);
                Check(Math.Abs(left.R-60)<=2 && Math.Abs(left.G-120)<=2 && Math.Abs(left.B-180)<=2,"left visible composite retained in sRGB");
                Check(Math.Abs(right.R-30)<=2 && Math.Abs(right.G-180)<=2 && Math.Abs(right.B-90)<=2,"upper visible layer included; hidden red layer excluded");
            }
            Check(Directory.GetFiles(folder).Length==0,"successful capture removes temporary PNG");
            before=State();var preview=FillCapture.CaptureReference(folder,256);
            Check(State()==before && Convert.ToInt32(preview["width"])==256 && Convert.ToInt32(preview["height"])==160,"tiny preview preserves the source and returns a proportional 256px image");
            Run("app.activeDocument.activeLayer.visible=false;return true;");before=State();var changed=FillCapture.CaptureReference(folder,256);
            Check(State()==before && Json.Str(changed,"dataUrl")!=Json.Str(preview,"dataUrl") && Directory.GetFiles(folder).Length==0,"layer visibility changes refresh thumbnail pixels without altering the source or leaving temporary files");
            Run("app.activeDocument.activeLayer.visible=true;return true;");
            before=State();var clipboard=FillCapture.CaptureClipboard(folder);Check(State()==before,"lossless clipboard export preserves source selection, layers, channels, history, tool and preferences");
            Check(Convert.ToInt32(clipboard.Info["width"])==512 && Convert.ToInt32(clipboard.Info["height"])==320 && clipboard.Png[24]==8,"clipboard PNG covers the entire native canvas despite the small active selection");
            using(var stream=new MemoryStream(clipboard.Png))using(var image=new Bitmap(stream)){
                Check(image.GetPixel(100,180).ToArgb()==Color.FromArgb(60,120,180).ToArgb() && image.GetPixel(400,180).ToArgb()==Color.FromArgb(30,180,90).ToArgb(),"clipboard export preserves exact visible RGB values without color matching or hidden layers");
            }
            bool icc=false;for(int p=8;p<clipboard.Png.Length-12;){int length=(clipboard.Png[p]<<24)|(clipboard.Png[p+1]<<16)|(clipboard.Png[p+2]<<8)|clipboard.Png[p+3];if(System.Text.Encoding.ASCII.GetString(clipboard.Png,p+4,4)=="iCCP")icc=true;p+=length+12;}
            Check(icc,"Photoshop clipboard PNG retains the embedded document color profile");
            Check(Directory.GetFiles(folder).Length==0,"clipboard export removes temporary files without touching the actual clipboard");
            Run("var d=app.activeDocument,alpha=d.channels.add();alpha.name='Reference Test Alpha';d.activeChannels=[alpha];return true;");
            before=State();FillCapture.CaptureReference(folder);Check(State()==before,"capture preserves selected alpha channel and selection");
            Run("var d=app.activeDocument;d.activeChannels=d.componentChannels;d.resizeCanvas(UnitValue(4608,'px'),UnitValue(512,'px'),AnchorPosition.TOPLEFT);return true;");
            before=State();reference=FillCapture.CaptureReference(folder);Check(State()==before,"large capture resizes only duplicate and preserves source");
            Check(Convert.ToInt32(reference["width"])==4096 && Convert.ToInt32(reference["height"])==455,"reference capped at 4096 with aspect ratio retained");
            Check(Directory.GetFiles(folder).Length==0,"large capture cleans up temporary data");
            before=State();clipboard=FillCapture.CaptureClipboard(folder);Check(State()==before,"large native clipboard export preserves the source document");
            Check(Convert.ToInt32(clipboard.Info["width"])==4608 && Convert.ToInt32(clipboard.Info["height"])==512,"clipboard export bypasses the reference-image 4096 pixel limit");
            using(var stream=new MemoryStream(clipboard.Png))using(var image=new Bitmap(stream))Check(image.Width==4608 && image.Height==512 && image.GetPixel(4500,450).A==0 && image.GetPixel(100,180).ToArgb()==Color.FromArgb(60,120,180).ToArgb(),"full-size clipboard PNG retains blank-canvas transparency and exact source pixels");
            Run("app.activeDocument.bitsPerChannel=BitsPerChannelType.SIXTEEN;return true;");before=State();clipboard=FillCapture.CaptureClipboard(folder);
            Check(State()==before && clipboard.Png[24]==16 && Convert.ToInt32(clipboard.Info["bitDepth"])==16,"native 16-bit Photoshop document exports as 16-bit PNG without lowering precision (PNG="+clipboard.Png[24]+", metadata="+clipboard.Info["bitDepth"]+", state preserved="+(State()==before)+")");
            Run("app.activeDocument.bitsPerChannel=BitsPerChannelType.THIRTYTWO;return true;");before=State();bool rejected=false;try{FillCapture.CaptureClipboard(folder);}catch(Exception ex){rejected=ex.Message.Contains("32 位");}Check(rejected && State()==before && Directory.GetFiles(folder).Length==0,"32-bit source is explicitly rejected without tone mapping, source changes or leftover files");
        }finally{
            if(session!=null){Run("var s="+Json.Encode(session)+";for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===s.test)app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.previous){app.activeDocument=app.documents[i];break;}return true;");}
        }
        if(session!=null)Check(Convert.ToBoolean(Run("return !app.documents.length || app.activeDocument.id==="+session["previous"]+";")),"test document closed and previous user document restored");
    }
}
