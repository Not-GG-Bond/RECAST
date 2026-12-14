using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using PSAICanvas;

// Isolated document-API regression. Never reads, saves or closes user artwork.
class ManualEdgeFillRoundtripTests {
    const int Width=2520,Height=3352;
    static int passes;
    static object Run(string code) {
        try { return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code}); }
        catch(TargetInvocationException e) { throw e.InnerException??e; }
    }
    static void Check(bool ok,string text) {
        if(!ok)throw new Exception(text);
        passes++;Console.WriteLine("PASS: "+text);
    }
    static void Require(bool ok,string text) { if(!ok)throw new Exception("Precondition: "+text); }
    static Dictionary<string,object> State() {
        return (Dictionary<string,object>)Run("var d=app.documents.length?app.activeDocument:null,ids=[];for(var i=0;i<app.documents.length;i++)ids.push(app.documents[i].id);return {ids:ids,id:d?d.id:0,layer:d?d.activeLayer.id:0,saved:d?d.saved:false,tool:app.currentTool,units:String(app.preferences.rulerUnits),dialogs:String(app.displayDialogs)};");
    }
    static void Activate(int doc) {
        Run("var found=false;for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+doc+"){app.activeDocument=app.documents[i];found=true;break;}if(!found)throw new Error('Isolated test document missing');return true;");
    }
    static void CloseTest(int doc) {
        Run("for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id==="+doc+"){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}return true;");
    }
    static bool OpaqueMaskNeighborhood(Bitmap mask,int x,int y) {
        for(int dy=-3;dy<=3;dy++)for(int dx=-3;dx<=3;dx++)if(mask.GetPixel(x+dx,y+dy).A!=255)return false;
        return true;
    }
    static bool TransparentPatchNeighborhood(Bitmap patch,int x,int y,double bx,double by) {
        int px=(int)Math.Round((x+.5+bx)/(Width+2*bx)*patch.Width-.5);
        int py=(int)Math.Round((y+.5+by)/(Height+2*by)*patch.Height-.5);
        if(px<4 || py<4 || px>=patch.Width-4 || py>=patch.Height-4)return false;
        for(int dy=-4;dy<=4;dy++)for(int dx=-4;dx<=4;dx++)if(patch.GetPixel(px+dx,py+dy).A!=0)return false;
        return true;
    }
    static List<Point> ProtectedPoints(Bitmap mask,Bitmap patch,double bx,double by) {
        var points=new List<Point>();
        foreach(double fy in new[]{.10,.28,.48,.70,.90})foreach(double fx in new[]{.32,.40,.50,.60,.68}) {
            int x=(int)Math.Round(Width*fx),y=(int)Math.Round(Height*fy);
            if(OpaqueMaskNeighborhood(mask,x,y) && TransparentPatchNeighborhood(patch,x,y,bx,by))points.Add(new Point(x,y));
        }
        Require(points.Count>=9,"at least nine spatially distributed untouched core samples");
        return points;
    }
    static int MinimumAlpha(Bitmap bitmap) {
        using(var rgba=bitmap.Clone(new Rectangle(0,0,bitmap.Width,bitmap.Height),PixelFormat.Format32bppArgb)) {
            var data=rgba.LockBits(new Rectangle(0,0,rgba.Width,rgba.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try {
                int minimum=255;int[] row=new int[rgba.Width];
                for(int y=0;y<rgba.Height;y++) {
                    Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),row,0,row.Length);
                    for(int x=0;x<row.Length;x++)minimum=Math.Min(minimum,(int)((uint)row[x]>>24));
                }
                return minimum;
            } finally { rgba.UnlockBits(data); }
        }
    }
    static double[] Transform(int doc,int layer) {
        var raw=(IEnumerable)Run("var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),"+layer+");r.putIdentifier(charIDToTypeID('Dcmn'),"+doc+");var q=executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')),l=q.getList(stringIDToTypeID('transform')),out=[];for(var i=0;i<l.count;i++)out.push(l.getDouble(i));return out;");
        var values=new List<double>();foreach(object value in raw)values.Add(Convert.ToDouble(value));return values.ToArray();
    }
    [STAThread]static void Main(string[] args) {
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        try { Require(args.Length==1,"exactly one isolated output folder is required");Test(Path.GetFullPath(args[0]));Console.WriteLine(passes+" PASS, 0 FAIL"); }
        catch(Exception e) { Console.WriteLine("FAIL: "+e);Environment.ExitCode=1; }
    }
    static void Test(string folder) {
        string fixtures=Path.Combine(folder,"fixtures"),source=Path.Combine(fixtures,"source.png"),mask=Path.Combine(fixtures,"source-mask.png"),patch=Path.Combine(fixtures,"patch.png");
        var correction=Json.Object(File.ReadAllText(Path.Combine(fixtures,"correction.json")));
        var bleed=(Dictionary<string,object>)correction["bleed"];
        double bx=Convert.ToDouble(bleed["targetX"]),by=Convert.ToDouble(bleed["targetY"]);
        Require(bx>0 && by>0,"positive placement bleed derived from actual correction metadata");
        Require(Math.Abs(Convert.ToDouble(correction["overlapFraction"])-.08)<.000001,"actual patch uses 8% overlap");
        Require(!Convert.ToBoolean(correction["colorApplied"]),"fixture has no automatic color correction");
        List<Point> points;
        using(var input=new Bitmap(source))using(var selection=new Bitmap(mask))using(var result=new Bitmap(patch)) {
            Require(input.Width==Width && input.Height==Height && selection.Width==Width && selection.Height==Height,"source and shared mask retain the requested native frame");
            points=ProtectedPoints(selection,result,bx,by);
        }
        var sampleCoordinates=new List<int[]>();foreach(var point in points)sampleCoordinates.Add(new[]{point.X,point.Y});
        File.WriteAllText(Path.Combine(folder,"protected-points.json"),Json.Encode(sampleCoordinates));
        Console.WriteLine("Fixture: "+Width+"x"+Height+", 300 dpi; bleed "+bx+", "+by+"; protected samples "+points.Count+"; no preset");
        var original=State();var created=new List<int>();var reports=new List<object>();Exception testError=null;
        Console.WriteLine("Original state: "+Json.Encode(original));
        try {
            foreach(bool batch in new[]{false,true}) {
                string label=batch?"shared PSD":"single smart object",scenario=Path.Combine(folder,batch?"shared-psd":"single");Directory.CreateDirectory(scenario);
                string localPatch=Path.Combine(scenario,"patch.png");File.Copy(patch,localPatch,false);
                string name="AI Fill manual edge TEST "+Guid.NewGuid().ToString("N");
                var createdInfo=(Dictionary<string,object>)Run("var d=app.documents.add(UnitValue("+Width+",'px'),UnitValue("+Height+",'px'),300,"+Json.Encode(name)+",NewDocumentMode.RGB,DocumentFill.TRANSPARENT,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1');return {id:d.id,name:d.name,width:d.width.as('px'),height:d.height.as('px'),dpi:d.resolution,widthPrecision:d.width.as('px').toPrecision(17),heightPrecision:d.height.as('px').toPrecision(17),widthExact:d.width.as('px')==="+Width+",heightExact:d.height.as('px')==="+Height+"};");
                int doc=Convert.ToInt32(createdInfo["id"]);created.Add(doc);Console.WriteLine("Created test document: "+Json.Encode(createdInfo));
                Require(Math.Abs(Convert.ToDouble(createdInfo["width"])-Width)<.001 && Math.Abs(Convert.ToDouble(createdInfo["height"])-Height)<.001,"isolated fixture doc has requested native dimensions");
                var meta=new Dictionary<string,object>{{"docId",doc},{"docName",createdInfo["name"]},{"docWidth",createdInfo["width"]},{"docHeight",createdInfo["height"]},{"bounds",new[]{0,0,Width,Height}},{"variant",1},{"variantCount",batch?4:1},{"batchId",Guid.NewGuid().ToString("N")}};
                FillCapture.Place(source,meta,true);Activate(doc);
                var before=FillCapture.CaptureClipboard(scenario);File.WriteAllBytes(Path.Combine(scenario,"before.png"),before.Png);
                meta["placementBounds"]=new[]{-bx,-by,Width+bx,Height+by};
                int layer;
                if(batch) { BatchLayer.SetCanvas(meta,localPatch);layer=BatchLayer.Apply(localPatch,meta,0,new[]{Json.Str(meta,"containerFile")},true); }
                else layer=FillCapture.Place(localPatch,meta,true);
                Activate(doc);
                var geometry=(Dictionary<string,object>)Run("var d=app.activeDocument;return {id:d.id,width:d.width.as('px'),height:d.height.as('px'),dpi:d.resolution};");
                var transform=Transform(doc,layer);double[] expected={-bx,-by,Width+bx,-by,Width+bx,Height+by,-bx,Height+by};double maxError=0;
                Require(transform.Length==8,"smart object exposes all four full-frame transform corners");
                for(int i=0;i<transform.Length;i++)maxError=Math.Max(maxError,Math.Abs(transform[i]-expected[i]));
                var after=FillCapture.CaptureClipboard(scenario);File.WriteAllBytes(Path.Combine(scenario,"after.png"),after.Png);
                using(var astream=new MemoryStream(before.Png))using(var bstream=new MemoryStream(after.Png))using(var baseline=new Bitmap(astream))using(var composite=new Bitmap(bstream))using(var input=new Bitmap(source)) {
                    Check(Convert.ToInt32(geometry["id"])==doc && Convert.ToInt32(geometry["width"])==Width && Convert.ToInt32(geometry["height"])==Height && Math.Abs(Convert.ToDouble(geometry["dpi"])-300)<.001 && composite.Width==Width && composite.Height==Height && maxError<.02,label+" retains native 2520x3352 at 300 dpi and exact bleed placement (max transform error "+maxError.ToString("F6")+")");
                    int minimum=MinimumAlpha(composite);Check(minimum==255,label+" keeps the complete composite opaque, including outer edges and corners (minimum alpha "+minimum+")");
                    var pixels=new List<object>();bool exact=true;
                    foreach(var point in points) {
                        Color raw=input.GetPixel(point.X,point.Y),first=baseline.GetPixel(point.X,point.Y),last=composite.GetPixel(point.X,point.Y);
                        bool same=raw.ToArgb()==first.ToArgb() && first.ToArgb()==last.ToArgb();if(!same)exact=false;
                        pixels.Add(new Dictionary<string,object>{{"x",point.X},{"y",point.Y},{"source",new[]{raw.R,raw.G,raw.B,raw.A}},{"before",new[]{first.R,first.G,first.B,first.A}},{"after",new[]{last.R,last.G,last.B,last.A}},{"exact",same}});
                    }
                    var report=new Dictionary<string,object>{{"scenario",label},{"docId",doc},{"minimumAlpha",minimum},{"transform",transform},{"maximumTransformError",maxError},{"meta",meta},{"pixels",pixels}};
                    reports.Add(report);File.WriteAllText(Path.Combine(scenario,"report.json"),Json.Encode(report));
                    Check(exact,label+" preserves all "+points.Count+" new 8% protected-core source RGBA samples byte-for-byte");
                }
                if(batch)Require(Directory.GetFiles(scenario,"*.psd").Length==1 && Directory.GetFiles(scenario,"*.psb").Length==0,"shared scenario writes one isolated PSD and no PSB");
                CloseTest(doc);created.Remove(doc);
            }
        } catch(Exception e) { testError=e;throw; }
        finally {
            foreach(int doc in created)try { CloseTest(doc); } catch(Exception e) { Console.WriteLine("Cleanup failure for test doc "+doc+": "+e.Message); }
            int active=Convert.ToInt32(original["id"]);if(active!=0)Activate(active);
            var restored=State();bool preserved=Json.Encode(original)==Json.Encode(restored);
            Console.WriteLine("Restored state: "+Json.Encode(restored));
            File.WriteAllText(Path.Combine(folder,"report.json"),Json.Encode(new Dictionary<string,object>{{"original",original},{"restored",restored},{"originalPreserved",preserved},{"passes",passes},{"scenarios",reports},{"error",testError==null?"":testError.ToString()}}));
            Require(preserved,"original document IDs, active document/layer, saved state, tool and preferences preserved");
            Console.WriteLine("CLEANUP: only created test-document IDs closed; original documents and active state preserved");
        }
    }
}
