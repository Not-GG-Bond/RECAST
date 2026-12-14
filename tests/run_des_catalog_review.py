"""Compile the exact candidate catalogue normalizer in isolation; no live calls."""
from pathlib import Path
import subprocess
import shutil

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results/ios27-refinement-r1/catalog'
OUT.mkdir(parents=True, exist_ok=True)
source = (ROOT / 'host/DesignFlow.cs').read_text('utf-8-sig')
dto = source[source.index('public sealed class DesignFlowModel'):source.index('public sealed class DesignFlowState')]
methods = source[source.index('    internal static DesignFlowModel[] NormalizeModels'):source.index('    public static string Endpoint')]
strings = next(line for line in source.splitlines() if 'static string[] Strings(' in line)
harness = r'''
class CatalogReview {
  static int n;
  static void Check(bool ok,string name){if(!ok)throw new Exception(name);n++;Console.WriteLine("PASS "+name);}
  static Dictionary<string,object> Directory(params object[] models){return Json.Object(Json.Encode(new{apiModels=models,localModels=new object[0]}));}
  static int Main(string[] args){try{
    var api=new{id="a",displayName="Seedream name is not a provider",kind="image",channel="api",payloadAdapter="banana",upstreamModelId="gemini-3.1-flash-image-preview"};
    var current=NormalizeModels(Directory(api),"0.7.22").Single();
    Check(current.channel=="api" && current.supported,"Structured channel, not display-name guessing");
    Check(current.capabilities.supportedAspectRatios.Contains("1:8") && current.capabilities.supportedImageSizes.SequenceEqual(new[]{"1K","2K","4K"}),"Verified Banana2 profile in DES 0.7.22");
    Check(!NormalizeModels(Directory(api),"0.7.23").Single().supported,"Unverified version does not inherit capability fallback");
    var explicitModel=new{id="d",label="Banana named local model",kind="image",channel="dreamina",ratios=new[]{"auto","1:1","3:2"},sizes=new[]{"2K"},maxReferences=5};
    var d=NormalizeModels(Directory(explicitModel),"0.7.22").Single();
    Check(d.channel=="dreamina" && d.capabilities.maxReferenceImages==5 && d.capabilities.supportedAspectRatios.Length==2,"Official local metadata and declared limit retained");
    Check(NormalizeModels(Directory(new{id="f",channel="flowith"},new{id="text",channel="api",kind="text"},new{id="unknown",channel="unknown"}),"0.7.22").Length==0,"Duplicate DES Flowith, text and unknown routes excluded");
    Check(NormalizeModels(Directory(api,api,explicitModel),"0.7.22").Length==2,"Only identical channel/id entries deduplicated");
    var unknown=NormalizeModels(Directory(new{id="x",channel="api",payloadAdapter="unknown"}),"0.7.22").Single();
    Check(!unknown.supported,"Unknown adapters do not invent capabilities");
    var matrix=NormalizeModels(Directory(new{id="m",channel="api",usesSizeMatrix=true,ratios=new[]{"1:1"},sizes=new[]{"2K"}}),"0.7.22").Single();
    Check(!matrix.supported,"Unresolved size matrix remains explicitly unavailable");
    var envelope=Json.Object(File.ReadAllText(args[0]));var recorded=(Dictionary<string,object>)envelope["data"];
    var actual=NormalizeModels(recorded,"0.7.22");
    Check(actual.Any(m=>m.channel=="api"&&m.supported) && actual.Count(m=>m.channel=="dreamina")==4,"Recorded real DES catalogue keeps API and four Dreamina models");
    Check(!actual.Any(m=>m.channel=="flowith"),"Recorded catalogue never duplicates independent Flowith");
    Console.WriteLine("PASSED "+n+"; extracted candidate method only, not full host build or live routing");return 0;
  }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
'''
harness = harness.replace('class CatalogReview {', 'class CatalogReview {\n' + strings + '\n' + methods)
path = OUT / 'CatalogReview.cs'
path.write_text('using System;using System.IO;using System.Linq;using System.Collections.Generic;using PSAICanvas;\n' + dto + harness, encoding='utf-8-sig')
shutil.copy2(ROOT / 'dist/AI-Fill/PSAIFill.exe', OUT / 'PSAIFill.exe')
exe = OUT / 'CatalogReview.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/out:'+str(exe),'/r:System.Core.dll','/r:'+str(OUT/'PSAIFill.exe'),str(path)], check=True)
result = subprocess.run([str(exe),str(ROOT/'build/designflow-03107/models.json')], capture_output=True)
(OUT/'checks.log').write_bytes(result.stdout+result.stderr)
print((result.stdout+result.stderr).decode('utf-8',errors='replace'))
result.check_returncode()
