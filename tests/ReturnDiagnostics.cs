using System;
using System.IO;
using System.Reflection;
using PSAICanvas;
class ReturnDiagnostics {
    [STAThread]static void Main(string[] args){try{var run=typeof(Photoshop).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic);Console.WriteLine(Json.Encode(run.Invoke(null,new object[]{@"
if(!app.documents.length)return null;var d=app.activeDocument,a=[];
function layers(p){for(var i=0;i<p.layers.length;i++){var l=p.layers[i],o={id:l.id,name:l.name,visible:l.visible};if(l.typename==='LayerSet'){layers(l);continue;}if(l.kind===LayerKind.SMARTOBJECT){try{var r=new ActionReference();r.putIdentifier(charIDToTypeID('Lyr '),l.id);var desc=executeActionGet(r),s=desc.getObjectValue(stringIDToTypeID('smartObjectMore')),t=s.getList(stringIDToTypeID('transform'));o.transform=[];for(var j=0;j<t.count;j++)o.transform.push(t.getDouble(j));o.file=desc.getObjectValue(stringIDToTypeID('smartObject')).getString(stringIDToTypeID('fileReference'));}catch(e){o.error=e.message;}}a.push(o);}}
layers(d);var profile='';try{profile=d.colorProfileName;}catch(e){}return {id:d.id,name:d.name,width:d.width.as('px'),height:d.height.as('px'),dpi:d.resolution,mode:String(d.mode),bits:String(d.bitsPerChannel),profile:profile,profileType:String(d.colorProfileType),activeLayer:d.activeLayer.id,layers:a};"})));}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}}
}
