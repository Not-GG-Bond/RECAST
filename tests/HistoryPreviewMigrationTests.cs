using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using PSAICanvas;

class HistoryPreviewMigrationTests {
    static int passed;
    static object Run(string script){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{script});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    static void Check(bool value,string label){if(!value)throw new Exception(label);passed++;Console.WriteLine("PASS: "+label);}
    static string State(){return Json.Encode(Run(@"var docs=[],active=app.documents.length?app.activeDocument:null;for(var i=0;i<app.documents.length;i++){var d=app.documents[i];docs.push({id:d.id,width:d.width.as('px'),height:d.height.as('px'),layers:d.layers.length,saved:d.saved});}var selection=null;try{var b=active.selection.bounds;selection=[b[0].as('px'),b[1].as('px'),b[2].as('px'),b[3].as('px')];}catch(noSelection){}return {docs:docs,active:active?active.id:0,layer:active?active.activeLayer.id:0,history:active?active.historyStates.length:0,selection:selection,tool:app.currentTool,units:String(app.preferences.rulerUnits),dialogs:String(app.displayDialogs)};"));}
    [STAThread]static void Main(string[] args){Console.OutputEncoding=new System.Text.UTF8Encoding(false);int doc=0;Dictionary<string,object> previous=null;string initial=null;
        try{
            if(args.Length!=2)throw new ArgumentException("Maintenance executable and isolated artifact directory are required");
            string folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);string patch=Path.Combine(folder,"fixture-only.png"),preview=Path.Combine(folder,"preview.png");
            using(var bitmap=new Bitmap(1000,700)){using(var g=Graphics.FromImage(bitmap))g.Clear(Color.Magenta);bitmap.Save(patch,ImageFormat.Png);}
            previous=(Dictionary<string,object>)Run("return {active:app.documents.length?app.activeDocument.id:0,tool:app.currentTool};");initial=State();
            var context=(Dictionary<string,object>)Run("var patch="+Json.Encode(patch)+@",d=app.documents.add(UnitValue(1000,'px'),UnitValue(700,'px'),72,'AI Fill HISTORY PREVIEW TEST',NewDocumentMode.RGB,DocumentFill.TRANSPARENT,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1'),color=new SolidColor();
function fill(points,r,g,b){color.rgb.red=r;color.rgb.green=g;color.rgb.blue=b;d.selection.select(points);d.selection.fill(color);}
fill([[0,0],[500,0],[500,700],[0,700]],32,96,192);fill([[500,0],[1000,0],[1000,700],[500,700]],48,176,80);d.selection.deselect();var base=d.activeLayer;
var group=d.layerSets.add();group.name='Nested fixture group';var descriptor=new ActionDescriptor();descriptor.putPath(charIDToTypeID('null'),new File(patch));executeAction(charIDToTypeID('Plc '),descriptor,DialogModes.NO);var target=d.activeLayer;target.name='Fixture target result';target.move(group,ElementPlacement.INSIDE);
d.activeLayer=base;d.selection.select([[10,15],[40,15],[40,45],[10,45]]);app.currentTool='moveTool';return {docId:d.id,docWidth:1000,docHeight:700,layerId:target.id,fileReference:'fixture-only.png'};");
            doc=Convert.ToInt32(context["docId"]);string before=State();
            var assembly=Assembly.LoadFrom(Path.GetFullPath(args[0]));var method=assembly.GetType("HistoryPreviewMaintenance",true).GetMethod("Capture",BindingFlags.NonPublic|BindingFlags.Static);
            try{method.Invoke(null,new object[]{context,preview});}catch(TargetInvocationException e){throw e.InnerException??e;}
            Check(State()==before,"migration duplicate preserves source layer hierarchy, active non-target layer, pixel selection, history, tool, preferences and all document IDs");
            using(var bitmap=new Bitmap(preview)){
                Check(bitmap.Width==1000 && bitmap.Height==700,"migration exports full document at its proportional preview size");
                foreach(int y in new[]{70,630})foreach(int x in new[]{100,900}){
                    var actual=bitmap.GetPixel(x,y);var expected=x<500?Color.FromArgb(32,96,192):Color.FromArgb(48,176,80);
                    Check(actual.A==255 && Math.Abs(actual.R-expected.R)<=1 && Math.Abs(actual.G-expected.G)<=1 && Math.Abs(actual.B-expected.B)<=1,"nested generated overlay is removed only from duplicate at corner "+x+","+y);
                }
            }
            Check(!File.Exists(Path.Combine(folder,"results.json")),"capture fixture never writes real or fixture history metadata");
        }catch(Exception error){Console.WriteLine("FAIL: "+error);Environment.ExitCode=1;}
        finally{
            if(doc!=0)try{Run("for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id==="+doc+"){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}return true;");}catch(Exception error){Console.WriteLine("FAIL cleanup: "+error.Message);Environment.ExitCode=1;}
            if(previous!=null)try{Run("var previous="+Json.Encode(previous)+";for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===previous.active){app.activeDocument=app.documents[i];break;}app.currentTool=previous.tool;return true;");Check(State()==initial,"isolated migration fixture closes only itself and restores all original document state");}catch(Exception error){Console.WriteLine("FAIL restore: "+error.Message);Environment.ExitCode=1;}
        }
        Console.WriteLine(passed+" checks passed");
    }
}
