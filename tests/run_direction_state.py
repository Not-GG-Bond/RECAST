"""Preview navigation regressions. Runs on a private, unswitched desktop."""
from pathlib import Path
import sys
sys.path.insert(0, str(Path(__file__).resolve().parent))
import run_prompt_corner_review as fixture

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / 'build/direction-r1/app'
fixture.OUT = ROOT / 'test-results/direction-r1/state'
fixture.AUDIT = r'''
        ClientSize=new Size(980,860);await Navigate("index.html");await Until("!!window.reviewSubpages");
        await Eval("window.stateChecks=[];window.record=(name,ok)=>stateChecks.push({name,ok:!!ok});reviewSubpages.open('settings-save');document.getElementById('save-results').click();document.getElementById('result-directory').value='D:\\\\Review';document.getElementById('result-directory').dispatchEvent(new Event('input',{bubbles:true}));reviewSubpages.open('settings-advanced');reviewSubpages.open('settings-save');record('settings survive category navigation',document.getElementById('save-results').getAttribute('aria-checked')==='false'&&document.getElementById('result-directory').value==='D:\\\\Review')");
        await Eval("reviewSubpages.open('settings-parameters');document.getElementById('extra-json').value='{unfinished';document.getElementById('extra-json').dispatchEvent(new Event('input',{bubbles:true}));reviewSubpages.open('settings-advanced');reviewSubpages.open('settings-parameters');record('unfinished parameter draft survives return',document.getElementById('extra-json').value==='{unfinished')");
        await Eval("record('parameter page highlights advanced category',document.querySelector('[data-setting=advanced]').getAttribute('aria-current')==='page');directionReview.show('chat');directionReview.show('settings');reviewSubpages.settings('save');record('settings survive top-level view changes',document.getElementById('save-results').getAttribute('aria-checked')==='false'&&document.getElementById('result-directory').value==='D:\\\\Review');reviewSubpages.open('settings-free-capabilities');record('free matrix lists every catalogue model separately',document.querySelectorAll('[data-free-model]').length===reviewCatalogue.length)");
        await Eval("document.getElementById('save-settings').click();record('invalid parameter draft blocks successful save',document.getElementById('save-status').textContent.startsWith('未保存')&&document.querySelector('#json-feedback .error')&&document.getElementById('extra-json').value==='{unfinished');document.getElementById('extra-json').value='{}';document.getElementById('extra-json').dispatchEvent(new Event('input',{bubbles:true}));document.getElementById('save-settings').click();record('corrected parameters can be saved without losing other settings',document.getElementById('save-status').textContent.startsWith('已保存'))");
        await Eval("reviewSubpages.open('chat-attachments');document.getElementById('reference-sample-add').click();document.getElementById('chat-input').value='未发送的第一段';reviewSubpages.open('chat-skills');document.querySelector('[data-skill=stainless]').click();document.getElementById('new-chat').click();record('new conversation has separate composer',document.getElementById('chat-input').value===''&&reviewSubpages.references.chat===0&&reviewSubpages.activeSkill==='');document.getElementById('chat-input').value='第二个草稿';document.querySelector('[data-conversation=one]').click();record('first conversation restores draft references and skill',document.getElementById('chat-input').value==='未发送的第一段'&&reviewSubpages.references.chat===1&&reviewSubpages.activeSkill==='stainless');document.querySelector('[data-conversation^=new-]').click();record('second conversation restores its own draft',document.getElementById('chat-input').value==='第二个草稿'&&reviewSubpages.references.chat===0)");
        await Eval("reviewSubpages.open('settings-advanced')");await Task.Delay(40);
        await Eval("window.beforeMenuCount=document.querySelectorAll('.choice-menu').length;for(let i=0;i<20;i++){reviewSubpages.open('settings-detail-flowith');reviewSubpages.open('settings-advanced')}");await Task.Delay(80);
        await Eval("record('repeated navigation releases obsolete menus',document.querySelectorAll('.choice-menu').length===beforeMenuCount);reviewSubpages.open('settings-parameters');reviewSelect.open('protocol-setting');document.getElementById('protocol-setting').remove()");await Task.Delay(140);
        await Eval("record('removed dropdown closes detached popup',reviewLayers.depth===0)");
        await Eval("reviewSubpages.open('options-ratio');window.activeChoice=document.querySelector('#ratio-trigger').getAttribute('aria-activedescendant');record('focused combobox identifies active option',activeChoice&&document.getElementById(activeChoice)?.getAttribute('role')==='option');reviewLayers.closeAll(false);reviewSubpages.open('chat-reasoning');record('reasoning choices share one compact row',getComputedStyle(document.getElementById('efforts')).display==='grid')");
        await Capture("state-reasoning");
        await Eval("reviewSubpages.open('settings-flowith-model');record('long model names do not create horizontal menu scroll',reviewLayers.top.scrollWidth<=reviewLayers.top.clientWidth)");
        await Eval("reviewSubpages.open('image-preview')");
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyDown\",\"key\":\"Tab\",\"code\":\"Tab\",\"windowsVirtualKeyCode\":9}");
        await Eval("record('image preview keeps tab focus inside dialog',document.activeElement.id==='zoom-out');directionReview.show('taskbar');record('top navigation dismisses obsolete image dialog',document.getElementById('lightbox').hidden)");
        await Eval("reviewSubpages.open('options-ratio')");ClientSize=new Size(460,420);await Task.Delay(150);
        await Eval("record('resized parent and child menus fit the viewport',['options',reviewLayers.top.id].every(id=>{const r=document.getElementById(id).getBoundingClientRect();return r.left>=0&&r.top>=52&&r.right<=innerWidth&&r.bottom<=innerHeight}))");
        Console.WriteLine(await Eval("JSON.stringify(stateChecks)"));
        await Assert("stateChecks.every(x=>x.ok)", "All navigation, composer isolation, menu disposal and active-option regressions pass");
        await Assert("uiErrors.length===0 && directionReview.networkSubmissions===0 && reviewSubpages.hostCommands===0", "State audit has no script error, live submission or host command");
    }
}
'''

if __name__ == '__main__':
    fixture.run('state', APP)
