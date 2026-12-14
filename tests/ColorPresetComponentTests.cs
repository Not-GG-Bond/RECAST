using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using PSAICanvas;

// This test uses only its own PNG and temporary Photoshop document. The native
// gate and production redraw shielding preserve the user's foreground work.
class ColorPresetComponentTests {
    static int passed,failed;
    static readonly Color[] patches={Color.FromArgb(220,70,50),Color.FromArgb(235,40,30),Color.FromArgb(180,100,80),Color.FromArgb(70,170,100),Color.FromArgb(65,110,190),Color.FromArgb(70,180,180),Color.FromArgb(24,24,24),Color.FromArgb(64,64,64),Color.FromArgb(128,128,128),Color.FromArgb(192,192,192),Color.FromArgb(232,232,232),Color.White,Color.Black,Color.FromArgb(160,152,144)};
    static readonly string[] modes={"none","vibrance","selectiveColor","levels","all","without-vibrance","without-selectiveColor","without-levels"};
    static void Check(bool ok,string message){if(ok)passed++;else failed++;Console.WriteLine((ok?"PASS: ":"FAIL: ")+message);}
    static object Ps(string script){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{script});}catch(TargetInvocationException ex){throw ex.InnerException??ex;}}
    static string State(){return Json.Encode(Ps(@"var ids=[];for(var i=0;i<app.documents.length;i++)ids.push(app.documents[i].id);var d=app.documents.length?app.activeDocument:null,channels=[],selection=null;if(d){for(var i=0;i<d.activeChannels.length;i++)channels.push(d.activeChannels[i].name);try{var b=d.selection.bounds;selection=[b[0].as('px'),b[1].as('px'),b[2].as('px'),b[3].as('px')];}catch(noSelection){}}return {documents:ids,active:d?d.id:0,layer:d?d.activeLayer.id:0,channels:channels,selection:selection,history:d?d.activeHistoryState.name:'',historyLength:d?d.historyStates.length:0,tool:app.currentTool,dialogs:String(app.displayDialogs),units:String(app.preferences.rulerUnits)};"));}
    static void Fixture(string path){using(var image=new Bitmap(patches.Length*32,64,PixelFormat.Format32bppArgb)){for(int y=0;y<64;y++)for(int x=0;x<image.Width;x++){Color c=patches[x/32];image.SetPixel(x,y,Color.FromArgb(y<32?255:y<48?128:0,c.R,c.G,c.B));}using(var buffer=new MemoryStream()){image.Save(buffer,ImageFormat.Png);File.WriteAllBytes(path,PngColorProfile.AsSrgb(buffer.ToArray()));}}}
    static int[] Rgb(Color c){return new[]{(int)c.R,c.G,c.B};}
    static double Saturation(Color c){return Math.Max(c.R,Math.Max(c.G,c.B))-Math.Min(c.R,Math.Min(c.G,c.B));}
    static Dictionary<string,object> Compare(string source,string target){long rgb=0,changed=0,visible=0;int maximum=0;bool alpha=true;using(var a=new Bitmap(source))using(var b=new Bitmap(target)){if(a.Size!=b.Size)throw new Exception("Component changed image dimensions");for(int y=0;y<a.Height;y++)for(int x=0;x<a.Width;x++){Color p=a.GetPixel(x,y),q=b.GetPixel(x,y);if(p.A!=q.A)alpha=false;if(p.A==0)continue;visible++;int difference=Math.Abs(p.R-q.R)+Math.Abs(p.G-q.G)+Math.Abs(p.B-q.B);rgb+=difference;if(difference>0)changed++;maximum=Math.Max(maximum,Math.Max(Math.Abs(p.R-q.R),Math.Max(Math.Abs(p.G-q.G),Math.Abs(p.B-q.B))));}}return new Dictionary<string,object>{{"visiblePixels",visible},{"changedPixels",changed},{"meanAbsoluteRgb",visible==0?0:rgb/(visible*3.0)},{"maxAbsoluteRgb",maximum},{"alphaPreserved",alpha}};}
    [STAThread]static void Main(string[] args){try{Test(Path.GetFullPath(args[0]));}catch(Exception ex){failed++;Console.WriteLine("FAIL: "+ex);}finally{Console.WriteLine("RESULT: "+passed+" passed, "+failed+" failed");if(failed>0)Environment.ExitCode=1;}}
    static void Test(string folder){
        Directory.CreateDirectory(folder);string fixture=Path.Combine(folder,"fixture.png");Fixture(fixture);
        string definitionFile=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"presets","user-color.json");var definition=Json.Object(File.ReadAllText(definitionFile));
        string before=State();File.WriteAllText(Path.Combine(folder,"state-before.json"),before);
        var report=new Dictionary<string,object>();
        try{
            string script="var input="+Json.Encode(fixture)+",folder="+Json.Encode(folder)+",preset="+Json.Encode(definition)+",modes="+Json.Encode(modes)+";\n"+@"
function sid(v){return stringIDToTypeID(v);}function key(v){try{var s=typeIDToStringID(v);if(s)return s;}catch(e){}try{return typeIDToCharID(v);}catch(e){return String(v);}}
function hex(s){var out='';for(var i=0;i<s.length;i++)out+=('0'+s.charCodeAt(i).toString(16)).slice(-2);return out;}
function fromHex(v){var s='';for(var i=0;i<v.length;i+=2)s+=String.fromCharCode(parseInt(v.substr(i,2),16));var d=new ActionDescriptor();d.fromStream(s);return d;}
function reference(r){var o={};try{o.form=String(r.getForm());o.desiredClass=key(r.getDesiredClass());o.enumerationType=key(r.getEnumeratedType());o.enumerationValue=key(r.getEnumeratedValue());}catch(e){}return o;}
function value(d,k,t){if(t===DescValueType.BOOLEANTYPE)return d.getBoolean(k);if(t===DescValueType.INTEGERTYPE)return d.getInteger(k);if(t===DescValueType.DOUBLETYPE)return d.getDouble(k);if(t===DescValueType.STRINGTYPE)return d.getString(k);if(t===DescValueType.UNITDOUBLE)return {unit:key(d.getUnitDoubleType(k)),value:d.getUnitDoubleValue(k)};if(t===DescValueType.ENUMERATEDTYPE)return {type:key(d.getEnumerationType(k)),value:key(d.getEnumerationValue(k))};if(t===DescValueType.OBJECTTYPE)return {objectClass:key(d.getObjectType(k)),value:dump(d.getObjectValue(k))};if(t===DescValueType.LISTTYPE){var l=d.getList(k),a=[];for(var i=0;i<l.count;i++)a.push(value(l,i,l.getType(i)));return a;}if(t===DescValueType.REFERENCETYPE)return reference(d.getReference(k));return {type:String(t)};}
function dump(d){var o={};for(var i=0;i<d.count;i++){var k=d.getKey(i);o[key(k)]=value(d,k,d.getType(k));}return o;}
function matches(d,name){
 if(name==='vibrance')return d.getInteger(sid('temperature'))===2&&d.getInteger(sid('tint'))===-2&&d.getInteger(sid('vibrance'))===-6&&!d.getBoolean(sid('useLegacy'));
 if(name==='selectiveColor'){var c=d.getList(charIDToTypeID('ClrC')).getObjectValue(0);return d.getEnumerationValue(charIDToTypeID('Mthd'))===charIDToTypeID('Rltv')&&c.getEnumerationValue(charIDToTypeID('Clrs'))===charIDToTypeID('Rds ')&&c.getUnitDoubleValue(charIDToTypeID('Cyn '))===-2&&c.getUnitDoubleValue(charIDToTypeID('Mgnt'))===-8&&c.getUnitDoubleValue(charIDToTypeID('Ylw '))===8&&c.getUnitDoubleValue(charIDToTypeID('Blck'))===4;}
 if(name==='levels'){var a=d.getList(charIDToTypeID('Adjs')).getObjectValue(0),input=a.getList(charIDToTypeID('Inpt')),output=a.getList(charIDToTypeID('Otpt'));return Math.abs(a.getDouble(charIDToTypeID('Gmm '))-0.96)<0.00000001&&input.getInteger(0)===0&&input.getInteger(1)===255&&output.getInteger(0)===0&&output.getInteger(1)===255;}
 return false;
}
var previous=app.documents.length?app.activeDocument:null,oldLayer=previous?previous.activeLayer:null,oldChannels=previous?previous.activeChannels:null,oldTool=app.currentTool,oldDialogs=app.displayDialogs,oldUnits=app.preferences.rulerUnits,copy=null,details=[];
try{
 app.displayDialogs=DialogModes.NO;copy=app.open(new File(input));var base=copy.activeHistoryState;
 for(var m=0;m<modes.length;m++){
  app.activeDocument=copy;copy.activeHistoryState=base;var mode=modes[m],actual=[];
  for(var i=0;i<preset.adjustments.length;i++){
   var item=preset.adjustments[i];if(mode==='none'||(mode.indexOf('without-')===0?mode.substr(8)===item.objectClass:mode!=='all'&&mode!==item.objectClass))continue;
   var make=new ActionDescriptor(),r=new ActionReference(),layer=new ActionDescriptor();r.putClass(sid('adjustmentLayer'));make.putReference(sid('null'),r);layer.putString(sid('name'),'AI Fill component TEST '+item.objectClass);layer.putObject(sid('type'),sid(item.objectClass),fromHex(item.descriptorHex));make.putObject(sid('using'),sid('adjustmentLayer'),layer);executeAction(sid('make'),make,DialogModes.NO);copy.activeLayer.grouped=true;
   var ref=new ActionReference();ref.putIdentifier(sid('layer'),copy.activeLayer.id);var full=executeActionGet(ref),adjustment=full.getList(sid('adjustment')).getObjectValue(0);
   var expected=false,parameterError='';try{expected=matches(adjustment,item.objectClass);}catch(parameterFailure){parameterError=String(parameterFailure);}
   actual.push({objectClass:item.objectClass,actual:dump(adjustment),descriptorHex:hex(adjustment.toStream()),expectedParameters:expected,parameterError:parameterError,grouped:copy.activeLayer.grouped,opacity:copy.activeLayer.opacity,blend:String(copy.activeLayer.blendMode),visible:copy.activeLayer.visible});
  }
  var options=new PNGSaveOptions();options.compression=4;copy.saveAs(new File(folder+'/'+mode+'.png'),options,true,Extension.LOWERCASE);details.push({mode:mode,layers:actual});
 }
 return {'native':details};
}finally{
 try{if(copy)copy.close(SaveOptions.DONOTSAVECHANGES);}finally{if(previous){app.activeDocument=previous;previous.activeLayer=oldLayer;previous.activeChannels=oldChannels;}if(app.currentTool!==oldTool)app.currentTool=oldTool;app.displayDialogs=oldDialogs;app.preferences.rulerUnits=oldUnits;}
} ";
            report=(Dictionary<string,object>)Ps(script);File.WriteAllText(Path.Combine(folder,"native-descriptors.json"),Json.Encode(report));
            string baseline=Path.Combine(folder,"none.png");var metrics=new Dictionary<string,object>();
            foreach(string mode in modes.Where(x=>x!="none")){
                var metric=Compare(baseline,Path.Combine(folder,mode+".png"));metrics[mode]=metric;
                Check(Json.Bool(metric,"alphaPreserved"),mode+" keeps every opaque, fractional and transparent alpha value");
                Console.WriteLine("DETAIL: "+mode+" mean absolute RGB="+Convert.ToDouble(metric["meanAbsoluteRgb"]).ToString("F6")+", max="+metric["maxAbsoluteRgb"]);
            }
            foreach(string mode in new[]{"vibrance","selectiveColor","levels"}){
                Check(Convert.ToInt64(((Dictionary<string,object>)metrics[mode])["changedPixels"])>0,mode+" independently changes visible fixture pixels");
                var omission=Compare(Path.Combine(folder,"without-"+mode+".png"),Path.Combine(folder,"all.png"));metrics["contribution-"+mode]=omission;
                Check(Convert.ToInt64(omission["changedPixels"])>0,mode+" makes a measurable contribution in the full three-layer stack");
                Console.WriteLine("DETAIL: full-stack contribution "+mode+" mean absolute RGB="+Convert.ToDouble(omission["meanAbsoluteRgb"]).ToString("F6"));
            }
            using(var source=new Bitmap(baseline))using(var levels=new Bitmap(Path.Combine(folder,"levels.png")))using(var selective=new Bitmap(Path.Combine(folder,"selectiveColor.png")))using(var vibrance=new Bitmap(Path.Combine(folder,"vibrance.png"))){
                var samples=new Dictionary<string,object>();
                for(int i=0;i<patches.Length;i++)samples["patch-"+i]=new{source=Rgb(source.GetPixel(i*32+16,16)),levels=Rgb(levels.GetPixel(i*32+16,16)),selectiveColor=Rgb(selective.GetPixel(i*32+16,16)),vibrance=Rgb(vibrance.GetPixel(i*32+16,16))};
                report["samples"]=samples;
                bool gamma=true,neutral=true;double exponent=1.0/0.96;
                for(int i=6;i<=10;i++){var input=source.GetPixel(i*32+16,16);var actual=levels.GetPixel(i*32+16,16);int expected=(int)Math.Round(255*Math.Pow(input.R/255.0,exponent));gamma&=Math.Abs(actual.R-expected)<=1 && actual.R==actual.G && actual.G==actual.B;neutral&=selective.GetPixel(i*32+16,16).ToArgb()==input.ToArgb();}
                Check(gamma,"levels matches composite gamma 0.96 across five opaque gray patches within one code value");
                Check(neutral,"selective reds adjustment leaves all five neutral gray patches unchanged");
                Color red=source.GetPixel(16,16),graded=selective.GetPixel(16,16);
                Check(graded.G>red.G && graded.B<red.B,"selective reds visibly increases green and reduces blue as configured");
                int reduced=0;foreach(int i in new[]{0,3,4})if(Saturation(vibrance.GetPixel(i*32+16,16))<Saturation(source.GetPixel(i*32+16,16)))reduced++;
                Check(reduced>=2,"negative vibrance reduces the RGB range of at least two independent colored patches");
            }
            foreach(var raw in Json.Array(report,"native"))foreach(var rawLayer in Json.Array((Dictionary<string,object>)raw,"layers")){
                var layer=(Dictionary<string,object>)rawLayer;
                Check(Json.Bool(layer,"expectedParameters"),"actual "+Json.Str((Dictionary<string,object>)raw,"mode")+" / "+Json.Str(layer,"objectClass")+" descriptor retains every supplied numerical parameter");
                Check(Json.Bool(layer,"grouped") && Json.Bool(layer,"visible") && Convert.ToDouble(layer["opacity"])==100 && Json.Str(layer,"blend")=="BlendMode.NORMAL","actual "+Json.Str((Dictionary<string,object>)raw,"mode")+" / "+Json.Str(layer,"objectClass")+" layer is clipped, visible, normal and 100% opaque");
            }
            string production=Path.Combine(folder,"production.png");File.Copy(fixture,production);ColorPreset.ApplyFile(production);
            var productionDelta=Compare(Path.Combine(folder,"all.png"),production);metrics["production-vs-isolated-stack"]=productionDelta;
            Check(Convert.ToInt64(productionDelta["changedPixels"])==0 && Json.Bool(productionDelta,"alphaPreserved"),"production ColorPreset.ApplyFile exactly matches the independently rendered full stack");
            report["metrics"]=metrics;
            using(var hash=SHA256.Create())report["presetSha256"]=BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(definitionFile))).Replace("-","").ToLowerInvariant();
        }finally{
            string after=State();File.WriteAllText(Path.Combine(folder,"state-after.json"),after);
            Check(before==after,"only test documents were closed; original document IDs, active layer/channels/selection/history/tool/dialogs/units are unchanged");
            report["statePreserved"]=before==after;report["passed"]=passed;report["failed"]=failed;
            File.WriteAllText(Path.Combine(folder,"report.json"),Json.Encode(report));
        }
    }
}
