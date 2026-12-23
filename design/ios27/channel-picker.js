'use strict';
// The original select/change handler remains the route authority.
(() => {
  // Price metadata is display-only. It accepts only explicit image billing
  // fields from the provider catalogue; balances, text-model costs, zero
  // estimates and unqualified estimates remain unknown.
  function priceNumber(value){
    if(!['number','string'].includes(typeof value)||String(value).trim()==='')return null;
    const number=Number(value);return Number.isFinite(number)&&number>0?number:null;
  }
  function priceObject(value){return value&&typeof value==='object'&&!Array.isArray(value)?value:null;}
  function priceBatch(model){
    const capabilities=priceObject(model?.capabilities);
    const value=Number(model?.generationBatchSize||capabilities?.generationBatchSize||model?.pricing?.generationBatchSize||1);
    return Number.isFinite(value)&&value>=1?Math.floor(value):1;
  }
  function priceUnit(value){
    return String(value||'').trim().toLowerCase().replace(/\s+/g,'_');
  }
  function priceInfo(model,channel,context={}){
    const source=String(channel||'unknown'),batch=priceBatch(model||{});
    if(!model)return {state:'unknown',credits:null,batch,source,reason:'模型未提供价格信息'};
    const pricing=priceObject(model.pricing)||priceObject(model.price);
    const candidates=[];
    const push=value=>{const object=priceObject(value);if(object&&!candidates.includes(object))candidates.push(object);};
    const resolution=String(context.resolution||'');
    const mode=String(context.mode||'');
    for(const root of [model,pricing]){
      if(!root)continue;
      for(const key of ['byResolution','pricingByResolution','priceByResolution','bySize','pricingBySize','priceBySize','resolutions','sizes'])push(resolution&&root[key]?.[resolution]);
      for(const key of ['byMode','pricingByMode','priceByMode','modes'])push(mode&&root[key]?.[mode]);
    }
    // Parameter-specific metadata takes precedence over the base catalogue.
    push(model);push(pricing);
    for(const item of candidates){
      const unit=priceUnit(item.priceUnit||item.creditUnit||item.creditsUnit||item.billingUnit||item.unit);
      if(item.free===true||item.isFree===true||unit==='free')return {state:'free',credits:null,batch,source,confidence:'directory',reason:'目录明确标记免费'};
      let value=priceNumber(item.creditsPerGroup)??priceNumber(item.groupCredits);
      if(value!==null)return {state:'group',credits:value,batch,source,confidence:'exact',reason:'目录明确提供组价'};
      value=priceNumber(item.creditsPerImage)??priceNumber(item.creditCostPerImage);
      if(value!==null)return {state:'image',credits:value,batch,source,confidence:'exact',reason:'目录明确提供图片单价'};
      value=priceNumber(item.creditCost);
      if(value!==null&&(unit==='image'||unit==='per_image'||unit==='per-image'||unit==='张'))return {state:'image',credits:value,batch,source,confidence:'exact',reason:'目录明确标注图片单价'};
      if(value!==null&&(unit==='group'||unit==='per_group'||unit==='per-group'||unit==='组'))return {state:'group',credits:value,batch,source,confidence:'exact',reason:'目录明确标注组价'};
      value=priceNumber(item.estimatedCredits);
      const estimateUnit=priceUnit(item.estimatedCreditsUnit||item.estimateUnit);
      const scope=priceUnit(item.estimateScope||item.pricingScope||item.priceScope);
      if(value!==null&&estimateUnit==='image')return {state:'image',credits:value,batch,source,confidence:scope==='request'||scope==='preflight'?'estimate':'exact',reason:scope==='request'||scope==='preflight'?'当前请求的官方费用预检':'图片预检明确标注单价'};
      if(value!==null&&estimateUnit==='group')return {state:'group',credits:value,batch,source,confidence:scope==='request'||scope==='preflight'?'estimate':'exact',reason:scope==='request'||scope==='preflight'?'当前请求的官方费用预检':'图片预检明确标注组价'};
      // Flowith models --full exposes creditCost as a task-level catalogue
      // reference. It is useful in the picker, but is not a size-specific
      // quote. Normalized root metadata already identifies this channel.
      if(channel==='flowith'&&(item===model||item.catalogReference===true||item.pricingSource==='flowith-models'||item.priceSource==='flowith-models')){
        value=priceNumber(item.creditCost||item.directoryCreditCost||item.estimatedCredits);
        if(value!==null)return {state:'group',credits:value,batch,source,confidence:'reference',reason:'Flowith 官方目录任务参考价；提交前以本次预检为准'};
      }
    }
    return {state:'unknown',credits:null,batch,source,reason:'没有可核验的图片单价或组价'};
  }
  // Published CNY per-request fallback for the built-in catalog only. Never convert credits.
  const tariff=Object.freeze({'gemini-nano-banana-3':12,'gemini-nano-banana-2.1':10,'gemini-3-pro-image-preview':12,'gemini-3.1-flash-image-preview':10,'seedream-5.5':13,'seedream-5-pro':13});
  function builtinPrice(id,base,requests=0){
    if(!/^https:\/\/api\.juaihub\.cn(\/v1)?\/?$/i.test((base||'').trim()))return '';
    const cents=tariff[String(id||'').replace(/^(cloud|api):/,'')];if(!Number.isFinite(cents))return '';
    const rate='约¥'+(cents/100).toFixed(2)+'/次';
    return requests>0?rate+' · 本次约 ¥'+(cents*requests/100).toFixed(2):rate;
  }
  function priceDisplay(info,count){
    const amount=Math.max(1,Number(count)||1),batch=info?.batch>0?info.batch:1;
    if(!info||info.state==='unknown')return batch>1?'价格未知 · 每组'+batch+'张':'价格未知';
    if(info.state==='free')return batch>1?'免费 · 每组'+batch+'张':'免费';
    const value=Number(info.credits);if(!Number.isFinite(value)||value<=0)return batch>1?'价格未知 · 每组'+batch+'张':'价格未知';
    const format=value=>value.toFixed(2).replace(/\.?0+$/,'');
    const number=format(value),total=format(value*amount);
    const prefix=info.confidence==='reference'?'目录参考价 ':info.confidence==='estimate'?'官方估价 ':'';
    const suffix=info.confidence==='reference'?' · 本次约': ' · 本次';
    if(info.state==='group')return prefix+number+' 积分/组 · 每组'+batch+'张'+suffix+total+'积分';
    return prefix+number+' 积分/张'+suffix+total+'积分';
  }
  window.aiFillPricing={builtinPrice,fromModel:priceInfo,display:priceDisplay,batchSize:priceBatch};
  const select=document.getElementById('model');
  if(!select || !document.body.classList.contains('fill-taskbar'))return;
  const names={dreamina:'即梦',libtv:'LibTV',designflow:'DES',flowith:'Flowith'},titles={dreamina:'即梦',libtv:'LibTV',designflow:'DES 模型',flowith:'Flowith',cloud:'API'};
  const states={designflow:{phase:'loading'},flowith:{phase:'loading'}};
  // Channel is authoritative metadata. A model named Seedream in the DES API
  // catalogue is still DES, not a local Dreamina provider.
  function source(value){
    if(value.startsWith('flowith:'))return 'flowith';
    if(!value.startsWith('designflow:'))return value?'cloud':null;
    const model=window.aiFillDesignFlow?.models().find(m=>m.id===value.slice(11));
    return model?.channel==='dreamina'?'dreamina':model?.channel==='libtv'?'libtv':model?.channel==='api'?'designflow':null;
  }
  const label=option=>(option?.label||'选择模型').replace(/\s*·\s*(DES|Flowith)$/,'');
  function brandFor(option,channel){
    if(channel==='dreamina')return 'jimeng';
    if(channel==='libtv')return 'libtv';
    if(channel==='cloud' && option)return window.aiFillSelects?.modelBrand?.(option)||'custom';
    return channel==='flowith'?'flowith':channel==='designflow'?'designflow':'custom';
  }
  const trigger=document.createElement('button');trigger.type='button';trigger.id='channel-model-trigger';
  trigger.setAttribute('aria-haspopup','listbox');trigger.setAttribute('aria-expanded','false');trigger.setAttribute('aria-controls','channel-model-menu');
  trigger.innerHTML='<span class="model-logo" aria-hidden="true"></span><span class="channel-model-name"></span><span class="channel-chevron" aria-hidden="true"></span>';
  select.after(trigger);select.classList.add('channel-model-native');select.tabIndex=-1;select.setAttribute('aria-hidden','true');
  const menu=document.createElement('section');menu.id='channel-model-menu';menu.hidden=true;menu.className='channel-model-menu';
  menu.innerHTML='<div class="channel-search-row"><input id="channel-model-search" type="search" placeholder="搜索模型或渠道…" aria-label="搜索模型或渠道"><button type="button" id="channel-free-filter" aria-pressed="false" title="只显示当前账号、当前数量预检通过的免费模型">只看免费</button><button type="button" id="channel-free-mode" aria-pressed="true" hidden>免费 · 已开启</button><button type="button" id="channel-model-close" aria-label="关闭模型菜单">×</button></div><div class="channel-model-list" id="channel-model-list" role="listbox" aria-label="按渠道选择生成模型"></div><p class="channel-menu-empty" hidden>没有匹配的模型</p><p class="channel-free-notice" role="status" hidden></p>';
  document.body.append(menu);
  const list=menu.querySelector('.channel-model-list'),search=menu.querySelector('input'),empty=menu.querySelector('.channel-menu-empty');
  let active=-1,rows=[],committed=select.value,queued=false,typeahead='',typedAt=0,opening=0,freeOnly=false,viewportOpen=false,closingMenu=false,modeChanging=false;
  function setViewport(open){
    if(viewportOpen===open)return;
    viewportOpen=open;
    if(window.chrome?.webview){
      if(open)menu.style.visibility='hidden';
      chrome.webview.postMessage({id:'channel-model-viewport-'+(open?'open':'close'),command:'model-menu-viewport',data:{open}});
      return true;
    }
    return false;
  }
  // Never infer free status from the name or a zero/absent catalogue price.
  // These IDs only come from account/count-bound read-only live preflights.
  let freeModels=new Set(),freeRequest=0,freeScope='',freeReadInFlight=null;
  const requestedCount=()=>{
    const skill=document.getElementById('workflow')?.value;
    return String(skill==='stainless'?4:window.aiFillProductSkills?.supports(skill)?window.aiFillProductSkills.count(skill):document.getElementById('count').value||'1');
  };
  const capabilityScope=()=>[window.aiFillChannelBridge?.settings().flowithAccountId||'',requestedCount()].join(':');
  const isConfirmedFree=option=>option?.value?.startsWith('flowith:')&&freeModels.has(option.value.slice('flowith:'.length));
  const selectedOption=()=>Array.from(select.options).find(o=>o.value===committed)||select.selectedOptions[0];
  function sync(){
    if(!select.disabled)committed=select.value;
    if(freeScope!==capabilityScope()){freeModels.clear();freeScope=capabilityScope();}
    const skill=document.getElementById('workflow')?.value==='stainless';
    const option=skill?{label:'Seedream 5.0 Pro',value:'designflow:local:dreamina:seedream_5.0_pro'}:selectedOption(),channel=skill?'dreamina':source(committed||'');
    trigger.querySelector('.model-logo').dataset.modelBrand=brandFor(option,channel);
    trigger.querySelector('.channel-model-name').textContent=label(option);
    const cost=document.getElementById('composer-cost');
    if(cost){
      const workflow=document.getElementById('workflow')?.value;
      const amount=skill?4:window.aiFillProductSkills?.supports(workflow)?window.aiFillProductSkills.count(workflow):document.getElementById('count').value;
      const price=priceForOption(option,channel),display=priceDisplay(price,amount);
      const estimate=document.getElementById('composer-estimate');
      const base=window.aiFillChannelBridge?.settings()||{};
      const crop=document.getElementById('generate')?.dataset.crop==='true';
      const id=crop?'gemini-nano-banana-3':base.imageModel,url=crop?'https://api.juaihub.cn/v1':base.baseUrl;
      const rate=crop||(channel==='cloud'&&price.state==='unknown')?builtinPrice(id,url):'';
      if(crop)cost.dataset.cropPrice=rate;
      const total=display.split('本次').pop().replace(/^约/,'');
      const text=rate||(display.includes('本次')?'预计 '+total:display);
      const requests=crop?2:Math.max(1,Number(amount)||1);
      const detail=rate?builtinPrice(id,url,requests):display;
      if(estimate&&estimate.textContent!==detail)estimate.textContent=detail;
      cost.title=rate?(crop?'内置 API · Banana 3 · ':'')+detail+'，以实际计费为准':display;
      if(cost.textContent!==text)cost.textContent=text;
    }
    trigger.dataset.channel=channel;trigger.disabled=select.disabled;
    trigger.setAttribute('aria-label',`${titles[channel]||'选择模型'} · ${label(option)}${skill?'，不锈钢优化 · 固定四种方案，移除技能后恢复原模型':select.disabled?'，任务处理中，暂不可切换':''}`);
    if(document.getElementById('generate')?.dataset.crop==='true'){
      trigger.dataset.channel='cloud';trigger.disabled=true;
      trigger.querySelector('.channel-model-name').textContent='Banana 3';
      trigger.setAttribute('aria-label','扩图 · 内置 API · Banana 3 · 2 张');
    }
    trigger.title=trigger.getAttribute('aria-label');trigger.setAttribute('aria-busy',String(select.disabled&&!skill));
    const freeMode=menu.querySelector('#channel-free-mode'),enabled=window.aiFillChannelBridge?.settings().flowithFreeMode!==false;
    freeMode.hidden=!isConfirmedFree(option);freeMode.disabled=select.disabled||modeChanging;
    freeMode.setAttribute('aria-pressed',String(enabled));freeMode.textContent=enabled?'免费 · 已开启':'免费 · 已关闭';
    let paidMode=menu.querySelector('#channel-paid-mode');
    if(!paidMode){paidMode=document.createElement('button');paidMode.type='button';paidMode.id='channel-paid-mode';freeMode.after(paidMode);paidMode.onclick=()=>setFlowithMode(false);}
    paidMode.hidden=channel!=='flowith'||(isConfirmedFree(option)&&enabled);
    paidMode.disabled=select.disabled||modeChanging||!enabled;
    paidMode.setAttribute('aria-pressed',String(!enabled));
    paidMode.textContent=enabled?'使用积分模式':'积分模式';
    paidMode.title='有免费权益自动免费，无免费自动按官方估价使用积分';
    if(select.disabled)close();else if(!menu.hidden)render();
  }
  function schedule(){if(queued)return;queued=true;queueMicrotask(()=>{queued=false;sync();});}
  new MutationObserver(schedule).observe(select,{subtree:true,childList:true,characterData:true,attributes:true,attributeFilter:['disabled','selected','title']});
  select.addEventListener('change',schedule);
  document.getElementById('workflow')?.addEventListener('change',schedule);
  const direct=id=>id==='cloud'||id.startsWith('backup-');
  function stateFor(channel){
    if(direct(channel))return {phase:'ready',text:'API'};
    const state=states[channel==='flowith'?'flowith':'designflow'];
    if(['dreamina','libtv'].includes(channel)&&state.phase==='ready'){
      const provider=state.providers?.[channel];
      return provider?.connected===true?{phase:'ready',text:'已连接'}:provider?.connected===false?{phase:'disconnected',message:'未连接'}:{phase:'unknown',message:'连接状态未提供'};
    }
    return state;
  }
  function stateText(channel){const s=stateFor(channel);return s.phase==='loading'?'读取中…':s.phase==='error'?'读取失败':s.phase==='ready'?s.text:s.message || '尚未核验';}
  function modelForOption(option,channel){
    if(!option)return null;
    if(option.backupModel)return option.backupModel;
    const value=option.value||'';
    if(channel==='flowith')return (window.aiFillFlowith?.models()||[]).find(model=>model.id===value.replace(/^flowith:/,''))||null;
    if(channel==='dreamina'||channel==='libtv'||channel==='designflow')return (window.aiFillDesignFlow?.models()||[]).find(model=>model.id===value.replace(/^designflow:/,''))||null;
    const catalog=window.aiFillChannelBridge?.settings().apiModelCatalog||[];
    return catalog.find(model=>model.id===value)||null;
  }
  function priceForOption(option,channel){
    const settings=window.aiFillChannelBridge?.settings()||{};
    const model=modelForOption(option,channel),context={resolution:channel==='flowith'?settings.flowithSize:channel==='dreamina'||channel==='libtv'||channel==='designflow'?settings.designflowSize:document.getElementById('resolution')?.value,mode:document.getElementById('mode')?.value};
    if(option?.backupModel)context.resolution='auto';
    const info=window.aiFillPricing.fromModel(model,option?.backupModel?'cloud':channel,context);
    if(isConfirmedFree(option)&&settings.flowithFreeMode!==false)info.state='free';
    return info;
  }
  const channels=document.createElement('nav'),pane=document.createElement('div');
  channels.className='channel-rail';channels.setAttribute('aria-label','模型平台');pane.className='channel-pane';
  list.before(pane);pane.append(channels,list);
  let platform='cloud';
  function render(){
    titles.cloud=window.aiFillChannelBridge?.settings().apiProfileName||'内置 API';
    const previousScroll=list.scrollTop,previousActive=rows[active]?.option.value;
    const groupScroll=Object.fromEntries([...list.querySelectorAll('.channel-group-items')].map(items=>[items.parentElement.dataset.channel,items.scrollTop]));
    const query=search.value.trim().toLocaleLowerCase(),options=Array.from(select.options).filter(o=>!o.hidden&&o.value!=='custom'&&source(o.value)&&(!freeOnly||isConfirmedFree(o)));list.replaceChildren();rows=[];
    const backupIds=[];
    if(!freeOnly)for(const [i,p] of (window.aiFillChannelBridge?.settings().apiProfiles||[]).entries()){
      const id='backup-'+i;backupIds.push(id);titles[id]=p.name;
      for(const m of p.apiModelCatalog||[])if(m.id&&m.protocol)options.push({value:JSON.stringify([p.id,m.protocol,m.id]),label:m.label||m.id,backupChannel:id,profileId:p.id,backupModel:m});
    }
    const externalConnected=c=>{
      const s=stateFor(c);
      return s.phase==='ready' && options.some(o=>source(o.value)===c);
    };
    const hasFlowith=externalConnected('flowith');
    if(!hasFlowith && freeOnly){freeOnly=false;freeFilter.setAttribute('aria-pressed','false');}
    freeFilter.hidden=!hasFlowith;
    const all=['cloud',...backupIds,...['dreamina','libtv','flowith','designflow'].filter(externalConnected)];
    if(!all.includes(platform))platform='cloud';
    const across=!!query||freeOnly;
    channels.hidden=across;
    if(!across){
      const scroll=channels.scrollTop;channels.replaceChildren();
      for(const id of all){
        const tab=document.createElement('button');tab.type='button';tab.dataset.channel=id;tab.textContent=titles[id];
        tab.setAttribute('aria-pressed',String(platform===id));
        tab.title=titles[id];if(!direct(id)){
          const icon=document.createElement('span');icon.className='model-logo';icon.dataset.modelBrand=brandFor(null,id);tab.prepend(icon);
        }
        tab.onclick=()=>{platform=id;render();list.scrollTop=0;search.focus({preventScroll:true});};channels.append(tab);
      }
      const manage=document.createElement('button');manage.type='button';manage.id='manage-platforms';manage.textContent='管理平台';
      manage.onclick=()=>{close();document.getElementById('settings-open').click();document.getElementById('settings-tab-0')?.click();};channels.append(manage);
      channels.scrollTop=scroll;
    }
    for(const channel of across?all:[platform]){
      const group=document.createElement('div');group.className='channel-model-group';group.setAttribute('role','group');group.setAttribute('aria-labelledby','channel-heading-'+channel);
      group.dataset.channel=channel;
      const heading=document.createElement('div');heading.className='channel-group-heading';heading.id='channel-heading-'+channel;
      const title=document.createElement('strong');title.textContent=titles[channel];
      if(channel==='dreamina'||channel==='libtv'){const via=document.createElement('small');via.textContent='通过 DES';title.append(via);}
      if(channel==='libtv'){const logo=document.createElement('span');logo.className='model-logo';logo.dataset.modelBrand='libtv';logo.setAttribute('aria-hidden','true');heading.append(logo);}
      heading.append(title);
      const items=options.filter(o=>(o.backupChannel||source(o.value))===channel&&(!query||(titles[channel]+' '+label(o)).toLocaleLowerCase().includes(query)));
      const groupState=stateFor(channel),status=document.createElement('span');status.textContent=groupState.phase==='disconnected'?'未连接':items.length?items.length+' 个':channel==='cloud'?'':stateText(channel);status.title=channel==='cloud'?'':groupState.message||status.textContent;heading.append(status);
      group.append(heading);
      const content=document.createElement('div');content.className='channel-group-items';group.append(content);
      for(const option of items){
        const providerState=stateFor(channel);
        const disconnected=providerState.phase==='disconnected';
        const row=document.createElement('button');row.type='button';row.className='channel-model-option';row.tabIndex=-1;row.id='channel-model-option-'+rows.length;row.dataset.model=option.value;row.setAttribute('role','option');row.setAttribute('aria-selected',String(option.value===committed));row.disabled=option.disabled||disconnected;
        const brand=document.createElement('span');brand.className='model-logo';brand.setAttribute('aria-hidden','true');brand.dataset.modelBrand=brandFor(option,channel);if(channel==='cloud')brand.hidden=true;
        const text=document.createElement('span');text.className='channel-option-text';const name=document.createElement('span');name.textContent=label(option);text.append(name);
        const price=priceForOption(option,channel);const priceLabel=document.createElement('small');priceLabel.className='channel-price channel-price-'+price.state;priceLabel.textContent=window.aiFillPricing.display(price,document.getElementById('count')?.value||1);if(channel==='cloud'&&price.state==='unknown')priceLabel.textContent=builtinPrice(option.value,window.aiFillChannelBridge?.settings()?.baseUrl)||priceLabel.textContent;priceLabel.title=priceLabel.textContent.startsWith('约¥')?'本地参考单价，以平台实际计费为准':price.reason;text.append(priceLabel);row.dataset.priceState=price.state;row.dataset.priceSource=price.source;
        if(isConfirmedFree(option)){const badge=document.createElement('small');badge.className='channel-free-badge';badge.textContent='可免费';badge.title='近期账号绑定预检通过；提交时仍会实时核验';text.append(badge);}
        if(option.disabled&&option.title){const reason=document.createElement('small');reason.textContent=option.title;text.append(reason);}
        if(disconnected){const reason=document.createElement('small');reason.textContent='未连接';text.append(reason);row.title='LibTV 未连接，连接后才能选择此模型';}
        const check=document.createElement('span');check.className='channel-option-check';check.setAttribute('aria-hidden','true');
        if(across&&!direct(channel))row.append(brand);row.append(text,check);row.title=disconnected?`${titles[channel]} 未连接，连接后才能选择此模型`:option.title||`${titles[channel]} · ${label(option)}`;
        const index=rows.length;row.onclick=()=>choose(index);row.onpointermove=()=>{if(!row.disabled&&active!==index)highlight(index,false);};content.append(row);rows.push({row,option});
      }
      if(channel==='designflow'&&!items.length)continue;
      if(!items.length&&!query&&!freeOnly){
        const s=stateFor(channel),notice=document.createElement('p');notice.className='channel-group-note';notice.textContent=channel==='cloud'?'暂无可用模型。':s.phase==='loading'?'正在读取模型目录…':s.phase==='error'?(s.message||'目录读取失败，请检查连接。'):s.phase==='disconnected'?'未连接，连接后显示可用模型。':'暂无可用模型。';content.append(notice);
      }
      if(items.length||(!query&&!freeOnly)){
        if(channel!=='cloud'&&['error','disconnected'].includes(stateFor(channel).phase)){
          const connect=document.createElement('button');connect.type='button';connect.className='channel-connect';connect.textContent='查看连接';connect.onclick=()=>{close();document.getElementById('settings-open').click();document.getElementById('settings-tab-0')?.click();document.getElementById('settings-provider-'+channel)?.click();};content.append(connect);
        }
        list.append(group);content.scrollTop=groupScroll[channel]||0;
      }
    }
    empty.hidden=rows.length!==0||!across;empty.textContent=freeOnly&&!query?'当前没有已核验的免费模型':'没有匹配的模型';active=rows.findIndex(r=>r.option.value===previousActive&&!r.row.disabled);if(active<0)active=rows.findIndex(r=>r.option.value===committed&&!r.row.disabled);if(active<0)active=rows.findIndex(r=>!r.row.disabled);highlight(active,false);position();list.scrollTop=previousScroll;
  }
  function reveal(row,includeHeading=false){
    if(!row||menu.hidden)return;
    row.scrollIntoView({block:'nearest'});
  }
  function highlight(index,scroll=true){active=index;rows.forEach((r,i)=>r.row.classList.toggle('is-highlighted',i===index));
    const row=rows[index]?.row;for(const el of [trigger,search]){if(row)el.setAttribute('aria-activedescendant',row.id);else el.removeAttribute('aria-activedescendant');}
    if(scroll&&row)reveal(row,true);
  }
  function position(){
    if(menu.hidden)return;const rect=trigger.getBoundingClientRect(),margin=8,gap=6;
    menu.style.width=Math.min(innerWidth>=390?532:304,innerWidth-2*margin)+'px';
    const above=rect.top-margin-gap,below=innerHeight-rect.bottom-margin-gap,space=Math.max(above,below);
    // The host window can be only 170px tall. Keep enough room for a group
    // title and one model row, using a slight overlay over the taskbar when
    // necessary instead of clipping the title at the viewport edge.
    // Measure the actual chrome and rows, including optional free badges and
    // disabled reasons. At the 170px host minimum the entire available 154px
    // is used; a fixed 112px minimum cannot hold header + title + one row.
    const chromeHeight=menu.querySelector('.channel-search-row').offsetHeight;
    const notice=menu.querySelector('.channel-free-notice');
    const noticeHeight=notice.hidden?0:notice.offsetHeight+6;
    const groupHeading=Math.max(24,...[...list.querySelectorAll('.channel-group-heading')].map(e=>e.offsetHeight));
    const rowHeight=Math.max(34,...[...list.querySelectorAll('.channel-model-option')].map(e=>e.offsetHeight));
    const minimumHeight=chromeHeight+14+groupHeading+10+rowHeight+noticeHeight;
    const available=innerHeight-2*margin;
    // This portal is hosted in the temporary expanded viewport. Its height is
    // independent of the compact composer; use the available work area so a
    // 170px taskbar still shows channel headings and a useful list.
    const height=Math.min(560,available,Math.max(minimumHeight,space));
    menu.style.maxHeight=height+'px';
    const listRoom=Math.max(0,height-chromeHeight-14-noticeHeight);
    pane.style.height=Math.max(0,Math.min(410,listRoom))+'px';
    menu.style.left=Math.max(margin,Math.min(innerWidth-menu.offsetWidth-margin,rect.left))+'px';
    const naturalTop=below>=above?rect.bottom+gap:rect.top-menu.offsetHeight-gap;
    menu.style.top=Math.max(margin,Math.min(innerHeight-menu.offsetHeight-margin,naturalTop))+'px';
  }
  function finishClose(){closingMenu=false;menu.inert=false;menu.hidden=true;menu.style.visibility='';}
  function close(){
    if(closingMenu || menu.hidden && !viewportOpen)return;
    opening++;window.aiFillMotion?.cancel(menu);
    trigger.setAttribute('aria-expanded','false');trigger.removeAttribute('aria-activedescendant');
    // Retire the native menu surface before clearing its browser pixels.
    // Otherwise the old HWND region briefly exposes its opaque background.
    closingMenu=true;menu.inert=true;
    if(!setViewport(false))finishClose();
  }
  function open(){if(trigger.disabled)return;if(!menu.hidden&&!closingMenu){close();return;}closingMenu=false;menu.inert=false;window.aiFillSelects?.close();window.aiFillLayout?.closeOptions();const awaitingHost=setViewport(true);platform=source(committed)||'cloud';search.value='';menu.hidden=false;trigger.setAttribute('aria-expanded','true');render();readFree();
    const ticket=++opening;
    if(!awaitingHost)menu.style.visibility='';
    requestAnimationFrame(()=>{if(ticket!==opening||menu.hidden)return;if(!awaitingHost)layoutMenu(true);});
  }
  function layoutMenu(animate){
    if(menu.hidden)return;menu.style.visibility='';position();
    const selected=rows.findIndex(r=>r.option.value===committed&&!r.row.disabled);
    if(selected>=0){highlight(selected,false);reveal(rows[selected].row,true);}
    menu.style.transformOrigin=menu.getBoundingClientRect().bottom<=trigger.getBoundingClientRect().top?'50% 100%':'50% 0';
    if(animate)window.aiFillMotion?.animate(menu,[{opacity:.65,transform:'translateY(2px) scale(.985)'},{opacity:1,transform:'none'}],130);
  }
  function choose(index){const item=rows[index];if(!item||item.row.disabled||select.disabled)return;close();trigger.focus({preventScroll:true});
    if(item.option.backupModel){const o=item.option;window.aiFillChannelBridge.switchProviderModel(o.profileId,o.backupModel.id,o.backupModel.protocol);return;}
    if(select.value===item.option.value)return;
    select.value=item.option.value;select.dispatchEvent(new Event('input',{bubbles:true}));select.dispatchEvent(new Event('change',{bubbles:true}));sync();
  }
  trigger.onclick=open;search.oninput=render;
  document.getElementById('count').addEventListener('change',()=>{if(freeScope!==capabilityScope()){freeModels.clear();freeScope=capabilityScope();sync();if(!menu.hidden)readFree();}else if(!menu.hidden)render();});
  document.addEventListener('change',event=>{if(['resolution','mode','flowith-size','flowith-aspect','des-aspect'].includes(event.target.id)){sync();if(!menu.hidden)render();}});
  const freeFilter=menu.querySelector('#channel-free-filter');
  freeFilter.onclick=()=>{freeOnly=!freeOnly;freeFilter.setAttribute('aria-pressed',String(freeOnly));render();};
  async function readFree(){
    if(!window.aiFillFlowith?.freeCapabilities)return;
    const notice=menu.querySelector('.channel-free-notice');
    const settings=window.aiFillChannelBridge?.settings()||{};
    const isFlowithActive=(settings.generationChannel||'api')==='flowith' || source(committed)==='flowith';
    if(!settings.flowithAccountId){
      freeModels.clear();
      if(freeOnly){notice.textContent='请先在管理平台连接 Flowith 账号以筛选免费模型。';notice.hidden=false;}
      else{notice.textContent='';notice.hidden=true;}
      sync();return;
    }
    const count=requestedCount(),scope=capabilityScope();
    if(freeReadInFlight?.scope===scope)return freeReadInFlight.promise;
    const ticket=++freeRequest;
    if(freeScope!==scope){freeModels.clear();freeScope=scope;sync();}
    freeFilter.disabled=true;
    // A new read supersedes the previous failure text immediately. The result
    // below decides whether a fresh status should remain visible.
    notice.hidden=true;notice.textContent='';
    const promise=(async()=>{
      try{
        const state=await window.aiFillFlowith.freeCapabilities(count);
        if(ticket!==freeRequest||scope!==capabilityScope())return;
        if(state.error&&!state.checking){
          freeModels.clear();
          if(isFlowithActive||freeOnly){notice.textContent=state.error;notice.hidden=false;}
          else{notice.textContent='';notice.hidden=true;}
        } else freeModels=new Set(state.models||[]);
        freeFilter.title=state.checking?'正在按当前账号与数量核验免费资格':`当前账号 · ${state.count} 张 · ${state.checkedAt||'正在核验'}；提交时仍实时复查`;
        if(state.checking){
          if(isFlowithActive||freeOnly){notice.textContent='正在核验当前账号的免费资格…';notice.hidden=false;}
          window.setTimeout(()=>{if(!menu.hidden&&scope===capabilityScope())readFree();},1800);
        } else if(!state.error) {
          // Clear a prior failed toggle/read message after a successful retry.
          notice.textContent='';notice.hidden=true;
        }
        sync();
      } catch(error){
        if(ticket!==freeRequest)return;
        freeModels.clear();
        if(isFlowithActive||freeOnly){notice.textContent='免费资格读取失败，请检查 Flowith 连接。';notice.hidden=false;}
        else{notice.textContent='';notice.hidden=true;}
        sync();
      } finally {
        if(ticket===freeRequest){freeFilter.disabled=false;position();}
        if(freeReadInFlight?.promise===promise)freeReadInFlight=null;
      }
    })();
    freeReadInFlight={scope,promise};
    return promise;
  }
  async function setFlowithMode(enabled){
    if(modeChanging||select.disabled||source(committed)!=='flowith')return;
    modeChanging=true;
    const bridge=window.aiFillChannelBridge;
    menu.querySelector('#channel-free-mode').disabled=true;menu.querySelector('#channel-paid-mode').disabled=true;
    try{const next=await bridge.request('flowith-free-mode',{enabled});bridge.acceptSettings(next);const notice=menu.querySelector('.channel-free-notice');notice.textContent='';notice.hidden=true;bridge.reportStatus(enabled?'免费模式已开启，逐张提交前会再次核验':'积分模式已选择，按本次官方估价提交');}
    catch(error){bridge.reportStatus(error.message);const notice=menu.querySelector('.channel-free-notice');notice.textContent=error.message;notice.hidden=false;}
    finally{modeChanging=false;sync();}
  }
  menu.querySelector('#channel-free-mode').onclick=()=>setFlowithMode(window.aiFillChannelBridge.settings().flowithFreeMode===false);
  menu.querySelector('#channel-model-close').onclick=()=>{close();trigger.focus({preventScroll:true});};
  function key(event){
    if(event.isComposing)return;
    // Search is a text editor: preserve Home/End (including Shift selection).
    if(event.target===search&&['Home','End'].includes(event.key))return;
    if(event.key==='Escape'&&!menu.hidden){event.preventDefault();event.stopPropagation();close();trigger.focus({preventScroll:true});return;}
    if(event.key==='Tab'){close();return;}
    if(['ArrowDown','ArrowUp','Home','End','Enter',' '].includes(event.key)&&!(event.target===search&&event.key===' ')){
      event.preventDefault();event.stopPropagation();if(menu.hidden){open();return;}if(event.key==='Enter'||event.key===' '){choose(active);return;}
      const enabled=rows.map((r,i)=>r.row.disabled?-1:i).filter(i=>i>=0);if(!enabled.length)return;
      const next=event.key==='Home'?enabled[0]:event.key==='End'?enabled.at(-1):enabled[(enabled.indexOf(active)+(event.key==='ArrowUp'?-1:1)+enabled.length)%enabled.length];highlight(next);return;
    }
    if(event.target===trigger&&event.key.length===1&&!event.ctrlKey&&!event.metaKey&&!event.altKey){
      event.preventDefault();if(menu.hidden)open();const now=performance.now();typeahead=now-typedAt>700?event.key:typeahead+event.key;typedAt=now;
      const i=rows.findIndex(r=>!r.row.disabled&&label(r.option).toLocaleLowerCase().startsWith(typeahead.toLocaleLowerCase()));if(i>=0)highlight(i);
    }
  }
  channels.addEventListener('keydown',e=>{if(e.key==='Escape')key(e);});
  trigger.addEventListener('keydown',key);search.addEventListener('keydown',key);
  document.addEventListener('pointerdown',event=>{if(!menu.contains(event.target)&&!trigger.contains(event.target))close();},true);
  window.addEventListener('resize',position);window.addEventListener('blur',close);
  document.addEventListener('channel-menu-viewport-change',event=>{if(closingMenu&&!viewportOpen&&!event.detail?.modelMenuViewportOpen){finishClose();return;}if(viewportOpen&&event.detail?.modelMenuViewportOpen&&!menu.hidden)requestAnimationFrame(()=>layoutMenu(false));});
  function readStates(){states.designflow=window.aiFillDesignFlow?.connectionState?.() || states.designflow;states.flowith=window.aiFillFlowith?.connectionState?.() || states.flowith;schedule();}
  document.addEventListener('channel-catalog-state',readStates);readStates();
  document.addEventListener('taskbar-layout-change',()=>{select.after(trigger);close();});
  window.aiFillChannelPicker={sync,open,close,states};sync();
})();
