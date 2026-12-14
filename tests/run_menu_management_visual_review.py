"""Targeted packaged menu-symbol and reference-manager pseudo-element review.

Uses the existing isolated WebView on an unswitched desktop. No system input,
clipboard, live provider, Photoshop, or user data operations.
"""
from pathlib import Path
import sys
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'test-results/acceptance-20261201-163926'))
import followup_catalogue as c
f=c.fixture
f.OUT=ROOT/'test-results/interactions-119'
f.OUT.mkdir(exist_ok=True)
f.AUDIT=r'''
        ClientSize=new Size(414,216);await Navigate("index.html");
        await Until("window.aiFillReferenceManager && !document.getElementById('generation-mode-toggle').disabled");
        await Assert("document.querySelector('meta[name=ai-fill-release]').content==='0.3.119'","Loads the final 119 release entry");
        await Eval(@"(async()=>{const d=new DataTransfer();for(let i=0;i<2;i++){const c=document.createElement('canvas');c.width=80;c.height=60;const g=c.getContext('2d');g.fillStyle=i?'#9b8977':'#85939b';g.fillRect(0,0,80,60);d.items.add(new File([await new Promise(r=>c.toBlob(r))],'reference-'+i+'.png',{type:'image/png'}));}document.dispatchEvent(new DragEvent('drop',{dataTransfer:d,bubbles:true,cancelable:true}));})()");
        await Until("document.querySelectorAll('.reference-card').length===2");
        await Eval("document.getElementById('prompt').value='保持图1和图2';window.originalReferences=document.getElementById('reference-list');window.inlineBefore=getComputedStyle(document.querySelector('.reference-mention'),'::before').content");
        foreach(var size in new[]{new Size(414,216),new Size(460,170)}){
          ClientSize=size;await Task.Delay(80);
          foreach(string themeName in new[]{"light","dark"}){
            await Eval("document.documentElement.dataset.theme='"+themeName+"'");
            await Mouse("#generation-mode-toggle",true);
            await Assert("[...document.querySelectorAll('#generation-mode-menu [data-mode]')].every(e=>e.classList.contains('symbol-label')&&e.style.getPropertyValue('--symbol').includes('image/svg+xml')&&getComputedStyle(e,'::before').width==='21px') && document.querySelector('#generation-mode-menu [data-mode=direct]').dataset.symbol==='image' && document.querySelector('#generation-mode-menu [data-mode=codex]').dataset.symbol==='spark'","Menu uses the existing image/spark SVG artwork and shared optical size");
            await Assert("!/[◌✦]/.test(document.getElementById('generation-mode-menu').textContent)","No Unicode loading-like or alternate star symbol remains");
            await Capture("mode-symbols-"+themeName+"-"+size.Height);
            await Key("Escape","Escape",27);
            await Mouse("#reference-add",true);
            await Assert("[...document.querySelectorAll('#reference-manager .reference-mention')].every(e=>e.textContent==='@'&&getComputedStyle(e,'::before').content==='none'&&getComputedStyle(e,'::before').display==='none'&&getComputedStyle(e,'::before').boxShadow==='none')","Each manager row has one reference button, with the legacy badge removed only here");
            await Assert("(()=>{const r=document.getElementById('reference-manager').getBoundingClientRect();return r.top>=0&&r.left>=0&&r.bottom<=innerHeight&&r.right<=innerWidth})()","Manager still fits the normal and minimum taskbar height");
            await Capture("reference-manager-single-at-"+themeName+"-"+size.Height);
            await Key("Escape","Escape",27);
            await Assert("document.getElementById('reference-list')===originalReferences && !document.getElementById('reference-manager').contains(originalReferences) && getComputedStyle(document.querySelector('.reference-mention'),'::before').content===inlineBefore && document.getElementById('prompt').value==='保持图1和图2'","Inline badge, original nodes, draft and keyboard return remain intact");
          }
        }
        await Assert("uiErrors.length===0","No script errors from the two scoped visual fixes");
        Check(skillRequest==null,"No generated-image submission");
        Console.WriteLine("SCOPE: exact release ZIP resources, isolated WebView2 on an unswitched private desktop; no Photoshop runtime acceptance.");
    }
''' + c.packaged.window_drag.GESTURE
if __name__=='__main__':
    f.run('menu-management-visual',Path(sys.argv[1]).resolve(),c.bridge)
