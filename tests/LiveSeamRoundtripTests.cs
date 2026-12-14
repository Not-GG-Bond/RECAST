using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using PSAICanvas;
class LiveSeamRoundtripTests {
 static object Ps(string script){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{script});}catch(TargetInvocationException e){throw e.InnerException??e;}}
 static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);}
 static string State(){return Json.Encode(Ps("var d=app.documents.length?app.activeDocument:null;return {id:d?d.id:0,layer:d?d.activeLayer.id:0,history:d?d.historyStates.length:0,saved:d?d.saved:false};"));}
 [STAThread]static void Main(string[] args){string original=null;int target=0;try{
  string folder=Path.GetFullPath(args[0]);original=State();
  target=Convert.ToInt32(Ps("var d=app.open(new File("+Json.Encode(Path.Combine(folder,"source-full.png"))+"));return d.id;"));
  int anchor=Convert.ToInt32(Ps("return app.activeDocument.activeLayer.id;"));
  var meta=new Dictionary<string,object>{{"docId",target},{"docName","source-full.png"},{"docWidth",2752},{"docHeight",1536},{"sourceLayerId",anchor},{"bounds",new[]{1151,278,1899,894}},{"selection",true},{"selectionFeatherFraction",.1},{"batchId",Guid.NewGuid().ToString("N")},{"variantCount",2}};
  var variants=new List<Dictionary<string,object>>();string[] files=new string[2];
  for(int i=0;i<2;i++){
   files[i]=Path.Combine(folder,"graded-"+(i+1)+".png");File.Copy(Path.Combine(folder,"patch-"+(i+1)+".png"),files[i],true);ColorPreset.ApplyFile(files[i]);
   using(var a=new Bitmap(Path.Combine(folder,"patch-"+(i+1)+".png")))using(var b=new Bitmap(files[i])){Check(a.Size==b.Size,"Preset retains native resolution for photo "+(i+1));int changed=0;for(int y=0;y<a.Height;y++)for(int x=0;x<a.Width;x++){Color u=a.GetPixel(x,y),v=b.GetPixel(x,y);if(u.A!=v.A)throw new Exception("Preset damaged feather alpha");if(u.A==255&&u.ToArgb()!=v.ToArgb())changed++;}Check(changed>100,"User preset applies while preserving every feather-alpha pixel for photo "+(i+1));}
   var variant=new Dictionary<string,object>(meta);variant["variant"]=i+1;BatchLayer.SetCanvas(variant,files[i],i==0?null:variants[0]);variants.Add(variant);
  }
  var originalInfo=Json.Object(original);if(Convert.ToInt32(originalInfo["id"])>0)Ps("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+originalInfo["id"]+")app.activeDocument=app.documents[i];return true;");
  string working=State();int layer=0;
  for(int i=0;i<2;i++){
   layer=BatchLayer.Apply(files[i],variants[i],layer,i==0?new string[0]:new[]{Json.Str(variants[0],"containerFile")},true);
   Check(State()==working,"Background photo return preserves user's current document and active layer for variant "+(i+1));
   Ps("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+target+")app.activeDocument=app.documents[i];return true;");
   File.WriteAllBytes(Path.Combine(folder,"ps-return-"+(i+1)+".png"),FillCapture.CaptureClipboard(folder).Png);
   if(Convert.ToInt32(originalInfo["id"])>0)Ps("for(var i=0;i<app.documents.length;i++)if(app.documents[i].id==="+originalInfo["id"]+")app.activeDocument=app.documents[i];return true;");
  }
  Check(Directory.GetFiles(folder,"*-variants.psd").Length==1&&Directory.GetFiles(folder,"*.psb").Length==0,"Both real photo variants use one PSD container without PSB files");
  File.WriteAllText(Path.Combine(folder,"roundtrip-meta.json"),Json.Encode(variants));
 }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}finally{if(original!=null)try{Ps("var original="+original+";for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id==="+target+")app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id===original.id)app.activeDocument=app.documents[i];return true;");Check(State()==original,"Real-photo test leaves user's original document, layer, history and saved state unchanged");}catch(Exception e){Console.WriteLine("FAIL: "+e.Message);Environment.ExitCode=1;}}}
}
