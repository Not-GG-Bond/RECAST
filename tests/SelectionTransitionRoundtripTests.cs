// Verify prepared WebView selection coverage through Photoshop's real
// background placement and shared PSD paths, without an API or user edits.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using PSAICanvas;
class SelectionTransitionRoundtripTests {
    static object Run(string script){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{script});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    static string State(){return Json.Encode(Run("var d=app.documents.length?app.activeDocument:null;return {id:d?d.id:0,layer:d?d.activeLayer.id:0,history:d?d.historyStates.length:0,saved:d?d.saved:false};"));}
    [STAThread]static void Main(string[] args){
        string original=null;var opened=new List<int>();
        try {
            string baseFolder=Path.GetFullPath(args[0]),folder=Path.Combine(baseFolder,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
            Console.WriteLine("ARTIFACTS: "+folder);
            string fixtures=Path.GetFullPath(Path.Combine(baseFolder,"..","patch-compose"));
            string source=Path.Combine(fixtures,"selection-transition-source.png"),returned=Path.Combine(fixtures,"selection-transition-return.png"),patch=Path.Combine(folder,"generated.png");
            Check(File.Exists(source)&&File.Exists(returned),"Real WebView preparation/composition fixtures are present");File.Copy(returned,patch);
            original=State();var originalInfo=Json.Object(original);
            int target=Convert.ToInt32(Run("var d=app.open(new File("+Json.Encode(source)+"));d.resizeImage(undefined,undefined,300,ResampleMethod.NONE);return d.id;"));opened.Add(target);
            int anchor=Convert.ToInt32(Run("return app.activeDocument.activeLayer.id;"));
            var meta=new Dictionary<string,object>{{"docId",target},{"docName",Run("return app.activeDocument.name;")},{"docWidth",240},{"docHeight",140},{"sourceLayerId",anchor},{"bounds",new[]{0,0,240,140}},{"selection",true},{"selectionFeatherFraction",.1}};
            int guard=Convert.ToInt32(Run("var d=app.documents.add(UnitValue(64,'px'),UnitValue(64,'px'),72,'AI Fill selection guard TEST');d.selection.select([[4,4],[40,4],[40,40],[4,40]]);return d.id;"));opened.Add(guard);
            string working=State();int layer=FillCapture.Place(patch,meta,true);
            Check(State()==working,"Selected-area return preserves the other working document, layer and history");
            var transform=((IEnumerable)Run("var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),"+layer+");r.putIdentifier(charIDToTypeID('Dcmn'),"+target+");var l=executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform')),a=[];for(var i=0;i<l.count;i++)a.push(l.getDouble(i));return a;")).Cast<object>().Select(Convert.ToDouble).ToArray();
            double[] expected={0,0,240,0,240,140,0,140};
            Check(transform.Select((v,i)=>Math.Abs(v-expected[i])).Max()<.02,"High-resolution selected return maps to its exact original 240x140 frame at 300 dpi");
            Run("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+target+")app.activeDocument=app.documents[i];return true;");
            File.WriteAllBytes(Path.Combine(folder,"single-return.png"),FillCapture.CaptureClipboard(folder).Png);
            using(var snapshot=new Bitmap(Path.Combine(folder,"single-return.png"))){
                for(int y=20;y<120;y++)for(int x=20;x<220;x++){
                    Color c=snapshot.GetPixel(x,y);
                    if(Math.Abs(c.R-180)>2 || Math.Abs(c.G-80)>2 || Math.Abs(c.B-40)>2)
                        throw new Exception("Incomplete rectangle coverage at "+x+","+y);
                }
                Check(true,"All 20000 selected pixels including the four straight edges and four corners remain fully generated");
                using(var originalImage=new Bitmap(source))for(int y=0;y<140;y++)for(int x=0;x<240;x++){
                    if(x>=20&&x<220&&y>=20&&y<120)continue;
                    Color a=snapshot.GetPixel(x,y),b=originalImage.GetPixel(x,y);
                    if(a.ToArgb()!=b.ToArgb())throw new Exception("Zero-feather outside pixel changed at "+x+","+y+": "+a+" vs "+b);
                }
                Check(true,"Every outside pixel remains identical for the zero-feather rectangle, including its immediate edge");
            }
            Run("var d=app.activeDocument;for(var j=0;j<d.artLayers.length;j++)if(d.artLayers[j].id==="+layer+"){d.artLayers[j].remove();break;}for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+guard+")app.activeDocument=app.documents[i];return true;");
            meta["variant"]=1;meta["variantCount"]=2;meta["batchId"]=Guid.NewGuid().ToString("N");BatchLayer.SetCanvas(meta,patch);
            int batch=BatchLayer.Apply(patch,meta,0,new[]{Json.Str(meta,"containerFile")},true);
            Check(State()==working,"Shared PSD return also preserves the separate working document");
            Run("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+target+")app.activeDocument=app.documents[i];return true;");
            File.WriteAllBytes(Path.Combine(folder,"batch-return.png"),FillCapture.CaptureClipboard(folder).Png);
            using(var a=new Bitmap(Path.Combine(folder,"single-return.png")))using(var b=new Bitmap(Path.Combine(folder,"batch-return.png"))){
                int max=0;for(int y=0;y<a.Height;y++)for(int x=0;x<a.Width;x++){Color ca=a.GetPixel(x,y),cb=b.GetPixel(x,y);max=Math.Max(max,Math.Max(Math.Abs(ca.R-cb.R),Math.Max(Math.Abs(ca.G-cb.G),Math.Abs(ca.B-cb.B))));}
                Check(max<=1,"Single return and shared PSD produce matching full-area pixels and outside feather");
            }
            Check(Directory.GetFiles(folder,"*.psd").Length==1 && Directory.GetFiles(folder,"*.psb").Length==0,"Selection batch uses one shared PSD");
        }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}
        finally{
            if(original!=null)try{
                Run("var ids="+Json.Encode(opened)+",original="+original+";for(var i=app.documents.length-1;i>=0;i--)for(var j=0;j<ids.length;j++)if(app.documents[i].id===ids[j]){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===original.id)app.activeDocument=app.documents[i];return true;");
                Check(State()==original,"User document, active layer, history and saved state remain unchanged");
            }catch(Exception e){Console.WriteLine("FAIL: cleanup: "+e);Environment.ExitCode=1;}
        }
    }
}
