'use strict';
(() => {
  const $=id=>document.getElementById(id), full=document.querySelector('.taskbar');
  if(!full || !$('prompt'))return;
  const strip=document.createElement('div');strip.id='taskbar-rest-bar';strip.hidden=true;strip.setAttribute('role','toolbar');strip.setAttribute('aria-label','紧凑任务栏');
  const slot=document.createElement('div');slot.className='rest-prompt';
  // The editor stays in its original DOM home, including IME and undo history.
  const summary=document.createElement('button');summary.type='button';summary.className='rest-summary';
  summary.onclick=()=>restore(true);slot.append(summary);
  let started=0,timer=0,notice='',failed=false,composing=false,activity='生成中';
  let currentJob=null,confirmStop=false,stopTimer=0,pending=false,placed=false,pendingText='',queued=false;
  const resume=document.createElement('button');resume.type='button';resume.id='rest-continue';resume.textContent='继续';resume.hidden=true;
  const done=document.createElement('button');done.type='button';done.id='rest-done';done.textContent='展开';done.hidden=true;done.onclick=()=>restore(false);
  function resetStop(){confirmStop=false;clearTimeout(stopTimer);updateSummary();}
  resume.onclick=resetStop;
  $('generate').addEventListener('click',event=>{
    if(!resting||!window.recastSafety?.blocked())return;
    event.preventDefault();event.stopImmediatePropagation();restore();
  },true);
  document.addEventListener('recast-safety',()=>{if(resting)updateSummary();});
  strip.addEventListener('keydown',e=>{if(confirmStop&&e.key==='Escape'){e.preventDefault();resetStop();}});
  $('cancel').addEventListener('click',e=>{
    if(!resting||$('cancel').disabled)return;
    if(confirmStop){resetStop();return;}
    e.preventDefault();e.stopImmediatePropagation();confirmStop=true;updateSummary();stopTimer=setTimeout(resetStop,6500);
  },true);
  function updateSummary(){
    const draft=$('prompt').value.replace(/\s+/g,' ').trim();
    const seconds=Math.max(0,Math.floor((performance.now()-started)/1000));
    const clock=String(Math.floor(seconds/60)).padStart(2,'0')+':'+String(seconds%60).padStart(2,'0');
    const caution=window.recastSafety?.blocked();
    const label=pending&&!started?pendingText:caution&&!started?$('task-fix')?.parentElement?.querySelector('.inline-notice')?.textContent:confirmStop?'已提交的请求仍可能计费':started?`${activity}  ${clock}`:placed?'已回填至新图层':notice||draft||'输入提示词…';
    strip.dataset.caution=String(!!caution&&!started);
    strip.dataset.confirm=String(confirmStop);resume.hidden=!confirmStop;done.hidden=!placed;
    if(resting)$('cancel').setAttribute('aria-label',confirmStop?'确认停止，已提交的请求仍可能计费':$('cancel').title);
    summary.style.textAlign=draft&&label===draft?'left':'center';if(summary.textContent!==label)summary.textContent=label;
    summary.title=(pending?pendingText:started||notice?$('status').textContent:draft)||'展开编辑';
    summary.setAttribute('aria-label','展开编辑 · '+label);
    strip.dataset.failed=String(failed);
    strip.dataset.state=started?'running':pending?'pending':placed?'placed':failed?'error':notice?'notice':draft?'draft':'idle';
  }
  function taskStatus(data){
    const hadPending=pending;pending=Number(data.pending)>0;
    queued=pending&&!!data.placementQueued;
    pendingText=pending?window.recastPlacementText(data):'';
    const id=data.jobId || data.progressId || null;
    if(!data.busy || currentJob!==id){confirmStop=false;clearTimeout(stopTimer);}
    if(data.busy && currentJob!==id)started=0;
    currentJob=data.busy?id:null;
    placed=!data.busy&&!pending&&data.stage==='complete'&&(hadPending||!!started)&&data.placementComplete===true;
    activity=data.stage==='generate'&&data.batchTotal>1&&data.batchLoaded>0?`生成中 ${data.batchLoaded}/${data.batchTotal}`:({layering:'分层中',capture:'读取画面',compose:'合成中',place:'载入中',download:'下载中'})[data.stage]||'生成中';
    if(data.busy && started){updateSummary();return;}
    clearTimeout(timer);clearInterval(timer);
    if(data.busy){
      started=performance.now()-Math.max(0,Number(data.elapsedSeconds)||0)*1000 || 1;
      failed=false;notice='';timer=setInterval(()=>{updateSummary();window.LinkState?.tick();},1000);
    }else{
      const wasRunning=!!started;started=0;
      failed=data.stage==='error'||data.stage==='layer-error';
      const partial=data.stage==='partial'&&data.batchLoaded>0&&data.batchFailed>0&&!pending;
      notice=partial?`已生成 ${data.batchSaved||data.batchLoaded}/${data.batchTotal} 张 · ${data.batchFailed} 张生成失败`:
        failed||wasRunning||placed?String(data.status||''):'';
      if(notice&&!failed)timer=setTimeout(()=>{notice='';placed=false;updateSummary();},2600);
    }
    updateSummary();
  }
  $('prompt').addEventListener('compositionstart',()=>{composing=true;});
  $('prompt').addEventListener('compositionend',()=>{composing=false;updateSummary();});
  $('prompt').addEventListener('input',()=>{
    if(!started && notice){placed=false;notice='';failed=false;clearTimeout(timer);}
    if(resting)updateSummary();
  });
  const expand=document.createElement('button');expand.id='resting-expand';expand.type='button';
  const actions=document.createElement('div');actions.className='rest-actions';
  const progress=document.createElement('div');progress.className='rest-progress';progress.hidden=true;progress.setAttribute('role','progressbar');progress.setAttribute('aria-label','生成进度');progress.setAttribute('aria-valuemin','0');progress.setAttribute('aria-valuemax','100');
  const retry=document.createElement('button');retry.type='button';retry.id='rest-retry';retry.textContent='重试回填';retry.hidden=true;
  retry.title='重新载入已生成的结果，不发起新生成';retry.onclick=()=>$('place').click();
  actions.append(retry,done);
  strip.append(slot,resume,expand,actions,progress);document.body.append(strip);
  // Reuse the existing lossless capture action; the compact shortcut must
  // not expand the bar or create a separate clipboard implementation.
  expand.title='复制当前图像 · 原尺寸 · 无损 PNG';expand.setAttribute('aria-label',expand.title);expand.removeAttribute('aria-expanded');
  window.aiFillMotion?.icon(expand,'copy');
  const homes=new Map();let resting=false,requestId=0,focusAfterRestore=false,transitionSnapshot=null,transitionSerial=0,transitionTarget=null,transitionTargetZ='';
  function releaseTransition(){
    transitionSnapshot?.remove();transitionSnapshot=null;
    if(transitionTarget)transitionTarget.style.zIndex=transitionTargetZ;
    transitionTarget=null;
  }
  function sync(){
    updateSummary();
    const count=$('count').value||'1';strip.dataset.count=count;
    expand.disabled=$('canvas-copy').disabled;
    retry.hidden=$('place').hidden||!!started;retry.disabled=$('place').disabled;
    retry.textContent=queued?'已排队':retry.disabled?'回填中':'重试回填';
    strip.classList.toggle('pending-place',pending&&!started);
    strip.title=pending&&!started?pendingText:$('status').textContent;strip.dataset.busy=String(!$('cancel').hidden);
  }
  function set(value){
    value=!!value;if(value===resting){sync();return;}
    // A queued native auto-rest notification may cross a scrollbar gesture.
    // The native guard normally prevents it; reconcile locally if that event
    // was already in flight so the popup is not dismantled under the pointer.
    if(value && (composing || window.aiFillLayout?.optionsOpen() || window.aiFillReferenceManager?.isOpen() || window.aiFillSelects?.pointerActive())){
      if(window.chrome?.webview)chrome.webview.postMessage({id:'rest-restore-'+(++requestId),command:'taskbar-restore',data:{}});
      return;
    }
    // Reparenting the rich editor clears Chromium's live selection. Read it
    // after the click, before moving the existing editor back into its home.
    const selected=!value && focusAfterRestore?[$('prompt').selectionStart,$('prompt').selectionEnd]:null;
    const previousSurface = resting ? strip : full;
    window.aiFillMotion?.cancel(previousSurface);
    if(!value)resetStop();
    resting=value;
    window.aiFillSelects?.close();window.aiFillLayout?.closeSkills();
    if(resting){
      for(const [id,parent] of [['grip',strip],['generate',actions],['cancel',actions]]){
        const element=$(id),marker=document.createComment('rest-home-'+id);element.before(marker);homes.set(element,marker);
        if(id==='grip')parent.prepend(element);else parent.append(element);
      }

    }else{
      for(const [element,marker] of homes)marker.replaceWith(element);homes.clear();
    }
    document.body.classList.toggle('taskbar-resting',resting);full.inert=resting;strip.hidden=!resting;sync();
    window.aiFillMotion?.animate(resting?strip:full,[{opacity:.86,transform:'translateY('+ (resting ? '-2px' : '3px') +')'},{opacity:1,transform:'none'}],280);
    if(!resting && focusAfterRestore){
      focusAfterRestore=false;$('prompt').focus({preventScroll:true});$('prompt').setSelectionRange(...selected);
    }
    document.dispatchEvent(new Event('taskbar-resting-change'));
  }
  function restore(focus=false){
    if(!resting)return;
    focusAfterRestore=!!focus;
    if(window.chrome?.webview)chrome.webview.postMessage({id:'rest-restore-'+(++requestId),command:'taskbar-restore',data:{}});
    else set(false);
  }
  expand.onclick=()=>{if(!expand.disabled)$('canvas-copy').click();};
  document.addEventListener('dragenter',event=>{if(resting && Array.from(event.dataTransfer?.types||[]).includes('Files'))restore();});
  $('promptMode').addEventListener('change',sync);$('count').addEventListener('change',sync);
  new MutationObserver(sync).observe($('reference-list'),{childList:true});
  new MutationObserver(sync).observe($('place'),{attributes:true,attributeFilter:['hidden','disabled']});
  new MutationObserver(sync).observe($('cancel'),{attributes:true,attributeFilter:['hidden']});
  new MutationObserver(sync).observe($('promptMode'),{attributes:true,attributeFilter:['disabled']});
  document.addEventListener('smart-outpaint-state',sync);
  new MutationObserver(sync).observe($('canvas-copy'),{attributes:true,attributeFilter:['disabled']});
  if(window.chrome?.webview)chrome.webview.addEventListener('message',({data})=>{
    if(typeof data.taskbarRestPrepare==='boolean'){
      transitionSerial=data.taskbarRestSerial;
      releaseTransition();
      const previous=resting?strip:full,box=previous.getBoundingClientRect();
      transitionSnapshot=previous.cloneNode(true);
      transitionSnapshot.removeAttribute('id');transitionSnapshot.classList.add('rest-transition-retained');
      transitionSnapshot.setAttribute('aria-hidden','true');transitionSnapshot.inert=true;
      for(const element of transitionSnapshot.querySelectorAll('[id]'))element.removeAttribute('id');
      // Retain the old surface behind the new one. In particular, the full
      // bar's mostly empty bottom row must not cover the compact bar when the
      // native clip shrinks to that row before the commit message returns.
      const presentation=['display','position','box-sizing','width','height','min-width','min-height','max-width','max-height','grid-template-columns','grid-template-rows','grid-column','grid-row','gap','align-items','justify-content','flex','flex-direction','flex-shrink','padding','margin','color','background','border','border-radius','box-shadow','font','line-height','text-align','white-space','overflow','opacity','fill','stroke','stroke-width','vertical-align'];
      const originals=[previous,...previous.querySelectorAll('*')],copies=[transitionSnapshot,...transitionSnapshot.querySelectorAll('*')];
      originals.forEach((original,index)=>{const style=getComputedStyle(original);for(const name of presentation)copies[index].style.setProperty(name,style.getPropertyValue(name),'important');});
      for(const [name,value] of Object.entries({position:'fixed',left:box.x+'px',top:box.y+'px',width:box.width+'px',height:box.height+'px','pointer-events':'none','z-index':'2147483646',transform:'none'}))transitionSnapshot.style.setProperty(name,value,'important');
      document.body.append(transitionSnapshot);set(data.taskbarRestPrepare);
      // Shrinking: expose the real strip above the retained full bar.
      // Growing: retain the old strip above the new full bar until the native
      // viewport grows; its old clip would otherwise show the empty bottom row
      // of the full bar instead of the compact editor and buttons.
      if(data.taskbarRestPrepare){
        transitionTarget=strip;transitionTargetZ=strip.style.zIndex;
        strip.style.zIndex='2147483647';
      }
      const serial=transitionSerial;
      requestAnimationFrame(()=>requestAnimationFrame(()=>{if(serial===transitionSerial)chrome.webview.postMessage({id:'rest-ready-'+serial,command:'taskbar-rest-ready',data:{serial}});}));
      return;
    }
    if(data.taskbarRestCommitted===transitionSerial)releaseTransition();
    const state=typeof data.taskbarResting==='boolean'?data.taskbarResting:data.ok?data.value?.taskbarResting:undefined;
    if(typeof state==='boolean')set(state);
    if(data.status!==undefined){
      if(typeof data.busy==='boolean')taskStatus(data);
      sync();progress.hidden=!started;progress.title=data.status;
      const total=Number(data.progressTotal),done=Number(data.progressDone);
      const known=!String(data.stage||'').startsWith('layer') && total>0 && Number.isFinite(done);
      progress.classList.toggle('waiting',!known);
      if(known){const ratio=Math.max(0,Math.min(1,done/total));progress.style.setProperty('--rest-progress',ratio);progress.setAttribute('aria-valuenow',String(Math.round(ratio*100)));}
      else progress.removeAttribute('aria-valuenow');
    }
  });
  if(window.chrome?.webview)chrome.webview.postMessage({id:'rest-init',command:'taskbar-rest-state',data:{}});
  window.aiFillResting={set,restore,active:()=>resting};sync();
})();
