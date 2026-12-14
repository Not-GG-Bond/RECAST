"""Current production-injected UI, real persistence helper, virtual profiles only.

Uses an unswitched private desktop. No clipboard, PS, account or network access.
Keeps the shipped-149 defect audit and frozen release untouched.
"""
import hashlib
import json
import shutil
import sys
import zipfile
from pathlib import Path
import run_api_settings_audit as audit
import run_prompt_corner_review as fixture

ROOT = fixture.ROOT
OUT = ROOT / 'test-results/api-settings-repair-20261211'
APP = ROOT / 'build/api-settings-repair-20261211/app'

BODY = r'''
        ClientSize=new Size(760,760);
        foreach(string scenario in new[]{"missing-channel","flowith","designflow","api"}){
          auditSettings=Json.Object("{\"baseUrl\":\"https://example.invalid/v1\",\"imageModel\":\"gemini-nano-banana-2.1\",\"imageProtocol\":\"gemini\",\"extra\":\"{}\",\"geminiExtra\":\"{}\",\"flowithModel\":\"fixture-flow\",\"designflowModel\":\"fixture-des\",\"remember\":true,\"unrelated\":\"keep\"}");
          if(scenario!="missing-channel")auditSettings["generationChannel"]=scenario;
          profile=Path.Combine(root,"test-results","virtual-profiles",scenario);Directory.CreateDirectory(profile);auditKey="";saveCalls=0;commitCalls=0;receipts=new SettingsSaveReceipts();
          await Navigate("index.html");await Until("!!window.aiFillChannelBridge && !document.getElementById('generate').disabled");
          await OpenCloud();
          await Assert("['baseUrl','apiKey','remember','imageModel','imageProtocol'].every(id=>!document.getElementById(id).disabled)",scenario+": Cloud fields editable independent of generation channel");
          await Mouse("#baseUrl",true);await Assert("document.activeElement.id==='baseUrl'",scenario+": actual pointer focuses address");
          await Eval("document.getElementById('baseUrl').select()");
          await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText",Json.Encode(new{text="https://typed.invalid/v1"}));
          await Mouse("#apiKey",true);
          await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText",Json.Encode(new{text="SYNTHETIC-NOT-A-REAL-KEY"}));
          await Assert("document.getElementById('baseUrl').value==='https://typed.invalid/v1' && document.getElementById('apiKey').value==='SYNTHETIC-NOT-A-REAL-KEY' && document.getElementById('apiKey').type==='password'",scenario+": address and masked Key accept synthetic text");
          await Capture(scenario+"-editable");
          failSave=true;saveDelay=180;
          await Eval("document.getElementById('settings-form').requestSubmit();document.getElementById('settings-form').requestSubmit();document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}));document.getElementById('settings-close').click()");
          await Assert("!document.getElementById('settings').hidden && document.getElementById('settings-form').inert",scenario+": delayed save keeps dialog and freezes only settings form");
          await Until("!document.getElementById('settings-form').inert && !document.getElementById('error').hidden");
          Check(saveCalls==1,scenario+": duplicate submit suppressed");
          await Assert("!document.getElementById('settings').hidden && !document.getElementById('settings-close').disabled && document.getElementById('apiKey').value==='SYNTHETIC-NOT-A-REAL-KEY'",scenario+": rejected save unlocks and preserves edits");
          failSave=false;saveDelay=0;
          await Eval("document.getElementById('settings-form').requestSubmit()");await Until("document.getElementById('settings').hidden");
          string expected=scenario=="missing-channel"?"api":scenario;
          Check(Json.Str(auditSettings,"baseUrl")=="https://typed.invalid/v1" && Json.Str(auditSettings,"generationChannel")==expected && lastChanged,scenario+": real helper saves API edits without switching generation channel");
          Check(auditKey=="SYNTHETIC-NOT-A-REAL-KEY" && Json.Str(auditSettings,"unrelated")=="keep" && File.Exists(Path.Combine(profile,"credential.bin")),scenario+": virtual encrypted persistence and unrelated config retained");
          await OpenCloud();
          await Assert("document.getElementById('baseUrl').value==='https://typed.invalid/v1' && document.getElementById('apiKey').value==='SYNTHETIC-NOT-A-REAL-KEY'",scenario+": reopen restores accepted fields");
          byte[] before=File.ReadAllBytes(Path.Combine(profile,"credential.bin"));
          await Eval("document.getElementById('settings-form').requestSubmit()");await Until("document.getElementById('settings').hidden");
          Check(!lastChanged && Convert.ToBase64String(before)==Convert.ToBase64String(File.ReadAllBytes(Path.Combine(profile,"credential.bin"))),scenario+": unchanged Key flag preserves exact ciphertext");
          // Full navigation reloads init from the saved temporary profile.
          await Navigate("index.html");await Until("!document.getElementById('generate').disabled");await OpenCloud();
          await Assert("document.getElementById('baseUrl').value==='https://typed.invalid/v1' && document.getElementById('apiKey').value==='SYNTHETIC-NOT-A-REAL-KEY'",scenario+": page restart restores disk settings and session credential");
          await Eval("document.getElementById('apiKey').value='';document.getElementById('settings-form').requestSubmit()");await Until("document.getElementById('settings').hidden");
          Check(lastChanged && auditKey=="" && !File.Exists(Path.Combine(profile,"credential.bin")),scenario+": explicit clearing is persisted");
          await Assert("uiErrors.length===0",scenario+": no unhandled script errors");
        }
        // The first request commits but its reply is lost. Waiting is bounded;
        // confirmation must replay the real host receipt, not reapply the draft.
        await OpenCloud();dropReply=true;saveDelay=0;
        await Eval("document.getElementById('baseUrl').value='https://first.invalid/v1';document.getElementById('settings-form').requestSubmit()");
        await Until("!document.getElementById('settings-form').inert && document.getElementById('error').textContent.includes('不代表保存失败')");
        Check(Json.Str(auditSettings,"baseUrl")=="https://first.invalid/v1","Lost reply is not falsely treated as uncommitted storage");
        await Assert("!document.getElementById('settings-close').disabled && document.querySelector('#settings-form [type=submit]').textContent==='确认上次保存'","No reply unlocks editor and close with an explicit confirmation action");
        await Eval("document.getElementById('baseUrl').value='https://new-draft.invalid/v1'");
        int committed=commitCalls;dropReply=false;
        await Eval("document.getElementById('settings-form').requestSubmit()");
        await Until("!document.getElementById('settings-form').inert && document.querySelector('#settings-form [type=submit]').textContent==='保存设置'");
        Check(commitCalls==committed,"Confirming a lost reply uses the same operation without a second disk commit");
        await Assert("!document.getElementById('settings').hidden && document.getElementById('baseUrl').value==='https://new-draft.invalid/v1'","Confirmation retains newer unsaved fields instead of closing or replacing them");
        await Eval("document.getElementById('settings-form').requestSubmit()");await Until("document.getElementById('settings').hidden");
        Check(Json.Str(auditSettings,"baseUrl")=="https://new-draft.invalid/v1" && commitCalls==committed+1,"A subsequent explicit save commits only the newer draft");
        // Here the original reply arrives after the eight-second deadline.
        await OpenCloud();saveDelay=9000;
        await Eval("document.getElementById('baseUrl').value='https://late.invalid/v1';document.getElementById('settings-form').requestSubmit()");
        await Until("!document.getElementById('settings-form').inert && document.getElementById('error').textContent.includes('不代表保存失败')");
        await Eval("document.getElementById('baseUrl').value='https://preserved.invalid/v1'");
        await Until("document.querySelector('#settings-form [type=submit]').textContent==='保存设置'");
        await Assert("!document.getElementById('settings').hidden && document.getElementById('baseUrl').value==='https://preserved.invalid/v1' && document.getElementById('error').hidden","Late success updates accepted baseline but never overwrites or closes the new draft");
        await Capture("late-receipt-preserves-draft");
        saveDelay=0;
        // A wholly silent host must also let the user leave settings.
        ignoreSave=true;
        await Eval("document.getElementById('settings-form').requestSubmit()");
        await Until("!document.getElementById('settings-form').inert && document.getElementById('error').textContent.includes('不代表保存失败')");
        await Eval("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))");
        await Until("document.getElementById('settings').hidden");
        await Assert("!document.getElementById('settings-form').inert","A host with no response does not lock Escape or settings after the bounded wait");
        Console.WriteLine("LIMITS: synthetic host bridge calls actual persistence helper; not production PS host, Windows Ctrl+V, another computer, provider connectivity or UPI.");
    }
    async Task OpenCloud(){
        await Eval("document.getElementById('settings-open').click()");ClientSize=new Size(760,760);
        await Until("!document.getElementById('settings').hidden && !!document.getElementById('settings-provider-cloud')");
        await Eval("document.getElementById('settings-tab-0').click();document.getElementById('settings-provider-cloud').click()");await Task.Delay(60);
    }
}
'''

def bridge(source):
    # This fixture deliberately exercises the real eight-second UI deadline.
    source = source.replace('for(int i=0;i<250;i++)', 'for(int i=0;i<750;i++)')
    source = source.replace('int propertiesRequests;', '''int propertiesRequests;
    System.Collections.Generic.Dictionary<string,object> auditSettings;
    string auditKey="",profile;
    bool failSave,lastChanged,dropReply,ignoreSave;int saveDelay,saveCalls,commitCalls;
    SettingsSaveReceipts receipts=new SettingsSaveReceipts();
''')
    marker='        web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=true,value=value}));'
    assert source.count(marker)==1
    return source.replace(marker, '''
        if(command=="init")value=new{settings=auditSettings,apiKey=auditKey,models=ModelCatalog.Presets,panel=new{pinned=true},references=new object[0]};
        if(command=="settings"){
          saveCalls++;if(ignoreSave)return;if(saveDelay>0)await Task.Delay(saveDelay);
          var data=(System.Collections.Generic.Dictionary<string,object>)msg["data"];
          try{
            receipts.Run(Json.Str(data,"operationId"),()=>{
            commitCalls++;if(failSave)throw new IOException("Synthetic save failure");
            var next=(System.Collections.Generic.Dictionary<string,object>)data["settings"];
            lastChanged=Json.Bool(data,"apiKeyChanged");
            ApiSettingsPersistence.Validate(auditSettings,next,lastChanged);
            auditKey=ApiSettingsPersistence.Save(profile,auditSettings,next,auditKey,Json.Str(data,"apiKey"),lastChanged,text=>File.WriteAllText(Path.Combine(profile,"settings.json"),text));
            auditSettings=Json.Object(File.ReadAllText(Path.Combine(profile,"settings.json")));
            });value=true;
          }catch(Exception error){web.CoreWebView2.PostWebMessageAsJson(Json.Encode(new{id=Json.Str(msg,"id"),ok=false,error=error.Message,settingsOperationId=Json.Str(data,"operationId")}));return;}
          if(dropReply)return;
        }
''' + marker.replace('value=value}', 'value=value,settingsOperationId=command=="settings"?Json.Str((System.Collections.Generic.Dictionary<string,object>)msg["data"],"operationId"):""}'))

if __name__=='__main__':
    sys.stdout.reconfigure(errors='replace')
    OUT.mkdir(parents=True,exist_ok=True);APP.mkdir(parents=True,exist_ok=True)
    shutil.copytree(ROOT/'web',APP/'web',dirs_exist_ok=True)
    for name in ('interface.css','interface.js','channel-picker.css','channel-picker.js','taskbar.css'):
        shutil.copy2(ROOT/'design/ios27'/name,APP/'web'/name)
    for name in ('index.html','chat.html'):
        page=APP/'web'/name;html=page.read_text('utf-8-sig')
        html=html.replace('<head>','<head><meta name="ai-fill-release" content="api-repair-review">',1)
        html=html.replace('</head>','<link rel="stylesheet" href="interface.css"><link rel="stylesheet" href="channel-picker.css"></head>',1)
        if name=='index.html':html=html.replace('</head>','<link rel="stylesheet" href="taskbar.css"></head>',1)
        else:html=html.replace('<link rel="stylesheet" href="creation.css">','').replace('</head>','<link rel="stylesheet" href="creation.css"></head>',1)
        html=html.replace('</body>','<script src="interface.js"></script><script src="channel-picker.js"></script></body>',1).replace('<script src="canvas-glass.js"></script>','')
        page.write_text(html,'utf-8')
    # Test assembly contains all current host source, but its Main only exercises
    # virtual settings. Never launches production Main.
    shutil.copy2(OUT/'ApiSettingsPersistenceTests.exe',APP/'PSAIFill.exe')
    runner=OUT/'api-settings-repair-runner';runner.mkdir(parents=True,exist_ok=True)
    shutil.copy2(OUT/'ApiSettingsPersistenceTests.exe',runner/'ApiSettingsPersistenceTests.exe')
    fixture.OUT=OUT
    source=(ROOT/'tests/InterfaceVisualTests.cs').read_text('utf-8-sig')
    start=source.index('    async Task Run(){')
    setup=source[source.index('        Directory.CreateDirectory(',start):source.index('        ClientSize=new Size(620,264);await Navigate("index.html");',start)]
    message=source[source.index('    async void Message('):source.index('    // Historical checks retained')]
    fixture.AUDIT=setup+BODY.rsplit('\n}',1)[0]+'\n'+message+'\n}\n'
    evidence=fixture.run('api-settings-repair',APP,bridge)
    manifest={str(p.relative_to(APP)):hashlib.sha256(p.read_bytes()).hexdigest() for p in (APP/'web').rglob('*') if p.is_file()}
    (OUT/'ui-provenance.json').write_text(json.dumps({'assets':manifest,'evidence':str(evidence),'productionMainExecuted':False,'limits':'Private desktop, virtual profile; no PS, real Key, clipboard or provider requests.'},indent=2),'utf-8')
