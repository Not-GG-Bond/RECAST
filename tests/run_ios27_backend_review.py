"""Candidate host, read-only live directory + in-memory migration checks. No submit."""
from pathlib import Path
import subprocess
import shutil

ROOT=Path(__file__).resolve().parents[1]
APP=ROOT/'build/ios27-review/app'
OUT=ROOT/'test-results/ios27-refinement-r1/backend'
OUT.mkdir(parents=True,exist_ok=True)
code=r'''
using System;using System.IO;using System.Linq;using System.Collections.Generic;using PSAICanvas;
class BackendReview{
  static int checks;
  static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);checks++;}
  static void Refuses(Action action,string name){bool denied=false;try{action();}catch{denied=true;}Check(denied,name);}
  static int Main(string[] args){try{
    string profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PSAIFill");
    string file=Path.Combine(profile,"settings.json"),before=File.ReadAllText(file);
    var actual=Json.Object(before);string cli=DesignFlow.Locate(Json.Str(actual,"designflowCli"));
    var state=DesignFlow.ReadState(cli);Check(state.available,"Actual DES connection and official schema read");
    Check(Json.Bool((Dictionary<string,object>)state.providers["dreamina"],"connected") && !Json.Bool((Dictionary<string,object>)state.providers["libtv"],"connected"),"Actual provider array retains Dreamina connected / LibTV disconnected");
    var recovery=new DesignFlowJob{expected=1,deliveries=new[]{new Dictionary<string,object>{{"index",4},{"count",4}}}};
    Check(DesignFlowJobs.DeliveryIndex(recovery,0)==4,"Skill recovery keeps original variant 4 rather than local slot 1");
    Check(state.models.Any(m=>m.channel=="api"&&m.supported),"Actual DES API models retained");
    Check(state.models.Count(m=>m.channel=="dreamina")==4 && !state.models.Any(m=>m.channel=="flowith"),"Four real Dreamina models; DES Flowith excluded");
    var prepared=DesignFlowMigration.Prepare(actual,state,DesignFlowMigration.ConfigAddress(cli));
    Check(Json.Str(prepared,"generationChannel")==Json.Str(actual,"generationChannel"),"Current independent Flowith selection retained");
    Check(Json.Str(prepared,"desApiMigration")=="v1" && Json.Str(prepared,"baseUrl")==Json.Str(actual,"baseUrl"),"Exact address/protocol migration checked without exposing or replacing credentials");
    Check(Json.Str(prepared,"apiCount")==Json.Str(actual,"apiCount") && Json.Str(prepared,"flowithCount")==Json.Str(actual,"flowithCount"),"Independent saved counts retained");
    var legacy=new Dictionary<string,object>(actual);legacy["generationChannel"]="api";legacy["apiCount"]="3";legacy["resolution"]="4K";
    var migrated=DesignFlowMigration.Prepare(legacy,state,DesignFlowMigration.ConfigAddress(cli));
    Check(Json.Str(migrated,"generationChannel")=="designflow" && Json.Str(migrated,"designflowCount")=="3" && Json.Str(migrated,"designflowSize")=="4K","Legacy model routes to DES with count/size preserved");
    var matched=state.models.Single(m=>m.id==Json.Str(migrated,"designflowModel"));
    Check(matched.channel=="api" && matched.upstreamModel==Json.Str(actual,"imageModel") && matched.payloadAdapter=="banana","Selected route matches real upstream and protocol, not display name");
    Refuses(()=>DesignFlowMigration.Prepare(legacy,state,"https://different.invalid/v1"),"Different address fails closed");
    legacy["imageModel"]="does-not-exist";Refuses(()=>DesignFlowMigration.Prepare(legacy,state,DesignFlowMigration.ConfigAddress(cli)),"Missing model never silently falls back");
    var selected=DesignFlow.SelectModel(prepared,matched.id,"2",state);
    Check(Json.Str(selected,"generationChannel")=="designflow" && Json.Str(selected,"flowithCount")=="2","Real DES SelectModel saves the leaving provider current count");
    var skill=DesignFlowMigration.Match(state,"seedream-5-pro","openai");Check(skill.channel=="api"&&skill.payloadAdapter=="gpt-image","Existing stainless workflow has a real DES target");
    var noApi=new DesignFlowState{available=true,models=state.models.Where(m=>m.channel!="api").ToArray()};
    Refuses(()=>DesignFlowMigration.Prepare(actual,noApi,DesignFlowMigration.ConfigAddress(cli)),"Empty DES API directory cannot delete or auto-replace the old model");
    File.WriteAllText(args[0],Json.Encode(new{version=state.version,models=state.models,providers=state.providers,available=state.available,message="Read-only live DES catalogue; no generation submitted",canvases=new object[0]}));
    var flow=FlowithCowork.ReadState(Json.Str(actual,"flowithAccountId"));
    Check(flow.available && flow.models!=null && flow.models.Length>0,"Independent Flowith directory read without login or generation");
    File.WriteAllText(args[1],Json.Encode(new{available=flow.available,loggedIn=flow.loggedIn,authenticated=flow.loggedIn,message="Read-only independent Flowith directory",models=flow.models}));
    Check(File.ReadAllText(file)==before,"Personal settings file untouched by migration preparation");
    Console.WriteLine("PASSED "+checks+"; candidate "+BuildInfo.Version+"; no upload, submit, settings writes or Photoshop calls");return 0;
  }catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}}
}
'''
source=OUT/'BackendReview.cs'
source.write_text(code,encoding='utf-8-sig')
exe=APP/'BackendReview.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/out:'+str(exe),'/r:System.Core.dll','/r:'+str(APP/'PSAIFill.exe'),str(source)],check=True)
try:
    result=subprocess.run([str(exe),str(OUT/'real-des-catalog.json'),str(OUT/'real-flowith-catalog.json')],capture_output=True,timeout=120)
    (OUT/'checks.log').write_bytes(result.stdout+result.stderr)
    print((result.stdout+result.stderr).decode('utf-8',errors='replace'))
    result.check_returncode()
finally:exe.unlink(missing_ok=True)
