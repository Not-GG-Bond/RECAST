"""Free-mode preview contract only. Private desktop, mock precheck, no live API."""
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parent))
import run_prompt_corner_review as fixture

ROOT=Path(__file__).resolve().parents[1]
APP=ROOT/'build/direction-r1/app'
fixture.OUT=ROOT/'test-results/direction-r1/free-mode'
fixture.AUDIT=r'''
        ClientSize=new Size(680,820);await Navigate("index.html");await Until("!!window.directionReview");
        await Assert("document.getElementById('free-toggle').hidden && document.getElementById('free-status').textContent==='免费 · 待确认'", "DES API unknown price is not proof of free mode; no ineffective switch");await Capture("free-api-unknown");
        await Eval("window.freeGeometry=document.getElementById('free-slot').getBoundingClientRect().toJSON();window.freeDraft=document.getElementById('prompt').value;directionReview.choose(reviewCatalogue.find(m=>m.channel==='flowith'&&m.id==='gemini-3.1-flash-image'))");await Until("directionReview.selected.channel==='flowith' && !document.getElementById('model-trigger').disabled");
        await Assert("!document.getElementById('free-toggle').hidden && !directionReview.freeMode.enabled", "Verified independent Flowith Nano Banana 2 route exposes an initially off switch");await Capture("free-off");
        await Eval("document.getElementById('free-toggle').click();document.getElementById('free-toggle').click()");
        await Assert("directionReview.freeMode.checking && document.getElementById('model-trigger').disabled && document.getElementById('generate').disabled", "Pending mock precheck prevents double toggles, model changes and generation");await Until("!directionReview.freeMode.checking");
        await Assert("directionReview.freeMode.enabled && document.getElementById('free-toggle').getAttribute('aria-checked')==='true' && document.getElementById('free-label').textContent==='免费 · 已开启'", "Click commits free mode only after mock precheck and updates accessible state");await Capture("free-on");
        await Assert("(()=>{const r=document.getElementById('free-slot').getBoundingClientRect();return r.x===freeGeometry.x&&r.y===freeGeometry.y&&r.width===freeGeometry.width&&r.height===freeGeometry.height})()", "Supported, unsupported, on and off use the same reserved geometry");
        await Eval("document.getElementById('generate').click()");await Until("directionReview.busy");
        await Assert("directionReview.lastRequest.channel==='flowith' && directionReview.lastRequest.model==='gemini-3.1-flash-image' && directionReview.lastRequest.freeMode==='unlimited' && directionReview.lastRequest.freeRoute==='flowith-independent-unlimited' && directionReview.lastRequest.allowCredits===false && !directionReview.lastRequest.submitted", "Mock task carries exact route/model/free mode; no paid authorization or submission");
        await Assert("document.getElementById('free-toggle').disabled", "Busy state locks free-mode changes");await Eval("document.getElementById('generate').click()");
        await Eval("directionReview.failFreeNext=true;document.getElementById('generate').click()");await Until("!directionReview.freeMode.checking");
        await Assert("!directionReview.busy && document.getElementById('task-status').textContent==='免费预检失败' && !directionReview.lastRequest.submitted && directionReview.selected.channel==='flowith'", "Failed send precheck stops locally without paid fallback, rerouting or submission");await Capture("free-failed");
        await Eval("document.getElementById('free-toggle').click();document.getElementById('generate').click()");
        await Assert("!directionReview.freeMode.enabled && !directionReview.busy && directionReview.lastRequest.freeMode==='off' && directionReview.lastRequest.allowCredits===false && document.getElementById('task-status').textContent==='未授权积分提交'", "Turning off is real task state, but does not grant credit permission");
        await Eval("directionReview.failFreeNext=true;document.getElementById('free-toggle').click()");await Until("!directionReview.freeMode.checking");
        await Assert("!directionReview.freeMode.enabled && !document.getElementById('free-toggle').disabled && !document.getElementById('generate').disabled", "Failed enabling keeps mode off and restores controls");
        await Eval("directionReview.choose(reviewCatalogue.find(m=>m.channel==='flowith'&&m.freeMode.state==='unknown'))");await Until("!document.getElementById('model-trigger').disabled");
        await Assert("document.getElementById('free-toggle').hidden && document.getElementById('free-status').textContent==='免费 · 待确认' && !directionReview.freeMode.enabled", "Unknown entitlement on another model is not inherited or falsely enabled");await Capture("free-unknown");
        await Eval("directionReview.choose(reviewCatalogue.find(m=>m.channel==='flowith'&&m.id==='gemini-3.1-flash-image'))");await Until("!document.getElementById('model-trigger').disabled");
        await Eval("document.getElementById('free-toggle').click()");await Until("!directionReview.freeMode.checking");
        await Eval("directionReview.failNext=true;directionReview.choose(reviewCatalogue.find(m=>m.channel==='api'))");await Until("!document.getElementById('model-trigger').disabled");
        await Assert("directionReview.selected.channel==='flowith' && directionReview.freeMode.enabled", "Failed model switching preserves committed route and its free preference");
        ClientSize=new Size(460,820);await Eval("document.documentElement.dataset.theme='dark';document.getElementById('toast').hidden=true");await Capture("free-narrow-dark");
        await Assert("(()=>{const a=document.getElementById('free-slot').getBoundingClientRect(),b=document.getElementById('taskbar').getBoundingClientRect(),c=document.getElementById('resolution-label').getBoundingClientRect();return a.left>=b.left&&a.right<=c.left&&c.right<=b.right&&document.getElementById('prompt').value===freeDraft})()", "Narrow free control fits without overlapping resolution, moving toolbar or losing prompt");
        await Eval("directionReview.choose(reviewCatalogue.find(m=>m.channel==='flowith'&&m.freeMode.state==='unsupported'))");await Until("!document.getElementById('model-trigger').disabled");
        await Assert("document.getElementById('free-toggle').hidden && document.getElementById('free-status').textContent==='免费 · 不支持'", "Account without unlimited entitlement cannot enable free mode");
        foreach(string model in new[]{"gemini-3.1-flash-image","gpt-image-2","dola-seedream-5-0-flash-260915"}){
          await Eval("directionReview.choose(reviewCatalogue.find(m=>m.id==='"+model+"'&&m.channel==='flowith'))");await Until("!document.getElementById('model-trigger').disabled");
          await Assert("directionReview.freeMode.capability.state==='supported' && !document.getElementById('free-toggle').hidden", "Freshly prechecked candidate "+model+" has a supported route");
          await Eval("if(!directionReview.freeMode.enabled)document.getElementById('free-toggle').click()");await Until("!directionReview.freeMode.checking");
          await Eval("window.reviewContext={hasSource:false,hasSelection:false};document.getElementById('clear').click();document.getElementById('generate').click()");await Until("directionReview.busy");
          await Assert("directionReview.lastRequest.operation==='text-to-image' && directionReview.lastRequest.references===0 && directionReview.lastRequest.freeMode==='unlimited' && !directionReview.lastRequest.allowCredits && !directionReview.lastRequest.submitted", "No-source mock request preserves unlimited route and blocks payment for "+model);
          await Eval("document.getElementById('generate').click();window.reviewContext={hasSource:true,hasSelection:true};document.getElementById('generate').click()");await Until("directionReview.busy");
          await Assert("directionReview.lastRequest.operation==='edit' && !directionReview.lastRequest.submitted", "Selection editing remains the reference-generation plus plugin-composition route for "+model);
          await Eval("document.getElementById('generate').click();document.getElementById('outpaint').click()");await Until("directionReview.busy");
          await Assert("directionReview.lastRequest.operation==='outpaint' && directionReview.lastRequest.count===3 && !directionReview.lastRequest.submitted", "Smart outpaint carries three simulated results without a native-mask or free-PS claim for "+model);
          await Eval("document.getElementById('generate').click()");
        }
        await Assert("directionReview.networkSubmissions===0 && uiErrors.length===0", "No network generation, system clipboard or page errors");
    }
}
'''

if __name__=='__main__':
    fixture.run('free-mode',APP)
