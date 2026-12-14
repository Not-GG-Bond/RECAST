"""Review the 0.3.97 CSS-only prompt patch on an unswitched private desktop."""
from pathlib import Path
import hashlib
import json
import subprocess

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results/0397-input-corners'

AUDIT = r'''
        await Navigate("index.html");
        await Until("document.querySelector('.composer-editor') && !document.getElementById('generate').disabled");
        await Eval("document.getElementById('prompt').value='增加鸡蛋，保持原有光线与画面。';");
        ClientSize=new Size(1600,200);await Task.Delay(120);
        string expected=root.Contains("0397-input-corners")?"14px":"999px";
        foreach(string mode in new[]{"direct","codex"}){
          await Eval("document.getElementById('promptMode').value='"+mode+"';document.getElementById('promptMode').dispatchEvent(new Event('change',{bubbles:true}));");
          foreach(string selectedTheme in new[]{"dark","light"}){
            await Eval("document.documentElement.dataset.theme='"+selectedTheme+"';document.activeElement.blur();");
            await Assert("getComputedStyle(document.querySelector('.composer-editor')).borderRadius==='"+expected+"'",mode+" "+selectedTheme+" default corners");
            await Capture(mode+"-"+selectedTheme+"-default");
            await Eval("document.getElementById('prompt').focus();");
            await Assert("document.querySelector('.composer-editor').matches(':focus-within') && getComputedStyle(document.querySelector('.composer-editor')).borderRadius==='"+expected+"'",mode+" "+selectedTheme+" focused corners");
            await Capture(mode+"-"+selectedTheme+"-focused");
            await Eval("document.activeElement.blur();");
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent","{\"type\":\"mouseMoved\",\"x\":200,\"y\":95}");
            await Assert("document.querySelector('.composer-editor').matches(':hover') && getComputedStyle(document.querySelector('.composer-editor')).borderRadius==='"+expected+"'",mode+" "+selectedTheme+" hover corners");
            web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"后台生成\",\"stage\":\"generate\",\"busy\":true,\"pending\":0}");await Until("!document.getElementById('cancel').hidden");
            await Assert("getComputedStyle(document.querySelector('.composer-editor')).borderRadius==='"+expected+"'",mode+" "+selectedTheme+" disabled/busy corners");
            web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"就绪\",\"busy\":false,\"pending\":0}");await Until("document.getElementById('cancel').hidden");
          }
        }
        await Eval("document.documentElement.dataset.theme='dark';document.getElementById('promptMode').value='direct';document.getElementById('promptMode').dispatchEvent(new Event('change',{bubbles:true}));document.activeElement.blur();");
        await Task.Delay(250);
        File.WriteAllText(Path.Combine(root,"test-results","ios-preview","computed-styles.json"),await Eval(@"JSON.stringify(Object.fromEntries(['.taskbar','.composer-editor','#prompt','#generate','#cancel','#resting-prompt'].map(s=>{const e=document.querySelector(s);if(!e)return[s,null];const c=getComputedStyle(e);return[s,{rect:e.getBoundingClientRect().toJSON(),styles:Object.fromEntries(Array.from(c).map(k=>[k,c.getPropertyValue(k)]))}]})))"));
        ClientSize=new Size(500,40);web.CoreWebView2.PostWebMessageAsJson("{\"taskbarResting\":true}");
        await Until("window.aiFillResting.active()");
        await Assert("getComputedStyle(document.querySelector('.rest-prompt')).borderRadius==='999px'","Compact capsule remains unchanged");
        await Capture("compact");
        ClientSize=new Size(1600,200);web.CoreWebView2.PostWebMessageAsJson("{\"taskbarResting\":false}");
        await Until("!window.aiFillResting.active()");
        await Assert("getComputedStyle(document.querySelector('.composer-editor')).borderRadius==='"+expected+"' && document.getElementById('prompt').value==='增加鸡蛋，保持原有光线与画面。'","Restore retains corners and original draft");
        await Assert("uiErrors.length===0","No page errors");
    }
}
'''


def run(label, app, transform=None):
    runner = OUT / (label + '-runner')
    runner.mkdir(parents=True, exist_ok=True)
    fixture = (ROOT / 'tests/InterfaceVisualTests.cs').read_text('utf-8-sig')
    start = fixture.index('    async Task Run(){')
    setup_end = fixture.index('\n', start)
    fixture = fixture[:setup_end] + '\n' + AUDIT
    fixture = fixture.replace(
        'Application.EnableVisualStyles();Application.Run(new InterfaceVisualTests(args[0]));',
        'using(var log=new StreamWriter(args[2],false,new System.Text.UTF8Encoding(false))){log.AutoFlush=true;Console.SetOut(log);Application.EnableVisualStyles();Application.Run(new InterfaceVisualTests(args[0]));}')
    if transform:
        fixture = transform(fixture)
    source = runner / 'PromptCornerTests.cs'
    source.write_text(fixture, encoding='utf-8-sig')
    launcher = (ROOT / 'tests/run_reference_mentions_tests.py').read_text('utf-8')
    launcher = launcher.replace("OUT = ROOT / 'test-results' / ('reference-mentions-' + uuid.uuid4().hex[:8])", 'OUT = Path(' + repr(str(runner)) + ')')
    launcher = launcher.replace("ROOT/'dist/AI-Fill/PSAIFill.exe'", 'Path(' + repr(str(app / 'PSAIFill.exe')) + ')')
    launcher = launcher.replace("sources = [ROOT/'tests/ReferenceMentionPopupTests.cs']", 'sources = [Path(' + repr(str(source)) + ')]')
    launcher = launcher.replace('[str(EXE), str(ROOT), str(OUT), str(log)]', '[str(EXE), ' + repr(str(app)) + ', str(OUT), str(log)]')
    launcher = launcher.replace('85000', '55000')
    launcher_path = ROOT / 'tests' / ('_prompt_corner_' + label + '_launcher.py')
    launcher_path.write_text(launcher, encoding='utf-8')
    try:
        result = subprocess.run(['python', '-X', 'utf8', str(launcher_path)], capture_output=True, timeout=60)
        (OUT / (label + '.log')).write_bytes(result.stdout + result.stderr)
        print(result.stdout.decode('utf-8', errors='replace'), end='')
        print(result.stderr.decode('utf-8', errors='replace'), end='')
        result.check_returncode()
    finally:
        launcher_path.unlink(missing_ok=True)
    return app / 'test-results/ios-preview'


if __name__ == '__main__':
    baseline = run('baseline', ROOT / 'build/rollback-0.3.97/app')
    patched = run('patched', ROOT / 'build/0397-input-corners/app')
    a = json.loads(json.loads((baseline/'computed-styles.json').read_text()))
    b = json.loads(json.loads((patched/'computed-styles.json').read_text()))
    diffs = []
    for selector in a:
        if a[selector] is None or b[selector] is None:
            assert a[selector] == b[selector], selector + ' presence changed'
            continue
        assert a[selector]['rect'] == b[selector]['rect'], selector + ' geometry changed'
        for key in a[selector]['styles']:
            if a[selector]['styles'][key] != b[selector]['styles'][key]:
                diffs.append([selector,key,a[selector]['styles'][key],b[selector]['styles'][key]])
    assert diffs and all(s=='.composer-editor' and k.startswith('border-') and k.endswith('-radius') for s,k,_,_ in diffs), diffs
    (OUT/'computed-diff.json').write_text(json.dumps(diffs,indent=2),encoding='utf-8')
    print('PASS: Only the four editor corner radii differ; other measured styles and geometry unchanged.')
