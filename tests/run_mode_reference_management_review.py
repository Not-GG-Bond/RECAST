from pathlib import Path
import sys
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'test-results/acceptance-20261201-163926'))
import followup_catalogue as c
f=c.fixture;f.OUT=ROOT/'test-results/interactions-118';f.OUT.mkdir(exist_ok=True)
f.AUDIT=r'''
        ClientSize=new Size(414,216);await Navigate("index.html");
        await Until("window.aiFillReferenceManager && !document.getElementById('generation-mode-toggle').disabled");
        await Eval("document.getElementById('prompt').value='保持图1与图2的结构';window.samePrompt=document.getElementById('prompt');window.sameList=document.getElementById('reference-list')");
        foreach(var size in new[]{new Size(414,216),new Size(460,170)}){
          ClientSize=size;await Task.Delay(80);
          foreach(string themeName in new[]{"light","dark"}){
            await Eval("document.documentElement.dataset.theme='"+themeName+"';document.getElementById('promptMode').value='direct';document.getElementById('promptMode').dispatchEvent(new Event('change',{bubbles:true}));");
            await Mouse("#generation-mode-toggle",true);
            await Assert("!document.getElementById('generation-mode-menu').hidden && document.getElementById('promptMode').value==='direct' && document.activeElement.dataset.mode==='direct'","Opening menu keeps the original mode and focuses its selected option");
            await Eval("window.modeBeforeCtrlEnter=document.getElementById('promptMode').value;window.ctrlReachedDoc=false;window.ctrlProbe=()=>window.ctrlReachedDoc=true;document.addEventListener('keydown',window.ctrlProbe);window.ctrlEvent=new KeyboardEvent('keydown',{key:'Enter',ctrlKey:true,bubbles:true,cancelable:true});document.activeElement.dispatchEvent(window.ctrlEvent);document.removeEventListener('keydown',window.ctrlProbe);");
            Console.WriteLine(await Eval("JSON.stringify({defaultPrevented:window.ctrlEvent.defaultPrevented,reachedDocument:window.ctrlReachedDoc,modeOpen:!document.getElementById('generation-mode-menu').hidden,value:document.getElementById('promptMode').value,focus:document.activeElement.outerHTML})"));
            await Assert("window.ctrlEvent.defaultPrevented && !window.ctrlReachedDoc && !document.getElementById('generation-mode-menu').hidden && document.getElementById('promptMode').value===window.modeBeforeCtrlEnter","Ctrl+Enter inside the mode menu is consumed and cannot trigger generation");
            await Assert("(()=>{const r=document.getElementById('generation-mode-menu').getBoundingClientRect();return r.left>=0&&r.top>=0&&r.right<=innerWidth&&r.bottom<=innerHeight})()","Mode menu fits the real minimum taskbar viewport");
            await Capture("mode-"+themeName+"-"+size.Height);
            await Key("ArrowDown","ArrowDown",40);await Key("Enter","Enter",13);
            await Assert("document.getElementById('promptMode').value==='codex' && document.getElementById('generation-mode-menu').hidden && document.activeElement.id==='generation-mode-toggle'","Keyboard selection changes the original mode and restores trigger focus");
            await Mouse("#generation-mode-toggle",true);await Mouse("#generation-method-menu",true);await Until("window.aiFillSelects.isOpen()");
            await Key("End","End",35);await Key("Enter","Enter",13);
            await Assert("document.getElementById('mode').value==='expand' && !document.getElementById('generation-mode-menu').hidden","Generation method reaches the original source control");
            await Mouse("#generation-method-menu",true);await Key("Escape","Escape",27);
            await Assert("!window.aiFillSelects.isOpen()&&!document.getElementById('generation-mode-menu').hidden","First Escape closes only the nested selector");
            await Key("Escape","Escape",27);
            await Assert("document.getElementById('generation-mode-menu').hidden&&document.activeElement.id==='generation-mode-toggle'","Second Escape closes the parent and returns focus");
          }
        }
        await Eval(@"(async()=>{const d=new DataTransfer();for(let i=0;i<3;i++){const c=document.createElement('canvas');c.width=80;c.height=60;c.getContext('2d').fillRect(0,0,80,60);d.items.add(new File([await new Promise(r=>c.toBlob(r))],'test-'+i+'.png',{type:'image/png'}));}document.dispatchEvent(new DragEvent('drop',{dataTransfer:d,bubbles:true,cancelable:true}));})()");
        await Until("document.querySelectorAll('.reference-card').length===3");
        await Eval("document.getElementById('prompt').value='保持图1与图2的结构';window.firstImage=document.querySelector('.reference-card img').src");
        foreach(string themeName in new[]{"light","dark"}){
          ClientSize=new Size(460,170);await Task.Delay(80);
          await Eval("document.documentElement.dataset.theme='"+themeName+"'");await Mouse("#reference-add",true);
          await Assert("document.getElementById('reference-manager').open && sameList===document.querySelector('#reference-manager #reference-list')","Manager owns the original list with its real handlers");
          Console.WriteLine(await Eval("JSON.stringify([document.getElementById('reference-manager'),sameList,document.querySelector('.manager-list-slot')].map(e=>({tag:e.tagName,rect:e.getBoundingClientRect().toJSON(),display:getComputedStyle(e).display,height:getComputedStyle(e).height,padding:getComputedStyle(e).padding,maxHeight:getComputedStyle(e).maxHeight})))"));
          await Assert("(()=>{const r=document.getElementById('reference-manager').getBoundingClientRect(),l=sameList.getBoundingClientRect();return r.top>=0&&r.left>=0&&r.bottom<=innerHeight&&r.right<=innerWidth&&l.height>=44&&l.width>100})()","Reference manager fits the minimum viewport with scrollable content");
          await Capture("reference-manager-"+themeName);await Key("Escape","Escape",27);
          await Assert("!document.getElementById('reference-manager').open && !document.getElementById('reference-manager').contains(sameList) && document.activeElement.id==='reference-add' && sameList.children.length===3","Dismissal restores the same list and keeps all images");
        }
        await Mouse("#reference-add",true);
        await Eval("window.fileClickCount=0;window.originalFileClick=document.getElementById('reference-files').click;document.getElementById('reference-files').click=function(){window.fileClickCount++};document.querySelector('#reference-manager .manager-add').click();");
        await Assert("window.fileClickCount===1 && document.getElementById('reference-manager').open && sameList.children.length===3 && samePrompt.value==='保持图1与图2的结构'","Add delegates to the existing file input without opening a system dialog or changing the draft");
        await Eval("document.getElementById('reference-files').click=window.originalFileClick");
        await Eval("sameList.firstElementChild.focus();sameList.firstElementChild.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowDown',altKey:true,bubbles:true,cancelable:true}));");
        await Assert("sameList.children[1].querySelector('img').src===firstImage && samePrompt.value==='保持图2与图1的结构'","Manager reorder uses the existing reference-number remapping");
        await Eval("sameList.children[0].querySelector('.reference-remove').click()");
        await Assert("sameList.children.length===2 && samePrompt.value.includes('图1')","Manager removal invokes real draft/reference handling");
        await Eval("sameList.children[0].querySelector('.reference-mention').click()");
        await Assert("!document.getElementById('reference-manager').open && !document.getElementById('reference-manager').contains(sameList)","Insert reference returns to the actual editor");
        web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"生成中\",\"busy\":true,\"pending\":0}");await Until("document.getElementById('reference-add').disabled");
        await Assert("document.getElementById('generation-mode-toggle').disabled && !document.getElementById('reference-manager').open","Busy state blocks both new surfaces");
        web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"就绪\",\"busy\":false,\"pending\":0}");
        await Assert("uiErrors.length===0","No taskbar script errors");Check(skillRequest==null,"No generated-image submissions");
        ClientSize=new Size(860,720);await Navigate("chat.html");await Until("window.aiFillReferenceManager && !document.getElementById('attach').disabled");
        await Eval(@"(async()=>{const d=new DataTransfer();for(let i=0;i<2;i++){const c=document.createElement('canvas');c.width=80;c.height=60;c.getContext('2d').fillRect(0,0,80,60);d.items.add(new File([await new Promise(r=>c.toBlob(r))],'chat-'+i+'.png',{type:'image/png'}));}document.dispatchEvent(new DragEvent('drop',{dataTransfer:d,bubbles:true,cancelable:true}));})()");
        await Until("document.querySelectorAll('.attachment').length===2");
        await Eval("document.getElementById('input').value='对照图1和图2';window.chatList=document.getElementById('attachments');window.chatFirst=chatList.firstElementChild.querySelector('img').src");
        await Mouse("#attach",true);await Capture("chat-attachments");
        await Eval("chatList.firstElementChild.focus();chatList.firstElementChild.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowDown',altKey:true,bubbles:true,cancelable:true}));");
        await Assert("chatList.children[1].querySelector('img').src===chatFirst && document.getElementById('input').value==='对照图2和图1'","Chat manager reorders via the existing numbering mapping");
        await Key("Escape","Escape",27);
        await Assert("!document.getElementById('reference-manager').open && document.activeElement.id==='attach' && !document.getElementById('reference-manager').contains(chatList) && chatList.children.length===2","Chat dismissal retains attachments and restores focus");
        await Assert("uiErrors.length===0","Chat management has no script errors");
    }
''' + c.packaged.window_drag.GESTURE
if __name__=='__main__':
 app=Path(sys.argv[1]).resolve() if len(sys.argv)>1 else ROOT/'build/118-interactions/AI-Fill'
 f.run('interactions',app,c.bridge)
