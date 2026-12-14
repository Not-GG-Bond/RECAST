'use strict';
// Probe contract tests only: these do not call Photoshop or prove API support.
const assert = require('assert');
const { descriptorFor, runProbe } = require('../experiments/nonactive-placement/targeted-smart-object');
const spec = () => ({ documentId: 11, workingDocumentId: 22, layerId: 7,
  steps: [{ kind: 'comp', compId: 102, expectedRgb: [200, 30, 60] }] });
function fixture(behavior = '') {
  const a = { id: 11, name: 'AI Fill nonactive smart TEST A', width: 2, height: 2, layers: [{ id: 7, kind: 'smartObject' }] };
  const b = { id: 22, name: 'AI Fill nonactive smart TEST B', width: 2, height: 2, layers: [{ id: 8, kind: 'pixel' }] };
  const values = { 11: [60, 100, 200], 22: [20, 40, 50] };
  let comp = 101, listener = null, writes = 0, disposals = 0, removed = 0;
  let transform = [0, 0, 2, 0, 2, 2, 0, 2], comps = [{ ID: 101, name: 'AI Fill 1' }, { ID: 102, name: 'AI Fill 2' }], maskValue = 255;
  let width = 2;
  const ps = { app: { documents: [a, b], activeDocument: b }, imaging: {
    async getPixels({ documentID }) {
      const bytes = new Uint8Array(Array.from({ length: 4 }, () => [...values[documentID], 255]).flat());
      return { imageData: { width: 2, height: 2, components: 4, async getData() { return bytes; }, dispose() { disposals++; } } };
    },
    async getLayerMask() {
      const bytes = new Uint8Array([maskValue, 0, 255, 0]);
      return { sourceBounds: { left: 0, top: 0, right: 2, bottom: 2 }, imageData: {
        width: 2, height: 2, components: 1, async getData() { return bytes; }, dispose() { disposals++; }
      } };
    }
  }, core: { async executeAsModal(callback) { await callback({ isCancelled: behavior === 'cancel' }); } }, action: {
    async addNotificationListener(events, callback) { listener = callback; },
    async removeNotificationListener() { removed++; listener = null; if (behavior === 'cleanup-fail') throw Error('cleanup failure'); },
    async batchPlay(commands) {
      const d = commands[0];
      assert.deepStrictEqual(d._target, [{ _ref: 'layer', _id: 7 }, { _ref: 'document', _id: 11 }]);
      if (d._obj === 'get') return [{ layerID: behavior === 'wrong-read' ? 8 : 7, hasUserMask: behavior === 'mask-drift',
        name: 'Generated layer', opacity: 61, visible: true,
        smartObjectMore: { comp, transform: behavior === 'missing-transform' ? undefined : transform,
          size: behavior === 'missing-size' ? undefined : { width, height: 2 }, compInfo: { compList: comps } } }];
      writes++;
      if (behavior === 'error') return [{ _obj: 'error', message: 'unsupported' }];
      if (behavior === 'no-op') return [{}];
      if (behavior === 'wrong-doc') values[22] = [200, 30, 60];
      else { values[11] = [200, 30, 60]; comp = d.compID || 102; }
      if (behavior === 'geometry-drift') transform[0]++;
      if (behavior === 'size-drift') width++;
      if (behavior === 'lost-comp') comps = comps.filter(c => c.ID === 102);
      if (behavior === 'mask-drift') maskValue = 200;
      if (behavior === 'transient-activation') ps.app.activeDocument = a;
      if (listener) listener(d._obj, { documentID: behavior === 'wrong-doc' ? 22 : 11 });
      ps.app.activeDocument = b;
      return [{}];
    }
  } };
  return { ps, a, b, state: () => ({ writes, disposals, removed }) };
}
let passed = 0;
async function check(name, fn) { await fn(); passed++; console.log('PASS: ' + name); }
(async () => {
  await check('explicit comp target and exact B preservation checked; no concurrency claim', async () => {
    const f = fixture(), r = await runProbe(f.ps, spec());
    assert(r.commandChecksPassed); assert.strictEqual(r.concurrencyProven, false); assert.strictEqual(r.productionEnabled, false);
    assert.strictEqual(f.state().writes, 1); assert.strictEqual(f.state().removed, 1); assert.strictEqual(f.state().disposals, 4);
  });
  await check('non-test documents rejected before even reading pixels', async () => {
    const f = fixture(); f.a.name = 'User work'; await assert.rejects(runProbe(f.ps, spec()), /non-test/); assert.strictEqual(f.state().disposals, 0);
  });
  await check('wrong active document rejected without activating B', async () => {
    const f = fixture(); f.ps.app.activeDocument = f.a; await assert.rejects(runProbe(f.ps, spec()), /already be active/); assert.strictEqual(f.ps.app.activeDocument, f.a);
  });
  await check('wrong targeted read refuses first write', async () => {
    const f = fixture('wrong-read'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert.strictEqual(f.state().writes, 0); assert.strictEqual(f.state().removed, 1);
  });
  await check('command that silently modifies B fails and is never retried', async () => {
    const f = fixture('wrong-doc'), s = spec(); s.steps.push({ ...s.steps[0] });
    const r = await runProbe(f.ps, s); assert(!r.commandChecksPassed); assert.strictEqual(f.state().writes, 1); assert.strictEqual(r.events.at(-1).bUnchanged, false);
  });
  await check('observed A activation fails even if command restores B', async () => {
    const f = fixture('transient-activation'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert.strictEqual(r.events.at(-1).stayedOnB, false);
  });
  await check('success response without a changed A is rejected', async () => {
    const f = fixture('no-op'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert.strictEqual(r.events.at(-1).aChanged, false);
  });
  await check('action error is recorded without fallback/second submission', async () => {
    const f = fixture('error'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert.strictEqual(f.state().writes, 1); assert(r.events.find(e => e.error === 'Error: unsupported'));
  });
  await check('cancelled modal performs zero writes and releases listener', async () => {
    const f = fixture('cancel'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert.strictEqual(f.state().writes, 0); assert.strictEqual(f.state().removed, 1);
  });
  await check('invalid later step fails before any first write', async () => {
    const f = fixture(), s = spec(); s.steps.push({ kind: 'replace', sessionToken: 'fixture-token' });
    await assert.rejects(runProbe(f.ps, s), /expected fixture/); assert.strictEqual(f.state().writes, 0);
  });
  await check('replace requires explicit file token and document/layer target', async () => {
    const d = descriptorFor(spec(), { kind: 'replace', sessionToken: 'fixture-token', expectedCompId: 102, expectedRgb: [1, 2, 3] });
    assert.strictEqual(d._obj, 'placedLayerReplaceContents'); assert.strictEqual(d.null._path, 'fixture-token'); assert.strictEqual(d._target[1]._id, 11);
  });
  await check('cleanup failure cannot be reported as passed', async () => {
    const f = fixture('cleanup-fail'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert(r.cleanupError);
  });
  await check('correct pixels/comp with changed transform fails', async () => {
    const f = fixture('geometry-drift'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert.strictEqual(r.events.at(-1).geometryPreserved, false);
  });
  await check('discarded prior comp fails even with correct current comp', async () => {
    const f = fixture('lost-comp'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert(/at least two/.test(r.error));
  });
  await check('correct pixels/comp with changed user mask fails', async () => {
    const f = fixture('mask-drift'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert.strictEqual(r.events.at(-1).maskPreserved, false);
  });
  await check('missing transform refuses writes rather than comparing absent metadata', async () => {
    const f = fixture('missing-transform'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert.strictEqual(f.state().writes, 0);
  });
  await check('missing dimensions refuses writes rather than comparing undefined values', async () => {
    const f = fixture('missing-size'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert.strictEqual(f.state().writes, 0);
  });
  await check('correct pixels/transform with changed dimensions fails', async () => {
    const f = fixture('size-drift'), r = await runProbe(f.ps, spec()); assert(!r.commandChecksPassed); assert.strictEqual(r.events.at(-1).geometryPreserved, false);
  });
  await check('replacement identity must be known before any write', async () => {
    const f = fixture(), s = spec(); s.steps.push({ kind: 'replace', sessionToken: 'fixture-token', expectedRgb: [1, 2, 3] });
    await assert.rejects(runProbe(f.ps, s), /replacement comp identity/); assert.strictEqual(f.state().writes, 0);
  });
  console.log(JSON.stringify({ passed, realPhotoshop: false, productionEnabled: false }));
})().catch(error => { console.error(error); process.exitCode = 1; });
