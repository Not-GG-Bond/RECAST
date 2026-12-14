'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

// This executes the production script against a deliberately small DOM. It
// detects node replacement and lifecycle races, not Photoshop native painting.
const html = fs.readFileSync(require.resolve('../uxp/index.html'), 'utf8');
const source = fs.readFileSync(require.resolve('../uxp/panel.js'), 'utf8');
assert.doesNotMatch(html, /<button\b/i, 'do not allocate native UXP button controls');
assert.equal((html.match(/id="variant-[1-4]"/g) || []).length, 4);
let mutations = 0, forbiddenOperations = 0;
function forbidden(name) {
  forbiddenOperations++;
  throw new Error('Unexpected live DOM allocation/replacement: ' + name);
}
class Element {
  constructor(id, attributes = {}) {
    this.id = id;
    this.attributes = { ...attributes };
    this.listeners = new Map();
    this.classWrites = 0;
    this.values = { className: attributes.class || '', textContent: '', hidden: 'hidden' in attributes };
  }
  get className() { return this.values.className; }
  set className(value) { this.classWrites++; mutations++; this.values.className = value; }
  get textContent() { return this.values.textContent; }
  set textContent(value) { mutations++; this.values.textContent = value; }
  get hidden() { return this.values.hidden; }
  set hidden(value) { mutations++; this.values.hidden = value; }
  get innerHTML() { return ''; }
  set innerHTML(value) { forbidden('innerHTML'); }
  setAttribute(name, value) { mutations++; this.attributes[name] = String(value); }
  getAttribute(name) { return name in this.attributes ? this.attributes[name] : null; }
  removeAttribute(name) { if (name in this.attributes) { mutations++; delete this.attributes[name]; } }
  focus() { document.activeElement = this; }
  addEventListener(name, callback) {
    if (!this.listeners.has(name)) this.listeners.set(name, []);
    this.listeners.get(name).push(callback);
  }
  appendChild() { forbidden('appendChild'); }
  removeChild() { forbidden('removeChild'); }
  replaceChild() { forbidden('replaceChild'); }
  replaceChildren() { forbidden('replaceChildren'); }
  remove() { forbidden('remove'); }
  dispatch(name, key) {
    const event = { key, prevented: false, preventDefault() { this.prevented = true; } };
    for (const callback of this.listeners.get(name) || []) callback(event);
    return event;
  }
}
const nodes = new Map();
for (const match of html.matchAll(/<([\w-]+)\b([^>]*)>/g)) {
  const attributes = {};
  for (const attribute of match[2].matchAll(/([\w-]+)(?:="([^"]*)")?/g)) attributes[attribute[1]] = attribute[2] || '';
  if (attributes.id) nodes.set(attributes.id, new Element(attributes.id, attributes));
}
const document = {
  documentElement: new Element('html', { class: 'ios theme-dark' }), body: new Element('body', { class: 'ios theme-dark' }),
  getElementById(id) { assert.ok(nodes.has(id), 'missing static node: ' + id); return nodes.get(id); },
  createElement() { forbidden('createElement'); },
  createDocumentFragment() { forbidden('createDocumentFragment'); }
};
const intervals = new Map(), timeouts = new Map(), healthReplies = [];
let timerId = 0, panel, controller, notification;
class ControllerProbe {
  constructor(deps) { this.deps = deps; this.selections = []; this.refreshes = 0; this.invalidations = 0; controller = this; }
  select(id) { this.selections.push(id); }
  refresh() { this.refreshes++; }
  invalidate() { this.invalidations++; }
}
const sandbox = {
  require(name) {
    if (name === 'photoshop') return { action: { addNotificationListener(events, callback) { notification = callback; } } };
    if (name === 'uxp') return { entrypoints: { setup(value) { panel = value.panels['recast-properties']; } } };
    assert.equal(name, './controller.js'); return ControllerProbe;
  },
  document,
  fetch(url, options) { return new Promise(resolve => healthReplies.push({resolve, url, options})); },
  setInterval(callback) { const id = ++timerId; intervals.set(id, callback); return id; },
  clearInterval(id) { intervals.delete(id); },
  setTimeout(callback) { const id = ++timerId; timeouts.set(id, callback); return id; },
  clearTimeout(id) { timeouts.delete(id); }
};
vm.createContext(sandbox);
vm.runInContext(source, sandbox, { filename: 'uxp/panel.js' });
const render = view => controller.deps.render(view);
const makeItem = number => ({ id: 'result-' + number, number, thumbnail: 'data:image/png;base64,' + number, label: '方案 ' + number, selected: number === 1 });
const makeView = extra => ({ matched: true, total: 4, canSelect: true, layerName: 'AI Fill', instruction: 'test', items: [1, 2, 3, 4].map(makeItem), ...extra });
const nodeIdentities = [...nodes];
const tick = async () => { for (let index = 0; index < 6; index++) await Promise.resolve(); };
function replyHealth(value) {
  const replies = healthReplies.splice(0);
  for (const reply of replies) reply.resolve({ ok: true, json: async () => ({ ok: true, ...value }) });
}
function listenerCount() { return [...nodes.values()].reduce((sum, node) => sum + [...node.listeners.values()].reduce((count, list) => count + list.length, 0), 0); }

(async () => {
  panel.show();
  assert.equal(intervals.size, 1);
  assert.equal(listenerCount(), 19, 'one persistent set for cards, retry and full preview');
  const view = makeView();
  render(view);
  assert.equal(nodes.get('group-body').hidden,true);
  nodes.get('group-toggle').onclick();
  assert.equal(nodes.get('group-body').hidden,false);
  assert.equal(nodes.get('instruction').textContent,'test');
  assert.equal(nodes.get('group-copy').hidden,false);
  render({...view,requestedModel:'Banana 3',requestedResolution:'2K'});
  assert.equal(nodes.get('result-meta').textContent,'Banana 3  ·  2K');
  assert.equal(nodes.get('group-body').hidden,false);
  render({...view,batchId:'next',instruction:''});
  assert.equal(nodes.get('group-body').hidden,true);
  assert.equal(nodes.get('result-meta').hidden,true);
  nodes.get('group-toggle').onclick();
  assert.equal(nodes.get('instruction').textContent,'未记录');
  assert.equal(nodes.get('group-copy').hidden,true);
  nodes.get('group-toggle').onclick();
  assert.equal(nodes.get('selected-image').getAttribute('src'), view.items[0].thumbnail);
  render(makeView({ items: view.items.map(item => ({ ...item, selected: item.number === 3 })) }));
  assert.equal(nodes.get('selected-image').getAttribute('src'), view.items[2].thumbnail);
  assert.equal(nodes.get('selected-label').textContent, view.items[2].label);
  render(makeView({ items: [] }));
  assert.equal(nodes.get('selected-image').getAttribute('src'), null, 'an empty generation cannot retain a stale preview');
  assert.equal(nodes.get('selected-image').hidden, true);
  render(makeView({ items: [{ ...makeItem(1), thumbnail: '' }] }));
  assert.equal(nodes.get('selected-image').hidden, true, 'missing preview files never expose a broken image icon');
  render(view);
  assert.equal(nodes.get('selected-image').hidden, false);
  console.log('PASS: result-first inspector follows the selected variation, clears stale previews, and hides prompt metadata');
  for (let index = 0; index < 1200; index++) {
    // Results can arrive in any order; selecting, errors, and progress may
    // change between arrivals without rebuilding any native control subtree.
    const arrived = index % 5;
    const order = index % 2 ? [4, 2, 1, 3] : [3, 1, 4, 2];
    render(makeView({
      hint: 'progress ' + index, selecting: index % 7 === 0, canSelect: index % 3 !== 0,
      items: order.filter(number => number <= arrived).map(number => ({ ...makeItem(number), pending: index % 11 === 0, unavailable: index % 13 === 0, selected: number === index % 4 + 1 }))
    }));
    if (index % 31 === 0) render({ matched: false, hint: 'reading', disconnected: true });
  }
  assert.deepEqual([...nodes], nodeIdentities, 'every static node retains identity');
  assert.equal(forbiddenOperations, 0);
  console.log('PASS: 1,200 arrival/state renders preserve all four cards without DOM allocation or replacement');

  render({ ...view, uiAppearance: 'ios' });
  const rootWrites = document.documentElement.classWrites, bodyWrites = document.body.classWrites;
  for (let index = 0; index < 25; index++) render({ ...view, uiAppearance: 'ios', hint: String(index) });
  replyHealth({ uiAppearance: 'ios' }); await tick();
  assert.equal(document.documentElement.classWrites, rootWrites);
  assert.equal(document.body.classWrites, bodyWrites);
  console.log('PASS: unchanged theme never rewrites root or body classes');
  render({ ...view, uiTheme: 'light' });
  assert.equal(document.documentElement.className, 'ios theme-light');
  assert.equal(document.body.className, 'ios theme-light');
  render({ ...view, uiAppearance: 'classic' });
  assert.equal(document.body.className, 'classic theme-light', 'style updates retain the shared theme');
  render({ ...view, uiAppearance: 'ios', uiTheme: 'dark' });
  assert.equal(document.body.className, 'ios theme-dark');
  assert.deepEqual([...nodes], nodeIdentities, 'shared theme changes preserve every preview node');
  assert.doesNotMatch(html + source, /重新连接|先从「文件/);
  console.log('PASS: shared light/dark updates preserve previews, including across style changes');

  const card = nodes.get('variant-2');
  render(view);
  card.dispatch('click');
  assert.equal(card.dispatch('keydown', 'Enter').prevented, true);
  assert.equal(card.dispatch('keydown', ' ').prevented, true);
  assert.equal(card.dispatch('keydown', 'Escape').prevented, false);
  assert.deepEqual(controller.selections, ['result-2', 'result-2', 'result-2']);
  for (const extra of [{ canSelect: false }, { selecting: true }, { items: view.items.map(item => ({ ...item, pending: true })) }, { items: view.items.map(item => ({ ...item, unavailable: true })) }]) {
    render(makeView(extra));
    assert.equal(card.getAttribute('aria-disabled'), 'true');
    assert.equal(card.getAttribute('tabindex'), '-1');
    card.dispatch('click'); card.dispatch('keydown', 'Enter'); card.dispatch('keydown', ' ');
  }
  render(makeView({ items: [makeItem(1)] }));
  assert.equal(card.hidden, true);
  card.dispatch('click');
  assert.equal(controller.selections.length, 3);
  console.log('PASS: click/Enter/Space select only available cards and honor every disabled state');

  render(view); nodes.get('preview-open').dispatch('dblclick');
  assert.equal(nodes.get('full-preview').hidden, false);
  assert.equal(document.activeElement, nodes.get('preview-close'));
  let previewRequest=healthReplies.find(r=>r.url.endsWith('/v1/preview'));
  assert.equal(JSON.parse(previewRequest.options.body).resultId, 'result-1');
  previewRequest.resolve({ok:true,json:async()=>({ok:true,value:{image:'data:image/png;base64,FULL',width:1200,height:800}})});
  healthReplies.splice(healthReplies.indexOf(previewRequest),1);await tick();
  assert.equal(nodes.get('full-image').getAttribute('src'), 'data:image/png;base64,FULL');
  assert.equal(nodes.get('preview-dimensions').textContent, '1200 × 800');
  nodes.get('full-preview').dispatch('keydown','Escape');
  assert.equal(nodes.get('full-preview').hidden,true);
  assert.equal(document.activeElement,nodes.get('preview-open'));
  nodes.get('preview-open').dispatch('dblclick');
  previewRequest=healthReplies.find(r=>r.url.endsWith('/v1/preview'));
  nodes.get('preview-close').dispatch('click');
  previewRequest.resolve({ok:true,json:async()=>({ok:true,value:{image:'data:image/png;base64,LATE',width:1,height:1}})});
  healthReplies.splice(healthReplies.indexOf(previewRequest),1);await tick();
  assert.equal(nodes.get('full-preview').hidden,true);
  assert.equal(nodes.get('full-image').getAttribute('src'),null);
  assert.equal(forbiddenOperations,0);
  console.log('PASS: explicit full preview, Escape focus return and cancelled late replies retain static nodes');

  const expanded = makeView({ batchId: 'all-candidates', total: 16, items: Array.from({length:16}, (_,n)=>makeItem(n+1)) });
  render(expanded);
  assert.equal(nodes.get('variant-pages').hidden, false);
  assert.equal(nodes.get('variants-page-label').textContent, '1 / 4');
  const beforePaging = controller.selections.length;
  nodes.get('variants-next').dispatch('click');
  assert.equal(nodes.get('variant-number-1').textContent, '5');
  assert.equal(nodes.get('variant-image-4').getAttribute('src'), expanded.items[7].thumbnail);
  assert.equal(nodes.get('selected-image').getAttribute('src'), expanded.items[0].thumbnail, 'paging never changes actual PS selection');
  assert.equal(controller.selections.length, beforePaging);
  render({...expanded, hint:'arrival'});
  assert.equal(nodes.get('variants-page-label').textContent, '2 / 4', 'background updates preserve browsed page');
  nodes.get('variant-4').dispatch('click');
  assert.equal(controller.selections.at(-1), 'result-8');
  nodes.get('variants-next').dispatch('keydown','Enter');
  nodes.get('variants-next').dispatch('click');
  assert.equal(nodes.get('variant-number-4').textContent, '16');
  assert.equal(nodes.get('variants-next').getAttribute('aria-disabled'), 'true');
  render({...expanded, items:expanded.items.map(item=>({...item,selected:item.number===6}))});
  assert.equal(nodes.get('variants-page-label').textContent, '2 / 4', 'real selection change follows selected candidate page');
  assert.equal(nodes.get('selected-image').getAttribute('src'), expanded.items[5].thumbnail);
  render({...expanded, items:expanded.items.map(item=>({...item,selected:item.number===6})), selecting:true});
  nodes.get('variants-previous').dispatch('click');
  assert.equal(nodes.get('variants-page-label').textContent, '2 / 4', 'selection transaction locks paging');
  render(makeView({batchId:'other'}));
  assert.equal(nodes.get('variant-pages').hidden,true);
  assert.equal(nodes.get('variant-number-1').textContent,'1');
  assert.equal(forbiddenOperations,0);
  console.log('PASS: all 16 candidates page through the existing four persistent cards, preserve selection and select their actual IDs');

  panel.show(); // A duplicate show must not duplicate listeners or pollers.
  assert.equal(intervals.size, 1); assert.equal(listenerCount(), 19);
  const latePoll = [...intervals.values()][0];
  notification(); assert.equal(timeouts.size, 1);
  const lateChange = [...timeouts.values()][0];
  panel.hide();
  const afterHide = mutations, selectionCount = controller.selections.length;
  render(makeView({ uiAppearance: 'classic' }));
  latePoll(); lateChange();
  card.dispatch('click'); card.dispatch('keydown', 'Enter');
  replyHealth({ uiAppearance: 'classic' }); await tick();
  assert.equal(mutations, afterHide, 'hidden panel rejects delayed render and health responses');
  assert.equal(controller.selections.length, selectionCount);
  assert.equal(intervals.size, 0); assert.equal(timeouts.size, 0);
  for (let index = 0; index < 6; index++) { panel.show(); render(view); panel.hide(); }
  assert.equal(listenerCount(), 19, 'reopening uses the original listeners');
  panel.show(); panel.destroy();
  const afterDestroy = mutations;
  render(makeView({ uiAppearance: 'classic' }));
  replyHealth({ uiAppearance: 'classic' }); await tick();
  assert.equal(mutations, afterDestroy, 'destroyed panel rejects delayed render and health responses');
  assert.equal(intervals.size, 0); assert.equal(timeouts.size, 0);
  assert.equal(forbiddenOperations, 0);
  console.log('PASS: hide/destroy/reopen suppress stale DOM updates and retain exactly one listener set');
  console.log('LIMIT: this DOM regression test does not prove native UXP painting stability in Photoshop');
})().catch(error => { console.error(error); process.exitCode = 1; });
