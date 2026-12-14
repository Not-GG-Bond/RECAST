using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PSAICanvas;
class ColorStageProtocolEvidence {
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);}
 static void Main(string[] args){try{
  string root=args[0],output=Path.Combine(root,"protocol-persistence");Directory.CreateDirectory(output);
  var response=Json.Object(File.ReadAllText(Path.Combine(root,"0182-color-stages-bounded-response.json")));
  var stage=(Dictionary<string,object>)Json.Array(response,"colorStages")[0];
  byte[] final=File.ReadAllBytes(Path.Combine(root,"0182-color-stages-final.png"));
  byte[] raw=File.ReadAllBytes(Path.Combine(root,"0182-color-stages-raw.png"));
  Check((string)Json.Array(response,"images")[0]==ApiClient.DataUrl(final),"actual bounded normalized response preserves the exact successful final PNG string");
  string path=Path.Combine(output,"result.png");File.WriteAllBytes(path,final);
  var evidence=ResultStorage.SaveColorStages(path,ApiClient.DataUrl(raw),stage,"none",false,"");
  var before=(Dictionary<string,object>)evidence["beforePreset"];
  Check(Json.Str(before,"status")=="unavailable" && Json.Str(before,"reason")=="before-preset-protocol-budget-exceeded","real normalized oversize omission reaches persistent diagnostic metadata unchanged");
  Check(!File.Exists(Path.Combine(output,"result-before-preset.png")),"omitted optional PNG creates no misleading diagnostic file");
  Check(File.ReadAllBytes(path).SequenceEqual(final) && File.ReadAllBytes(Path.Combine(output,"result-original.png")).SequenceEqual(raw),"protocol-budget omission preserves both final and untouched raw bytes on disk");
  File.WriteAllText(Path.Combine(output,"evidence.json"),Json.Encode(evidence));
 }catch(Exception e){Console.WriteLine("FAIL: "+e);Environment.ExitCode=1;}}
}
