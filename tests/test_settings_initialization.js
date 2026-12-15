'use strict';
// Console-only evaluation of the actual production initialization and guards.
// No browser, private desktop, Photoshop, credentials, or network.
const fs = require('fs'), vm = require('vm'), assert = require('assert');
const source = fs.readFileSync(require('path').join(__dirname, '../web/app.js'), 'utf8').replace(/\r\n/g, '\n');
const section = (from, to) => {
  const start = source.indexOf(from), end = source.indexOf(to, start);
  assert(start >= 0 && end > start, 'production function markers must exist');
  return source.slice(start, end);
};
const elements = new Map();
const element = id => {
  if (!elements.has(id)) elements.set(id, { value: '', checked: false, hidden: true, disabled: false,
    after() {}, addEventListener() {}, setAttribute() {}, removeAttribute() {}, querySelectorAll: () => [], querySelector: () => ({ style: {} }) });
  return elements.get(id);
};
let resolveInit, rejectInit, checks = 0;
const commands = [];
function check(value, label) { assert(value, label); console.log('PASS: ' + label); checks++; }
const context = vm.createContext({
  $: element, window: {}, document: { createElement:()=>({setAttribute(){}}),dispatchEvent() {}, querySelector: () => null }, Event: class {},
  getComputedStyle: () => ({ getPropertyValue: () => '' }),
  request: command => { commands.push(command); return new Promise((resolve, reject) => { resolveInit = resolve; rejectInit = reject; }); },
  native: true, initializing: true, settingsLoaded: false, settingsSaving: false, settingsAttempt: null, busy: false, importing: false,
  switching: false, resumeCatalog() {}, moveRepairPreparing:false, settingsBaseline:"", composing:false, mentions: { close() {}, setNative() {} }, references: [],
  models: [], key: '', settings: {}, fields: ['baseUrl', 'imageModel', 'imageProtocol'], defaults: {},
  status(value) { context.lastStatus = value; }, matchPreset() {}, expand(value) { context.opening = value; },
  showReferenceDrop() {}, modelOptions() {}, panelState() {}, isFlowith: () => false, isDesignFlow: () => false,
  opening: false, draftReady: Promise.resolve(), renderReferences() {}, replaceReferences() {}, updateLayout() {},
  setTimeout, clearTimeout,
});
element('reference-drop').hidden = true;
vm.runInContext(section('  function referenceBusy() {', '  function renderReferences('), context);
vm.runInContext(section('  function settingsDraftSignature()', '  function settingsWait('), context);
vm.runInContext(section('  function settingsDirty()', "  $('settings-open').onclick"), context);
vm.runInContext(section("  $('settings-open').onclick", "  $('settings-close').onclick"), context);
const submit = section("  $('settings-form').onsubmit =", "  $('mode').onchange =");
vm.runInContext(submit, context);
vm.runInContext(section("  referenceBusy();\n  function waitForInitialDraft", '\n})();'), context);
(async () => {
  check(element('settings-open').disabled, 'settings opener is disabled while init reply is pending');
  check(element('generate').disabled, 'generate cannot advertise readiness before init');
  context.openSettings();
  check(!context.opening && element('imageModel').value === '', 'early programmatic open cannot populate an empty settings draft');
  let prevented = false;
  await element('settings-form').onsubmit({ preventDefault() { prevented = true; } });
  check(prevented && !context.settingsSaving, 'early form submit is rejected without locking or committing');
  resolveInit({ settings: { baseUrl: 'https://synthetic.invalid/v1', imageModel: 'saved-model', imageProtocol: 'gemini' }, models: [] });
  await new Promise(resolve => setImmediate(resolve));
  check(!context.initializing && !element('settings-open').disabled, 'loaded init re-enables settings');
  check(context.settings.imageModel === 'saved-model', 'actual init response is retained before form opens');
  context.switching=true;context.referenceBusy();check(element('resolution').disabled,'resolution locked while switching');
  context.switching=false;context.referenceBusy();check(!element('resolution').disabled,'resolution restored after switching');
  context.openSettings();
  check(context.opening && element('imageModel').value === 'saved-model' , 'opening after init uses stored model, not an empty pre-init draft');
  check(element('baseUrl').value === 'https://synthetic.invalid/v1', 'stored address is loaded unchanged');
  context.settingsLoaded = false; context.opening = false;
  const failed = context.loadInitial('settings-read');
  const lateResolve = resolveInit;
  rejectInit(new Error('synthetic lost read response'));
  await failed;
  check(!context.initializing && !element('settings-open').disabled, 'read failure restores an actionable retry entry');
  check(element('generate').disabled && !context.settingsLoaded, 'read failure does not authorize generation or blank settings');
  await element('settings-form').onsubmit({ preventDefault() {} });
  check(!context.settingsSaving && !context.opening, 'failed initialization cannot submit an empty draft');
  element('settings-open').onclick();
  check(commands.at(-1) === 'settings-read' && commands.filter(c => c === 'init').length === 1, 'explicit retry reads settings without replaying init side effects');
  lateResolve({ settings: { imageModel: 'stale-reply' } });
  await new Promise(resolve => setImmediate(resolve));
  check(!context.settingsLoaded, 'late result of an expired read cannot publish stale configuration');
  resolveInit({ settings: { baseUrl: 'https://recovered.invalid/v1', imageModel: 'recovered-model' }, models: [] });
  await new Promise(resolve => setImmediate(resolve));
  check(context.settingsLoaded && element('imageModel').value === 'recovered-model', 'retry opens only after the authoritative settings read succeeds');
  context.settingsLoaded = false; context.opening = false;
  const malformed = context.loadInitial('settings-read');
  resolveInit({ settings: [] }); await malformed;
  check(!context.settingsLoaded && !context.opening && !element('settings-open').disabled,
    'malformed settings reply cannot unlock saving and leaves retry available');
  check(context.settings.imageModel === 'recovered-model', 'malformed read never replaces the last valid configuration');
  let draftTimeout;
  context.draftReady = new Promise(() => {});
  context.setTimeout = fn => { draftTimeout = fn; return 1; };
  context.clearTimeout = () => {};
  const missingDraft = context.loadInitial('settings-read');
  resolveInit({ settings: { imageModel: 'settings-with-draft-pending' }, references: [{ id: 'preserved' }] });
  await new Promise(resolve => setImmediate(resolve));
  draftTimeout(); await missingDraft;
  check(!context.initializing && !context.importing && !element('settings-open').disabled,
    'missing separate draft reply cannot leave initialization or reference import locked');
  check(context.settingsLoaded && context.references.length === 0 && context.lastStatus.startsWith('设置已读取'),
    'draft timeout retains valid settings and does not overwrite references with an unverified restore');
  context.key = 'previous-key';
  context.settingsAttempt = { data: { settings: { baseUrl: 'https://pending.invalid/v1', imageModel: 'pending-model', remember: true }, apiKey: 'pending-key' }, timedOut: true };
  const confirmed = context.settings;
  context.openSettings();
  check(element('imageModel').value === 'pending-model' && element('baseUrl').value === 'https://pending.invalid/v1',
    'reopen of unresolved save shows submitted provider fields');
  check(element('apiKey').value === 'pending-key' && element('remember').checked,
    'reopen of unresolved save preserves submitted credential and remember policy');
  check(context.settings === confirmed && context.key === 'previous-key',
    'showing an unresolved submission does not falsely advance confirmed settings');
  check(context.lastStatus.includes('尚待确认'), 'unresolved reopen clearly asks to confirm the previous save');
  context.settingsAttempt = null; context.opening = false; context.openSettings();
  check(element('imageModel').value === confirmed.imageModel && element('apiKey').value === 'previous-key',
    'normal reopen still uses the confirmed baseline');
  check(!context.settingsDirty(), 'fresh settings are not dirty');
  element('autostart').checked=true;
  check(!context.settingsDirty(), 'immediate preferences do not trigger a discard warning');
  element('apiKey').value='unsaved'; context.openSettings();
  check(context.settingsDirty() && element('apiKey').value==='unsaved', 'repeated open preserves edits');
  let dialog;
  context.document.createElement=()=>dialog={showModal(){this.open=true;},remove(){},setAttribute(){}};
  context.document.body={append(){}};element('settings-open').focus=()=>{};
  context.closeSettings(); check(dialog.open && context.opening,'dirty close asks before discarding');
  dialog.returnValue='edit';dialog.onclose();check(context.opening && context.settingsDirty(),'continue editing keeps unsaved settings');
  let submitted=false;element('settings-form').requestSubmit=()=>submitted=true;
  context.closeSettings();dialog.returnValue='save';dialog.onclose();check(submitted && context.opening,'save uses existing submit validation');
  context.closeSettings();dialog.returnValue='discard';dialog.onclose();check(!context.opening && !element('apiKey').value,'discard clears credential field');
  // Exercise the real request timeout branch without waiting eight seconds.
  let timeout, timeoutMs;
  const transport = vm.createContext({ native: true, pending: new Map(), sequence: 0,
    chrome: { webview: { postMessage() {} } },
    setTimeout(fn, ms) { timeout = fn; timeoutMs = ms; return 1; }, clearTimeout() {} });
  vm.runInContext(section('  function request(', '  function loadImage('), transport);
  const reply = section('    const task = pending.get(message.id);', '\n  });');
  vm.runInContext('function receive(message) { ' + reply + '\n}', transport);
  for (const command of ['init', 'settings-read']) {
    const outcome = transport.request(command).catch(error => error);
    check(timeoutMs === 8000, command + ' has a bounded eight-second deadline');
    timeout(); const error = await outcome;
    check(error && typeof error.message === 'string' && transport.pending.size === 0, command + ' timeout drops its pending response handler');
  }
  const current = transport.request('settings-read');
  transport.receive({ id: '1', ok: true, value: { settings: { imageModel: 'expired-init' } } });
  transport.receive({ id: '2', ok: true, value: { settings: { imageModel: 'expired-read' } } });
  check(transport.pending.size === 1, 'real reply handler ignores expired init/read IDs while a fresh read is pending');
  transport.receive({ id: '3', ok: true, value: { settings: { imageModel: 'fresh-read' } } });
  const fresh = await current;
  check(fresh.settings.imageModel === 'fresh-read' && transport.pending.size === 0,
    'only the fresh read response resolves the recovery request');
  console.log('Checks: ' + checks + '; console lifecycle only, not real FillBar/PS acceptance.');
})().catch(error => { console.error(error); process.exitCode = 1; });
