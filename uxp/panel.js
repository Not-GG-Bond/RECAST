'use strict';
const nativePlatform = globalThis.aiFillPropertiesPlatform || null;
const photoshop = nativePlatform ? null : require('photoshop'), uxp = nativePlatform ? null : require('uxp');
const ControllerType = nativePlatform ? globalThis.AIFillPropertiesController : require('./controller.js');
const $ = id => document.getElementById(id);
let visible = false, timer = null, changeTimer = null;
let renderKey = '';
let appearance = 'ios', theme = 'dark', hostStartup = null, hostAttempted = false;
const cards = [];
let previewId = '', previewRevision = 0, previewRaw = false;
let candidatePage = 0, pageBatch = '', pageSelection = '', lastView = null;
function changePage(delta) {
  if (!visible || !lastView || !lastView.matched || lastView.selecting) return;
  const pages = Math.max(1, Math.ceil(lastView.total / 4));
  const next = Math.max(0, Math.min(pages - 1, candidatePage + delta));
  if (next === candidatePage) return;
  candidatePage = next; render(lastView);
  const source = delta > 0 ? $('variants-next') : $('variants-previous');
  (source.getAttribute('aria-disabled') === 'true' ? (delta > 0 ? $('variants-previous') : $('variants-next')) : source).focus();
}
function closePreview(restoreFocus) {
  previewRevision++;
  $('full-preview').hidden = true;
  $('full-image').hidden = true;
  $('full-image').removeAttribute('src');
  if (restoreFocus && visible) $('preview-open').focus();
  scheduleWindowResize();
}
async function openPreview() {
  if (!visible || !previewId || !$('full-preview').hidden) return;
  const id = previewId, revision = ++previewRevision;
  $('full-preview').hidden = false; text($('preview-message'), '正在读取完整预览…');
  scheduleWindowResize();
  text($('preview-dimensions'), ''); $('full-image').hidden = true; $('preview-close').focus();
  try {
    const value = await request('/v1/preview', { resultId: id, ...(previewRaw ? {unprotected:true} : {}) });
    if (!visible || revision !== previewRevision || id !== previewId) return;
    if (!value.image) throw new Error('预览暂不可用');
    attribute($('full-image'), 'src', value.image); $('full-image').hidden = false;
    text($('preview-message'), ''); text($('preview-dimensions'), value.width + ' × ' + value.height);
  } catch (error) { if (visible && revision === previewRevision) text($('preview-message'), error.message || '预览读取失败，请关闭后重试'); }
}
function applyAppearance(value, colorTheme) {
  if (value) appearance = value === 'classic' ? 'classic' : 'ios';
  if (colorTheme) theme = colorTheme === 'light' ? 'light' : 'dark';
  const name = appearance + ' theme-' + theme;
  if (document.documentElement.className !== name) document.documentElement.className = name;
  if (document.body.className !== name) document.body.className = name;
}
function text(node, value) { value = String(value || ''); if (node.textContent !== value) node.textContent = value; }
function attribute(node, name, value) { value = String(value); if (node.getAttribute(name) !== value) node.setAttribute(name, value); }
function setupCards() {
  if (cards.length) return;
  for (let index = 1; index <= 4; index++) {
    const entry = { node: $('variant-' + index), image: $('variant-image-' + index), number: $('variant-number-' + index), label: $('variant-label-' + index), mark: $('variant-mark-' + index), pending: $('variant-pending-' + index), id: '', disabled: true };
    const activate = () => { if (visible && !entry.disabled && entry.id) controller.select(entry.id, !!lastView.unprotected); };
    entry.node.addEventListener('click', activate);
    entry.node.addEventListener('keydown', event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); activate(); } });
    cards.push(entry);
  }
  const retry = () => { if (visible && !$('retry').hidden && !hostStartup) { hostAttempted = false; controller.invalidate(); controller.refresh(); } };
  $('retry').addEventListener('click', retry);
  $('retry').addEventListener('keydown', event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); retry(); } });
  $('preview-open').addEventListener('dblclick', openPreview);
  $('preview-open').addEventListener('keydown', event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); openPreview(); } });
  $('preview-close').addEventListener('click', () => closePreview(true));
  $('preview-close').addEventListener('keydown', event => { if (event.key === 'Enter' || event.key === ' ' || event.key === 'Escape') { event.preventDefault(); closePreview(true); } });
  $('full-preview').addEventListener('keydown', event => { if (event.key === 'Escape') { event.preventDefault(); closePreview(true); } else if (event.key === 'Tab') { event.preventDefault(); $('preview-close').focus(); } });
  for (const pair of [['variants-previous', -1], ['variants-next', 1]]) {
    const node = $(pair[0]);
    node.addEventListener('click', () => changePage(pair[1]));
    node.addEventListener('keydown', event => { if (event.key === 'Enter' || event.key === ' ') { event.preventDefault(); changePage(pair[1]); } });
  }
}
async function readHealth() {
  if (nativePlatform) return nativePlatform.readHealth();
  const response = await fetch('http://localhost:35867/v1/health');
  if (!response.ok) throw new Error('RECAST 正在准备，请稍候…');
  const state = await response.json();
  if (!state.ok || state.product !== 'RECAST') throw new Error('RECAST 正在准备，请稍候…');
  return state;
}
let lastActivity = null, checkingHealth = false, nativeReadAt = 0, observeCanvasHost = null;
async function syncAppearance() {
  if (checkingHealth) return;
  checkingHealth = true;
  try {
    const state = await readHealth();
    if (observeCanvasHost) observeCanvasHost(state);
    if (!visible) return;
    applyAppearance(state.uiAppearance, state.uiTheme);
    const activity = state.activity || {};
    const next = JSON.stringify([activity.busy, activity.placing, activity.photoshopExecuting, activity.capturingReference, activity.pending, activity.stage]);
    if (lastActivity !== null && next !== lastActivity) changed();
    lastActivity = next;
    // Poll unmatched layers less often; notifications and explicit actions bypass this delay.
    const nativeReadDue = !nativeReadAt || Date.now() - nativeReadAt >= (controller.view && controller.view.matched ? 1200 : 3600);
    if (nativePlatform && !changeTimer && (nativeReadDue || controller.retryPending)) { nativeReadAt = Date.now(); await controller.refresh(); }
    else if (controller.retryPending && !changeTimer && !activity.photoshopExecuting && !activity.placing && !activity.capturingReference && !(activity.busy && ['capture', 'canvas'].includes(activity.stage))) await controller.refresh();
  } catch (error) {
    lastActivity = 'offline';
    if (nativePlatform && visible) render(lastView && lastView.matched ? { ...lastView, canSelect: false, error: error.message || '属性窗暂未连接' } : { matched: false, disconnected: true, hint: error.message || '属性窗暂未连接' });
  } finally { checkingHealth = false; }
}
async function ensureHost() {
  try { return await readHealth(); } catch (error) {
    if (!visible || nativePlatform) throw error;
    if (hostStartup) return hostStartup;
    if (hostAttempted) throw new Error('RECAST 暂未就绪，请稍后重试。');
    hostAttempted = true;
    hostStartup = startHost().finally(() => { hostStartup = null; });
    return hostStartup;
  }
}
async function startHost() {
  render({ matched: false, hint: '正在准备 RECAST…' });
  try {
    // Photoshop exposes the PiPL ScopeString as this automation event.
    // This invokes the installed native launcher,
    // whose single-instance host owns the taskbar, chat, and this panel bridge.
    await photoshop.core.executeAsModal(async () => {
      const result = await photoshop.action.batchPlay([{ _obj: 'com.local.recast.generate', _options: { dialogOptions: 'silent' } }], {});
      const error = result.find(value => value._obj === 'error');
      if (error) throw new Error(error.message || 'RECAST 暂未就绪');
    }, { commandName: '启动 RECAST' });
    for (let attempt = 0; attempt < 20 && visible; attempt++) {
      await new Promise(resolve => setTimeout(resolve, 400));
      try { const state = await readHealth(); if (visible) applyAppearance(state.uiAppearance, state.uiTheme); return state; } catch {}
    }
    throw new Error('RECAST 暂未就绪');
  } catch (error) {
    throw new Error('RECAST 暂未就绪，请稍后重试。');
  }
}
async function context(options) {
  // COM creates and closes temporary documents while preparing a result.
  // Do not inspect their transient layer objects from notification callbacks.
  const health = await ensureHost(), activity = health.activity || {};
  if (activity.photoshopExecuting || activity.placing || activity.capturingReference || (activity.busy && ['capture', 'canvas'].includes(activity.stage))) return { contextPending: true };
  // One serialized host owns all Photoshop reads and writes. A generation
  // starting after the health response is checked again by that dispatcher.
  return request('/v1/context', { passive: !!(options && options.passive) });
}
async function request(path, data) {
  if (nativePlatform) return nativePlatform.request(path, data);
  const response = await fetch('http://localhost:35867' + path, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-RECAST-Panel': '1' }, body: JSON.stringify({ ...data, panelRevision: 'generation-select-20261210' }) });
  if (!response.ok) throw new Error('本机面板连接失败（' + response.status + '）');
  const result = await response.json(); if (!result.ok) throw new Error(result.error || '切换未完成'); return result.value;
}
let promptGroup=null,upscaling4k=false,comparingOriginal=false,compareCacheId='',compareCacheImg='',compareActiveThumb='';
let splitRatio = 0.5, stageZoomed = false, heroPreviewId = '';
const heroPreviewCache = new Map();
function getPhotoBounds() {
  const stage = $('preview-open'), img = $('selected-image');
  if (!stage || !stage.getBoundingClientRect) return { left: 0, width: 300, stageW: 300 };
  const rect = stage.getBoundingClientRect();
  const sw = rect.width || 300, sh = rect.height || 300;
  const nw = (img && img.naturalWidth) || 0, nh = (img && img.naturalHeight) || 0;
  if (!nw || !nh) return { left: 0, width: sw, stageW: sw };
  const scale = Math.min(sw / nw, sh / nh);
  const pw = nw * scale;
  const pl = (sw - pw) / 2;
  return { left: pl, width: pw, stageW: sw };
}
function applySplitRatio(ratio) {
  splitRatio = Math.max(0.02, Math.min(0.98, ratio));
  const layer = $('compare-layer'), origTag = $('compare-badge'), genTag = $('compare-gen-tag');
  if (!layer || !layer.style) return;
  const b = getPhotoBounds();
  const splitX = b.left + b.width * splitRatio;
  const rightInset = Math.max(0, b.stageW - splitX);
  layer.style.setProperty('--photo-left', b.left.toFixed(1) + 'px');
  layer.style.setProperty('--photo-width', b.width.toFixed(1) + 'px');
  layer.style.setProperty('--split-x', splitX.toFixed(1) + 'px');
  layer.style.setProperty('--split-right-px', rightInset.toFixed(1) + 'px');
  if (origTag && origTag.classList) origTag.classList.toggle('fade-out', b.width * splitRatio < 46);
  if (genTag && genTag.classList) genTag.classList.toggle('fade-out', b.width * (1 - splitRatio) < 54);
}
function syncCompareButtons() {
  const btn = $('compare-original'), lbl = $('compare-toggle-label');
  const zBtn = $('stage-zoom-compare'), zLbl = $('zoom-compare-label');
  const label = comparingOriginal ? '退出对比' : '滑动对比';
  if (btn && btn.classList) btn.classList.toggle('active', comparingOriginal);
  if (lbl) text(lbl, label);
  if (zBtn && zBtn.classList) zBtn.classList.toggle('active', comparingOriginal);
  if (zLbl) text(zLbl, label);
}
function stopCompare(){
  if(!comparingOriginal)return;
  comparingOriginal=false;
  const layer=$('compare-layer'),stage=$('preview-open');
  if(layer)layer.hidden=true;
  if(stage && stage.classList)stage.classList.remove('comparing');
  syncCompareButtons();
}
function setSplitPosition(clientX){
  const stage=$('preview-open');
  if(!stage || !stage.getBoundingClientRect)return;
  const rect=stage.getBoundingClientRect();
  const b=getPhotoBounds();
  if(!b.width)return;
  applySplitRatio((clientX-rect.left-b.left)/b.width);
}
function setStageZoom(zoom){
  const stage=$('preview-open');
  if(!stage || !stage.classList)return;
  stageZoomed=!!zoom;
  stage.classList.toggle('stage-zoomed',stageZoomed);
  scheduleWindowResize();
  if(comparingOriginal){
    requestAnimationFrame(()=>applySplitRatio(splitRatio));
  }
}
async function loadHeroPreview(id, unprotected){
  if(!nativePlatform || !visible || !id)return;
  const cacheKey = id + (unprotected ? ':raw' : '');
  const img = $('selected-image');
  if(!img)return;
  if(heroPreviewCache.has(cacheKey)){
    const cached = heroPreviewCache.get(cacheKey);
    if(heroPreviewId === cacheKey && img.getAttribute('src') !== cached){
      attribute(img,'src',cached);
      if(comparingOriginal) requestAnimationFrame(()=>applySplitRatio(splitRatio));
    }
    return;
  }
  try{
    const value = await request('/v1/preview', { resultId: id, ...(unprotected ? {unprotected:true} : {}) });
    if(!visible || heroPreviewId !== cacheKey || !value || !value.image)return;
    if(heroPreviewCache.size >= 12) heroPreviewCache.delete(heroPreviewCache.keys().next().value);
    heroPreviewCache.set(cacheKey, value.image);
    attribute(img,'src',value.image);
    if(comparingOriginal) requestAnimationFrame(()=>applySplitRatio(splitRatio));
  }catch(_){}
}
async function startCompare(selected){
  if(!visible||!selected)return;
  if(comparingOriginal){stopCompare();return;}
  const layer=$('compare-layer'),origImg=$('compare-original-img'),stage=$('preview-open');
  if(!layer || !origImg)return;
  comparingOriginal=true;
  const activate=src=>{
    attribute(origImg,'src',src);
    layer.hidden=false;
    if(stage && stage.classList)stage.classList.add('comparing');
    syncCompareButtons();
    applySplitRatio(0.5);
  };
  if(compareCacheId===selected.id && compareCacheImg){activate(compareCacheImg);return;}
  try{
    const res=await request('/v1/preview',{resultId:selected.id,original:true});
    if(res && res.image){
      compareCacheId=selected.id;compareCacheImg=res.image;
      if(comparingOriginal)activate(res.image);
    }else{stopCompare();}
  }catch(err){
    stopCompare();
    text($('status'),err&&err.message?err.message:'当前方案无原图对比');$('status').hidden=false;
  }
}
let lastWindowHeight = 0, resizeRaf = 0;
function scheduleWindowResize() {
  if (!nativePlatform || typeof nativePlatform.resizeHeight !== 'function') return;
  if (resizeRaf) cancelAnimationFrame(resizeRaf);
  resizeRaf = requestAnimationFrame(() => {
    resizeRaf = 0;
    const modal = $('full-preview');
    let target = 468;
    if ((modal && !modal.hidden) || stageZoomed) {
      target = 640;
    } else if ($('empty') && !$('empty').hidden) {
      target = Math.max(260, Math.min(360, Math.ceil($('empty').offsetHeight + 44)));
    } else if ($('properties') && !$('properties').hidden) {
      target = Math.max(460, Math.min(860, Math.ceil($('properties').offsetHeight + 28)));
    }
    if (Math.abs(target - lastWindowHeight) >= 4) {
      lastWindowHeight = target;
      nativePlatform.resizeHeight(target);
    }
  });
}
function updateGroup(view,selected){
  const button=$('group-toggle'),body=$('group-body'),field=$('instruction'),copy=$('group-copy'),protect=$('outpaint-protect'),upscale=$('upscale-4k'),compare=$('compare-original'),reuse=$('reuse-group');
  const fallback=$('copy-fallback'),group=view.matched?(view.batchId||view.layerName||''):null;
  const prompt=view.instruction||'';
  function toggle(open){
    body.hidden=!open;copy.hidden=!open||!prompt;
    text($('group-arrow'),'⌄');attribute(button,'aria-expanded',open);
    button.className=open?'expanded':'';
    fallback.hidden=true;fallback.value='';field.hidden=false;text(copy,'复制');
    scheduleWindowResize();
  }
  if(promptGroup!==group){promptGroup=group;toggle(false);stopCompare();compareCacheId='';compareCacheImg='';}
  text(field,prompt||'未记录');copy.hidden=body.hidden||!prompt;copy.disabled=!prompt;
  button.onclick=()=>toggle(body.hidden);
  const arrow=$('group-arrow');
  if(arrow)arrow.onclick=()=>toggle(body.hidden);
  copy.onclick=async()=>{
    if(copy.disabled||copy.hidden)return;
    try{
      await navigator.clipboard.writeText(prompt);
      if(promptGroup===group&&!body.hidden)text(copy,'已复制');
    }catch(e){
      if(promptGroup!==group||body.hidden)return;
      field.hidden=true;fallback.value=prompt;fallback.hidden=false;fallback.focus();
      if(fallback.select)fallback.select();text(copy,'请按 Ctrl+C');
    }
  };
  protect.hidden=!view.hasFullOutpaint;protect.disabled=!view.canSelect||view.selecting||!selected;
  protect.textContent='原图保护　'+(view.unprotected?'关':'开');protect.setAttribute('aria-pressed',String(!view.unprotected));
  protect.onclick=()=>{if(selected && !protect.disabled)controller.select(selected.id,!view.unprotected);};
  if(compare){
    const canCompare=!!(view.matched && selected && !selected.pending && !selected.unavailable && selected.thumbnail);
    compare.hidden=!canCompare;compare.disabled=!canCompare;
    compare.onclick=()=>{if(!compare.disabled)startCompare(selected);};
    const zCompare=$('stage-zoom-compare');
    if(zCompare){
      zCompare.hidden=!canCompare;
      zCompare.onpointerdown=e=>{if(e&&e.stopPropagation)e.stopPropagation();};
      zCompare.onclick=e=>{if(e&&e.stopPropagation)e.stopPropagation();if(canCompare)startCompare(selected);};
    }
    const stage=$('preview-open');
    if(stage){
      let draggingSplit=false;
      stage.onpointerdown=e=>{
        if(!comparingOriginal)return;
        if(e&&e.target&&e.target.closest&&e.target.closest('#stage-fullscreen,#stage-zoom-compare,#stage-prev,#stage-next'))return;
        draggingSplit=true;setSplitPosition(e.clientX);
        if(stage.setPointerCapture)try{stage.setPointerCapture(e.pointerId);}catch{}
      };
      stage.onpointermove=e=>{if(draggingSplit&&comparingOriginal)setSplitPosition(e.clientX);};
      stage.onpointerup=()=>{draggingSplit=false;};
      stage.onpointercancel=()=>{draggingSplit=false;};
    }
  }
  const fullBtn=$('stage-fullscreen');
  if(fullBtn){
    fullBtn.onpointerdown=e=>{if(e&&e.stopPropagation)e.stopPropagation();};
    fullBtn.onclick=e=>{
      if(e&&e.stopPropagation)e.stopPropagation();
      if(nativePlatform){setStageZoom(!stageZoomed);}else{openPreview();}
    };
  }
  const prevBtn=$('stage-prev'),nextBtn=$('stage-next');
  if(prevBtn && nextBtn){
    const readyItems=view.matched?(view.items||[]).filter(i=>!i.pending&&!i.unavailable):[];
    const curIdx=selected?readyItems.findIndex(i=>i.id===selected.id):-1;
    const canNav=readyItems.length>1 && !!view.canSelect && !view.selecting;
    prevBtn.hidden=!canNav;nextBtn.hidden=!canNav;
    prevBtn.onpointerdown=e=>{if(e&&e.stopPropagation)e.stopPropagation();};
    nextBtn.onpointerdown=e=>{if(e&&e.stopPropagation)e.stopPropagation();};
    prevBtn.onclick=e=>{if(e&&e.stopPropagation)e.stopPropagation();if(!canNav||curIdx<0)return;const target=readyItems[(curIdx-1+readyItems.length)%readyItems.length];if(target)controller.select(target.id,!!view.unprotected);};
    nextBtn.onclick=e=>{if(e&&e.stopPropagation)e.stopPropagation();if(!canNav||curIdx<0)return;const target=readyItems[(curIdx+1)%readyItems.length];if(target)controller.select(target.id,!!view.unprotected);};
  }
  if(reuse){
    const canReuse=!!(view.matched && selected && prompt);
    reuse.hidden=!canReuse;reuse.disabled=!canReuse;
    reuse.onclick=async()=>{
      if(reuse.disabled||!selected)return;
      try{
        await request('/v1/reuse',{resultId:selected.id});
        text(reuse,'已回填');setTimeout(()=>{if(reuse)text(reuse,'复用提示词');},1500);
      }catch(err){
        text($('status'),err&&err.message?err.message:'回填提示词失败');$('status').hidden=false;
      }
    };
  }
  if(upscale){
    const canUpscale=!!(view.matched && selected && !selected.pending && !selected.unavailable && String(view.requestedResolution||'').toUpperCase()!=='4K');
    upscale.hidden=!canUpscale;
    upscale.disabled=upscaling4k||!view.canSelect||view.selecting||!canUpscale;
    text(upscale,upscaling4k?'正在启动 4K 精修…':'升 4K 精修');
    upscale.onclick=async()=>{
      if(upscale.disabled||!selected)return;
      upscaling4k=true;upscale.disabled=true;text(upscale,'正在启动 4K 精修…');
      try{
        await request('/v1/upscale4k',{resultId:selected.id});
        text($('status'),'已启动 4K 精修，完成后自动载入画布');$('status').hidden=false;
      }catch(err){
        text($('status'),err&&err.message?err.message:'启动 4K 精修失败');$('status').hidden=false;
      }finally{
        upscaling4k=false;if(lastView)updateGroup(lastView,lastView.matched&&lastView.items.find(i=>i.selected));
      }
    };
  }
  const actions=[button,copy,protect].concat(upscale?[upscale]:[]).concat(reuse?[reuse]:[]);
  for(const action of actions){
    action.setAttribute('aria-disabled',String(!!action.disabled));
    action.onkeydown=event=>{if(!action.disabled && !event.repeat && (event.key==='Enter'||event.key===' ')){event.preventDefault();action.onclick();}};
  }
  if(compare)compare.setAttribute('aria-disabled',String(!!compare.disabled));
}
function render(view) {
  if (!visible) return;
  setupCards();
  if (view.uiAppearance || view.uiTheme) applyAppearance(view.uiAppearance, view.uiTheme);
  lastView = view;
  const selected = view.matched && view.items.find(item => item.selected);

  if (view.matched) {
    const batch = view.batchId || JSON.stringify(view.context || [view.layerName]);
    const selection = selected ? selected.id : '';
    if (batch !== pageBatch || (selection && selection !== pageSelection)) candidatePage = selected ? Math.floor((selected.number - 1) / 4) : 0;
    pageBatch = batch; pageSelection = selection;
    candidatePage = Math.max(0, Math.min(Math.max(0, Math.ceil(view.total / 4) - 1), candidatePage));
  }
  const key = JSON.stringify([view, candidatePage]);
  if (key === renderKey) return;
  renderKey = key;
  updateGroup(view,selected);
  $('empty').hidden = !!view.matched; $('properties').hidden = !view.matched;
  if (!view.matched) { if (previewId) closePreview(false); previewId = ''; text($('empty-label'), view.hint + (view.error ? '\n' + view.error : '')); $('retry').hidden = !view.disconnected; scheduleWindowResize(); return; }
  const meta=[view.requestedModel,view.requestedResolution].filter(Boolean).join('  ·  ');
  text($('result-meta'),meta);$('result-meta').hidden=!meta;attribute($('result-meta'),'title',meta);
  attribute($('preview-open'),'title',(view.layerName||'生成方案')+' · 双击放大');
  text($('count'), (selected ? selected.number : '—') + ' / ' + view.total);
  const pages = Math.max(1, Math.ceil(view.total / 4));
  $('variant-pages').hidden = pages <= 1;
  text($('variants-page-label'), (candidatePage + 1) + ' / ' + pages);
  for (const pair of [['variants-previous', candidatePage === 0], ['variants-next', candidatePage === pages - 1]]) {
    const disabled = pair[1] || !!view.selecting;
    attribute($(pair[0]), 'aria-disabled', disabled); attribute($(pair[0]), 'tabindex', disabled ? -1 : 0);
  }
  const preview = selected || view.items.find(item => !item.pending && !item.unavailable) || view.items[0];
  const nextPreview = preview && !preview.pending && !preview.unavailable && preview.thumbnail ? preview.id : '';
  if (nextPreview !== previewId || previewRaw !== !!view.unprotected) { closePreview(false); previewId = nextPreview; previewRaw = !!view.unprotected; }
  attribute($('preview-open'), 'aria-disabled', !previewId); attribute($('preview-open'), 'tabindex', previewId ? 0 : -1);
  const previewImage = $('selected-image');
  previewImage.hidden = !preview || !preview.thumbnail;
  if (preview) {
    const prevSrc = previewImage.getAttribute('src') || '';
    const cacheKey = preview.id + (view.unprotected ? ':raw' : '');
    heroPreviewId = cacheKey;
    const displaySrc = (nativePlatform && heroPreviewCache.has(cacheKey)) ? heroPreviewCache.get(cacheKey) : preview.thumbnail;
    attribute(previewImage, 'src', displaySrc); attribute(previewImage, 'alt', (preview.label || '方案 ' + preview.number) + ' · 完整预览');
    if (prevSrc && prevSrc !== displaySrc && previewImage.classList) {
      previewImage.classList.remove('preview-switching');
      void previewImage.offsetWidth;
      previewImage.classList.add('preview-switching');
    }
    if (nativePlatform && preview.id && !preview.pending && !preview.unavailable) {
      loadHeroPreview(preview.id, !!view.unprotected);
    }
    text($('selected-label'), preview.thumbnail ? (preview.label || '方案 ' + preview.number) : '暂无预览');
  } else { heroPreviewId = ''; previewImage.removeAttribute('src'); text($('selected-label'), '方案生成后将在这里显示'); }
  $('selected-label').hidden=!previewImage.hidden;
  // Four persistent plain containers avoid UXP's native TIconButton subtree
  // lifetime while images arrive. Never destroy/recreate nodes during paint.
  for (let index = 0; index < cards.length; index++) {
    const entry = cards[index], item = view.items.find(value => value.number === candidatePage * 4 + index + 1);
    entry.node.hidden = !item;
    if (!item) { entry.id = ''; entry.disabled = true; continue; }
    entry.id = item.id; entry.disabled = !!view.selecting || !view.canSelect || !!item.pending || !!item.unavailable;
    const name = 'variant-card' + (item.selected ? ' selected' : '') + (entry.disabled ? ' disabled' : '');
    if (entry.node.className !== name) entry.node.className = name;
    const title = item.label || '方案 ' + item.number;
    text(entry.number, item.number); attribute(entry.image, 'alt', title);
    attribute(entry.node, 'aria-label', title); attribute(entry.node, 'aria-pressed', !!item.selected); attribute(entry.node, 'aria-disabled', entry.disabled); attribute(entry.node, 'tabindex', entry.disabled ? -1 : 0);
    entry.image.hidden=!item.thumbnail;
    if(item.thumbnail)attribute(entry.image,'src',item.thumbnail);else entry.image.removeAttribute('src');
    attribute(entry.node,'title',title);
    text(entry.pending,item.unavailable?'缺图':item.pending?'等待':!item.thumbnail?'无预览':'');
    text(entry.label, item.label); entry.label.hidden = !item.label; entry.mark.hidden = !item.selected; entry.pending.hidden = !item.pending && !item.unavailable && !!item.thumbnail;
  }
  text($('status'), view.error || view.hint || (view.selecting ? '正在切换…' : !view.canSelect ? '正在载入，稍后可选择' : view.items.length < view.total ? '方案逐张到达，已完成的方案可先选' : ''));
  $('status').hidden=!$('status').textContent;
  scheduleWindowResize();
}
const controller = new ControllerType({ context, request, render });
// Solid surfaces do not need any background canvas reads or modal pixel leases.
function changed() { if (!visible) return; controller.invalidate(); if (changeTimer) clearTimeout(changeTimer); if (visible) changeTimer = setTimeout(() => { changeTimer = null; if (visible) controller.refresh(); }, 200); }
const panelLifecycle = {
  show() { if (!visible) { hostAttempted = false; nativeReadAt = 0; } visible = true; renderKey = ''; setupCards(); syncAppearance(); if (!nativePlatform) controller.refresh(); if (!timer) timer = setInterval(() => { if (visible) syncAppearance(); }, 1200); },
  hide() { closePreview(false); visible = false; controller.invalidate(); if (timer) clearInterval(timer); if (changeTimer) clearTimeout(changeTimer); timer = changeTimer = null; },
  destroy() { closePreview(false); visible = false; controller.invalidate(); if (timer) clearInterval(timer); if (changeTimer) clearTimeout(changeTimer); timer = changeTimer = null; }
};
if (nativePlatform) nativePlatform.setup(panelLifecycle);
else {
  try {
    // An older host treats every context request as a synchronous PS
    // inspection. Never send it background work or canvas notifications.
    async function canvasRequest(path,payload){
      const state=await readHealth();
      if(state.canvasEventsProtocol!==1)return {disabled:true};
      return request(path,payload);
    }
    const stopCanvas=require('./canvas-events.js')(photoshop,canvasRequest);
    observeCanvasHost=stopCanvas.observeHost;
    // The docked properties panel can be closed while the capsule is in use.
    const captionWatch=setInterval(async()=>{
      if(visible||checkingHealth||!observeCanvasHost)return;
      checkingHealth=true;
      try{const health=await readHealth();if(observeCanvasHost)observeCanvasHost(health);}catch(_){}
      finally{checkingHealth=false;}
    },1500);
    window.addEventListener('unload',()=>{clearInterval(captionWatch);observeCanvasHost=null;stopCanvas();},{once:true});
  } catch (error) { /* Generation indicators also refresh on hover. */ }
  try { photoshop.action.addNotificationListener(['select', 'make', 'delete', 'close', 'open', 'placedLayerReplaceContents', 'historyStateChanged'], changed); } catch (error) { /* Reopening the panel explicitly refreshes context. */ }
  uxp.entrypoints.setup({ panels: { 'recast-properties': panelLifecycle } });
}
