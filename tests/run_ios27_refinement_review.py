"""Targeted UI refinement review, isolated desktop; no live host or clipboard."""
from pathlib import Path
import sys
import run_prompt_corner_review as fixture
import run_designflow_ui_review as des

ROOT=Path(__file__).resolve().parents[1]
fixture.OUT=ROOT/'test-results/ios27-refinement-r1'
fixture.OUT.mkdir(parents=True,exist_ok=True)
AUDIT=r'''
        restoredReferences=new object[8];
        for(int i=0;i<8;i++)using(var bitmap=new Bitmap(120,80))using(var graphics=Graphics.FromImage(bitmap))using(var stream=new MemoryStream()){
          graphics.Clear(Color.FromArgb(130+i*8,150-i*4,140));graphics.FillEllipse(Brushes.LightGray,20,20,80,35);graphics.FillRectangle(Brushes.Gray,20,37,80,22);bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
          restoredReferences[i]=new{name="参考"+(i+1)+".png",dataUrl="data:image/png;base64,"+Convert.ToBase64String(stream.ToArray()),source="upload",role="auto",note="",mentionId=i+1,width=120,height=80,bytes=stream.Length};
        }
        await Navigate("index.html");
        await Until("document.querySelectorAll('.reference-card').length===8 && document.querySelector('.composer-editor') && !document.getElementById('generate').disabled");ClientSize=new Size(680,246);
        await Eval("document.getElementById('prompt').value='让金属反光更干净，保留原有结构与场景。';window.originalEditor=document.getElementById('prompt');window.originalValue=originalEditor.value;");
        foreach(string theme in new[]{"dark","light"}){
          await Eval("document.documentElement.dataset.theme='"+theme+"';document.activeElement.blur();");await Capture("taskbar-"+theme);
          await Assert("document.querySelector('.composer-controls').scrollWidth<=document.querySelector('.composer-controls').clientWidth && document.getElementById('reference-add').getBoundingClientRect().right<=document.querySelector('.composer-top-actions').getBoundingClientRect().left+1","Eight references remain scrollable without pushing out utilities: "+theme);
          await Eval("document.getElementById('prompt').focus();");
          await Assert("document.activeElement===originalEditor && originalEditor.value===originalValue && document.querySelectorAll('#prompt').length===1","Focus keeps the same rich editor and draft: "+theme);
          if(theme=="dark")await Capture("taskbar-focused");
        }
        await Eval("document.documentElement.dataset.theme='dark';document.activeElement.blur();");
        if(root.Contains("ios27-review")){
          ClientSize=new Size(680,820);await Eval("aiFillChannelPicker.open()");await Until("!document.getElementById('channel-model-menu').hidden");await Capture("model-menu-grouped");
          await Assert("document.querySelectorAll('.channel-model-group').length===4 && document.getElementById('channel-heading-libtv').textContent.includes('未连接') && !document.querySelector('.channel-model-list').textContent.includes('不应重复显示')","Four structured groups, true disconnected state and no DES Flowith duplicate");
          await Eval("aiFillChannelPicker.close()");ClientSize=new Size(460,246);await Eval("aiFillChannelPicker.open()");
          await Until("(()=>{const list=document.getElementById('channel-model-list'),row=list.querySelector('[aria-selected=true]');if(!row)return false;const r=row.getBoundingClientRect(),v=list.getBoundingClientRect(),h=row.closest('.channel-model-group').querySelector('.channel-group-heading').getBoundingClientRect();return r.top>=h.bottom-1&&r.bottom<=v.bottom+1&&h.top>=v.top-1&&h.bottom<=v.bottom})()");
          await Capture("model-menu-narrow");
          await Assert("parseFloat(getComputedStyle(document.querySelector('.channel-tag')).fontSize)>=12 && parseFloat(getComputedStyle(document.querySelector('.channel-group-heading strong')).fontSize)>=12","Narrow channel identity retains readable size and priority");
          await Eval("document.getElementById('channel-model-list').scrollTop=0;window.browseBefore=document.getElementById('channel-model-list').scrollTop;document.dispatchEvent(new Event('channel-catalog-state'))");await Task.Delay(60);
          await Assert("document.getElementById('channel-model-list').scrollTop===browseBefore","Catalogue refresh does not pull browsing back to selected model");
          await Eval("aiFillChannelPicker.close();aiFillChannelPicker.open();aiFillChannelPicker.close()");await Task.Delay(50);
          await Assert("document.getElementById('channel-model-menu').hidden","Cancelled opening cannot replay delayed scroll/open");
          await Eval("aiFillChannelPicker.open()");await Until("document.getElementById('channel-model-menu').getAnimations().length===1");
          await Eval("window.pickerMotion=document.getElementById('channel-model-menu').getAnimations()[0];pickerMotion.pause();aiFillChannelPicker.close();aiFillChannelPicker.open()");
          await Until("document.getElementById('channel-model-menu').getAnimations().length===1 && document.getElementById('channel-model-menu').getAnimations()[0]!==pickerMotion");
          await Assert("pickerMotion.playState==='idle' && !document.getElementById('channel-model-menu').hidden","Model-menu reversal cancels the old transition rather than queuing");
          await Eval("aiFillChannelPicker.close();aiFillChannelPicker.open()");await Task.Delay(160);
          await Assert("(()=>{const r=document.getElementById('channel-model-menu').getBoundingClientRect();return r.left>=0&&r.right<=innerWidth&&r.top>=0&&r.bottom<=innerHeight})()","Narrow viewport anchors popup within bounds");await Eval("aiFillChannelPicker.close()");ClientSize=new Size(680,246);
        }else{await Eval("document.getElementById('model').dispatchEvent(new PointerEvent('pointerdown',{button:0,bubbles:true,cancelable:true}));");await Until("window.aiFillSelects.isOpen()");await Capture("model-menu");await Eval("window.aiFillSelects.close()");}
        if(root.Contains("ios27-review")){
          await Until("document.querySelector('.reference-remove')?.dataset.symbol==='close'");
          await Assert("Array.from(document.querySelectorAll('.reference-remove')).every(e=>e.dataset.symbol==='close' && e.getAttribute('aria-label'))","All reference removal controls share the compact icon and accessible name");
          await Assert("!!aiFillReview && getComputedStyle(document.querySelector('.composer-editor')).borderRadius==='14px'","Refinement loaded with accepted input corners");
          await Eval("window.initialOrder=Array.from(document.querySelector('.composer-controls').children).map(e=>e.id||e.className);window.motionDone=false;(async()=>{for(let i=0;i<12;i++){document.getElementById('skills-open').click();await new Promise(requestAnimationFrame);}await new Promise(r=>setTimeout(r,260));window.motionDone=true;})()");
          await Until("window.motionDone");
          await Assert("document.getElementById('composer-skills-panel').hidden && !document.querySelector('.motion-exit') && originalEditor===document.getElementById('prompt') && originalEditor.value===originalValue","Rapid menu reversals leave no stale overlay, replaced input or lost draft");
          await Eval("window.interactionDone=false;window.interactionEvidence={scope:'isolated WebView2, not Photoshop foreground or model-network latency',samples:[]};(async()=>{for(let i=0;i<12;i++){const start=performance.now();aiFillChannelPicker.open();await new Promise(requestAnimationFrame);interactionEvidence.samples.push({action:'model-open',frameMs:performance.now()-start,visible:!document.getElementById('channel-model-menu').hidden});const close=performance.now();aiFillChannelPicker.close();interactionEvidence.samples.push({action:'model-close',stateMs:performance.now()-close,hidden:document.getElementById('channel-model-menu').hidden});}interactionDone=true})()");
          await Until("interactionDone");
          await Assert("interactionEvidence.samples.every(s=>s.action==='model-open'?s.visible:s.hidden)","Repeated menu commands give immediate state feedback without a delayed queue");
          await Eval("window.frameDone=false;aiFillReview.measureFrames(50).then(()=>frameDone=true)");await Until("window.frameDone");
          File.WriteAllText(Path.Combine(root,"test-results","ios-preview","performance.json"),await Eval("JSON.stringify(aiFillReview.samples)"));
          foreach(int width in new[]{460,520,680,900}){
            ClientSize=new Size(width,246);await Task.Delay(70);
            await Assert("document.body.scrollWidth<=innerWidth && document.querySelector('.composer-controls').scrollWidth<=document.querySelector('.composer-controls').clientWidth && document.getElementById('prompt').getBoundingClientRect().bottom<=document.querySelector('.composer-controls').getBoundingClientRect().top+1","Controls fit without horizontal overlap at "+width);
          }
        }
        ClientSize=new Size(680,246);web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"正在生成 1/3\",\"stage\":\"generate\",\"busy\":true,\"pending\":0,\"progressPercent\":38,\"batchTotal\":3,\"batchCurrent\":1}");await Until("!document.getElementById('cancel').hidden");await Capture("taskbar-busy");
        await Assert("document.getElementById('generate').hidden && !document.getElementById('cancel').hidden && document.getElementById('model').disabled","Busy state locks route and retains the stop action");
        web.CoreWebView2.PostWebMessageAsJson("{\"status\":\"已停止\",\"stage\":\"cancelled\",\"busy\":false,\"pending\":0}");await Until("document.getElementById('cancel').hidden");
        ClientSize=new Size(500,44);web.CoreWebView2.PostWebMessageAsJson("{\"taskbarResting\":true}");await Until("window.aiFillResting.active()");await Capture("compact");
        await Assert("document.querySelectorAll('#prompt').length===1 && document.getElementById('prompt')===originalEditor && document.getElementById('prompt').value===originalValue","Compact state reuses original editor and draft");
        ClientSize=new Size(860,760);web.CoreWebView2.PostWebMessageAsJson("{\"taskbarResting\":false}");await Until("!window.aiFillResting.active()");await Eval("document.getElementById('settings-open').click()");ClientSize=new Size(860,760);
        await Until("!document.getElementById('settings').hidden");
        await Assert("!document.querySelector('.taskbar').getClientRects().length && document.getElementById('settings').getBoundingClientRect().top===0","Settings replaces taskbar in its existing viewport, not below it");await Capture("settings-connections");
        if(root.Contains("ios27-review")){
          await Assert("document.getElementById('settings-page-1').contains(document.getElementById('autostart')) && document.getElementById('settings-page-1').contains(document.getElementById('outputDirectory')) && !document.querySelector('#settings-form > .settings-card')","Stable field identities keep save/startup cards in their own subpage");
          await Assert("document.querySelector('.connection-readout').offsetHeight<=32 && getComputedStyle(document.getElementById('flowith-state')).backgroundColor==='rgba(0, 0, 0, 0)'","Connection state is a compact readout, not a text field");
          await Assert("Array.from(document.querySelectorAll('.settings-help > summary')).every(e=>getComputedStyle(e,'::after').top==='8px')","Disclosure chevrons align with the compact help labels");
          await Eval("document.getElementById('settings-page-0').scrollTop=10000");
          await Assert("(()=>{const p=document.getElementById('settings-page-0'),last=p.lastElementChild.getBoundingClientRect(),f=document.querySelector('#settings .footer').getBoundingClientRect();return p.scrollHeight-p.scrollTop<=p.clientHeight+1 && last.bottom<=f.top+1 && f.bottom<=innerHeight})()","Bottom card remains fully reachable above opaque save bar");await Capture("settings-connections-bottom");
        }
        for(int i=0;i<4;i++){
          await Eval("document.getElementById('settings-tab-"+i+"').click()");
          await Assert("document.getElementById('settings-page-"+i+"').hidden===false && document.querySelectorAll('.settings-page:not([hidden])').length===1","Settings subpage "+i+" remains navigable");
          if(i==1)await Capture("settings-save-startup");
          if(root.Contains("ios27-review"))await Eval("interactionEvidence.samples.push({action:'settings-page',page:"+i+",visible:!document.getElementById('settings-page-"+i+"').hidden})");
        }
        if(root.Contains("ios27-review"))File.WriteAllText(Path.Combine(root,"test-results","ios-preview","interaction-evidence.json"),await Eval("JSON.stringify({...interactionEvidence,longTasks:aiFillReview.samples.longTasks})"));
        await Capture("settings-advanced");
        await Assert("uiErrors.length===0","Taskbar and nested settings have no page errors");
        await Navigate("chat.html");ClientSize=new Size(1080,800);await Until("document.querySelectorAll('.message').length===2");
        foreach(string theme in new[]{"dark","light"}){await Eval("document.documentElement.dataset.theme='"+theme+"'");await Capture("chat-"+theme);}
        if(root.Contains("ios27-review")){
          await Until("document.querySelector('.message .tools button')?.dataset.symbol==='copy'");
          await Assert("document.querySelector('.message .tools button:nth-child(2)').dataset.symbol==='use' && document.querySelector('.chat-generate').dataset.symbol==='spark' && Array.from(document.querySelectorAll('.conversation-more')).every(e=>e.dataset.symbol==='more')","Dynamic message and history actions use the shared optical icon system");
          await Eval("window.toolProbe=document.createElement('button');toolProbe.className='skill-remove';toolProbe.title='移除此技能';toolProbe.textContent='×';document.getElementById('chat-content').append(toolProbe)");
          await Until("toolProbe.dataset.symbol==='close'");
          await Assert("toolProbe.getAttribute('aria-label')==='移除此技能' && getComputedStyle(toolProbe,'::before').width==='12px'","Newly inserted tools retain their name and compact optical size");
          await Eval("toolProbe.remove()");
          await Assert("document.getElementById('sidebar-close').getBoundingClientRect().right<=document.getElementById('chat-sidebar').getBoundingClientRect().right && getComputedStyle(document.querySelector('#send>svg')).display==='none'","Sidebar actions fit and send has only one visible glyph");
          await Assert("getComputedStyle(document.querySelector('.conversation-row[data-active=true]')).boxShadow==='none' && getComputedStyle(document.querySelector('.message .tools .chat-generate')).backgroundColor!==getComputedStyle(document.querySelector('.message .tools button')).backgroundColor","History selection has no diffuse shadow; generate action has distinct priority");
        }
        if(root.Contains("ios27-review")){
          await Eval("window.sameChatInput=document.getElementById('input');sameChatInput.focus();sameChatInput.value='保持这段草稿，不发送';document.getElementById('messages').scrollTop=0;document.getElementById('sidebar-close').click();document.getElementById('sidebar-toggle').click()");
          await Assert("document.getElementById('input')===sameChatInput && sameChatInput.value==='保持这段草稿，不发送' && document.getElementById('messages').scrollTop===0","Sidebar roundtrip and chat scrolling preserve the original input and unsent draft");
          await Eval("window.iconAudit=Array.from(document.querySelectorAll('button[data-symbol]')).map(e=>({id:e.id,icon:e.dataset.symbol,name:e.getAttribute('aria-label'),size:getComputedStyle(e,'::before').width}));");
          File.WriteAllText(Path.Combine(root,"test-results","ios-preview","icon-audit.json"),await Eval("JSON.stringify({static:aiFillReview.iconMap.static,dynamic:aiFillReview.iconMap.dynamic,rendered:iconAudit})"));
          await Assert("iconAudit.every(e=>!!e.name)","All rendered shared icon buttons have functional accessible names");
        }
        await Eval("document.getElementById('effort-toggle').click()");await Until("!document.getElementById('effort-panel').hidden");await Capture("chat-reasoning");
        await Assert("document.getElementById('effort-panel').getBoundingClientRect().top>=0 && document.getElementById('effort-panel').getBoundingClientRect().right<=innerWidth","Reasoning popup fits the real conversation viewport");
        await Eval("document.getElementById('effort-toggle').click();document.getElementById('skill-toggle').click()");await Until("!document.getElementById('skills-panel').hidden");await Capture("chat-skills");
        await Assert("document.activeElement===document.getElementById('skills-search')","Skill search receives focus without moving conversation input");
        await Assert("uiErrors.length===0","Conversation and its popups have no page errors");
    }
}
'''

def transform(source):
    source=des.transform(source)
    source=source.replace('{"designflowModel","banana"}', '{"designflowModel","banana"},{"generationChannel","designflow"}')
    source=source.replace('title="Banana 2",supported=true,capabilities=', 'title="Banana 2",channel="api",supported=true,capabilities=')
    source=source.replace('new DesignFlowModel{id="matrix",title="Matrix",supported=false', 'new DesignFlowModel{id="dreamina",title="Seedream 5.5",channel="dreamina",supported=true,capabilities=new FlowithModelInfo{id="dreamina",supportedAspectRatios=new[]{"1:1","3:2"},supportedImageSizes=new[]{"1K","2K","4K"}}},new DesignFlowModel{id="duplicate",title="不应重复显示",channel="flowith",supported=true},new DesignFlowModel{id="matrix",title="Matrix",channel="api",supported=false')
    source=source.replace('desStateCalls++;value=DesState();','desStateCalls++;var ds=DesState();value=new{available=ds.available,message=ds.message,models=ds.models,canvases=ds.canvases,version="0.7.22",providers=new{dreamina=new{connected=true},libtv=new{connected=false}}};')
    source=source.replace('messages=new[]{new{id="user",role="user"', 'conversationId="steel",conversations=new[]{new{id="steel",title="不锈钢质感优化",preview="保留结构，优化反射与层次",updatedAt=DateTime.Now.ToString("o")},new{id="expand",title="厨房场景扩图",preview="自然延续台面与墙面",updatedAt=DateTime.Now.ToString("o")},new{id="light",title="产品布光方向",preview="大面积柔光与干净的高光",updatedAt=DateTime.Now.AddDays(-2).ToString("o")}},messages=new[]{new{id="user",role="user"')
    return source

if __name__=='__main__':
    fixture.AUDIT=AUDIT
    label=sys.argv[1] if len(sys.argv)>1 else 'candidate'
    app=ROOT/('dist/AI-Fill' if label=='baseline' else 'build/ios27-review/app')
    fixture.run(label,app,transform)
