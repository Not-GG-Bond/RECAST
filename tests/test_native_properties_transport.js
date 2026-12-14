'use strict';
// Production native transport, console-only; no window, Photoshop or network.
const fs = require('fs'), vm = require('vm'), assert = require('assert');
const source = fs.readFileSync(require('path').join(__dirname, '../uxp/native-platform.js'), 'utf8');
let message, unload, now = 0, timers = new Map(), sent = [], events = [], checks = 0;
const context = vm.createContext({
  window: { crypto: require('crypto').webcrypto, chrome: { webview: {
    postMessage(value) { sent.push(value); },
    addEventListener(name, handler) { assert.strictEqual(name, 'message'); message = handler; }
  } }, addEventListener(name, handler) { assert.strictEqual(name, 'beforeunload'); unload = handler; } },
  setTimeout(fn, ms) { assert.strictEqual(ms, 8000); timers.set(++now, fn); return now; },
  clearTimeout(id) { timers.delete(id); }
});
vm.runInContext(source, context);
const api = context.window.aiFillPropertiesPlatform;
const receive = value => message({ data: { session: sent.findLast(item => item.path === 'ready')?.session, ...value } });
const outcome = promise => promise.catch(error => ({ error: error.message }));
function check(value, label) { assert(value, label); checks++; console.log('PASS: ' + label); }
(async () => {
  check((await outcome(api.readHealth())).error === '属性窗已收起', 'hidden window cannot start polling');
  api.setup({ show() { events.push('show'); }, hide() { events.push('hide'); }, destroy() { events.push('destroy'); } });
  check(sent.length === 1 && sent[0].path === 'ready', 'only explicit setup announces readiness');
  receive({ lifecycle: 'show' }); receive({ lifecycle: 'show' });
  check(events.join(',') === 'show', 'repeated show notification does not duplicate lifecycle start');
  const read = api.readHealth(), readId = sent.at(-1).id;
  receive({ id: readId, ok: true, value: { version: 'test-host' } });
  check((await read).version === 'test-host' && timers.size === 0, 'health response uses the bound host bridge and clears deadline');
  const denied = await outcome(api.request('/generate', {}));
  check(denied.error === '不支持的属性操作' && sent.length === 2, 'transport cannot generate or access arbitrary host commands');
  const target = { context: { docId: 11, layerId: 22 }, resultId: 'result-5' };
  const selection = outcome(api.request('/v1/select', target)), selectMessage = sent.at(-1);
  check(selectMessage.data === target, 'selection retains original document, layer and result identity');
  receive({ lifecycle: 'hide' });
  check((await selection).error === '属性窗已收起' && timers.size === 0, 'hide releases outstanding frontend waits without repeating a write');
  receive({ lifecycle: 'show' });
  const fresh = api.request('/v1/view', { context: { docId: 11, layerId: 99 } }), freshId = sent.at(-1).id;
  receive({ id: selectMessage.id, ok: true, value: { context: { layerId: 22 } } });
  check(timers.size === 1, 'late hidden-view response cannot resolve a newly opened view');
  receive({ id: freshId, ok: true, value: { context: { layerId: 99 } } });
  check((await fresh).context.layerId === 99, 'new view receives only its own response');
  const timed = outcome(api.request('/v1/select', target)), sentBefore = sent.length;
  [...timers.values()][0](); timers.clear();
  check((await timed).error.includes('不会自动重试') && sent.length === sentBefore, 'selection timeout never auto-retries a Photoshop write');
  const pending = outcome(api.request('/v1/context', {}));
  unload();
  check((await pending).error === '属性窗已关闭' && timers.size === 0 && events.at(-1) === 'destroy', 'closing cancels waits and destroys polling lifecycle');
  receive({ lifecycle: 'show' });
  check((await outcome(api.readHealth())).error === '属性窗已收起', 'closed transport cannot restart after a stale show message');
  // A replacement document starts its request sequence at one again. A native
  // dispatcher may still be completing an old-page request with that same id.
  vm.runInContext(source, context);
  const reloaded = context.window.aiFillPropertiesPlatform;
  reloaded.setup({ show() {}, hide() {}, destroy() {} });
  const newSession = sent.at(-1).session;
  check(typeof newSession === 'string' && /^[a-f0-9-]{36}$/.test(newSession), 'each page announces a UUID session');
  receive({ lifecycle: 'show', session: newSession });
  let settled = false;
  const replacement = reloaded.readHealth().then(value => { settled = true; return value; });
  const replacementRequest = sent.at(-1);
  receive({ lifecycle: 'hide', session: 'previous-document' });
  check(timers.size === 1, 'stale lifecycle message cannot hide or cancel the current page');
  receive({ id: replacementRequest.id, session: 'previous-document', ok: true, value: { version: 'old-page' } });
  await Promise.resolve();
  check(!settled, 'reloaded page ignores an old-page reply with the same numeric request id');
  receive({ id: replacementRequest.id, session: newSession, ok: true, value: { version: 'current-page' } });
  check((await replacement).version === 'current-page', 'replacement document accepts only its current page session');
  check(newSession !== selectMessage.session, 'renderer replacement never reuses the previous page identity');
  console.log('Checks: ' + checks + '; transport only, not actual window/Photoshop acceptance.');
})().catch(error => { console.error(error); process.exitCode = 1; });
