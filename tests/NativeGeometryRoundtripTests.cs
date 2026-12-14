using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using PSAICanvas;

class NativeGeometryRoundtripTests {
    static object Run(string script){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{script});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    static readonly int[][] points={new[]{40,40},new[]{504,504},new[]{1160,216},new[]{2376,296},new[]{216,1208},new[]{1384,1368},new[]{2424,1224},new[]{2712,1496}};
    static double[][] Samples(int doc,int dx,int dy){
        var values=(IEnumerable)Run("var previous=app.activeDocument;try{for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+doc+")app.activeDocument=app.documents[i];var d=app.activeDocument,points="+Json.Encode(points)+",out=[];for(var i=0;i<points.length;i++){var s=d.colorSamplers.add([UnitValue(points[i][0]+"+dx+",'px'),UnitValue(points[i][1]+"+dy+",'px')]),c=s.color.rgb;out.push([c.red,c.green,c.blue]);s.remove();}return out;}finally{app.activeDocument=previous;}");
        return values.Cast<object>().Select(v=>((IEnumerable)v).Cast<object>().Select(Convert.ToDouble).ToArray()).ToArray();
    }
    static void AssertPixels(double[][] before,double[][] after,string label){double max=0;for(int i=0;i<before.Length;i++)for(int c=0;c<3;c++)max=Math.Max(max,Math.Abs(before[i][c]-after[i][c]));Check(max<1.1,label+"; 8 landmark RGB max delta "+max.ToString("F4"));}
    [STAThread]static void Main(string[] args){try{Test(Path.GetFullPath(args[0]));}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
    static void Test(string folder){
        Directory.CreateDirectory(folder);string fixtures=Path.Combine(Directory.GetParent(folder).FullName,"patch-compose"),source=Path.Combine(fixtures,"native-wide-source.png"),returned=Path.Combine(fixtures,"native-wide-return.png"),large=Path.Combine(folder,"native-wide-4k.png");
        using(var a=Image.FromFile(source))using(var b=Image.FromFile(returned))Check(a.Width==2752 && a.Height==1536 && b.Width==a.Width && b.Height==a.Height,"Actual WebView PNG preserves the native 2752x1536 frame dimensions");
        using(var image=Image.FromFile(returned))using(var up=new Bitmap(image.Width*2,image.Height*2)){
            using(var g=Graphics.FromImage(up)){g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;g.DrawImage(image,new Rectangle(0,0,up.Width,up.Height),0,0,image.Width,image.Height,GraphicsUnit.Pixel);}
            up.Save(large,ImageFormat.Png);
        }
        foreach(string file in new[]{source,returned,large})File.WriteAllBytes(file,PngColorProfile.AsSrgb(File.ReadAllBytes(file)));
        var original=(Dictionary<string,object>)Run("var d=app.documents.length?app.activeDocument:null;return {id:d?d.id:0,layer:d?d.activeLayer.id:0,saved:d?d.saved:false};");
        var opened=new List<int>();
        try{
            for(int scenario=0;scenario<4;scenario++){
                bool batch=scenario==2,offset=scenario==3;int dpi=scenario==0||batch?72:300,dx=offset?137:0,dy=offset?91:0;
                string testName="AI Fill native geometry TEST "+scenario;
                var d=(Dictionary<string,object>)Run(offset?
                    "var d=app.documents.add(UnitValue(3200,'px'),UnitValue(2000,'px'),300,"+Json.Encode(testName)+",NewDocumentMode.RGB,DocumentFill.WHITE,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1');return {id:d.id,width:3200,height:2000};":
                    "var d=app.open(new File("+Json.Encode(source)+"));d.resizeImage(undefined,undefined,"+dpi+",ResampleMethod.NONE);return {id:d.id,width:d.width.as('px'),height:d.height.as('px')};");
                int doc=Convert.ToInt32(d["id"]);opened.Add(doc);string docName=Convert.ToString(Run("return app.activeDocument.name;"));
                var meta=new Dictionary<string,object>{{"docId",doc},{"docName",docName},{"docWidth",d["width"]},{"docHeight",d["height"]},{"bounds",new[]{dx,dy,dx+2752,dy+1536}},{"variant",1},{"variantCount",batch?2:1},{"batchId",Guid.NewGuid().ToString("N")}};
                if(offset)FillCapture.Place(source,meta,true);
                var before=Samples(doc,dx,dy);
                var guard=(Dictionary<string,object>)Run("var d=app.documents.add(UnitValue(32,'px'),UnitValue(32,'px'),72,'AI Fill alignment guard TEST');d.selection.select([[4,4],[20,4],[20,20],[4,20]]);return {id:d.id,layer:d.activeLayer.id};");opened.Add(Convert.ToInt32(guard["id"]));
                int layer;
                if(batch){BatchLayer.SetCanvas(meta,returned);layer=BatchLayer.Apply(returned,meta,0,new[]{Json.Str(meta,"containerFile")},true);}
                else layer=FillCapture.Place(scenario==0?returned:large,meta,true);
                Check(Convert.ToInt32(Run("return app.activeDocument.id;"))==Convert.ToInt32(guard["id"]) && Convert.ToInt32(Run("return app.activeDocument.activeLayer.id;"))==Convert.ToInt32(guard["layer"]),"Background return restores the separate guard document and layer: "+scenario);
                Check(Convert.ToDouble(Run("return app.activeDocument.selection.bounds[0].as('px');"))==4,"Background return preserves the separate guard selection: "+scenario);
                AssertPixels(before,Samples(doc,dx,dy),(batch?"Shared PSD 2K":scenario==0?"Single 2K":"Single native 4K")+" content aligns in "+dpi+" dpi"+(offset?" at nonzero bounds":""));
                var transform=((IEnumerable)Run("var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),"+layer+");r.putIdentifier(charIDToTypeID('Dcmn'),"+doc+");var q=executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')),l=q.getList(stringIDToTypeID('transform')),out=[];for(var i=0;i<l.count;i++)out.push(l.getDouble(i));return out;")).Cast<object>().Select(Convert.ToDouble).ToArray();
                double[] expected={dx,dy,dx+2752,dy,dx+2752,dy+1536,dx,dy+1536};Check(transform.Select((v,i)=>Math.Abs(v-expected[i])).Max()<.02,"Full smart-object frame maps exactly to captured bounds: "+scenario);
                if(batch){var second=new Dictionary<string,object>(meta);second["variant"]=2;BatchLayer.SetCanvas(second,large,meta);int same=BatchLayer.Apply(large,second,layer,new[]{Json.Str(meta,"containerFile")},true);Check(same==layer,"Native 4K variant reuses one PSD and outer layer");AssertPixels(before,Samples(doc,0,0),"Shared PSD native 4K variation preserves landmark coordinates");BatchLayer.Apply(returned,meta,layer,new[]{Json.Str(meta,"containerFile")},true);AssertPixels(before,Samples(doc,0,0),"Switching back to 2K preserves landmark coordinates");}
                Run("app.activeDocument.close(SaveOptions.DONOTSAVECHANGES);for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id==="+doc+")app.documents[i].close(SaveOptions.DONOTSAVECHANGES);return true;");opened.Clear();
            }
        }finally{
            Run("var ids="+Json.Encode(opened)+",original="+Json.Encode(original)+";for(var i=app.documents.length-1;i>=0;i--)for(var j=0;j<ids.length;j++)if(app.documents[i].id===ids[j]){app.documents[i].close(SaveOptions.DONOTSAVECHANGES);break;}for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===original.id)app.activeDocument=app.documents[i];return true;");
        }
        var restored=(Dictionary<string,object>)Run("var d=app.documents.length?app.activeDocument:null;return {id:d?d.id:0,layer:d?d.activeLayer.id:0,saved:d?d.saved:false};");
        Check(Json.Encode(original)==Json.Encode(restored),"Original user document, working layer and saved state preserved");
    }
}
