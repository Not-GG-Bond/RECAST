using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PSAICanvas;
class ReturnCompositionTests {
    static object Run(string code){try{return typeof(Photoshop).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    [STAThread]static void Main(string[] args){try{Test(Path.GetFullPath(args[0]));}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
    static void Test(string folder){
        Directory.CreateDirectory(Path.Combine(folder,"selection-capture"));
        var state=(Dictionary<string,object>)Run("return {original:app.documents.length?app.activeDocument.id:0};");
        string fixture=Path.Combine(folder,"reference.png"),patch=Path.Combine(folder,"aligned-neutral.png");
        foreach(string file in new[]{fixture,patch})File.WriteAllBytes(file,PngColorProfile.AsSrgb(File.ReadAllBytes(file)));
        string[] profiles={"sRGB IEC61966-2.1","Adobe RGB (1998)","untagged"};
        try{
            for(int scenario=0;scenario<profiles.Length*2;scenario++){
                int i=scenario/2;bool batch=scenario%2==1;
                string profile=profiles[i],mode=batch?"batch":"single";int dpi=i==0?72:300;
                var session=(Dictionary<string,object>)Run("var d=app.documents.add(UnitValue(800,'px'),UnitValue(600,'px'),"+dpi+",'AI Fill calibrated return TEST',NewDocumentMode.RGB,DocumentFill.WHITE);d.convertProfile('sRGB IEC61966-2.1',Intent.RELATIVECOLORIMETRIC,true,true);"+(profile=="untagged"?"d.colorProfileType=ColorProfile.NONE;":profile.StartsWith("Adobe")?"d.convertProfile('Adobe RGB (1998)',Intent.RELATIVECOLORIMETRIC,true,true);":"")+"return {id:d.id};");state["test"]=session["id"];
                var meta=new Dictionary<string,object>{{"docId",session["id"]},{"docName","AI Fill calibrated return TEST"},{"docWidth",800},{"docHeight",600},{"bounds",new[]{137,91,617,411}}};
                FillCapture.Place(fixture,meta);
                // Sample the unchanged part *inside* the generated ellipse, where
                // a displaced pattern or cast would create the reported seam.
                string samples="var d=app.activeDocument,out=[];for(var k=0;k<24;k++){var a=k*Math.PI/12,x=137+240+98*Math.cos(a),y=91+160+70*Math.sin(a),s=d.colorSamplers.add([UnitValue(x,'px'),UnitValue(y,'px')]),c=s.color.rgb;out.push([c.red,c.green,c.blue]);s.remove();}return out;";
                var before=((IEnumerable)Run(samples)).Cast<object>().ToArray();
                Run("var d=app.activeDocument;d.activeLayer=d.layers[0];d.selection.select([[290,190],[470,180],[485,340],[305,330]]);d.selection.feather(3);return true;");
                string info="var d=app.activeDocument,b=null;try{var s=d.selection.bounds;b=[s[0].as('px'),s[1].as('px'),s[2].as('px'),s[3].as('px')];}catch(noSelection){}return {doc:d.id,active:d.activeLayer.id,selection:b,channels:d.channels.length};";
                string original=Json.Encode(Run(info));
                var selectionBefore=FillCapture.Capture(Path.Combine(folder,"selection-capture"));
                int layer;
                if(batch){meta["variant"]=1;meta["variantCount"]=4;BatchLayer.SetCanvas(meta,patch);layer=BatchLayer.Apply(patch,meta,0,new[]{Json.Str(meta,"containerFile")},true);}
                else layer=FillCapture.Place(patch,meta,true);
                var after=((IEnumerable)Run(samples)).Cast<object>().ToArray();double sum=0,max=0;int n=0;
                for(int k=0;k<before.Length;k++){var b=((IEnumerable)before[k]).Cast<object>().ToArray();var a=((IEnumerable)after[k]).Cast<object>().ToArray();for(int c=0;c<3;c++){double delta=Math.Abs(Convert.ToDouble(b[c])-Convert.ToDouble(a[c]));sum+=delta;max=Math.Max(max,delta);n++;}}
                Console.WriteLine("Measured "+mode+" / "+profile+" / "+dpi+" dpi: ring mean RGB delta "+(sum/n).ToString("F2")+", max "+max.ToString("F2"));
                Check(sum/n<2.5 && max<6,"Calibrated real Photoshop first return preserves scene structure and colors in "+profile+" / "+dpi+" dpi");
                string actual=Json.Encode(Run(info));Check(actual==original,"First return preserves original active layer, feathered selection and channels: "+original+" => "+actual);
                var selectionAfter=FillCapture.Capture(Path.Combine(folder,"selection-capture"));
                Check((string)selectionBefore["mask"]==(string)selectionAfter["mask"],"Feathered selection survives first return with identical alpha pixels");
                var transform=((IEnumerable)Run("var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),"+layer+");var t=executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform')),a=[];for(var i=0;i<t.count;i++)a.push(t.getDouble(i));return a;")).Cast<object>().ToArray();
                int[] expected={137,91,617,91,617,411,137,411};
                Check(transform.Select((x,k)=>Math.Abs(Convert.ToDouble(x)-expected[k])).Max()<.02,"Native 960x683 output maps exactly to nonzero original bounds");
                Run("app.activeDocument.close(SaveOptions.DONOTSAVECHANGES);return true;");state.Remove("test");
            }
        }finally{Run("var s="+Json.Encode(state)+";for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id===s.test || app.documents[i].name==='AI Fill Variant')app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===s.original)app.activeDocument=app.documents[i];return true;");}
    }
}
