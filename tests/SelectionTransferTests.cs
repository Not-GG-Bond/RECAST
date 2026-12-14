using System;
using System.Collections.Generic;
using System.Reflection;
using PSAICanvas;
class SelectionTransferTests {
    static object Run(string code){try{return typeof(Photoshop).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}catch(TargetInvocationException e){throw e.InnerException??e;}}
    [STAThread]static void Main(){try{Console.WriteLine(Json.Encode(Run(@"
var old=app.documents.length?app.activeDocument:null,d=null,temp=null;
try{
 d=app.documents.add(UnitValue(120,'px'),UnitValue(90,'px'),300,'AI Fill selection transfer TEST',NewDocumentMode.RGB,DocumentFill.WHITE);
 d.selection.select([[20,20],[100,20],[90,75],[30,70]]);d.selection.feather(3);var original=d.selection.bounds;
 temp=app.documents.add(d.width,d.height,d.resolution,'AI Fill selection scratch TEST',NewDocumentMode.GRAYSCALE,DocumentFill.WHITE,1,d.bitsPerChannel);
 var alpha=temp.channels.add();alpha.name='selection';app.activeDocument=d;d.selection.store(alpha,SelectionType.REPLACE);d.selection.deselect();d.selection.load(alpha,SelectionType.REPLACE);
 var actual=d.selection.bounds;for(var i=0;i<4;i++)if(original[i].as('px')!==actual[i].as('px'))throw new Error('Selection did not roundtrip');
 return {success:true,channels:d.channels.length};
}finally{if(temp)temp.close(SaveOptions.DONOTSAVECHANGES);if(d)d.close(SaveOptions.DONOTSAVECHANGES);if(old)app.activeDocument=old;}
")));}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
}
