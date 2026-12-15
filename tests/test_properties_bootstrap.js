'use strict';
const assert = require('node:assert/strict'), fs = require('node:fs'), vm = require('node:vm');
const source = fs.readFileSync(require.resolve('../uxp/panel.js'), 'utf8');
const pipl = JSON.parse(fs.readFileSync(require.resolve('../native/PiPLs.json'), 'utf8'));
const nodes = new Map(), operations = [], paths = [];
let panel, healthy = false, mode = 'ready', reads = 0, activity = {}, modalWait = null;
function element() {
  return { className: '', hidden: false, textContent: '', attributes: {}, listeners: {},
    getAttribute(name) { return this.attributes[name]; }, setAttribute(name, value) { this.attributes[name] = value; },
    removeAttribute(name) { delete this.attributes[name]; }, focus() {},
    addEventListener(name, callback) { (this.listeners[name] ||= []).push(callback); },
    dispatch(name) { for (const callback of this.listeners[name] || []) callback({ preventDefault() {} }); } };
}
let refreshes=0;
class ControllerProbe { constructor(deps) { this.deps = deps; } refresh() { refreshes++; } invalidate() {} select() {} }
const photoshop = {
  get app() { reads++; throw new Error('Unexpected Photoshop DOM access'); },
  core: { async executeAsModal(callback, options) {
    operations.push(['modal', options]);
    if (mode === 'fail') throw new Error('modal busy');
    await callback();
    if (mode === 'hold') await new Promise(resolve => { modalWait = resolve; });
  } },
  action: { addNotificationListener() {}, async batchPlay(descriptors, options) {
    operations.push(['batchPlay', descriptors, options]);
    if (mode === 'error-result') return [{ _obj: 'error', message: 'not installed' }];
    healthy = mode === 'ready';
    return [{}];
  } }
};
const sandbox = {
  require: name => name === 'photoshop' ? photoshop : name === 'uxp' ? { entrypoints: { setup(value) { panel = value.panels['recast-properties']; } } } : ControllerProbe,
  document: { documentElement: element(), body: element(), getElementById(id) { if (!nodes.has(id)) nodes.set(id, element()); return nodes.get(id); } },
  async fetch(url, options) {
    paths.push(url);
    if (url.endsWith('/v1/health')) {
      if (!healthy) throw new Error('connection refused');
      return { ok: true, json: async () => ({ ok: true, product:'RECAST', protocol: 1, uiAppearance: 'ios', uiTheme: 'light', activity }) };
    }
    assert.ok(url.endsWith('/v1/context'), 'bootstrap must not request generation or arbitrary execution');
    assert.equal(JSON.parse(options.body).panelRevision, 'generation-select-20261210', 'native fixture distinguishes concurrent selection from a cached older panel');
    return { ok: true, json: async () => ({ ok: true, value: { docId: 12 } }) };
  },
  setTimeout(callback) { queueMicrotask(callback); return 1; }, clearTimeout() {}, setInterval() { return 2; }, clearInterval() {}
};
vm.createContext(sandbox); vm.runInContext(source, sandbox);
const tick = async () => { for (let index = 0; index < 12; index++) await Promise.resolve(); };
const starts = () => operations.filter(item => item[0] === 'batchPlay').length;
(async () => {
  assert.equal(pipl.PiPLs[0].HasTerminology.ScopeString, 'com.local.recast.generate');
  panel.show();
  const contexts = await Promise.all([sandbox.context(), sandbox.context(), sandbox.context(), sandbox.context()]);
  assert.ok(contexts.every(value => value.docId === 12));
  assert.equal(starts(), 1, 'concurrent refreshes share one native launcher invocation');
  const command = operations.find(item => item[0] === 'batchPlay')[1];
  assert.equal(JSON.stringify(command), JSON.stringify([{ _obj: 'com.local.recast.generate', _options: { dialogOptions: 'silent' } }]));
  assert.equal(sandbox.document.body.className, 'ios theme-light');
  assert.equal(reads, 0);
  console.log('PASS: offline panel coalesces simultaneous startup through its registered ScopeString event and applies shared theme');
  await sandbox.context(); assert.equal(starts(), 1);
  activity = { busy: true, stage: 'generate' };
  const beforeContext = paths.filter(path => path.endsWith('/v1/context')).length;
  assert.equal((await sandbox.context()).docId, 12);
  assert.equal(paths.filter(path => path.endsWith('/v1/context')).length, beforeContext + 1);
  assert.equal(starts(), 1);
  console.log('PASS: a running or generating host never invokes the native launcher or a second Photoshop read path');
  await sandbox.syncAppearance(); await tick();
  const settled=refreshes;
  for(let i=0;i<8;i++)await sandbox.syncAppearance();
  assert.equal(refreshes,settled,'unchanged activity does not interrupt PS editing');
  activity={busy:false,stage:'complete'};await sandbox.syncAppearance();await tick();
  assert.equal(refreshes,settled+1,'completion refreshes once');
  vm.runInContext('controller.retryPending=true',sandbox);
  await sandbox.syncAppearance();
  assert.equal(refreshes,settled+2,'pending initial context retries even when health activity is unchanged');
  vm.runInContext('controller.retryPending=false',sandbox);
  panel.hide(); healthy = false;
  await assert.rejects(sandbox.context()); assert.equal(starts(), 1);
  panel.show(); mode = 'error-result';
  await assert.rejects(sandbox.context(), /重试/);
  assert.equal(starts(), 2);
  for (let index = 0; index < 20; index++) await assert.rejects(sandbox.context(), /重试/);
  panel.show(); await assert.rejects(sandbox.context(), /重试/); assert.equal(starts(), 2);
  sandbox.render({ matched: false, disconnected: true, hint: 'retry' });
  mode = 'ready'; activity = {}; nodes.get('retry').dispatch('click');
  assert.equal((await sandbox.context()).docId, 12); assert.equal(starts(), 3);
  console.log('PASS: failed startup never loops through the launcher; only an explicit retry or reopen permits a fresh attempt');
  panel.hide(); healthy = false; mode = 'hold'; panel.show();
  const late = sandbox.context(); await tick(); assert.equal(typeof modalWait, 'function');
  panel.hide();
  const label = nodes.get('empty-label').textContent;
  modalWait(); await assert.rejects(late, /重试/);
  assert.equal(nodes.get('empty-label').textContent, label);
  assert.equal(reads, 0);
  console.log('PASS: closing during startup prevents further startup polling and delayed interface changes');
  console.log('LIMIT: this test checks the registered ScopeString and startup control flow; native UXP execution is a separate integration check');
})().catch(error => { console.error(error); process.exitCode = 1; });
