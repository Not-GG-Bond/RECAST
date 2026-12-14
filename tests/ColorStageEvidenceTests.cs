using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using PSAICanvas;

class ColorStageEvidenceTests {
 static int checks;
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);checks++;}
 static string Hash(byte[] b){using(var s=SHA256.Create())return BitConverter.ToString(s.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
 static Dictionary<string,object> Part(Dictionary<string,object> e,string name){return (Dictionary<string,object>)e[name];}
 static byte[] Picture(ImageFormat format){using(var b=new Bitmap(12,9))using(var g=Graphics.FromImage(b))using(var m=new MemoryStream()){g.Clear(Color.Coral);b.Save(m,format);return m.ToArray();}}
 static void Main(string[] args){try{Run(args[0],args[1]);Console.WriteLine("CHECKS: "+checks);}catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
 static void Run(string root,string lut){
  Directory.CreateDirectory(root);var png=Picture(ImageFormat.Png);var jpg=Picture(ImageFormat.Jpeg);
  string final=Path.Combine(root,"方案 空格.png");File.WriteAllBytes(final,png);string url=ApiClient.DataUrl(png),raw=ApiClient.DataUrl(jpg);
  var stage=new Dictionary<string,object>{{"beforePreset",url},{"encodingMilliseconds",4.2}};
  var e=ResultStorage.SaveColorStages(final,raw,stage,ColorPreset.Id,true,lut);
  Check(File.ReadAllBytes(Path.Combine(root,"方案 空格-original.jpg")).SequenceEqual(jpg),"model JPEG is preserved byte for byte, without resize or re-encoding");
  Check(File.ReadAllBytes(Path.Combine(root,"方案 空格-before-preset.png")).SequenceEqual(png),"pre-preset PNG is saved unmodified next to the result");
  Check(File.ReadAllBytes(final).SequenceEqual(png),"final PNG remains byte identical after diagnostic persistence");
  Check((string)Part(e,"raw")["sha256"]==Hash(jpg) && (string)Part(e,"final")["sha256"]==Hash(png),"raw and final hashes independently identify actual stored bytes");
  Check((string)Part(e,"preset")["sha256"]==Hash(File.ReadAllBytes(lut)) && (string)e["presetId"]==ColorPreset.Id && (bool)e["presetApplied"],"preset ID and actual LUT asset hash are correlated");
  Check((int)Part(e,"beforePreset")["width"]==12 && (int)Part(e,"beforePreset")["height"]==9,"pre-preset pixel dimensions are recorded without DPI resampling");
  Check(Json.Str(e,"beforePresetBoundary").Contains("pre-LUT-and-final-alpha"),"stage explicitly identifies the geometry/cast/LUT/alpha boundary");
  string json=Json.Encode(e);Check(!json.Contains(root) && !json.Contains("data:image") && !json.Contains("base64"),"evidence contains no full paths, settings or image payloads");
  Check(e.ContainsKey("persistenceMilliseconds") && Convert.ToDouble(e["encodingMilliseconds"])==4.2,"encoding and worker persistence timings remain distinct");
  var retry=ResultStorage.SaveColorStages(final,raw,stage,ColorPreset.Id,true,lut);
  Check(Json.Str(Part(retry,"raw"),"status")=="saved" && Directory.GetFiles(root,"*-original.*").Length==1,"identical evidence retry is idempotent");
  // Verify a different model payload cannot overwrite the saved source.
  var other=(byte[])jpg.Clone();other[other.Length-1]^=1;
  var collision=ResultStorage.SaveColorStages(final,"data:image/jpeg;base64,"+Convert.ToBase64String(other),stage,"none",false,lut);
  Check(Json.Str(Part(collision,"raw"),"status")=="unavailable" && File.ReadAllBytes(Path.Combine(root,"方案 空格-original.jpg")).SequenceEqual(jpg),"conflicting evidence never overwrites earlier raw bytes");
  string failed=Path.Combine(root,"failure.png");File.WriteAllBytes(failed,png);
  Directory.CreateDirectory(Path.Combine(root,"failure-before-preset.png"));
  var missing=ResultStorage.SaveColorStages(failed,raw,stage,ColorPreset.Id,true,Path.Combine(root,"absent-lut.png"));
  Check(Json.Str(Part(missing,"beforePreset"),"status")=="unavailable" && Json.Str(Part(missing,"raw"),"status")=="saved","auxiliary I/O failure does not discard other saved stages");
  Check(Json.Str(Part(missing,"preset"),"status")=="unavailable" && File.ReadAllBytes(failed).SequenceEqual(png),"missing LUT diagnostic does not damage or replace final result");
  var malformed=ResultStorage.SaveColorStages(failed,"invalid",new Dictionary<string,object>{{"beforePreset","data:image/png;base64,invalid"}},"none",false,lut);
  Check(Json.Str(Part(malformed,"raw"),"status")=="unavailable" && Json.Str(Part(malformed,"beforePreset"),"status")=="unavailable" && Json.Str(Part(malformed,"final"),"status")=="saved","malformed auxiliary payloads cannot invalidate a saved final image");
  string invalid=Path.Combine(root,"invalid-size.png");File.WriteAllBytes(invalid,png);var badSize=(byte[])png.Clone();for(int i=16;i<20;i++)badSize[i]=0;
  var invalidStage=ResultStorage.SaveColorStages(invalid,raw,new Dictionary<string,object>{{"beforePreset",ApiClient.DataUrl(badSize)}},"none",false,lut);
  Check(Json.Str(Part(invalidStage,"beforePreset"),"status")=="unavailable" && !File.Exists(Path.Combine(root,"invalid-size-before-preset.png")),"invalid diagnostic dimensions are rejected before creating an auxiliary file");
  var absent=ResultStorage.SaveColorStages(failed,raw,null,"none",false,lut);
  Check(Json.Str(Part(absent,"beforePreset"),"reason")=="no-stage-received" && !absent.ContainsKey("preset"),"missing frontend stage and disabled preset are represented honestly");
  var oversize=ResultStorage.SaveColorStages(failed,raw,new Dictionary<string,object>{{"error","before-preset-protocol-budget-exceeded"}},"none",false,lut);
  Check(Json.Str(Part(oversize,"beforePreset"),"reason")=="before-preset-protocol-budget-exceeded" && Json.Str(Part(oversize,"raw"),"status")=="saved" && Json.Str(Part(oversize,"final"),"status")=="saved","optional protocol-budget omission keeps raw/final and a precise missing-stage reason");
  Check(Directory.GetFiles(root,"*.tmp").Length==0,"failed and successful evidence writes clean temporary files");
  Check(FillBar.RetainColorStages(true,true,"") && FillBar.RetainColorStages(true,false,ProductWorkflow.Lighting) && FillBar.RetainColorStages(true,false,ProductWorkflow.Remove),"production retention policy enables only intended full-frame product workflows");
  Check(!FillBar.RetainColorStages(false,true,"") && !FillBar.RetainColorStages(false,false,ProductWorkflow.Lighting) && !FillBar.RetainColorStages(true,false,"") && !FillBar.RetainColorStages(true,false,MoveRepairSession.WorkflowId),"ordinary, partial and move workflows do not enable extra PNG encoding");
 }
}
