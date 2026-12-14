"""Read-only product audit: shipped UI, synthetic settings, unswitched desktop.

Never loads a user profile, calls Photoshop/UPI, contacts a service, or changes
production files. Observed defects are assertions about current behaviour,
not regression acceptance of that behaviour.
"""
from pathlib import Path
import hashlib
import json
import shutil
import sys
import zipfile

import run_prompt_corner_review as fixture

ROOT = fixture.ROOT
OUT = ROOT / 'test-results/api-settings-20261211'
ZIP = ROOT / 'build/publish-0149-preview/AI-Fill-0.3.149-Windows-x64.zip'
APP = OUT / 'shipped-0149/AI-Fill'

AUDIT = r'''
        ClientSize=new Size(760,760);
        foreach(string scenario in new[]{"missing-channel","flowith","designflow","api"}){
          auditSettings=Json.Object("{\"baseUrl\":\"https://example.invalid/v1\",\"imageModel\":\"gemini-nano-banana-2.1\",\"imageProtocol\":\"gemini\",\"extra\":\"{}\",\"geminiExtra\":\"{}\",\"flowithModel\":\"fixture-flow\",\"designflowModel\":\"fixture-des\"}");
          if(scenario!="missing-channel")auditSettings["generationChannel"]=scenario;
          await Navigate("index.html");await Until("!!window.aiFillChannelBridge && !document.getElementById('generate').disabled");
          await Eval("document.getElementById('settings-open').click()");ClientSize=new Size(760,760);
          await Until("!document.getElementById('settings').hidden && !!document.getElementById('settings-provider-cloud')");
          await Eval("document.getElementById('settings-tab-0').click();document.getElementById('settings-provider-cloud').click()");
          await Task.Delay(80);
          string state=await Eval(@"(()=>{const ids=['baseUrl','apiKey','remember','imageModel','imageProtocol'];return {channel:document.getElementById('generation-channel').value,fields:ids.map(id=>{const e=document.getElementById(id),r=e.getBoundingClientRect();return{id,disabled:e.disabled,visible:r.width>0&&r.height>0,hit:document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)?.id||'',readOnly:e.readOnly}}),errors:uiErrors}})()");
          Console.WriteLine("OBSERVED_"+scenario+"="+state);
          File.WriteAllText(Path.Combine(root,"test-results","ios-preview",scenario+"-state.json"),state);
          await Capture(scenario+"-cloud");
          await Assert("['baseUrl','apiKey'].every(id=>document.getElementById(id).getBoundingClientRect().height>0)",scenario+": Cloud detail contains visible address and key fields");
          if(scenario!="api"){
            await Assert("['baseUrl','apiKey','remember','imageModel','imageProtocol'].every(id=>document.getElementById(id).disabled)","REPRODUCED defect: "+scenario+" disables the Cloud configuration fields");
            await Mouse("#baseUrl",true);
            await Assert("document.activeElement.id!=='baseUrl'","REPRODUCED defect: disabled address cannot acquire input focus");
          }else{
            await Mouse("#baseUrl",true);
            await Assert("document.activeElement.id==='baseUrl'","Explicit API channel accepts actual pointer focus");
            await Eval("document.getElementById('baseUrl').select()");
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText",Json.Encode(new{text="https://typed.invalid/v1"}));
            await Mouse("#apiKey",true);
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText",Json.Encode(new{text="SYNTHETIC-NOT-A-REAL-KEY"}));
            await Assert("document.getElementById('baseUrl').value==='https://typed.invalid/v1' && document.getElementById('apiKey').value==='SYNTHETIC-NOT-A-REAL-KEY' && document.getElementById('apiKey').type==='password'","Synthetic text insertion reaches address and masked key without drag or overlay interception");
            failSave=true;
            await Eval("document.getElementById('settings-form').requestSubmit()");await Until("!document.getElementById('error').hidden");
            await Assert("!document.getElementById('settings').hidden && document.getElementById('baseUrl').value==='https://typed.invalid/v1' && !document.getElementById('baseUrl').disabled","Mock save rejection leaves settings and draft editable");
            failSave=false;
            await Eval("document.getElementById('settings-form').requestSubmit()");await Until("document.getElementById('settings').hidden");
            Check(Json.Str(lastSaved,"baseUrl")=="https://typed.invalid/v1" && lastKeyMatches,"Explicit API sends edited values and synthetic key to host");
            await Eval("document.getElementById('settings-open').click()");ClientSize=new Size(760,760);
            await Eval("document.getElementById('settings-tab-0').click();document.getElementById('settings-provider-cloud').click()");
            await Assert("document.getElementById('baseUrl').value==='https://typed.invalid/v1' && document.getElementById('apiKey').value==='SYNTHETIC-NOT-A-REAL-KEY'","Successful mocked round trip restores in-memory values on reopen");
          }
          if(scenario=="flowith" || scenario=="designflow"){
            // Programmatic injection is deliberately NOT claimed as user input:
            // it isolates the independent save-payload omission behind disabled UI.
            await Eval("document.getElementById('baseUrl').value='https://ignored.invalid/v1';document.getElementById('settings-form').requestSubmit()");
            await Until("document.getElementById('settings').hidden");
            Check(Json.Str(lastSaved,"baseUrl")=="https://example.invalid/v1","REPRODUCED defect: "+scenario+" save omits changed Cloud address even if fields were re-enabled");
            Check(Json.Str(lastSaved,"generationChannel")==scenario,"Editing Cloud settings does not itself change the selected generation channel");
          }
          await Assert("uiErrors.length===0",scenario+": no unhandled page exception in audited operations");
        }
        Console.WriteLine("LIMITS: no Windows clipboard paste, production credential/disk round trip, Photoshop, UPI, network, or real Key was tested.");
    }
}
'''


def bridge(source):
    source = source.replace('int propertiesRequests;', '''
    int propertiesRequests;
    System.Collections.Generic.Dictionary<string,object> auditSettings,lastSaved;
    bool failSave,lastKeyMatches;
''')
    marker = '        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=true,value=value}));'
    assert source.count(marker) == 1
    return source.replace(marker, '''
        if(command=="init")value=new{settings=auditSettings,models=ModelCatalog.Presets,panel=new{pinned=true},references=new object[0]};
        if(command=="settings"){
          if(failSave){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=false,error="Synthetic save failure"}));return;}
          var data=(System.Collections.Generic.Dictionary<string,object>)msg["data"];
          lastSaved=(System.Collections.Generic.Dictionary<string,object>)data["settings"];
          lastKeyMatches=Json.Str(data,"apiKey")=="SYNTHETIC-NOT-A-REAL-KEY";
          auditSettings=lastSaved;value=true;
        }
''' + marker)


if __name__ == '__main__':
    OUT.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(ZIP) as z:
        for name in z.namelist():
            if name.startswith('AI-Fill/web/') or name == 'AI-Fill/PSAIFill.exe':
                z.extract(name, APP.parent)
    fixture.OUT = OUT
    source = (ROOT / 'tests/InterfaceVisualTests.cs').read_text('utf-8-sig')
    # Preserve existing network-denied native WebView setup, replace all old UI assertions.
    setup = source[source.index('        Directory.CreateDirectory(', source.index('    async Task Run(){')):source.index('        ClientSize=new Size(620,264);await Navigate("index.html");', source.index('    async Task Run(){'))]
    message = source[source.index('    async void Message('):source.index('    // Historical checks retained')]
    fixture.AUDIT = setup + AUDIT.rsplit('\n}', 1)[0] + '\n' + message + '\n}\n'
    evidence = fixture.run('api-settings', APP, bridge)
    manifest = {'zip': str(ZIP), 'sha256': hashlib.sha256(ZIP.read_bytes()).hexdigest(),
                'evidence': str(evidence), 'productModified': False,
                'limits': 'Synthetic host settings only; no live PS, real Key, Windows clipboard, disk credential round trip, UPI, or network.'}
    (OUT / 'provenance.json').write_text(json.dumps(manifest, ensure_ascii=False, indent=2), 'utf-8')
