'use strict';
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const assert = require('node:assert/strict');

const root = path.resolve(__dirname, '..');
const html = fs.readFileSync(path.join(root, 'web/index.html'), 'utf8');
const css = fs.readFileSync(path.join(root, 'web/link-shell.css'), 'utf8');
const js = fs.readFileSync(path.join(root, 'web/link-shell.js'), 'utf8');

// 1. Static wiring checks on web/index.html and web/link-shell.css
assert.ok(html.includes('<link rel="stylesheet" href="link-shell.css">'), 'index.html loads link-shell.css');
assert.ok(html.includes('<script src="link-shell.js"></script>'), 'index.html loads link-shell.js');
assert.ok(html.indexOf('taskbar-glass.css') < html.indexOf('link-shell.css'), 'link-shell.css loads after taskbar-glass.css');
assert.ok(html.indexOf('taskbar-resting.js') < html.indexOf('link-shell.js'), 'link-shell.js loads after taskbar-resting.js');
assert.match(css, /\.fill-taskbar\s+\.brand\s*\{\s*display:\s*none\s*!important/, 'brand is hidden');
assert.match(css, /\[data-theme=light\]/, 'light theme tokens defined');
assert.match(css, /@media\s*\(max-width:\s*420px\)/, 'small-width media query present');
assert.doesNotMatch(css, /\.taskbar-resize/, 'resize handles are not overridden');

// 2. Lightweight DOM harness for link-shell.js behavior
function makeEl(tag, id = '', className = '') {
  const attrs = new Map();
  const styles = new Map();
  const listeners = new Map();
  const classes = new Set(className ? className.split(/\s+/).filter(Boolean) : []);
  const el = {
    tagName: tag.toUpperCase(),
    id,
    hidden: false,
    textContent: '',
    innerHTML: '',
    title: '',
    alt: '',
    type: '',
    dataset: {},
    parentNode: null,
    children: [],
    classList: {
      add: c => classes.add(c),
      remove: c => classes.delete(c),
      toggle: (c, force) => (force === undefined ? (classes.has(c) ? classes.delete(c) : classes.add(c)) : (force ? classes.add(c) : classes.delete(c))),
      contains: c => classes.has(c)
    },
    style: {
      setProperty: (k, v) => styles.set(k, v),
      getPropertyValue: k => styles.get(k) || '',
      removeProperty: k => styles.delete(k)
    },
    setAttribute(k, v) { attrs.set(k, String(v)); },
    getAttribute(k) { return attrs.has(k) ? attrs.get(k) : null; },
    removeAttribute(k) { attrs.delete(k); if (k === 'src') delete el.src; },
    append(...nodes) { for (const n of nodes) { n.parentNode = el; el.children.push(n); } },
    prepend(...nodes) { for (const n of nodes.reverse()) { n.parentNode = el; el.children.unshift(n); } },
    insertBefore(node, ref) {
      node.parentNode = el;
      const i = el.children.indexOf(ref);
      if (i < 0) el.children.push(node); else el.children.splice(i, 0, node);
    },
    contains(target) { return target === el || el.children.some(c => c.contains(target)); },
    addEventListener(type, fn) { if (!listeners.has(type)) listeners.set(type, []); listeners.get(type).push(fn); },
    click() {
      let stopped = false;
      const evt = { target: el, preventDefault() {}, stopPropagation() { stopped = true; } };
      for (const fn of (listeners.get('click') || [])) fn(evt);
      if (!stopped && el.parentNode) {
        for (const fn of (el.parentNode._listeners?.get('click') || [])) fn(evt);
      }
    },
    querySelector(sel) {
      const match = node => (sel.startsWith('.') ? node.classList.contains(sel.slice(1)) : sel.startsWith('#') ? node.id === sel.slice(1) : false);
      const walk = node => {
        for (const c of node.children) { if (match(c)) return c; const hit = walk(c); if (hit) return hit; }
        return null;
      };
      return walk(el);
    },
    _listeners: listeners
  };
  return el;
}

const body = makeEl('body', '', 'fill-taskbar');
const restBar = makeEl('div', 'taskbar-rest-bar');
const taskbar = makeEl('main', '', 'taskbar composer-layout');
const composerTop = makeEl('div', '', 'composer-top');
const composerEditor = makeEl('div', '', 'composer-editor');
const composerControls = makeEl('div', '', 'composer-controls');
taskbar.append(composerTop, composerEditor, composerControls);
body.append(taskbar, restBar);

const byId = id => {
  const walk = node => {
    if (node.id === id) return node;
    for (const c of node.children) { const hit = walk(c); if (hit) return hit; }
    return null;
  };
  return walk(body);
};

const dispatched = [];
let restoreCalls = 0;
class CustomEvent { constructor(type, init) { this.type = type; this.detail = init?.detail; } }
const win = {
  CustomEvent,
  aiFillResting: { restore() { restoreCalls++; } },
  dispatchEvent(evt) { dispatched.push(evt); }
};
const doc = {
  body,
  createElement: tag => makeEl(tag),
  getElementById: byId,
  querySelector: sel => (sel === '.taskbar' ? taskbar : body.querySelector(sel))
};

vm.runInNewContext(js, { window: win, document: doc, CustomEvent });
assert.ok(win.LinkShell && typeof win.LinkShell.render === 'function', 'window.LinkShell.render exposed');

// 3. Initial idle state: no fake status, no fake buttons, no fake target
assert.equal(win.LinkShell.state().phase, 'idle');
assert.equal(byId('link-pill-status').hidden, true, 'pill status hidden in idle');
assert.equal(byId('link-composer-status').hidden, true, 'composer status hidden in idle');
assert.equal(byId('link-target-badge').hidden, true, 'target badge hidden when empty');
assert.equal(byId('link-pill-action').hidden, true, 'pill action hidden when empty');
assert.equal(byId('link-pill-progress').hidden, true, 'pill progress hidden when null');
assert.equal(restBar.classList.contains('link-status-active'), false);

// 4. All 9 phases + progress clamping + target + detail + thumbnail + action event
const thumb = 'data:image/png;base64,iVBORw0KGgo=';
const phases = ['queued', 'generating', 'waiting', 'placing', 'done', 'paused', 'failed', 'partial'];
for (const phase of phases) {
  win.LinkShell.render({
    phase,
    text: '状态-' + phase,
    detail: phase === 'generating' ? '2 / 4 张' : '',
    action: phase === 'failed' ? '重试回填' : '查看',
    target: '主图.psd / 画板 02',
    progress: phase === 'generating' ? 0.5 : null,
    thumbnail: phase === 'done' ? thumb : ''
  });
  assert.equal(restBar.dataset.linkPhase, phase);
  assert.equal(restBar.classList.contains('link-status-active'), true);
  assert.equal(byId('link-pill-status').hidden, false);
  assert.equal(byId('link-pill-text').textContent, '状态-' + phase);
  assert.equal(byId('link-target-badge').hidden, false);
  assert.equal(byId('link-target-text').textContent, '主图.psd / 画板 02');
  assert.equal(byId('link-pill-action').hidden, false);
  assert.equal(byId('link-pill-action').textContent, phase === 'failed' ? '重试回填' : '查看');
  assert.equal(byId('link-pill-progress').hidden, phase !== 'generating');
  assert.equal(byId('link-pill-thumb').hidden, phase !== 'done');
  if (phase === 'generating') {
    assert.equal(byId('link-pill-progress').getAttribute('aria-valuenow'), '50');
    assert.equal(byId('link-pill-meta').textContent, '2 / 4 张');
  }
}

// 5. Clicking action dispatches link-status-action without triggering capsule expand
byId('link-pill-action').click();
assert.equal(dispatched.length, 1);
assert.equal(dispatched[0].type, 'link-status-action');
assert.equal(dispatched[0].detail.phase, 'partial');
assert.equal(restoreCalls, 0, 'action click does not expand capsule');

byId('link-composer-action').click();
assert.equal(dispatched.length, 2);
assert.equal(dispatched[1].type, 'link-status-action');

// 6. Clicking pill status body expands capsule
byId('link-pill-status').click();
assert.equal(restoreCalls, 1, 'clicking status body restores taskbar');

// 7. Reject unsafe thumbnail URLs, clamp progress, and return cleanly to idle
win.LinkShell.render({ phase: 'generating', text: 'x', progress: 1.8, thumbnail: 'javascript:alert(1)' });
assert.equal(byId('link-pill-progress').getAttribute('aria-valuenow'), '100');
assert.equal(byId('link-pill-thumb').hidden, true, 'unsafe thumbnail URL rejected');
assert.equal(byId('link-pill-action').hidden, true, 'empty action hides button');

win.LinkShell.render({ phase: 'idle', target: '主图.psd / 画板 02' });
assert.equal(restBar.classList.contains('link-status-active'), false);
assert.equal(byId('link-pill-status').hidden, true);
assert.equal(byId('link-composer-status').hidden, true);
assert.equal(byId('link-target-badge').hidden, false, 'target badge stays visible in idle when provided');

console.log('PASS: LinkShell presentation contract, all 9 phases, action dispatch, progress/thumbnail guards and CSS rules verified');
