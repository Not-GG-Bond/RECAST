using System;
using System.IO;
using System.Reflection;
using PSAICanvas;
class PreciseTransformProbe {
    [STAThread] static void Main(string[] args) {
        try {
            Console.WriteLine("TRACE: isolated DOM / ActionManager transform probe begin");Console.Out.Flush();
            string script=@"
var old=app.documents.length?app.activeDocument:null,tool=app.currentTool,units=app.preferences.rulerUnits,dialogs=app.displayDialogs,d=null,out=[],b=[-2,-2.3426061493411421,482,322.34260614934112];
function snap(){var r=new ActionReference();r.putProperty(charIDToTypeID('Prpr'),stringIDToTypeID('toolsPreferences'));r.putEnumerated(charIDToTypeID('capp'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));return executeActionGet(r).getObjectValue(stringIDToTypeID('toolsPreferences')).getBoolean(stringIDToTypeID('transformsSnapToPixels'));}
function setSnap(value){var p=new ActionDescriptor(),r=new ActionReference(),g=new ActionDescriptor();r.putProperty(charIDToTypeID('Prpr'),stringIDToTypeID('toolsPreferences'));r.putEnumerated(charIDToTypeID('capp'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));p.putReference(charIDToTypeID('null'),r);g.putBoolean(stringIDToTypeID('transformsSnapToPixels'),value);p.putObject(charIDToTypeID('T   '),stringIDToTypeID('toolsPreferences'),g);executeAction(charIDToTypeID('setd'),p,DialogModes.NO);}
function t(layer){var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),layer.id);var a=executeActionGet(r).getObjectValue(stringIDToTypeID('smartObjectMore')).getList(stringIDToTypeID('transform')),v=[];for(var i=0;i<a.count;i++)v.push(a.getDouble(i));return v;}
function place(){var p=new ActionDescriptor();p.putPath(charIDToTypeID('null'),new File(PATH));executeAction(charIDToTypeID('Plc '),p,DialogModes.NO);return d.activeLayer;}
function am(layer,sx,sy,dx,dy){var p=new ActionDescriptor(),r=new ActionReference(),o=new ActionDescriptor();r.putIdentifier(charIDToTypeID('Lyr '),layer.id);p.putReference(charIDToTypeID('null'),r);p.putEnumerated(charIDToTypeID('FTcs'),charIDToTypeID('QCSt'),charIDToTypeID('Qcsa'));p.putBoolean(stringIDToTypeID('useSnapToPixel'),false);p.putUnitDouble(charIDToTypeID('Wdth'),charIDToTypeID('#Prc'),sx);p.putUnitDouble(charIDToTypeID('Hght'),charIDToTypeID('#Prc'),sy);o.putUnitDouble(charIDToTypeID('Hrzn'),charIDToTypeID('#Pxl'),dx);o.putUnitDouble(charIDToTypeID('Vrtc'),charIDToTypeID('#Pxl'),dy);p.putObject(charIDToTypeID('Ofst'),charIDToTypeID('Ofst'),o);executeAction(charIDToTypeID('Trnf'),p,DialogModes.NO);}
function probe(label,dpi){var row={dpi:dpi,method:label},layer=place(),before=t(layer),w=before[2]-before[0],h=before[7]-before[1],sx=(b[2]-b[0])/w*100,sy=(b[3]-b[1])/h*100,dx=(b[0]+b[2]-before[0]-before[4])/2,dy=(b[1]+b[3]-before[1]-before[5])/2;out.push(row);row.before=before;row.sx=sx;row.sy=sy;row.dx=dx;row.dy=dy;if(label==='DOM'){layer.resize(sx,sy,AnchorPosition.MIDDLECENTER);var q=t(layer);layer.translate(UnitValue((b[0]+b[2]-q[0]-q[4])/2,'px'),UnitValue((b[1]+b[3]-q[1]-q[5])/2,'px'));}else if(label==='AM single transform')am(layer,sx,sy,dx,dy);else am(layer,100,100,.3426061493411421,-.3426061493411421);row.actual=t(layer);layer.visible=false;}
var oldSnap=snap(),during=null,start={doc:old?old.id:0,tool:tool,snap:oldSnap};
try{
 app.preferences.rulerUnits=Units.PIXELS;app.displayDialogs=DialogModes.NO;setSnap(false);during=snap();
 var resolutions=[72,300];
 for(var n=0;n<resolutions.length;n++){
  d=app.documents.add(UnitValue(480,'px'),UnitValue(320,'px'),resolutions[n],NAME+' '+resolutions[n],NewDocumentMode.RGB,DocumentFill.TRANSPARENT,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1');
  probe('DOM',resolutions[n]);probe('AM single transform',resolutions[n]);probe('AM fractional offset only',resolutions[n]);
  d.close(SaveOptions.DONOTSAVECHANGES);d=null;
 }
}finally{if(d)d.close(SaveOptions.DONOTSAVECHANGES);setSnap(oldSnap);if(old)app.activeDocument=old;app.currentTool=tool;app.preferences.rulerUnits=units;app.displayDialogs=dialogs;}
return {start:start,snapDuring:during,end:{doc:app.documents.length?app.activeDocument.id:0,tool:app.currentTool,snap:snap()},expected:[b[0],b[1],b[2],b[1],b[2],b[3],b[0],b[3]],cases:out};
".Replace("PATH",Json.Encode(Path.GetFullPath(args[0]))).Replace("NAME",Json.Encode("AI Fill isolated transform PROBE "+Guid.NewGuid().ToString("N").Substring(0,8)));
            if(args.Length>2 && args[2]=="inspect")script=@"
function name(id){try{return typeIDToStringID(id)||typeIDToCharID(id);}catch(e){return String(id);}}
function keys(desc){var a=[];for(var i=0;i<desc.count;i++){var k=desc.getKey(i),o={key:name(k),type:String(desc.getType(k))};if(desc.getType(k)===DescValueType.BOOLEANTYPE)o.value=desc.getBoolean(k);if(desc.getType(k)===DescValueType.OBJECTTYPE){var sub=desc.getObjectValue(k);o.children=[];for(var j=0;j<sub.count;j++){var sk=sub.getKey(j),so={key:name(sk),type:String(sub.getType(sk))};if(sub.getType(sk)===DescValueType.BOOLEANTYPE)so.value=sub.getBoolean(sk);o.children.push(so);}}a.push(o);}return a;}
var props=['generalPreferences','transformsSnapToPixels','unitsPrefs','toolsPreferences','preferences'],out=[];for(var i=0;i<props.length;i++){try{var r=new ActionReference();r.putProperty(charIDToTypeID('Prpr'),stringIDToTypeID(props[i]));r.putEnumerated(charIDToTypeID('capp'),charIDToTypeID('Ordn'),charIDToTypeID('Trgt'));out.push({property:props[i],keys:keys(executeActionGet(r))});}catch(e){out.push({property:props[i],error:String(e)});}}return out;
";
            object value;
            try {value=typeof(Photoshop).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{script});}
            catch(TargetInvocationException e){throw e.InnerException??e;}
            string result=Json.Encode(value);File.WriteAllText(args[1],result);Console.WriteLine(result);Console.Out.Flush();
        }catch(Exception e){Console.WriteLine("FAIL: "+e);Console.Out.Flush();Environment.ExitCode=1;}
    }
}
