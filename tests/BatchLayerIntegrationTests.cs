using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using PSAICanvas;
class BatchLayerIntegrationTests {
    static object Run(string code){try{return typeof(Photoshop).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}catch(TargetInvocationException ex){throw ex.InnerException??ex;}}
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    [STAThread]static void Main(string[] args){try{Test(Path.GetFullPath(args[0]));}catch(Exception ex){Console.WriteLine("FAIL: "+ex);Environment.ExitCode=1;}}
    static void Test(string folder){folder=Path.Combine(folder,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);string batch=Guid.NewGuid().ToString("N");var session=(Dictionary<string,object>)Run("var old=app.documents.length?app.activeDocument.id:0,d=app.documents.add(UnitValue(400,'px'),UnitValue(300,'px'),72,'AI Fill single-layer TEST',NewDocumentMode.RGB,DocumentFill.WHITE);d.selection.select([[80,60],[320,60],[320,220],[80,220]]);return {original:old,test:d.id,layer:d.activeLayer.id};");
        try {
            var variants=new List<Dictionary<string,object>>();var paths=new List<string>();
            for(int i=0;i<4;i++){
                int scale=i==0?2:i==1?4:i==2?1:3;string file=Path.Combine(folder,"variant-"+i+".png");
                using(var bitmap=new Bitmap(120*scale,80*scale)){using(var graphics=Graphics.FromImage(bitmap)){graphics.Clear(Color.Transparent);using(var brush=new SolidBrush(new[]{Color.Red,Color.Green,Color.Blue,Color.Orange}[i]))graphics.FillEllipse(brush,10*scale,10*scale,100*scale,60*scale);}bitmap.Save(file,ImageFormat.Png);}
                paths.Add(file);var meta=new Dictionary<string,object>{{"docId",session["test"]},{"docName","AI Fill single-layer TEST"},{"docWidth",400},{"docHeight",300},{"bounds",new[]{80,60,320,220}},{"batchId",batch},{"variant",i+1},{"variantCount",4}};
                BatchLayer.SetCanvas(meta,file,i==0?null:variants[0]);variants.Add(meta);
            }
            string[] allowed=variants.Select(m=>Json.Str(m,"containerFile")).ToArray();
            Check(allowed.Distinct().Count()==1 && variants.All(BatchLayer.Shared),"All four alternatives use the same PSD with native layer comps");
            // Prepare an exact, zero-feather selection with an internal hole.
            // The unrelated alpha must survive initial placement and undo.
            Run("var d=app.activeDocument;d.selection.select([[80,60],[320,60],[220,220],[80,180]],SelectionType.REPLACE,0,false);d.selection.select([[130,90],[170,90],[170,120],[130,120]],SelectionType.DIMINISH,0,false);var c=d.channels.add();c.name='User selection KEEP';d.selection.store(c,SelectionType.REPLACE);d.activeChannels=d.componentChannels;return true;");
            int initialHistory=Convert.ToInt32(Run("return app.activeDocument.historyStates.length;"));
            int initialChannels=Convert.ToInt32(Run("return app.activeDocument.channels.length;"));
            int layer=BatchLayer.Apply(paths[0],variants[0],0,allowed,true);
            Check(Convert.ToInt32(Run("return app.activeDocument.historyStates.length;"))==initialHistory+1,"Initial placement and selection preservation are one undo step");
            Check(Convert.ToInt32(Run("return app.activeDocument.channels.length;"))==initialChannels,"Initial placement removes only its own temporary alpha");
            Run("executeAction(charIDToTypeID('undo'),undefined,DialogModes.NO);return true;");
            Check(Convert.ToInt32(Run("return app.activeDocument.layers.length;"))==1 && Convert.ToInt32(Run("return app.activeDocument.channels.length;"))==initialChannels,"Undo initial placement leaves no generated layer or temporary alpha");
            Run("executeAction(charIDToTypeID('redo'),undefined,DialogModes.NO);return true;");
            Check(Convert.ToBoolean(Run(@"var d=app.activeDocument,expected=d.channels.getByName('User selection KEEP'),actual=d.channels.add(),ok=true;function empty(){try{d.selection.bounds;return false;}catch(noSelection){return true;}}try{d.selection.store(actual,SelectionType.REPLACE);d.selection.load(expected,SelectionType.DIMINISH);ok=empty();d.selection.load(expected,SelectionType.REPLACE);d.selection.load(actual,SelectionType.DIMINISH);ok=ok&&empty();}finally{d.selection.load(expected,SelectionType.REPLACE);d.activeChannels=d.componentChannels;actual.remove();}return ok;")),"Redo retains exact irregular selection and its protected hole");
            Check(Convert.ToInt32(Run("return app.activeDocument.layers.length;"))==2,"First variant creates exactly one outer smart object");
            Check(Convert.ToInt32(variants[0]["containerCompId"])>0,"First streamed result records its native comp identity");
            string prefix="var d=app.activeDocument,l=null;for(var i=0;i<d.layers.length;i++)if(d.layers[i].id==="+layer+")l=d.layers[i];";
            Run(prefix+"d.activeLayer=l;l.name='My generated layer';l.opacity=61;l.resize(83,117,AnchorPosition.MIDDLECENTER);l.rotate(13,AnchorPosition.MIDDLECENTER);l.translate(17,-9);d.selection.select([[95,70],[290,70],[250,210],[95,180]]);var p=new ActionDescriptor();p.putClass(charIDToTypeID('Nw  '),charIDToTypeID('Chnl'));var r=new ActionReference();r.putEnumerated(charIDToTypeID('Chnl'),charIDToTypeID('Chnl'),charIDToTypeID('Msk '));p.putReference(charIDToTypeID('At  '),r);p.putEnumerated(charIDToTypeID('Usng'),charIDToTypeID('UsrM'),charIDToTypeID('RvlS'));executeAction(charIDToTypeID('Mk  '),p,DialogModes.NO);d.selection.select([[95,70],[290,70],[250,210],[95,180]]);d.activeLayer=d.backgroundLayer;return true;");
            string info=prefix+@"var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),l.id);var q=executeActionGet(r),t=q.getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform')),a=[];for(var i=0;i<t.count;i++)a.push(t.getDouble(i));var b=d.selection.bounds;return {id:l.id,name:l.name,opacity:l.opacity,visible:l.visible,mask:q.getBoolean(stringIDToTypeID('hasUserMask')),transform:a,active:d.activeLayer.id,selection:[b[0].as('px'),b[1].as('px'),b[2].as('px'),b[3].as('px')]};";
            string state=Json.Encode(Run(info));
            string container=Path.Combine(folder,allowed[0]);byte[] originalPsd=File.ReadAllBytes(container);
            session["openedContainer"]=Run("var opened=app.open(new File("+Json.Encode(container)+"));opened.artLayers.add().name='Do not close my edits';return opened.id;");
            bool inUseRejected=false;try{BatchLayer.Apply(paths[1],variants[1],layer,allowed,true);}catch(Exception ex){inUseRejected=ex.Message.Contains("正在手动编辑");}
            Check(inUseRejected && Convert.ToInt32(Run("return app.activeDocument.id;"))==Convert.ToInt32(session["openedContainer"]) && Convert.ToBoolean(Run("return app.activeDocument.layers.getByName('Do not close my edits')!==null;")),"An already open result PSD is neither changed nor closed by streaming append");
            Check(File.ReadAllBytes(container).SequenceEqual(originalPsd),"Rejecting an open PSD preserves the previously saved container");
            Run("app.activeDocument.close(SaveOptions.DONOTSAVECHANGES);return true;");session.Remove("openedContainer");
            bool lockRejected=false;
            using(var locked=new FileStream(container,FileMode.Open,FileAccess.Read,FileShare.Read)){
                try{BatchLayer.Apply(paths[1],variants[1],layer,allowed,true);}catch(IOException){lockRejected=true;}
            }
            Check(lockRejected && File.ReadAllBytes(container).SequenceEqual(originalPsd) && Json.Encode(Run(info))==state,"A failed atomic PSD commit preserves the old container, layer edits and selection");
            Check(Directory.GetFiles(folder,"*.pending.psd").Length==0,"Failed PSD commits clean up temporary files");
            var oversized=new Dictionary<string,object>(variants[1]);oversized["containerWidth"]=30001;bool sizeRejected=false;
            try{BatchLayer.Apply(paths[1],oversized,layer,allowed,true);}catch(Exception ex){sizeRejected=ex.Message.Contains("30000");}
            Check(sizeRejected && File.Exists(paths[1]) && File.ReadAllBytes(container).SequenceEqual(originalPsd),"PSD dimensions above 30000 pixels retain PNGs and the existing container");
            for(int i=1;i<4;i++){
                int history=Convert.ToInt32(Run("return app.activeDocument.historyStates.length;"));
                int same=BatchLayer.Apply(paths[i],variants[i],layer,allowed,true);
                Check(same==layer && Convert.ToInt32(Run("return app.activeDocument.layers.length;"))==2,"Variant "+(i+1)+" replaces the same layer without adding another");
                Check(Json.Encode(Run(info))==state,"Different native dimensions preserve transform, rotation, position, name, opacity, mask, active layer and selection");
                Check(Convert.ToInt32(Run("return app.activeDocument.historyStates.length;"))==history+1,"Replacement is one Photoshop undo step");
                Check(Convert.ToInt32(Run(prefix+"return executeActionGet((function(){var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),l.id);return r;})()).getObjectValue(stringIDToTypeID('smartObjectMore')).getInteger(stringIDToTypeID('comp'));"))==Convert.ToInt32(variants[i]["containerCompId"]),"The outer smart object selects the newly arrived native comp");
            }
            Check(Directory.GetFiles(folder,"*.psd").Length==1 && Directory.GetFiles(folder,"*.psb").Length==0,"A four-result batch writes one PSD and no per-variant PSB containers");
            Run(prefix+"d.activeLayer=l;executeAction(stringIDToTypeID('placedLayerEditContents'),undefined,DialogModes.NO);return true;");
            Check(Convert.ToInt32(Run("return app.activeDocument.width.as('px');"))==240,"Shared PSD uses the stable canonical canvas width");
            Check(Convert.ToInt32(Run("return app.activeDocument.layerComps.length;"))==4,"The embedded shared PSD includes all four native layer comps");
            Run("app.activeDocument.activeLayer=app.activeDocument.layers.getByName('AI Fill 4');executeAction(stringIDToTypeID('placedLayerEditContents'),undefined,DialogModes.NO);return true;");
            Check(Convert.ToInt32(Run("return app.activeDocument.width.as('px');"))==360,"Nested smart object retains the generated PNG's original native pixels");
            Run("app.activeDocument.close(SaveOptions.DONOTSAVECHANGES);app.activeDocument.close(SaveOptions.DONOTSAVECHANGES);app.activeDocument.activeLayer=app.activeDocument.backgroundLayer;return true;");
            var writeTime=File.GetLastWriteTimeUtc(Path.Combine(folder,allowed[0]));
            BatchLayer.Apply(paths[0],variants[0],layer,allowed,true);
            Check(File.GetLastWriteTimeUtc(Path.Combine(folder,allowed[0]))==writeTime,"Switching an existing comp never rewrites the shared PSD");
            Check(Json.Encode(Run(info))==state,"Native comp switching preserves the original outer-layer edits and working selection");
            File.Move(container,container+".offline");try{BatchLayer.Apply(paths[2],variants[2],layer,allowed,true);Check(!File.Exists(container),"Embedded native comps can switch while the external PSD is unavailable");}finally{File.Move(container+".offline",container);}
            Run("executeAction(charIDToTypeID('undo'),undefined,DialogModes.NO);return true;");
            Check(Convert.ToInt32(Run("return app.activeDocument.layers.length;"))==2,"Undo replacement retains exactly one batch layer");
            BatchLayer.Apply(paths[1],variants[1],layer,allowed,true);
            var historyResults=variants.Select((metadata,index)=>new FillResult{Id="native-"+(index+1),File=Path.GetFileName(paths[index]),Meta=metadata,Pending=false}).ToArray();
            for(int i=0;i<4;i++){
                BatchLayer.Apply(paths[i],variants[i],layer,allowed,true);Run(prefix+"d.activeLayer=l;return true;");
                var active=FillCapture.ActiveLayerInfo();
                Check(Convert.ToInt32(active["compID"])==Convert.ToInt32(variants[i]["containerCompId"]) && LayerProperties.Resolve(historyResults,active)==historyResults[i],"Live properties resolve the actual native comp for variation "+(i+1));
                var pixel=Json.Array((Dictionary<string,object>)Run(prefix+"var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),l.id);var t=executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform')),p=d.colorSamplers.add([(t.getDouble(0)+t.getDouble(4))/2,(t.getDouble(1)+t.getDouble(5))/2]),rgb=p.color.rgb,v=[rgb.red,rgb.green,rgb.blue];p.remove();return {rgb:v};"),"rgb").Select(Convert.ToDouble).ToArray();
                bool color=i==0?pixel[0]>pixel[1]+60&&pixel[0]>pixel[2]+60:i==1?pixel[1]>pixel[0]+30&&pixel[1]>pixel[2]+30:i==2?pixel[2]>pixel[0]+60&&pixel[2]>pixel[1]+60:pixel[0]>pixel[1]+25&&pixel[1]>pixel[2]+40;
                Check(color,"Native comp variation "+(i+1)+" displays its own source pixels: "+string.Join(",",pixel));
            }
            BatchLayer.Apply(paths[1],variants[1],layer,allowed,true);
            Run(prefix+"d.activeLayer=l;var cloned=l.duplicate();cloned.name='AI Fill independent copy';return true;");
            int cloned=Convert.ToInt32(Run("return app.activeDocument.activeLayer.id;"));
            if(cloned==layer)cloned=Convert.ToInt32(Run("return app.activeDocument.layers.getByName('AI Fill independent copy').id;"));
            BatchLayer.Apply(paths[3],variants[3],cloned,allowed,true);
            Check(Convert.ToInt32(Run(prefix+"var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),l.id);return executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')).getInteger(stringIDToTypeID('comp'));"))==Convert.ToInt32(variants[1]["containerCompId"]),"Duplicated smart objects keep independent native comp selections");
            Run("app.activeDocument.layers.getByName('AI Fill independent copy').remove();return true;");
            var guard=(Dictionary<string,object>)Run("var d=app.documents.add(UnitValue(32,'px'),UnitValue(32,'px'),72,'AI Fill batch background TEST');return {id:d.id,layer:d.activeLayer.id};");session["guard"]=guard["id"];
            bool rejected=false;try{BatchLayer.Apply(paths[2],variants[2],layer,allowed);}catch{rejected=true;}Check(rejected,"Explicit switching refuses a different active document");
            BatchLayer.Apply(paths[2],variants[2],layer,allowed,true);
            Check(Convert.ToInt32(Run("return app.activeDocument.id;"))==Convert.ToInt32(guard["id"]),"Background incremental replacement restores the other active document");
            Run("app.activeDocument.close(SaveOptions.DONOTSAVECHANGES);return true;");session.Remove("guard");
            Run(prefix+"l.remove();return true;");rejected=false;try{BatchLayer.Apply(paths[0],variants[0],layer,allowed,true);}catch{rejected=true;}Check(rejected && Convert.ToInt32(Run("return app.activeDocument.layers.length;"))==1,"Deleted batch layer is reported without recreating unwanted layers");
        }finally{Run("var s="+Json.Encode(session)+";for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===s.test || app.documents[i].id===s.guard || app.documents[i].id===s.openedContainer || app.documents[i].name==='AI Fill Variant' || app.documents[i].name==='AI Fill Variants')app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.original){app.activeDocument=app.documents[i];break;}return true;");Console.WriteLine("CLEANUP: only isolated batch-layer test documents closed.");}
    }
}
