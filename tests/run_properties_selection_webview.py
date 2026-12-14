"""Only the two selection-transition regressions, using the original WebView page.

Reuses the native-properties test component and existing unswitched desktop
launcher. Dispatch is synthetic: no Photoshop, network, real profile or input.
"""
from pathlib import Path
import hashlib, json, shutil, subprocess, uuid

ROOT=Path(__file__).resolve().parents[1]
OUT=Path('D:/AI-Fill-build-cache/properties-selection-0185')/('webview-'+uuid.uuid4().hex[:8])
APP=OUT/'app';APP.mkdir(parents=True)
shutil.copytree(ROOT/'uxp',APP/'uxp')
original=(ROOT/'tests/NativePropertiesCandidate.cs').read_text('utf-8-sig')
source=original[:original.index('    static async Task Run() {')]
source=source.replace('if(path=="/v1/select") {','if(path=="/v1/select") {\n            await Task.Delay(180);')
source+=r'''
    static async Task Click(string id) {
        string position=await Eval("(()=>{const r=document.getElementById('"+id+"').getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()");
        var point=Json.Object(position);
        foreach(string type in new[]{"mousePressed","mouseReleased"})
            await window.CandidateWebView.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",Json.Encode(new{type=type,x=point["x"],y=point["y"],button="left",clickCount=1}));
    }
    static async Task Run() {
        total=2;
        await Until("!document.getElementById('properties').hidden && document.getElementById('count').textContent==='1/2'");
        await Eval("window.hiddenChanges=[];window.trusted=[];window.frames=[];new MutationObserver(records=>hiddenChanges.push(...records.map(r=>({old:r.oldValue,now:document.getElementById('properties').hidden})))).observe(document.getElementById('properties'),{attributes:true,attributeOldValue:true,attributeFilter:['hidden']});document.getElementById('variant-list').addEventListener('click',e=>trusted.push(e.isTrusted));const original=controller.render;controller.render=v=>{original(v);frames.push({matched:v.matched,selecting:!!v.selecting,hidden:document.getElementById('properties').hidden,disabled:document.getElementById('variant-2').getAttribute('aria-disabled')})};true");
        await Click("variant-2");
        await Until("controller.selecting");
        await Assert("!document.getElementById('properties').hidden && document.getElementById('variant-2').getAttribute('aria-disabled')==='true'","Actual page keeps preview and disables cards during comp change");
        await Until("!controller.selecting && document.getElementById('count').textContent==='2/2'");
        await Assert("hiddenChanges.length===0 && frames.every(v=>!v.hidden) && document.getElementById('variant-2').getAttribute('aria-pressed')==='true' && document.getElementById('variant-2').getAttribute('aria-disabled')==='false'","Comp change finishes selected without clearing original page");
        await Capture("after-change");
        await Click("variant-2");
        await Until("controller.selecting");
        await Until("!controller.selecting && document.getElementById('variant-2').getAttribute('aria-disabled')==='false'");
        await Assert("!document.getElementById('properties').hidden && document.getElementById('variant-2').getAttribute('aria-pressed')==='true' && !document.getElementById('status').textContent.includes('正在切换')","Repeated selected-comp click releases visible busy and disabled state");
        await Assert("trusted.length===2 && trusted.every(Boolean)","Both inputs use trusted pointer events on actual card DOM");
        await Assert("hiddenChanges.length===0 && frames.filter(v=>v.selecting).length===2","Neither actual selection transition hides preview; both render selecting state");
        Check(writes==2,"Only two intended dispatcher selections, no retries");
        await Capture("after-repeat");
        File.WriteAllText(Path.Combine(output,"page-evidence.json"),await Eval("({trusted,frames,hiddenChanges,count:document.getElementById('count').textContent,status:document.getElementById('status').textContent,selected:document.getElementById('variant-2').getAttribute('aria-pressed'),disabled:document.getElementById('variant-2').getAttribute('aria-disabled'),hidden:document.getElementById('properties').hidden})"));
        Console.WriteLine("LIMIT: original page and native transport, synthetic dispatcher; no Photoshop acceptance");
    }
}
'''
helper=OUT/'SelectionTransition.cs';helper.write_text(source,'utf-8-sig')
api=(ROOT/'host/ApiClient.cs').read_text('utf-8-sig')
shared=OUT/'CandidateShared.cs';shared.write_text(api[:api.index('public sealed class ApiClient')]+'}\n','utf-8-sig')
sources=[ROOT/'host'/n for n in ('NativePropertiesWindow.cs','NativePropertiesTransport.cs','NativePropertiesConnection.cs','WebViewRuntime.cs','PropertiesBridge.cs','BuildInfo.cs')]+[shared,helper]
deps=ROOT/'.deps/webview2'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll']+[str(deps/'lib/net462'/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
exe=APP/'NativePropertiesCandidate.exe'
r=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/target:winexe','/platform:x64','/out:'+str(exe),*['/r:'+v for v in refs],*map(str,sources)],capture_output=True)
(OUT/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll'):shutil.copy2(deps/'lib/net462'/n,APP/n)
shutil.copy2(deps/'build/native/x64/WebView2Loader.dll',APP/'WebView2Loader.dll')
launcher=(ROOT/'tests/run_reference_mentions_tests.py').read_text('utf8')
start=launcher.index('CSC = Path(');end=launcher.index("user = ctypes.WinDLL")
launcher=launcher[:start]+f'EXE=Path({str(exe)!r})\n'+launcher[end:]
launcher=launcher.replace("OUT = ROOT / 'test-results' / ('reference-mentions-' + uuid.uuid4().hex[:8])",f'OUT=Path({str(OUT)!r})')
launcher=launcher.replace('[str(EXE), str(ROOT), str(OUT), str(log)]',f'[str(EXE), {str(APP)!r}, str(OUT), "--test"]')
# Keep the launcher's __file__-relative project lookup intact.
path=ROOT/'tests/_selection_transition_private_launcher.py';path.write_text(launcher,'utf8')
try:
    r=subprocess.run(['python','-X','utf8',str(path)],capture_output=True,timeout=95)
    (OUT/'launcher.log').write_bytes(r.stdout+r.stderr)
    print(r.stdout.decode('utf-8',errors='replace'));print(r.stderr.decode('utf-8',errors='replace'))
    r.check_returncode()
finally:path.unlink(missing_ok=True)
files=[ROOT/'tests/run_properties_selection_webview.py',ROOT/'tests/NativePropertiesCandidate.cs',*sources,*[ROOT/'uxp'/n for n in ('native.html','native-platform.js','controller.js','panel.js')]]
(OUT/'inputs.json').write_text(json.dumps({str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in files},indent=2),'utf8')
print('Artifacts:',OUT)
