'use strict';
(() => {
  const native = window.chrome && chrome.webview, picker = document.getElementById('ui-appearance');
  const themeButton = document.getElementById('theme'), themePicker = document.getElementById('ui-theme');
  let restoringDraft=false, awaitingDraft=!!native, pendingDraftSave=false, saveDraft=()=>{};
  let draftSequence = 0, latestDraftId = '';
  const draftKey = 'recast-taskbar-draft';
  // v1.2.7 renamed the local recovery key. Keep the old key as a one-time
  // migration/compatibility alias so an upgrade cannot resurrect an outdated
  // prompt or references, and so older installed WebViews are harmless.
  const legacyDraftKey = 'ai-fill-taskbar-draft';
  function readLocalDraft() {
    try {
      const current = localStorage.getItem(draftKey);
      if (current !== null) return JSON.parse(current || '{}');
      const legacy = localStorage.getItem(legacyDraftKey);
      if (legacy === null) return {};
      const value = JSON.parse(legacy || '{}');
      localStorage.setItem(draftKey, JSON.stringify(value));
      localStorage.removeItem(legacyDraftKey);
      return value;
    } catch { return {}; }
  }
  function writeLocalDraft(value) {
    const serialized = JSON.stringify(value);
    localStorage.setItem(draftKey, serialized);
    // Keep a blank/identical legacy alias only while an older test or an
    // already-open previous WebView may still read it. This is deliberately
    // not an independent source of truth and is always overwritten together.
    localStorage.setItem(legacyDraftKey, serialized);
  }
  function warnDraft(text) {
    const label = document.getElementById('status');
    if (label) label.textContent = label.title = text;
  }
  const editedFields=new Set(), editedSkillCounts=new Set();
  function apply(value) {
    const appearance = value === 'classic' ? 'classic' : 'ios';
    document.documentElement.dataset.ui = appearance;
    if (window.aiFillLayout) window.aiFillLayout.apply(appearance);
    if (picker) picker.value = appearance;
    try { localStorage.setItem('recast-appearance', appearance); } catch {}
  }
  document.addEventListener('compositionstart',()=>post('ui-composing',{active:true}),true);
  document.addEventListener('compositionend',()=>post('ui-composing',{active:false}),true);
  window.addEventListener('blur',()=>post('ui-composing',{active:false}));
  function post(command, data = {}) { if (native) chrome.webview.postMessage({ id: 'ui-' + command, command, data }); }
  function restoreCount(count, explicit) {
    const control = document.getElementById('count'); if (!control) return;
    if (typeof count === 'string' && ['1', '2', '3', '4'].includes(count)) control.value = count;
    const selected = control.value || '1';
    control.dataset.countExplicit = typeof explicit === 'boolean' ? String(explicit) : String(['2', '3', '4'].includes(selected));
    delete control.dataset.requestedCount;
  }
  function applyTheme(value) {
    const theme = value === 'light' ? 'light' : 'dark';
    document.documentElement.dataset.theme = theme;
    if (themePicker) themePicker.value = theme;
    if (themeButton) {
      themeButton.textContent = theme === 'dark' ? '☀' : '☾';
      themeButton.title = theme === 'dark' ? '一起切换为浅色外观' : '一起切换为深色外观';
      themeButton.setAttribute('aria-label', themeButton.title);
    }
    try { localStorage.setItem('recast-theme', theme); } catch {}
  }
  function changeTheme(value) { applyTheme(value); post('ui-theme', { theme: document.documentElement.dataset.theme }); }
  apply(document.documentElement.dataset.ui);
  applyTheme(document.documentElement.dataset.theme);
  if (picker) picker.onchange = () => { apply(picker.value); post('ui-appearance', { appearance: picker.value }); };
  if (themeButton) themeButton.onclick = () => changeTheme(document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark');
  if (themePicker) themePicker.onchange = () => changeTheme(themePicker.value);
  window.addEventListener('storage', event => { if (event.key === 'recast-theme') applyTheme(event.newValue); });
  if (native) {
    chrome.webview.addEventListener('message', ({ data }) => {
      if (latestDraftId && data.id === latestDraftId) {
        if (!data.ok) warnDraft('草稿保存失败，请先复制提示词再退出。');
        else try {
          const local = readLocalDraft();
          editedFields.clear(); editedSkillCounts.clear();
          if (local.pendingId === latestDraftId) {
            delete local.pendingId; delete local.pendingFields; delete local.pendingSkills;
            writeLocalDraft(local);
          }
        } catch { warnDraft('已保存到本机，但无法更新快速恢复副本。'); }
        latestDraftId = '';
      }
      if (data.uiAppearance) apply(data.uiAppearance);
      if (data.uiTheme) applyTheme(data.uiTheme);
      if (data.id === 'ui-ui-init' && data.ok && awaitingDraft && data.value && typeof data.value==='object' && !Array.isArray(data.value) && data.value.taskbar && typeof data.value.taskbar==='object' && !Array.isArray(data.value.taskbar)) {
        apply(data.value.appearance); applyTheme(data.value.theme); setup(data.value.panelSetupStatus);
        if (data.value.taskbar && document.getElementById('prompt')) {
          restoringDraft=true;
          try {
            const draft=data.value.taskbar;
            for (const id of ['prompt', 'mode', 'workflow', 'promptMode']) if (!editedFields.has(id) && typeof draft[id] === 'string') document.getElementById(id).value = id==='workflow' && draft[id]==='move-repair'?'':draft[id];
            if (!editedFields.has('count') && !document.getElementById('count').dataset.channel) restoreCount(draft.count, draft.countExplicit);
            const counts={...draft.productSkillCounts}, live=window.aiFillProductSkills?.snapshot() || {};
            for (const id of editedSkillCounts) counts[id]=live[id];
            window.aiFillProductSkills?.restore(counts);
            if (!editedFields.has('workflow')) {
              const move=draft.workflow==='move-repair' && window.aiFillRestoreMoveRepair && window.aiFillRestoreMoveRepair(draft.moveRepairSession);
              // Restoring presentation is not a new skill selection. Never
              // capture a before image or clear a checkpoint as a side effect.
              if (!move) { const event=new Event('change',{bubbles:true});event.localDraftRestore=true;document.getElementById('workflow').dispatchEvent(event); }
            }
            if (window.aiFillLayout) window.aiFillLayout.sync();
          } finally { restoringDraft=false; }
        }
        awaitingDraft=false;
        // Early edits were saved locally, not as an uninitialized full host
        // draft. Serialize the merged state now, never the old timer payload.
        if (pendingDraftSave) { pendingDraftSave=false;saveDraft(); }
        document.dispatchEvent(new Event('taskbar-draft-restored'));
      }
      if (data.panelSetupStatus) setup(data.panelSetupStatus);
    });
    post('ui-init');
  }
  function setup(text) { const label = document.getElementById('panel-setup-status'); if (label && text) label.textContent = text; }
  const check = document.getElementById('panel-setup');
  if (check) check.onclick = () => { setup('正在检查属性面板…'); post('panel-setup'); };
  const docked = document.getElementById('properties-docked-open');
  if (docked) docked.onclick = () => post('properties-docked-open');
  // UI drafts stay on this computer and are never sent to a model.
  if (document.getElementById('prompt')) {
    const controls = ['prompt', 'count', 'mode', 'workflow', 'promptMode'];
    try {
      const saved = readLocalDraft();
      // Only unacknowledged edits outrank the host. A local file can never restore a PS session.
      if (native && saved.pendingId) {
        for (const id of saved.pendingFields || []) if (controls.includes(id)) editedFields.add(id);
        for (const id of saved.pendingSkills || []) editedSkillCounts.add(id);
        pendingDraftSave = true;
      }
      for (const id of ['prompt', 'mode', 'workflow', 'promptMode']) if (typeof saved[id] === 'string') document.getElementById(id).value = id==='workflow' && saved[id]==='move-repair'?'':saved[id];
      if (!document.getElementById('count').dataset.channel) restoreCount(saved.count, saved.countExplicit);
      window.aiFillProductSkills?.restore(saved.productSkillCounts);
      const event=new Event('change',{bubbles:true});event.localDraftRestore=true;
      document.getElementById('workflow').dispatchEvent(event);
    } catch {}
    if (window.aiFillLayout) window.aiFillLayout.sync();
    let timer, queued;
    function flush() {
      if (!native || !queued || awaitingDraft) return;
      clearTimeout(timer);
      try { chrome.webview.postMessage(queued); queued = null; }
      catch { warnDraft('暂时无法保存草稿，请先复制提示词再退出。'); }
    }
    window.recastFlushDraft = flush;
    window.addEventListener('pagehide', flush);
    window.addEventListener('blur', flush);
    document.addEventListener('visibilitychange', () => { if (document.hidden) flush(); });
    function save() {
      if(restoringDraft)return;
      const count = document.getElementById('count');
      const draft = Object.fromEntries(controls.filter(id => id !== 'count').map(id => [id, document.getElementById(id).value]));
      // Local storage is never authority for a PS baseline. The host persists
      // the verified ID separately; ui-init must validate both on restore.
      draft.moveRepairSession=draft.workflow==='move-repair' && window.aiFillMoveRepairState ? window.aiFillMoveRepairState() : '';
      draft.count = count.dataset.requestedCount || count.value;
      draft.countExplicit = count.dataset.countExplicit === 'true';
      draft.productSkillCounts = window.aiFillProductSkills?.snapshot();
      latestDraftId = native ? `ui-taskbar-${Date.now()}-${++draftSequence}` : '';
      const local = {...draft, workflow:draft.workflow==='move-repair'?'':draft.workflow, moveRepairSession:'',
        pendingId:latestDraftId, pendingFields:[...editedFields], pendingSkills:[...editedSkillCounts]};
      try { writeLocalDraft(local); }
      catch { warnDraft('快速恢复空间不足，请等待本机保存或复制提示词。'); }
      clearTimeout(timer);
      if (awaitingDraft) { pendingDraftSave=true;return; }
      queued = {id:latestDraftId,command:'ui-taskbar',data:draft};
      timer = setTimeout(flush, 250);
    }
    window.recastSaveDraft = saveDraft = save;
    for (const id of controls) {
      const changed=()=>{if (!restoringDraft) editedFields.add(id);save();};
      document.getElementById(id).addEventListener('input', changed);document.getElementById(id).addEventListener('change', changed);
    }
    document.addEventListener('move-repair-ready',save);
    document.addEventListener('product-skill-count-change',event=>{
      if (!restoringDraft && window.aiFillProductSkills?.supports(event.productSkill)) editedSkillCounts.add(event.productSkill);
      save();
    });
    if (native) chrome.webview.addEventListener('message', ({ data }) => { if (data.promptFromChat !== undefined) save(); });
  }
})();
