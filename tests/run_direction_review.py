"""Direction-only review on an unswitched private desktop. No live host or API."""
from pathlib import Path
import json
import sys
sys.path.insert(0,str(Path(__file__).resolve().parent))
import run_prompt_corner_review as fixture

ROOT=Path(__file__).resolve().parents[1]
APP=ROOT/'build/direction-r1/app'
fixture.OUT=ROOT/'test-results/direction-r1'
fixture.AUDIT=r'''
        ClientSize=new Size(680,820);await Navigate("index.html");await Until("!!window.directionReview");
        await Assert("uiErrors.length===0 && document.images.length>0 && Array.from(document.images).every(i=>i.complete && i.naturalWidth>0)","Preview and all local image assets load without errors");
        await Capture("taskbar-light");
        await Eval("document.documentElement.dataset.theme='dark'");await Capture("taskbar-dark");
        await Mouse("#model-trigger",true);await Task.Delay(190);
        await Assert("directionReview.menuOpen && document.querySelectorAll('.model-group').length===4 && document.querySelectorAll('.model-row').length===reviewCatalogue.length && [...document.querySelectorAll('.model-row')].every(r=>reviewCatalogue.some(m=>m.id===r.dataset.id&&m.channel===r.dataset.channel))","Sanitized catalogue has four channel groups and one row per current snapshot model; routes stay distinct");
        await Assert("(()=>{const m=document.getElementById('model-menu').getBoundingClientRect(),b=document.getElementById('taskbar').getBoundingClientRect();return m.height<=420 && m.bottom<b.top && m.left>=0 && m.right<=innerWidth})()","Compact grouped menu fits above taskbar and leaves prompt visible at 680x820");
        await Capture("model-expanded-dark");
        await Eval("document.documentElement.dataset.theme='light'");await Capture("model-expanded-light");
        await Eval("document.getElementById('model-search').value='Nano Banana 2';document.getElementById('model-search').dispatchEvent(new Event('input'))");
        await Assert("document.querySelectorAll('.model-group').length===1 && document.querySelector('.model-group').dataset.channel==='flowith'","Search preserves structured channel identity rather than merging model names");
        await Mouse(".model-row",true);await Task.Delay(230);
        await Assert("directionReview.selected.channel==='flowith' && document.getElementById('channel-label').textContent==='Flowith' && !directionReview.menuOpen","Actual isolated pointer selects Flowith and closes menu after mock route acknowledgement");
        await Capture("model-selected-flowith");
        await Eval("directionReview.failNext=true;directionReview.setMenu(true);document.querySelector('[data-channel=api] .model-row').click()");await Task.Delay(230);
        await Assert("directionReview.selected.channel==='flowith' && !document.getElementById('model-trigger').disabled","Simulated failed switching keeps committed channel and releases controls");
        ClientSize=new Size(460,820);await Eval("document.getElementById('toast').hidden=true;directionReview.setMenu(true)");await Task.Delay(190);
        await Assert("(()=>{const r=document.querySelector('.model-row[aria-selected=true]').getBoundingClientRect(),v=document.querySelector('.model-row[aria-selected=true]').closest('.group-items').getBoundingClientRect(),m=document.getElementById('model-menu').getBoundingClientRect();return r.top>=v.top&&r.bottom<=v.bottom&&m.right<=innerWidth&&Array.from(document.querySelectorAll('.group-heading')).every(h=>{const b=h.getBoundingClientRect();return b.top>=m.top&&b.bottom<=m.bottom})})()","Narrow open menu shows current selected item and all four group headings at once");
        await Capture("model-narrow");await Eval("directionReview.setMenu(false)");await Task.Delay(140);
        await Eval(@"window.reversal={done:false};(async()=>{const wait=t=>new Promise(r=>setTimeout(r,t));directionReview.setMenu(true);await wait(45);const a=document.getElementById('model-menu');const before=Number(getComputedStyle(a).opacity);directionReview.setMenu(false);const after=Number(getComputedStyle(a).opacity);await wait(35);directionReview.setMenu(true);await wait(190);reversal={done:true,before,after,open:directionReview.menuOpen,animations:a.getAnimations().length};})()");await Until("reversal.done");
        await Assert("Math.abs(reversal.before-reversal.after)<.08 && reversal.open && reversal.animations===0","Mid-animation reverse starts from current opacity and finishes with no queued animation");
        await Eval("directionReview.setMenu(false)");await Task.Delay(150);
        ClientSize=new Size(680,820);
        await Eval("directionReview.setCompact(true)");await Task.Delay(200);await Capture("taskbar-compact");
        await Eval("document.getElementById('prompt').focus()");await Task.Delay(210);
        await Assert("!directionReview.compact && document.getElementById('prompt').value.includes('窗边')","Focusing compact input restores full bar without replacing or clearing draft");
        await Eval("directionReview.setBusy(true)");await Capture("taskbar-stop");
        await Assert("document.getElementById('generate').textContent==='停止' && document.getElementById('model-trigger').disabled","Busy state retains layout and visible stop, with model switching locked");
        await Eval("document.getElementById('generate').click()");await Assert("!directionReview.busy && !document.getElementById('model-trigger').disabled","Stop simulation releases controls without any submission");
        ClientSize=new Size(860,760);await Eval("directionReview.show('settings')");await Capture("settings-overview");
        await Assert("(()=>{const rows=Array.from(document.querySelectorAll('.setting-row')).map(e=>e.getBoundingClientRect()),v=document.querySelector('.settings-content').getBoundingClientRect();return rows.length===4&&rows.every(r=>r.top>=v.top&&r.bottom<=v.bottom)})()","Settings overview exposes all four channels without stacked explanatory cards");
        await Eval("directionReview.settingsDetail('flowith')");await Capture("settings-detail");
        await Mouse("#settings-back",true);await Assert("document.querySelectorAll('.setting-row').length===4","Detail returns to connection overview");
        await Eval("document.querySelector('[data-setting=save]').click()");await Capture("settings-save");
        ClientSize=new Size(1080,800);await Eval("directionReview.show('chat')");await Capture("chat-light");
        await Eval("document.documentElement.dataset.theme='dark'");await Capture("chat-dark");
        await Eval("document.getElementById('chat-input').value='这段输入应保留';document.getElementById('des-toggle').click();document.getElementById('des-close').click()");await Assert("document.getElementById('chat-input').value==='这段输入应保留'","Canvas container roundtrip preserves chat input; no real DES page is loaded");
        await Mouse("#reasoning",true);await Task.Delay(180);await Capture("chat-reasoning");
        await Eval("document.getElementById('reasoning-menu').hidden=true;document.documentElement.dataset.theme='light';directionReview.show('properties')");ClientSize=new Size(420,760);await Capture("properties");
        await Mouse(".variants button:nth-child(3)",true);await Assert("document.getElementById('variant-label').textContent==='方案 3 / 4'","2x2 property candidates use consistent selected state");
        await Mouse("#preview-full",true);await Capture("image-preview");await Mouse("#lightbox-close",true);
        await Assert("document.activeElement.id==='preview-full'","Image preview close restores its originating control focus");
        await Assert("directionReview.networkSubmissions===0 && uiErrors.length===0","Review never submits generation or chat and has no page errors");
        await Eval("window.directionEvidence={scope:'Isolated WebView2; simulated selection ACK; no Photoshop/DES foreground or generation',metrics:directionReview.metrics,longTasks:directionReview.longTasks,viewport:[innerWidth,innerHeight]}");
        File.WriteAllText(Path.Combine(root,"test-results","ios-preview","interaction-timings.json"),await Eval("JSON.stringify(directionEvidence)"));
    }
}
'''
if __name__=='__main__':
    fixture.run('direction',APP)
    p=APP/'test-results/ios-preview/interaction-timings.json'
    if p.exists():
        data=json.loads(json.loads(p.read_text('utf-8-sig')))
        p.write_text(json.dumps(data,ensure_ascii=False,indent=2),'utf-8')
        print('Measured animation completion (ms):',[(m['operation'],round(m['completeMs'],1)) for m in data['metrics'] if 'completeMs'in m])
