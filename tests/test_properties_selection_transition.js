'use strict';
const assert = require('node:assert/strict');
const Controller = require(process.env.AIFILL_CONTROLLER || '../uxp/controller');
const tick = () => new Promise(resolve => setImmediate(resolve));
const a = { docId: 222, layerId: 5, selectedCount: 1, fileReference: 'fixture-variants.psd', compID: 2 };
const view = context => ({ matched: true, context: { ...context }, batchId: 'fixture', canSelect: true,
  items: [1, 2].map(n => ({ id: 'r' + n, selected: context.compID === n })) });
const checks = [];
async function check(title, run) { try { await run(); checks.push({ title, passed: true }); }
  catch (error) { checks.push({ title, passed: false, error: error.message }); } }
(async () => {
  await check('successful comp change keeps preview and cards visible', async () => {
    let current = { ...a }, frames = [];
    const c = new Controller({ context: async () => ({ ...current }), request: async path => {
      if (path === '/v1/select') current.compID = 1; return view(current);
    }, render: v => frames.push(v) });
    await c.refresh(); frames = []; await c.select('r1');
    assert.ok(frames.every(v => v.matched));
    assert.equal(frames.at(-1).context.compID, 1);
    assert.ok(!frames.at(-1).selecting);
  });
  await check('selecting the already-selected comp settles the visible busy state', async () => {
    const frames = []; const c = new Controller({ context: async () => ({ ...a }), request: async () => view(a), render: v => frames.push(v) });
    await c.refresh(); await c.select('r2');
    assert.ok(!frames.at(-1).selecting);
    assert.equal(c.selecting, false);
    assert.equal(frames.at(-1).canSelect, true);
  });
  await check('external same-layer comp change retains disabled preview until fresh view', async () => {
    let current = { ...a }, pending, delay = false; const frames = [];
    const c = new Controller({ context: async () => ({ ...current }), request: async () => delay ? new Promise(r => { pending = r; }) : view(current), render: v => frames.push(v) });
    await c.refresh(); frames.length = 0; current.compID = 1; delay = true;
    const task = c.refresh(); await tick();
    const during = frames.at(-1); pending(view(current)); await task;
    assert.equal(during.matched, true); assert.equal(during.canSelect, false);
    assert.ok(frames.every(v => v.matched)); assert.equal(frames.at(-1).context.compID, 1);
  });
  await check('real layer switch clears old cards before new view is returned', async () => {
    let current = { ...a }, delay = false, pending; const frames = [];
    const c = new Controller({ context: async () => ({ ...current }), request: async () => delay ? new Promise(r => { pending = r; }) : view(current), render: v => frames.push(v) });
    await c.refresh(); current.layerId = 99; delay = true;
    const task = c.refresh(); await tick(); const during = frames.at(-1); pending(view(current)); await task;
    assert.equal(during.matched, false); assert.equal(frames.at(-1).context.layerId, 99);
  });
  await check('comp changed before click still rejects stale selection without a write', async () => {
    let current = { ...a }, writes = 0;
    const c = new Controller({ context: async () => ({ ...current }), request: async path => { if (path === '/v1/select') writes++; return view(current); }, render() {} });
    await c.refresh(); current.compID = 1; await c.select('r1'); assert.equal(writes, 0);
  });
  await check('invalidated selection followed by deferred context does not leave switching UI stuck', async () => {
    let pending, defer = false; const frames = [];
    const c = new Controller({ context: async options => options.passive && defer ? { contextDeferred: true } : ({ ...a }), request: async path => path === '/v1/select' ? new Promise(r => { pending = r; }) : view(a), render: v => frames.push(v) });
    await c.refresh(); const task = c.select('r1'); await tick(); c.invalidate(); defer = true; pending(view({ ...a, compID: 1 })); await task;
    assert.equal(c.selecting, false); assert.ok(!frames.at(-1).selecting); assert.equal(frames.at(-1).canSelect, false);
  });
  await check('closed document clears visible result identity', async () => {
    let current = { ...a }; const frames = [];
    const c = new Controller({ context: async () => current, request: async () => view(a), render: v => frames.push(v) });
    await c.refresh(); current = null; await c.refresh(); assert.equal(frames.at(-1).matched, false);
  });
  await check('failed or timed-out selection clears busy and allows a later user retry', async () => {
    for (const message of ['replacement failed', 'request timeout']) {
      let fail = true, writes = 0; const frames = [];
      const c = new Controller({ context: async () => ({ ...a }), request: async path => {
        if (path === '/v1/select') { writes++; if (fail) throw new Error(message); } return view(a);
      }, render: v => frames.push(v) });
      await c.refresh(); await c.select('r1');
      assert.equal(c.selecting, false); assert.ok(!frames.at(-1).selecting); assert.equal(frames.at(-1).canSelect, true);
      assert.equal(frames.at(-1).error, message); assert.equal(writes, 1);
      fail = false; await c.select('r2'); assert.equal(writes, 2); assert.ok(!frames.at(-1).selecting); assert.equal(frames.at(-1).error, undefined);
    }
  });
  console.log(JSON.stringify({ checks, passed: checks.filter(v => v.passed).length, failed: checks.filter(v => !v.passed).length }, null, 2));
  if (checks.some(v => !v.passed)) process.exitCode = 1;
})().catch(error => { console.error(error); process.exitCode = 1; });
