'use strict';
(() => {
  const $ = id => document.getElementById(id), pending = new Map(), cards = new Map();
  let submittedRequest = null, acceptedRequest = false, rulesTimer;
  let sequence = 0, view = { busy: false, connected: false }, files = [], importing = false, sending = false, preferencesPending = false, draftTimer, modelKey = '', initialized = false, dragDepth = 0, efforts = [], selectedEffort = '';
  let fixedReferences = [];
  let creationState=null, creationActionPending=false, rulesDirty=false;
  const draftReferences = (items = files, fixed = fixedReferences) => chatDraftReferences(items, [...fixed,...(creationState?.references||[]).map(ref=>({...ref,retained:true,referenceFile:'scene:'+creationState.sceneId+':'+ref.mentionId}))]);
  const promptEditor = window.createReferencePrompt ? createReferencePrompt($('input'), () => draftReferences(), { removedLabel: '（图片已移除）' }) : null;
  const native = !!(window.chrome && chrome.webview);
  const mentions = window.createReferenceMentions ? createReferenceMentions({
    input: $('input'), panel: $('reference-mentions'), list: $('reference-mention-list'),
    getReferences: () => draftReferences(),
    referenceAt: position => promptEditor && promptEditor.referenceAt(position),
    presentNative: data => { if (native) chrome.webview.postMessage({ command: 'reference-mentions', data }); },
    getCurrentPreview: async () => {
      const snapshot = await request('chat-capture-current');
      return window.prepareReferenceData ? prepareReferenceData(snapshot) : snapshot;
    },
    blocked: () => sending || importing || conversationPending || creationActionPending || generationPending || !!view.busy,
    onCurrentPreview: preview => { if (preview && promptEditor?.setCurrentReference) promptEditor.setCurrentReference(preview); }
  }) : null;
  if (window.createReferencePreview) createReferencePreview({ input: $('input'),
    resolve: target => {
      if (target.closest('button')) return null;
      const chip = target.closest('.prompt-reference'); if (chip) return draftReferences().find(file => file.mentionId === Number(chip.dataset.referenceId)) || null;
      const attachment = target.closest('.attachment'); if (attachment) return draftReferences().find(file => file.mentionId === Number(attachment.dataset.referenceId)) || null;
      const frame = target.closest('.message-image');
      if (frame) return { messageId: frame.closest('.message').dataset.messageId, index: Array.from(frame.parentElement.children).indexOf(frame) };
      return null;
    }, open: image => request('preview-image', image), onError: error => notice(error)
  });
  if (window.createReferenceReorder) createReferenceReorder({ list: $('attachments'), selector: '.attachment:not(.fixed-reference)', getItems: () => files, blocked: () => sending || importing || conversationPending || creationActionPending,
    move: (from, to) => { const next = files.slice(); next.splice(to, 0, next.splice(from, 1)[0]); renumberDraft(files, next); attachments(); }, onError: error => notice(error.message) });
  const effortNames = { none: '无', minimal: '最少', low: '低', medium: '中', high: '高', xhigh: '极高', max: '最高', ultra: '超高' };
  const effortHelp = { none: '直接回答，尽量减少思考时间。', minimal: '少量推理，适合简单问题。', low: '较快回复，适合日常交流。', medium: '兼顾回复速度与思考深度。', high: '更充分地分析问题，回复可能稍慢。', xhigh: '深入推理，适合复杂分析与精细创作。', max: '使用更高推理预算，适合困难问题。', ultra: '最高推理强度，支持自动任务委派。' };
  let skillPending = false, skillsKey = '', optionsKey = '', managingSkills = false;
  let generationPending = false, generationBusy = false;
  let copyingCanvas = false;
  let conversationPending = false, displayedConversation = '', conversationListKey = '', savedDraftFiles = [];
  let sidebarOpen = false;
  function activityLabel(activity) {
    const elapsed = activity.state === 'running' ? Math.max(Number(activity.durationMs) || 0, Date.now() - Date.parse(activity.startedAt || '')) : Number(activity.durationMs) || 0;
    const seconds = Math.max(0, Math.floor((Number.isFinite(elapsed) ? elapsed : 0) / 1000));
    if (activity.state === 'running') return `${activity.detail || '正在思考'} · ${seconds}秒`;
    return `${activity.state === 'failed' ? '回复失败 · ' : activity.state === 'interrupted' ? '已停止 · ' : ''}用时 ${seconds}秒`;
  }
  function updateActivity(card, activity) {
    if (!activity) { card.activityElement?.remove(); card.activityElement = null; return; }
    if (!card.activityElement) {
      const details = document.createElement('details'); details.className = 'turn-activity';
      const summary = document.createElement('summary'), body = document.createElement('div'); body.className = 'activity-content';
      summary.append(document.createElement('span')); details.append(summary, body); card.activityElement = details;
    }
    const details = card.activityElement; if (card.nextSibling !== details) card.after(details); details.activity = activity;
    details.dataset.state = activity.state; details.dataset.phase = activity.phase || '';
    details.querySelector('summary span').textContent = activityLabel(activity);
    const entries = (activity.entries || []).filter(e => e.text), key = JSON.stringify([entries, activity.state]);
    if (details.entriesKey !== key) {
      details.entriesKey = key;
      details.querySelector('.activity-content').replaceChildren(...entries.map(entry => {
        const p = document.createElement('p'); p.className = entry.kind === 'error' ? 'activity-warning' : 'activity-summary'; p.textContent = entry.text; return p;
      }));
      if (!entries.length) { const p = document.createElement('p'); p.textContent = activity.state === 'running' ? '本次尚未返回可展示的思考摘要。' : '本次未提供可展示的思考摘要。'; details.querySelector('.activity-content').append(p); }
    }
  }
  const runningActivities = new Set();
  let activityTimer = null;
  function tickActivities() {
    for (const item of runningActivities) item.querySelector('summary span').textContent = activityLabel(item.activity);
  }
  function syncActivityTimer() {
    if (!runningActivities.size || document.hidden) {
      if (activityTimer !== null) clearInterval(activityTimer);
      activityTimer = null;
    } else if (activityTimer === null) {
      tickActivities();
      activityTimer = setInterval(tickActivities, 1000);
    }
  }
  document.addEventListener('visibilitychange', syncActivityTimer);
  function setSidebar(open) {
    sidebarOpen = open; $('chat-sidebar').hidden = !open; $('chat-sidebar').inert = !open;
    $('chat-sidebar').setAttribute('aria-hidden', String(!open)); document.body.dataset.sidebarOpen = String(open);
    $('sidebar-toggle').setAttribute('aria-expanded', String(open)); $('sidebar-scrim').hidden = !open;
    $('chat-content').inert = open;
  }
  setSidebar(sidebarOpen);
  function request(command, data = {}) {
    if (!native) return Promise.reject(new Error('请从 RECAST 任务栏打开创作。'));
    return new Promise((resolve, reject) => {
      const id = String(++sequence), timer = setTimeout(() => { pending.delete(id); reject(new Error('操作超时，请重新连接 Codex。')); }, 2400000);
      pending.set(id, { resolve, reject, timer }); chrome.webview.postMessage({ id, command, data });
    });
  }
  function notice(text = '') { $('notice').textContent = text; $('notice').hidden = !text; }
  function disabled(element, value) { value=!!value; if(element.disabled!==value)element.disabled=value; }
  function selectedReplyText(card) {
    const selection = window.getSelection();
    if (!selection || selection.rangeCount === 0 || selection.isCollapsed) return '';
    const range = selection.getRangeAt(0), text = card.querySelector('.text');
    if (!text || !text.contains(range.commonAncestorContainer)) return '';
    const start = range.startContainer, end = range.endContainer;
    if (!text.contains(start) || !text.contains(end)) return '';
    return selection.toString().replace(/\u00a0/g, ' ').trim();
  }
  function replySelection(card) { return selectedReplyText(card) || card.rawText || ''; }
  async function useReply(card) {
    if (!card?.dataset.messageId || !card.rawText?.trim()) return;
    try {
      await request('chat-use', { messageId: card.dataset.messageId, selectedText: selectedReplyText(card) });
      notice('已填入提示词');
    } catch (error) { notice(error.message); }
  }
  async function generateReply(card, button) {
    if (!card?.dataset.messageId || !card.rawText?.trim() || generationPending || generationBusy) return;
    generationPending = true; button.disabled = true; controls();
    const selected = selectedReplyText(card);
    try {
      await request('chat-generate', { messageId: card.dataset.messageId, selectedText: selected });
      notice(selected ? '选中文字开始生图' : '这段回复开始生图');
    }
    catch (error) { notice(error.message); }
    finally { generationPending = false; controls(); }
  }
  function controls() {
    creationControls();
    const busy = !!view.busy || sending || conversationPending || creationActionPending;
    disabled($('copy-current'), copyingCanvas || importing || generationBusy);
    $('send').hidden = busy; $('stop').hidden = !busy; $('stop').disabled = !!view.stopping;
    disabled($('send'), busy || importing || preferencesPending || skillPending || !$('input').value.trim() || !view.connected);
    for (const id of ['new', 'new-inline']) disabled($(id),sending || importing || conversationPending);
    for (const id of ['model', 'reconnect', 'choose-path']) disabled($(id),busy || importing || !!view.connecting);
    $('library-connection').textContent=view.connecting?'正在连接':view.connected?'Codex 已连接':'尚未连接';
    // A running turn owns its submitted snapshot; these files belong to the next draft.
    for (const id of ['attach', 'capture-current', 'files']) disabled($(id),sending || importing || conversationPending || creationActionPending);
    // A send owns the draft while it captures the current canvas and builds
    // the request.  Lock the editor immediately so text typed during that
    // await cannot be cleared by the later successful send.
    disabled($('input'), sending || importing || conversationPending || creationActionPending);
    for (const button of $('attachments').querySelectorAll('button')) disabled(button,sending || importing || conversationPending || creationActionPending);
    for (const button of $('attachments').querySelectorAll('.fixed-reference button')) disabled(button,busy || importing);
    for (const button of $('conversation-list').querySelectorAll('button')) disabled(button,sending || importing || conversationPending);
    disabled($('model'), $('model').disabled || preferencesPending);
    disabled($('effort-toggle'), busy || preferencesPending || !view.connected || !(view.models || []).length);
    for (const id of ['effort', 'effort-reset']) disabled($(id),busy || preferencesPending || !view.connected || !efforts.length);
    for (const button of $('effort-ticks').querySelectorAll('button')) disabled(button,busy || preferencesPending || !view.connected || !efforts.length);
    for (const id of ['skill-toggle', 'skill-clear', 'skills-refresh', 'skills-manage', 'skills-add-all', 'skills-remove-all']) disabled($(id),busy || skillPending || !view.connected || !!view.skillsLoading);
    for (const button of $('skills-list').querySelectorAll('button')) disabled(button,busy || skillPending || !!view.skillsLoading);
    if (busy) { closeEffort(); closeSkills(); }
    for (const button of $('messages').querySelectorAll('.chat-generate')) disabled(button,busy || generationPending || generationBusy || !button.closest('.message').rawText?.trim());
  }
  function imageStatus(state) {
    generationBusy = !!state.busy;
    const label = $('image-status'); label.hidden = !state.stage || state.stage === 'idle';
    const text = 'RECAST · ' + (state.status || '正在生成'); if (label.textContent !== text) label.textContent = text;
    label.classList.toggle('busy', generationBusy); controls();
  }
  function closeSkills() { $('skills-panel').hidden = true; $('skill-toggle').setAttribute('aria-expanded', 'false'); }
  async function selectSkill(path) {
    if (skillPending || view.busy || sending) return;
    skillPending = true; controls();
    try { await request('chat-skill', { path }); view = { ...view, selectedSkill: path }; renderSkills(); closeSkills(); $('input').focus(); }
    finally { skillPending = false; controls(); }
  }
  async function setSkillVisibility(path, included, all = false) {
    if (skillPending || view.busy || sending || conversationPending) return;
    skillPending = true; controls(); notice();
    let updated = false;
    try {
      render(await request('chat-skill-visibility', { path, included, all }));
      updated = true;
    }
    finally {
      skillPending = false; controls();
      if (updated && !$('skills-panel').hidden) { const next = Array.from($('skills-list').querySelectorAll('.skill-option')).find(button => button.dataset.skillPath === path) || $(all ? included ? 'skills-add-all' : 'skills-remove-all' : 'skills-manage'); next.focus(); }
    }
  }
  function renderSkills() {
    const skills = view.skills || [], available = view.availableSkills || skills, chosen = skills.find(s => s.path === view.selectedSkill);
    // Once invoked, the skill belongs to this conversation, not the next draft.
    const used = !!chosen && (view.messages || []).some(message => message.role === 'user' && (message.skills || []).includes(chosen.label || chosen.name));
    $('selected-skill').hidden = !view.selectedSkill || used;
    $('selected-skill-label').textContent = chosen ? chosen.label || chosen.name : '所选技能不可用 · 请重新选择';
    $('skill-toggle').classList.toggle('active', !!view.selectedSkill);
    $('skill-toggle').title = used ? `本会话继续使用：${chosen.label || chosen.name} · 可在菜单切换技能或普通对话` : '选择本机 Codex 技能';
    $('skills-manage').textContent = managingSkills ? '完成' : '添加技能';
    $('skills-manage').setAttribute('aria-pressed', String(managingSkills));
    $('skills-manage-actions').hidden = !managingSkills;
    $('skills-hint').textContent = managingSkills ? '勾选后自动保存；仅管理本插件菜单，本机技能文件保留。' : '调用后在本会话持续生效；切换普通对话可停用，× 仅移除菜单入口。';
    $('skills-status').textContent = view.skillsError || (view.skillsLoading ? '正在读取本机技能…' : `已加入 ${skills.length} / ${available.length} 个技能`);
    const query = $('skills-search').value.trim().toLocaleLowerCase();
    const list = $('skills-list'); list.replaceChildren();
    function option(label, description, path, name) {
      const row = document.createElement('div'); row.className = 'skill-row';
      const button = document.createElement('button'); button.className = 'skill-option';
      const included = skills.some(s => s.path === path);
      if (managingSkills) { button.setAttribute('role', 'checkbox'); button.setAttribute('aria-checked', String(included)); const check = document.createElement('span'); check.className = 'skill-inclusion'; check.textContent = included ? '✓' : '+'; check.setAttribute('aria-hidden', 'true'); button.append(check); }
      else button.setAttribute('aria-pressed', String((view.selectedSkill || '') === path));
      const title = document.createElement('strong'); title.textContent = label;
      const detail = document.createElement('span'); detail.textContent = description;
      const copy = document.createElement('div'); copy.className = 'skill-copy'; copy.append(title, detail); if (name && name !== label) { const id = document.createElement('small'); id.textContent = '$' + name; copy.append(id); }
      button.append(copy); button.dataset.skillPath = path; button.onclick = () => run(() => managingSkills ? setSkillVisibility(path, !included) : selectSkill(path)); row.append(button);
      if (path && !managingSkills) { const remove = document.createElement('button'); remove.className = 'skill-remove'; remove.dataset.skillPath = path; remove.textContent = '×'; remove.title = '从菜单移除 ' + label; remove.setAttribute('aria-label', remove.title); remove.onclick = () => run(async () => { await setSkillVisibility(path, false); const next = $('skills-list').querySelector('.skill-remove') || $('skills-manage'); next.focus(); }); row.append(remove); }
      list.append(row);
    }
    if (!managingSkills) option('普通对话', '不额外加载技能规则', '', '');
    let matches = 0;
    for (const skill of managingSkills ? available : skills) if ([skill.label, skill.name, skill.description].join(' ').toLocaleLowerCase().includes(query)) { option(skill.label || skill.name, skill.description || '', skill.path, skill.name); matches++; }
    if (!matches) { const empty = document.createElement('p'); empty.className = 'skills-empty'; empty.textContent = query ? '没有找到匹配的技能' : managingSkills ? '没有可添加的技能，请先在本机 Codex 安装后刷新。' : '还没有加入技能，点击“添加技能”选择常用项目。'; list.append(empty); }
    controls();
  }
  function closeEffort() { $('effort-panel').hidden = true; $('effort-toggle').setAttribute('aria-expanded', 'false'); }
  function currentModel() { return (view.models || []).find(m => m.model === $('model').value) || {}; }
  function modelLabel(model) {
    const name = model.displayName || model.model || '';
    // Keep provider IDs intact. Only known Codex branding has a compact display form.
    return /^gpt-\d/i.test(name) ? name.replace(/^gpt-/i, '').split('-').map(part => part ? part[0].toUpperCase() + part.slice(1) : part).join(' ') : name;
  }
  function showEffort(value) {
    const model = currentModel(); efforts = (model.supportedReasoningEfforts || []).filter(e => e.reasoningEffort);
    selectedEffort = efforts.some(e => e.reasoningEffort === value) ? value : (efforts.find(e => e.reasoningEffort === model.defaultReasoningEffort) || efforts[0] || {}).reasoningEffort || '';
    $('effort').max = String(Math.max(0, efforts.length - 1)); $('effort').value = String(Math.max(0, efforts.findIndex(e => e.reasoningEffort === selectedEffort)));
    $('effort-panel').style.setProperty('--effort-fill', `${efforts.length > 1 ? Number($('effort').value) / (efforts.length - 1) * 100 : 0}%`);
    $('effort').setAttribute('aria-valuetext', effortNames[selectedEffort] || selectedEffort || '模型默认');
    const strength = effortNames[selectedEffort] || selectedEffort || '模型默认', compactModel = modelLabel(model), toggle = $('effort-toggle');
    if (toggle.dataset.model !== compactModel || toggle.dataset.strength !== strength) {
      const name = document.createElement('span'), effort = document.createElement('span');
      name.className = 'effort-model-name'; name.textContent = compactModel; name.hidden = !compactModel;
      effort.className = 'effort-strength-name'; effort.textContent = strength;
      toggle.replaceChildren(name, document.createTextNode(compactModel ? ' ' : ''), effort);
      toggle.dataset.model = compactModel; toggle.dataset.strength = strength;
      toggle.title = `${model.displayName || model.model || 'Codex'} · 推理强度：${strength}`;
    }
    $('effort-label').textContent = effortNames[selectedEffort] || selectedEffort || '模型默认';
    $('effort').title = effortHelp[selectedEffort] || (efforts.find(e => e.reasoningEffort === selectedEffort) || {}).description || '此模型使用默认推理设置。';
    const ticks = $('effort-ticks'); ticks.replaceChildren(...efforts.map(e => {
      const value = e.reasoningEffort, span = document.createElement('button'); span.type = 'button'; span.role = 'option';
      span.dataset.value = value; span.textContent = effortNames[value] || value; span.title = e.description || effortHelp[value] || value;
      span.classList.toggle('selected', value === selectedEffort); span.setAttribute('aria-selected', String(value === selectedEffort));
      span.id = `effort-option-${value}`;
      span.onclick = () => { if (preferencesPending || span.disabled) return; showEffort(value); run(saveOptions); };
      return span;
    }));
    ticks.setAttribute('aria-activedescendant', selectedEffort ? `effort-option-${selectedEffort}` : '');
  }
  async function saveOptions() {
    const model = $('model').value, effort = selectedEffort;
    preferencesPending = true; controls();
    try { await request('chat-options', { model, effort }); view = { ...view, model, effort }; }
    catch (error) { notice(error.message); $('model').value = view.model; showEffort(view.effort); }
    finally { preferencesPending = false; controls(); }
  }
  function render(state) {
    let restoredUpdateDraft = false;
    view = state;
    const nextSkillsKey = JSON.stringify([state.skills, state.availableSkills, state.selectedSkill, state.skillsLoading, state.skillsError, (state.messages || []).filter(m => m.role === 'user').flatMap(m => m.skills || [])]);
    if (nextSkillsKey !== skillsKey) { skillsKey = nextSkillsKey; renderSkills(); }
    const incomingConversation = state.conversationId || 'legacy';
    const conversationChanged = incomingConversation !== displayedConversation;
    const nextFixed = state.fixedReferences || [];
    if (initialized && incomingConversation === displayedConversation && JSON.stringify(nextFixed) !== JSON.stringify(fixedReferences)) {
      renumberDraft(files, files, fixedReferences, nextFixed); attachments();
    } else fixedReferences = nextFixed;
    if (!initialized || incomingConversation !== displayedConversation) {
      clearTimeout(draftTimer); displayedConversation = incomingConversation;
      $('input').value = state.draft || '';
      initialized = false; files = Array.isArray(state.draftImages) ? state.draftImages.map(file => ({ ...file })) : []; attachments();
      savedDraftFiles = files.slice(); initialized = true; restoredUpdateDraft = Array.isArray(state.draftImages) && state.draftImages.length > 0;
    }
    const nextListKey = JSON.stringify([state.conversationId, state.conversations, state.removedConversations, state.navigationError]);
    if (nextListKey !== conversationListKey) { conversationListKey = nextListKey; renderConversations(); }
    const key = JSON.stringify(state.models || []);
    if (key !== modelKey) {
      modelKey = key; $('model').replaceChildren();
      for (const model of state.models || []) $('model').add(new Option(modelLabel(model), model.model));
      if (!$('model').options.length) $('model').add(new Option('尚未连接', ''));
    }
    const nextOptionsKey = JSON.stringify([modelKey, state.model, state.effort]);
    if (!preferencesPending && nextOptionsKey !== optionsKey) { optionsKey = nextOptionsKey; $('model').value = state.model || $('model').options[0].value; showEffort(state.effort); }
    $('executable').textContent = state.executable || '尚未找到 codex.exe';
    $('state').textContent = (state.status || '').replace(/Reconnecting\s*(?:\.{3}|…)?\s*(\d+)\s*\/\s*(\d+)/gi, '连接中断，正在重试（$1/$2）'); $('state').classList.toggle('busy', !!state.busy);
    $('state').hidden = !!state.busy && (state.messages || []).some(m => m.activity?.state === 'running');
    const log = $('messages'), scroller = $('creation-content') || log, stick = scroller.scrollHeight - scroller.scrollTop - scroller.clientHeight < 90;
    const messages = [...(state.messages || [])];
    messages.push(...(state.creationStreams || []));
    const ids = new Set(messages.map(m => m.id));
    runningActivities.clear();
    for (const [id, card] of cards) if (!ids.has(id)) { card.activityElement?.remove(); card.remove(); cards.delete(id); }
    $('empty').hidden = messages.length > 0;
    for (const message of messages) {
      let card = cards.get(message.id);
      if (!card) {
        card = document.createElement('article'); card.className = `message ${message.role}`; card.dataset.messageId = message.id;
        const role = document.createElement('div'); role.className = 'role'; role.textContent = message.role === 'user' ? '你' : 'Codex';
        const text = document.createElement('div'); text.className = 'text';
        const previews = document.createElement('div'); previews.className = 'message-images';
        const names = document.createElement('div'); names.className = 'image-names';
        const skills = document.createElement('div'); skills.className = 'message-skills';
        card.append(role, skills, previews, text, names);
        if (message.role === 'assistant') {
          const tools = document.createElement('div'); tools.className = 'tools';
          const copy = document.createElement('button'); copy.textContent = '复制回复'; copy.onclick = () => run(() => request('chat-copy', { text: card.rawText }));
          const fill = document.createElement('button'); fill.textContent = '填入提示词'; fill.title = '将选中的文字填入 RECAST 提示词；未选择时使用可识别的完整提示词';
          fill.onclick = () => run(() => useReply(card));
          const generate = document.createElement('button'); generate.className = 'chat-generate'; generate.textContent = '直接生成'; generate.title = '使用选中的文字生成；未选择时使用整段回复';
          generate.onclick = () => run(() => generateReply(card, generate));
          tools.append(copy, fill, generate); card.append(tools);
        }
        cards.set(message.id, card); log.append(card);
      }
      card.classList.toggle('streaming', !!message.streaming);
      const tools = card.querySelector('.tools'); if (tools) tools.hidden = !!message.streaming;
      const text = card.querySelector('.text');
      if (card.rawText !== message.text) {
        card.rawText = message.text;
        if (message.role === 'assistant') renderChatMarkdown(text, message.text, code => run(() => request('chat-copy', { text: code })));
        else text.textContent = message.text;
      }
      const nextPreviews=message.previews||[],numbers=JSON.stringify(message.imageNumbers||[]);
      if (!card.previews || card.previews.length!==nextPreviews.length || card.imageNumbers!==numbers || nextPreviews.some((p,i)=>p.dataUrl!==card.previews[i].dataUrl || p.name!==card.previews[i].name)) {
        card.previews = nextPreviews;card.imageNumbers=numbers;
        card.querySelector('.message-images').replaceChildren(...(message.previews || []).map((p, index) => {
          const frame = document.createElement('div'); frame.className = 'message-image';
          const img = document.createElement('img'); if (/^data:image\/(png|jpeg|webp);base64,/.test(p.dataUrl)) img.src = p.dataUrl;
          img.alt = `图${index + 1} · ${p.name}`; img.title = img.alt;
          const number = document.createElement('span'); number.className = 'message-image-number'; number.textContent = `图${message.imageNumbers?.[index] || index + 1}`;
          frame.append(img, number); return frame;
        }));
      }
      card.querySelector('.image-names').textContent = !(message.previews || []).length ? (message.images || []).map((name, index) => `图${message.imageNumbers?.[index] || index + 1}：${name}`).join('\n') : '';
      card.querySelector('.message-skills').textContent = (message.skills || []).map(name => `技能：${name}`).join(' · ');
      updateActivity(card, message.activity);
      if (message.activity?.state === 'running') runningActivities.add(card.activityElement);
    }
    syncActivityTimer();
    const user = messages.findLast(m => m.role === 'user');
    if (user?.activity?.receivedMs && !user.activity.paintedMs && !document.hidden &&
        messages.slice(messages.indexOf(user)+1).some(m => m.role === 'assistant' && m.text)) {
      const card = cards.get(user.id);
      if (!card.paintScheduled) {
        card.paintScheduled = true;
        requestAnimationFrame(() => requestAnimationFrame(() => {
          if (!document.hidden && card.isConnected) request('chat-first-paint',{id:user.id,time:Date.now()}).catch(()=>{card.paintScheduled=false;});
          else card.paintScheduled=false;
        }));
      }
    }
    renderCreation(state.creation, conversationChanged);
    if (stick) scroller.scrollTop = scroller.scrollHeight;
    controls();
    if (restoredUpdateDraft) request('chat-update-draft-restored').catch(error => notice(error.message));
  }
  function creationControls(){
    const busy=!!(view.busy||sending||creationActionPending||conversationPending);
    document.querySelectorAll('[data-creation-kind],#creation-next,#creation-scene-select,#creation-generate,#creation-rules-save,#creation-rules,#creation-context-references button').forEach(button=>button.disabled=busy);
    for(const button of document.querySelectorAll('#creation-results button'))button.disabled=!!(sending||creationActionPending||conversationPending||(button.dataset.creationAction==='fill'&&(creationState?.canFill===false||button.dataset.unavailable==='true')));
    const baseUnavailable=creationState?.generationBasis==='version'&&(creationState.versions||[]).some(v=>v.id===creationState.selectedVersion&&v.unavailable);
    if($('creation-generate'))$('creation-generate').disabled=busy||baseUnavailable;
    for(const id of ['creation-scene-select','creation-rules','creation-rules-save'])disabled($(id),sending||conversationPending);
  }
  function creationRecoveryAction(turn){
    if(turn.phase==='generation-unknown')return {command:'creation-recover',label:'查询原生图任务'};
    if(turn.captureFile&&turn.phase==='failed-discussion')return {command:'creation-retry-discussion',label:'重试这条讨论'};
    if(turn.captureFile&&turn.phase==='failed-planning')return {command:'creation-retry-planning',label:'恢复原方案（不生图）'};
    if(['failed-before-submit','failed-generation','failed-planning','failed-discussion'].includes(turn.phase))return {command:'creation-restore-request',label:'恢复原文字到草稿'};
    return null;
  }
  function renderCreation(state, conversationChanged=false){
    if(!state)return;
    const changed=creationState&&creationState.sceneId!==state.sceneId;
    creationState=state;
    if(changed || conversationChanged){rulesDirty=false;if(!conversationChanged){files=(state.draftImages||[]).map(x=>({...x}));savedDraftFiles=files.slice();fixedReferences=[];$('input').value=state.draft||'';attachments();}}
    const references=$('creation-context-references');references.replaceChildren();
    for(const ref of state.references||[]){const figure=document.createElement('figure'),image=document.createElement('img'),label=document.createElement('figcaption'),mention=document.createElement('button'),remove=document.createElement('button');image.src=ref.dataUrl;image.alt=ref.name||'外部参考';image.ondblclick=()=>run(()=>request('preview-image',{name:image.alt,dataUrl:ref.dataUrl}));label.textContent='参考图'+ref.mentionId;mention.type='button';mention.textContent='@';mention.title='引用参考图'+ref.mentionId;mention.onclick=()=>{if(view.busy||sending||creationActionPending)return;const input=$('input');input.setRangeText('@参考图'+ref.mentionId,input.selectionStart,input.selectionEnd,'end');input.dispatchEvent(new Event('input',{bubbles:true}));input.focus();};remove.type='button';remove.textContent='×';remove.setAttribute('aria-label','移除参考图'+ref.mentionId);remove.onclick=async()=>{if(await creationCommand('creation-remove-reference',{mentionId:ref.mentionId})){if(promptEditor)promptEditor.remapReferenceIds({[ref.mentionId]:null},()=>{});}};figure.append(image,label,mention,remove);references.append(figure);}
    references.hidden=!(state.references||[]).length;
    if(promptEditor)promptEditor.refresh(true);
    const scenes=$('creation-scene-select'),key=JSON.stringify(state.scenes||[]);
    if(scenes.dataset.key!==key){scenes.replaceChildren(...(state.scenes||[]).map(scene=>{const option=document.createElement('option');option.value=scene.id;option.textContent=`第 ${scene.number} 张 · ${scene.versions} 个版本`;return option;}));scenes.dataset.key=key;}
    scenes.value=state.sceneId;$('creation-target-name').title=state.visualStatus||'';$('creation-target-name').textContent=state.hasTarget?`${({current:'当前画面',selection:'选区',layer:'选中图层'})[state.kind]||'引用'} · ${state.target}`:'讨论时自动读取PS画面；生成时锁定回填目标';
    const img=$('creation-source');img.hidden=!state.reference?.dataUrl;if(state.reference?.dataUrl)img.src=state.reference.dataUrl;
    if(!rulesDirty)$('creation-rules').value=state.rules||'';
    const results=$('creation-results'),versions=state.versions||[];results.hidden=!versions.length;
    const versionsKey=JSON.stringify([state.sceneId,versions,state.selectedVersion]);
    if(results.dataset.key!==versionsKey){results.dataset.key=versionsKey;results.replaceChildren();
      const title=document.createElement('div');title.className='creation-result-heading';title.textContent=`第 ${state.number} 张 · 生成版本`;results.append(title);
      const list=document.createElement('div');list.className='creation-version-list';results.append(list);
      versions.forEach((version,index)=>{const card=document.createElement('article');card.className='creation-version';card.dataset.selected=String(version.id===state.selectedVersion);
        const image=document.createElement('img');image.src=version.image;image.alt=`第${state.number}张版本${index+1}`;image.ondblclick=()=>run(()=>request('preview-image',{name:image.alt,dataUrl:version.image}));
        const select=document.createElement('button');select.type='button';select.dataset.creationAction='select';select.textContent=`版本 ${index+1}${version.id===state.selectedVersion?' · 当前':''}`;select.onclick=()=>creationCommand('creation-select-version',{versionId:version.id});
        const fill=document.createElement('button');fill.type='button';fill.dataset.creationAction='fill';fill.dataset.unavailable=String(!!version.unavailable);fill.textContent=version.unavailable?'文件暂不可用':version.filled?'读取当前反馈':'回填PS';fill.title=version.unavailable?(version.availabilityMessage||'原文件暂不可用，历史预览仍可查看'):version.filled?'重新读取实际PS画面，不重复插入图层':'作为新图层回填到引用时的原文档';fill.onclick=()=>creationCommand(version.filled?'creation-review':'creation-fill',{versionId:version.id});
        card.append(image,select,fill);if(version.unavailable){const status=document.createElement('p');status.textContent=version.availabilityMessage||'原结果文件暂不可用；历史和预览已保留。恢复文件后可重新使用。';card.append(status);}if(version.filled){const present=document.createElement('button');present.dataset.creationAction='fill';present.dataset.unavailable=String(!!version.unavailable);present.textContent='切换PS到此版本';present.title='显示此版本并隐藏本画面的其它生成版本';present.onclick=()=>creationCommand('creation-fill',{versionId:version.id});card.append(present);}if(version.feedback){const feedback=document.createElement('p');feedback.textContent=version.feedback;card.append(feedback);}list.append(card);
      });
    }
    let config=$('creation-image-configuration');if(!config){config=document.createElement('div');config.id='creation-image-configuration';$('creation-generate').before(config);}
    const cfg=state.configuration;config.textContent=cfg?`图片：${cfg.channel} · ${cfg.model} · ${cfg.count}张 · ${cfg.size||'自动尺寸'} · ${cfg.aspect||'自动比例'} · ${cfg.price||'价格未知'}`:'图片配置读取中；下方模型为Codex讨论模型';
    let suggestions=$('creation-suggestion-actions');if(!suggestions){suggestions=document.createElement('div');suggestions.id='creation-suggestion-actions';results.after(suggestions);}suggestions.replaceChildren();
    for(const [i,text] of (state.suggestions||[]).entries()){const b=document.createElement('button');b.textContent=`${i+1}：${text}`;b.title='写入下一条草稿，不自动生成';b.onclick=()=>{$('input').value=`按${i+1}改`;$('input').dispatchEvent(new Event('input',{bubbles:true}));$('input').focus();};suggestions.append(b);}
    let recovery=$('creation-request-recovery');if(!recovery){recovery=document.createElement('div');recovery.id='creation-request-recovery';results.after(recovery);}recovery.replaceChildren();
    for(const turn of state.requests||[]){const action=creationRecoveryAction(turn);if(!action)continue;const row=document.createElement('div'),label=document.createElement('span'),button=document.createElement('button');label.textContent=turn.error||'此轮未完成';button.textContent=action.label;button.title='沿用原请求，不新建收费生成';button.disabled=!!view.busy;button.onclick=()=>creationCommand(action.command,{requestId:turn.id});row.append(label,button);recovery.append(row);}
    creationControls();
  }
  async function creationCommand(command,data={}){
    const navigation=['creation-next','creation-select-scene','creation-select-version','creation-rules'].includes(command);
    const resultAction=['creation-fill','creation-review'].includes(command);
    if(resultAction&&(creationState?.versions||[]).some(v=>v.id===data.versionId&&v.unavailable)){notice('原结果文件暂不可用，历史预览仍可查看。请恢复原文件或查询原任务。');return;}
    if(creationActionPending||sending||conversationPending||(!navigation&&!resultAction&&view.busy)||(resultAction&&creationState?.canFill===false))return;
    data={...data,sceneId:data.sceneId||creationState?.sceneId,conversationId:view.conversationId,draftSceneId:creationState?.sceneId,draftVersionId:creationState?.selectedVersion||'',draft:$('input').value,draftImages:files.map(x=>({...x})),rules:$('creation-rules').value};
    const origin=view.conversationId;
    creationActionPending=true;controls();notice();
    try{const state=await request(command,data);if(command==='creation-rules')rulesDirty=false;if(origin===view.conversationId){renderCreation(state);if(command==='creation-select-version'){$('input').value=state.draft||'';files=(state.draftImages||[]).map(x=>({...x}));savedDraftFiles=files.slice();attachments();}else if(command==='creation-restore-request'&&$('input').value===data.draft){$('input').value=state.draft||'';$('input').dispatchEvent(new Event('input',{bubbles:true}));}}return true;}
    catch(error){notice(error.message);return false;}finally{creationActionPending=false;controls();}

  }
  $('creation-next').onclick=()=>creationCommand('creation-next');
  $('creation-scene-select').onchange=()=>creationCommand('creation-select-scene',{sceneId:$('creation-scene-select').value});
  document.querySelectorAll('[data-creation-kind]').forEach(button=>button.onclick=()=>creationCommand('creation-capture',{kind:button.dataset.creationKind}));
  $('creation-generate').onclick=async()=>{
    if($('input').value.trim()){
      const original=$('input').value;
      $('input').value=original+'\n生成';
      // Explicit button action authorizes this submission; host still applies channel fees.
      await sendMessage(true,original);
    }else {$('input').value='生成';await sendMessage(true);}
  };
  $('creation-rules-toggle').onclick=()=>{const panel=$('creation-rules-panel');panel.hidden=!panel.hidden;$('creation-rules-toggle').setAttribute('aria-expanded',String(!panel.hidden));if(!panel.hidden)$('creation-rules').focus();};
  $('creation-rules').oninput=()=>{rulesDirty=true;clearTimeout(rulesTimer);const conversation=view.conversationId;rulesTimer=setTimeout(()=>{if(conversation===view.conversationId)creationCommand('creation-rules',{rules:$('creation-rules').value});},500);};
  $('creation-rules-save').onclick=()=>creationCommand('creation-rules',{rules:$('creation-rules').value});
  async function run(action) { try { notice(); await action(); } catch (error) { notice(error.message); } }
  if (native) chrome.webview.addEventListener('message', event => {
    const message = event.data;
    if(message.designflowCanvasVisible!==undefined){$('designflow-toggle').setAttribute('aria-expanded',String(message.designflowCanvasVisible));return;}
    if(message.creationAccepted){if(submittedRequest?.id===message.creationAccepted){submittedRequest.accepted=true;acceptedRequest=true;sending=false;view={...view,busy:true};controls();}return;}
    if (message.imageGeneration) { imageStatus(message.imageGeneration); return; }
    if (message.chat) { render(message.chat); return; }
    const task = pending.get(message.id); if (!task) return;
    clearTimeout(task.timer); pending.delete(message.id); if (message.ok) task.resolve(message.value); else task.reject(new Error(message.error || '操作未完成。'));
  });
  function attachments() {
    $('attachments').replaceChildren();
    draftReferences().filter(file=>!file.retained).forEach(file => {
      const index = files.indexOf(file.draftFile), numberId = file.mentionId;
      const card = document.createElement('div'); card.className = file.pinned ? 'attachment fixed-reference' : 'attachment'; card.dataset.referenceId = String(numberId);
      card.draggable = !file.pinned; card.tabIndex = 0; card.setAttribute('aria-label', file.pinned ? `固定图${numberId}，${file.name}` : `图${numberId}，拖动排序，Alt 加左右方向键移动`); card.title = `${file.name} · ${file.pinned ? '固定参考图，后续消息继续使用' : '拖动调整顺序'}`;
      const image = document.createElement('img'); if (file.dataUrl) image.src = file.dataUrl; image.alt = `图${numberId} · ${file.name}`;
      image.draggable = false;
      const number = document.createElement('span'); number.className = 'attachment-number'; number.textContent = `图${numberId}${file.pinned ? ' · 固定' : ''}`;
      const name = document.createElement('span'); name.className = 'attachment-name'; name.textContent = file.name;
      const remove = document.createElement('button'); remove.textContent = '×'; remove.setAttribute('aria-label', `${file.pinned ? '取消固定' : '移除'}图${numberId} ${file.name}`); remove.title = file.pinned ? '取消固定，后续消息不再自动携带' : '移除图片'; remove.onclick = () => {
        if (sending || importing || conversationPending || creationActionPending) return;
        if (file.pinned) { if (!view.busy) run(async () => render(await request('chat-reference-unpin', { number: numberId, referenceFile: file.referenceFile }))); return; }
        try { const next = files.filter((_, at) => at !== index); renumberDraft(files, next); attachments(); } catch (error) { notice(error.message); }
      };
      card.append(image, number, name, remove); $('attachments').append(card);
    }); if (promptEditor) promptEditor.refresh(true); controls(); if (initialized) scheduleDraft();
  }
  // Resolve references against the old list in one pass so 1→2 and 2→3 never cascade.
  function renumberDraft(previous, next, previousFixed = fixedReferences, nextFixed = fixedReferences) {
    const mapping = chatReferenceMapping(draftReferences(previous, previousFixed), draftReferences(next, nextFixed));
    if (promptEditor) {
      promptEditor.remapReferenceIds(mapping, () => { files = next; fixedReferences = nextFixed; }); return;
    }
    const input = $('input'), text = input.value, start = input.selectionStart, end = input.selectionEnd;
    const changes = [];
    const updated = text.replace(referenceTokens('', true), (label, prefix, digits, offset) => {
      if (!Object.hasOwn(mapping, Number(digits))) return label;
      const number = mapping[Number(digits)];
      const value = number === null ? '（图片已移除）' : prefix + number;
      changes.push({ offset, length: label.length, value }); return value;
    });
    files = next; fixedReferences = nextFixed; if (updated === text) return;
    const caret = position => {
      let shift = 0;
      for (const change of changes) {
        if (position >= change.offset + change.length) shift += change.value.length - change.length;
        else if (position > change.offset) return change.offset + shift + change.value.length;
      }
      return position + shift;
    };
    input.value = updated; input.setSelectionRange(caret(start), caret(end)); input.dispatchEvent(new Event('input', { bubbles: true }));
  }
  async function captureCurrent() {
    if (sending || importing || conversationPending || creationActionPending) return;
    importing = true; controls(); notice();
    try {
      const snapshot = await request('chat-capture-current');
      const current = await prepareReferenceData(snapshot);
      current.source = snapshot.source === 'upload' ? 'upload' : 'canvas';
      const existing = files.find(file => file.source === 'canvas');
      files = [current, ...files.filter(file => file.source !== 'canvas')];
      attachments();
      notice(existing ? '已更新当前画面快照' : '已添加当前画面快照');
    } catch (error) { notice(error.message); }
    finally { importing = false; controls(); }
  }
  async function addFiles(incoming) {
    if (sending || importing || conversationPending || creationActionPending) { notice(conversationPending ? '正在切换对话，请稍后再添加图片。' : sending ? '消息正在发送，请稍后再添加图片。' : '正在导入图片，请稍后再添加。'); return; }
    if (!incoming.length) return;
    importing = true; controls();
    try {
      const added = [];
      for (const file of incoming) added.push(await prepareReference(file));
      files.push(...added); notice(); attachments();
    } catch (error) { notice(error.message); } finally { importing = false; controls(); }
  }
  $('attach').onclick = () => $('files').click();
  $('capture-current').onclick = captureCurrent;
  $('copy-current').onpointerdown = event => event.preventDefault();
  $('copy-current').onclick = async () => {
    if (copyingCanvas || importing || generationBusy) return;
    copyingCanvas = true; controls(); notice();
    try {
      const image = await request('chat-copy-current');
      notice(`已复制当前画面 · ${image.width}×${image.height} · ${image.bitDepth} 位无损 PNG`);
    } catch (error) { notice(error.message); }
    finally { copyingCanvas = false; controls(); }
  };
  document.addEventListener('paste', e => {
    const incoming = Array.from(e.clipboardData?.items || []).filter(item => item.kind === 'file' && item.type.startsWith('image/')).map(item => item.getAsFile()).filter(Boolean);
    if (incoming.length) { e.preventDefault(); addFiles(incoming); }
  });
  $('files').onchange = async () => { await addFiles(Array.from($('files').files)); $('files').value = ''; };
  document.addEventListener('dragenter', e => { if (Array.from(e.dataTransfer?.types || []).includes('Files')) { e.preventDefault(); dragDepth++; $('drop').hidden = false; } });
  document.addEventListener('dragover', e => { if (Array.from(e.dataTransfer?.types || []).includes('Files')) { e.preventDefault(); e.dataTransfer.dropEffect = sending || importing ? 'none' : 'copy'; } });
  document.addEventListener('dragleave', e => { e.preventDefault(); if (--dragDepth <= 0) { dragDepth = 0; $('drop').hidden = true; } });
  document.addEventListener('drop', e => { if (Array.from(e.dataTransfer?.types || []).includes('Files')) { e.preventDefault(); dragDepth = 0; $('drop').hidden = true; addFiles(Array.from(e.dataTransfer.files)); } });
  window.addEventListener('blur', () => { dragDepth = 0; $('drop').hidden = true; });
  function scheduleDraft() {
    clearTimeout(draftTimer); if (!initialized || conversationPending) return;
    const snapshot=files.slice(),conversationId=view.conversationId,sceneId=creationState?.sceneId,versionId=creationState?.selectedVersion||'',text=$('input').value;
    const changed=snapshot.length!==savedDraftFiles.length || snapshot.some((file,i)=>file!==savedDraftFiles[i]);
    draftTimer = setTimeout(() => run(async () => {
      await request('chat-draft', {text,conversationId,sceneId,versionId,...(changed?{images:snapshot}:{})});
      if(conversationId===view.conversationId && sceneId===creationState?.sceneId && versionId===(creationState?.selectedVersion||'') && changed)savedDraftFiles=snapshot;
    }), 450);
  }
  $('input').oninput = () => { controls(); scheduleDraft(); };
  $('send').onclick = () => sendMessage();
  async function sendMessage(explicitGenerate=false,originalDraft=null) {
    if (creationActionPending || view.busy || sending || importing || conversationPending || preferencesPending || skillPending || !$('input').value.trim()) return;
    const clickedMs=Date.now(),text=originalDraft===null?$('input').value:originalDraft, originalFiles=files.slice(),model=$('model').value,effort=selectedEffort,skillPath=view.selectedSkill||'';
    const identity={id:crypto.randomUUID(),conversation:view.conversationId,scene:creationState?.sceneId};submittedRequest=identity;acceptedRequest=false;
    sending=true;clearTimeout(draftTimer);controls();
    const images=draftReferences().filter(file=>file.source!=='canvas').map(file=>({name:file.name,dataUrl:file.dataUrl,mentionId:file.mentionId,source:'upload'}));
    $('input').value='';files=[];attachments();
    try{notice();await request('chat-send',{requestId:identity.id,clickedMs,text,explicitGenerate,images,model,effort,skillPath,conversationId:identity.conversation,sceneId:identity.scene});}
    catch(error){
      if(!identity.accepted && identity.conversation===view.conversationId && identity.scene===creationState?.sceneId && !$('input').value && !files.length){$('input').value=text;files=originalFiles;attachments();scheduleDraft();}
      notice(error.message);
    }finally{if(submittedRequest===identity){sending=false;submittedRequest=null;controls();}}
  }
  $('input').onkeydown = e => { if (e.defaultPrevented) return; if (e.repeat && e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); return; } if (e.key === 'Enter' && !e.shiftKey && !e.isComposing && e.keyCode !== 229) { e.preventDefault(); if (!$('send').disabled) $('send').click(); } };
  $('stop').onclick = () => run(() => request('chat-stop'));
  let menuConversation=null, navigationBusy=false, undoConversation='', viewingRemoved=false;
  let deletingConversation=null;
  function openDelete(conversation){
    if(view.busy||sending||conversationPending||navigationBusy)return;
    deletingConversation=conversation;$('conversation-delete-description').textContent='“'+(conversation.title||'新对话')+'”';
    $('conversation-delete-dialog').hidden=false;$('chat-layout').inert=true;$('conversation-delete-cancel').focus();
  }
  function closeDelete(){if(navigationBusy)return;$('conversation-delete-dialog').hidden=true;$('chat-layout').inert=false;const target=[...$('conversation-list').querySelectorAll('.conversation-delete')].find(b=>b.dataset.conversationId===deletingConversation?.id);(target||$('history-trash')).focus({preventScroll:true});deletingConversation=null;}
  $('conversation-delete-cancel').onclick=closeDelete;
  $('conversation-delete-form').onsubmit=async event=>{event.preventDefault();if(!deletingConversation||navigationBusy)return;const id=deletingConversation.id;const confirm=$('conversation-delete-confirm');confirm.disabled=true;$('conversation-delete-cancel').disabled=true;try{if(await navigationCommand('chat-delete',{conversationId:id}))closeDelete();}finally{confirm.disabled=false;$('conversation-delete-cancel').disabled=false;}};
  function closeConversationMenu(){ $('conversation-menu').hidden=true; }
  function focusConversation(id){const row=[...$('conversation-list').querySelectorAll('.conversation-item')].find(b=>b.dataset.conversationId===id);(row||$('new')).focus({preventScroll:true});}
  function openConversationMenu(conversation,button){
    if(view.busy||sending||conversationPending||navigationBusy)return;
    menuConversation=conversation;const menu=$('conversation-menu');menu.hidden=false;
    const rect=button.getBoundingClientRect();menu.style.left=Math.max(8,Math.min(rect.right-190,innerWidth-202))+'px';menu.style.top=Math.max(8,Math.min(rect.bottom+5,innerHeight-menu.offsetHeight-10))+'px';
    $('conversation-rename').focus({preventScroll:true});
  }
  async function navigationCommand(command,data){
    if(navigationBusy||conversationPending||view.busy||sending||importing)return false;
    navigationBusy=true;conversationPending=true;clearTimeout(draftTimer);controls();notice();
    try{const state=await request(command,{...data,text:$('input').value,images:files.map(file=>({...file}))});if(state?.messages)render(state);return true;}
    catch(error){notice(error.message);return false;}
    finally{navigationBusy=false;conversationPending=false;controls();}
  }
  $('conversation-rename').onclick=()=>{closeConversationMenu();$('conversation-name').value=menuConversation.title||'新对话';$('conversation-dialog').hidden=false;$('chat-layout').inert=true;$('conversation-name').focus();$('conversation-name').select();};
  function closeRename(){ $('conversation-dialog').hidden=true;$('chat-layout').inert=false;focusConversation(menuConversation?.id); }
  $('conversation-rename-cancel').onclick=closeRename;
  $('conversation-rename-form').onsubmit=async event=>{event.preventDefault();const title=$('conversation-name').value.trim();if(!title){$('conversation-name').focus();return;}const id=menuConversation.id;$('conversation-rename-save').disabled=true;try{if(await navigationCommand('chat-rename',{conversationId:id,title})){closeRename();}}finally{$('conversation-rename-save').disabled=false;}};
  $('conversation-remove').onclick=async()=>{const id=menuConversation.id;closeConversationMenu();if(await navigationCommand('chat-remove',{conversationId:id})){undoConversation=id;$('conversation-undo').hidden=false;focusConversation(view.conversationId);}};
  $('conversation-undo-button').onclick=async()=>{if(await navigationCommand('chat-restore',{conversationId:undoConversation})){$('conversation-undo').hidden=true;focusConversation(undoConversation);}};
  $('conversation-undo-close').onclick=()=>{$('conversation-undo').hidden=true;};
  document.addEventListener('pointerdown',event=>{if(!$('conversation-menu').contains(event.target)&&!event.target.closest('.conversation-more'))closeConversationMenu();});
  $('conversation-list').addEventListener('scroll',closeConversationMenu,{passive:true});
  $('conversation-menu').addEventListener('keydown',event=>{const items=[...$('conversation-menu').querySelectorAll('button')];let index=items.indexOf(document.activeElement);if(event.key==='ArrowDown')index=(index+1)%items.length;else if(event.key==='ArrowUp')index=(index+items.length-1)%items.length;else if(event.key==='Home')index=0;else if(event.key==='End')index=items.length-1;else return;event.preventDefault();items[index].focus();});
  document.addEventListener('keydown',event=>{
    if (event.defaultPrevented || event.isComposing || event.keyCode === 229) return;
    if (event.key === 'Escape') {
      if (event.repeat) return;
      if (!$('conversation-delete-dialog').hidden) closeDelete();
      else if (!$('conversation-dialog').hidden) closeRename();
      else if (!$('conversation-menu').hidden) { const id = menuConversation?.id; closeConversationMenu(); focusConversation(id); }
      else if (!$('effort-panel').hidden) { closeEffort(); $('effort-toggle').focus(); }
      else if (!$('skills-panel').hidden) { closeSkills(); $('skill-toggle').focus(); }
      else if (sidebarOpen) { setSidebar(false); $('sidebar-toggle').focus(); }
      else return;
      event.preventDefault(); return;
    }
    if((event.ctrlKey||event.metaKey)&&event.key.toLowerCase()==='k'){event.preventDefault();setSidebar(true);$('history-search').focus();}
    if(event.key==='Tab'&&!$('conversation-dialog').hidden){const first=$('conversation-name'),last=$('conversation-rename-save');if(event.shiftKey&&document.activeElement===first){event.preventDefault();last.focus();}else if(!event.shiftKey&&document.activeElement===last){event.preventDefault();first.focus();}}
    if(event.key==='Tab'&&!$('conversation-delete-dialog').hidden){const first=$('conversation-delete-cancel'),last=$('conversation-delete-confirm');if(event.shiftKey&&document.activeElement===first){event.preventDefault();last.focus();}else if(!event.shiftKey&&document.activeElement===last){event.preventDefault();first.focus();}}
  });
  function renderConversations() {
    const list = $('conversation-list'), query = $('history-search').value.trim().toLocaleLowerCase(), scroll = list.scrollTop;
    const conversations = (viewingRemoved ? view.removedConversations : view.conversations) || [], today = new Date(); today.setHours(0,0,0,0);
    const groups = new Map(); list.replaceChildren();
    for (const conversation of conversations) {
      if (query && ![conversation.title,conversation.preview].join(' ').toLocaleLowerCase().includes(query)) continue;
      const time = new Date(conversation.updatedAt), days = Math.floor((today-time)/86400000), group = viewingRemoved ? '最近删除 · 原记录与图片保留' : query ? '搜索结果' : Number.isNaN(time.getTime()) ? '对话' : time >= today ? '今天' : days < 1 ? '昨天' : days < 7 ? '最近 7 天' : '更早';
      if (!groups.has(group)) { const section=document.createElement('section'), heading=document.createElement('h2');section.className='conversation-group';heading.textContent=group;section.append(heading);list.append(section);groups.set(group,section); }
      const row = document.createElement('div'); row.className='conversation-row'; row.dataset.active=String(conversation.id===view.conversationId);
      const button = document.createElement('button'); button.type='button'; button.className = 'conversation-item'; button.dataset.conversationId = conversation.id;
      button.setAttribute('aria-current', String(conversation.id === view.conversationId)); button.title = conversation.title || '新对话';
      const title = document.createElement('span'); title.className = 'conversation-title'; title.textContent = conversation.title || '新对话';
      const preview = document.createElement('span'); preview.className='conversation-preview'; preview.textContent=conversation.creationProgress ? `第 ${conversation.creationProgress.number} 张 · ${conversation.creationProgress.versions} 个版本` : (conversation.preview || '尚未开始');
      button.append(title, preview); button.onclick = () => {if(!viewingRemoved)changeConversation('chat-switch', conversation.id);};
      const more=document.createElement('button');more.type='button';more.className='conversation-more';more.textContent='···';more.title='管理对话';more.setAttribute('aria-label','管理对话：'+(conversation.title||'新对话'));more.setAttribute('aria-haspopup','menu');more.onclick=()=>openConversationMenu(conversation,more);
      row.append(button,more);groups.get(group).append(row);
      if(viewingRemoved){more.classList.add('conversation-restore');more.textContent='恢复';more.title='恢复对话';more.setAttribute('aria-label','恢复对话：'+conversation.title);more.removeAttribute('aria-haspopup');button.tabIndex=-1;more.onclick=async()=>{await navigationCommand('chat-restore',{conversationId:conversation.id});};
        const remove=document.createElement('button');remove.type='button';remove.className='conversation-delete';remove.dataset.conversationId=conversation.id;remove.textContent='删除';remove.title='永久删除本地对话';remove.setAttribute('aria-label','永久删除：'+conversation.title);remove.onclick=()=>openDelete(conversation);row.append(remove);row.classList.add('removed-conversation');}
    }
    if (!list.querySelector('.conversation-item')) { const empty = document.createElement('div'); empty.className = 'history-empty'; const heading=document.createElement('strong');heading.textContent=query?'没有找到对话':viewingRemoved?'没有删除的对话':'从一个想法开始';const hint=document.createElement('span');hint.textContent=query?'试试其它关键词':viewingRemoved?'移除的对话可以在这里恢复':'新建对话，聊聊你想修改的画面';empty.append(heading,hint);list.append(empty); }
    list.scrollTop=scroll;
    $('history-total').textContent=(view.conversations||[]).length+' 条记录';
    $('trash-count').textContent=(view.removedConversations||[]).length||'';
    $('navigation-error').hidden=!view.navigationError;$('navigation-error').textContent=view.navigationError||'';
    $('active-conversation-title').textContent=(view.conversations||[]).find(c=>c.id===view.conversationId)?.title || '新对话';
    controls();
  }
  async function changeConversation(command, conversationId) {
    if (creationActionPending || sending || importing || conversationPending || preferencesPending || skillPending || view.connecting) return;
    if (command === 'chat-switch' && conversationId === view.conversationId) { setSidebar(false); $('input').focus(); return; }
    conversationPending = true; clearTimeout(draftTimer); controls(); notice();
    try {
      const state = await request(command, { conversationId, text: $('input').value, images: files.map(file => ({ ...file })) });
      if (state && Array.isArray(state.messages)) render(state);
      else { $('input').value = ''; files = []; attachments(); }
      setSidebar(false); $('input').focus();
    } catch (error) { notice(error.message); }
    finally { conversationPending = false; controls(); }
  }
  $('new').onclick = () => {viewingRemoved=false;$('history-trash').setAttribute('aria-pressed','false');renderConversations();return changeConversation('chat-new');};
  $('history-trash').onclick=()=>{viewingRemoved=!viewingRemoved;$('history-trash').setAttribute('aria-pressed',String(viewingRemoved));$('history-search').value='';renderConversations();};
  $('new-inline').onclick = $('new').onclick;
  $('sidebar-close').onclick = () => {setSidebar(false);$('sidebar-toggle').focus();};
  $('sidebar-toggle').onclick = () => {setSidebar(!sidebarOpen);if(sidebarOpen)$('history-search').focus();};
  $('sidebar-scrim').onclick = () => {setSidebar(false);$('sidebar-toggle').focus();};
  $('history-search').oninput = renderConversations;
  window.addEventListener('resize', () => setSidebar(sidebarOpen));
  $('connection-toggle').onclick = () => { const open = $('connection').hidden; $('connection').hidden = !open; $('connection-toggle').setAttribute('aria-expanded', String(open)); };
  $('reconnect').onclick = () => run(() => request('chat-reconnect'));
  $('choose-path').onclick = () => window.aiFillPathDialog({
    title: 'Codex 程序路径', label: 'codex.exe', action: '采用',
    value: view.executable, placeholder: '选择本机的 codex.exe', required: true,
    browse: () => request('chat-browse-path'),
    apply: path => request('chat-path', {path})
  });
  $('designflow-toggle').onclick = () => run(async () => {const state=await request('designflow-toggle');$('designflow-toggle').setAttribute('aria-expanded',String(!!state.visible));});
  $('pin').onclick = () => run(async () => { const pinned = await request('chat-pin', { pinned: $('pin').getAttribute('aria-pressed') !== 'true' }); $('pin').setAttribute('aria-pressed', String(pinned)); });
  $('model').onchange = () => { showEffort(currentModel().defaultReasoningEffort); run(saveOptions); };
  $('skill-toggle').onclick = () => { const open = $('skills-panel').hidden; closeEffort(); $('skills-panel').hidden = !open; $('skill-toggle').setAttribute('aria-expanded', String(open)); if (open) { if (window.innerWidth < 850) setSidebar(false); managingSkills = false; renderSkills(); $('skills-search').focus(); } };
  $('skills-manage').onclick = () => { managingSkills = !managingSkills; $('skills-search').value = ''; renderSkills(); $('skills-search').focus(); };
  $('skills-add-all').onclick = () => run(() => setSkillVisibility('', true, true));
  $('skills-remove-all').onclick = () => run(() => setSkillVisibility('', false, true));
  $('skills-search').oninput = renderSkills;
  $('skill-clear').onclick = () => run(() => selectSkill(''));
  $('skills-refresh').onclick = () => run(() => request('chat-skills-refresh'));
  $('effort-toggle').onclick = () => { const open = $('effort-panel').hidden; closeSkills(); $('effort-panel').hidden = !open; $('effort-toggle').setAttribute('aria-expanded', String(open)); if (open) { if (window.innerWidth < 850) setSidebar(false); const selected=$('effort-ticks').querySelector('button.selected'); (selected && !selected.disabled ? selected : $('model')).focus(); } };
  $('effort').oninput = () => showEffort(efforts[Number($('effort').value)]?.reasoningEffort);
  $('effort-ticks').onkeydown = event => {
    const options=[...$('effort-ticks').querySelectorAll('button:not(:disabled)')]; if(!options.length)return;
    const current=Math.max(0,options.indexOf(document.activeElement)); let next=current;
    if(event.key==='ArrowRight'||event.key==='ArrowDown')next=Math.min(options.length-1,current+1);
    else if(event.key==='ArrowLeft'||event.key==='ArrowUp')next=Math.max(0,current-1);
    else if(event.key==='Home')next=0; else if(event.key==='End')next=options.length-1;
    else if(event.key==='Enter'||event.key===' '){event.preventDefault();document.activeElement?.click();return;} else return;
    event.preventDefault();options[next].focus();
  };
  $('effort').onchange = () => run(saveOptions);
  $('effort-reset').onclick = () => { showEffort(currentModel().defaultReasoningEffort); run(saveOptions); };
  document.addEventListener('pointerdown', e => { if (!$('effort-panel').contains(e.target) && !$('effort-toggle').contains(e.target)) closeEffort(); if (!$('skills-panel').contains(e.target) && !$('skill-toggle').contains(e.target)) closeSkills(); });
  $('messages').addEventListener('click', e => { const link = e.target.closest('a[href]'); if (link) { e.preventDefault(); run(() => request('chat-link', { url: link.href })); } });
  window.aiFillUpdateSnapshot = () => ({
    text: $('input').value,
    images: files.map(file => ({ ...file })),
    busy: !initialized || !!view.busy || sending || importing || preferencesPending ||
      !!view.connecting || skillPending || generationPending || generationBusy || copyingCanvas || conversationPending
  });
  run(async () => render(await request('chat-init'))); controls();
})();
