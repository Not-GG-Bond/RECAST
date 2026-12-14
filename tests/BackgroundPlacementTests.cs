using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using PSAICanvas;
class BackgroundPlacementTests {
    static object Run(string code){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{code});}catch(TargetInvocationException ex){throw ex.InnerException??ex;}}
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    static string WorkingState(){return Json.Encode(Run("var d=app.activeDocument,b=d.selection.bounds;return {id:d.id,layer:d.activeLayer.id,history:d.historyStates.length,layers:d.layers.length,width:d.width.as('px'),height:d.height.as('px'),selection:[b[0].as('px'),b[1].as('px'),b[2].as('px'),b[3].as('px')]};"));}
    [STAThread]static void Main(string[] args){
        Dictionary<string,object> session=null;string folder=Path.Combine(Path.GetFullPath(args[0]),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try{
            session=(Dictionary<string,object>)Run("var previous=app.documents.length?app.activeDocument.id:0,a=app.documents.add(UnitValue(256,'px'),UnitValue(160,'px'),72,'AI Fill background target TEST',NewDocumentMode.RGB,DocumentFill.WHITE),group=a.layerSets.add(),anchor=group.artLayers.add();anchor.name='Original anchor';var upper=group.artLayers.add();upper.name='Later active layer';a.activeLayer=anchor;a.selection.select([[35,25],[180,25],[180,120],[35,120]]);return {previous:previous,a:a.id,anchor:anchor.id,group:group.id,upper:upper.id};");
            var captured=FillCapture.CaptureForGeneration(folder,"auto","");var meta=(Dictionary<string,object>)captured["meta"];
            Check(Convert.ToInt32(meta["sourceLayerId"])==Convert.ToInt32(session["anchor"]),"Generation remembers the layer selected when it captured the source");
            var singleMeta=new Dictionary<string,object>(meta);
            string patch=Path.Combine(folder,"source.png");File.WriteAllBytes(patch,Convert.FromBase64String(Json.Str(captured,"image").Split(',')[1]));
            session["b"]=Run("var a=app.activeDocument;a.activeLayer=a.layerSets[0].artLayers.getByName('Later active layer');var b=app.documents.add(UnitValue(320,'px'),UnitValue(200,'px'),72,'AI Fill other working TEST',NewDocumentMode.RGB,DocumentFill.WHITE);b.artLayers.add().name='Working layer';b.selection.select([[9,13],[100,13],[90,65],[9,65]]);return b.id;");
            string working=WorkingState();int placed=FillCapture.Place(patch,meta,true);
            Check(WorkingState()==working,"Background single-result return preserves the other document, active layer, selection and history");
            string target="var s="+Json.Encode(session)+",d=null;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.a)d=app.documents[i];var g=d.layerSets[0];";
            Console.WriteLine("ANCHOR_STATE: "+Json.Encode(Run(target+"var list=[];for(var i=0;i<g.layers.length;i++)list.push({id:g.layers[i].id,name:g.layers[i].name});return {expected:s,placed:"+placed+",active:d.activeLayer.id,layers:list};")));
            Check(Convert.ToBoolean(Run(target+"return g.layers[0].id===s.upper && g.layers[1].id==="+placed+" && g.layers[2].id===s.anchor && d.activeLayer.id===s.upper;")),"Result is inserted directly above the captured anchor inside its group, independent of the later active layer");
            meta["batchId"]=Guid.NewGuid().ToString("N");meta["variant"]=1;meta["variantCount"]=4;BatchLayer.SetCanvas(meta,patch);
            string[] allowed={Json.Str(meta,"containerFile")};int batch=BatchLayer.Apply(patch,meta,0,allowed,true);
            Check(WorkingState()==working,"First streamed batch result returns to its original document while another file stays active");
            Check(Convert.ToBoolean(Run(target+"return g.layers[2].id==="+batch+" && g.layers[3].id===s.anchor;")),"The single batch layer uses the original captured insertion anchor");
            var second=new Dictionary<string,object>(meta);second["variant"]=2;BatchLayer.SetCanvas(second,patch,meta);
            Check(BatchLayer.Apply(patch,second,batch,allowed,true)==batch && WorkingState()==working,"The next streamed result updates that same batch layer without a manual document switch");
            Check(Directory.GetFiles(folder,"*.psd").Length==1 && Directory.GetFiles(folder,"*.psb").Length==0,"Background batch uses one shared PSD");
            Check(Convert.ToBoolean(Run(target+"var l=g.layers[2],r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),l.id);r.putIdentifier(charIDToTypeID('Dcmn'),d.id);return executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')).getInteger(stringIDToTypeID('comp'))==="+second["containerCompId"]+";")),"The background batch layer actually displays the newly arrived native comp");
            string queueFolder=Path.Combine(folder,"queue");Directory.CreateDirectory(Path.Combine(queueFolder,"outputs"));
            File.Copy(patch,Path.Combine(queueFolder,"outputs","queued.png"));
            string originalDataFolder=Environment.GetEnvironmentVariable("PSAICANVAS_DATA_DIR");
            try{
                Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",queueFolder);
                using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset))using(var bar=new FillBar(signal)){
                    singleMeta["resolutionWarning"]=GenerationPlan.ResolutionWarning("4K",256,160);
                    var result=new FillResult{Id="queued",File="queued.png",Meta=singleMeta,Pending=true,Created=DateTime.UtcNow.ToString("s")};
                    typeof(FillBar).GetField("results",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(bar,new List<FillResult>{result});
                    typeof(FillBar).GetMethod("TryPlace",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(bar,new object[]{false,true});
                    Check(!result.Pending && result.Meta.ContainsKey("layerId"),"The actual host consumes a pending result automatically while the target document is inactive");
                    Check(WorkingState()==working && File.Exists(Path.Combine(queueFolder,"results.json")),"Automatic queue completion preserves the other working document and persists the loaded result");
                    Check(((string)typeof(FillBar).GetField("phase",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(bar)).Contains("未达到请求 4K"),"A smaller provider image is retained but its resolution warning appears in the main status");
                    singleMeta["batchId"]="partial-test";singleMeta["variant"]=1;singleMeta["variantCount"]=2;result.Pending=true;
                    var fields=BindingFlags.NonPublic|BindingFlags.Instance;
                    typeof(FillBar).GetField("currentBatchId",fields).SetValue(bar,"partial-test");
                    typeof(FillBar).GetField("batchTotal",fields).SetValue(bar,2);
                    typeof(FillBar).GetField("batchFailure",fields).SetValue(bar,"第 2 张：network failure");
                    var progress=(GenerationProgress)typeof(FillBar).GetField("generationProgress",fields).GetValue(bar);progress.Start(2);progress.Complete("capture");progress.Complete("prepare");
                    foreach(string step in new[]{"response","compose","save"})progress.Complete(step,1);progress.Fail(2);
                    typeof(FillBar).GetMethod("TryPlace",fields).Invoke(bar,new object[]{false,true});
                    string phase=(string)typeof(FillBar).GetField("phase",fields).GetValue(bar);
                    Check(!result.Pending && progress.Percent==100 && progress.Failed==1 && (string)typeof(FillBar).GetField("stage",fields).GetValue(bar)=="partial" && phase.Contains("1/2") && phase.Contains("network failure"),"Delayed real Photoshop placement retains the partial-batch error and settles progress instead of replacing it with all-loaded");
                    Check(WorkingState()==working,"Partial-batch queue completion also preserves the other document's editing state");
                }
            }finally{Environment.SetEnvironmentVariable("PSAICANVAS_DATA_DIR",originalDataFolder);}
        }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}
        finally{if(session!=null)Run("var s="+Json.Encode(session)+";for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===s.a || app.documents[i].id===s.b)app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.previous)app.activeDocument=app.documents[i];return true;");}
    }
}
