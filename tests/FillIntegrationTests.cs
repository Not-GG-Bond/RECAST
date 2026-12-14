using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using PSAICanvas;

class FillIntegrationTests {
    delegate bool EnumWindow(IntPtr window,IntPtr state);
    [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr parent,EnumWindow callback,IntPtr state);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr window,StringBuilder text,int count);
    [DllImport("user32.dll")]static extern IntPtr SendMessageTimeout(IntPtr window,uint message,IntPtr wparam,IntPtr lparam,uint flags,uint timeout,out IntPtr result);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    static object Run(string script) {
        try{return typeof(Photoshop).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{script});}
        catch(TargetInvocationException ex){throw ex.InnerException ?? ex;}
    }
    static void Check(bool condition,string label){if(!condition)throw new Exception("FAIL: "+label);Console.WriteLine("PASS: "+label);}
    static Bitmap Decode(string url){return new Bitmap(new MemoryStream(Convert.FromBase64String(url.Substring(url.IndexOf(',')+1))));}
    static string ReadShared(string path){using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))using(var reader=new StreamReader(file))return reader.ReadToEnd();}
    static IntPtr Panel(IntPtr parent,int pid){IntPtr found=IntPtr.Zero;EnumChildWindows(parent,delegate(IntPtr window,IntPtr state){uint owner;GetWindowThreadProcessId(window,out owner);if(owner==(uint)pid && GetParent(window)==parent){var text=new StringBuilder(100);GetWindowText(window,text,100);if(text.ToString().StartsWith("AI Fill"))found=window;}return true;},IntPtr.Zero);return found;}
    static bool WaitFor(Func<bool> ready){var elapsed=System.Diagnostics.Stopwatch.StartNew();while(elapsed.ElapsedMilliseconds<4000){if(ready())return true;System.Threading.Thread.Sleep(100);}return false;}
    static void Main(string[] args){try{Test(Path.GetFullPath(args[0]));}catch(Exception ex){Console.WriteLine(ex.GetType().Name+": "+ex.Message);Environment.Exit(1);}}
    static void Test(string folder){
        uint pid;GetWindowThreadProcessId(GetForegroundWindow(),out pid);
        if(System.Diagnostics.Process.GetProcessById((int)pid).ProcessName=="Photoshop"){
            Console.WriteLine("Waiting for Photoshop to leave the foreground (up to 30 seconds).");
            for(int i=0;i<30;i++){System.Threading.Thread.Sleep(1000);GetWindowThreadProcessId(GetForegroundWindow(),out pid);if(System.Diagnostics.Process.GetProcessById((int)pid).ProcessName!="Photoshop")break;}
        }
        Check(System.Diagnostics.Process.GetProcessById((int)pid).ProcessName!="Photoshop","Photoshop is not the foreground application");
        Directory.CreateDirectory(folder);Dictionary<string,object> session=null;
        try{
            string sample="quotes \" and \\ slash\n中文";
            Check((string)Run("return "+Json.Encode(sample)+";")==sample,"script strings preserve quotes, paths and newlines");
            session=(Dictionary<string,object>)Run("var old=app.documents.length?app.activeDocument.id:0;var doc=app.documents.add(UnitValue(320,'px'),UnitValue(240,'px'),72,'AI Fill isolated regression',NewDocumentMode.RGB,DocumentFill.WHITE);return {original:old,test:doc.id};");
            Run("var d=app.activeDocument;var c=d.channels.add();c.name='AI Fill Selection';d.activeChannels=d.componentChannels;d.selection.select([[80,60],[240,60],[240,180],[80,180]]);return true;");
            var before=(Dictionary<string,object>)Run("var d=app.activeDocument;return {history:d.historyStates.length,channels:d.channels.length,saved:d.saved};");
            var capture=FillCapture.Capture(folder);var meta=(Dictionary<string,object>)capture["meta"];
            using(var mask=Decode((string)capture["mask"]))using(var image=Decode((string)capture["image"])){
                Check(mask.Width==image.Width && mask.Height==image.Height,"mask matches context dimensions");
                Check(mask.GetPixel(mask.Width/2,mask.Height/2).A==0,"selected area is transparent in API mask");
                Check(mask.GetPixel(1,1).A==255,"unselected area is opaque in API mask");
            }
            var active=(Dictionary<string,object>)Run("var s=app.activeDocument.selection.bounds;return {id:app.activeDocument.id,layers:app.activeDocument.layers.length,left:s[0].as('px'),top:s[1].as('px')};");
            Check(Convert.ToInt32(active["id"])==Convert.ToInt32(session["test"]) && Convert.ToInt32(active["layers"])==1 && Convert.ToDouble(active["left"])==80 && Convert.ToDouble(active["top"])==60,"capture restores original document, layers and selection");
            var after=(Dictionary<string,object>)Run("var d=app.activeDocument;return {history:d.historyStates.length,channels:d.channels.length,saved:d.saved};");
            Check(Json.Encode(before)==Json.Encode(after),"capture preserves source history, existing alpha channels and saved status");
            var autoSelection=FillCapture.CaptureForGeneration(folder,"auto","edit this selection");
            Check(!Json.Bool((Dictionary<string,object>)autoSelection["meta"],"expand"),"automatic mode uses an existing selection for ordinary edits");
            Run("app.activeDocument.selection.select([[80,60],[240,60],[240,180],[80,180]]);return true;");
            var emptyEdit=FillCapture.CaptureForGeneration(folder,"auto","");
            Check(!Json.Bool((Dictionary<string,object>)emptyEdit["meta"],"expand"),"blank automatic prompt accepts ordinary selection fill");
            Run("app.activeDocument.selection.select([[80,60],[240,60],[80,180]]);app.activeDocument.selection.feather(8);return true;");
            var feather=FillCapture.Capture(folder);
            using(var mask=Decode((string)feather["mask"])){
                bool soft=false;for(int y=0;y<mask.Height && !soft;y++)for(int x=0;x<mask.Width;x++){int a=mask.GetPixel(x,y).A;if(a>0 && a<255){soft=true;break;}}
                Check(soft,"irregular selection preserves feathered opacity");
            }
            meta=(Dictionary<string,object>)feather["meta"];
            string patchFile=Path.Combine(folder,"masked-result.png");
            using(var mask=Decode((string)feather["mask"]))using(var patch=new Bitmap(mask.Width,mask.Height)){
                for(int y=0;y<mask.Height;y++)for(int x=0;x<mask.Width;x++)patch.SetPixel(x,y,Color.FromArgb(255-mask.GetPixel(x,y).A,220,75,50));
                patch.Save(patchFile,System.Drawing.Imaging.ImageFormat.Png);
            }
            int originalLayer=Convert.ToInt32(Run("return app.activeDocument.activeLayer.id;"));
            FillCapture.Place(patchFile,meta);
            var placed=(Dictionary<string,object>)Run("var doc=app.activeDocument,old=doc.activeLayer;var info={layers:doc.layers.length,selected:old.id};try{doc.activeLayer=doc.layers[0];var r=new ActionReference();r.putEnumerated(charIDToTypeID('Lyr '),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));var t=executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform'));info.left=t.getDouble(0);info.top=t.getDouble(1);info.right=t.getDouble(4);info.bottom=t.getDouble(5);}finally{doc.activeLayer=old;}return info;");
            Check(Convert.ToInt32(placed["layers"])==2 && Convert.ToInt32(placed["selected"])==originalLayer,"fill returns a separate layer and preserves the working layer");
            var target=((IEnumerable)meta["bounds"]).Cast<object>().Select(Convert.ToDouble).ToArray();
            Check(Math.Abs(Convert.ToDouble(placed["left"])-target[0])<.1 && Math.Abs(Convert.ToDouble(placed["top"])-target[1])<.1 && Math.Abs(Convert.ToDouble(placed["right"])-target[2])<.1 && Math.Abs(Convert.ToDouble(placed["bottom"])-target[3])<.1,"transparent fill uses full context transform at the original coordinates");
            Run("app.activeDocument.selection.deselect();return true;");
            bool needsSelection=false;try{FillCapture.Capture(folder);}catch(Exception ex){needsSelection=ex.Message.Contains("选区");}
            Check(needsSelection,"regular fill still requires a selection");
            bool opaqueGuide=false;try{FillCapture.Capture(folder,true);}catch(Exception ex){opaqueGuide=ex.Message.Contains("白色");}
            Check(opaqueGuide,"opaque expansion requests an explicit selection instead of guessing white content");
            var autoOpaque=FillCapture.CaptureForGeneration(folder,"auto","");
            Check(Json.Bool((Dictionary<string,object>)autoOpaque["meta"],"global"),"automatic mode edits the entire opaque canvas without a selection");
            Run("var doc=app.activeDocument;doc.backgroundLayer.isBackgroundLayer=false;doc.resizeCanvas(UnitValue(400,'px'),UnitValue(320,'px'),AnchorPosition.MIDDLECENTER);return true;");
            Check(!FillCapture.GeometryMatches(meta),"canvas changes invalidate old result coordinates");
            bool changedRejected=false;try{FillCapture.Place(patchFile,meta);}catch(Exception ex){changedRejected=ex.Message.Contains("画布尺寸");}
            Check(changedRejected,"old-sized result cannot silently load into a resized canvas");
            var expansion=FillCapture.CaptureForGeneration(folder,"auto","");var expansionMeta=(Dictionary<string,object>)expansion["meta"];
            Check(Json.Bool(expansionMeta,"expand"),"default automatic mode detects transparent expansion with a blank prompt");
            var activeInfo=FillCapture.ActiveDocumentInfo();
            Check(Convert.ToInt32(activeInfo["docId"])==Convert.ToInt32(session["test"]) && Convert.ToInt32(activeInfo["docWidth"])==400 && Convert.ToInt32(activeInfo["docHeight"])==320,"automatic return reads current document and geometry without switching documents");
            using(var mask=Decode((string)expansion["mask"])) {
                Check(mask.Width==400 && mask.Height==320 && mask.GetPixel(0,0).A==0 && mask.GetPixel(399,319).A==0 && mask.GetPixel(200,160).A==255,"expansion auto-detects new transparent margins and protects existing image");
                Check(Convert.ToDouble(expansionMeta["outpaintOverlap"])==.1 && mask.GetPixel(45,160).A==0 && mask.GetPixel(200,45).A==0 && mask.GetPixel(68,160).A>0 && mask.GetPixel(68,160).A<255 && mask.GetPixel(72,160).A==255 && mask.GetPixel(200,64).A==255,"real Photoshop expansion mask opens a 10% inner rim with proportional feathering while retaining the central original");
            }
            var afterExpansion=(Dictionary<string,object>)Run("var selected=false;try{var b=app.activeDocument.selection.bounds;selected=true;}catch(ignore){}return {id:app.activeDocument.id,layers:app.activeDocument.layers.length,width:app.activeDocument.width.as('px'),height:app.activeDocument.height.as('px'),selected:selected};");
            Check(Convert.ToInt32(afterExpansion["id"])==Convert.ToInt32(session["test"]) && Convert.ToInt32(afterExpansion["layers"])==2 && !Convert.ToBoolean(afterExpansion["selected"]),"expansion capture preserves source document, layers and absence of selection");
            FillCapture.Place(patchFile,expansionMeta);
            Check(Convert.ToInt32(Run("return app.activeDocument.layers.length;"))==3,"expanded result loads as a new layer at the new canvas geometry");
            int working=Convert.ToInt32(Run("return app.activeDocument.activeLayer.id;"));
            for(int i=1;i<=4;i++) {
                var variant=new Dictionary<string,object>(expansionMeta);variant["batchId"]="isolated-test";variant["variant"]=i;variant["variantCount"]=4;
                FillCapture.Place(patchFile,variant);
            }
            var batch=(Dictionary<string,object>)Run("var d=app.activeDocument,found=0,visible=0,first=false;for(var i=0;i<d.layers.length;i++){var l=d.layers[i];if(l.name.indexOf('AI Fill · 方案 ')===0){found++;if(l.visible){visible++;first=l.name==='AI Fill · 方案 1/4';}if(l.kind!==LayerKind.SMARTOBJECT)throw new Error('Variant is not an independent smart object');}}return {found:found,visible:visible,first:first,selected:d.activeLayer.id};");
            Check(Convert.ToInt32(batch["found"])==4 && Convert.ToInt32(batch["visible"])==1 && Convert.ToBoolean(batch["first"]),"four independent smart-object variants, clear names and only variant 1 visible");
            Check(Convert.ToInt32(batch["selected"])==working,"batch placement preserves original working layer");
            var second=(Dictionary<string,object>)Run("var d=app.documents.add(UnitValue(240,'px'),UnitValue(180,'px'),72,'AI Fill background return TEST',NewDocumentMode.RGB,DocumentFill.WHITE);d.selection.select([[10,10],[50,10],[50,40],[10,40]]);return {id:d.id,layer:d.activeLayer.id};");
            session["other"]=second["id"];
            string nativeFile=Path.Combine(folder,"native-800x640.png");
            using(var nativeImage=new Bitmap(800,640)){using(var graphics=Graphics.FromImage(nativeImage))graphics.Clear(Color.MediumPurple);nativeImage.Save(nativeFile,System.Drawing.Imaging.ImageFormat.Png);}
            IntPtr foregroundBefore=GetForegroundWindow();
            var nativeMeta=new Dictionary<string,object>(expansionMeta);nativeMeta["variant"]=1;nativeMeta["variantCount"]=2;
            FillCapture.Place(nativeFile,nativeMeta,true);
            Check(GetForegroundWindow()==foregroundBefore,"background return preserves the foreground application");
            var restored=(Dictionary<string,object>)Run("var d=app.activeDocument,s=d.selection.bounds;return {id:d.id,layer:d.activeLayer.id,layers:d.layers.length,left:s[0].as('px'),top:s[1].as('px')};");
            Check(Convert.ToInt32(restored["id"])==Convert.ToInt32(second["id"]) && Convert.ToInt32(restored["layer"])==Convert.ToInt32(second["layer"]) && Convert.ToInt32(restored["layers"])==1 && Convert.ToInt32(restored["left"])==10,"background placement restores a different active document, its layer and selection");
            var docs=FillCapture.DocumentsInfo();
            Check(docs.Any(d=>Convert.ToInt32(d["docId"])==Convert.ToInt32(session["test"]) && !Json.Bool(d,"active")),"background target is found by ID without requiring its tab to be active");
            var nativePlacement=(Dictionary<string,object>)Run("var previous=app.activeDocument;try{for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+session["test"]+")app.activeDocument=app.documents[i];var d=app.activeDocument;d.activeLayer=d.layers.getByName('AI Fill · 方案 1/2');var r=new ActionReference();r.putEnumerated(charIDToTypeID('Lyr '),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));var desc=executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')),t=desc.getList(stringIDToTypeID('transform')),size=desc.getObjectValue(stringIDToTypeID('size'));return {nativeWidth:size.getDouble(stringIDToTypeID('width')),nativeHeight:size.getDouble(stringIDToTypeID('height')),width:t.getDouble(4)-t.getDouble(0),height:t.getDouble(5)-t.getDouble(1)};}finally{app.activeDocument=previous;}");
            Check(Convert.ToInt32(nativePlacement["nativeWidth"])==800 && Convert.ToInt32(nativePlacement["nativeHeight"])==640 && Math.Abs(Convert.ToDouble(nativePlacement["width"])-400)<.1 && Math.Abs(Convert.ToDouble(nativePlacement["height"])-320)<.1,"higher-resolution smart object keeps native pixels and scales back to original bounds");
            if(System.Diagnostics.Process.GetProcessesByName("PSAIFill").Length==0) {
                string profile=Path.Combine(folder,"background-host-profile"),output=Path.Combine(profile,"outputs");Directory.CreateDirectory(output);
                File.Copy(nativeFile,Path.Combine(output,"runtime-test.png"),true);
                File.WriteAllText(Path.Combine(profile,"settings.json"),"{\"baseUrl\":\"http://127.0.0.1:1/v1\",\"imageModel\":\"image-test\"}");
                File.WriteAllText(Path.Combine(profile,"results.json"),Json.Encode(new[]{new{Id="runtime-test",File="runtime-test.png",Meta=nativeMeta,Pending=true,Instruction="isolated test",Prompt="isolated test",Created=DateTime.Now.ToString("s")}}));
                string executable=Path.Combine(Directory.GetParent(folder).Parent.FullName,"dist","AI-Fill","PSAIFill.exe");
                var start=new System.Diagnostics.ProcessStartInfo(executable){UseShellExecute=false,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden,WorkingDirectory=Path.GetDirectoryName(executable)};start.EnvironmentVariables["PSAICANVAS_DATA_DIR"]=profile;
                int layersBefore=Convert.ToInt32(Run("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+session["test"]+")return app.documents[i].layers.length;return 0;"));
                foregroundBefore=GetForegroundWindow();
                using(var host=System.Diagnostics.Process.Start(start))try {
                    bool loaded=false;var elapsed=System.Diagnostics.Stopwatch.StartNew();
                    while(elapsed.ElapsedMilliseconds<20000 && !host.HasExited){
                        var records=Json.Serializer().Deserialize<List<Dictionary<string,object>>>(ReadShared(Path.Combine(profile,"results.json")));loaded=records.Count==1 && !Json.Bool(records[0],"Pending");if(loaded)break;System.Threading.Thread.Sleep(100);
                    }
                    Check(loaded,"real plugin host automatically loads pending results while another app is foreground");
                    int layersAfter=Convert.ToInt32(Run("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+session["test"]+")return app.documents[i].layers.length;return 0;"));
                    Check(layersAfter==layersBefore+1,"host persists exactly one successful background return");
                    IntPtr panel=IntPtr.Zero;
                    Check(WaitFor(()=>{panel=Panel(PhotoshopWindow.Find(),host.Id);return panel!=IntPtr.Zero && IsWindowVisible(panel);}),"real taskbar stays attached and visible inside background Photoshop");
                    if(GetForegroundWindow()!=foregroundBefore)Console.WriteLine("Foreground diagnostic: before="+foregroundBefore.ToInt64()+", after="+GetForegroundWindow().ToInt64());
                    Check(GetForegroundWindow()==foregroundBefore,"real host background return keeps the user's foreground window");
                    ShowWindow(panel,0);Check(!IsWindowVisible(panel),"simulate an external native hide of this isolated test host");
                    Check(WaitFor(()=>IsWindowVisible(panel)),"timer restores an externally hidden taskbar without a menu click");
                    IntPtr messageResult;SendMessageTimeout(panel,0x10,IntPtr.Zero,IntPtr.Zero,2,1000,out messageResult);
                    Check(WaitFor(()=>!host.HasExited && IsWindowVisible(panel)),"native close messages do not terminate or hide the initialized taskbar");
                    Check(File.ReadAllText(Path.Combine(profile,"window.log")).Contains("ignored native close"),"unexpected native close is diagnosed locally");
                }finally{if(!host.HasExited){host.Kill();host.WaitForExit(5000);}}
            }else Console.WriteLine("SKIP: real host background test; user's plugin is already running");
        }finally{
            if(session!=null){
                if(session.ContainsKey("other"))Run("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+session["other"]+"){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}return true;");
                Run("var s="+Json.Encode(session)+",current=app.documents.length?app.activeDocument.id:0;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.test){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}var restore=current===s.test?s.original:current;for(var j=0;j<app.documents.length;j++)if(app.documents[j].id===restore){app.activeDocument=app.documents[j];break;}return true;");
                Console.WriteLine("Restored the user's original active document.");
            }
        }
    }
}
