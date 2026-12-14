'use strict';
const assert = require('node:assert/strict'), fs = require('node:fs'), vm = require('node:vm');
const Controller = require('../uxp/controller');
let state = {ok:true}, reads = 0, fetches = 0, contextRequests = 0, callbacks = new Map(), nextTimer = 0;
const forbidden = () => { reads++; throw new Error('Unsafe Photoshop access'); };
const photoshop = { get app() { return forbidden(); }, action: { addNotificationListener() {}, batchPlay: forbidden } };
const sandbox = { require: name => name === 'photoshop' ? photoshop : name === 'uxp' ? { entrypoints: { setup() {} } } : Controller,
  document: {}, fetch: async path => { fetches++; if (path.endsWith('/v1/context')) {contextRequests++;return {ok:true,json:async()=>({ok:true,value:{docId:99}})};}return { ok: true, json: async () => ({product:'RECAST', ...state}) }; },
  setTimeout: callback => { const id = ++nextTimer; callbacks.set(id, callback); return id; }, clearTimeout: id => callbacks.delete(id), setInterval() {}, clearInterval() {} };
vm.createContext(sandbox);vm.runInContext(fs.readFileSync(require.resolve('../uxp/panel.js'), 'utf8'), sandbox);
(async () => {
  state = {ok:true, product:'Other'};
  await assert.rejects(sandbox.context(), /RECAST/);
  assert.equal(contextRequests, 0);
  for (const stage of ['capture', 'canvas']) {
    state = { ok:true, activity: { busy: true, stage } };
    assert.equal((await sandbox.context()).contextPending, true);assert.equal(reads, 0);
    console.log(`PASS: capture waiting ${stage} defers the inspector without touching Photoshop`);
  }
  for (const stage of ['generate', 'compose', 'complete', 'cancelled', 'error']) {
    state = { ok:true, activity: { busy: true, stage } };
    assert.equal((await sandbox.context()).docId, 99);assert.equal(reads, 0);
    console.log(`PASS: network/CPU batch ${stage} resolves the actual layer through the serialized host`);
  }
  for (const flag of ['photoshopExecuting', 'placing', 'capturingReference']) {
    state = { ok:true, activity: { [flag]: true } };assert.equal((await sandbox.context()).contextPending, true);assert.equal(reads, 0);
  }
  console.log('PASS: temporary-document and COM activity block every Photoshop DOM and batchPlay read');
  let requests = [], rendered;
  const controller = new Controller({ context: async () => ({ busyBatch: true }), request: async (path, data) => { requests.push([path, data]); return { matched: true, canSelect: false, items: [{ id: 'one' }], context: null }; }, render: view => { rendered = view; } });
  await controller.refresh();assert.deepEqual(requests, [['/v1/view', { generation: true }]]);assert.equal(rendered.matched, true);
  await controller.select('one');assert.equal(requests.length, 1);
  console.log('PASS: batch previews use saved HTTP results and cannot start a concurrent native layer switch');
  vm.runInContext('visible=true;changed();changed();changed();', sandbox);assert.equal(callbacks.size, 1);assert.equal(reads, 0);
  console.log('PASS: bursts of native document notifications coalesce without immediate layer reads or rendering');
  state = { ok:true, activity: {} };assert.equal((await sandbox.context()).docId,99);assert.equal(reads,0);assert.equal(contextRequests,6);
  assert.ok(fetches >= 8);console.log('PASS: idle panel context also uses the serialized host with zero UXP DOM or batchPlay access');
})().catch(error => {console.error(error);process.exitCode=1;});
