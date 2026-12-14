'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const script = fs.readFileSync(require.resolve('../web/ui.js'), 'utf8');

function harness(saved, native = true) {
  const elements = Object.fromEntries(['count', 'prompt', 'mode', 'workflow', 'promptMode'].map(id => [id, {
    value: id === 'count' ? '1' : id === 'promptMode' ? 'direct' : '', dataset: {}, listeners: {}, addEventListener(type, callback) { (this.listeners[type] ||= []).push(callback); },
    setAttribute() {}, removeAttribute() {}, dispatchEvent(event) { for (const callback of this.listeners[event.type] || []) callback(event); }
  }]));
  const messages = [], receivers = [], local = new Map([['recast-taskbar-draft', JSON.stringify(saved)]]), timers = new Map(); let sequence = 0;
  const localStorage = { getItem(key) { return local.get(key) ?? null; }, setItem(key, value) { local.set(key, String(value)); } };
  const chrome = { webview: { addEventListener(type, callback) { if (type === 'message') receivers.push(callback); }, postMessage(message) { messages.push(message); } } };
  const document = { documentElement: { dataset: {} }, getElementById(id) { return elements[id] || null; }, addEventListener() {}, dispatchEvent() {} };
  const window = { chrome: native ? chrome : null, addEventListener() {} };
  vm.runInNewContext(script, { window, chrome, document, localStorage, Event: function(type) { this.type = type; }, setTimeout(callback) { timers.set(++sequence, callback); return sequence; }, clearTimeout(id) { timers.delete(id); } });
  return {
    elements, messages, receive: data => { for (const callback of receivers) callback({ data }); },
    save() { elements.prompt.dispatchEvent({ type: 'input' }); for (const [id, callback] of timers) { timers.delete(id); callback(); } return JSON.parse(localStorage.getItem('recast-taskbar-draft')); }
  };
}

for (const [count, flag] of [['1', false], ['2', true], ['3', true], ['4', true]]) {
  const page = harness({ count, prompt: 'legacy', mode: 'auto', workflow: '' });
  assert.equal(page.elements.count.value, count); assert.equal(page.elements.count.dataset.countExplicit, String(flag));
  const saved = page.save(); assert.equal(saved.count, count); assert.equal(saved.countExplicit, flag);
}
for (const [count, flag] of [['1', true], ['4', false]]) {
  const page = harness({ count, countExplicit: flag });
  assert.equal(page.elements.count.value, count); assert.equal(page.elements.count.dataset.countExplicit, String(flag), 'new explicit bool overrides the legacy non-default heuristic');
}
console.log('PASS: local drafts migrate legacy one to implicit and two/three/four to explicit while preserving a saved explicit boolean');

for (const explicit of [false, true]) {
  const page = harness({ count: '1', countExplicit: explicit, prompt: 'ordinary draft' }), count = page.elements.count;
  page.receive({ id:'ui-ui-init',ok:true,value:{taskbar:{ count:'1',countExplicit:explicit,prompt:'ordinary draft' }} });
  count.dataset.requestedCount = '1'; count.value = '4'; page.elements.prompt.value = 'new text typed while expansion runs';
  const saved = page.save(), message = page.messages.findLast(item => item.command === 'ui-taskbar');
  assert.equal(saved.count, '1'); assert.equal(saved.countExplicit, explicit); assert.equal(saved.prompt, page.elements.prompt.value);
  assert.equal(message.data.count, '1'); assert.equal(message.data.countExplicit, explicit);
  assert.equal(count.value, '4'); assert.equal(count.dataset.requestedCount, '1');
}
console.log('PASS: editing the prompt while four results are displayed saves canonical requestedCount to local and native drafts without changing the running display');

for (const [count, flag, legacy] of [['1', false, true], ['3', true, true], ['1', true, false], ['4', false, false]]) {
  const page = harness({ count: '2', countExplicit: true }), init = page.messages.find(item => item.command === 'ui-init');
  const taskbar = { count, prompt: 'native draft', mode: 'auto', workflow: '', ...(legacy ? {} : { countExplicit: flag }) };
  page.receive({ id: init.id, ok: true, value: { appearance: 'ios', theme: 'dark', taskbar } });
  assert.equal(page.elements.count.value, count); assert.equal(page.elements.count.dataset.countExplicit, String(flag));
  assert.equal(page.messages.filter(item => item.command === 'ui-taskbar').length, 0, 'native restoration itself must not rewrite the user draft');
}
console.log('PASS: native drafts follow the same migration and explicit-one rules without emitting a save during restoration');
{
  const page=harness({promptMode:'codex'});
  assert.equal(page.elements.promptMode.value,'codex');assert.equal(page.save().promptMode,'codex');
  const init=page.messages.find(item=>item.command==='ui-init');
  page.receive({id:init.id,ok:true,value:{appearance:'ios',theme:'dark',taskbar:{promptMode:'direct'}}});
  assert.equal(page.elements.promptMode.value,'direct');assert.equal(page.save().promptMode,'direct');
  console.log('PASS: prompt mode restores from local and native drafts and persists without another model/effort selector');
}
