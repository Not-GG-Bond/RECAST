'use strict';
(() => {
  // Standalone direction review. No host bridge, API, clipboard, storage or network calls.
  const $=id=>document.getElementById(id), all=(q,root=document)=>[...root.querySelectorAll(q)];
  const paths={
    plus:'M12 5v14M5 12h14',close:'m6 6 12 12M6 18 18 6',theme:'M20 14A8 8 0 0 1 10 4a8 8 0 1 0 10 10',
    copy:'M9 8h10a1 1 0 0 1 1 1v11H9V8ZM15 8V4H4v11h5',pin:'m14 3 7 7-4 1-2 5-3-3-6 6m6-6-3-3 5-2Z',
    chat:'M7 4h10a4 4 0 0 1 4 4v6a4 4 0 0 1-4 4h-7l-5 3 1-3a4 4 0 0 1-3-4V8a4 4 0 0 1 4-4Zm1 5h8m-8 4h5',
    layers:'m3 7 9-4 9 4-9 4-9-4Zm0 5 9 4 9-4M3 17l9 4 9-4',
    outpaint:'M8 3H4a1 1 0 0 0-1 1v4m13-5h4a1 1 0 0 1 1 1v4M3 16v4a1 1 0 0 0 1 1h4m13-5v4a1 1 0 0 1-1 1h-4M7 16l4-5 3 4 2-2 2 3',
    image:'M6 4h12a3 3 0 0 1 3 3v10a3 3 0 0 1-3 3H6a3 3 0 0 1-3-3V7a3 3 0 0 1 3-3ZM4 16l5-6 5 6 3-3 3 4M16 8h.01',
    clear:'M5 7h14M9 7V4h6v3M7 7l1 14h8l1-14M10 10v7m4-7v7',expand:'M14 4h6v6m0-6-7 7M10 20H4v-6m0 6 7-7',
    settings:'m10 3-.5 2.5-2 .8L5 5.5 3 9l2 1.7v2.6L3 15l2 3.5 2.5-.8 2 .8L10 21h4l.5-2.5 2-.8 2.5.8 2-3.5-2-1.7v-2.6L21 9l-2-3.5-2.5.8-2-.8L14 3h-4ZM12 8a4 4 0 1 1 0 8 4 4 0 0 1 0-8',
    connection:'m9 14-2 2a3 3 0 0 1-4-4l4-4a3 3 0 0 1 4 0m2 2 2-2a3 3 0 0 1 4 4l-4 4a3 3 0 0 1-4 0M9 15l6-6',
    folder:'M3 7V5a1 1 0 0 1 1-1h6l2 3h8a1 1 0 0 1 1 1v11a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V7Zm0 1h18',
    refresh:'M19 9a8 8 0 1 0-1 9m1-15v6h-6',sliders:'M4 6h7m5 0h4M4 12h2m5 0h9M4 18h10m5 0h1M11 3v6M6 9v6m8 0v6',
    spark:'m12 3 2.5 6.5L21 12l-6.5 2.5L12 21l-2.5-6.5L3 12l6.5-2.5L12 3Z',
    new:'M11 4H5a1 1 0 0 0-1 1v14a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-6M10 14l1-4 8-8 3 3-8 8-4 1Z',
    send:'M12 19V5m-5 5 5-5 5 5',search:'M10.5 4a6.5 6.5 0 1 1 0 13 6.5 6.5 0 0 1 0-13ZM16 16l5 5',
    back:'m14 5-7 7 7 7',use:'M4 5h10M4 10h7m-7 5h4m6 0h7m-3-3 3 3-3 3'
  };
  const sprite=document.createElementNS('http://www.w3.org/2000/svg','svg');sprite.style.display='none';
  sprite.innerHTML=Object.entries(paths).map(([name,path])=>`<symbol id="ic-${name}" viewBox="0 0 24 24"><path d="${path}"/></symbol>`).join('');document.body.prepend(sprite);
  const icon=name=>`<svg class="glyph" aria-hidden="true"><use href="#ic-${name}"/></svg>`;
  function icons(root=document){all('[data-icon]',root).forEach(b=>{if(!b.querySelector('.glyph'))b.insertAdjacentHTML('afterbegin',icon(b.dataset.icon));});}icons();
  let toastTimer;function toast(text){$('toast').textContent=text;$('toast').hidden=false;clearTimeout(toastTimer);toastTimer=setTimeout(()=>$('toast').hidden=true,2200);}
  const metrics=[],longTasks=[];try{new PerformanceObserver(l=>longTasks.push(...l.getEntries().map(e=>({at:e.startTime,ms:e.duration})))).observe({type:'longtask',buffered:true});}catch{}
  const reduced=()=>matchMedia('(prefers-reduced-motion: reduce)').matches;
  // One reversible animation per surface. Reversal starts at the current visual value.
  const motions=new Map();
  function appear(el,visible,label='menu',eventAt=performance.now()){
    const now=eventAt,old=motions.get(el),shown=!el.hidden;
    if(!visible&&!shown&&!old)return;
    let opacity=shown?Number(getComputedStyle(el).opacity):0,transform=shown?getComputedStyle(el).transform:'matrix(.98,0,0,.98,0,4)';
    if(old)old.cancel();el.hidden=false;el.inert=!visible;el.style.pointerEvents=visible?'':'none';
    const record={operation:label,visible,eventAt:now,stateMs:performance.now()-now,cancelled:false};metrics.push(record);
    const animation=el.animate([{opacity,transform},{opacity:visible?1:0,transform:visible?'matrix(1,0,0,1,0,0)':'matrix(.98,0,0,.98,0,4)'}],{duration:reduced()?0:visible?140:100,easing:'cubic-bezier(.2,.7,.2,1)',fill:'both'});
    // Anchor to the operation's timeline, not a deferred first compositor tick.
    if(document.timeline.currentTime!==null)animation.startTime=document.timeline.currentTime-(performance.now()-now);
    motions.set(el,animation);
    animation.finished.then(()=>{if(motions.get(el)!==animation)return;record.completeMs=performance.now()-now;record.finalOpacity=Number(getComputedStyle(el).opacity);record.bounds=el.getBoundingClientRect().toJSON();el.hidden=!visible;animation.cancel();motions.delete(el);if(visible)window.reviewLayers?.reposition();},()=>{record.cancelled=true;record.interruptedMs=performance.now()-now;});
  }
  const groups=[{key:'dreamina',name:'即梦',via:'通过 DES',status:'快照：已连接'},{key:'libtv',name:'LibTV',via:'通过 DES',status:'快照：未连接'},{key:'api',name:'云端 API',via:'直接连接',status:''},{key:'flowith',name:'Flowith',via:'独立接入',status:''}];
  let selected=reviewCatalogue.find(m=>m.channel==='api'&&m.title==='Banana 2.1')||reviewCatalogue[0],busy=false,menuOpen=false,count=1,mode='direct',highlight=-1,failNext=false,view='taskbar',compact=false;
  let onlyFree=false;
  const perChannel=new Map(),getGroup=k=>groups.find(g=>g.key===k),menu=$('model-menu');
  const modelLogoFiles={gemini:'gemini-color.svg',openai:'openai.svg',jimeng:'jimeng-color.svg'};
  function modelLogo(brand){
    const file=modelLogoFiles[brand];
    return file?`<img src="assets/model-logos/${file}" alt="">`:'';
  }
  function updateSelection(){
    const group=getGroup(selected.channel);
    const trigger=$('model-trigger'), mark=$('channel-icon');
    const showChannelLabel=group.key!=='api';
    const brand=showChannelLabel?(group.key==='dreamina'?'jimeng':''):selected.brand;
    const logo=modelLogo(brand);
    mark.dataset.brand=brand;
    mark.innerHTML=logo;
    mark.hidden=!logo;
    const channelLabel=$('channel-label');
    channelLabel.textContent=showChannelLabel?group.name:'';
    channelLabel.hidden=!showChannelLabel;
    trigger.querySelector('.divider').hidden=!showChannelLabel;
    $('model-label').textContent=selected.title;
    trigger.title=`${group.name}｜${selected.title}`;
    trigger.setAttribute('aria-label',`选择模型：${group.name}，${selected.title}`);
    updateOptions();
    syncFree();
  }
  const freePreferences=new Map();let freeChecking=false,failFreeNext=false,lastRequest=null;
  const freeKey=()=>selected.channel+'|'+selected.id;
  function freeCapability(){const base=selected.freeMode||{state:'unknown'};if(base.state!=='supported')return base;const refs=all('#taskbar .thumb').filter(b=>!b.hidden).length,size=$('size').value;
    if(!base.sizes?.some(s=>s.toLowerCase()===size.toLowerCase())||refs>(base.maxReferences??0))return {...base,state:'unknown',reason:'当前尺寸或参考图数量没有可确认的免费路径；不会改走积分。'};
    return base;
  }
  const freeEnabled=()=>freeCapability().state==='supported'&&freePreferences.get(freeKey())===true;
  function syncFree(){const capability=freeCapability(),supported=capability.state==='supported',enabled=freeEnabled();
    $('free-slot').hidden=!supported;$('free-toggle').hidden=!supported;$('free-status').hidden=true;
    $('free-toggle').setAttribute('aria-checked',String(enabled));$('free-toggle').disabled=busy||freeChecking||$('model-trigger').disabled;
    $('free-label').textContent=freeChecking?'免费 · 检查中':enabled?'免费 · 已开启':'免费 · 已关闭';
    $('free-toggle').title=(capability.note||'当前账号权益待验证。')+' 实际发送须重新预检，关闭不代表允许扣积分。';
    $('free-status').textContent='';$('free-status').title=capability.reason||'免费能力尚未确认，不能开启。';
  }
  function lockFreeCheck(next){freeChecking=next;for(const id of ['model-trigger','quantity','outpaint','generate'])$(id).disabled=next||busy;syncFree();}
  async function freePrecheck(){lockFreeCheck(true);$('task-status').textContent='检查免费模式…';await new Promise(r=>setTimeout(r,100));const failed=failFreeNext;failFreeNext=false;lockFreeCheck(false);
    if(failed){$('task-status').textContent='免费预检失败';toast('模拟：免费权益或队列预检未通过，已停止；不会改走扣积分。');return false;}
    return true;
  }
  $('free-toggle').onclick=async()=>{if(busy||freeChecking||freeCapability().state!=='supported')return;
    if(freeEnabled()){freePreferences.set(freeKey(),false);syncFree();$('task-status').textContent='已就绪';toast('免费模式已关闭；仍未授权扣积分。');return;}
    if(await freePrecheck()){freePreferences.set(freeKey(),true);syncFree();$('task-status').textContent='已就绪';toast('预览：免费已开启；实际提交仍须实时预检。');}
  };
  $('fail-free').onclick=()=>{if(selected.freeMode?.state!=='supported'){toast('先选择免费能力已确认的模型；此处只模拟失败，不切换模型。');return;}failFreeNext=true;toast(freeEnabled()?'下一次点击生成将演示免费预检失败。':'下一次开启免费将演示预检失败。');};
  async function simulateRequest(smart=false){if(busy){setBusy(false);return;}if(freeChecking||$('model-trigger').disabled)return;
    const context=window.reviewContext||{hasSource:true,hasSelection:false};
    const references=all('#taskbar .thumb').filter(b=>!b.hidden).length;
    const operation=smart?'outpaint':context.hasSelection?'edit':context.hasSource||references>0?'image-to-image':'text-to-image';
    lastRequest={channel:selected.channel,model:selected.id,freeMode:freeEnabled()?'unlimited':'off',freeRoute:freeEnabled()?selected.freeMode.route:null,allowCredits:false,count:smart?3:count,size:$('size').value,ratio:$('ratio').value,references,operation,simulated:true,submitted:false};
    if(!freeEnabled()){$('task-status').textContent=selected.freeMode?.state==='unknown'?'当前未开启免费模式':'未授权积分提交';toast('未开启可验证的免费模式，且未授权扣积分；不会提交或切换渠道。');return;}
    if(!selected.freeMode.operations?.includes(operation)||!selected.freeMode.sizes?.some(s=>s.toLowerCase()===lastRequest.size.toLowerCase())||references>(selected.freeMode.maxReferences??0)){$('task-status').textContent='当前条件未确认免费';toast('此尺寸、用途或参考图条件未确认，不提交、不回退积分。');return;}
    if(!await freePrecheck())return;setBusy(true,smart);toast('仅演示：任务参数携带免费模式，未提交真实生图。');
  }
  function updateOptions(){const c=selected.capabilities||selected,sizes=c.supportedImageSizes||[];let wanted=$('size').value,ratio=$('ratio').value;const saved=perChannel.get(selected.channel);if(saved){wanted=saved.size;ratio=saved.ratio;count=saved.count;}
    $('size').replaceChildren(...(sizes.length?sizes:['按模型默认']).map(v=>new Option(v,v)));if([...$('size').options].some(o=>o.value===wanted))$('size').value=wanted;
    const ratios=['自动',...(c.supportedAspectRatios||[])];$('ratio').replaceChildren(...ratios.map(v=>new Option(v,v)));if(ratios.includes(ratio))$('ratio').value=ratio;syncOptions();
  }
  function syncOptions(){$('quantity').innerHTML=`${count} 张<i class="chevron"></i>`;all('#counts button').forEach(b=>b.setAttribute('aria-pressed',String(Number(b.dataset.count)===count)));$('resolution-label').textContent=`${$('size').value} · ${$('ratio').value==='自动'?'自动比例':$('ratio').value}`;syncFree();}
  function remember(){perChannel.set(selected.channel,{count,size:$('size').value,ratio:$('ratio').value});}
  function renderModels(){const query=$('model-search').value.toLowerCase().trim(),oldScroll=Object.fromEntries(all('.model-group').map(g=>[g.dataset.channel,g.querySelector('.group-items').scrollTop]));$('model-groups').replaceChildren();
    for(const group of groups){const items=reviewCatalogue.filter(m=>m.channel===group.key&&(!onlyFree||m.freeMode?.state==='supported')&&(!query||(group.name+' '+m.title).toLowerCase().includes(query)));if((query||onlyFree)&&!items.length)continue;
      const section=document.createElement('section');section.className='model-group';section.dataset.channel=group.key;section.setAttribute('role','group');section.setAttribute('aria-labelledby','group-'+group.key);
      const h=document.createElement('header');
      const mark=group.key==='dreamina'?`<span class="channel-icon" aria-hidden="true">${modelLogo('jimeng')}</span>`:'';
      h.className='group-heading';
      h.innerHTML=`<strong id="group-${group.key}">${mark}${group.name}<small>${group.via}</small></strong><span>${group.key==='libtv'?'未连接':items.length+' 个'}</span>`;
      section.append(h);
      const content=document.createElement('div');content.className='group-items';section.append(content);
      items.forEach(m=>{const b=document.createElement('button');b.className='model-row';b.dataset.id=m.id;b.dataset.channel=m.channel;b.setAttribute('role','option');b.setAttribute('aria-selected',String(m.id===selected.id&&m.channel===selected.channel));b.title=m.title;b.disabled=m.supported===false;
        const brand=document.createElement('span');brand.className='brand';brand.dataset.brand=m.brand;brand.innerHTML=modelLogo(m.brand)||icon('image');brand.setAttribute('aria-hidden','true');
        const name=document.createElement('span');name.className='row-name';name.textContent=m.title;const check=document.createElement('span');check.className='check';check.setAttribute('aria-hidden','true');b.append(brand,name);if(m.freeMode?.state==='supported'){const badge=document.createElement('span');badge.className='free-badge';badge.textContent='可免费';badge.title='当前账号无限通道预检通过；每次提交仍须重新核验权益与队列';b.append(badge);}b.append(check);b.onclick=()=>choose(m);content.append(b);});
      if(!items.length){content.innerHTML='<div class="group-empty">未连接<div><button class="quiet connect-preview">查看连接</button></div></div>';content.querySelector('button').onclick=()=>{setMenu(false);show('settings');settingsDetail('libtv');};}
      $('model-groups').append(section);content.scrollTop=oldScroll[group.key]||0;
    }if(!all('.model-group').length)$('model-groups').innerHTML='<p class="model-empty">没有符合条件的模型</p>';$('model-total').textContent=`${all('.model-row').length} 个模型`;highlight=-1;
  }
  function positionPopover(el,anchor){
    const r=anchor.getBoundingClientRect(),margin=10,gap=7,minTop=62,maxBottom=innerHeight-margin;
    el.style.maxHeight=Math.max(0,maxBottom-minTop)+'px';el.style.overflowY='auto';
    const width=el.offsetWidth,height=el.offsetHeight,above=r.top-minTop-gap,below=maxBottom-r.bottom-gap;
    el.style.left=Math.max(margin,Math.min(innerWidth-width-margin,r.left))+'px';
    const bar=$('taskbar').getBoundingClientRect(),separate=el===menu&&bar.top-height-gap>=minTop;
    const top=separate?bar.top-height-gap:above>=height||above>below?r.top-height-gap:r.bottom+gap;
    el.style.top=Math.max(minTop,Math.min(top,maxBottom-height))+'px';el.style.transformOrigin=above>below?'20% 100%':'20% 0';
  }
  function revealSelected(){const row=menu.querySelector('[aria-selected=true]');if(!row)return;const list=row.closest('.group-items');list.scrollTop=Math.max(0,row.offsetTop-list.offsetTop-list.clientHeight/2+row.clientHeight/2);}
  function setMenu(next){const at=performance.now();if(next&&(busy||freeChecking)){toast('任务或预检处理中，暂不可切换模型');return;}if(!next&&!menuOpen&&menu.hidden)return;menuOpen=next;$('model-trigger').setAttribute('aria-expanded',String(next));if(next){$('options').hidden=true;$('model-search').value='';renderModels();const wasHidden=menu.hidden;menu.hidden=false;positionPopover(menu,$('model-trigger'));revealSelected();menu.hidden=wasHidden;}appear(menu,next,'model-menu',at);}
  let selectionId=0;async function choose(model){if(busy||freeChecking||$('model-trigger').disabled)return;const token=++selectionId;remember();setMenu(false);$('task-status').textContent='切换中…';$('model-trigger').disabled=true;syncFree();const at=performance.now();await new Promise(r=>setTimeout(r,100));if(token!==selectionId)return;if(failNext){failNext=false;toast('模拟切换失败，已保留原模型');}else{selected=model;updateSelection();}$('model-trigger').disabled=busy;syncFree();$('task-status').textContent='已就绪';metrics.push({operation:'mock-selection-ack',completeMs:performance.now()-at,simulated:true});}
  for(const button of all('[data-model-filter]'))button.onclick=()=>{onlyFree=button.dataset.modelFilter==='free';all('[data-model-filter]').forEach(b=>b.setAttribute('aria-pressed',String(b===button)));renderModels();positionPopover(menu,$('model-trigger'));};
  $('model-trigger').onclick=()=>setMenu(!menuOpen);$('model-close').onclick=()=>setMenu(false);$('model-search').oninput=()=>{renderModels();positionPopover(menu,$('model-trigger'));};
  function menuKey(e){if(e.isComposing)return;if(e.key==='Escape'){e.preventDefault();setMenu(false);$('model-trigger').focus({preventScroll:true});return;}if(e.target===$('model-search')&&!['ArrowDown','ArrowUp','Enter'].includes(e.key))return;
    if(['ArrowDown','ArrowUp','Enter'].includes(e.key)){e.preventDefault();if(!menuOpen){setMenu(true);return;}const rows=all('.model-row:not(:disabled)',menu);if(!rows.length)return;if(e.key==='Enter'&&highlight>=0){rows[highlight].click();return;}highlight=(highlight+(e.key==='ArrowUp'?-1:1)+rows.length)%rows.length;rows.forEach((r,i)=>r.classList.toggle('keyboard',i===highlight));rows[highlight].scrollIntoView({block:'nearest'});}}
  $('model-trigger').onkeydown=menuKey;$('model-search').onkeydown=menuKey;
  document.addEventListener('pointerdown',e=>{if(window.reviewLayers?.owns(e.target))return;if(menuOpen&&!menu.contains(e.target)&&!$('model-trigger').contains(e.target))setMenu(false);for(const [id,trigger] of [['options','quantity'],['reasoning-menu','reasoning']])if(!$(id).hidden&&!$(id).contains(e.target)&&!$(trigger).contains(e.target))appear($(id),false,id);});
  $('quantity').onclick=()=>{if(busy)return;const el=$('options'),next=el.hidden||el.inert;if(next){const wasHidden=el.hidden;el.hidden=false;positionPopover(el,$('quantity'));el.hidden=wasHidden;}appear(el,next,'options');};
  all('#counts button').forEach(b=>b.onclick=()=>{count=Number(b.dataset.count);syncOptions();remember();});for(const id of ['size','ratio'])$(id).onchange=()=>{syncOptions();remember();};
  function setBusy(next,smart=false){busy=next;$('generate').textContent=next?'停止':'生成';$('generate').setAttribute('aria-label',next?'停止生成（模拟）':'生成（模拟）');for(const id of ['model-trigger','quantity','outpaint'])$(id).disabled=next||freeChecking;syncFree();$('task-status').textContent=next?(smart?'智能扩图 · 3 张 · 演示状态':'正在生成 · 1 / '+count+' · 演示状态'):'已就绪';document.querySelector('.progress').hidden=!next;if(next&&menuOpen)setMenu(false);}
  $('simulate').onclick=()=>{if(!freeChecking)setBusy(!busy);};$('generate').onclick=()=>simulateRequest();$('outpaint').onclick=()=>simulateRequest(true);
  let heightMotion;function setCompact(next){const el=$('taskbar'),start=el.getBoundingClientRect().height;compact=next;if(heightMotion)heightMotion.cancel();el.classList.toggle('compact',next);const end=el.getBoundingClientRect().height;$('collapse').textContent=next?'展开':'收起';const now=performance.now(),record={operation:'taskbar-height',compact:next,eventAt:now,stateMs:performance.now()-now};metrics.push(record);
    heightMotion=el.animate([{height:start+'px'},{height:end+'px'}],{duration:reduced()?0:160,easing:'cubic-bezier(.2,.7,.2,1)'});heightMotion.finished.then(()=>{record.completeMs=performance.now()-now;record.finalHeight=el.getBoundingClientRect().height;},()=>{record.cancelled=true;record.interruptedMs=performance.now()-now;});if(menuOpen)positionPopover(menu,$('model-trigger'));
  }
  $('collapse').onclick=()=>setCompact(!compact);$('prompt').onfocus=()=>{if(compact)setCompact(false);};$('expand-input').onclick=()=>{$('taskbar').classList.toggle('expanded-input');};$('narrow').onclick=()=>{$('taskbar-anchor').style.maxWidth=$('taskbar-anchor').style.maxWidth?'':'440px';if(menuOpen)positionPopover(menu,$('model-trigger'));};
  $('clear').onclick=()=>{$('prompt').value='';all('.thumb').forEach(b=>b.hidden=true);toast('已清空预览草稿与参考图');};$('pin').onclick=()=>{$('pin').setAttribute('aria-pressed',String($('pin').getAttribute('aria-pressed')!=='true'));};$('mode').onclick=()=>{mode=mode==='direct'?'codex':'direct';$('mode').querySelector('span').textContent=mode==='direct'?'直接生图':'智能生图';};
  all('.mention').forEach((e,i)=>{const insert=ev=>{ev.stopPropagation();$('prompt').value+=' 图'+(i+1);$('prompt').focus();};e.onclick=insert;e.onkeydown=ev=>{if(ev.key==='Enter')insert(ev);};});
  function show(next){window.reviewLayers?.closeAll(false);if(!$('lightbox').hidden)closeLightbox();setMenu(false);clearTimeout(toastTimer);$('toast').hidden=true;for(const id of ['options','reasoning-menu'])$(id).hidden=true;view=next;all('.view').forEach(e=>e.classList.toggle('active',e.id===next+'-view'));all('[data-view]').forEach(b=>b.setAttribute('aria-current',b.dataset.view===next?'page':'false'));if(next==='settings'){if(window.reviewSubpages)reviewSubpages.settings('connections');else settingsPage('connections');}}
  all('[data-view]').forEach(b=>b.onclick=()=>show(b.dataset.view));all('.back-task').forEach(b=>b.onclick=()=>show('taskbar'));$('settings-open').onclick=()=>show('settings');$('chat-open').onclick=()=>show('chat');$('properties-open').onclick=()=>show('properties');
  const row=(title,note,action)=>`<div class="setting-row"><div><strong>${title}</strong>${note?`<small>${note}</small>`:''}</div><div class="row-actions">${action}</div></div>`;
  const toggle=(label,on)=>`<button class="switch" role="switch" aria-label="${label}" aria-checked="${on}"></button>`;
  const group=(title,contents)=>`<section class="settings-section"><h2>${title}</h2><div class="setting-rows">${contents}</div></section>`;
  const state=text=>`<span class="state">${text}</span>`,details=id=>`<button class="quiet detail" data-detail="${id}" aria-label="查看${id}连接详情">详情 <i class="chevron right"></i></button>`;
  function settingsPage(page){all('[data-setting]').forEach(b=>b.setAttribute('aria-current',b.dataset.setting===page?'page':'false'));let title='',note='',body='';
    if(page==='connections'){title='模型与连接';note='连接状态与模型目录分开显示。';body=group('通过 DesignFlow',row('即梦','4 个模型',state('快照：已连接')+details('dreamina'))+row('LibTV','连接后读取模型',state('快照：未连接')+details('libtv'))+row('云端 API','直接连接现有接口',state('目录已读取')+details('api')))+group('独立渠道',row('Flowith','17 个模型 · 固定账号 · 不固定画布',state('目录已读取')+details('flowith')))+`<p class="inline-notice">此处是已读取目录的隔离快照，不代表实时连接。生成数量与尺寸仍在任务栏直接调整。</p>`;}
    if(page==='save'){title='保存与启动';note='结果位置与启动行为。';body=group('结果',row('保存到“结果”目录','保持原尺寸图片',toggle('保存结果',true))+row('结果目录','D:\\PS生成插件缓存文件','<button class="quiet mock-only">更改…</button>'))+group('启动',row('跟随 Photoshop 启动','在 PS 打开后显示任务栏',toggle('跟随启动',true))+row('保留未发送草稿','重新打开后继续编辑',toggle('保留草稿',true)));}
    if(page==='updates'){title='更新';note='安装与更新不会在本预览中执行。';body=group('当前版本',row('AI Fill 0.3.108','当前安装版保持原样','<button class="quiet mock-only">检查更新</button>')+row('DesignFlow','兼容能力在连接时重新读取','<span class="state">快照 0.7.22</span>'))+group('更新行为',row('发现新版时提醒','不自动重启 Photoshop',toggle('更新提醒',true)));}
    if(page==='advanced'){title='高级';note='不常用的行为与诊断。';body=group('交互',row('遵循系统减少动态效果','本预览已自动读取系统偏好',toggle('减少动态效果',reduced()))+row('诊断','查看连接和任务状态','<button class="quiet mock-only">查看…</button>'))+group('原有配置',row('额外请求参数','随实际渠道能力生效','<button class="quiet detail" data-detail="parameters">编辑…</button>'));}
    $('settings-content').innerHTML=`<h1>${title}</h1><p class="page-note">${note}</p>${body}`;settingsEvents();
  }
  function settingsEvents(){all('.detail',$('settings-content')).forEach(b=>b.onclick=()=>settingsDetail(b.dataset.detail));all('.switch',$('settings-content')).forEach(b=>b.onclick=()=>b.setAttribute('aria-checked',String(b.getAttribute('aria-checked')!=='true')));all('.mock-only').forEach(b=>b.onclick=()=>toast('此入口仅展示，不执行系统操作'));}
  function settingsDetail(key){if(window.reviewSubpages){window.reviewSubpages.detail(key);return;}const g=getGroup(key),name=g?.name||'额外请求参数';$('settings-content').innerHTML=`<button class="breadcrumb" id="settings-back">${icon('back')}模型与连接</button><h1>${name}</h1><p class="page-note">${key==='flowith'?'独立 Flowith 服务，继续保留原有账号绑定。':key==='parameters'?'沿用现有高级功能。':'通过 DesignFlow 连接，不另存同一份 API。'}</p>`+group('连接',row(key==='flowith'?'本机账号服务':'连接状态','仅展示快照信息',state(key==='libtv'?'未连接':'目录已读取'))+row('可用模型',`${reviewCatalogue.filter(m=>m.channel===key).length} 个`,'<button class="quiet mock-only">刷新目录</button>'))+(key==='flowith'?group('提交保护',row('只使用免积分通道','不回退到扣积分提交',toggle('只用免积分',true))+row('画布','使用官方会话默认，不固定绑定',state('未绑定'))):group('目录与兼容',row('接口版本','连接与重连时重新核对',state('0.7.22 快照'))+row('任务恢复','只查询既有任务，不重新提交',state('保留现有行为'))));$('settings-back').onclick=()=>settingsPage('connections');settingsEvents();}
  all('[data-setting]').forEach(b=>b.onclick=()=>settingsPage(b.dataset.setting));$('save-settings').onclick=()=>{$('save-status').textContent='已保存到当前预览 · 不修改插件配置';};
  $('theme').onclick=()=>document.documentElement.dataset.theme=document.documentElement.dataset.theme==='dark'?'light':'dark';
  $('chat-search').oninput=()=>all('.conversation').forEach(b=>b.hidden=!b.textContent.includes($('chat-search').value));all('.conversation').forEach(b=>b.onclick=()=>{all('.conversation').forEach(x=>x.classList.toggle('selected',x===b));$('chat-title').textContent=b.querySelector('strong').textContent;});$('new-chat').onclick=()=>{$('chat-title').textContent='新对话';$('messages').replaceChildren();$('chat-input').focus();};
  $('chat-send').onclick=()=>{if(!$('chat-input').value.trim())return;const msg=document.createElement('div');msg.className='message user';msg.textContent=$('chat-input').value;$('messages').append(msg);$('chat-input').value='';toast('仅添加到预览，不向 Codex 发送');};
  $('use-prompt').onclick=()=>{$('prompt').value='保持锅具结构不变，沿曲面整理金属反射，保留拉丝纹理与自然光。';show('taskbar');};$('chat-generate').onclick=()=>{show('taskbar');setBusy(true);};$('skill').onclick=()=>toast('技能沿用当前对话 · 这里只演示入口反馈');
  $('reasoning').onclick=()=>{const el=$('reasoning-menu'),next=el.hidden||el.inert,wasHidden=el.hidden;el.hidden=false;positionPopover(el,$('reasoning'));el.hidden=wasHidden;appear(el,next,'reasoning');};all('#efforts button').forEach(b=>b.onclick=()=>{all('#efforts button').forEach(x=>x.setAttribute('aria-pressed',String(x===b)));$('reasoning').querySelector('span').textContent=b.textContent;appear($('reasoning-menu'),false,'reasoning');});
  $('des-toggle').onclick=()=>{$('des-shell').hidden=!$('des-shell').hidden;};$('des-close').onclick=()=>$('des-shell').hidden=true;
  let zoom=1,lastPreviewFocus;function lightbox(src){window.reviewLayers?.closeAll(false);lastPreviewFocus=document.activeElement;zoom=1;$('lightbox-image').src=src;$('lightbox-image').classList.remove('actual');$('lightbox-image').style.width='';$('lightbox').hidden=false;$('lightbox-close').focus({preventScroll:true});}function closeLightbox(){$('lightbox').hidden=true;lastPreviewFocus?.focus({preventScroll:true});}
  all('.thumb').forEach(b=>b.ondblclick=()=>lightbox(b.querySelector('img').src));$('preview-full').onclick=()=>lightbox('assets/scene.png');$('lightbox-close').onclick=closeLightbox;
  $('zoom-fit').onclick=()=>{zoom=1;$('lightbox-image').classList.remove('actual');$('lightbox-image').style.width='';};for(const [id,delta] of [['zoom-in',.25],['zoom-out',-.25]])$(id).onclick=()=>{zoom=Math.max(.25,Math.min(3,zoom+delta));$('lightbox-image').classList.add('actual');$('lightbox-image').style.width= Math.round(650*zoom)+'px';};
  all('.variants button').forEach((b,i)=>b.onclick=()=>{all('.variants button').forEach(x=>x.setAttribute('aria-pressed',String(x===b)));$('variant-label').textContent=`方案 ${i+1} / 4`;});
  document.addEventListener('keydown',e=>{if(e.isComposing)return;if(e.key==='Tab'&&!$('lightbox').hidden){const buttons=all('button:not([disabled])',$('lightbox')),first=buttons[0],last=buttons.at(-1);if(e.shiftKey&&document.activeElement===first){e.preventDefault();last.focus();}else if(!e.shiftKey&&document.activeElement===last){e.preventDefault();first.focus();}return;}if(e.key!=='Escape')return;if(!$('lightbox').hidden){closeLightbox();return;}if(menuOpen){setMenu(false);return;}for(const id of ['options','reasoning-menu'])if(!$(id).hidden){appear($(id),false,id);return;}if(view!=='taskbar')show('taskbar');});
  all('.icon:not([id]):not(.back-task):not(.thumb)').forEach(b=>{if(!b.onclick)b.onclick=()=>toast('预览仅展示此操作反馈，不调用系统功能');});
  window.addEventListener('resize',()=>{if(menuOpen)positionPopover(menu,$('model-trigger'));for(const [id,trigger] of [['options','quantity'],['reasoning-menu','reasoning']])if(!$(id).hidden&&!$(id).inert)positionPopover($(id),$(trigger));});
  const workspace = $('workspace'), taskbar = $('taskbar'), anchor = $('taskbar-anchor');
  const offsets = new Map();
  let drag;

  function dragBounds(element) {
    const parent = workspace.getBoundingClientRect(), rect = element.getBoundingClientRect();
    const { x = 0, y = 0 } = offsets.get(element) || {};
    const left = rect.left - x, top = rect.top - y;
    return {
      minX: parent.left - left, maxX: Math.max(parent.left, parent.right - rect.width) - left,
      minY: parent.top - top, maxY: Math.max(parent.top, parent.bottom - rect.height) - top
    };
  }

  function placeWindow(element, bounds, x, y) {
    x = Math.min(bounds.maxX, Math.max(bounds.minX, x));
    y = Math.min(bounds.maxY, Math.max(bounds.minY, y));
    offsets.set(element, { x, y });
    element.style.translate = `${x}px ${y}px`;
  }

  window.aiFillWindowDrag.bind({
    surface: target => {
      if (taskbar.contains(target)) {
        return $('pin').getAttribute('aria-pressed') === 'true' || target.closest('.editor') ? null : taskbar;
      }
      return target.closest('.window .window-head, .chat-sidebar header');
    },
    start: region => {
      const element = region === taskbar ? anchor : region.closest('.window');
      const { x = 0, y = 0 } = offsets.get(element) || {};
      drag = { element, x, y, bounds: dragBounds(element) };
      document.documentElement.classList.add('window-drag-active');
    },
    move: (dx, dy) => placeWindow(drag.element, drag.bounds, drag.x + dx, drag.y + dy),
    end: () => {
      drag = null;
      document.documentElement.classList.remove('window-drag-active');
    }
  });

  const windowSize = new ResizeObserver(() => {
    for (const [element, { x, y }] of offsets) {
      if (!element.getClientRects().length) continue;
      const bounds = dragBounds(element);
      if (drag?.element === element) drag.bounds = bounds;
      placeWindow(element, bounds, x, y);
    }
  });
  for (const element of [workspace, anchor, ...all('.window')]) windowSize.observe(element);
  window.directionReview={metrics,longTasks,show,setMenu,setCompact,setBusy,settingsDetail,choose,toast,icon,icons,appear,positionPopover,lightbox,syncFree,get count(){return count;},get selected(){return {id:selected.id,channel:selected.channel,title:selected.title};},get busy(){return busy;},get menuOpen(){return menuOpen;},get compact(){return compact;},get failNext(){return failNext;},set failNext(v){failNext=v;},get failFreeNext(){return failFreeNext;},set failFreeNext(v){failFreeNext=v;},get freeMode(){return {capability:freeCapability(),enabled:freeEnabled(),checking:freeChecking};},get lastRequest(){return lastRequest;},pending:()=>motions.size,networkSubmissions:0};
  updateSelection();settingsPage('connections');
  const requested=new URLSearchParams(location.search).get('view');if(['settings','chat','properties','compare'].includes(requested))show(requested);if(new URLSearchParams(location.search).get('theme')==='dark')document.documentElement.dataset.theme='dark';
})();
