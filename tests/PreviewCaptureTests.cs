using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using PSAICanvas;

// Development-only: creates and closes its own known document IDs. No API,
// property-panel polling, source visibility changes, or user-document exports.
class PreviewCaptureTests {
    static int passed;
    static object Run(string script) {
        try { return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{script}); }
        catch(TargetInvocationException error) { throw error.InnerException??error; }
    }
    static void Check(bool success,string text) { if(!success)throw new Exception(text);passed++;Console.WriteLine("PASS: "+text); }
    static string State() { return Json.Encode(Run(@"
var documents=[];
for(var i=0;i<app.documents.length;i++){
 var d=app.documents[i],channels=[];for(var c=0;c<d.activeChannels.length;c++)channels.push(d.activeChannels[c].name);
 documents.push({id:d.id,width:d.width.as('px'),height:d.height.as('px'),layers:d.layers.length,layer:d.activeLayer.id,channels:channels,saved:d.saved});
}
return {documents:documents,active:app.documents.length?app.activeDocument.id:0,tool:app.currentTool,units:String(app.preferences.rulerUnits),dialogs:String(app.displayDialogs)};")); }
    static bool HasSelection() { return Convert.ToBoolean(Run("try{app.activeDocument.selection.bounds;return true;}catch(noSelection){return false;}")); }
    static Bitmap Decode(string data) {
        if(!data.StartsWith("data:image/png;base64,"))throw new Exception("Capture did not return PNG data");
        using(var stream=new MemoryStream(Convert.FromBase64String(data.Substring(data.IndexOf(',')+1))))using(var image=Image.FromStream(stream))return new Bitmap(image);
    }
    static void Corners(Bitmap bitmap,string label) {
        Color[] expected={Color.FromArgb(255,32,96,192),Color.FromArgb(255,48,176,80),Color.FromArgb(255,208,64,48),Color.FromArgb(255,224,192,64)};
        Point[] locations={new Point(bitmap.Width/10,bitmap.Height/10),new Point(bitmap.Width*9/10,bitmap.Height/10),new Point(bitmap.Width/10,bitmap.Height*9/10),new Point(bitmap.Width*9/10,bitmap.Height*9/10)};
        for(int i=0;i<expected.Length;i++){
            Color actual=bitmap.GetPixel(locations[i].X,locations[i].Y),wanted=expected[i];
            Check(actual.A==255 && Math.Abs(actual.R-wanted.R)<=1 && Math.Abs(actual.G-wanted.G)<=1 && Math.Abs(actual.B-wanted.B)<=1,label+" corner "+(i+1)+" retains opaque source RGBA");
        }
    }
    static int Create(int width,int height) {
        return Convert.ToInt32(Run("var w="+width+",h="+height+@",d=app.documents.add(UnitValue(w,'px'),UnitValue(h,'px'),72,'AI Fill PREVIEW CAPTURE TEST',NewDocumentMode.RGB,DocumentFill.TRANSPARENT,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1');
function fill(x0,y0,x1,y1,r,g,b){var color=new SolidColor();color.rgb.red=r;color.rgb.green=g;color.rgb.blue=b;d.selection.select([[x0,y0],[x1,y0],[x1,y1],[x0,y1]]);d.selection.fill(color);}
fill(0,0,w/2,h/2,32,96,192);fill(w/2,0,w,h/2,48,176,80);fill(0,h/2,w/2,h,208,64,48);fill(w/2,h/2,w,h,224,192,64);
var hidden=d.artLayers.add();hidden.name='Hidden test layer';fill(0,0,w,h,255,0,255);hidden.visible=false;
var active=d.artLayers.add();active.name='Active test layer';d.selection.deselect();app.currentTool='moveTool';return d.id;"));
    }
    static void SelectCenter(int width,int height) { Run("var x="+(width/2-50)+",y="+(height/2-35)+";app.activeDocument.selection.select([[x,y],[x+100,y],[x+100,y+70],[x,y+70]]);return true;"); }
    static void Close(int id) { Run("for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id==="+id+"){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}return true;"); }
    static void Exercise(string root,int width,int height) {
        string scenario=Path.Combine(root,width+"x"+height),temp=Path.Combine(scenario,"temp");Directory.CreateDirectory(temp);
        int document=Create(width,height);
        try {
            SelectCenter(width,height);string before=State();Check(HasSelection(),"fixture starts with a local pixel selection");
            var capture=FillCapture.CaptureForGeneration(temp,"auto","");var meta=(Dictionary<string,object>)capture["meta"];
            Check(State()==before,"local capture preserves all document IDs, active document/layer/channels, tool and preferences");
            Check(!HasSelection(),"generation capture cancels the successfully read source selection immediately");
            Check(!Json.Bool(meta,"global") && Json.Bool(meta,"selection"),"selected fixture remains a local edit");
            using(var context=Decode(Json.Str(capture,"image"))) {
                Check(context.Width<width && context.Height<height,"edit image remains the cropped local context");
                context.Save(Path.Combine(scenario,"context.png"),ImageFormat.Png);
            }
            string preview=Json.Str(capture,"preview");Check(preview.Length>0,"local capture returns a separate full-document preview");
            Check(Json.Encode(meta["previewBounds"])=="[0,0,"+width+","+height+"]","full preview retains exact document-space bounds");
            using(var image=Decode(preview)) {
                double scale=Math.Min(1,1280.0/Math.Max(width,height));
                Check(image.Width==Math.Max(1,(int)Math.Round(width*scale)) && image.Height==Math.Max(1,(int)Math.Round(height*scale)),"full preview is proportional and capped at 1280 pixels");
                Corners(image,"local full preview");image.Save(Path.Combine(scenario,"preview.png"),ImageFormat.Png);
            }
            Check(Directory.GetFiles(temp).Length==0,"local context, preview and mask temporary exports are all removed");
            before=State();var global=FillCapture.CaptureForGeneration(temp,"auto","");var globalMeta=(Dictionary<string,object>)global["meta"];
            Check(Json.Bool(globalMeta,"global") && Json.Encode(globalMeta["bounds"])=="[0,0,"+width+","+height+"]","unselected opaque source captures the full document");
            Check(Json.Str(global,"preview").Length==0,"full-frame capture reuses its existing image without another preview export");
            using(var image=Decode(Json.Str(global,"image"))) { Check(image.Width==width && image.Height==height,"full-frame reuse preserves the original capture pixels");Corners(image,"global image"); }
            Check(State()==before && !HasSelection(),"global capture preserves source state and absence of selection");
            Check(Directory.GetFiles(temp).Length==0,"global capture leaves no temporary files");
        } finally { Close(document); }
    }
    [STAThread]static void Main(string[] args) {
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);Dictionary<string,object> initial=null;string original=null;Exception failure=null;
        try {
            if(args.Length!=1)throw new ArgumentException("An isolated development output directory is required");
            string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);
            initial=(Dictionary<string,object>)Run("return {active:app.documents.length?app.activeDocument.id:0,tool:app.currentTool};");original=State();
            Exercise(root,1000,700);Exercise(root,2000,1400);
        } catch(Exception error) { failure=error;Console.WriteLine("FAIL: "+error);Environment.ExitCode=1; }
        finally {
            if(initial!=null)try {
                Run("var previous="+Json.Encode(initial)+";for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===previous.active){app.activeDocument=app.documents[i];break;}app.currentTool=previous.tool;return true;");
                Check(State()==original,"only fixture documents were closed; all original documents and application state are restored");
            } catch(Exception cleanup) { Console.WriteLine("FAIL cleanup: "+cleanup);Environment.ExitCode=1; }
        }
        Console.WriteLine(passed+" PASS, "+(failure==null && Environment.ExitCode==0?"0":"1")+" FAIL");
    }
}
