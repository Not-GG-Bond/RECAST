'use strict';
(() => {
  const $ = id => document.getElementById(id), bar = document.querySelector('.taskbar');
  if (!bar) return;
  // The native window grows only to give portals drawing room. Report the
  // actual surfaces so its otherwise opaque HWND leaves empty space to PS.
  let surfaceFrame=0,lastSurfaces='';
  function queuePopupSurfaces(){
    if(surfaceFrame)return;
    surfaceFrame=requestAnimationFrame(()=>{
      surfaceFrame=0;
      if(!document.body.classList.contains('options-viewport-expanded')||!window.chrome?.webview)return;
      const surfaces=[...document.querySelectorAll('.taskbar.composer-layout,#channel-model-menu,#taskbar-quantity-panel,#liquid-select-menu,#composer-skills-panel,#reference-mentions,.composer-flyout')].flatMap(element=>{
        if(element.classList.contains('rest-transition-retained'))return [];
        const style=getComputedStyle(element),box=element.getBoundingClientRect();
        if(style.display==='none'||style.visibility==='hidden'||box.width<=0||box.height<=0)return [];
        // Fixed portals animate by transform; use their final layout rectangle
        // rather than shrinking the native hit region to an intermediate frame.
        const fixed=style.position==='fixed';
        return [{x:fixed?element.offsetLeft:box.x,y:fixed?element.offsetTop:box.y,width:fixed?element.offsetWidth:box.width,height:fixed?element.offsetHeight:box.height,radius:parseFloat(style.borderTopLeftRadius)||0}];
      });
      const data={viewportWidth:innerWidth,viewportHeight:innerHeight,surfaces},key=JSON.stringify(data);
      if(surfaces.length&&key!==lastSurfaces){lastSurfaces=key;chrome.webview.postMessage({command:'popup-surfaces',data});}
    });
  }
  new MutationObserver(queuePopupSurfaces).observe(document.body,{subtree:true,childList:true,attributes:true,attributeFilter:['class','style','hidden']});
  window.addEventListener('resize',()=>{lastSurfaces='';queuePopupSurfaces();});
  document.addEventListener('channel-menu-viewport-change',()=>{lastSurfaces='';queuePopupSurfaces();});
  document.querySelector('.input-row').insertBefore($('promptMode'), $('mode'));
  const homes = new Map(); let active = false;
  function node(tag, className, parent) { const element = document.createElement(tag); element.className = className; if (parent) parent.append(element); return element; }
  const top = node('div', 'composer-top'), taskTools = node('div', 'composer-task-tools', top), topActions = node('div', 'composer-top-actions', top), promptModes = node('div', 'composer-prompt-modes'), utilities = node('div', 'composer-utilities');
  // The host owns the hover-only close button outside the WebView bounds.
  const externalClose = node('div', 'composer-external-close', bar);
  const expandEditor = node('button', 'icon', utilities); expandEditor.id = 'editor-expand'; expandEditor.type = 'button'; expandEditor.setAttribute('aria-expanded', 'false'); expandEditor.title = '展开提示词编辑'; expandEditor.setAttribute('aria-label', expandEditor.title);
  expandEditor.innerHTML = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M14 4h6v6M20 4l-7 7M10 20H4v-6M4 20l7-7"/></svg>';
  expandEditor.onclick = () => { closeOptions(); closeSkills(); resizeCommand('editor-toggle'); };
  if (window.chrome && chrome.webview) chrome.webview.addEventListener('message', event => {
    const expanded = typeof event.data.editorExpanded === 'boolean' ? event.data.editorExpanded : event.data.value?.editorExpanded;
    if (typeof expanded !== 'boolean') return;
    expandEditor.setAttribute('aria-expanded', String(expanded)); expandEditor.title = expanded ? '收起，恢复原来的任务栏大小' : '展开提示词编辑'; expandEditor.setAttribute('aria-label', expandEditor.title); document.body.classList.toggle('editor-expanded', expanded);
  });
  const editor = node('div', 'composer-editor'), controls = node('div', 'composer-controls');
  // Display only the completed batch. Late replies cannot replace a newer task.
  const resultBar=node('section','inline-results',controls);resultBar.hidden=true;
  resultBar.setAttribute('aria-label','生成结果');
  const thumbs=node('div','inline-thumbs',resultBar),resultNote=node('span','inline-notice',resultBar);
  resultNote.setAttribute('role','status');
  function resultButton(text,handler){const b=node('button','',resultBar);b.type='button';b.textContent=text;b.onclick=handler;return b;}
  const directory=resultButton('打开目录',()=>$('outputs').click());
  const useResult=resultButton('用这张',()=>{if(guarded){$('place').click();return;}dismissResults();});
  const leaveResult=resultButton('×',dismissResults);leaveResult.setAttribute('aria-label','返回任务栏');
  let displayed='',dismissed='',guarded=false,version=0,selecting=false;
  function dismissResults(){if(displayed==='blocked'){blocked='';onFix=null;fix.hidden=true;directory.hidden=false;document.dispatchEvent(new Event('recast-safety'));}dismissed=displayed;displayed='';version++;resultBar.hidden=true;thumbs.replaceChildren();controls.classList.remove('show-results');}
  // Only a current batch gives the existing result caption an action.
  const properties=node('button','result-link',resultNote);
  properties.id='properties-open';properties.type='button';properties.hidden=true;
  const notice=node('span','',resultNote);
  const propertiesCommand='properties-docked-open';
  properties.onclick=()=>{if(properties.disabled||properties.hidden)return;properties.disabled=true;resizeCommand(propertiesCommand);};
  window.chrome?.webview?.addEventListener('message',({data})=>{
    if(data.id!==`layout-${propertiesCommand}`)return;
    properties.disabled=false;
    if(!data.ok)$('status').textContent=data.error||'属性面板暂时无法打开';
  });
  function noteResult(text,openable=false){
    resultNote.title=openable?'打开属性 · '+text:text;
    properties.hidden=!openable;notice.hidden=openable;
    properties.textContent=openable?text:'';notice.textContent=openable?'':text;
    properties.setAttribute('aria-label',resultNote.title);
  }
  let hasDocument=null,blocked='',onFix=null;
  const fix=resultButton('',()=>onFix?.());fix.hidden=true;fix.id='task-fix';
  function clearBlock(){blocked='';onFix=null;fix.hidden=true;directory.hidden=false;if(displayed==='blocked')dismissResults();}
  function showBlock(reason,text,label,action){
    if(!active||displayed&&displayed!=='blocked')return;
    if(blocked==='unknown'&&reason!=='unknown')return;
    blocked=reason;onFix=action;displayed='blocked';resultBar.hidden=false;controls.classList.add('show-results');
    directory.hidden=useResult.hidden=true;fix.hidden=false;fix.textContent=label;noteResult(text);
    resultBar.insertBefore(fix,leaveResult);document.dispatchEvent(new Event('recast-safety'));
  }
  function manageTaskProvider(channel){
    if($('settings-open').disabled)return;
    $('settings-open').click();$('settings-tab-0').click();
    if(!channel)return;
    const provider=channel==='designflow'?(/libtv/i.test(window.aiFillChannelBridge.settings().designflowModel)?'libtv':'dreamina'):channel==='flowith'?'flowith':'cloud';
    $('settings-provider-'+provider)?.click();
    const control=$(channel==='designflow'?'des-jobs':channel==='flowith'?'flowith-jobs-refresh':'api-responses-refresh');
    if(control){control.click();control.scrollIntoView({block:'center'});}
  }
  let canvasSelection;
  function warn(reason,repair){
    if(reason==='reference')showBlock(reason,'提示词中有已移除的参考图','重新选择',()=>{clearBlock();repair();});
    if(reason==='scope')showBlock(reason,'请先在 PS 中建立选区','修改范围',()=>{
      clearBlock();extra.open=true;if(options.hidden)quantity.click();
      requestAnimationFrame(()=>{scope.focus();scope.scrollIntoView({block:'nearest'});});
    });
    if(reason==='document')showBlock(reason,'等待 Photoshop 画布 · 请先打开文档','打开设置',()=>{$('settings-open').click();});
    if(reason==='model')showBlock(reason,'当前模型不可用，请重新选择','选择模型',()=>{clearBlock();$('channel-model-trigger').click();});
    if(reason==='platform')showBlock(reason,'请选择生成平台','管理平台',()=>manageTaskProvider());
    if(reason==='unknown'){
      const channel=window.aiFillChannelBridge.settings().generationChannel||'api';
      showBlock(reason,'尚未确认结果，请先核对原任务，避免重复计费',channel==='api'?'查本地结果':'查看原任务',()=>manageTaskProvider(channel));
    }
  }
  $('prompt').addEventListener('input',()=>{if(blocked==='reference')clearBlock();});
  for(const id of ['mode','workflow'])$(id).addEventListener('change',()=>{if(blocked==='scope')clearBlock();});
  window.recastSafety={warn,noSelection:()=>canvasSelection===false,blocked:()=>blocked,clear:clearBlock};
  function paintBatch(view,data){
    thumbs.replaceChildren();const selected=view.items.find(i=>i.selected&&!i.pending&&!i.unavailable);
    const missing=Math.max(0,data.batchTotal-view.items.length);
    const partialReason=missing&&data.stage==='partial'&&data.status?String(data.status):'';
    noteResult(partialReason?`已生成 ${view.items.length} / ${data.batchTotal} · ${partialReason}`:missing?`已生成 ${view.items.length} / ${data.batchTotal}`:`方案 ${selected?.number||'–'} / ${data.batchTotal}`,!!selected);
    useResult.disabled=!selected;useResult.textContent='完成';
    for(let n=1;n<=data.batchTotal;n++){
      const item=view.items.find(i=>i.number===n),b=node('button','',thumbs);b.type='button';
      b.disabled=!item||item.pending||item.unavailable;b.setAttribute('aria-pressed',String(!!item?.selected));
      b.title=b.disabled?(partialReason||`方案 ${n} 暂不可用`):`切换到方案 ${n}，关闭后保留`;b.setAttribute('aria-label',b.title);
      if(item?.thumbnail){const image=node('img','',b);image.alt='';image.src=item.thumbnail;}
      node('span','',b).textContent=item?String(n):'未生成';
      b.onclick=async()=>{
        if(selecting||item.selected||b.disabled)return;
        const serial=version;selecting=true;resultBar.inert=true;noteResult('正在切换…');
        try{
          const next=await window.aiFillChannelBridge.request('select-variant',{batchId:view.batchId,resultId:item.id});
          if(serial===version&&next.batchId===view.batchId)paintBatch(next,data);
        }catch(e){if(serial===version)noteResult(e.message);}
        finally{selecting=false;resultBar.inert=false;}
      };
    }
    window.LinkState?.preview(view.batchId,selected);
    thumbs.querySelector('[aria-pressed=true]')?.scrollIntoView({block:'nearest',inline:'nearest'});
  }
  let lastResult=null;
  async function resultState(data){
    lastResult=data;
    if(data.busy || data.pending || data.stage==='complete')clearBlock();
    if(!data.busy&&!data.pending&&data.stage==='error'){
      const message=String(data.status);
      if(/未提交|提交前|尚未发送/.test(message)){if(/模型.*(?:不可用|下架|不存在)/.test(message))warn('model');return;}
      if(/原任务|重复提交|回执未取得|执行结果尚未确认|可能已接单|结果未知|超时|timeout/i.test(message)){warn('unknown');return;}
      if(/模型.*(?:不可用|下架|不存在)/.test(message)){warn('model');return;}
      if(/请先打开.*文档/.test(message)){warn('document');return;}
    }
    if(blocked)return;
    const waiting=!data.busy&&(data.linkReview||data.pending>0||(data.stage==='saved'&&data.placementStopped));
    const ready=!data.busy&&!data.pending&&data.batchId&&data.batchLoaded>0&&data.batchTotal>1&&['complete','partial'].includes(data.stage);
    if(!active||(!waiting&&!ready)){if(displayed)dismissResults();if(data.busy)dismissed='';return;}
    const id=waiting?`wait/${data.batchId}/${!!data.linkReview}/${data.status}/${data.pending}/${data.placementWait}/${data.placementPaused}/${data.placementRunning}/${data.placementQueued}`:`batch/${data.batchId}/${data.batchLoaded}/${data.linkCached||0}/${data.linkSelected||0}/${data.batchFailed||0}`;
    if(id===displayed||id===dismissed)return;
    // Status precedes the select-variant reply. That reply already contains the
    // updated gallery; do not request it twice or replace a newer batch.
    if(selecting&&ready&&displayed.startsWith(`batch/${data.batchId}/`)){
      displayed=id;return;
    }
    const serial=++version;displayed=id;guarded=waiting;
    thumbs.replaceChildren();resultBar.hidden=false;controls.classList.add('show-results');
    useResult.hidden=waiting&&(!!data.linkReview||!data.pending||!data.placementPaused);useResult.disabled=!waiting||!!(data.placementRunning||data.placementQueued);
    if(waiting){noteResult(data.linkReview?'请先核对 PS 中的写入结果':data.pending?window.recastPlacementText(data):data.status);useResult.textContent='重试回填';return;}
    noteResult('正在读取方案…');useResult.textContent='完成';
    try{
      const view=await window.aiFillChannelBridge.request('variants',{batchId:data.batchId});
      if(serial!==version)return;
      if(view?.batchId!==data.batchId||!view.items?.length){dismissResults();return;}
      paintBatch(view,data);
    }catch(e){if(serial===version)noteResult(e.message);}
  }

  const selectionBadge=node('span','composer-selection',editor);selectionBadge.hidden=true;selectionBadge.textContent='选区';selectionBadge.title='只修改当前 Photoshop 选区';
  let cropTool=false;
  const sendTools = node('div', 'composer-send-tools', editor);
  const modelGroup = node('div', 'composer-model-group'), model = node('div', 'composer-model', modelGroup);
  const preference = node('span', 'composer-preference');
  const statusRow = document.querySelector('.status-row');
  // The same live region and retry button serve both layouts. Restore their
  // original position when switching back to classic, just like the controls.
  const statusHome = document.createComment('status-row');
  statusRow.before(statusHome);
  const quantity = node('button', 'composer-quantity', modelGroup);
  quantity.id = 'composer-quantity'; quantity.type = 'button'; quantity.title = '数量与尺寸';
  quantity.setAttribute('aria-haspopup', 'dialog'); quantity.setAttribute('aria-controls', 'taskbar-quantity-panel');
  const quantityText = node('span', '', quantity);
  quantity.append(preference);
  node('span', 'channel-chevron', quantity).setAttribute('aria-hidden', 'true');
  const options = node('div', 'taskbar-quantity-panel', document.body);
  options.id = 'taskbar-quantity-panel'; options.hidden = true; options.setAttribute('role', 'dialog'); options.setAttribute('aria-label', '数量与尺寸');
  const optionRows = ['生成数量', '清晰度', '画幅比例'].map((label, index) => {
    // A label forwards a cancelled drag on the group to its first button.
    const row = node(index === 2 ? 'label' : 'div', 'composer-option-row', options);
    node('span', '', row).textContent = label;
    return row;
  });
  options.prepend(optionRows[1]);
  const sizes=node('div','composer-counts quality-segments',optionRows[1]);
  sizes.setAttribute('role','group');sizes.setAttribute('aria-label','清晰度');
  let sizeKey='';
  function syncSizes(){
    const select=$('resolution');
    const choices=Array.from(select.options).filter(o=>!o.hidden);
    const key=JSON.stringify(choices.map(o=>[o.value,o.label,o.disabled]));
    if(sizeKey!==key){
      sizeKey=key;sizes.replaceChildren();
      for(const o of choices){
        const b=node('button','',sizes);b.type='button';b.value=o.value;
        b.textContent=({auto:'自动',default:'平台默认'})[o.value]||o.value.toUpperCase();b.title=o.label;
        b.onclick=()=>{if(select.disabled||select.value===b.value)return;select.value=b.value;select.dispatchEvent(new Event('change',{bubbles:true}));};
      }
    }
    Array.from(sizes.children).forEach((b,i)=>{b.disabled=select.disabled||choices[i].disabled;b.setAttribute('aria-pressed',String(select.value===b.value));});
    optionRows[1].hidden=!choices.length;
  }
  const counts = node('div', 'composer-counts', optionRows[0]);
  counts.setAttribute('role', 'group'); counts.setAttribute('aria-label', '生成数量');
  const countButtons = Array.from($('count').options, option => {
    const button = node('button', '', counts);
    button.type = 'button'; button.value = option.value; button.textContent = option.value;
    button.setAttribute('aria-label', option.label);
    button.onclick = () => {
      const skill=$('workflow').value;
      if(window.aiFillProductSkills?.supports(skill)){window.aiFillProductSkills.setCount(skill,Number(option.value));sync();return;}
      const select = $('count');
      select.value = option.value;
      select.dispatchEvent(new Event('change', {bubbles:true}));
    };
    return button;
  });
  // Preview while dragging; commit only once, on release inside a segment.
  let scrub = null;
  function segmentAt(event) {
    const r = counts.getBoundingClientRect();
    if (event.clientX < r.left || event.clientX >= r.right || event.clientY < r.top || event.clientY >= r.bottom) return null;
    return countButtons.find(button => !button.disabled && event.clientX <= button.getBoundingClientRect().right) || null;
  }
  function endScrub() {
    if (!scrub) return;
    const id = scrub.id;
    scrub = null;
    counts.removeAttribute('data-preview');
    for (const button of countButtons) button.classList.remove('preview');
    if (counts.hasPointerCapture(id)) counts.releasePointerCapture(id);
  }
  counts.addEventListener('pointerdown', event => {
    if (scrub || !event.isPrimary || event.button !== 0 || !segmentAt(event)) return;
    scrub = {id:event.pointerId, x:event.clientX, y:event.clientY, dragging:false};
  });
  counts.addEventListener('pointermove', event => {
    if (!scrub || event.pointerId !== scrub.id) return;
    if (!event.buttons) { endScrub(); return; }
    if (!scrub.dragging) {
      if (Math.hypot(event.clientX-scrub.x,event.clientY-scrub.y) < 5) return;
      counts.setPointerCapture(scrub.id);
      scrub.dragging = true;
    }
    const target = segmentAt(event);
    counts.toggleAttribute('data-preview', !!target);
    for (const button of countButtons) button.classList.toggle('preview', button === target);
  });
  counts.addEventListener('pointerup', event => {
    if (!scrub || event.pointerId !== scrub.id) return;
    const target = scrub.dragging && segmentAt(event);
    endScrub();
    if (target && !options.inert && !options.hidden) target.click();
  });
  counts.addEventListener('pointercancel', endScrub);
  counts.addEventListener('lostpointercapture', event => { if (event.target === counts) endScrub(); });
  counts.addEventListener('pointerleave', () => { if (!scrub?.dragging) endScrub(); });
  const aspect = node('select', '', optionRows[2]);
  aspect.id = 'composer-aspect'; aspect.setAttribute('aria-label', '画幅比例');
  let aspectValues = [];
  function syncAspect() {
    const config = window.aiFillChannelBridge?.aspect();
    const values = ['auto', ...(config?.values || [])];
    if (values.join() !== aspectValues.join()) {
      aspectValues = values;
      aspect.replaceChildren(...values.map(value => new Option(value === 'auto' ? '自动比例' : value, value)));
    }
    aspect.value = values.includes(config?.value) ? config.value : 'auto';
    aspect.disabled = !!config?.locked || values.length < 2;
    return aspect.value === 'auto' ? '自动比例' : aspect.value;
  }
  aspect.onchange = () => window.aiFillChannelBridge?.setAspect(aspect.value);
  const outpaint = node('button', 'icon', taskTools);
  outpaint.id = 'composer-outpaint'; outpaint.type = 'button'; outpaint.title = '智能扩图';
  outpaint.setAttribute('aria-label', outpaint.title);
  outpaint.onclick = () => { closeOptions(); window.aiFillSmartOutpaint?.run(); };
  const outputSettings=document.getElementById('outputDirectory')?.closest('.settings-card');
  const colorPreset=node('div','settings-detail-row settings-color-preset-row',outputSettings);
  const colorPresetLabel=node('label','',colorPreset);colorPresetLabel.htmlFor='color-preset';colorPresetLabel.textContent='调色预设';
  colorPreset.append($('color-preset'));
  const skills=node('div','composer-skills-panel',document.body);skills.id='composer-skills-panel';skills.hidden=true;skills.setAttribute('role','dialog');skills.setAttribute('aria-label','选择技能');
  const chooseSkill=node('button','skill-choice',skills);chooseSkill.id='stainless-choose';chooseSkill.type='button';node('strong','',chooseSkill).textContent='不锈钢优化';node('span','',chooseSkill).textContent='当前模型 · 镜面反射 / 通透去雾 / 自然平衡 / 高抛光';
  const productChoices=[];
  for(const definition of window.aiFillProductSkills?.definitions() || []){
    if(definition.id==='move-repair')continue;
    const button=node('button','skill-choice',skills);button.id=definition.id+'-choose';button.type='button';
    node('strong','',button).textContent=definition.name;node('span','',button).textContent='当前模型 · 默认 2 张 · '+definition.description;
    button.onclick=()=>setWorkflow(definition.id);productChoices.push([definition.id,button]);
  }
  const customSkillsSlot=node('div','custom-skills-slot',skills);
  function renderCustomSkills(list){
    customSkillsSlot.replaceChildren();
    if(!Array.isArray(list)||!list.length)return;
    for(const item of list){
      const button=node('button','skill-choice custom-skill-choice',customSkillsSlot);button.type='button';
      node('strong','',button).textContent=item.name;
      node('span','',button).textContent='自定义 · 默认 '+(item.count||2)+' 张 · '+(item.description||'自定义提示词');
      button.onclick=()=>{
        setWorkflow('');
        const box=$('prompt');
        if(box){box.value=item.prompt||'';box.dispatchEvent(new Event('input',{bubbles:true}));}
        if(item.count && $('count')){$('count').value=String(item.count);$('count').dispatchEvent(new Event('change',{bubbles:true}));}
        closeSkills();sync();$('prompt')?.focus({preventScroll:true});
      };
    }
  }
  async function refreshCustomSkills(){
    if(!window.aiFillSend)return;
    try{const res=await window.aiFillSend('custom-skills-list',{});if(res&&Array.isArray(res.skills))renderCustomSkills(res.skills);}catch{}
  }
  document.addEventListener('custom-skills-updated',e=>renderCustomSkills(e.detail||[]));
  setTimeout(refreshCustomSkills,1200);
  const chip=node('div','composer-skill-chip',editor);chip.id='stainless-chip';chip.hidden=true;const chipLabel=node('span','',chip);chipLabel.textContent='不锈钢优化';const removeSkill=node('button','',chip);removeSkill.id='stainless-remove';removeSkill.type='button';removeSkill.textContent='×';removeSkill.setAttribute('aria-label','移除不锈钢优化技能');
  function setWorkflow(value){if($('generate').disabled || !$('cancel').hidden)return;$('workflow').value=value==='stainless' || window.aiFillProductSkills?.supports(value)?value:'';$('workflow').dispatchEvent(new Event('change',{bubbles:true}));closeSkills();sync();$('prompt').focus({preventScroll:true});}
  chooseSkill.onclick=()=>setWorkflow('stainless');removeSkill.onclick=()=>setWorkflow('');
  const studioButton=document.createElement('button');
  studioButton.type='button';studioButton.id='layer-studio-open';
  studioButton.title='智能编辑 · 本地选取或云端分层';
  studioButton.setAttribute('aria-label','打开智能编辑');
  taskTools.setAttribute('role','group');taskTools.setAttribute('aria-label','编辑工具');
  for(const [button,label] of [[studioButton,'智能编辑'],[$('skills-open'),'技能'],[$('chat-open'),'创作'],[outpaint,'扩图']]){
    button.dataset.caption=label;
    if(!button.title) button.title=label;
  }
  studioButton.innerHTML='<svg aria-hidden="true" width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="m12 2 10 5-10 5L2 7Z M2 12l10 5 10-5 M2 17l10 5 10-5"/></svg>';
  studioButton.onclick=()=>{closeSkills();window.openLayerStudio();};
  const propertiesToggleButton=document.createElement('button');
  propertiesToggleButton.type='button';propertiesToggleButton.id='properties-panel-toggle';
  propertiesToggleButton.textContent='属性';
  propertiesToggleButton.dataset.caption='属性';
  propertiesToggleButton.title='打开 RECAST 属性 · 切换方案 / 对比原图 / 升 4K';
  propertiesToggleButton.setAttribute('aria-label','打开 RECAST 属性');
  propertiesToggleButton.onclick=()=>{closeSkills();closeOptions();resizeCommand('properties-docked-open');};
  let skillsFrame=0;
  function positionSkills(){
    if(skills.hidden)return;
    const anchor=$('skills-open').getBoundingClientRect(),margin=8,gap=6;
    skills.style.maxHeight=Math.max(0,innerHeight-margin*2)+'px';
    const width=skills.offsetWidth,height=skills.offsetHeight;
    const above=anchor.top-gap-margin,below=innerHeight-anchor.bottom-gap-margin;
    const top=above>=height || above>=below?anchor.top-gap-height:anchor.bottom+gap;
    const left=Math.max(margin,Math.min(anchor.left,innerWidth-width-margin));
    const y=Math.max(margin,Math.min(top,innerHeight-height-margin));
    if(skills.style.left!==left+'px'||skills.style.top!==y+'px'){
      skills.style.left=left+'px';skills.style.top=y+'px';queuePopupSurfaces();
    }
  }
  function followSkills(){skillsFrame=0;if(skills.hidden)return;positionSkills();skillsFrame=requestAnimationFrame(followSkills);}
  function closeSkills(restoreFocus=false){
    if(skills.hidden)return;
    skills.hidden=true;cancelAnimationFrame(skillsFrame);skillsFrame=0;
    $('skills-open').setAttribute('aria-expanded','false');
    document.dispatchEvent(new CustomEvent('taskbar-options-change'));
    if(restoreFocus&&!$('skills-open').disabled)$('skills-open').focus({preventScroll:true});
  }
  $('skills-open').onclick=()=>{
    if(!skills.hidden){closeSkills(true);return;}
    closeOptions();window.aiFillSelects?.close();window.aiFillChannelPicker?.close();
    skills.style.overflowY='auto';
    skills.hidden=false;$('skills-open').setAttribute('aria-expanded','true');
    positionSkills();if(!skillsFrame)skillsFrame=requestAnimationFrame(followSkills);
    document.dispatchEvent(new CustomEvent('taskbar-options-change'));
    (skills.querySelector('[aria-pressed=true]')||chooseSkill).focus({preventScroll:true});
  };
  skills.addEventListener('keydown',event=>{
    const buttons=[chooseSkill,...productChoices.map(([,button])=>button)].filter(button=>!button.disabled&&!button.hidden);
    let index=buttons.indexOf(document.activeElement);
    if(event.key==='Escape' && !event.repeat && !event.isComposing && event.keyCode!==229){event.preventDefault();event.stopPropagation();closeSkills(true);}
    else if(['ArrowDown','ArrowUp','Home','End'].includes(event.key)&&buttons.length){
      event.preventDefault();event.stopPropagation();
      index=event.key==='Home'?0:event.key==='End'?buttons.length-1:(index+(event.key==='ArrowDown'?1:buttons.length-1))%buttons.length;
      buttons[index].focus({preventScroll:true});buttons[index].scrollIntoView({block:'nearest'});
    }
  });
  const shells = [top, editor, controls]; shells.forEach(element => { element.hidden = true; bar.insertBefore(element, document.querySelector('.status-row')); });
  const resize = node('button', 'taskbar-resize', bar); resize.id = 'taskbar-resize'; resize.type = 'button';
  resize.title = '拖动边缘调整大小 · 上下边单独调高度 · 双击恢复默认大小'; resize.setAttribute('aria-label', resize.title);
  function resizeCommand(command, data = {}) { if (window.chrome && chrome.webview) chrome.webview.postMessage({ id: 'layout-' + command, command, data }); }
  resize.ondblclick = () => resizeCommand('resize-reset');
  resize.onkeydown = event => { if (['ArrowLeft', 'ArrowRight', 'Home'].includes(event.key)) { event.preventDefault(); resizeCommand(event.key === 'Home' ? 'resize-reset' : 'resize-step', { direction: event.key === 'ArrowLeft' ? -1 : 1 }); } };
  const corner = node('button', 'taskbar-resize-corner', bar); corner.id = 'taskbar-resize-corner'; corner.type = 'button';
  corner.title = '拖动右下角调整宽高 · 双击恢复默认大小'; corner.setAttribute('aria-label', corner.title);
  corner.ondblclick = () => resizeCommand('resize-reset');
  corner.onkeydown = event => { if (['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Home'].includes(event.key)) { event.preventDefault(); resizeCommand(event.key === 'Home' ? 'resize-reset' : 'resize-step', { axis: ['ArrowUp', 'ArrowDown'].includes(event.key) ? 'y' : 'x', direction: ['ArrowLeft', 'ArrowUp'].includes(event.key) ? -1 : 1 }); } };
  // Wide hit zones follow all sides, leaving the content and toolbar untouched.
  resize.dataset.resizeEdge='e';corner.dataset.resizeEdge='se';
  function resizeFrom(event,edge){
    if(event.button!==0)return;event.preventDefault();event.stopPropagation();
    const data={x:event.clientX,y:event.clientY,width:innerWidth,height:innerHeight,axes:edge.length===2?'xy':/[ns]/.test(edge)?'y':'x',edge};
    if(event.isTrusted)event.currentTarget.setPointerCapture(event.pointerId);
    window.aiFillSelects?.close();closeSkills();closeOptions();resizeCommand('resize',data);
  }
  resize.onpointerdown=event=>resizeFrom(event,'e');corner.onpointerdown=event=>resizeFrom(event,'se');
  for(const [edge,label] of [['w','左边'],['n','上边 · 单独调整高度'],['s','下边 · 单独调整高度'],['nw','左上角'],['ne','右上角'],['sw','左下角']]){
    const handle=node('button','taskbar-resize-zone',bar);handle.type='button';handle.id='taskbar-resize-'+edge;handle.dataset.resizeEdge=edge;handle.tabIndex=-1;
    handle.title='拖动'+label+'调整大小';handle.setAttribute('aria-label',handle.title);handle.onpointerdown=event=>resizeFrom(event,edge);handle.ondblclick=()=>resizeCommand('resize-reset');
  }
  function move(id, destination) {
    const element = $(id);
    if (!homes.has(element)) { const marker = document.createComment(id); element.before(marker); homes.set(element, marker); }
    destination.append(element);
  }
  let optionsPositionFrame=0,optionsClosing=false;
  function finishOptionsClose(){optionsClosing=false;options.inert=false;options.hidden=true;}
  function positionOptions(){
    if(options.hidden)return;
    const anchor=quantity.getBoundingClientRect(),gap=6,margin=8;
    const width=options.offsetWidth,height=options.offsetHeight;
    const above=anchor.top-gap-margin,below=innerHeight-anchor.bottom-gap-margin;
    const up=above>=height || above>=below;
    const top=up?anchor.top-gap-height:anchor.bottom+gap;
    const leftValue=Math.max(margin,Math.min(anchor.left,innerWidth-width-margin))+'px';
    const topValue=Math.max(margin,Math.min(top,innerHeight-height-margin))+'px';
    if(options.style.left!==leftValue || options.style.top!==topValue){
      options.style.left=leftValue;options.style.top=topValue;queuePopupSurfaces();
    }
  }
  function followOptions(){
    optionsPositionFrame=0;if(options.hidden)return;
    positionOptions();optionsPositionFrame=requestAnimationFrame(followOptions);
  }
  function closeOptions(restoreFocus = false) {
    if (options.hidden || optionsClosing) return;
    endScrub();
    if (options.contains(document.activeElement)) window.aiFillSelects?.close();
    optionsClosing=true;options.inert=true;
    cancelAnimationFrame(optionsPositionFrame);optionsPositionFrame=0;
    quantity.setAttribute('aria-expanded', 'false');
    document.dispatchEvent(new CustomEvent('taskbar-options-change'));
    if(!window.chrome?.webview)finishOptionsClose();
    if (restoreFocus && !quantity.disabled) quantity.focus({preventScroll:true});
  }
  quantity.setAttribute('aria-expanded', 'false');
  quantity.onclick = () => {
    if (!options.hidden && !optionsClosing) { closeOptions(); return; }
    if (quantity.disabled) return;
    closeSkills();
    window.aiFillSelects?.close();
    window.aiFillChannelPicker?.close();
    extra.open=false;options.scrollTop=0;optionsClosing=false;options.inert=false;options.hidden = false;sync();
    positionOptions();if(!optionsPositionFrame)optionsPositionFrame=requestAnimationFrame(followOptions);
    quantity.setAttribute('aria-expanded', 'true');
    document.dispatchEvent(new CustomEvent('taskbar-options-change'));
  };
  function switchingParameter(){return !options.hidden && $('cancel').hidden && !!window.aiFillChannelBridge?.changingParameter?.();}
  function sync() {
    const intelligent=false;
    document.body.dataset.generationMode=intelligent?'codex':'direct';
    const skill=$('workflow').value,stainless=skill==='stainless',productSkill=!!window.aiFillProductSkills?.supports(skill),selected=stainless || productSkill;
    const skillName=stainless?'不锈钢优化':productSkill?window.aiFillProductSkills.name(skill):'';
    const count = cropTool&&!selected?'2':stainless ? '4' : productSkill?String(window.aiFillProductSkills.count(skill)):$('count').value || '1';
    const prefs=window.aiFillChannelBridge?.settings?.()||{};
    const groupModel=!stainless&&(!cropTool||selected)&&prefs.generationChannel==='designflow'?window.aiFillDesignFlow?.models?.().find(m=>m.id===prefs.designflowModel):null;
    const groupSize=Number(groupModel?.capabilities?.generationBatchSize||groupModel?.generationBatchSize||1);
    const label=groupSize>1?`${count} 组 · ${Number(count)*groupSize} 张`:count+' 张';
    const size = $('resolution').value;
    const highCost4k = String(size || '').toUpperCase() === '4K' && Number(count) >= 3;
    quantityText.textContent = ({auto:'自动',default:'默认'}[size] || size || '自动')+' · '+label+(highCost4k?' · 高耗':'');
    quantity.classList.toggle('high-cost-warn', highCost4k);
    quantity.disabled = window.aiFillSmartOutpaint?.blocked() || stainless;
    for (const button of countButtons) {
      button.setAttribute('aria-pressed', String(button.value === count));
      button.disabled = (cropTool&&!selected) || quantity.disabled || $('count').disabled;
    }
    outpaint.disabled = !window.aiFillSmartOutpaint || window.aiFillSmartOutpaint.blocked();
    const ratioLabel = syncAspect();
    preference.textContent = (size === 'auto' ? '自动尺寸' : size === 'default' || !size ? '默认尺寸' : size.toUpperCase()) + ' · ' + ratioLabel;
    quantity.title = (highCost4k ? '提示：4K 多张消耗较高 · ' : '') + '数量与尺寸 · '+label+' · '+preference.textContent;
    quantity.setAttribute('aria-label',quantity.title);
    if (quantity.disabled && !switchingParameter()) closeOptions();
    const cropActive=cropTool&&!selected&&active;
    const cropChanged=$('generate').dataset.crop!==String(cropActive);
    $('generate').dataset.crop=String(cropActive);
    bar.classList.toggle('crop-active',cropActive);

    syncParams($('resolution').disabled,selected);
    if(cropChanged&&options.hidden)window.aiFillChannelPicker?.sync();
    if (!active) window.aiFillReferenceManager?.close(false);
    chip.hidden=!selected;chipLabel.textContent=skillName;removeSkill.setAttribute('aria-label','移除'+skillName+'技能');
    removeSkill.disabled=$('generate').disabled || !$('cancel').hidden;chooseSkill.disabled=removeSkill.disabled;$('skills-open').disabled=removeSkill.disabled;
    for(const [id,button] of productChoices){button.disabled=removeSkill.disabled;button.setAttribute('aria-pressed',String(id===skill));}
    chooseSkill.setAttribute('aria-pressed',String(stainless));
    $('skills-open').classList.toggle('has-skill',selected);$('skills-open').title=selected?skillName+'已选中'+(stainless?' · 即梦 · 固定四种方案':' · 当前模型 · '+count+' 张'):'选择技能';
    $('generate').setAttribute('aria-label', cropTool&&!selected&&active?'扩图':selected?'生成'+count+'张'+skillName+'方案':intelligent?'理解需求并生成':'生成');
    if(selected && !$('cancel').hidden)closeSkills();
    $('pin').dataset.menuLabel=$('pin').getAttribute('aria-pressed')==='true'?'取消固定':'固定位置';
    $('pin').setAttribute('aria-label', $('pin').getAttribute('aria-pressed') === 'true' ? '取消固定位置' : '固定位置');
    $('references-open').title = '引用参考图 · @';
    $('chat-open').setAttribute('aria-label', '创作');
    if (active) {
      const mode = $('mode').value || 'auto';
      $('prompt').placeholder = mode === 'expand' ? '描述扩图要求，@ 可引用图片；可留空自然延续…' : mode === 'fill' ? '描述修改要求，@ 引用图片；留空自然填充…' : '输入要求，或用 @ 引用图片';
      $('prompt').removeAttribute('title');
    }
  }
  $('count').addEventListener('change', sync);
  document.addEventListener('pointerdown', event => {
    if (!skills.contains(event.target) && !$('skills-open').contains(event.target)) closeSkills();
    if (!options.contains(event.target) && !quantity.contains(event.target) && !window.aiFillSelects?.containsEvent(event)) closeOptions();
  });
  document.addEventListener('keydown', event => {
    if (event.key !== 'Escape' || event.isComposing || event.keyCode === 229 || event.repeat || event.defaultPrevented || document.querySelector('dialog[open]')) return;
    if (!options.hidden) { event.preventDefault(); closeOptions(true); }
    else closeSkills(true);
  });
  document.addEventListener('smart-outpaint-state', sync);
  document.addEventListener('taskbar-resting-change', () => { if (!window.aiFillSelects?.pointerActive()) {closeOptions();closeSkills();} });
  document.addEventListener('channel-catalog-state', sync);
  for(const id of ['resolution','mode','workflow','promptMode'])$(id).addEventListener('change',sync);
  if(window.chrome && chrome.webview)chrome.webview.addEventListener('message',({data})=>{
    if('canvasSelection' in data){
      canvasSelection=data.canvasSelection;selectionBadge.hidden=canvasSelection!==true;
      if(blocked==='scope'&&canvasSelection!==false)clearBlock();
    }
    if('canvasDocument' in data){
      hasDocument=data.canvasDocument;
      if(hasDocument===false&&!blocked&&$('cancel').hidden)warn('document');
      if(hasDocument===true&&blocked==='document')clearBlock();
    }
    if(typeof data.canvasCrop==='boolean'){cropTool=data.canvasCrop;if(cropTool&&blocked==='scope')clearBlock();sync();}
    if(flyout && (data.taskbarRenderPlane!==undefined||data.optionsViewportExpanded!==undefined))requestAnimationFrame(positionMenu);
    if(typeof data.taskbarRenderPlane==='boolean'){
      document.documentElement.classList.toggle('taskbar-render-plane',data.taskbarRenderPlane);
      for(const [name,key] of [['left','Left'],['top','Top'],['width','Width'],['height','Height']])document.documentElement.style.setProperty('--taskbar-rest-'+name,Math.max(0,Number(data['taskbarRenderRest'+key])||0)+'px');
      document.documentElement.style.setProperty('--taskbar-render-top',Math.max(0,Number(data.taskbarRenderContentTop)||0)+'px');
      document.documentElement.style.setProperty('--taskbar-render-height',Math.max(40,Number(data.taskbarRenderContentHeight)||170)+'px');
    }
    const pointerProtected=!!window.aiFillSelects?.pointerActive();
    if(data.taskbarFocused===false&&!data.popupInteractionProtected&&!pointerProtected){window.aiFillChannelPicker?.close();closeOptions();closeSkills();closeMenu();}
    if(data.closeOptions&&!data.popupInteractionProtected&&!pointerProtected){window.aiFillChannelPicker?.close();closeOptions();closeSkills();closeMenu();}
    if(optionsClosing&&data.optionsMenuViewportOpen===false)finishOptionsClose();
    if(typeof data.optionsViewportExpanded==='boolean'){document.body.classList.toggle('options-viewport-expanded',data.optionsViewportExpanded);document.documentElement.classList.toggle('options-viewport-expanded',data.optionsViewportExpanded);if(data.optionsContentHeight)document.documentElement.style.setProperty('--taskbar-content-height',data.optionsContentHeight+'px');if(Number.isFinite(Number(data.optionsContentTop)))document.documentElement.style.setProperty('--taskbar-content-top',Math.max(0,Number(data.optionsContentTop))+'px');if(!data.optionsViewportExpanded)document.documentElement.style.removeProperty('--taskbar-content-top');document.dispatchEvent(new CustomEvent('channel-menu-viewport-change',{detail:{modelMenuViewportOpen:data.modelMenuViewportOpen===true}}));}
    if(data.status!==undefined){sync();if(typeof data.busy==='boolean')resultState(data);}
  });
  const more=node('button','composer-more',sendTools);
  more.type='button';more.id='composer-more';more.textContent='•••';more.setAttribute('aria-label','更多');
  const actions=node('div','composer-flyout',document.body);actions.id='composer-actions';actions.hidden=true;

  const cost=node('span','composer-cost');cost.id='composer-cost';
  const estimate=node('div','composer-estimate',options);estimate.id='composer-estimate';
  const extra=node('details','parameter-details',options);extra.id='more-parameters';
  const summary=node('summary','',extra);summary.textContent='更多参数';extra.append(optionRows[2]);
  const extraRow=(label,id)=>{
    const row=node('div','composer-option-row',extra);node('span','',row).textContent=label;
    const b=node('button','parameter-choice',row);b.type='button';b.id=id;b.setAttribute('aria-label',label);return b;
  };
  const scope=extraRow('修改范围','parameter-scope'),color=extraRow('调色预设','parameter-color'),mask=extraRow('选区蒙版','parameter-mask');
  scope.onclick=()=>{const el=$('mode');el.value=el.value==='fill'?'auto':'fill';el.dispatchEvent(new Event('change',{bubbles:true}));};
  color.onclick=()=>{const el=$('color-preset');el.selectedIndex=el.selectedIndex===0?1:0;el.dispatchEvent(new Event('change',{bubbles:true}));};
  mask.onclick=()=>window.aiFillChannelBridge.setMask(window.aiFillChannelBridge.settings().sendMask===false);
  extra.ontoggle=()=>{positionOptions();queuePopupSurfaces();};
  function syncParams(locked,skill){
    syncSizes();optionRows[2].hidden=aspect.options.length<2;
    const crop=cropTool&&!skill;
    const set=(button,text,disabled)=>{if(button.textContent!==text)button.textContent=text;button.disabled=disabled;button.setAttribute('aria-label',button.previousElementSibling.textContent+' · '+text);};
    set(scope,crop?'扩图区域':skill?'跟随技能':$('mode').value==='fill'?'仅限选区':'跟随 PS 选区',locked||crop||skill);
    set(color,$('color-preset').selectedIndex>0?'我的预设':'关闭',locked||$('color-preset').disabled);
    set(mask,crop?'扩图必需':window.aiFillChannelBridge.settings().sendMask===false?'关闭':'自动',locked||crop||skill);
    if(!options.hidden)window.aiFillChannelPicker?.sync();
  }
  let flyout=null;
  function positionMenu(){
    if(!flyout)return;
    const {menu,anchor}=flyout,r=anchor.getBoundingClientRect(),b=bar.getBoundingClientRect();
    menu.style.maxHeight=Math.max(80,innerHeight-16)+'px';
    const h=menu.offsetHeight,below=b.bottom+7,above=b.top-7-h;
    const y=below+h<=innerHeight-4?below:above>=4?above:Math.max(8,Math.min(innerHeight-h-8,r.top-h-8));
    menu.style.top=y+'px';menu.style.left=Math.max(8,Math.min(innerWidth-menu.offsetWidth-8,r.left-7))+'px';
    queuePopupSurfaces();
  }
  function closeMenu(restore=false){
    if(!flyout)return;
    const {anchor,menu}=flyout;flyout=null;menu.hidden=true;anchor.setAttribute('aria-expanded','false');
    document.dispatchEvent(new Event('taskbar-options-change'));
    if(restore)anchor.focus({preventScroll:true});
  }
  function bindMenu(anchor,menu){
    anchor.setAttribute('aria-haspopup','dialog');anchor.setAttribute('aria-controls',menu.id);anchor.setAttribute('aria-expanded','false');
    menu.setAttribute('role','dialog');menu.setAttribute('aria-label',anchor.getAttribute('aria-label'));
    anchor.onclick=()=>{
      if(flyout?.anchor===anchor)return closeMenu(true);
      document.dispatchEvent(new CustomEvent('taskbar-popover-open',{detail:menu.id}));
      closeOptions();closeSkills();window.aiFillSelects?.close();window.aiFillChannelPicker?.close();
      flyout={anchor,menu};menu.hidden=false;anchor.setAttribute('aria-expanded','true');positionMenu();
      document.dispatchEvent(new Event('taskbar-options-change'));
      menu.querySelector('button:not(:disabled)')?.focus({preventScroll:true});
    };
    menu.addEventListener('click',e=>{if(menu===list)return;if(e.target.closest('button'))closeMenu();},true);
    menu.addEventListener('keydown',e=>{
      if(e.isComposing)return;
      if(e.key==='Escape'){e.preventDefault();e.stopPropagation();closeMenu(true);return;}
      if(!['ArrowUp','ArrowDown','Tab'].includes(e.key))return;
      const items=[...menu.querySelectorAll('button:enabled')].filter(el=>el.offsetWidth);
      e.preventDefault();const delta=e.shiftKey||e.key==='ArrowUp'?-1:1;
      items[(items.indexOf(document.activeElement)+delta+items.length)%items.length]?.focus();
    });
  }
  const clear=$('draft-clear');
  clear.title='清空提示词与参考图 · Ctrl+Z 撤销';clear.setAttribute('aria-label','清空提示词与参考图');
  function showClear(){clear.style.visibility=($('prompt').value||$('reference-list').childElementCount)?'visible':'hidden';}
  new MutationObserver(showClear).observe($('reference-list'),{childList:true});
  $('prompt').addEventListener('input',showClear);showClear();
  const queue=node('button','queue-open',controls);queue.id='queue-open';queue.type='button';queue.hidden=true;
  const list=node('div','composer-flyout',document.body);list.id='queue-list';list.hidden=true;
  bindMenu(queue,list);
  new MutationObserver(()=>{if(!list.childElementCount&&flyout?.menu===list)closeMenu();}).observe(list,{childList:true});
  document.addEventListener('pointerdown',e=>{if(flyout&&!flyout.menu.contains(e.target)&&!flyout.anchor.contains(e.target))closeMenu();},true);
  for(const name of ['taskbar-resting-change','taskbar-popover-open','taskbar-layout-change'])document.addEventListener(name,()=>closeMenu());
  window.addEventListener('resize',positionMenu);
  new ResizeObserver(()=>{bar.classList.toggle('tall-composer',bar.offsetHeight>=230||bar.offsetWidth<600);positionMenu();}).observe(bar);
  function apply(appearance) {
    const next = appearance !== 'classic'; if (active === next) { sync(); return; } active = next; closeOptions();
    if (active) {
      move('references-panel', editor);
      move('promptMode', promptModes);
      move('skills-open', controls);controls.append(studioButton,propertiesToggleButton,queue);
      move('chat-open', taskTools);taskTools.append(outpaint);
      move('grip',topActions);
      for(const [id,label] of [['canvas-copy','复制当前画面'],['pin','固定位置'],['draft-clear','清空输入'],['settings-open','设置']]){
        move(id,actions);$(id).dataset.menuLabel=label;
      }

      more.hidden=true;sendTools.append(clear,expandEditor,$('settings-open'));
      topActions.append($('pin'));
      move('hide', externalClose);
      topActions.append(utilities);statusRow.append(promptModes);
      promptModes.hidden=preference.hidden=utilities.hidden=false;
      move('prompt', editor); editor.append(sendTools);
      controls.prepend(modelGroup);controls.append(statusRow,cost); move('model', model);
      move('count', optionRows[0]); move('resolution', optionRows[1]);
      $('count').classList.add('composer-count-native');
      move('generate', controls); move('cancel', controls);
      move('color-preset', colorPreset);move('outputs',document.querySelector('.output-directory-row').parentElement.querySelector('.settings-card-heading'));
    } else {
      statusHome.after(statusRow);
      for (const [element, marker] of homes) marker.after(element);
      $('count').classList.remove('composer-count-native');
      promptModes.hidden=preference.hidden=utilities.hidden=true;
    }
    bar.classList.toggle('composer-layout', active); document.body.classList.toggle('taskbar-composer', active);
    shells.forEach(element => { element.hidden = !active; });
    const automatic = Array.from($('mode').options).find(option => option.value === 'auto'); if (automatic) automatic.textContent = '自动 · 选区或全图';
    $('mode').title = active ? '自动识别 · 有选区修改局部，无选区调整全图；扩展透明画布自动补白' : '生成方式';
    sync(); document.dispatchEvent(new Event('taskbar-layout-change'));
  }
  preference.hidden = true;
  function showBatch(id){
    if(!active || selecting || !lastResult || lastResult.batchId!==id || lastResult.busy || blocked)return;
    if(displayed) { thumbs.querySelector('[aria-pressed=true]')?.focus(); return; }
    dismissed='';resultState(lastResult);
  }
  window.aiFillLayout = { showBatch, apply, sync, active: () => active, closeOptions, closeSkills, setWorkflow, bindMenu,closeMenu,optionsOpen:()=>!!flyout || !options.hidden&&!optionsClosing || !skills.hidden };
})();
