'use strict';
(() => {
  const card = document.createElement('section'); card.className = 'settings-card channel-settings-card';
  card.innerHTML = `<div class="settings-card-heading"><span>Flowith</span><small>独立账号服务</small></div>
    <label hidden>内部渠道<select id="generation-channel"><option value="api">云端 API</option><option value="designflow">DesignFlow</option><option value="flowith">Flowith · Canvas Cowork</option></select></label>
    <div id="flowith-options" hidden>
      <section class="settings-row-group"><h3>账号连接</h3><div class="settings-detail-row"><div class="settings-row-copy"><strong>本机账号服务</strong><p class="note" id="flowith-state">尚未核验连接</p></div><button type="button" id="flowith-check">重新检查</button></div><div class="settings-detail-row"><div class="settings-row-copy"><strong>连接账号</strong><small>使用已绑定账号，不固定画布</small></div><button type="button" id="flowith-login">连接…</button></div></section>
      <section class="settings-row-group"><h3>生成设置</h3><div class="settings-detail-row"><label for="flowith-aspect">画幅比例<small>由当前模型能力决定</small></label><select id="flowith-aspect"></select></div><div class="settings-detail-row"><label for="flowith-size">输出尺寸<small>可选档位随模型变化</small></label><select id="flowith-size"></select></div></section>
      <section class="settings-row-group"><h3>任务恢复</h3><div class="settings-detail-row"><div class="settings-row-copy"><strong>可恢复任务</strong><small>只查原任务，不重新提交</small></div><button type="button" id="flowith-jobs-refresh">查看…</button></div><div id="flowith-jobs"></div></section>
      <p class="note">免费模式在提交前实时核验，失败即停止。停止仅结束本地等待，远端可能继续。</p>
    </div>`;
  document.getElementById('settings-form').prepend(card);
  const $ = id => document.getElementById(id);
  const apiCard = $('baseUrl').closest('.settings-card');
  const apiRecovery = document.createElement('section'); apiRecovery.className = 'settings-row-group';
  apiRecovery.innerHTML = `<h3>已返回的图片</h3><div class="settings-detail-row"><div class="settings-row-copy"><strong>API 结果恢复</strong><small>可重试下载或合成本地原图，不重新生图</small></div><button type="button" id="api-responses-refresh">查看…</button></div><div id="api-responses-list"></div>`;
  apiCard.append(apiRecovery);
  $('api-responses-refresh').onclick = async () => {
    const list = $('api-responses-list'); list.textContent = '正在读取本地结果…';
    try {
      const view = await api().request('api-responses'); list.replaceChildren();
      if(view.cacheBytes>0){const note=document.createElement('p');note.textContent=`本地恢复素材约 ${(view.cacheBytes/1048576).toFixed(1)} MB · 含已保存的任务`;list.append(note);}
      for (const warning of view.warnings || []) { const note = document.createElement('p'); note.textContent = warning; list.append(note); }
      for (const job of view.batches.filter(j => j.saved < j.count)) {
        const row = document.createElement('p'), button = document.createElement('button'); button.type = 'button';
        row.textContent = `${job.created.slice(0,19)} · 已返回 ${job.received}/${job.count} · 已保存 ${job.saved} `;
        if(job.damaged)row.textContent+=` · ${job.damaged} 份原图或回执损坏，已保留文件 `;
        button.textContent = job.downloads ? '重试下载并合成' : job.recoverable ? '恢复合成' : !job.damaged && job.received>0 && job.received===job.saved ? '已返回图片均已保存' : '暂无可恢复图片'; button.disabled = !job.recoverable;
        button.onclick = async () => { button.disabled = true; let finished = false; try { const result = await api().request('api-response-recover', {requestId:job.requestId}); row.textContent = result.message; finished = result.recoverable === 0; row.append(button); } catch(e) { row.textContent = `恢复未完成：${e.message}`; row.append(button); } finally { button.disabled = finished; button.textContent = finished ? '恢复结束' : job.downloads?'重试下载并合成':'恢复合成'; } };
        row.append(button); list.append(row);
      }
      if (!list.childNodes.length) list.textContent = '暂无待恢复的本地结果。';
      else if(view.cacheBytes>0&&!view.batches.length)list.childNodes[0].textContent+=' · 暂无待恢复的本地结果。';
    } catch(e) { list.textContent = `读取失败：${e.message}`; }
  };
  let bridge, catalog = [], current = {}, connectionState = {phase:'loading'}, checking=false, lastCheck=0;
  async function freeCapabilities(count='1') {
    const settings=api().settings();
    return api().request('flowith-free-state',{count,model:settings.flowithModel||''});
  }
  const api = () => bridge || window.aiFillChannelBridge;
  const inform = text => { $('flowith-state').textContent = text; };
  function apiInputs(enabled) { for(const input of apiCard.querySelectorAll('input,select')) input.disabled=!enabled; }
  function choices(select, values, value) {
    select.replaceChildren(); for (const item of values) select.add(new Option(item.label || item, item.value || item));
    if (Array.from(select.options).some(o => o.value === value)) select.value = value;
  }
  function limits(preserveDraft = true) {
    const m = catalog.find(m => m.id === current.flowithModel);
    const oldAspect=$('flowith-aspect').value,oldSize=$('flowith-size').value;
    const offered=m?.supportedAspectRatios || [];
    const ratios=['auto',...offered];
    const preferredAspect=preserveDraft&&ratios.includes(oldAspect)?oldAspect:current.flowithAspect||'auto';
    const selectedAspect=ratios.includes(preferredAspect)?preferredAspect:'auto';
    const sizes=m?.sizesByAspect?.[selectedAspect] || m?.supportedImageSizes || [];
    const sizeChoices=['auto',...sizes.filter(s=>s!=='auto')];
    const preferredSize=preserveDraft&&sizeChoices.includes(oldSize)?oldSize:current.flowithSize||sizes[0]||'auto';
    // Until the first read-only catalogue check returns, preserve the saved values.
    // The host requires a known catalogue before it can submit anything.
    choices($('flowith-aspect'), !m&&current.flowithAspect&&current.flowithAspect!=='auto'?[{value:'auto',label:'跟随画面'},current.flowithAspect]:[{value:'auto',label:'跟随画面'},...offered], !m?current.flowithAspect:selectedAspect);
    choices($('flowith-size'), !m&&current.flowithSize&&current.flowithSize!=='auto'?[{value:'auto',label:'自动清晰度'},current.flowithSize]:[{value:'auto',label:'自动清晰度'},...sizes.filter(s=>s!=='auto')], !m?current.flowithSize:sizeChoices.includes(preferredSize)?preferredSize:sizeChoices[0]);
  }
  function open(settings) {
    current = settings; const channel=settings.generationChannel || 'api'; $('generation-channel').value = channel;
    $('flowith-options').hidden = false;
    apiCard.hidden = channel !== 'api';
    // Configuring a provider is independent of choosing it for generation.
    // The settings navigator owns card visibility; fields remain editable.
    apiInputs(true);
    limits(false);
    for (const id of ['baseUrl', 'imageModel']) $(id).required = false;
  }
  async function check() {
    if(checking)return;
    checking=true;lastCheck=Date.now();
    $('flowith-check').disabled = true;
    try {
      const state = await api().request('flowith-state');
      connectionState = state.available===false ? {phase:'error',message:state.message} : {phase:'ready',text:state.authenticated===true?'已授权':'目录已读取',message:state.message};
      catalog = (state.models || []).filter(m => m.supportsSizing !== false);
      if(!catalog.length)throw new Error(state.message || 'Flowith 模型目录为空，请在设置中检查连接后重试。');
      const draft={aspect:$('flowith-aspect').value,size:$('flowith-size').value};
      const saved=api().settings();
      current={...saved,flowithAspect:draft.aspect||saved.flowithAspect,flowithSize:draft.size||saved.flowithSize};
      api().refreshFlowithOptions(() => limits(true));
      const account=state.userId?` · 账号…${state.userId.slice(-6)}`:'';
      inform((state.message || '模型目录已读取')+account); api().refresh();
    } catch(e) { connectionState={phase:'error',message:e.message};inform(e.message); if((api().settings()?.generationChannel||'api')==='flowith')api().reportStatus?.(e.message); } finally { checking=false;$('flowith-check').disabled = false;document.dispatchEvent(new Event('channel-catalog-state')); }
  }
  // Reopening the model menu after restoring the network retries read-only
  // discovery once, rather than preserving a startup failure until restart.
  document.addEventListener('channel-menu-viewport-change',event=>{
    if(event.detail?.modelMenuViewportOpen && connectionState.phase==='error' && Date.now()-lastCheck>=30000)check();
  });
  $('generation-channel').onchange = () => {
    $('flowith-options').hidden = false;
    apiCard.hidden = $('generation-channel').value !== 'api';
    apiInputs(true);
    for(const id of ['baseUrl','imageModel']) $(id).required = false;
    if ($('generation-channel').value === 'flowith' && !catalog.length) check();
  };
  $('flowith-aspect').onchange = () => limits(true); $('flowith-check').onclick = check;
  $('flowith-login').onclick = async () => { $('flowith-login').disabled = true; try { inform(await api().request('flowith-login')); await check(); } catch(e) { inform(e.message); } finally { $('flowith-login').disabled = false; } };
  $('flowith-jobs-refresh').onclick = async () => {
    const list = $('flowith-jobs');
    list.textContent = '正在读取可恢复任务…';
    try {
      const jobs = await api().request('flowith-jobs'); list.replaceChildren();
      for (const job of jobs.filter(j => j.state !== 'delivered')) {
        const row = document.createElement('p'), button = document.createElement('button'); button.type = 'button';
        const state = ({'recovery-paused':'本地恢复已暂停，远端任务可能仍在进行','partial-failed':'部分方案失败，成功图片可恢复','partial-pending':'部分方案已取回，其余可继续恢复'})[job.state] || job.state;
        row.textContent = `${job.created.slice(0,19)} · ${state} · ${job.found}/${job.count} `;
        button.textContent = '恢复原任务'; button.onclick = async () => {button.disabled = true; try { const result=await api().request('flowith-recover', {requestId:job.requestId}); row.textContent = result?.message || '原任务已保存，按原设置处理回填'; row.append(button); } catch(e) { inform(e.message); } finally { button.disabled = false; }};
        row.append(button); list.append(row);
      }
      if (!list.childNodes.length) list.textContent = '暂无待恢复任务。';
    } catch(e) { list.textContent = `读取失败：${e.message}`; inform(e.message); }
  };
  window.aiFillFlowith = {
    open, check, freeCapabilities, models: () => catalog, connectionState: () => ({...connectionState}),
    save(next) {
      const channel = $('generation-channel').value || 'api'; next.generationChannel = channel;
      const old=api().settings(),oldChannel=old.generationChannel || 'api',count=document.getElementById('count');
      next[oldChannel+'CountExplicit']=count.dataset.countExplicit==='true';
      next[oldChannel+'Count']=count.dataset.requestedCount || count.value || '1';
      next.flowithCount=next.flowithCount || '1';next.apiCount=next.apiCount || '1';
      next.flowithModel = old.flowithModel || ''; next.flowithAspect = $('flowith-aspect').value || 'auto'; next.flowithSize = $('flowith-size').value || '2k';
      delete next.flowithCanvas;
      return next;
    },
    dirty(settings) { return $('generation-channel').value !== (settings.generationChannel || 'api') || ['flowithModel','flowithAspect','flowithSize'].some(k => this.save({...settings})[k] !== (settings[k] ?? ({flowithAspect:'auto',flowithSize:'2k'}[k] ?? ''))); }
  };
})();
