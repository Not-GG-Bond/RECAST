// Manual UXP click regression: isolated fixtures only, never a provider request.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using PSAICanvas;
class PropertiesPanelLiveTests {
    static string root;static Dictionary<string,object> session;static List<FillResult> results=new List<FillResult>();
    static Timer timer=new Timer{Interval=600};static HashSet<string> seen=new HashSet<string>();static int layer;
    static object Run(string code){try{return typeof(Photoshop).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}catch(TargetInvocationException ex){throw ex.InnerException??ex;}}
    [STAThread]static void Main(string[] args){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);Directory.CreateDirectory(Path.Combine(root,"outputs"));Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",root);
        try{
            session=(Dictionary<string,object>)Run("var old=app.documents.length?app.activeDocument.id:0;for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].name==='AI Fill PROPERTIES UI TEST'){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);old=app.documents.length?app.activeDocument.id:0;}for(var i=0;i<app.documents.length;i++)if(app.documents[i].name==='4.psd')old=app.documents[i].id;var d=app.documents.add(UnitValue(640,'px'),UnitValue(480,'px'),72,'AI Fill PROPERTIES UI TEST',NewDocumentMode.RGB,DocumentFill.WHITE);return {original:old,test:d.id};");
            for(int i=1;i<=4;i++){
                string file="panel-ui-"+i+".png",path=Path.Combine(root,"outputs",file);
                using(var bitmap=new Bitmap(320,240)){using(var g=Graphics.FromImage(bitmap)){g.Clear(new[]{Color.CornflowerBlue,Color.SeaGreen,Color.DarkOrange,Color.MediumPurple}[i-1]);using(var font=new Font("Arial",80))g.DrawString(i.ToString(),font,Brushes.White,90,50);}bitmap.Save(path);}
                var meta=new Dictionary<string,object>{{"docId",session["test"]},{"docName","AI Fill PROPERTIES UI TEST"},{"docWidth",640},{"docHeight",480},{"bounds",new[]{160,120,480,360}},{"variant",i},{"variantCount",4},{"batchId","panel-ui-test"}};
                BatchLayer.SetCanvas(meta,path,i==1?null:results[0].Meta);
                results.Add(new FillResult{Id="panel-ui-"+i,File=file,Instruction="独立面板测试：点击颜色方案切换同一图层",Created=DateTime.Now.ToString("s"),Meta=meta,Selected=i==1});
            }
            layer=BatchLayer.Apply(Path.Combine(root,"outputs",results[0].File),results[0].Meta,0,results.Select(r=>Json.Str(r.Meta,"containerFile")).ToArray());
            foreach(var result in results)result.Meta["layerId"]=layer;
            Run("var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),"+layer+");var p=new ActionDescriptor();p.putReference(charIDToTypeID('null'),r);executeAction(charIDToTypeID('slct'),p,DialogModes.NO);app.activeDocument.selection.select([[180,140],[450,140],[400,330]]);return true;");
            File.WriteAllText(Path.Combine(root,"results.json"),Json.Encode(results));File.WriteAllText(Path.Combine(root,"settings.json"),"{}");
            timer.Tick+=delegate{try{
                string command=Path.Combine(root,"command.txt");if(File.Exists(command)){string text=File.ReadAllText(command).Trim();File.Delete(command);if(text=="finish"){Application.ExitThread();return;}if(text=="normal")Run("app.activeDocument.activeLayer=app.activeDocument.backgroundLayer;return true;");if(text=="generated")Run("var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),"+layer+");var p=new ActionDescriptor();p.putReference(charIDToTypeID('null'),r);executeAction(charIDToTypeID('slct'),p,DialogModes.NO);return true;");}
                var context=FillCapture.ActiveLayerInfo();if(context==null || Convert.ToInt32(context["docId"])!=Convert.ToInt32(session["test"]))return;
                string file=Json.Str(context,"fileReference");if(file.Length>0&&seen.Add(file)){if(Convert.ToInt32(Run("return app.activeDocument.layers.length;"))!=2)throw new Exception("Unexpected added layer");Console.WriteLine("PASS: actual UXP click displays "+file+" in the same layer; layer count=2; selection="+Json.Encode(Run("var b=app.activeDocument.selection.bounds;return [b[0].as('px'),b[1].as('px'),b[2].as('px'),b[3].as('px')];")));}
            }catch(PhotoshopBusyException){/* A native menu or drag temporarily rejects read-only COM polling. */}
            catch(Exception ex){Console.WriteLine("FAIL: "+ex.Message);Environment.ExitCode=1;Application.ExitThread();}};
            Application.Idle+=delegate{if(!timer.Enabled)timer.Start();};Console.WriteLine("READY: isolated UXP fixture; use command.txt normal/generated/finish; no image API calls.");
            using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset))using(var bar=new FillBar(signal))Application.Run(bar);
        }catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}
        finally{timer.Stop();if(session!=null)Run("var s="+Json.Encode(session)+";for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===s.test)app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.original)app.activeDocument=app.documents[i];return true;");Console.WriteLine("CLEANUP: isolated UXP fixture closed; original document restored.");}
    }
}
