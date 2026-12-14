"""Targeted .108 migration, search editing and packaged UXP regression.

No live settings, Photoshop, clipboard, login, generation or chat requests.
WebView is confined by the existing unswitched private-desktop launcher.
"""
from pathlib import Path
import hashlib
import json
import subprocess
import zipfile
import run_prompt_corner_review as fixture
import run_ios27_refinement_review as refinement

ROOT=Path(__file__).resolve().parents[1]
APP=ROOT/'build/ios27-review/app'
OUT=ROOT/'test-results/ios27-refinement-r1/delivery-fixes'
OUT.mkdir(parents=True,exist_ok=True)

BACKEND=r'''
using System;using System.IO;using System.Linq;using System.Collections.Generic;using PSAICanvas;
class DeliveryFixes{
 static int checks;
 static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);checks++;}
 static void Refuses(Action run,string label){bool refused=false;try{run();}catch{refused=true;}Check(refused,label);}
 static int Main(){try{
  var caps=new FlowithModelInfo{supportedImageSizes=new[]{"2K","4K"},supportedAspectRatios=new[]{"1:1","16:9"},sizesByAspect=new Dictionary<string,string[]>{{"1:1",new[]{"2K","4K"}},{"16:9",new[]{"2K"}}}};
  var state=new DesignFlowState{available=true,models=new[]{new DesignFlowModel{id="A",channel="api",upstreamModel="model-a",payloadAdapter="banana",supported=true,capabilities=caps},new DesignFlowModel{id="B",channel="api",upstreamModel="model-b",payloadAdapter="banana",supported=true,capabilities=caps}}};
  var current=new Dictionary<string,object>{{"baseUrl","https://example.invalid/v1"},{"imageModel","model-a"},{"imageProtocol","gemini"},{"generationChannel","api"},{"apiCount","3"},{"resolution","4K"},{"designflowModel","B"},{"designflowCount","1"},{"designflowSize","2K"},{"designflowAspect","16:9"},{"flowithModel","keep-flow"},{"flowithCount","2"},{"geminiExtra","{\"generationConfig\":{\"imageConfig\":{\"aspectRatio\":\"1:1\"}}}"}};
  string before=Json.Encode(current);
  var migrated=DesignFlowMigration.Prepare(current,state,"https://example.invalid/v1/");
  Check(Json.Str(migrated,"generationChannel")=="designflow"&&Json.Str(migrated,"designflowModel")=="A","Active API A overrides cached DES model B");
  Check(Json.Str(migrated,"designflowCount")=="3"&&Json.Str(migrated,"designflowSize")=="4K"&&Json.Str(migrated,"designflowAspect")=="1:1","Active API count, size and explicit aspect override stale DES cache");
  Check(Json.Str(migrated,"flowithModel")=="keep-flow"&&Json.Str(migrated,"flowithCount")=="2"&&Json.Encode(current)==before,"Independent Flowith and original settings dictionary untouched");
  foreach(string channel in new[]{"designflow","flowith"}){
   var active=new Dictionary<string,object>(current);active["generationChannel"]=channel;
   var preserved=DesignFlowMigration.Prepare(active,state,"https://example.invalid/v1");
   Check(Json.Str(preserved,"generationChannel")==channel&&Json.Str(preserved,"designflowModel")=="B"&&Json.Str(preserved,"designflowCount")=="1"&&Json.Str(preserved,"designflowSize")=="2K"&&Json.Str(preserved,"designflowAspect")=="16:9","Existing "+channel+" active selection and cached specifications preserved");
  }
  var invalid=new Dictionary<string,object>(current);invalid["geminiExtra"]="{\"generationConfig\":{\"imageConfig\":{\"aspectRatio\":\"16:9\"}}}";
  Refuses(()=>DesignFlowMigration.Prepare(invalid,state,"https://example.invalid/v1"),"Unsupported matrix pair fails closed instead of silently changing settings");
  invalid["geminiExtra"]="{}";invalid["apiCount"]="0";
  Refuses(()=>DesignFlowMigration.Prepare(invalid,state,"https://example.invalid/v1"),"Invalid active API count rejected");
  caps.supportedImageSizes=new[]{"2K"};
  Refuses(()=>DesignFlowMigration.Prepare(current,state,"https://example.invalid/v1"),"Unsupported explicit 4K is not silently downgraded");
  Check(PanelInstaller.PanelVersion=="0.3.108","Installer expects newly versioned UXP component");
  Console.WriteLine("PASSED "+checks+" offline backend checks");return 0;
 }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}}
}
'''

AUDIT=r'''
        await Navigate("index.html");ClientSize=new Size(680,820);
        await Until("window.aiFillChannelPicker && !document.getElementById('model').disabled");
        await Eval("aiFillChannelPicker.open();window.searchBox=document.getElementById('channel-model-search');searchBox.value='Banana';searchBox.dispatchEvent(new Event('input',{bubbles:true}));searchBox.focus();window.beforeHighlight=document.querySelector('.is-highlighted')?.id;");
        await Assert("(()=>{for(const key of ['Home','End'])for(const shiftKey of [false,true]){const e=new KeyboardEvent('keydown',{key,shiftKey,bubbles:true,cancelable:true});searchBox.dispatchEvent(e);if(e.defaultPrevented)return false;}return document.activeElement===searchBox&&searchBox.value==='Banana'&&document.querySelector('.is-highlighted')?.id===beforeHighlight})()","Search Home/End and Shift variants retain native editing and list selection");
        await Assert("(()=>{const e=new KeyboardEvent('keydown',{key:'ArrowDown',isComposing:true,bubbles:true,cancelable:true});searchBox.dispatchEvent(e);return !e.defaultPrevented&&document.querySelector('.is-highlighted')?.id===beforeHighlight})()","IME composing keys do not navigate or select a model");
        await Assert("(()=>{const e=new KeyboardEvent('keydown',{key:'ArrowDown',bubbles:true,cancelable:true});searchBox.dispatchEvent(e);return e.defaultPrevented})()","Search ArrowDown still navigates the list");
        await Eval("searchBox.value='';searchBox.dispatchEvent(new Event('input',{bubbles:true}));document.getElementById('channel-model-trigger').focus();document.getElementById('channel-model-trigger').dispatchEvent(new KeyboardEvent('keydown',{key:'End',bubbles:true,cancelable:true}))");
        await Assert("document.querySelector('.is-highlighted')===Array.from(document.querySelectorAll('.channel-model-option:not(:disabled)')).at(-1)","Trigger End retains list navigation outside the text editor");
        await Eval("document.getElementById('channel-model-trigger').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true,cancelable:true}))");
        await Assert("document.getElementById('channel-model-menu').hidden && uiErrors.length===0","Escape closes without script errors");
        Check(generateCalls==0&&loginCalls==0,"No generation or login requests");
    }
}
'''

def backend():
    source=OUT/'DeliveryFixes.cs';source.write_text(BACKEND,'utf-8-sig')
    exe=APP/'DeliveryFixes.exe'
    subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/out:'+str(exe),'/r:System.Core.dll','/r:'+str(APP/'PSAIFill.exe'),str(source)],check=True)
    try:
        result=subprocess.run([str(exe)],capture_output=True,timeout=15)
        (OUT/'backend.log').write_bytes(result.stdout+result.stderr)
        print((result.stdout+result.stderr).decode('utf-8',errors='replace'));result.check_returncode()
    finally:exe.unlink(missing_ok=True)

def package():
    manifest=json.loads((APP.parent/'candidate-manifest.json').read_text('utf-8'))
    with zipfile.ZipFile(APP/'AI-Fill-Properties.ccx') as panel:
        files={p.relative_to(APP/'uxp').as_posix():p for p in (APP/'uxp').rglob('*') if p.is_file()}
        assert set(panel.namelist())==set(files)
        assert all(panel.read(n)==p.read_bytes() for n,p in files.items())
        assert json.loads(panel.read('manifest.json'))['version']=='0.3.108'
        assert {'icons/spark-dark.svg','icons/spark-light.svg'}<=set(files)
    archive=APP.parent/'AI-Fill-0.3.108-review-Windows-x64.zip'
    with zipfile.ZipFile(archive) as z:
        assert set(z.namelist())=={'AI-Fill/'+n for n in manifest['files']}
        for name,sha in manifest['files'].items():
            assert hashlib.sha256((APP/name).read_bytes()).hexdigest()==sha
            assert hashlib.sha256(z.read('AI-Fill/'+name)).hexdigest()==sha
    evidence={'files':len(manifest['files']),'ccxExactSourceMatch':True,'panelVersion':'0.3.108','packageSha256':hashlib.sha256(archive.read_bytes()).hexdigest(),'deployed':False}
    (OUT/'package.json').write_text(json.dumps(evidence,indent=2),'utf-8')
    print(json.dumps(evidence))

if __name__=='__main__':
    backend()
    fixture.OUT=OUT;fixture.AUDIT=AUDIT
    fixture.run('search-editing',APP,refinement.transform)
    package()
