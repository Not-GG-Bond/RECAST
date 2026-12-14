using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using PSAICanvas;

// Uses only isolated test documents. No provider calls or changes to user docs.
class SeamPlacementTests {
    static readonly List<int> created=new List<int>();
    static readonly List<Dictionary<string,object>> report=new List<Dictionary<string,object>>();
    static string output,lastStep="initializing",plannedTest="";
    static double bleedX,bleedY;
    static Dictionary<string,object> originalState;
    const string ReadSnap="var pr=new ActionReference();pr.putProperty(charIDToTypeID('Prpr'),stringIDToTypeID('toolsPreferences'));pr.putEnumerated(charIDToTypeID('capp'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));var snap=executeActionGet(pr).getObjectValue(stringIDToTypeID('toolsPreferences')).getBoolean(stringIDToTypeID('transformsSnapToPixels'));";
    static readonly Dictionary<int,string> names=new Dictionary<int,string>();
    static void Log(string text) {
        string line=DateTime.UtcNow.ToString("o")+" "+text;
        Console.WriteLine(line);Console.Out.Flush();
        if(output!=null)File.AppendAllText(Path.Combine(output,"seam-placement-trace.log"),line+Environment.NewLine);
    }
    static void Persist(string status) {
        if(output==null)return;
        var journal=new Dictionary<string,object>{{"status",status},{"lastStep",lastStep},{"updatedUtc",DateTime.UtcNow.ToString("o")},{"pid",System.Diagnostics.Process.GetCurrentProcess().Id},{"original",originalState},{"createdIds",created.ToArray()},{"createdNames",created.Select(id=>new{id=id,name=names[id]}).ToArray()},{"plannedTestName",plannedTest}};
        string file=Path.Combine(output,"cleanup-state.json"),temporary=file+".tmp";
        File.WriteAllText(temporary,Json.Encode(journal));if(File.Exists(file))File.Replace(temporary,file,null);else File.Move(temporary,file);
    }
    static void Trace(string text){lastStep=text;Persist("running");Log("TRACE: "+text);}
    static object Run(string code) {
        try{return typeof(Photoshop).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}
        catch(TargetInvocationException e){throw e.InnerException??e;}
    }
    static void Check(bool value,string text){if(!value)throw new Exception(text);Log("PASS: "+text);}
    static object[] Array(object value){return ((IEnumerable)value).Cast<object>().ToArray();}
    static double[][] Samples(IEnumerable<double[]> points,string label) {
        var coordinates=points.ToArray();Trace(label+" sampling start; points="+coordinates.Length);
        string script="var d=app.activeDocument,p="+Json.Encode(coordinates)+",a=[],before=d.colorSamplers.length;for(var i=0;i<p.length;i++){var s=d.colorSamplers.add([UnitValue(p[i][0],'px'),UnitValue(p[i][1],'px')]);try{var c=s.color.rgb;a.push([c.red,c.green,c.blue]);}finally{s.remove();}}return {colors:a,before:before,after:d.colorSamplers.length};";
        var result=(Dictionary<string,object>)Run(script);
        Trace(label+" sampling complete; samplers="+result["before"]+" -> "+result["after"]);
        Check(Convert.ToInt32(result["before"])==Convert.ToInt32(result["after"]),label+" did not leak color samplers");
        return Array(result["colors"]).Select(v=>Array(v).Select(Convert.ToDouble).ToArray()).ToArray();
    }
    static double[] Deltas(double[][] before,double[][] after) {
        return before.SelectMany((row,i)=>row.Select((v,c)=>Math.Abs(after[i][c]-v))).ToArray();
    }
    static Dictionary<string,object> Create(string suffix,int width,int height,int dpi,bool transparent) {
        string name="AI Fill seam TEST "+suffix+" "+Guid.NewGuid().ToString("N").Substring(0,8);
        plannedTest=name;Trace("create "+name+" "+width+"x"+height+" dpi="+dpi);
        var session=(Dictionary<string,object>)Run("var d=app.documents.add(UnitValue("+width+",'px'),UnitValue("+height+",'px'),"+dpi+","+Json.Encode(name)+",NewDocumentMode.RGB,DocumentFill."+(transparent?"TRANSPARENT":"WHITE")+",1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1');return {id:d.id};");
        int id=Convert.ToInt32(session["id"]);created.Add(id);names[id]=name;plannedTest="";Trace("created doc ID="+id);
        return new Dictionary<string,object>{{"docId",id},{"docName",name},{"docWidth",width},{"docHeight",height}};
    }
    static string State() {
        return Json.Encode(Run(ReadSnap+"var d=app.activeDocument,b=null;try{var s=d.selection.bounds;b=[s[0].as('px'),s[1].as('px'),s[2].as('px'),s[3].as('px')];}catch(noSelection){}return {doc:d.id,active:d.activeLayer.id,selection:b,channels:d.channels.length,samplers:d.colorSamplers.length,tool:app.currentTool,snap:snap};"));
    }
    static string Fixture(string folder,string name) {
        // A unique basename prevents a previous run's cached variant PSB from
        // being reused after the WebView fixture has changed.
        string source=Path.Combine(folder,name),target=Path.Combine(output,Guid.NewGuid().ToString("N").Substring(0,8)+"-"+name);
        if(!File.Exists(source))throw new FileNotFoundException("Run WebViewPatchTests first to create "+name,source);
        File.WriteAllBytes(target,PngColorProfile.AsSrgb(File.ReadAllBytes(source)));return target;
    }
    static int Place(string file,Dictionary<string,object> meta,bool batch) {
        Trace("place patch "+(batch?"batch":"single")+" begin; file="+file+" bytes="+new FileInfo(file).Length);
        if(!batch){int single=FillCapture.Place(file,meta,true);Trace("FillCapture.Place completed; layer="+single);return single;}
        meta["variant"]=1;meta["variantCount"]=3;BatchLayer.SetCanvas(meta,file);
        Trace("BatchLayer.Apply preflight state query begin");string state=State();
        Trace("BatchLayer.Apply begin; native="+meta["containerWidth"]+"x"+meta["containerHeight"]+"; container="+meta["containerFile"]+"; state="+state);
        int layer=BatchLayer.Apply(file,meta,0,new[]{Json.Str(meta,"containerFile")},true);Trace("BatchLayer.Apply completed; layer="+layer);return layer;
    }
    static void Transform(int layer,int[] bounds){Transform(layer,bounds.Select(v=>(double)v).ToArray());}
    static void Transform(int layer,double[] bounds) {
        var t=Array(Run("var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),"+layer+");var l=executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform')),a=[];for(var i=0;i<l.count;i++)a.push(l.getDouble(i));return a;"));
        double[] expected={bounds[0],bounds[1],bounds[2],bounds[1],bounds[2],bounds[3],bounds[0],bounds[3]};
        Log("Measured transform actual="+Json.Encode(t)+" expected="+Json.Encode(expected));
        Check(t.Length==8 && t.Select((v,i)=>Math.Abs(Convert.ToDouble(v)-expected[i])).Max()<.02,"Smart-object full transform matches original bounds within 0.02 px");
    }
    static void Close(Dictionary<string,object> meta) {
        int id=Convert.ToInt32(meta["docId"]);
        Trace("close owned doc ID="+id);
        Run("var id="+id+";for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===id){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}return true;");created.Remove(id);names.Remove(id);Trace("closed doc ID="+id);
    }
    static void HardEdge(string source,string patch,bool batch) {
        string mode=batch?"batch":"single";int[] bounds={137,91,617,411};
        var meta=Create("hard "+mode,800,600,batch?300:72,false);meta["bounds"]=bounds;
        Trace("hard "+mode+" place original begin");int original=FillCapture.Place(source,meta);Trace("hard "+mode+" place original complete; layer="+original);
        Trace("hard "+mode+" establish selection begin");
        Run("var d=app.activeDocument;for(var i=0;i<d.layers.length;i++)if(d.layers[i].id==="+original+")d.activeLayer=d.layers[i];d.selection.select([[237,151],[517,151],[517,351],[237,351]]);return true;");
        Trace("hard "+mode+" establish selection complete");
        var edge=new List<double[]>();
        foreach(int y in new[]{80,110,160,210,240}){edge.Add(new[]{237.5,91+y+.5});edge.Add(new[]{516.5,91+y+.5});}
        foreach(int x in new[]{120,160,220,280,340,360}){edge.Add(new[]{137+x+.5,151.5});edge.Add(new[]{137+x+.5,350.5});}
        double[][] exterior={new[]{236.5,191.5},new[]{517.5,191.5},new[]{377.5,150.5},new[]{377.5,351.5},new[]{217.5,191.5},new[]{537.5,251.5},new[]{377.5,131.5},new[]{377.5,371.5}};
        double[][] center={new[]{377.5,251.5},new[]{357.5,231.5},new[]{397.5,271.5}};
        var beforeEdge=Samples(edge,"hard "+mode+" before edge");var beforeExterior=Samples(exterior,"hard "+mode+" before exterior");var beforeCenter=Samples(center,"hard "+mode+" before center");Trace("hard "+mode+" capture before state begin");string state=State();Trace("hard "+mode+" capture before state complete: "+state);
        int layer=Place(patch,meta,batch);var delta=Deltas(beforeEdge,Samples(edge,"hard "+mode+" after edge"));var exteriorDelta=Deltas(beforeExterior,Samples(exterior,"hard "+mode+" after exterior"));var afterCenter=Samples(center,"hard "+mode+" after center");
        double red=afterCenter.Select((v,i)=>v[0]-beforeCenter[i][0]).Average(),green=afterCenter.Select((v,i)=>v[1]-beforeCenter[i][1]).Average(),blue=afterCenter.Select((v,i)=>Math.Abs(v[2]-beforeCenter[i][2])).Max();
        Log("Measured hard "+mode+": first-pixel RGB mean="+delta.Average().ToString("F2")+" max="+delta.Max().ToString("F2")+"; exterior max="+exteriorDelta.Max().ToString("F2")+"; center delta="+red.ToString("F2")+","+green.ToString("F2"));
        Check(delta.Average()>3 && delta.Max()<30,"Hard rectangular return retains the generated edge color without matching it to the original ("+mode+")");
        Check(exteriorDelta.Max()<2.1,"Pixels immediately outside and well outside the selection retain original colors ("+mode+")");
        Check(red>20 && red<28 && green>12 && green<20 && blue<3,"Generated center retains its intentional RGB edit ("+mode+")");
        Trace("hard "+mode+" capture after state begin");Check(State()==state,"Return preserves working layer, selection, channels and current tool ("+mode+")");Trace("hard "+mode+" transform check begin");Transform(layer,bounds);Trace("hard "+mode+" transform check complete");
        report.Add(new Dictionary<string,object>{{"case","hard-"+mode},{"edgeMean",delta.Average()},{"edgeMax",delta.Max()},{"exteriorMax",exteriorDelta.Max()},{"centerRed",red},{"centerGreen",green}});Close(meta);
    }
    static void Outpaint(string source,string patch,bool batch) {
        string mode=batch?"batch":"single";int[] bounds={0,0,480,320};var meta=Create("outpaint "+mode,480,320,batch?300:72,true);meta["bounds"]=bounds;
        Trace("outpaint "+mode+" place original begin");int original=FillCapture.Place(source,meta);Trace("outpaint "+mode+" place original complete; layer="+original);
        Run("var d=app.activeDocument;for(var i=0;i<d.layers.length;i++)if(d.layers[i].id==="+original+")d.activeLayer=d.layers[i];d.selection.select([[100,80],[180,80],[180,140],[100,140]]);return true;");
        string captureFolder=Path.Combine(output,"capture");Directory.CreateDirectory(captureFolder);
        Trace("outpaint "+mode+" manual capture begin");var manual=FillCapture.CaptureForGeneration(captureFolder,"expand","test manual selection");Trace("outpaint "+mode+" manual capture complete");
        Check(!Json.Bool((Dictionary<string,object>)manual["meta"],"autoExpand"),"Explicit outpaint with a manual selection does not enable automatic overlap");
        Run("app.activeDocument.selection.deselect();return true;");
        Trace("outpaint "+mode+" automatic capture begin");var automatic=FillCapture.CaptureForGeneration(captureFolder,"auto","");meta=(Dictionary<string,object>)automatic["meta"];Trace("outpaint "+mode+" automatic capture complete");
        Check(Json.Bool(meta,"autoExpand"),"Automatic transparent expansion explicitly enables the alpha coverage path");
        double[] placement={-bleedX,-bleedY,480+bleedX,320+bleedY};meta["placementBounds"]=placement;
        Trace("outpaint "+mode+" exact placement bounds="+Json.Encode(placement));
        var edge=new List<double[]>();foreach(int y in new[]{60,100,160,220,260}){edge.Add(new[]{65.5,y+.5});edge.Add(new[]{415.5,y+.5});}foreach(int x in new[]{80,160,240,320,400}){edge.Add(new[]{x+.5,40.5});edge.Add(new[]{x+.5,279.5});}
        double[][] center={new[]{180.5,130.5},new[]{240.5,160.5},new[]{300.5,200.5}};
        var before=Samples(edge,"outpaint "+mode+" before edge");var beforeCenter=Samples(center,"outpaint "+mode+" before center");Trace("outpaint "+mode+" capture before state begin");string state=State();Trace("outpaint "+mode+" capture before state complete: "+state);int layer=Place(patch,meta,batch);var delta=Deltas(before,Samples(edge,"outpaint "+mode+" after edge"));var centerDelta=Deltas(beforeCenter,Samples(center,"outpaint "+mode+" after center"));
        string export=Path.Combine(output,"outpaint-return-"+mode+".png");
        Trace("outpaint "+mode+" export PNG begin");Run("var d=app.activeDocument,o=new PNGSaveOptions();o.compression=1;d.saveAs(new File("+Json.Encode(export)+"),o,true,Extension.LOWERCASE);return true;");Trace("outpaint "+mode+" export PNG complete");
        int minimum=255;
        using(var image=new Bitmap(export)){Check(image.Width==480 && image.Height==320,"Returned outpaint retains the exact original document pixel dimensions");for(int y=0;y<image.Height;y++)for(int x=0;x<image.Width;x++)minimum=Math.Min(minimum,image.GetPixel(x,y).A);}
        Log("Measured outpaint "+mode+": minimum composite alpha="+minimum+", join RGB mean="+delta.Average().ToString("F2")+" max="+delta.Max().ToString("F2"));
        Check(minimum>=254,"Real Photoshop outpaint export has no transparent line or gap, including antialiased source edges ("+mode+")");
        Check(delta.Average()<2.5 && delta.Max()<6,"Outpaint overlap preserves the source scene at its opaque edge ("+mode+")");
        Check(centerDelta.Max()<1.1,"Outpaint leaves the original central scene unchanged ("+mode+")");
        Trace("outpaint "+mode+" capture after state begin");Check(State()==state,"Automatic outpaint preserves working layer, empty selection, channels and tool ("+mode+")");Trace("outpaint "+mode+" transform check begin");Transform(layer,placement);Trace("outpaint "+mode+" transform check complete");
        report.Add(new Dictionary<string,object>{{"case","outpaint-"+mode},{"minimumAlpha",minimum},{"edgeMean",delta.Average()},{"edgeMax",delta.Max()},{"centerMax",centerDelta.Max()}});Close(meta);
    }
    [STAThread]static void Main(string[] args) {
        Dictionary<string,object> state=null;
        try {
            string folder=Path.GetFullPath(args[0]);output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);
            Trace("initialize fixtures; hard-batch-only="+args.Contains("--hard-batch-only"));
            string hardSource=Fixture(folder,"hard-edge-original.png"),hardPatch=Fixture(folder,"hard-edge-corrected.png"),expandedSource=Fixture(folder,"outpaint-reference.png"),expandedPatch=Fixture(folder,"outpaint-patch.png");
            var mapping=Json.Object(File.ReadAllText(Path.Combine(folder,"outpaint-placement.json")));var bleed=(Dictionary<string,object>)mapping["bleed"];bleedX=Convert.ToDouble(bleed["targetX"]);bleedY=Convert.ToDouble(bleed["targetY"]);
            Trace("capture original document and tool begin");state=(Dictionary<string,object>)Run(ReadSnap+"return {original:app.documents.length?app.activeDocument.id:0,tool:app.currentTool,snap:snap};");originalState=state;Trace("capture original document and tool complete: "+Json.Encode(state));
            if(args.Contains("--hard-batch-only"))HardEdge(hardSource,hardPatch,true);
            else if(args.Contains("--outpaint-only")){Outpaint(expandedSource,expandedPatch,false);Outpaint(expandedSource,expandedPatch,true);}
            else{HardEdge(hardSource,hardPatch,false);HardEdge(hardSource,hardPatch,true);Outpaint(expandedSource,expandedPatch,false);Outpaint(expandedSource,expandedPatch,true);}
            File.WriteAllText(Path.Combine(output,"seam-placement-report.json"),Json.Encode(report));
        }catch(Exception e){Log("FAIL: "+e);Environment.ExitCode=1;Persist("failed");}
        finally {
            if(state!=null)try {
                Trace("cleanup owned documents and restore original document/tool begin");
                var restored=(Dictionary<string,object>)Run("var ids="+Json.Encode(created.ToArray())+",s="+Json.Encode(state)+";for(var i=app.documents.length-1;i>=0;i--)for(var k=0;k<ids.length;k++)if(app.documents[i].id===ids[k]){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.original){app.activeDocument=app.documents[i];break;}app.currentTool=s.tool;"+ReadSnap+"if(snap!==s.snap){var p=new ActionDescriptor(),g=new ActionDescriptor();p.putReference(charIDToTypeID('null'),pr);g.putBoolean(stringIDToTypeID('transformsSnapToPixels'),s.snap);p.putObject(charIDToTypeID('T   '),stringIDToTypeID('toolsPreferences'),g);executeAction(charIDToTypeID('setd'),p,DialogModes.NO);}"+ReadSnap+"return {original:app.documents.length?app.activeDocument.id:0,tool:app.currentTool,snap:snap};");
                Check(Json.Encode(restored)==Json.Encode(state),"Original active document and tool restored; only owned test documents closed");
                created.Clear();names.Clear();plannedTest="";Trace("cleanup complete");
            }catch(Exception e){Log("CLEANUP FAILURE: "+e);Environment.ExitCode=1;}
            Persist(Environment.ExitCode==0?"complete":"failed");
        }
    }
}
