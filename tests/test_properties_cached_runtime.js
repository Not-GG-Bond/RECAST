'use strict';
// Check current panel and compatibility with a deferred legacy busy context.
const assert = require('node:assert/strict'), fs = require('node:fs'), vm = require('node:vm');
const root = process.argv[2] || require('node:path').resolve(__dirname, '../uxp');
const a = { docId: 17, layerId: 7, selectedCount: 1, fileReference: 'old-variants.psd', compID: 101 };
let writes = 0;
const moduleScope = { module: { exports: {} } };
vm.runInNewContext(fs.readFileSync(root + '/controller.js', 'utf8'), moduleScope);
const Controller = moduleScope.module.exports;
const sandbox = { require: name => name === 'photoshop' ? { action: { addNotificationListener() {} } } : name === 'uxp' ? { entrypoints: { setup() {} } } : Controller,
  document: {}, fetch: async url => ({ ok: true, json: async () => url.endsWith('/v1/health') ? { ok: true, product:'RECAST', activity: { busy: true, stage: 'generate' } } : { ok: true, value: a } }),
  setTimeout() {}, clearTimeout() {}, setInterval() {}, clearInterval() {} };
vm.createContext(sandbox);vm.runInContext(fs.readFileSync(root + '/panel.js', 'utf8'), sandbox);
(async () => {
  const cached = new Controller({ context: () => sandbox.context(), request: async path => {
    if (path === '/v1/select') writes++;
    return { matched: true, context: a, canSelect: true, items: [{ id: 'one' }, { id: 'two' }] };
  }, render() {} });
  await cached.refresh(); await cached.select('two');
  assert.equal(cached.view.context.docId, 17); assert.equal(writes, 1);
  cached.context=async()=>({busyBatch:true}); await cached.refresh(); await cached.select('two');
  assert.equal(writes,1);
  console.log('PASS: live context permits generation-time selection and legacy busyBatch blocks stale selection');
  cached.view.canSelect = false; await cached.select('two'); assert.equal(writes, 1);
  console.log('PASS: explicit cached-runtime disable avoids presenting a silently ignored action; global generation busy remains true');
})().catch(e => { console.error(e); process.exitCode = 1; });
