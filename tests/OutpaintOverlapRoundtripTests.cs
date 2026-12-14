using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using PSAICanvas;
class OutpaintOverlapRoundtripTests {
    static object Run(string code){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    [STAThread]static void Main(string[] args){try{Test(Path.GetFullPath(args[0]));}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
    static void Test(string folder){
        string fixtures=Path.Combine(Directory.GetParent(folder).FullName,"patch-compose");
        // Each invocation owns its PSD. Reusing a named comp from an earlier
        // geometry fixture tests stale embedded pixels instead of this patch.
        folder=Path.Combine(folder,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        string source=Path.Combine(fixtures,"outpaint-overlap-source.png"),patch=Path.Combine(folder,"outpaint-overlap-4k.png");
        File.Copy(Path.Combine(fixtures,"outpaint-overlap-4k.png"),patch);
        var placement=Json.Object(File.ReadAllText(Path.Combine(fixtures,"outpaint-overlap-4k-placement.json")));
        var bleed=(Dictionary<string,object>)placement["bleed"];double bx=Convert.ToDouble(bleed["targetX"]),by=Convert.ToDouble(bleed["targetY"]);
        foreach(string file in new[]{source,patch})File.WriteAllBytes(file,PngColorProfile.AsSrgb(File.ReadAllBytes(file)));
        int previous=Convert.ToInt32(Run("return app.documents.length?app.activeDocument.id:0;"));int test=0;
        try{
            foreach(bool batch in new[]{false,true}){
                const string name="AI Fill 15pct outpaint TEST";
                test=Convert.ToInt32(Run("return app.documents.add(UnitValue(480,'px'),UnitValue(320,'px'),300,'"+name+"',NewDocumentMode.RGB,DocumentFill.TRANSPARENT).id;"));
                var meta=new Dictionary<string,object>{{"docId",test},{"docName",name},{"docWidth",480},{"docHeight",320},{"bounds",new[]{0,0,480,320}}};
                FillCapture.Place(source,meta,true);
                var before=FillCapture.CaptureClipboard(folder);
                meta["placementBounds"]=new[]{-bx,-by,480+bx,320+by};
                if(batch){meta["variant"]=1;meta["variantCount"]=4;BatchLayer.SetCanvas(meta,patch);BatchLayer.Apply(patch,meta,0,new[]{Json.Str(meta,"containerFile")},true);}
                else FillCapture.Place(patch,meta,true);
                var after=FillCapture.CaptureClipboard(folder);
                using(var astream=new MemoryStream(before.Png))using(var bstream=new MemoryStream(after.Png))using(var a=new Bitmap(astream))using(var b=new Bitmap(bstream)){
                    bool covered=b.Width==480 && b.Height==320;int minAlpha=255;
                    for(int y=0;y<b.Height;y++)for(int x=0;x<b.Width;x++)minAlpha=Math.Min(minAlpha,b.GetPixel(x,y).A);
                    Check(covered && minAlpha>=254,"Real Photoshop 4K "+(batch?"shared PSD":"single smart object")+" outpaint covers outer edges, corners and an internal translucent hole; minimum alpha "+minAlpha);
                    bool intact=true;foreach(var point in new[]{new Point(130,110),new Point(240,160),new Point(340,210)}){Color ca=a.GetPixel(point.X,point.Y),cb=b.GetPixel(point.X,point.Y);if(ca.ToArgb()!=cb.ToArgb())intact=false;}
                    Check(intact,"15% outpaint leaves opaque central source pixels unchanged at 300 dpi: "+(batch?"shared PSD":"single"));
                }
                Run("app.activeDocument.close(SaveOptions.DONOTSAVECHANGES);return true;");test=0;
            }
        }finally{
            Run("for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id==="+test+")app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+previous+")app.activeDocument=app.documents[i];return true;");
            Check(Convert.ToBoolean(Run("return !app.documents.length || app.activeDocument.id==="+previous+";")),"outpaint regression closes only its test documents and restores original active document");
        }
    }
}
