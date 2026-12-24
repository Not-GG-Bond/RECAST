'use strict';
(() => {
  const $ = id => document.getElementById(id), native = !!(window.chrome && chrome.webview);
  // Normal placement runs automatically. Manual retry belongs to a paused result.
  window.recastPlacementText = data => {
    if(data.placementPaused)return '回填已暂停 · 可重试';
    const failure=Number(data.batchFailed)>0?` · ${data.batchFailed} 张生成失败`:'';
    if(data.placementRunning)return '正在回填…'+failure;
    const reason=({crop:'完成或取消裁剪后自动回填',editing:'结束编辑后自动回填',modal:'关闭 PS 对话框后自动回填',
      dialog:'关闭 PS 弹窗后自动回填',input:'操作间隙自动回填','quiet-gap':'操作间隙自动回填',
      'other-app':'空闲后自动回填','canvas-read':'读取画布后自动回填',interaction:'操作结束后自动回填',
      'placement-error':'回填暂未成功，稍后自动重试','ps-busy':'PS 忙碌，稍后自动回填'})[data.placementWait];
    return (reason || (data.placementQueued?'已排队 · 将自动回填':'已保存 · 将自动回填'))+failure;
  };
  let activeJobId = null, placementLocked = false, requestingPlacement = false;
  const pending = new Map(); let sequence = 0, settings = {}, models = [], key = '', busy = false, opening = false, switching = false, settingsSaving = false;
  let settingsAttempt = null, settingsBaseline = '', composing = false;
  let generating = false, stopping = false, draftUndo = null;
  document.addEventListener('compositionstart', () => { composing = true; }, true);
  document.addEventListener('compositionend', () => { composing = false; }, true);
  window.addEventListener('blur',()=>{composing=false;});
  let acceptsNext=false, tasks=[], interrupted=[], submission=0, returnList=[], returnBatch='', stopFor='', stopUntil=0;
  function syncJob() {
    const working=hostTaskBusy||hostPendingCount>0;
    busy=generating||smartOutpaintInFlight||(working&&!acceptsNext);
    const waiting = !hostTaskBusy && hostPendingCount > 0;
    const compact=document.body.classList.contains('taskbar-resting');
    $('generate').hidden = busy || (working&&compact); $('cancel').hidden = waiting || (!busy && !(working&&compact));
    const queue=$('queue-open');
    if(queue){queue.hidden=(!tasks.length&&!interrupted.length&&!returnList.length)||compact;queue.textContent=tasks.length>1?'任务 '+tasks.length:tasks.length||returnList.length?'任务':'恢复';}
    $('cancel').disabled = waiting || stopping || !hostTaskBusy;
    const label = waiting ? '待载入' : stopping ? '停止中' : '停止';
    if ($('cancel').textContent !== label) $('cancel').textContent = label;
    $('cancel').title = waiting ? '结果已保存，等待 Photoshop 载入' : stopping ? '正在停止…' : '停止本地任务，已提交的请求仍可能计费';
    $('cancel').setAttribute('aria-label', $('cancel').title);
    $('indicator').classList.toggle('busy', busy);
    $('mode').disabled = busy;
    referenceBusy();
  }
  function generationError(error, action) {
    const text = error.message || '未收到结果';
    if(!/未提交|提交前|尚未发送/.test(text)&&/原任务|重复提交|回执未取得|执行结果尚未确认|可能已接单|结果未知|超时|timeout/i.test(text)){
      window.recastSafety?.warn('unknown');return status(text+' · 请先核对原任务，避免重复计费');
    }
    if (/请先建立选区/.test(text)&&window.recastSafety){window.recastSafety.warn('scope');return status('请先在 PS 中建立选区。');}
    if (/已停止|取消|恢复原|原任务|部分完成|已保存方案|已(?:保存|载入)\s*[1-9]/.test(text)) return status(text);
    const hint = /401|403|未授权/.test(text) ? '检查渠道授权和密钥' : /429|限流/.test(text) ? '稍后再试' :
      /超时|网络|连接|timeout|fetch/i.test(text) ? '先检查网络和渠道任务记录，避免重复计费' : '';
    status([text, hint, `确认后可用当前内容再次点击「${action}」，可能重新计费`].filter(Boolean).join(' · '));
  }
  let moveRepairSession = '', moveRepairPreparing = false, moveRepairSelection = 0;
  let settingsLoaded = !native;
  let references = [], referencesOpen = false, importing = false, pinned = false, mentionsOpen = false, initializing = native;
  const promptEditor = window.createReferencePrompt ? createReferencePrompt($('prompt'), () => references) : null;
  if (window.createReferencePreview) createReferencePreview({ input: $('prompt'),
    resolve: target => {
      if (target.closest('button')) return null;
      const chip = target.closest('.prompt-reference');
      if (chip?.dataset.source === 'current') return { source: 'current' };
      if (chip) return references.find(r => r.mentionId === Number(chip.dataset.referenceId)) || null;
      const card = target.closest('.reference-card'); return card ? references[Array.from($('reference-list').children).indexOf(card)] : null;
    }, open: image => request('preview-image', image), onError: error => { $('status').textContent = error; }
  });
  const draftReady = native ? new Promise(resolve => document.addEventListener('taskbar-draft-restored', resolve, { once: true })) : Promise.resolve();
  document.addEventListener('taskbar-resting-change',syncJob);
  function renderQueue(){
    const list=$('queue-list');if(!list)return;
    if(!tasks.length&&!interrupted.length&&!returnList.length)window.aiFillLayout?.closeQueue?.();
    for(const row of [...list.children])if(!tasks.some(t=>t.id===row.dataset.id)&&!interrupted.some(t=>t.receipt===row.dataset.id)&&!returnList.some(t=>'return-'+t.id===row.dataset.id))row.remove();
    for(const group of returnList){
      const id='return-'+group.id;
      let row=[...list.children].find(r=>r.dataset.id===id);
      if(!row){
        row=document.createElement('div');row.dataset.id=id;row.append(document.createElement('span'));
        for(const stop of [false,true]){
          const b=document.createElement('button');b.type='button';b.textContent=stop?'停止回填':'重试';
          b.onclick=async e=>{
            e.stopPropagation();
            if(stop&&b.textContent==='停止回填'){b.textContent='确认停止';setTimeout(()=>b.textContent='停止回填',3000);return;}
            try{if(await request('place',{batchId:group.id,stop})===false)status('任务正忙或已结束，图片仍保留');}
            catch(err){status(err.message);}
          };row.append(b);
        }
        list.append(row);
      }
      const desc=`${group.document} · ${String(group.created||'').slice(11,19)} · ${group.running?'回填中':group.queued?'已排队':group.paused?'已暂停 '+group.paused+' 张，可重试':'自动回填中 · '+group.count+' 张'}`;
      if(row.firstChild.textContent!==desc)row.firstChild.textContent=desc;
      row.children[1].textContent=group.paused?'重试':'优先回填';
      row.title=desc+' · '+group.id.slice(-6);row.children[1].disabled=group.queued||group.running;row.children[2].disabled=group.running;
    }
    for(const item of interrupted){
      if([...list.children].some(row=>row.dataset.id===item.receipt))continue;
      const row=document.createElement('div'),label=document.createElement('span'),restore=document.createElement('button'),dismiss=document.createElement('button');
      row.dataset.id=item.receipt;label.textContent=item.document+' · 中断';label.title=item.model+' × '+item.count+' · 请核对原任务，避免重复计费';
      restore.type=dismiss.type='button';restore.textContent='取回提示词';dismiss.textContent='忽略';
      if(item.referenceCount)restore.textContent='恢复草稿';
      restore.onclick=async()=>{
        const field=$('prompt'),before=field.value;
        if(composing||importing||references.length||before&&before!==item.prompt){status('请先保存并清空当前草稿和参考图');return;}
        restore.disabled=true;
        try{
          const attached=item.referenceCount?await request('restore-references',{receipt:item.receipt}):[];
          if(composing||importing||references.length||field.value!==before){status('输入内容已变化，未覆盖当前草稿');return;}
          if(item.referenceCount&&attached.length!==item.referenceCount)throw Error('缺少参考图');
          references=attached;
          if(item.workflow && window.aiFillProductSkills?.supports(item.workflow) && item.workflow!=='move-repair' && !$('workflow').value){
            $('workflow').value=item.workflow;
            $('workflow').dispatchEvent(new Event('change',{bubbles:true}));
          }
          field.value=attached.length?item.prompt:String(item.prompt||'').replace(referenceTokens(),'（参考图已移除）');
          renderReferences();field.dispatchEvent(new Event('input',{bubbles:true}));
          status('已取回草稿，请核对参考图、模型及技能。未重新提交');
        }catch(err){status('参考图未能恢复，已保留原任务');}finally{restore.disabled=false;}
      };
      dismiss.onclick=async()=>{try{await request('forget-interrupted',{receipt:item.receipt});interrupted=interrupted.filter(t=>t.receipt!==item.receipt);renderQueue();syncJob();}catch(e){status(e.message);}};
      row.append(label,restore,dismiss);list.append(row);
    }
    for(const t of tasks){
      let row=[...list.children].find(r=>r.dataset.id===t.id);
      if(!row){row=document.createElement('div');row.dataset.id=t.id;
        const label=document.createElement('span'),stop=document.createElement('button');stop.type='button';stop.textContent='停止';
        stop.onclick=async e=>{e.stopPropagation();if(stop.textContent==='停止'){stop.textContent='确认停止';setTimeout(()=>stop.textContent='停止',3000);return;}
          stop.disabled=true;try{if(await request('cancel-queued',{idRun:t.id})===false){stop.disabled=false;status('任务已结束或未找到，未重复停止');}}catch(e){status(e.message);stop.disabled=false;}};
        row.append(label,stop);list.append(row);}
      const label=(t.document||'读取画面')+' · '+(t.waiting?'排队中':t.percent+'%');if(row.firstChild.textContent!==label)row.firstChild.textContent=label;
    }
  }
  let referenceDragDepth = 0, smartOutpaintInFlight = false, hostTaskBusy = false, hostPendingCount = 0;
  const smartOutpaintPrompt = '智能扩图：只补全原图实际画布边界之外的透明或蒙版允许区域。以第一张完整原图为唯一场景依据；原图已有像素、主体数量、轮廓、位置、结构与颜色保持不变。逐边观察实际边界，只延续紧邻边缘可见的材质、线条、透视、纹理、光照和明暗；若边缘是无特征白墙，就延续同一面白墙及其现有明暗，不推断墙后结构。输入图中看不到的开口、窗户、百叶、栏杆、家具或装饰均不得新增；这些词仅举例说明禁止臆造，并非生成目标。不得裁切、抹平、拉伸、重复或重绘原主体，不改变原图区域色调。新增区域只做与相邻边缘相容的自然延续，不模糊或覆盖原图边界。返回完整扩展画面。';
  const fields = ['baseUrl', 'imageModel', 'imageProtocol', 'textModel', 'editPath', 'chatPath', 'extra', 'geminiPath', 'geminiExtra', 'outputDirectory'];
  const defaults = { imageProtocol: 'openai', editPath: '/images/edits', chatPath: '/chat/completions', extra: '{}', geminiPath: '/v1beta/models/{model}:generateContent', geminiExtra: '{}' };
  function status(text) { $('status').dataset.quiet=String(/^(已更新参考图|当前画面已添加为|已添加 .*张参考图|有选区修改局部|设置已保存)/.test(text)); $('status').textContent = text; $('status').title = text; }
  function progress(message) {
    const layerLabel = ({layering:'云端分层中', 'layer-ready':'分层待预览', 'layer-error':'分层失败', 'layer-cancel':'分层已停止'})[message.stage];
    if (layerLabel) {
      $('progress-label').hidden = false;
      $('progress-label').textContent = layerLabel;
      $('progress').hidden = true;
      const seconds = Math.max(0,Math.floor(message.elapsedSeconds || 0));
      $('elapsed').hidden = !message.busy;
      $('elapsed').textContent = `${Math.floor(seconds/60)}:${String(seconds%60).padStart(2,'0')}`;
      return;
    }
    const labels = { capture: '① 读取图像', canvas: '① 准备画布', refine: '① 理解要求', generate: '② 生成中', download: '② 下载结果', compose: '③ 合成结果', waiting: '④ 等待载入', place: '④ 载入中', complete: '✓ 已载入', partial: '部分完成', saved: '✓ 已保存', error: '生成失败', cancelled: '已停止' };
    const active = !!message.busy || !!message.pending;
    $('progress-label').textContent = message.stage === 'generate' && message.batchTotal > 1 ? `② 生成 ${message.batchCurrent}/${message.batchTotal} · 已载入 ${message.batchLoaded || 0}` : labels[message.stage] || ''; $('progress-label').hidden = !labels[message.stage];
    const seconds = Math.max(0, Math.floor(message.elapsedSeconds || 0));
    $('elapsed').hidden = !seconds && !active;
    $('elapsed').textContent = `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
    const bar = $('progress'), total = Math.max(0, Number(message.progressTotal) || 0), done = Math.max(0, Number(message.progressDone) || 0);
    const percent = Math.max(0, Math.min(100, Number(message.progressPercent) || 0));
    bar.hidden = !active && !message.progressId;
    bar.querySelector('span').style.width = `${percent}%`;
    bar.setAttribute('aria-valuemin', '0'); bar.setAttribute('aria-valuemax', '100'); bar.setAttribute('aria-valuenow', String(percent));
    bar.setAttribute('aria-valuetext', total ? `任务步骤已处理 ${done}/${total}，${percent}%${message.batchFailed ? `；${message.batchFailed} 张失败` : ''}` : '等待载入');
    bar.title = total ? `实际任务步骤进度 ${percent}% · 等待期间保持当前进度` : '等待载入';
    if (message.progressId && labels[message.stage]) $('progress-label').textContent += ` · ${percent}%`;
  }
  function request(command, data = {}) {
    if (!native) return Promise.reject(new Error('请从 Photoshop 的「文件 → 自动 → RECAST」打开。'));
    return new Promise((resolve, reject) => {
      const minutes = command === 'generate' ? 44 : 12;
      const id = String(++sequence), timer = setTimeout(() => {
        pending.delete(id);
        const error = new Error(command === 'settings' ? '尚未收到保存结果，不代表保存失败。可以继续编辑或关闭；点击「确认上次保存」只核对原提交，新草稿不会被覆盖。' : command === 'generate' ? '等待超时，原任务可能仍在运行，请先核对渠道记录。' : '操作超时。');
        error.outcomeUnknown = command === 'settings'; reject(error);
      }, ['settings', 'init', 'settings-read', 'prepare-ui-reload', 'api-ping', 'usage-stats', 'custom-skills-list', 'custom-skills-save', 'custom-skills-delete', 'team-config-export', 'team-config-import', 'env-check'].includes(command) ? 8000 : command==='move-repair-begin'?30000:minutes * 60 * 1000);
      pending.set(id, { resolve, reject, timer, settingsOperationId: command === 'settings' ? data.operationId : null });
      try { chrome.webview.postMessage({ id, command, data }); }
      catch (error) { clearTimeout(timer); pending.delete(id); reject(error); }
    });
  }
  if (typeof window !== 'undefined') window.aiFillSend = request;
  function loadImage(src) { return new Promise((resolve, reject) => { const image = new Image(); image.onload = () => resolve(image); image.onerror = () => reject(new Error('无法读取生成图片或选区蒙版。')); image.src = src; }); }
  const imageNormalizer = createImageNormalizer({ request, native, getSmartOutpaint: () => smartOutpaintInFlight });
  const stageTimer = { jobId: '', stage: '', at: 0, buckets: { capture: 0, cloud: 0, compose: 0, place: 0 } };
  function stageBucket(stage) {
    if (stage === 'capture' || stage === 'canvas' || stage === 'prepare' || stage === 'refine') return 'capture';
    if (stage === 'generate' || stage === 'download') return 'cloud';
    if (stage === 'compose' || stage === 'save') return 'compose';
    if (stage === 'place' || stage === 'waiting') return 'place';
    return '';
  }
  function trackStageTiming(message) {
    const now = typeof performance !== 'undefined' ? performance.now() : Date.now();
    if (message.busy && message.jobId && message.jobId !== stageTimer.jobId) {
      stageTimer.jobId = message.jobId; stageTimer.stage = ''; stageTimer.at = now;
      stageTimer.buckets = { capture: 0, cloud: 0, compose: 0, place: 0 };
    }
    const prev = stageBucket(stageTimer.stage);
    if (prev && stageTimer.at > 0) stageTimer.buckets[prev] += Math.max(0, now - stageTimer.at);
    stageTimer.stage = message.stage || '';
    stageTimer.at = now;
    const b = stageTimer.buckets;
    const parts = [];
    if (b.capture >= 100) parts.push('读图 ' + (b.capture / 1000).toFixed(1) + 's');
    if (b.cloud >= 100) parts.push('云端 ' + (b.cloud / 1000).toFixed(1) + 's');
    if (b.compose >= 100) parts.push('合成 ' + (b.compose / 1000).toFixed(1) + 's');
    if (b.place >= 100) parts.push('载入 ' + (b.place / 1000).toFixed(1) + 's');
    return parts.join(' · ');
  }
  if (native) chrome.webview.addEventListener('message', event => {
    const message = event.data;
    if (message.cancelNormalizationId) { imageNormalizer.cancel(message.cancelNormalizationId); return; }
    if(message.moveRepairConsumed && message.moveRepairConsumed===moveRepairSession){
      moveRepairSession='';
      if($('workflow').value==='move-repair'){
        $('workflow').value='';$('workflow').dispatchEvent(new Event('change',{bubbles:true}));
      }
    }
    if (message.referenceMentionPick) { mentions.pick(message.referenceMentionPick.session, message.referenceMentionPick.mentionId); return; }
    if (message.referenceMentionHover) { mentions.highlightNative(message.referenceMentionHover.session, message.referenceMentionHover.mentionId); return; }
    if (message.referenceMentionDismiss !== undefined) { mentions.dismiss(message.referenceMentionDismiss); return; }
    if (typeof message.chatVisible === 'boolean') updateChatVisibility(message.chatVisible);
    if (Number.isInteger(message.effectiveBatchCount) && message.effectiveBatchCount >= 1 && message.effectiveBatchCount <= 4) {
      const count = $('count');
      if (count.dataset.requestedCount !== undefined) { count.value = String(message.effectiveBatchCount); if (window.aiFillLayout) window.aiFillLayout.sync(); }
      return;
    }
    if (typeof message.taskbarFocused === 'boolean') {
      if (document.body) document.body.classList.toggle('taskbar-inactive', !message.taskbarFocused);
      if (!message.taskbarFocused) mentions.close();
      return;
    }
    if (message.promptFromChat !== undefined) { acceptChatTransfer(message); return; }
    if (typeof message.reusePrompt === 'string') {
      const box = $('prompt');
      if (box) { box.value = message.reusePrompt; box.dispatchEvent(new Event('input', { bubbles: true })); box.focus(); }
      status('已从属性面板回填提示词，可继续微调');
      return;
    }
    if (message.normalizeId) { imageNormalizer.normalize(message); return; }
    if(Array.isArray(message.interrupted)){
      interrupted=message.interrupted;renderQueue();syncJob();
    }
    if (message.status !== undefined) {
      const timingSummary = trackStageTiming(message);
      status(message.status);
      if (message.resolutionInfo !== undefined) {
        const infoText = message.resolutionInfo || '';
        const fullInfo = timingSummary && !message.busy ? (infoText ? infoText + ' · ' + timingSummary : timingSummary) : infoText;
        $('resolution-info').textContent = fullInfo;
        $('resolution-info').title = timingSummary ? (infoText ? infoText + '\n耗时分布：' + timingSummary : '耗时分布：' + timingSummary) : infoText;
      }
      if (!message.busy || message.jobId !== activeJobId) stopping = false;
      if(activeJobId!==message.jobId||!message.busy){stopFor='';stopUntil=0;}
      activeJobId = message.jobId;returnBatch=message.batchId||'';returnList=message.returnList||[];
      acceptsNext=message.acceptsNext===true;tasks=message.taskList||[];renderQueue();
      if(acceptsNext && tasks.length && generating && tasks.some(t=>t.client===submission)){generating=false;delete $('count').dataset.requestedCount;}
      hostTaskBusy = !!message.busy; hostPendingCount = Math.max(0, Number(message.pending) || 0);
      syncJob(); progress(message);
      placementLocked = !!message.pending && !!(message.placementQueued || message.placementRunning);
      $('place').hidden = !message.pending || !message.placementPaused;
      $('place').disabled = requestingPlacement || placementLocked;
      $('place').textContent = placementLocked ? (message.placementQueued ? '已排队' : '回填中') : `重试载入 (${message.pending})`; return;
    }
    // A receipt can arrive after its short UI wait expired. It belongs to the
    // immutable submitted draft, never to whatever the user is editing now.
    if (message.settingsOperationId) acceptSettingsReceipt(message);
    const task = pending.get(message.id); if (!task) return; clearTimeout(task.timer); pending.delete(message.id);
    if (message.ok) task.resolve(message.value); else task.reject(new Error(message.error || '操作未完成。'));
  });
  async function updateLayout() {
    const composer = !!(window.aiFillLayout && window.aiFillLayout.active());
    const showReferences = composer || (referencesOpen && references.length > 0);
    document.body && document.body.classList.toggle('settings-open', opening);
    $('settings').hidden = !opening; $('references-panel').hidden = opening || !showReferences;
    $('references-open').setAttribute('aria-expanded', String(!opening && showReferences));
    try { await request('expand', { open: opening, referencesOpen: showReferences, mentionsOpen, optionsOpen: !!(window.aiFillLayout && window.aiFillLayout.optionsOpen()) }); } catch (error) { status(error.message); }
  }
  document.addEventListener('taskbar-layout-change', updateLayout);
  document.addEventListener('taskbar-options-change', updateLayout);
  let currentPreviewRequest = null;
  const mentions = createReferenceMentions({ input: $('prompt'), panel: $('reference-mentions'), list: $('reference-mention-list'), getReferences: () => references, referenceAt: position => promptEditor && promptEditor.referenceAt(position), getAnchorRect: position => promptEditor?.rangeRect(position) || null,
    presentNative: data => { if (native) chrome.webview.postMessage({ command: 'reference-mentions', data }); },
    blocked: () => busy || switching || importing || opening, onOpenChange: open => { mentionsOpen = open; },
    getCurrentPreview: () => currentPreviewRequest || (currentPreviewRequest = request('preview-current-canvas').finally(() => { currentPreviewRequest = null; })),
    onCurrentPreview: preview => promptEditor?.setCurrentReference(preview)
  });
  async function expand(open) { if(open){window.aiFillLayout?.closeMenu?.();window.aiFillLayout?.closeOptions();window.aiFillLayout?.closeSkills();window.aiFillChannelPicker?.close();window.aiFillSelects?.close();} opening = open; mentions.close(); referenceBusy(); await updateLayout(); }
  function updateChatVisibility(visible) {
    const button = $('chat-open');
    button.setAttribute('aria-expanded', String(visible)); button.setAttribute('aria-pressed', String(visible));
    button.title = visible ? '收起创作' : '打开创作';
  }
  let chatToggling = false;
  updateChatVisibility(false);
  $('chat-open').onclick = async () => {
    if (chatToggling) return;
    chatToggling = true; $('chat-open').setAttribute('aria-busy', 'true');
    try { const state = await request('chat-open'); if (state && typeof state.visible === 'boolean') updateChatVisibility(state.visible); }
    catch (error) { status(error.message); }
    finally { chatToggling = false; $('chat-open').removeAttribute('aria-busy'); }
  };
  async function acceptChatTransfer(message) {
    const reject = async text => { status(text); if (message.generateFromChat) await request('chat-generation-reject', { chatRequestId: message.generateFromChat, error: text }); };
    try {
      if (busy || importing || switching || opening || initializing || composing || document.querySelector('dialog[open]')) { await reject('任务栏正在处理操作，请完成后再从对话传入提示词和参考图。'); return; }
      if (Array.isArray(message.referencesFromChat)) {
        const incoming = message.referencesFromChat.map((reference, index) => ({ ...reference, mentionId: index + 1 }));
        importing = true; referenceBusy(); if (promptEditor) $('prompt').contentEditable = 'false';
        try { await request('reference-draft', { references: incoming }); }
        finally { importing = false; if (promptEditor) $('prompt').contentEditable = 'true'; referenceBusy(); }
        // Replace as one new draft; remapping the old taskbar labels would corrupt the chat's numbering.
        references = incoming; $('prompt').value = message.promptFromChat;
        renderReferences(false);
        referencesOpen = incoming.length > 0; updateLayout();
      } else $('prompt').value = message.promptFromChat;
      $('prompt').dispatchEvent(new Event('input', { bubbles: true }));
      if (message.generateFromChat) await generate(message.generateFromChat);
      else status('已填入 Codex 回复' + (Array.isArray(message.referencesFromChat) ? `与 ${references.length} 张参考图` : '') + ' · 确认后点击生成');
    } catch (error) { await reject(error.message); }
  }
  if (window.createReferenceReorder) createReferenceReorder({ list: $('reference-list'), selector: '.reference-card', getItems: () => references, blocked: () => busy || importing || switching || opening,
    move: (from, to) => { const next = references.slice(); next.splice(to, 0, next.splice(from, 1)[0]); replaceReferences(next); renderReferences(); updateLayout(); }, onError: error => status(error.message) });
  function replaceReferences(next) {
    draftUndo = null;
    const mapping = {}, normalized = next.map((reference, index) => ({ ...reference, mentionId: index + 1 }));
    const same = (a, b) => a === b || (a.source === 'canvas' && b.source === 'canvas');
    const liveIds = new Set(Array.from($('prompt').value.matchAll(referenceTokens('', true)), match => Number(match[2])));
    // Old and removed references are remapped in one pass, including undo/redo.
    // Unknown stale labels cannot be rebound when a new image takes their number.
    const ids = promptEditor ? promptEditor.referenceIds() : Array.from($('prompt').value.matchAll(referenceTokens('', true)), match => Number(match[2]));
    for (const id of ids) if (id > 0 && id <= next.length) {
      // A currently typed "图1" may intentionally describe the first image
      // the user is about to attach. Undo-only stale labels still stay detached.
      const newlyAdded = !references.some(reference => same(reference, next[id - 1]));
      if (!newlyAdded || !liveIds.has(id)) mapping[id] = null;
    }
    for (const reference of references) {
      const index = next.findIndex(item => same(reference, item));
      mapping[reference.mentionId] = index < 0 ? null : index + 1;
    }
    if (promptEditor) promptEditor.remapReferenceIds(mapping, () => { references = normalized; });
    else {
      const value = $('prompt').value.replace(referenceTokens('', true), (match, prefix, id) => !Object.prototype.hasOwnProperty.call(mapping, Number(id)) ? match : mapping[Number(id)] === null ? '（参考图已移除）' : prefix + mapping[Number(id)]);
      references = normalized; $('prompt').value = value; $('prompt').dispatchEvent(new Event('input', { bubbles: true }));
    }
  }
  function referenceBusy() {
    if (!busy && !switching) resumeCatalog();
    $('settings-open').disabled = switching || initializing || settingsSaving;
    $('promptMode').disabled = busy || importing || switching || initializing;
    $('resolution').disabled = opening || busy || switching || importing || initializing;
    $('model').disabled = opening || busy || switching || importing || initializing;
    $('color-preset').disabled = busy || importing || switching || initializing;
    $('draft-clear').disabled = opening || busy || importing || switching || initializing;
    if (busy || importing) mentions.close();
    $('count').disabled = opening || busy || importing || switching || initializing || $('workflow').value === 'stainless';
    $('reference-add').disabled = busy || importing;
    $('reference-canvas').disabled = busy || importing || switching;
    $('reference-canvas').title=references.some(r=>r.source==='canvas')?'替换上一张 PS 画面参考图':'添加当前 PS 画面为参考图';
    $('canvas-copy').disabled = busy || importing || switching || initializing;
    $('reference-files').disabled = busy || importing;
    $('generate').disabled = opening || busy || switching || importing || initializing || moveRepairPreparing || !settingsLoaded;
    for (const control of $('reference-list').querySelectorAll('button')) control.disabled = busy || importing;
    if (!$('reference-drop').hidden) showReferenceDrop();
    if (window.aiFillLayout) window.aiFillLayout.sync();
    document.dispatchEvent(new Event('smart-outpaint-state'));
  }
  function renderReferences(persist = true) {
    const list = $('reference-list'); list.replaceChildren();
    references.forEach((reference, index) => {
      const card = document.createElement('article'); card.className = 'reference-card'; card.dataset.source = reference.source || 'upload';
      card.draggable = true; card.tabIndex = 0; card.setAttribute('aria-label', `参考图 ${reference.mentionId}，拖动排序，Alt 加左右方向键移动`);
      const image = document.createElement('img'); image.src = reference.dataUrl; image.alt = `参考图 ${reference.mentionId}`;
      image.draggable = false;
      card.title = `@参考图${reference.mentionId} · ${reference.name} · ${reference.width}×${reference.height} · 双击放大 · 拖动调整顺序`;
      const number = document.createElement('span'); number.className = 'reference-number'; number.textContent = reference.mentionId;
      const remove = document.createElement('button'); remove.type = 'button'; remove.className = 'reference-remove'; remove.textContent = '×'; remove.setAttribute('aria-label', `删除参考图 ${reference.mentionId}`);
      remove.onclick = () => { if (busy || importing) return; try { const before = snapshotDraft(); replaceReferences(references.filter((_, position) => position !== index)); renderReferences(); rememberRemoval(before); updateLayout(); } catch (error) { status(error.message); } };
      const mention = document.createElement('button'); mention.type = 'button'; mention.className = 'reference-mention'; mention.textContent = '@';
      mention.title = `插入 @参考图${reference.mentionId}`; mention.setAttribute('aria-label', mention.title);
      mention.onpointerdown = event => event.preventDefault(); mention.onclick = () => mentions.insert(reference);
      card.append(image, number, remove, mention); list.appendChild(card);
    });
    $('references-open').textContent = `参考图 (${references.length})`;
    $('references-open').setAttribute('aria-label', `引用参考图 · 已添加 ${references.length} 张`);
    referenceBusy();
    if (native && persist) request('reference-draft', { references }).catch(error => status(`参考图暂未保存：${error.message}`));
    mentions.close();
    if (promptEditor) promptEditor.refresh(true);
  }
  function snapshotDraft() {
    const input = $('prompt');
    return { references, referencesOpen, prompt: input.value, start: input.selectionStart, end: input.selectionEnd, workflow: $('workflow').value };
  }
  function rememberRemoval(before) {
    draftUndo = { before, after: snapshotDraft() };
    status('已移除 · Ctrl+Z 撤销' + (before.workflow === 'move-repair' && !$('workflow').value ? '（移动修复需重新选择）' : ''));
  }
  for (const id of ['prompt','workflow']) $(id).addEventListener(id === 'prompt' ? 'input' : 'change', () => { draftUndo = null; });
  document.addEventListener('keydown', event => {
    if (!draftUndo || event.defaultPrevented || composing || event.isComposing || event.keyCode === 229 || event.repeat ||
        !(event.ctrlKey || event.metaKey) || event.shiftKey || event.altKey || event.key.toLowerCase() !== 'z' || opening || busy || switching || importing || initializing) return;
    if (document.querySelector('dialog[open]:not(#reference-manager)') ||
        (!$('prompt').contains(event.target) && event.target.closest?.('input,textarea,[contenteditable=true]'))) return;
    const { before, after } = draftUndo; draftUndo = null;
    if (references !== after.references || $('prompt').value !== after.prompt || $('workflow').value !== after.workflow) return;
    event.preventDefault(); event.stopImmediatePropagation();
    references = before.references; referencesOpen = before.referencesOpen;
    const input = $('prompt'); input.value = before.prompt;
    if (before.workflow !== after.workflow && before.workflow !== 'move-repair') {
      $('workflow').value = before.workflow;
      const change = new Event('change', { bubbles: true }); change.localDraftRestore = true; $('workflow').dispatchEvent(change);
    }
    renderReferences();
    if (!window.aiFillReferenceManager?.isOpen()) input.setSelectionRange(before.start, before.end);
    input.dispatchEvent(new Event('input', { bubbles: true })); updateLayout();
    status(before.workflow === 'move-repair' && !after.workflow ? '已恢复内容，请重新选择移动修复' : '已撤销移除');
  }, true);
  $('draft-clear').onpointerdown = event => event.preventDefault();
  $('draft-clear').onclick = async () => {
    if(composing){status('请先确认输入法候选文字，再清空草稿');return;}
    if (opening || busy || importing || switching || initializing) return;
    const before = snapshotDraft();
    if (!before.prompt && !before.references.length) return;
    importing = true; referenceBusy(); mentions.close();
    try {
      // Clearing is a draft reset, not a settings reset. Capture the ordinary
      // controls before the workflow change below; refreshModel() may restore
      // the channel default while the hidden skill selector is being cleared.
      const preservedCount = $('count').value;
      const preservedCountExplicit = $('count').dataset.countExplicit;
      const preservedMode = $('mode').value;
      const preservedPromptMode = $('promptMode').value;
      references = []; referencesOpen = false;
      $('prompt').value = '';
      $('prompt').setSelectionRange(0, 0);
      $('prompt').dispatchEvent(new Event('input', { bubbles: true }));
      // A clear removes the selected skill as well as its hidden state, but it
      // must not reset the user's ordinary mode/count preferences.
      if ($('workflow').value) $('workflow').value = '';
      $('workflow').dispatchEvent(new Event('change',{bubbles:true}));
      $('mode').value = preservedMode;
      $('promptMode').value = preservedPromptMode;
      $('count').value = preservedCount;
      if (preservedCountExplicit !== undefined) $('count').dataset.countExplicit = preservedCountExplicit;
      renderReferences(false);
      // Clearing is a destructive reset, not a reference-removal checkpoint:
      // Ctrl+Z must not resurrect a stale prompt or images that were already
      // explicitly cleared by the user. Persist the empty taskbar draft and
      // the empty native reference draft as one user-visible operation.
      draftUndo = null;
      status('已清空提示词与参考图');
      window.recastSaveDraft?.();
      window.recastFlushDraft?.();
      if(native)await request('reference-draft',{references:[]});
      await updateLayout();
      await waitForInitialDraft('草稿尚未恢复，暂未覆盖已保存的数量和生成偏好。');
    } catch (error) { status(error.message); }
    finally { importing = false; referenceBusy(); }
  };
  $('references-open').onclick = () => {
    if (opening) return;
    if (busy || importing) return;
    if (!references.length) { $('reference-files').click(); return; }
    if (window.aiFillLayout && window.aiFillLayout.active()) {
      const input = $('prompt'); input.focus(); const caret = input.selectionStart;
      if (!/[@＠][^@＠\s]*$/.test(input.value.slice(0, caret))) input.setRangeText('@', caret, input.selectionEnd, 'end');
      input.dispatchEvent(new Event('input', { bubbles: true })); mentions.refresh(); return;
    }
    referencesOpen = !referencesOpen; expand(false);
  };
  $('reference-add').onclick = () => { if (!busy && !importing) $('reference-files').click(); };
  $('reference-canvas').onpointerdown = event => event.preventDefault();
  $('canvas-copy').onpointerdown = event => event.preventDefault();
  $('canvas-copy').onclick = async () => {
    if (busy || importing || switching || initializing) return;
    importing = true; referenceBusy(); status('正在无损复制 PS 当前画面…');
    try {
      const image = await request('copy-current-canvas');
      status(`已复制当前画面 · ${image.width}×${image.height} · ${image.bitDepth} 位无损 PNG`);
    } catch (error) { status(error.message); }
    finally { importing = false; referenceBusy(); }
  };
  $('reference-canvas').onclick = async () => {
    if(composing){status('请先确认输入法候选文字，再更新参考图');return;}
    if (busy || importing || switching) return;
    importing = true; referenceBusy(); status('正在读取 PS 当前画面…');
    try {
      const snapshot = await prepareReferenceData(await request('capture-current-reference'));
      snapshot.source = 'canvas'; snapshot.mentionId = 1;
      const existing = references.find(reference => reference.source === 'canvas');
      const next = [snapshot, ...references.filter(reference => reference.source !== 'canvas')];
      replaceReferences(next);
      referencesOpen = true; renderReferences(); await expand(opening);
      status(existing ? '已更新参考图 1 · 当前 PS 画面' : '当前画面已添加为参考图 1 · 其它参考图及提示词引用已顺延');
    } catch (error) { status(error.message); }
    finally { importing = false; referenceBusy(); }
  };
  async function addReferenceFiles(files) {
    if (!files.length) return;
    if (busy) { status('正在生成，请完成或停止当前任务后再添加参考图。'); return; }
    if (importing) { status('正在读取参考图，请稍候再添加。'); return; }
    importing = true; referenceBusy(); status('正在读取参考图…');
    try {
      const added = [];
      for (const file of files) added.push(await prepareReference(file));
      const next = references.concat(added);
      replaceReferences(next); renderReferences(); status(`已添加 ${references.length} 张参考图 · 提示词输入 @ 可选择引用`);
      referencesOpen = true; await expand(opening);
    } catch (error) { status(error.message); }
    finally { importing = false; referenceBusy(); }
  }
  $('reference-files').onchange = () => {
    const files = Array.from($('reference-files').files || []); $('reference-files').value = '';
    return addReferenceFiles(files);
  };
  function isReferenceFileDrag(event) {
    const transfer = event.dataTransfer;
    return !!transfer && (Array.from(transfer.types || []).includes('Files') || Array.from(transfer.items || []).some(item => item.kind === 'file') || !!(transfer.files && transfer.files.length));
  }
  function showReferenceDrop() {
    const blocked = busy || importing, overlay = $('reference-drop');
    overlay.hidden = false; overlay.classList.toggle('blocked', blocked);
    overlay.textContent = busy ? '正在生成 · 完成或停止后可拖入参考图' : importing ? '正在读取参考图 · 请稍候' : '松开添加参考图 · PNG / JPEG / WebP';
    return !blocked;
  }
  function clearReferenceDrop() { referenceDragDepth = 0; $('reference-drop').hidden = true; }
  document.addEventListener('dragenter', event => {
    if (!isReferenceFileDrag(event)) return;
    event.preventDefault(); referenceDragDepth++; showReferenceDrop();
  });
  document.addEventListener('dragover', event => {
    if (!isReferenceFileDrag(event)) return;
    event.preventDefault(); event.dataTransfer.dropEffect = showReferenceDrop() ? 'copy' : 'none';
  });
  document.addEventListener('dragleave', event => {
    if (!referenceDragDepth && $('reference-drop').hidden) return;
    referenceDragDepth = Math.max(0, referenceDragDepth - 1); if (!referenceDragDepth) clearReferenceDrop();
  });
  document.addEventListener('drop', event => {
    const fileDrag = isReferenceFileDrag(event); clearReferenceDrop();
    if (!fileDrag) return;
    event.preventDefault(); event.stopPropagation();
    // Snapshot files while the drop event still grants access to the data store.
    return addReferenceFiles(Array.from(event.dataTransfer.files || []));
  });
  document.addEventListener('dragend', clearReferenceDrop);
  document.addEventListener('paste', async event => {
    if (opening) return;
    const transfer = event.clipboardData;
    const files = Array.from(transfer?.files || []);
    const incoming = files.length ? files : Array.from(transfer?.items || []).filter(item => item.kind === 'file' && item.type.startsWith('image/')).map(item => item.getAsFile()).filter(Boolean);
    if (incoming.length) { event.preventDefault(); event.stopPropagation(); return addReferenceFiles(incoming); }
    if (!native || transfer?.getData('text/plain')) return;
    try {
      if (busy || importing) return;
      const images = await request('clipboard-reference');
      if (!images.length) return;
      const pasted = images.map(image => { const [header, data] = image.dataUrl.split(','); return new File([Uint8Array.from(atob(data), c => c.charCodeAt(0))], image.name, { type: header.slice(5, header.indexOf(';')) }); });
      await addReferenceFiles(pasted);
    } catch (error) { status(error.message); }
  });
  clearReferenceDrop();
  function modelOptions() {
    for (const id of ['model', 'modelPreset']) {
      const select = $(id); select.replaceChildren();
      for (const model of models) select.add(new Option(model.label, model.id));
      select.add(new Option(id === 'model' ? '自定义模型' : '自定义', 'custom'));
    }
    refreshModel();
  }
  function flowithModelLabel(model) {
    const title=(model.title || model.id || '').replace(/^Nano /i,'').replace(/^Banana Pro$/i,'Banana Pro');
    return title+' · Flowith';
  }
  function isFlowith() { return settings.generationChannel === 'flowith'; }
  function isDesignFlow() { return settings.generationChannel === 'designflow'; }
  function restoreChannelCount() {
    const control = $('count'), channel = settings.generationChannel || 'api';
    if (control.dataset.requestedCount !== undefined || !settingsLoaded) return;
    const value = settings[channel+'Count'] || '1';
    control.dataset.channel = channel;
    control.value = value;
    control.dataset.countExplicit = String(settings[channel+'CountExplicit'] ?? (String(value) !== '1'));
  }
  let catalogPending = false;
  function refreshCatalog() {
    catalogPending = busy || switching || !!window.aiFillSelects?.isOpen();
    if (!catalogPending) refreshModel();
  }
  function resumeCatalog() { if (catalogPending) queueMicrotask(refreshCatalog); }
  document.addEventListener('click', resumeCatalog);
  document.addEventListener('keyup', resumeCatalog);
  function refreshModel() {
    restoreChannelCount();
    const list=window.aiFillFlowith?.models() || [];
    $('model').replaceChildren();
    const mergeApiCatalog=(catalog,base)=>{
      const merged=[],seen=new Set(),presetLabels=new Map();
      if(Array.isArray(base))for(const m of base)if(m&&m.id&&m.label&&m.label!==m.id)presetLabels.set(m.id,m.label);
      const add=m=>{
        if(!m||!m.id)return;
        const k=(m.protocol||'gemini')+':'+m.id;if(seen.has(k))return;seen.add(k);
        const label=(!m.label||m.label===m.id)&&presetLabels.has(m.id)?presetLabels.get(m.id):(m.label||m.id);
        merged.push({...m,label});
      };
      if(Array.isArray(catalog))for(const m of catalog)add(m);
      if(Array.isArray(base))for(const m of base)add(m);
      return merged;
    };
    const apiModels=mergeApiCatalog(settings.apiModelCatalog,models);
    const cloud=document.createElement('optgroup');cloud.label='云端模型';
    for(const m of apiModels)cloud.append(new Option(m.label||m.id,m.id));
    cloud.append(new Option('自定义模型…','custom'));$('model').append(cloud);
    const flow=document.createElement('optgroup');flow.label='Flowith';
    for(const m of list)flow.append(new Option(m.title || m.id,'flowith:'+m.id));$('model').append(flow);
    for(const channel of ['dreamina','libtv']){
      const group=document.createElement('optgroup');group.label=channel==='dreamina'?'即梦 · 通过 DES':'LibTV · 通过 DES';
      for(const m of window.aiFillDesignFlow?.models() || [])if(m.channel===channel){const option=new Option(m.title,'designflow:'+m.id);option.disabled=!m.supported;option.title=m.reason || '';group.append(option);}
      $('model').append(group);
    }
    if(isDesignFlow()){
      const m=window.aiFillDesignFlow?.models().find(m=>m.id===settings.designflowModel);
      if(!m)$('model').add(new Option((settings.designflowModel || '连接 DesignFlow')+' · DES','designflow:'+(settings.designflowModel || '')));
      $('model').value='designflow:'+(settings.designflowModel || '');$('model').title='DesignFlow · '+(m?.title || settings.designflowModel || '未连接');
      $('resolution').replaceChildren();$('resolution').add(new Option('自动清晰度','auto'));for(const size of m?.capabilities?.supportedImageSizes || [settings.designflowSize || '2K'])if(size!=='auto')$('resolution').add(new Option(size,size));
      $('resolution').value=settings.designflowSize || '2K';

      $('color-preset').value=settings.colorPreset || 'none';window.aiFillSelects?.sync();return;
    }
    if(isFlowith()) {
      if(settings.flowithModel && !list.some(m=>m.id===settings.flowithModel))$('model').add(new Option(settings.flowithModel+' · Flowith','flowith:'+settings.flowithModel));
      $('model').value='flowith:'+(settings.flowithModel || ''); $('model').title='Flowith 官方 Cowork · '+(settings.flowithModel || '');
      $('resolution').replaceChildren();
      $('resolution').add(new Option('自动清晰度','auto'));
      const m=list.find(m=>m.id===settings.flowithModel);
      const offered=m?.sizesByAspect?.[settings.flowithAspect] || m?.supportedImageSizes;
      for(const size of offered?.length ? offered : [settings.flowithSize || '2k'])if(size!=='auto') $('resolution').add(new Option(size.toUpperCase(),size));
      $('resolution').value=settings.flowithSize || '2k'; $('color-preset').value=settings.colorPreset || 'none';
      if(window.aiFillSelects)window.aiFillSelects.sync(); return;
    }
    const preset = models.find(model => model.id === settings.imageModel && model.protocol === settings.imageProtocol);
    const tiers=preset?.supportsResolutionTiers ?? (settings.imageProtocol==='gemini' || ['gpt-image-2.5-sunburst','seedream-5-pro'].includes(settings.imageModel));
    $('resolution').replaceChildren();
    for(const [value,label] of [['auto','自动清晰度'],['1K','请求 1K'],['2K','请求 2K'],['4K','请求 4K'],['default','平台默认']]) {
      if(!tiers && ['1K','2K','4K'].includes(value))continue;
      $('resolution').add(new Option(label,value));
    }
    if(!tiers && ['1K','2K','4K'].includes(settings.resolution)) {
      const stale=new Option(settings.resolution+'（未适配，请重新选择）',settings.resolution);stale.disabled=true;$('resolution').add(stale);
    }
    const material=$('workflow').value === 'stainless';
    $('model').value = preset ? preset.id : 'custom';
    $('model').title = (preset ? preset.label : '自定义模型') + ' · ' + (settings.imageModel || '');
    $('resolution').value = settings.resolution || 'auto';
    $('color-preset').value = settings.colorPreset || 'none';
    if (window.aiFillSelects) window.aiFillSelects.sync();
  }
  function protocolOptions() {
    $('openai-options').hidden = $('imageProtocol').value !== 'openai';
    $('gemini-options').hidden = $('imageProtocol').value !== 'gemini';
  }
  function matchPreset() {
    const preset = models.find(model => model.id === $('imageModel').value.trim() && model.protocol === $('imageProtocol').value);
    $('modelPreset').value = preset ? preset.id : 'custom'; protocolOptions();
    if (window.aiFillSelects) window.aiFillSelects.sync();
  }
  $('modelPreset').onchange = () => {
    const preset = models.find(model => model.id === $('modelPreset').value);
    if (preset) { $('imageModel').value = preset.id; $('imageProtocol').value = preset.protocol; }
    protocolOptions();
  };
  $('imageModel').oninput = matchPreset; $('imageProtocol').onchange = matchPreset;
  $('model').onchange = async () => {
    if(opening || busy || switching || importing || initializing){refreshModel();return;}
    const choice=$('model').value,channel=choice.startsWith('designflow:')?'designflow':choice.startsWith('flowith:')?'flowith':'api',model=channel==='designflow'?choice.slice(11):channel==='flowith'?choice.slice(8):choice;
    if (model === 'custom' && channel==='api') { refreshModel(); openSettings(); return; }
    switching = true; referenceBusy();
    try { settings = await request('select-model',{channel,model,countExplicit:$('count').dataset.countExplicit==='true',count:$('count').dataset.requestedCount || $('count').value || '1'}); refreshModel(); window.aiFillFlowith?.open(settings);window.aiFillDesignFlow?.open(settings); }
    catch (error) { refreshModel(); status(error.message); }
    finally { switching = false; referenceBusy(); }
  };
  $('resolution').onchange = async () => {
    if (opening || busy || switching) { refreshModel(); return; }
    switching = true; referenceBusy();
    try { settings = await request(isDesignFlow()?'designflow-settings':isFlowith()?'flowith-settings':'select-resolution',isDesignFlow()?{designflowSize:$('resolution').value}:isFlowith()?{flowithSize:$('resolution').value}:{ resolution: $('resolution').value }); window.aiFillFlowith?.open(settings); status('清晰度已保存 · 以接口实际返回像素为准'); }
    catch (error) { $('resolution').value = isDesignFlow()?settings.designflowSize || '2K':isFlowith()?settings.flowithSize || '2k':settings.resolution || 'auto'; status(error.message); }
    finally { switching = false; referenceBusy(); }
  };
  $('color-preset').onchange = async () => {
    if (busy || switching) { $('color-preset').value = settings.colorPreset || 'none'; return; }
    switching = true; referenceBusy();
    try {
      settings = await request('select-color-preset', { colorPreset: $('color-preset').value });
      status(settings.colorPreset === 'none' ? '调色预设已关闭 · 后续生成保留 API 色调' : '我的调色预设已启用 · 对所有模型的后续生成生效');
    } catch (error) { $('color-preset').value = settings.colorPreset || 'none'; status(error.message); }
    finally { switching = false; referenceBusy(); if (window.aiFillSelects) window.aiFillSelects.sync(); }
  };
  function settingsDirty() { return opening && settingsDraftSignature() !== settingsBaseline; }
  function finishSettings() {
    window.apiProfiles?.close(); $('apiKey').value = ''; settingsBaseline = ''; expand(false);
    ($('composer-more')?.offsetWidth?$('composer-more'):$('settings-open')).focus({preventScroll:true});
  }
  function closeSettings() {
    if (settingsSaving || !opening || document.querySelector('dialog[open]')) return;
    if (!settingsDirty()) return finishSettings();
    const dialog = document.createElement('dialog'); dialog.className = 'path-dialog';
    dialog.setAttribute('aria-label', '设置尚未保存');
    dialog.innerHTML = '<form method="dialog"><h2>设置尚未保存</h2><div class="path-dialog-actions"><button value="edit" autofocus>继续编辑</button><button value="discard">放弃更改</button><button value="save" class="primary">保存</button></div></form>';
    const pendingSave = settingsAttempt;
    if (pendingSave) dialog.querySelector('[value=save]').textContent = '确认上次保存';
    dialog.onclose = () => {
      dialog.remove();
      if (dialog.returnValue === 'discard') finishSettings();
      else if (dialog.returnValue === 'save' && pendingSave === settingsAttempt) $('settings-form').requestSubmit();
    };
    document.body.append(dialog); dialog.showModal();
  }
  const parameterIds=['extra','geminiExtra'];
  function validateParameter(id){
    const input=$(id),hint=$(id+'-hint');let message='';
    try{
      const value=JSON.parse(input.value.trim()||'{}');
      if(!value || typeof value!=='object'||Array.isArray(value))message='请用 { } 包住参数，或留空。';
    }catch{message='JSON 格式有误，请检查双引号、逗号和括号。';}
    hint.textContent=message;hint.hidden=!message;input.setAttribute('aria-invalid',String(!!message));
    return !message;
  }
  for(const id of parameterIds){
    const hint=document.createElement('small');hint.id=id+'-hint';hint.className='parameter-hint';hint.hidden=true;hint.setAttribute('role','alert');
    $(id).after(hint);$(id).setAttribute('aria-describedby',hint.id);
    $(id).addEventListener('input',()=>validateParameter(id));
  }
  function openSettings() {
    if (opening || switching) return;
    if (initializing || !settingsLoaded) { status('尚未读取已保存的设置，请先重试读取。'); return; }
    // A timed-out reply does not mean the host rejected the save. Reopening
    // must show that pending submission, including its key, rather than the
    // obsolete confirmed baseline which could otherwise be saved over it.
    const submitted = settingsAttempt?.data;
    const formSettings = submitted ? submitted.settings : settings;
    for (const id of fields) $(id).value = formSettings[id] || defaults[id] || '';
    for (const id of ['remember', 'refine', 'sendMask']) $(id).checked = formSettings[id] === undefined ? id !== 'remember' : !!formSettings[id];
    parameterIds.forEach(validateParameter);
    $('apiKey').value = submitted ? submitted.apiKey : key; window.apiProfiles?.open(formSettings,models,matchPreset); $('error').hidden = true; matchPreset(); window.aiFillFlowith?.open(formSettings);window.aiFillDesignFlow?.open(formSettings);
    // Opening settings writes values into the existing fields without firing
    // input events. Refresh the provider summary explicitly so a previously
    // shown "待配置" label cannot survive after saved API values are loaded.
    document.dispatchEvent(new Event('channel-catalog-state')); document.dispatchEvent(new Event('settings-opened')); settingsBaseline = settingsDraftSignature(); expand(true);
    if (submitted) status('上次保存结果尚待确认 · 当前显示的是该次提交，点击「确认上次保存」核对后可继续保存。');
  }
  $('settings-open').onclick = () => {
    if (initializing || settingsSaving) return;
    if (!settingsLoaded) { loadInitial('settings-read').then(() => { if(settingsLoaded)openSettings(); }); return; }
    opening ? closeSettings() : openSettings();
  };
  $('settings-close').onclick = closeSettings;
  $('output-directory-choose').onclick = () => window.aiFillPathDialog({
    title: '结果保存目录', label: '文件夹路径', action: '采用此路径',
    value: $('outputDirectory').value, placeholder: $('outputDirectory').placeholder,
    browse: directory => request('choose-output-directory', {directory}),
    apply: directory => { $('outputDirectory').value = directory; }
  });
  $('output-directory-default').onclick = () => { $('outputDirectory').value = ''; };
  function refreshFlowithOptions(apply) {
    const clean = opening && !settingsDirty() && !settingsAttempt;
    apply();
    if (clean) settingsBaseline = settingsDraftSignature();
  }
  function settingsDraftSignature() {
    return JSON.stringify([...fields,'remember','refine','sendMask','apiKey','generation-channel','flowith-aspect','flowith-size']
      .map(id => [$(id)?.value, $(id)?.checked]).concat([window.apiProfiles?.signature()]));
  }
  function settingsWait(waiting) {
    settingsSaving = waiting;
    $('settings-open').disabled = initializing || waiting;
    const form = $('settings-form'); form.inert = waiting;
    if (waiting) form.setAttribute('aria-busy', 'true'); else form.removeAttribute('aria-busy');
    $('settings-close').disabled = waiting;
    form.querySelector('[type="submit"]').textContent = settingsAttempt ? '确认上次保存' : '保存设置';
  }
  function acceptSettingsReceipt(message) {
    const attempt = settingsAttempt;
    if (!attempt || message.settingsOperationId !== attempt.data.operationId) return;
    const unchanged = settingsDraftSignature() === attempt.signature;
    settingsAttempt = null; settingsWait(false);
    if (message.ok) {
      if(window.recastSafety?.blocked()==='platform')window.recastSafety.clear();
      if(attempt.onSwitch)attempt.onSwitch();else window.apiProfiles?.commit(); settings = attempt.data.settings; key = attempt.data.apiKey; modelOptions();
      $('error').hidden = true;
      if (opening) settingsBaseline = attempt.signature;
      if (!attempt.timedOut && unchanged && opening) finishSettings();
      status(attempt.onSwitch?'已切换至 '+settings.apiProfileName+' · '+settings.imageModel:attempt.timedOut || !unchanged ? '上次设置已确认保存 · 当前编辑内容已保留，尚未再次保存' : '设置已保存 · 有选区修改局部，无选区调整全图');
    } else {
      $('error').textContent = message.error || '设置未保存，请检查后重试。'; $('error').hidden = false;
    }
    for (const [id, task] of pending) if (task.settingsOperationId === message.settingsOperationId) {
      clearTimeout(task.timer); pending.delete(id);
      if (message.ok) task.resolve(message.value); else task.reject(new Error(message.error || '设置未保存。'));
    }
    // Drop the retained virtual/session credential once the outcome is known.
    attempt.data = null;
  }
  $('settings-form').onsubmit = async event => {
    event.preventDefault();
    if(initializing || !settingsLoaded){status('尚未读取已保存的设置，未提交空配置。');return;}
    if(settingsSaving || composing || switching)return;
    if(!settingsAttempt){
      const invalid=parameterIds.find(id=>!validateParameter(id));
      if(invalid){
        $('settings-tab-3')?.click();$('settings-open-parameters')?.click();
        $(invalid==='extra'?'openai-options':'gemini-options').hidden=false;
        $(invalid).focus();$(invalid).scrollIntoView({block:'center'});return;
      }
    }
    settingsWait(true);
    try {
      if (!settingsAttempt) {
      const nextKey = $('apiKey').value;
      const next = { ...settings };
      for (const id of fields) next[id] = $(id).value.trim();
      for (const id of ['extra', 'geminiExtra']) {
        const extra = JSON.parse(next[id] || '{}'); if (!extra || Array.isArray(extra) || typeof extra !== 'object') throw new Error('附加参数需要是 JSON 对象。');
        next[id] = JSON.stringify(extra);
      }
      for (const id of ['remember', 'refine', 'sendMask']) next[id] = $(id).checked;
      window.aiFillFlowith?.save(next);window.aiFillDesignFlow?.save(next);window.apiProfiles?.save(next);
      settingsAttempt = { data: JSON.parse(JSON.stringify({ operationId: crypto.randomUUID(), settings: next, apiKey: nextKey, apiKeyChanged: nextKey !== key || next.baseUrl !== settings.baseUrl })), signature: settingsDraftSignature(), timedOut: false };
      }
      const attempt = settingsAttempt, operationId = attempt.data.operationId;
      try {
        const value = await request('settings', attempt.data);
        acceptSettingsReceipt({ settingsOperationId: operationId, ok: true, value });
      } catch (error) {
        if (error.outcomeUnknown) { if (settingsAttempt === attempt) attempt.timedOut = true; }
        else acceptSettingsReceipt({ settingsOperationId: operationId, ok: false, error: error.message });
        throw error;
      }
    } catch (error) { $('error').textContent = error.message; $('error').hidden = false; }
    finally { settingsWait(false); }
  };
  $('mode').onchange = () => {
    const mode = $('mode').value || 'auto';
    const expand = mode === 'expand';
    $('prompt').placeholder = mode === 'auto' ? '描述修改要求；有选区改局部，无选区改全图…' : expand ? '可留空，自然补全透明区域；白色空白请先框选…' : '描述修改要求，或留空根据周围画面自然填充…';
    if (!busy) status(mode === 'auto' ? '有选区修改局部，无选区调整全图；扩展透明画布自动补白' : expand ? '扩大 PS 画布后直接生成 · 自动识别透明空白，白色区域需框选' : '先在 PS 里建立选区，再描述要修改的内容');
    if (window.aiFillLayout) window.aiFillLayout.sync();
  };
  $('workflow').addEventListener('change',async(event)=>{
    if($('workflow').value !== 'stainless' && !window.aiFillProductSkills?.supports($('workflow').value))$('workflow').value='';
    const selection=++moveRepairSelection;moveRepairSession='';moveRepairPreparing=false;refreshModel();
    if(event?.localDraftRestore){referenceBusy();return;}
    if($('workflow').value!=='move-repair'){referenceBusy();request('move-repair-leave').catch(error=>status(error.message));return;}
    moveRepairPreparing=true;referenceBusy();status('正在保存移动前原画面…');
    try{const saved=await request('move-repair-begin');if(selection===moveRepairSelection){moveRepairSession=saved.id;document.dispatchEvent(new Event('move-repair-ready'));status('原画面已保存 · 在 PS 抠出并移动产品，完成后点击生成');}}
    catch(error){if(selection===moveRepairSelection){$('workflow').value='';status(error.message);refreshModel();}}
    finally{if(selection===moveRepairSelection){moveRepairPreparing=false;referenceBusy();}}
  });
  if (!$('count').dataset.countExplicit) $('count').dataset.countExplicit = 'false';
  for (const eventName of ['input', 'change']) $('count').addEventListener(eventName, () => {
    if ($('workflow').value !== 'stainless' && $('count').dataset.requestedCount === undefined) $('count').dataset.countExplicit = 'true';
  });
  $('count').addEventListener('change', async () => {
    const channel = settings.generationChannel || 'api';
    if (opening || switching || busy || initializing) { restoreChannelCount(); return; }
    switching = true; referenceBusy();
    try { settings = await request('channel-count', {channel, count: $('count').value}); }
    catch (error) { restoreChannelCount(); window.recastSaveDraft?.(); status(error.message); }
    finally { switching = false; referenceBusy(); }
  });
  let studioOpening=false;
  window.openLayerStudio=async ()=>{
    if(studioOpening)return;
    if(initializing || switching || importing || opening || settingsSaving || moveRepairPreparing){status('正在读取或保存，请稍后打开智能编辑');return;}
    const button=$('layer-studio-open');
    studioOpening=true;
    if(button)button.disabled=true;
    try {mentions.close();window.aiFillLayout?.closeOptions();await request('layer-studio');}
    catch(error){status(error.message || '无法打开智能编辑');}
    finally {studioOpening=false;if(button)button.disabled=false;}
  };
  async function generate(chatRequestId = '') {
    async function reject(text) {
      status(text);
      if (chatRequestId) try { await request('chat-generation-reject', { chatRequestId, error: text }); } catch (error) { status(error.message); }
    }
    if (opening || initializing || !settingsLoaded || composing || $('generate').disabled || busy || switching || importing || moveRepairPreparing) { if (chatRequestId) await reject('任务栏正在生成、读取参考图或切换设置，请稍后重试。'); return; }
    mentions.close();
    if(window.recastSafety?.blocked()){await reject('请先处理任务栏提示。');return;}
    const workflow=$('workflow').value === 'stainless' || window.aiFillProductSkills?.supports($('workflow').value)?$('workflow').value:'';
    const productSkill=!!window.aiFillProductSkills?.supports(workflow);
    if(workflow==='move-repair' && !moveRepairSession){await reject('请重新选择移动修复，先保存移动前画面。');return;}
    const crop=!chatRequestId&&!workflow&&$('generate').dataset.crop==='true';
    if (!crop && (isDesignFlow() ? !settings.designflowModel : isFlowith() ? !settings.flowithModel : (!settings.baseUrl || !settings.imageModel))) { if(window.recastSafety)window.recastSafety.warn('platform');else openSettings(); if (chatRequestId) await reject('请先在任务栏设置 API 地址和图片模型。'); return; }
    const mode = crop?'expand':workflow ? 'material' : (window.aiFillLayout && window.aiFillLayout.active())?($('mode').value==='fill'?'fill':'auto'):$('mode').value || 'auto';
    const prompt = $('prompt').value.trim();
    const invalidReference=()=>Array.from($('prompt').value.matchAll(referenceTokens('（参考图已移除）')))
      .find(token=>!token[1] || !references.some(reference=>Number(reference.mentionId)===Number(token[1])));
    if(invalidReference()){
      await reject('提示词中有已移除的参考图，请重新选择。');
      if(!chatRequestId)window.recastSafety?.warn('reference',()=>{
        const token=invalidReference();if(token)mentions.replaceMissing(token.index,token.index+token[0].length);
      });
      return;
    }
    if(!chatRequestId&&mode==='fill'&&window.recastSafety?.noSelection?.()){
      window.recastSafety.warn('scope');return;
    }
    const count = crop?2:workflow==='stainless'?4:productSkill?window.aiFillProductSkills.count(workflow):Number($('count').value || 1);
    $('count').dataset.requestedCount = String($('count').value || 1);
    const countExplicit = workflow === 'stainless' ? false : productSkill || $('count').dataset.countExplicit === 'true';
    const inputs = references.map(({ name, dataUrl, role, note, mentionId, source }) => ({ name, dataUrl, role, note, mentionId, source }));
    const promptMode='direct';
    const client=++submission;
    generating = true; syncJob();
    if(window.aiFillLayout){window.aiFillLayout.closeOptions();window.aiFillLayout.closeSkills();}
    try { await request('generate', { client, prompt:crop?(prompt||smartOutpaintPrompt):prompt, mode, promptMode, count, countExplicit:crop||countExplicit, ...(crop?{smartOutpaint:true}:{}), references: inputs, ...(workflow?{workflow}:{}), ...(workflow==='move-repair'?{moveRepairSession}:{}), ...(chatRequestId ? { chatRequestId } : {}) }); } catch (error) { generationError(error, '生成'); }
    finally { if(client===submission){ if($('count').dataset.requestedCount!==undefined)$('count').value=$('count').dataset.requestedCount; delete $('count').dataset.requestedCount; generating = false; syncJob(); } }
  }
  // A task-local shortcut: never rewrite the editor, workflow or ordinary draft.
  async function smartOutpaint() {
    if (opening || composing || !settingsLoaded || busy || switching || importing || initializing || smartOutpaintInFlight) return;
    const inputs = references.map(({ name, dataUrl, role, note, mentionId, source }) => ({ name, dataUrl, role, note, mentionId, source }));
    const task = { prompt: smartOutpaintPrompt, mode: 'expand', promptMode: 'direct', smartOutpaint: true,
      count: 2, countExplicit: true, references: inputs };
    smartOutpaintInFlight = true; mentions.close(); syncJob();
    if (window.aiFillLayout) { window.aiFillLayout.closeOptions(); window.aiFillLayout.closeSkills(); }
    try { await request('generate', task); }
    catch (error) { generationError(error, '智能扩图'); }
    finally { smartOutpaintInFlight = false; syncJob(); }
  }
  window.aiFillSmartOutpaint = { run: smartOutpaint,
    blocked: () => opening || !settingsLoaded || busy || switching || importing || initializing || smartOutpaintInFlight };
  window.aiFillMoveRepairState = () => moveRepairSession;
  // Only ui-init's host-validated checkpoint may take this path. No change
  // event: restoring must not capture the moved image as a new before.
  window.aiFillRestoreMoveRepair = id => {
    ++moveRepairSelection;moveRepairPreparing=false;
    moveRepairSession=/^[a-f0-9]{32}$/.test(id||'')?id:'';
    $('workflow').value=moveRepairSession?'move-repair':'';refreshModel();referenceBusy();
    return !!moveRepairSession;
  };
  // The host freezes input before reading this snapshot during an update.
  // Read closure state so attachment order and unsent edits survive a restart.
  window.aiFillUpdateSnapshot = () => ({
    prompt: $('prompt').value,
    count: $('count').dataset.requestedCount || $('count').value,
    countExplicit: $('count').dataset.countExplicit === 'true',
    mode: $('mode').value,
    promptMode: $('promptMode').value || 'direct',
    workflow: $('workflow').value,
    productSkillCounts: window.aiFillProductSkills?.snapshot(),
    moveRepairSession,
    references: references.map(reference => ({ ...reference })),
    unsavedSettings: settingsDirty() || !!settingsAttempt,
    busy: busy || importing || switching || initializing || moveRepairPreparing
  });
  $('generate').onclick = () => generate();
  $('cancel').onclick = async () => {
    if (stopping || !hostTaskBusy) return;
    if(!document.body.classList.contains('taskbar-resting') && (stopFor!==activeJobId || Date.now()>stopUntil)){
      stopFor=activeJobId;stopUntil=Date.now()+3000;
      status(`再次点击停止「${tasks[0]?.document||'当前任务'}」，已提交的请求仍可能计费`);return;
    }
    stopUntil=0;stopping = true; syncJob(); status('正在停止本地任务 · 已提交的请求仍可能计费');
    try { if(await request('cancel', activeJobId ? { jobId: activeJobId } : {})===false){stopping=false;syncJob();status('任务已结束或已切换，未停止其他任务');} }
    catch (error) { stopping = false; syncJob(); status(error.message); }
  };
  $('place').onclick = async () => {
    const button=$('place');
    if(button.disabled || !hostPendingCount)return;
    requestingPlacement=true;button.disabled=true;
    try { if(await request('place',{batchId:returnBatch})===false)status('任务已结束或正在回填，无需重复载入'); }
    catch(error){ status(error.message); }
    finally { requestingPlacement=false;button.disabled=placementLocked; }
  };
  $('outputs').onclick = () => request('outputs').catch(error => status(error.message));
  $('hide').onclick = () => {
    if (settingsDirty() || settingsSaving) return closeSettings();
    window.recastFlushDraft?.(); request('hide').catch(error => status(error.message));
  };
  let autostartEnabled = true;
  $('autostart').onchange = async () => {
    const enabled = $('autostart').checked; $('autostart').disabled = true;
    try { delete $('autostart-status').dataset.error; autostartEnabled = !!(await request('startup-setting', { enabled })); $('autostart-status').textContent = autostartEnabled ? '已开启 · 下次打开 Photoshop 会自动显示任务栏。' : '已关闭 · 下次可从「文件 → 自动 → RECAST」手动打开。'; }
    catch (error) { $('autostart-status').dataset.error='true'; $('autostart-status').textContent = error.message; }
    finally { $('autostart').checked = autostartEnabled; $('autostart').disabled = false; }
  };
  function panelState(panel = {}) {
    if($('auto-rest') && panel.autoRest!==undefined){
      const toggle=$('auto-rest');toggle.checked=panel.autoRest!==false;
      toggle.onchange=async()=>{toggle.disabled=true;try{await request('auto-rest',{enabled:toggle.checked});}catch(e){toggle.checked=!toggle.checked;status(e.message);}finally{toggle.disabled=false;}};
    }
    pinned = !!panel.pinned; $('pin').textContent = pinned ? '已固定' : '固定';
    document.body.classList.toggle('window-drag-pinned', pinned);
    $('pin').dataset.menuLabel=pinned?'取消固定':'固定位置';
    $('pin').title = pinned ? '取消固定后可拖动任务栏' : '固定任务栏位置'; $('pin').setAttribute('aria-pressed', String(pinned));
    $('grip').disabled = pinned; $('grip').title = pinned ? '位置已固定，先点“已固定”解除' : '拖动任务栏';
  }
  $('pin').onclick = async () => { $('pin').disabled = true; try { panelState(await request('pin', { pinned: !pinned })); } catch (error) { status(error.message); } finally { $('pin').disabled = false; } };
  function dragWindow(x, y) {
    if (native) request('drag', { x, y, width: window.innerWidth, height: window.innerHeight }).catch(error => status(error.message));
  }
  $('grip').onpointerdown = event => { if (pinned || event.button !== 0) return; event.preventDefault(); dragWindow(event.clientX, event.clientY); };
  window.aiFillWindowDrag.bind({
    surface: target => {
      if (pinned || target.closest('.rest-prompt, #reference-mentions, #composer-skills-panel')) return null;
      return target.closest('.taskbar, #taskbar-rest-bar, .settings-heading');
    },
    start: (_surface, x, y) => dragWindow(x, y)
  });
  document.addEventListener('keydown', event => {
    if (event.defaultPrevented || composing || event.isComposing || event.keyCode === 229 || document.querySelector('dialog[open]')) return;
    if (event.ctrlKey && event.key === 'Enter' && !opening && !window.aiFillSelects?.isOpen()) {
      event.preventDefault();
      if (!event.repeat && !mentionsOpen && !window.aiFillLayout?.optionsOpen() && !$('generate').disabled) generate();
    }
    if (event.key !== 'Escape' || event.repeat || settingsSaving || window.aiFillLayout?.optionsOpen()) return;
    if (mentionsOpen) mentions.close();
    else if (!$('reference-drop').hidden) clearReferenceDrop();
    else if (opening) {
      if (!document.querySelector('dialog[open]') && $('preferences-back') && !$('preferences-back').hidden) $('preferences-back').click();
      else closeSettings();
    }
    else if (referencesOpen) { referencesOpen = false; expand(false); }
    else return;
    event.preventDefault();
  });
  function channelAspect() {
    const flowith = isFlowith(), designflow = isDesignFlow();
    const model = flowith
      ? window.aiFillFlowith?.models().find(item => item.id === settings.flowithModel)
      : designflow ? window.aiFillDesignFlow?.models().find(item => item.id === settings.designflowModel) : null;
    return {
      value: (flowith ? settings.flowithAspect : designflow ? settings.designflowAspect : 'auto') || 'auto',
      values: [...new Set((flowith ? model?.supportedAspectRatios : model?.capabilities?.supportedAspectRatios || model?.supportedAspectRatios) || [])].filter(value => value !== 'auto'),
      locked: window.aiFillSmartOutpaint.blocked()
    };
  }
  async function setChannelAspect(value) {
    const config = channelAspect();
    if (config.locked || value === config.value || (value !== 'auto' && !config.values.includes(value))) return;
    if (!isFlowith() && !isDesignFlow()) return;
    const flowith = isFlowith();
    const model = flowith && window.aiFillFlowith.models().find(item => item.id === settings.flowithModel);
    const sizes = model && (model.sizesByAspect?.[value] || model.supportedImageSizes);
    switching = true; referenceBusy();
    try {
      settings = await request(flowith ? 'flowith-settings' : 'designflow-settings', flowith
        ? {flowithAspect:value, flowithSize:settings.flowithSize==='auto' || sizes?.includes(settings.flowithSize) ? settings.flowithSize : sizes?.[0] || settings.flowithSize}
        : {designflowAspect:value});
      window.aiFillFlowith?.open(settings); window.aiFillDesignFlow?.open(settings);
      refreshModel();
    } catch (error) { status(error.message); }
    finally { switching = false; referenceBusy(); }
  }
  async function setMask(enabled){
    if(opening || busy || switching || importing || initializing)return;
    switching=true;referenceBusy();
    try{settings=await request('select-mask',{enabled});}
    catch(e){status(e.message);}finally{switching=false;referenceBusy();}
  }
  async function switchProviderModel(id,modelId,protocol){
    if(opening||busy||switching||importing||initializing||settingsSaving||hostTaskBusy)return;
    if(settingsAttempt){status('请先在设置中确认上次保存结果。');return;}
    switching=true;referenceBusy();
    try{
      const original=settings;
      const change=await window.apiProfiles.prepareSwitch(settings,key,models,id,modelId,protocol);
      if(settings!==original||hostTaskBusy||busy||opening)throw Error('任务或设置已有变化，请重新选择。');
      const operationId=crypto.randomUUID();
      const attempt=settingsAttempt={data:{operationId,settings:change.next,apiKey:change.key,apiKeyChanged:true},signature:settingsDraftSignature(),onSwitch:change.commit};
      try{
        const value=await request('settings',attempt.data);
        acceptSettingsReceipt({settingsOperationId:operationId,ok:true,value});
      }catch(error){
        if(error.outcomeUnknown){if(settingsAttempt===attempt)attempt.timedOut=true;}
        else acceptSettingsReceipt({settingsOperationId:operationId,ok:false,error:error.message});
        throw error;
      }
    }catch(error){status(error.message);}
    finally{switching=false;referenceBusy();}
  }
  window.aiFillChannelBridge={switchProviderModel,setMask,changingParameter:()=>switching,request,refreshFlowithOptions,settings:()=>settings,refresh:refreshCatalog,reportStatus:status,acceptSettings:value=>{settings=value||settings;refreshCatalog();window.aiFillLayout?.sync();},aspect:channelAspect,setAspect:setChannelAspect};
  referenceBusy();
  function waitForInitialDraft(message='提示词草稿尚未恢复，参考图仍保留在本机。') {
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error(message)), 8000);
      draftReady.then(() => { clearTimeout(timer); resolve(); }, error => { clearTimeout(timer); reject(error); });
    });
  }
  async function loadInitial(command) {
    if (initializing && command !== 'init') return;
    initializing = true; referenceBusy();
    try {
    const initial = await request(command, {
    pageRelease: document.querySelector('meta[name="recast-release"]')?.content,
    taskbarStyle: getComputedStyle(document.documentElement).getPropertyValue('--recast-taskbar-style').trim()
    });
    if (!initial || !initial.settings || typeof initial.settings !== 'object' || Array.isArray(initial.settings)) throw new Error('设置读取结果无效，请重试读取。');
    mentions.setNative(initial.referencePopup === true);
    settings = initial.settings || {}; models = initial.models || []; key = initial.apiKey || '';
    settingsLoaded = true; modelOptions(); panelState(initial.panel);
    if(Array.isArray(initial.interrupted)){interrupted=initial.interrupted;renderQueue();syncJob();}
    window.aiFillFlowith?.open(settings);
    window.aiFillFlowith?.check();window.aiFillDesignFlow?.check();
    autostartEnabled = initial.autostartEnabled !== false; $('autostart').checked = autostartEnabled;
    $('autostart-status').textContent = autostartEnabled ? '已开启 · 下次打开 Photoshop 会自动显示任务栏。' : '已关闭 · 从「文件 → 自动 → RECAST」手动打开。';
    if (initial.defaultOutputDirectory) $('outputDirectory').placeholder = initial.defaultOutputDirectory;
    if (Array.isArray(initial.references) && initial.references.length) {
      importing = true; referenceBusy();
      try { await waitForInitialDraft(); references = initial.references; replaceReferences(references); referencesOpen = true; renderReferences(); updateLayout(); }
      finally { importing = false; referenceBusy(); }
    }
    if (!key && !isFlowith() && !isDesignFlow()) status('点击 ⚙ 填写 API 密钥 · 有选区改局部，无选区改全图');
    } catch(error) { status(settingsLoaded ? '设置已读取；' + error.message : '设置尚未读取：' + error.message + ' 点击设置按钮重试读取。'); }
    finally { initializing = false; $('settings-open').title = settingsLoaded ? '设置' : '重试读取设置'; referenceBusy(); }
  }
  if (native) loadInitial('init');
})();
