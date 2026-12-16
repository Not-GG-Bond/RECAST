'use strict';
const assert = require('assert'), fs = require('fs'), vm = require('vm'), path = require('path');
const models = [
  { id: 'gemini-3.1-flash-image-preview', label: 'Banana 2', protocol: 'gemini' },
  { id: 'gpt-image-2.5-sunburst', label: 'Image 2.5', protocol: 'openai' },
  { id: 'gemini-nano-banana-2.1', label: 'Banana 2.1', protocol: 'gemini' },
  { id: 'gemini-3-pro-image-preview', label: 'Banana pro', protocol: 'gemini' },
  { id: 'seedream-5-pro', label: '即梦', protocol: 'openai' }
];
const elements = {}, sent = [], documentListeners = {}, timerDurations = []; let listener, rejectSelection = false, rejectVariant = false, rejectPreset = false, chosenDirectory = 'D:\\AI Fill 结果', generationReply = null;
let gallery = { batchId: 'batch-new', batches: [{ id: 'batch-new', label: 'new · 4 images' }, { id: 'batch-old', label: 'old · 2 images' }], items: [1,2,3,4].map(number => ({ id: `result-${number}`, number, thumbnail: 'data:image/png;base64,test', pending: false, selected: number === 1 })) };
const makeElement = () => ({
  after(node){elements[node.id]=node;}, showModal(){this.open=true;}, remove(){this.open=false;}, value: '', checked: false, hidden: false, disabled: false, options: [], dataset: {}, style: {},
  children: [], classList: { toggle() {},contains(){return false;} }, replaceChildren() { this.options = []; this.children = []; }, add(option) { this.options.push(option); }, focus() {}, click() { this.clicked = true; },
  setAttribute(name, value) { this[name] = value; }, removeAttribute(name) { delete this[name]; }, addEventListener(type, callback) { ((this.listeners ||= {})[type] ||= []).push(callback); }, dispatchEvent(event) { for (const callback of this.listeners?.[event.type] || []) callback(event); return true; }, append(...nodes) { this.children.push(...nodes); for(const node of nodes)if(node.tag==='optgroup')this.options.push(...node.children); }, appendChild(node) { this.children.push(node); },
  querySelector(name) { return this.parts?.[name] || ((this.parts ||= {})[name] = makeElement()); },
  setSelectionRange(start, end) { this.selectionStart = start; this.selectionEnd = end; },
  querySelectorAll() { return this.children.flatMap(card => card.children.filter(child => ['button','select','textarea'].includes(child.tag))); }
});
const element = id => elements[id] || (elements[id] = makeElement());
let saved = { baseUrl: 'https://api.juaihub.cn/v1', imageModel: models[2].id, imageProtocol: 'gemini', remember: true, generationPath: '/custom-generations', extra: '{"quality":"high"}', geminiExtra: '{"generationConfig":{"temperature":0.4}}' };
let startupEnabled = true, rejectStartup = false;
const chrome = { webview: {
  addEventListener(type, callback) { listener = callback; },
  postMessage(message) {
    sent.push(message); let value = true, error;
    if (message.command === 'init') value = { settings: saved, autostartEnabled: startupEnabled, defaultOutputDirectory: 'C:\\fixture\\outputs', apiKey: 'local-mock-key', models };
    if (message.command === 'startup-setting') {
      if (rejectStartup) error = 'mock startup preference is locked';
      else { startupEnabled = message.data.enabled; value = startupEnabled; }
    }
    if (message.command === 'choose-output-directory') value = chosenDirectory;
    if (message.command === 'select-model') {
      if (rejectSelection) error = 'mock selection failed';
      else { const model = models.find(item => item.id === message.data.model); saved = { ...saved, imageModel: model.id, imageProtocol: model.protocol }; value = saved; }
    }
    if (message.command === 'settings') saved = message.data.settings;
    if(message.command === 'channel-count'){saved={...saved,[message.data.channel==='flowith'?'flowithCount':'apiCount']:message.data.count};value=saved;}
    if (message.command === 'select-resolution') { saved = { ...saved, resolution: message.data.resolution }; value = saved; }
    if (message.command === 'select-color-preset') { if (rejectPreset) error = 'mock preset selection failed'; else { saved = { ...saved, colorPreset: message.data.colorPreset }; value = saved; } }
    if (message.command === 'pin') value = { pinned: message.data.pinned };
    if (message.command === 'variants') value = gallery;
    if (message.command === 'select-variant') {
      if (rejectVariant) error = 'original document is not active';
      else { gallery = { ...gallery, items: gallery.items.map(item => ({ ...item, selected: item.id === message.data.resultId })) }; value = gallery; }
    }
    if (message.command === 'generate' && generationReply) { generationReply(message); return; }
    queueMicrotask(() => listener({ data: JSON.parse(JSON.stringify({ id: message.id, ok: !error, value, error })) }));
  }
} };
const context = { crypto:require('node:crypto'),window: { addEventListener() {}, chrome, innerWidth: 820, innerHeight: 100 }, chrome, getComputedStyle:()=>({getPropertyValue:()=>''}),document: {body:makeElement(), querySelector:()=>null,getElementById: element, dispatchEvent(event) { documentListeners[event.type]?.(event); return true; }, addEventListener(type, callback) { documentListeners[type] = callback; }, createElement(tag) { return { ...makeElement(), tag }; } }, Option: function(text, value) { this.text = text; this.value = value; }, Event: function(type) { this.type = type; }, setTimeout(callback, ms) { timerDurations.push(ms); return setTimeout(callback, ms); }, clearTimeout, queueMicrotask,
  prepareReference: async file => { if (file.invalid) throw new Error('invalid reference'); if (file.wait) await file.wait; return { name: file.name, dataUrl: `data:image/png;base64,${file.name}`, role: 'auto', note: '', bytes: 128, width: 96, height: 64 }; } };
context.window.recastFlushDraft=()=>chrome.webview.postMessage({command:'ui-taskbar',data:context.window.aiFillUpdateSnapshot()});
context.window.aiFillPathDialog=async ({browse,apply,value})=>{const directory=await browse(value);if(directory)apply(directory);};
const documentDirtyDialog=()=>context.document.body.children.at(-1);
vm.createContext(context);
vm.runInContext(fs.readFileSync(path.join(__dirname, '../web/window-drag.js'), 'utf8'), context);
vm.runInContext(fs.readFileSync(path.join(__dirname, '../web/image-normalizer.js'), 'utf8'), context);
vm.runInContext(fs.readFileSync(path.join(__dirname, '../web/reference-mentions.js'), 'utf8'), context);
vm.runInContext(fs.readFileSync(path.join(__dirname, '../web/reference-prompt.js'), 'utf8'), context);
vm.runInContext(fs.readFileSync(path.join(__dirname, '../web/app.js'), 'utf8'), context);
const tick = () => new Promise(resolve => setImmediate(resolve));
(async () => {
  documentListeners['taskbar-draft-restored']();
  await tick(); assert.equal(element('model').value, models[2].id); assert.equal(element('model').options.length, 6);
  assert.equal(element('autostart').checked, true);
  const beforeStartupCalls = sent.filter(item => item.command === 'generate').length;
  element('autostart').checked = false; await element('autostart').onchange();
  assert.equal(startupEnabled, false); assert.equal(element('autostart').checked, false); assert.equal(element('autostart').disabled, false);
  rejectStartup = true; element('autostart').checked = true; await element('autostart').onchange();
  assert.equal(startupEnabled, false); assert.equal(element('autostart').checked, false); assert.equal(element('autostart').disabled, false);
  assert.equal(element('autostart-status').textContent, 'mock startup preference is locked');
  rejectStartup = false; element('autostart').checked = true; await element('autostart').onchange();
  assert.equal(startupEnabled, true); assert.equal(element('autostart').checked, true);
  assert.equal(sent.filter(item => item.command === 'generate').length, beforeStartupCalls);
  console.log('PASS: automatic startup switch saves immediately, rolls back on failure, and never generates an image');
  assert.equal(element('color-preset').value, 'none');
  const beforePresetCalls = sent.filter(item => item.command === 'generate').length;
  element('color-preset').value = 'user-color-20261027-v1'; await element('color-preset').onchange(); assert.equal(saved.colorPreset, 'user-color-20261027-v1');
  element('model').value = models[4].id; await element('model').onchange(); assert.equal(saved.colorPreset, 'user-color-20261027-v1');
  rejectPreset = true; element('color-preset').value = 'none'; await element('color-preset').onchange(); assert.equal(element('color-preset').value, 'user-color-20261027-v1'); rejectPreset = false;
  listener({ data: { status: 'generating', busy: true } }); assert.equal(element('color-preset').disabled, true);
  const presetCalls = sent.filter(item => item.command === 'select-color-preset').length; element('color-preset').value = 'none'; await element('color-preset').onchange(); assert.equal(sent.filter(item => item.command === 'select-color-preset').length, presetCalls);
  listener({ data: { status: 'done', busy: false } }); element('color-preset').value = 'none'; await element('color-preset').onchange(); assert.equal(saved.colorPreset, 'none');
  assert.equal(sent.filter(item => item.command === 'generate').length, beforePresetCalls);
  element('model').value = models[2].id; await element('model').onchange();
  console.log('PASS: explicit color preset defaults off, persists across model changes, rolls back on failure, locks while generating and never submits a generation');
  const markup = fs.readFileSync(path.join(__dirname, '../web/index.html'), 'utf8');
  assert(!markup.includes('id="variants-open"')); assert(!markup.includes('id="variants-panel"'));
  assert(!Object.hasOwn(elements, 'variant-list'));
  assert(!sent.some(item => item.command === 'variants'));
  const beforeGalleryMessage = sent.length;
  listener({ data: { variants: gallery, openVariants: true } }); await tick();
  assert.equal(sent.length, beforeGalleryMessage); assert(!Object.hasOwn(elements, 'variants-panel'));
  element('references-panel').hidden = true;
  element('references-open').onclick(); await tick(); assert.equal(element('reference-files').clicked, true);
  assert.equal(element('references-panel').hidden, true);
  console.log('PASS: taskbar has no variation controls; stale gallery messages cannot add thumbnails or expand the bar; reference controls work');
  element('grip').onpointerdown({ button: 0, clientX: 23, clientY: 31, preventDefault() {} }); await tick();
  assert.deepEqual(JSON.parse(JSON.stringify(sent.findLast(item => item.command === 'drag').data)), { x: 23, y: 31, width: 820, height: 100 });
  await element('pin').onclick(); assert.equal(element('grip').disabled, true); assert.equal(element('pin')['aria-pressed'], 'true');
  const beforePinnedDrag = sent.length; element('grip').onpointerdown({ button: 0, clientX: 23, clientY: 31, preventDefault() {} }); assert.equal(sent.length, beforePinnedDrag);
  await element('pin').onclick(); assert.equal(element('grip').disabled, false);
  console.log('PASS: drag retains the actual pointer-down position across the async bridge; pin blocks drag and unlock restores it');
  element('model').value = models[1].id; await element('model').onchange();
  assert.equal(saved.imageProtocol, 'openai'); assert.equal(saved.remember, true); assert.equal(saved.extra, '{"quality":"high"}');
  element('settings-open').onclick(); await tick();
  assert.equal(element('imageModel').value, models[1].id); assert.equal(element('openai-options').hidden, false); assert.equal(element('gemini-options').hidden, true);
  element('modelPreset').value = models[0].id; element('modelPreset').onchange();
  assert.equal(element('imageProtocol').value, 'gemini'); assert.equal(element('gemini-options').hidden, false);
  await element('settings-form').onsubmit({ preventDefault() {} }); await tick();
  assert.equal(saved.imageModel, models[0].id); assert.equal(saved.generationPath, '/custom-generations'); assert.equal(saved.extra, '{"quality":"high"}');
  assert.equal(saved.geminiExtra, '{"generationConfig":{"temperature":0.4}}'); assert.equal(sent.findLast(item => item.command === 'settings').data.apiKey, 'local-mock-key');
  element('settings-open').onclick();
  assert.equal(element('outputDirectory').placeholder, 'C:\\fixture\\outputs');
  await element('output-directory-choose').onclick();
  assert.equal(element('outputDirectory').value, chosenDirectory); assert.equal(saved.outputDirectory, '');
  chosenDirectory = null; await element('output-directory-choose').onclick();
  assert.equal(element('outputDirectory').value, 'D:\\AI Fill 结果'); assert.equal(element('output-directory-choose').disabled, false);
  await element('settings-form').onsubmit({ preventDefault() {} });
  assert.equal(saved.outputDirectory, 'D:\\AI Fill 结果');
  element('settings-open').onclick(); assert.equal(element('outputDirectory').value, saved.outputDirectory);
  element('output-directory-default').onclick(); assert.equal(element('outputDirectory').value, '');
  element('settings-close').onclick(); const discard=documentDirtyDialog();discard.returnValue='discard';discard.onclose(); element('settings-open').onclick(); assert.equal(element('outputDirectory').value, 'D:\\AI Fill 结果');
  element('output-directory-default').onclick(); await element('settings-form').onsubmit({ preventDefault() {} });
  assert.equal(saved.outputDirectory, ''); assert.equal(saved.imageModel, models[0].id); assert.equal(sent.findLast(item => item.command === 'settings').data.apiKey, 'local-mock-key');
  console.log('PASS: output directory chooser preserves cancellation, saves/reopens the selection, and resets only after saving without losing model or key');
  element('resolution').value = '4K'; await element('resolution').onchange(); assert.equal(saved.resolution, '4K');
  rejectSelection = true; element('model').value = models[4].id; await element('model').onchange();
  assert.equal(element('model').value, models[0].id); assert.equal(saved.imageModel, models[0].id);
  listener({ data: { status: 'generating', stage: 'generate', elapsedSeconds: 74, busy: true, pending: 0 } }); assert.equal(element('model').disabled, true);
  assert.equal(element('progress-label').textContent, '② 生成中'); assert.equal(element('elapsed').textContent, '1:14'); assert.equal(element('progress').hidden, false); assert.equal(element('mode').disabled, true);
  listener({ data: { status: 'confirm crop to continue', stage: 'canvas', elapsedSeconds: 8, busy: true, pending: 0 } });
  assert.equal(element('progress-label').textContent, '① 准备画布'); assert.equal(element('cancel').hidden, false); assert.equal(element('generate').hidden, true); assert.equal(element('status').textContent, 'confirm crop to continue');
  listener({ data: { status: 'complete', stage: 'complete', elapsedSeconds: 82, busy: false, pending: 0 } });
  assert.equal(element('progress-label').textContent, '✓ 已载入'); assert.equal(element('progress').hidden, true);
  listener({ data: { status: 'complete', stage: 'complete', busy: false, resolutionInfo: 'Returned 4096x3072' } });
  assert.equal(element('resolution-info').textContent, 'Returned 4096x3072');
  listener({ data: { status: 'waiting API', stage: 'generate', busy: true, progressId: 'task1', progressTotal: 10, progressDone: 2, progressPercent: 20 } });
  assert.equal(element('progress').querySelector('span').style.width, '20%');
  listener({ data: { status: 'still waiting', stage: 'generate', busy: true, elapsedSeconds: 900, progressId: 'task1', progressTotal: 10, progressDone: 2, progressPercent: 20 } });
  assert.equal(element('progress').querySelector('span').style.width, '20%');
  listener({ data: { status: 'all loaded', stage: 'complete', busy: false, progressId: 'task1', progressTotal: 10, progressDone: 10, progressPercent: 100 } });
  assert.equal(element('progress').querySelector('span').style.width, '100%'); assert.equal(element('progress')['aria-valuenow'], '100'); assert.equal(element('progress').hidden, false);
  console.log('PASS: progress uses completed milestones, stays steady during API waits, and displays full completion');
  assert(markup.includes('<option value="auto">自动识别</option><option value="fill">'));
  element('mode').value = 'auto'; element('mode').onchange(); element('prompt').value = '';
  await element('generate').onclick();
  assert.equal(sent.findLast(item => item.command === 'generate').data.mode, 'auto');
  assert.equal(sent.findLast(item => item.command === 'generate').data.prompt, '');
  const beforeEmptyFill = sent.filter(item => item.command === 'generate').length;
  const skillSettings=JSON.stringify(saved);element('workflow').value='stainless';element('prompt').value='重新打光，保留背景';element('count').value='1';element('mode').value='expand';
  await element('generate').onclick();
  const skillCall=sent.findLast(item=>item.command==='generate');assert.equal(skillCall.data.workflow,'stainless');assert.equal(skillCall.data.count,4);assert.equal(skillCall.data.mode,'material');assert.equal(skillCall.data.prompt,'重新打光，保留背景');assert.equal(JSON.stringify(saved),skillSettings);assert.equal(element('count').value,'1');
  element('workflow').value='';element('prompt').value='';
  console.log('PASS: stainless workflow sends the supplement and fixed four directions without overwriting the ordinary model/count/settings');
  element('mode').value = 'fill'; element('mode').onchange(); await element('generate').onclick();
  assert.equal(sent.filter(item => item.command === 'generate').length, beforeEmptyFill + 2);
  assert.equal(sent.findLast(item => item.command === 'generate').data.prompt, '');
  console.log('PASS: blank prompt generates natural fill in automatic, selection, and expansion modes');
  element('mode').value = 'expand'; element('mode').onchange(); element('prompt').value = '';
  await element('generate').onclick();
  assert.equal(sent.findLast(item => item.command === 'generate').data.mode, 'expand');
  assert.equal(sent.findLast(item => item.command === 'generate').data.prompt, '');
  assert.equal(sent.findLast(item => item.command === 'generate').data.count, 1);
  assert.equal(sent.findLast(item => item.command === 'generate').data.references.length, 0);
  element('prompt').value = '保留 @当前画面 的构图'; await element('generate').onclick();
  assert.equal(sent.findLast(item => item.command === 'generate').data.prompt, '保留 @当前画面 的构图');
  assert.equal(sent.findLast(item => item.command === 'generate').data.references.length, 0);
  console.log('PASS: current Photoshop image mention submits independently without creating an uploaded attachment');
  element('references-open').onclick(); await tick();
  assert.equal(element('reference-files').clicked, true);
  assert.equal(element('references-panel').hidden, true);
  element('reference-files').files = [{ name: 'product-a' }, { name: 'style-b' }];
  await element('reference-files').onchange();
  assert.equal(element('reference-list').children.length, 2); assert.equal(element('references-open').textContent, '参考图 (2)');
  let cards = element('reference-list').children;
  assert.equal(element('references-panel').hidden, false);
  assert.equal(sent.findLast(item => item.command === 'expand').data.referencesOpen, true);
  assert(cards.every(card => !card.children.some(child => ['select','textarea'].includes(child.tag))));
  element('count').value = '4';
  const generating = element('generate').onclick();
  assert.equal(element('count').disabled, true); assert.equal(cards[0].children[2].disabled, true);
  cards[0].children[2].onclick(); assert.equal(element('reference-list').children.length, 2);
  await generating;
  let batch = sent.findLast(item => item.command === 'generate').data;
  assert.equal(batch.count, 4); assert.equal(batch.references.length, 2);
  assert.equal(batch.references[0].dataUrl, 'data:image/png;base64,product-a'); assert.equal(batch.references[0].note, ''); assert.equal(batch.references[1].role, 'auto');
  listener({ data: { status: 'batch', stage: 'generate', batchCurrent: 2, batchTotal: 4, busy: true, pending: 1 } });
  assert.equal(element('progress-label').textContent, '② 生成 2/4 · 已载入 0'); assert.equal(element('reference-files').disabled, true);
  listener({ data: { status: 'done', stage: 'complete', busy: false, pending: 0 } });
  cards[0].children[2].onclick(); assert.equal(element('reference-list').children.length, 1);
  assert.equal(batch.references.length, 2); assert.equal(batch.references[0].name, 'product-a');
  element('count').value = '2'; await element('generate').onclick();
  batch = sent.findLast(item => item.command === 'generate').data; assert.equal(batch.count, 2); assert.equal(batch.references.length, 1); assert.equal(batch.references[0].name, 'style-b');
  element('count').value = '3'; await element('generate').onclick();
  assert.equal(sent.findLast(item => item.command === 'generate').data.count, 3);
  assert.equal(sent.findLast(item => item.command === 'generate').data.references[0].name, 'style-b');
  element('reference-files').files = [{ name: '1' }, { name: '2' }, { name: '3' }, { name: '4' }]; await element('reference-files').onchange();
  assert.equal(element('reference-list').children.length, 5);
  for (let i = 0; i < 4; i++) element('reference-list').children.at(-1).children[2].onclick();
  assert.equal(element('reference-list').children.length, 1);
  element('references-open').onclick(); await tick(); assert.equal(element('references-panel').hidden, true);
  const drag = (files = [], types = ['Files']) => ({ dataTransfer: { files, types, dropEffect: '' }, prevented: false, stopped: false, preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } });
  const textDrag = drag([], ['text/plain']); documentListeners.dragover(textDrag); assert.equal(textDrag.prevented, false);
  const enter = drag(); documentListeners.dragenter(enter); documentListeners.dragenter(drag()); assert.equal(enter.prevented, true); assert.equal(element('reference-drop').hidden, false);
  documentListeners.dragleave({}); assert.equal(element('reference-drop').hidden, false);
  documentListeners.dragleave({}); assert.equal(element('reference-drop').hidden, true);
  const over = drag(); documentListeners.dragover(over); assert.equal(over.dataTransfer.dropEffect, 'copy'); assert.equal(element('reference-drop').hidden, false);
  element('prompt').value = 'keep this prompt';
  const drop = drag([{ name: 'dropped-a' }, { name: 'dropped-b' }]); await documentListeners.drop(drop);
  assert.equal(drop.prevented, true); assert.equal(drop.stopped, true); assert.equal(element('reference-drop').hidden, true);
  assert.equal(element('reference-list').children.length, 3); assert.equal(element('references-panel').hidden, false); assert.equal(element('prompt').value, 'keep this prompt');
  await documentListeners.drop(drag([{ name: 'valid' }, { name: 'invalid', invalid: true }]));
  assert.equal(element('reference-list').children.length, 3);
  // There is room for one file: decode errors must not partially append a file.
  element('reference-list').children[2].children[2].onclick();
  await documentListeners.drop(drag([{ name: 'valid' }, { name: 'invalid', invalid: true }]));
  assert.equal(element('reference-list').children.length, 2); assert.equal(element('status').textContent, 'invalid reference');
  let finishRead; const slowDrop = documentListeners.drop(drag([{ name: 'slow', wait: new Promise(resolve => { finishRead = resolve; }) }]));
  assert.equal(element('generate').disabled, true); await documentListeners.drop(drag([{ name: 'overlap' }]));
  assert.equal(element('reference-list').children.length, 2); finishRead(); await slowDrop; assert.equal(element('reference-list').children.length, 3);
  await documentListeners.drop(drag([{ name: 'fourth' }])); assert.equal(element('reference-list').children.length, 4);
  const fullOver = drag(); documentListeners.dragover(fullOver); assert.equal(fullOver.dataTransfer.dropEffect, 'copy');
  await documentListeners.drop(drag([{ name: 'fifth' }])); assert.equal(element('reference-list').children.length, 5);
  listener({ data: { status: 'generating', busy: true } });
  const busyOver = drag(); documentListeners.dragover(busyOver); assert.equal(busyOver.dataTransfer.dropEffect, 'none');
  await documentListeners.drop(drag([{ name: 'during-generation' }])); assert.equal(element('reference-list').children.length, 5);
  listener({ data: { status: 'done', busy: false } });
  element('count').value = '1'; await element('generate').onclick();
  assert.equal(sent.findLast(item => item.command === 'generate').data.references.length, 5);
  assert.equal(sent.findLast(item => item.command === 'generate').data.references[1].name, 'dropped-a');
  console.log('PASS: file drops import actual reference payloads, preserve prompt, auto-open, handle nested leave, enforce limits, reject invalid/overlapping/busy additions and leave text drags alone');
  console.log('PASS: compact references retain automatic-role payloads, 1/2/3/4 counts, batch progress, busy locks, limits, removal and immutable request snapshot');
  console.log('PASS: model picker, automatic protocol switching, settings/key preservation, failed selection rollback, busy state');
  console.log('PASS: truthful progress stage and elapsed time, completed state, expansion without a typed prompt');
  const beforeChat = sent.filter(item => item.command === 'generate').length;
  element('promptMode').value = 'codex';
  element('count').value = '2';
  listener({ data: { promptFromChat: 'generate from @当前画面 and selected chat text', generateFromChat: 'chat-job-1' } }); await tick();
  const fromChat = sent.findLast(item => item.command === 'generate').data;
  assert.equal(fromChat.prompt, 'generate from @当前画面 and selected chat text'); assert.equal(fromChat.chatRequestId, 'chat-job-1'); assert.equal(fromChat.count, 2);
  assert.equal(fromChat.promptMode, 'direct'); assert.equal(element('promptMode').value, 'codex');
  assert(fromChat.references.length > 0); assert(fromChat.references.every(r => r.mentionId > 0));
  listener({ data: { promptFromChat: 'draft only' } }); await tick();
  assert.equal(sent.filter(item => item.command === 'generate').length, beforeChat + 1);
  const chatReferences = Array.from({ length: 8 }, (_, i) => ({ name: `chat-${i + 1}.png`, dataUrl: `data:image/png;base64,chat-original-${i + 1}`, width: 420, height: 300, bytes: 128, role: 'auto', source: 'upload', mentionId: i + 1 }));
  listener({ data: { promptFromChat: '使用图1，图4和图8', referencesFromChat: chatReferences, generateFromChat: 'chat-with-originals' } }); await tick();
  const transferred = sent.findLast(item => item.command === 'generate').data;
  assert.equal(transferred.chatRequestId, 'chat-with-originals'); assert.equal(transferred.prompt, '使用图1，图4和图8');
  assert.deepEqual(Array.from(transferred.references, r => r.dataUrl), chatReferences.map(r => r.dataUrl));
  assert.equal(element('reference-list').children.length, 8); assert.equal(element('references-panel').hidden, false);
  assert.deepEqual(sent.findLast(item => item.command === 'reference-draft').data.references.map(r => r.name), chatReferences.map(r => r.name));
  console.log('PASS: Direct Generate replaces unrelated taskbar references with all eight original chat images, preserving prompt numbers, order, persistent draft and generation payload');
  listener({ data: { promptFromChat: 'use @参考图99999', generateFromChat: 'chat-job-2' } }); await tick();
  assert.equal(sent.findLast(item => item.command === 'chat-generation-reject').data.chatRequestId, 'chat-job-2');
  assert.equal(sent.filter(item => item.command === 'generate').length, beforeChat + 2);
  listener({ data: { status: 'busy', busy: true, pending: 0 } });
  listener({ data: { promptFromChat: 'cannot duplicate a busy image request', generateFromChat: 'chat-job-3' } }); await tick();
  assert.equal(sent.findLast(item => item.command === 'chat-generation-reject').data.chatRequestId, 'chat-job-3');
  assert.equal(sent.filter(item => item.command === 'generate').length, beforeChat + 2);
  console.log('PASS: chat generation reuses taskbar count/references and correlation ID; draft-only, stale-reference and busy requests never submit extra images');
  listener({ data: { status: 'idle', busy: false, pending: 0 } });
  element('count').value = '1'; element('count').dataset.countExplicit = 'false'; element('prompt').value = '自然扩展';
  let held; generationReply = message => { held = message; };
  const autoGeneration = element('generate').onclick();
  assert.equal(held.data.count, 1); assert.equal(held.data.countExplicit, false); assert.equal(timerDurations.at(-1), 44 * 60 * 1000);
  assert.equal(held.data.promptMode, 'direct'); assert.equal(element('promptMode').disabled, true);
  const beforeDuplicate = sent.filter(item => item.command === 'generate').length;
  await element('generate').onclick(); assert.equal(sent.filter(item => item.command === 'generate').length, beforeDuplicate);
  assert.equal(element('count').dataset.requestedCount, '1');
  listener({ data: { status: 'read source', stage: 'capture', busy: true, progressId: 'auto-four', progressTotal: 26, progressDone: 1, progressPercent: 3 } });
  const beforeResolvedProgress = element('progress').querySelector('span').style.width;
  listener({ data: { effectiveBatchCount: 4 } });
  assert.equal(element('count').value, '4'); assert.equal(element('count').dataset.requestedCount, '1'); assert.equal(element('count').dataset.countExplicit, 'false');
  assert.equal(element('progress').querySelector('span').style.width, beforeResolvedProgress);
  element('prompt').value = '生成中继续修改下一条提示词'; element('prompt').dispatchEvent({ type: 'input' });
  assert.equal(element('count').dataset.requestedCount, '1'); assert.equal(element('count').dataset.countExplicit, 'false');
  listener({ data: { id: held.id, ok: true, value: true } }); await autoGeneration;
  listener({data:{status:'done',busy:false,pending:0}});
  assert.equal(element('count').value, '1'); assert.equal(element('count').dataset.requestedCount, undefined); assert.equal(element('count').dataset.countExplicit, 'false');
  listener({ data: { effectiveBatchCount: 4 } }); assert.equal(element('count').value, '1');
  console.log('PASS: auto expansion sends an implicit count, displays resolved four only during its request, restores ordinary one and keeps progress steady with a 44-minute timeout');
  element('count').dispatchEvent({ type: 'input' }); element('count').dispatchEvent({ type: 'change' }); await tick();
  assert.equal(element('count').dataset.countExplicit, 'true');
  const explicitOne = element('generate').onclick(); assert.equal(held.data.count, 1); assert.equal(held.data.countExplicit, true);
  listener({ data: { effectiveBatchCount: 1 } }); listener({ data: { id: held.id, ok: true, value: true } }); await explicitOne;
  element('count').value = '3'; element('count').dispatchEvent({ type: 'change' }); await tick();
  const failedThree = element('generate').onclick(); listener({ data: { effectiveBatchCount: 3 } }); listener({ data: { id: held.id, ok: false, error: 'mock request failed' } }); await failedThree;
  assert.equal(element('count').value, '3'); assert.equal(element('count').dataset.requestedCount, undefined); assert.equal(element('count').dataset.countExplicit, 'true');
  element('workflow').value = 'stainless'; element('count').value = '2'; element('count').dataset.countExplicit = 'false';
  const fixedSkill = element('generate').onclick(); assert.equal(held.data.count, 4); assert.equal(held.data.countExplicit, false);
  listener({ data: { effectiveBatchCount: 4 } }); assert.equal(element('count').value, '4');
  listener({ data: { id: held.id, ok: true, value: true } }); await fixedSkill;
  assert.equal(element('count').value, '2'); assert.equal(element('count').dataset.countExplicit, 'false'); element('workflow').value = '';
  element('count').value = '1';
  listener({ data: { promptFromChat: '通过对话框扩图', generateFromChat: 'chat-auto-four' } });
  assert.equal(held.data.chatRequestId, 'chat-auto-four'); assert.equal(held.data.countExplicit, false); listener({ data: { effectiveBatchCount: 4 } });
  assert.equal(element('count').value, '4'); listener({ data: { id: held.id, ok: true, value: true } }); await tick();
  assert.equal(element('count').value, '1'); assert.equal(element('count').dataset.requestedCount, undefined);
  generationReply = null;
  element('count').value = '2'; element('count').dispatchEvent({ type: 'change' }); await tick(); await element('draft-clear').onclick();
  assert.equal(element('count').value, '2'); assert.equal(element('count').dataset.countExplicit, 'true'); assert.equal(sent.findLast(item => item.command === 'ui-taskbar').data.countExplicit, true);
  assert.equal(sent.findLast(item => item.command === 'ui-taskbar').data.promptMode, 'codex');
  assert.equal(element('promptMode').disabled, false); assert.equal(context.window.aiFillUpdateSnapshot().promptMode, 'codex');
  console.log('PASS: legacy drafts send one direct request, suppresses duplicates, survives clearing/update drafts, and chat Direct Generate bypasses understanding without changing taskbar preference');
  element('generate').dataset.crop='true';element('prompt').value='延续背景';
  await element('generate').onclick();
  const cropRequest=sent.findLast(item=>item.command==='generate').data;
  assert.equal(cropRequest.mode,'expand');assert.equal(cropRequest.count,2);assert.equal(cropRequest.prompt,'延续背景');assert.equal(cropRequest.countExplicit,true);
  console.log('PASS: crop follows explicit count and draft');
  console.log('PASS: explicit one overrides automatic defaults, failures restore quantity, stainless never marks four explicit, chat shares the lifecycle and draft clearing preserves the preference');
})().catch(error => { console.error(error); process.exit(1); });
