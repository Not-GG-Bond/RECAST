'use strict';
(() => {
  const card = document.getElementById('plugin-updates');
  if (!card) return;
  const $ = name => document.getElementById('updates-' + name);
  const native = !!(window.chrome && chrome.webview);
  const states = new Set(['unconfigured', 'idle', 'checking', 'available', 'downloading', 'ready', 'installing', 'error', 'latest']);
  const pending = new Map();
  let sequence = 0, action = '', dirty = false, localError = '', lastProgress = 0;
  let view = { currentVersion: '', repository: '', autoCheck: false, autoDownload: false, state: 'unconfigured', status: '', latestVersion: '', notes: '', progress: 0, readyToInstall: false, canRollback: false, error: '', requiresPhotoshopExit: false };
  const repositoryValid = value => /^[A-Za-z0-9][A-Za-z0-9-]{0,38}\/[A-Za-z0-9_.-]{1,100}$/.test(value) && !['.', '..'].includes(value.split('/')[1]);
  const version = value => value ? 'v' + String(value).replace(/^v/i, '').slice(0, 80) : '读取中…';
  function request(command, data = {}) {
    if (!native) return Promise.reject(new Error('请从 Photoshop 打开 RECAST 后管理更新。'));
    return new Promise((resolve, reject) => {
      const id = 'updates-' + (++sequence);
      const timer = setTimeout(() => { pending.delete(id); reject(new Error('更新操作超时，请重试。')); }, command === 'update-download' ? 30 * 60 * 1000 : 90000);
      pending.set(id, { resolve, reject, timer }); chrome.webview.postMessage({ id, command, data });
    });
  }
  function accept(next, adoptConfig = false) {
    if (!next || typeof next !== 'object' || Array.isArray(next)) return;
    const previous = view;
    view = { ...view, ...next };
    for (const key of ['currentVersion', 'repository', 'status', 'latestVersion', 'notes', 'error']) view[key] = typeof view[key] === 'string' ? view[key] : '';
    for (const key of ['autoCheck', 'autoDownload', 'readyToInstall', 'canRollback', 'requiresPhotoshopExit']) view[key] = view[key] === true;
    if (!states.has(view.state)) view.state = view.repository ? 'idle' : 'unconfigured';
    const progress = Number(view.progress), bounded = Number.isFinite(progress) ? Math.max(0, Math.min(100, progress)) : 0;
    if (view.state === 'downloading') {
      if (previous.state !== 'downloading' || previous.repository !== view.repository || previous.latestVersion !== view.latestVersion) lastProgress = 0;
      lastProgress = Math.max(lastProgress, bounded);
    } else if (view.state === 'ready' || view.readyToInstall) lastProgress = 100;
    else lastProgress = bounded;
    if (adoptConfig) dirty = false;
    if (!dirty) {
      $('auto-check').checked = view.autoCheck; $('auto-download').checked = view.autoDownload;
    }
    render();
  }
  const dialog=$('dialog');
  let confirmation=null;
  const identity=()=>JSON.stringify([view.repository,view.currentVersion,view.latestVersion,view.requiresPhotoshopExit]);
  function dismiss(){confirmation=null;if(dialog.open)dialog.close();}
  dialog.addEventListener('cancel',dismiss);
  $('cancel').onclick=dismiss;
  $('confirm').onclick=()=>{
    const choice=confirmation;
    if(!dialog.open || !choice || $(choice.name).disabled || choice.target!==identity()){dismiss();return;}
    dismiss();run(choice.command);
  };
  function render() {
    const configured = repositoryValid(view.repository), state = configured || view.state === 'installing' ? view.state : 'unconfigured';
    const installAllowed = view.installAllowed !== false;
    const busy = !!action || ['checking', 'downloading', 'installing'].includes(state);
    card.dataset.state = state; card.setAttribute('aria-busy', String(busy));
    $('current').textContent = version(view.currentVersion);
    $('latest').hidden = !configured || !view.latestVersion;
    $('latest').textContent = '可用版本 ' + version(view.latestVersion);
    const labels = { unconfigured: 'RECAST 暂未开放在线更新，请使用完整安装包。', idle: '可以检查新版本。', checking: '正在检查更新…', available: '发现新版本，可先下载到后台。', downloading: '正在后台下载更新…', ready: '更新已下载，点击安装后重载插件。', installing: '正在准备更新并重载插件…', error: '更新未完成，请重试。', latest: '当前已是最新版本。' };
    const doing = { 'update-state': '正在读取更新设置…', 'update-config': '正在保存更新来源…', 'update-check': '正在检查 GitHub Releases…', 'update-download': '正在后台下载更新…', 'update-install': '正在准备更新并重载插件…', 'update-rollback': '正在准备回退上一版并重载插件…' };
    $('status').textContent = !native ? '请从 Photoshop 打开 RECAST 后管理更新。' : action ? doing[action] : state === 'unconfigured' ? labels.unconfigured : dirty ? '更新设置已修改，保存后生效。' : view.status || labels[state];
    const error = localError || view.error;
    $('error').textContent = error; $('error').hidden = !error;
    $('notes').textContent = view.notes.slice(0, 20000); $('release').hidden = !configured || !view.notes;
    $('auto-check').disabled = $('auto-download').disabled = busy || !native;
    $('save').disabled = busy || !native;
    $('check').disabled = busy || !native || !configured || dirty;
    $('check').textContent = (action === 'update-check' || state === 'checking') ? '检查中…' : '检查更新';
    $('download').disabled = busy || !native || !configured || dirty || !view.latestVersion || view.readyToInstall || !['available', 'error'].includes(state);
    $('download').hidden = !view.latestVersion || view.readyToInstall || state === 'latest' || state === 'idle' || state === 'unconfigured';
    $('install').disabled = busy || !native || dirty || !configured || !view.readyToInstall || !installAllowed;
    $('install').hidden = !view.readyToInstall;
    $('rollback').disabled = busy || !native || !view.canRollback || !installAllowed || dirty;
    $('rollback').hidden = !view.canRollback;
    if(confirmation && ($(confirmation.name).disabled || confirmation.target!==identity()))dismiss();
    $('install').textContent = '安装更新并重载插件';
    $('install-note').textContent = (!installAllowed ? '请等待当前生图、回填、读图或聊天任务完成后再安装或回退；仍可检查和后台下载更新。' : '') + (view.requiresPhotoshopExit
      ? '此更新需要先关闭 Photoshop。请保存作品并关闭 PS，再安装；个人设置与生成结果保留。'
      : '安装与回退会重载插件；PS 中的作品、个人设置和生成结果保留。建议先保存作品，安装由你手动确认。');
    const showProgress = ['downloading', 'ready', 'installing'].includes(state) || view.readyToInstall;
    $('progress-row').hidden = !showProgress;
    const percent = Math.round(lastProgress * 10) / 10;
    $('progress').setAttribute('aria-valuenow', String(percent));
    $('progress').setAttribute('aria-valuetext', percent + '%');
    $('progress-fill').style.width = percent + '%'; $('percent').textContent = percent + '%';
  }
  async function run(command, data = {}, adoptConfig = false) {
    if (action) return;
    action = command; localError = ''; render();
    try { accept(await request(command, data), adoptConfig); }
    catch (error) {
      localError = error.message || '更新操作失败，请重试。';
      if (['checking', 'downloading', 'installing'].includes(view.state)) view = { ...view, state: 'error', status: '' };
    }
    finally { action = ''; render(); }
  }
  window.recastUpdatePending=()=>dirty||!!action||['checking','downloading','installing'].includes(view.state);
  function changed() { dirty = true; localError = ''; render(); }
  function save() {
    if ($('save').disabled) return;
    run('update-config', { repository: view.repository, autoCheck: $('auto-check').checked, autoDownload: $('auto-download').checked }, true);
  }
  $('auto-check').addEventListener('change', changed); $('auto-download').addEventListener('change', changed);
  $('save').onclick = save;
  for (const [name, command] of [['check', 'update-check'], ['download', 'update-download'], ['install', 'update-install'], ['rollback', 'update-rollback']]) {
    $(name).onclick = () => {
      if($(name).disabled || dialog.open)return;
      if(name!=='install' && name!=='rollback')return run(command);
      const rollback=name==='rollback';
      $('question').textContent=rollback?'回退到上一版？':'安装 '+version(view.latestVersion)+'？';
      $('warning').textContent=(view.requiresPhotoshopExit?'请先保存作品并关闭 Photoshop。':'')+'插件将重新加载，请先保存未提交的修改。个人设置和生成结果会保留。';
      $('confirm').textContent=rollback?'确认回退':'确认安装';
      confirmation={name,command,target:identity()};dialog.showModal();
    };
  }
  if (native) {
    chrome.webview.addEventListener('message', ({ data }) => {
      if (!data || typeof data !== 'object') return;
      if (data.pluginUpdate) accept(data.pluginUpdate);
      const task = pending.get(data.id); if (!task) return;
      clearTimeout(task.timer); pending.delete(data.id);
      if (data.ok) task.resolve(data.value);
      else { if (data.value) accept(data.value); task.reject(new Error(data.error || '更新操作失败，请重试。')); }
    });
    run('update-state');
  } else render();
})();
