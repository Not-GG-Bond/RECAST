// Offline execution of the production ExtendScript transaction bodies.
// These fakes test control flow/cleanup, not Photoshop rendering or undo behavior.
const fs = require('fs');
const vm = require('vm');
const assert = require('assert');
const path = require('path');
const source = fs.readFileSync(path.join(__dirname, '../host/BatchLayer.cs'), 'utf8');
const bodies = [...source.matchAll(/function apply\(\)\{[\s\S]*?\r?\n\}\r?\ntry\{/g)]
  .map(m => m[0].replace(/\r?\ntry\{$/, ''));
assert.strictEqual(bodies.length, 2, 'shared and legacy production bodies');
let passed = 0;
function check(name, test) { test(); passed++; console.log('PASS: ' + name); }
function fixture(body, options = {}) {
  const original = { outline: [[2, 2], [22, 2], [9, 18]], hole: [[5, 5], [7, 5], [6, 7]], feather: 0 };
  let current = structuredClone(original), stored, added = 0, loaded = 0, removed = 0, placements = 0;
  const channels = [{ name: 'user alpha' }, { name: 'user spot' }];
  const originalChannels = channels.slice(), active = [originalChannels[0]];
  const channel = { name: '', remove() { if (options.removeFails) throw Error('remove failed'); channels.splice(channels.indexOf(channel), 1); removed++; } };
  channels.add = function () { if (options.addFails) throw Error('add failed'); channels.push(channel); added++; return channel; };
  const doc = { channels, activeChannels: active, selection: {
    get bounds() { if (options.noSelection) throw Error('no selection'); return [2, 2, 22, 18]; },
    store(c) { assert.strictEqual(c, channel); if (options.storeFails) throw Error('store failed'); stored = structuredClone(current); doc.activeChannels = [channel]; },
    load(c) { assert.strictEqual(c, channel); loaded++; if (options.loadFails) throw Error('load failed'); current = structuredClone(stored); }
  } };
  const layer = { move() {} };
  const descriptor = { getObjectValue() { return this; }, getInteger() { return 7; } };
  function ActionDescriptor() {}
  for (const method of ['putReference', 'putInteger', 'putPath']) ActionDescriptor.prototype[method] = function () {};
  function ActionReference() {}
  ActionReference.prototype.putEnumerated = function () {};
  const context = {
    doc, anchor: {id: 30}, previewLayer: null, oldChannels: active, selectionChannel: null, selectionStored: false,
    target: options.existing ? layer : null, compId: 0, displayCompName: 'chosen-old-comp',
    meta: { containerCompName: 'incoming-comp', bounds: [0, 0, 30, 20] }, containerPath: 'candidate.psd',
    SelectionType: { REPLACE: 1 }, ElementPlacement: { PLACEATBEGINNING: 1, PLACEBEFORE: 2 }, DialogModes: { NO: 0 },
    ActionDescriptor, ActionReference, File: function (p) { this.path = p; },
    charIDToTypeID: x => x, stringIDToTypeID: x => x,
    findComp: () => options.missingComp ? 0 : 7, descriptor: () => descriptor, find: () => null,
    fit() { if (options.fitFails) throw Error('fit failed'); }, executeAction() {},
    place() { placements++; current = null; if (options.placeFails) throw Error('place failed'); return layer; }
  };
  vm.createContext(context);
  vm.runInContext(body, context);
  let error;
  try { vm.runInContext('apply()', context); } catch (e) { error = e; }
  return { error, current, original, channels, originalChannels, active, doc, added, loaded, removed, placements };
}
bodies.forEach((body, i) => {
  const kind = i === 0 ? 'shared PSD' : 'legacy PSB';
  check(kind + ': irregular shape, hole and zero feather restored; only private alpha removed', () => {
    const f = fixture(body); assert.ifError(f.error); assert.deepStrictEqual(f.current, f.original);
    assert.deepStrictEqual(Array.from(f.channels), f.originalChannels); assert.strictEqual(f.doc.activeChannels, f.active);
    assert.deepStrictEqual([f.added, f.loaded, f.removed, f.placements], [1, 1, 1, 1]);
  });
  for (const failure of ['addFails', 'storeFails', 'placeFails', 'fitFails', 'loadFails', 'removeFails']) {
    check(kind + ': ' + failure + ' is surfaced, with bounded cleanup', () => {
      const f = fixture(body, { [failure]: true }); assert(f.error, 'failure must reach outer transaction rollback');
      if (!['loadFails', 'removeFails'].includes(failure)) assert.deepStrictEqual(f.current, f.original);
      if (failure !== 'removeFails') assert.deepStrictEqual(Array.from(f.channels), f.originalChannels);
      assert.strictEqual(f.doc.activeChannels, f.active);
      assert(f.removed <= 1 && f.loaded <= 1 && f.placements <= 1, 'no repeated placement or cleanup loop');
    });
  }
  check(kind + ': absent selection creates no alpha', () => {
    const f = fixture(body, { noSelection: true }); assert.ifError(f.error);
    assert.deepStrictEqual([f.added, f.loaded, f.removed], [0, 0, 0]);
  });
  check(kind + ': existing candidate switches without touching user selection or alpha', () => {
    const f = fixture(body, { existing: true }); assert.ifError(f.error); assert.deepStrictEqual(f.current, f.original);
    assert.deepStrictEqual([f.added, f.loaded, f.removed, f.placements], [0, 0, 0, 0]);
  });
});
check('both transactions retain rollback before selection mutation', () => {
  assert.strictEqual((source.match(/before=doc.activeHistoryState/g) || []).length, 2);
  assert.strictEqual((source.match(/doc\.suspendHistory\('RECAST · 方案 '\+meta.variant,'apply\(\)'\)/g) || []).length, 2);
  assert.strictEqual((source.match(/doc.activeHistoryState=before/g) || []).length, 2);
});
check('selection preservation no longer opens or closes a grayscale document', () => {
  assert(!source.includes('selectionCopy'));
  assert(!source.includes('NewDocumentMode.GRAYSCALE'));
});
console.log(JSON.stringify({ passed, realPhotoshop: false, installed: false }));
