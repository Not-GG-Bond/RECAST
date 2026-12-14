"""Only R1 secondary surfaces; unswitched private WebView, no live host/API."""
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parent))
import run_prompt_corner_review as fixture
ROOT=Path(__file__).resolve().parents[1];APP=ROOT/'build/direction-r1/app'
fixture.OUT=ROOT/'test-results/direction-r1/subpages'
DROPDOWN_LAYOUT=r'''
        ClientSize=new Size(980,860);await Navigate("index.html");await Until("!!window.reviewSubpages && !!window.reviewSelect");
        await Eval("window.layoutEvidence=[];const model=reviewCatalogue.filter(m=>m.channel==='flowith').find(m=>m.id==='gemini-3.1-flash-image');directionReview.choose(model)");
        await Until("directionReview.selected.channel==='flowith' && document.getElementById('ratio').options.length>5");
        foreach(int width in new[]{980,460}){
          ClientSize=new Size(width,width==980?860:620);
          await Eval("document.documentElement.dataset.theme='light';directionReview.show('taskbar');document.getElementById('quantity').click()");
          await Until("!document.getElementById('options').hidden && !document.getElementById('options').inert");
          await Eval("document.getElementById('ratio-trigger').click()");await Task.Delay(180);
          await Eval(@"(()=>{const e=reviewLayers.top,a=document.getElementById('ratio-trigger'),r=e.getBoundingClientRect(),c=getComputedStyle(e);window.layoutEvidence.push({url:location.href,viewport:[innerWidth,innerHeight],menu:r.toJSON(),anchor:a.getBoundingClientRect().toJSON(),parent:document.getElementById('options').getBoundingClientRect().toJSON(),width:c.width,minWidth:c.minWidth,maxWidth:c.maxWidth,left:c.left,right:c.right,top:c.top,bottom:c.bottom,position:c.position,options:e.children.length})})()");
          await Capture("ratio-dropdown-"+width);
          Console.WriteLine(await Eval("JSON.stringify(layoutEvidence.at(-1))"));
          await Assert("(()=>{const e=layoutEvidence.at(-1),r=e.menu,a=e.anchor,v=e.viewport;return v[0]==="+width+" && r.width>=148 && r.width<=180 && r.height<=216 && r.left>=9 && r.right<=v[0]-9 && r.top>=57 && r.bottom<=v[1]-9 && Math.abs(r.left-Math.max(10,Math.min(a.left,v[0]-r.width-10)))<1 && Math.abs(r.bottom+6-a.top)<1 && e.options>5 && !document.getElementById('options').hidden})()", "Normal quantity button opens the compact populated ratio list above its anchor at "+width+"px");
          await Assert("(()=>{const e=reviewLayers.top;return e.scrollHeight>e.clientHeight && getComputedStyle(e).overflowY==='auto'})()", "Long ratio list scrolls inside its compact popup");
          if(width==980){
            await Eval("reviewLayers.top.style.removeProperty('--choice-width');reviewLayers.reposition()");
            await Assert("reviewLayers.top.offsetWidth===148", "Missing measured width falls back to 148px rather than the entire viewport");
            await Eval("reviewLayers.top.style.setProperty('--choice-width','960px');reviewLayers.reposition()");
            await Assert("reviewLayers.top.offsetWidth===180", "Ratio CSS caps even an oversized width request at 180px");
          }
          await Eval("reviewLayers.closeAll(false);document.getElementById('options').hidden=true");
        }
        File.WriteAllText(Path.Combine(root,"test-results","ios-preview","ratio-dropdown-layout.json"),await Eval("JSON.stringify(layoutEvidence)"));
'''
ALL_SUBPAGES=r'''
        ClientSize=new Size(980,860);await Navigate("index.html");await Until("!!window.reviewSubpages && !!window.reviewSelect");
        await Assert("uiErrors.length===0 && document.querySelectorAll('select:not([hidden])').length===0", "All preview selects use shared custom controls; page initialized without script errors");
        await Eval("window.coverageResults=[];window.initialPrompt=document.getElementById('prompt').value");
        foreach(string theme in new[]{"light","dark"}){
          await Eval("document.documentElement.dataset.theme='"+theme+"'");
          int length=Convert.ToInt32((await Eval("reviewSubpages.routes.length")).Trim('"'));
          for(int i=0;i<length;i++){
            string id=(await Eval("reviewSubpages.routes["+i+"][0]")).Trim('"');
            await Eval("reviewSubpages.open('"+id+"')");await Task.Delay(140);
            await Assert("uiErrors.length===0",theme+" "+id+" opens without errors");
            await Assert("document.querySelectorAll('select:not([hidden])').length===0",theme+" "+id+" contains no native dropdown leak");
            await Assert("(()=>{const e=reviewLayers.top;if(!e)return true;const r=e.getBoundingClientRect();return r.left>=0&&r.top>=52&&r.right<=innerWidth+.5&&r.bottom<=innerHeight+.5&&(!e.classList.contains('choice-menu')||r.width<=322)})()",theme+" "+id+" active child fits viewport at compact control width");
            await Capture("sub-"+id+"-"+theme);
            await Eval("coverageResults.push({route:'"+id+"',theme:'"+theme+"',opened:true,errors:uiErrors.length,nativeSelects:document.querySelectorAll('select:not([hidden])').length,layers:reviewLayers.depth})");
          }
        }
        ClientSize=new Size(460,700);await Eval("reviewSubpages.open('options-ratio')");await Task.Delay(150);
        await Capture("sub-options-ratio-narrow-dark");
        await Assert("(()=>{const r=reviewLayers.top.getBoundingClientRect();return r.left>=8&&r.right<=innerWidth-8&&r.bottom<=innerHeight-8})()", "Nested ratio popup clamps inside a narrow viewport");
        await Assert("!document.getElementById('options').hidden && reviewLayers.top.classList.contains('choice-menu')", "Ratio child leaves quantity parent open");
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyDown\",\"key\":\"Escape\",\"code\":\"Escape\",\"windowsVirtualKeyCode\":27}");
        await Assert("reviewLayers.depth===0 && !document.getElementById('options').hidden && document.activeElement.id==='ratio-trigger'", "Escape dismisses only ratio child and restores trigger focus");
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyDown\",\"key\":\"Escape\",\"code\":\"Escape\",\"windowsVirtualKeyCode\":27}");await Task.Delay(130);
        await Assert("document.getElementById('options').hidden", "Second Escape dismisses quantity parent");
        await Eval("reviewSubpages.open('options-size')");await Task.Delay(120);
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyDown\",\"key\":\"End\",\"code\":\"End\",\"windowsVirtualKeyCode\":35}");
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent","{\"type\":\"keyDown\",\"key\":\"Enter\",\"code\":\"Enter\",\"windowsVirtualKeyCode\":13}");
        await Assert("document.getElementById('size').selectedIndex===document.getElementById('size').options.length-1 && reviewLayers.depth===0 && !document.getElementById('options').hidden", "End/Enter commits last size, retains parent and synchronizes original select");
        await Eval("reviewSelect.open('ratio');window.ratioOwner=reviewLayers.top;document.getElementById('ratio-trigger').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true,isComposing:true}))");
        await Assert("reviewLayers.top===ratioOwner", "Composing keyboard input does not dismiss nested picker");
        await Eval("reviewLayers.closeAll(false);document.getElementById('ratio').disabled=true");await Task.Delay(30);
        await Assert("document.getElementById('ratio-trigger').disabled", "Disabled source select disables its custom trigger");
        await Eval("document.getElementById('ratio').disabled=false;reviewSubpages.open('settings-parameters');document.getElementById('extra-json').value='{bad';document.getElementById('validate-json').click()");
        await Assert("document.querySelector('#json-feedback .error') && document.getElementById('extra-json').value==='{bad'", "Invalid JSON shows inline validation and preserves input");
        await Eval("reviewSubpages.open('chat-skills');document.querySelector('[data-skill=stainless]').click()");
        await Assert("reviewSubpages.activeSkill==='stainless' && !document.getElementById('session-skill').hidden && reviewLayers.depth===0", "Skill remains attached to current conversation after picker closes");
        await Eval("reviewSubpages.open('chat-attachments');document.getElementById('reference-sample-add').click();reviewSubpages.open('chat-history-menu');document.getElementById('history-rename').click();document.getElementById('conversation-name').value='预览重命名';document.getElementById('dialog-confirm').click()");
        await Assert("document.getElementById('review-history').textContent.includes('预览重命名') && reviewSubpages.references.chat>0", "Renaming uses shared dialog and preserves chat references");
        await Eval("reviewSubpages.open('chat-history-menu');document.getElementById('history-remove').click();document.getElementById('history-trash').click()");
        await Assert("!!document.querySelector('[data-restore]')", "Deleted preview conversation appears in trash with restore action");
        await Eval("document.querySelector('[data-delete]').click()");await Capture("sub-chat-delete-confirm-dark");
        await Assert("!document.getElementById('review-dialog').hidden", "Permanent deletion has a distinct shared confirmation dialog");
        await Eval("document.getElementById('dialog-cancel').click();reviewSubpages.open('chat-trash');document.querySelector('[data-restore]').click()");
        await Assert("document.getElementById('review-history').textContent.includes('预览重命名')", "Cancel deletion then restore retains renamed conversation");
        await Eval("reviewLayers.closeAll(false);directionReview.show('taskbar');window.keptPrompt=document.getElementById('prompt').value;for(let i=0;i<20;i++){document.getElementById('quantity').click();if(i%2===0)reviewSelect.open('size');reviewLayers.closeAll(false);}directionReview.show('taskbar')");await Task.Delay(200);
        await Assert("document.getElementById('prompt').value===keptPrompt && reviewLayers.depth===0 && uiErrors.length===0", "Repeated popup reversals leave no active child or lost draft");
        await Assert("directionReview.networkSubmissions===0 && reviewSubpages.imageSubmits===0 && reviewSubpages.clipboardWrites===0 && reviewSubpages.hostCommands===0", "Coverage run performs zero image/chat submission, clipboard writes or host commands");
        File.WriteAllText(Path.Combine(root,"test-results","ios-preview","subpage-coverage.json"),await Eval("JSON.stringify({scope:'isolated WebView2; no Photoshop or backend submission',routes:coverageResults,seen:[...reviewSubpages.seen],errors:uiErrors})"));
    }
}
'''
if __name__=='__main__':
    if '--ratio-http' in sys.argv:
        fixture.AUDIT=DROPDOWN_LAYOUT+'    }\n}\n'
        fixture.run('ratio-http',APP,lambda src:src.replace('https://ps-ai-canvas.local/', 'http://127.0.0.1:5078/'))
    else:
        fixture.AUDIT=ALL_SUBPAGES
        fixture.run('subpages',APP)
