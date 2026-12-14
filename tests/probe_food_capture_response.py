"""Isolate raw COM response from the exact production material capture script.

Only creates and closes one synthetic document. Does not call an external API.
Run only when this helper has exclusive Photoshop scripting access.
"""
from pathlib import Path
import argparse
import json
import re
import shutil
import subprocess
import uuid

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--no-refresh', action='store_true')
parser.add_argument('--envelope-file', action='store_true')
args = parser.parse_args()
OUT = ROOT / 'test-results' / ('food-capture-probe-' + uuid.uuid4().hex[:8])
OUT.mkdir()
shutil.copy2(ROOT / 'dist/AI-Fill/PSAIFill.exe', OUT / 'PSAIFill.exe')
source = (ROOT / 'host/FillCapture.cs').read_text('utf-8')
source = source[source.index('static Dictionary<string,object> CaptureCanvas'):]
body = re.search(r'string script=@"([\s\S]*?)"\.Replace\("IMAGEPATH"', source)[1].replace('""', '"')
for key, value in {
    'IMAGEPATH': json.dumps(str(OUT / 'image.png')),
    'MASKPATH': json.dumps(str(OUT / 'mask')),
    'SELECTIONNAME': json.dumps('AI Fill Probe Selection'),
    'EXPAND': 'false', 'AUTOMATIC': 'true',
    'RELEASESELECTION': 'true', 'MATERIAL': 'true',
}.items():
    body = body.replace(key, value)
if args.no_refresh:
    body = body.replace('try{app.refresh();}catch(ignoreRefresh){}', '')
host = (ROOT / 'host/Photoshop.cs').read_text('utf-8')
stringify = re.search(r'const string stringify = @"([\s\S]*?)";', host)[1].replace('""', '"')
script = '(function(){' + stringify + 'try{return j({ok:true,value:(function(){' + body + '})()});}catch(e){return j({ok:false,error:String(e)});}})()'
if args.envelope_file:
    script = 'var __foodResponse=' + script + ';var __foodFile=new File(' + json.dumps(str(OUT / 'envelope.txt')) + ");__foodFile.open('w');__foodFile.write(__foodResponse);__foodFile.close();__foodResponse;"
(OUT / 'capture.jsx').write_text(script, encoding='utf-8')
code = r'''
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using PSAICanvas;
class Probe {
 static object Ps(string code){try{return typeof(Photoshop).GetMethod("RunWithoutRedraw",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{code});}catch(TargetInvocationException e){throw e.InnerException??e;}}
 [STAThread]static void Main(string[] args){object app=null;int id=0,previous=0;try {
  var session=Json.Object(Json.Encode(Ps("var previous=app.documents.length?app.activeDocument.id:0,d=app.documents.add(UnitValue(256,'px'),UnitValue(128,'px'),72,'AI Fill food capture PROBE',NewDocumentMode.RGB,DocumentFill.TRANSPARENT,1,BitsPerChannelType.EIGHT,'sRGB IEC61966-2.1'),c=new SolidColor();c.rgb.red=160;c.rgb.green=120;c.rgb.blue=100;d.selection.select([[0,0],[200,0],[200,128],[0,128]]);d.selection.fill(c);d.selection.deselect();return {original:previous,doc:d.id};")));
  id=Convert.ToInt32(session["doc"]);previous=Convert.ToInt32(session["original"]);
  app=Marshal.GetActiveObject("Photoshop.Application");
  var type=typeof(Photoshop).Assembly.GetType("PSAICanvas.PhotoshopRedrawScope");
  using(var redraw=(IDisposable)type.GetMethod("Begin",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).Invoke(null,null)) {
   var raw=app.GetType().InvokeMember("DoJavaScript",BindingFlags.InvokeMethod,null,app,new object[]{File.ReadAllText(args[0])});
   string output=Convert.ToString(raw);File.WriteAllText(args[1],"type="+(raw==null?"null":raw.GetType().FullName)+"\nlength="+output.Length+"\n"+output);
   Console.WriteLine("RAW: "+Json.Encode(output));
  }
 }catch(Exception error){Console.WriteLine(error);Environment.ExitCode=1;}
 finally {
  if(app!=null && Marshal.IsComObject(app))Marshal.ReleaseComObject(app);
  if(id>0)Ps("for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id==="+id+")app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var j=0;j<app.documents.length;j++)if(app.documents[j].id==="+previous+"){app.activeDocument=app.documents[j];break;}return true;");
 }
 }
}
'''
(OUT / 'Probe.cs').write_text(code, encoding='utf-8')
exe = OUT / 'Probe.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64', '/out:' + str(exe), '/r:' + str(OUT / 'PSAIFill.exe'), str(OUT / 'Probe.cs')], check=True)
subprocess.run([str(exe), str(OUT / 'capture.jsx'), str(OUT / 'raw.txt')], check=True, timeout=50)
print('Artifacts:', OUT)
