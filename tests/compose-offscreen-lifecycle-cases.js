'use strict';
(async () => { try {
  const send = (command, extra = {}) => chrome.webview.postMessage({ command, ...extra });
  const check = (ok, text) => { if (!ok) throw Error(text); send('test-pass', { text }); };
  const report = { boundary: 'Actual app normalize/cancel messages + hidden WebView Canvas; infrastructure faults injected; no PS/provider/clipboard/input.', cases: [] };
  const RealWorker = Worker, realTimeout = setTimeout, realCompose = composePatch;
  let foreground = 0, constructed = [], mode = 'real', onCreated;
  composePatch = async (...args) => { foreground++; return realCompose(...args); };
  const sourceCanvas = Object.assign(document.createElement('canvas'), { width: 96, height: 64 });
  const cx = sourceCanvas.getContext('2d'); cx.fillStyle = '#9c4270'; cx.fillRect(0, 0, 96, 64); cx.fillStyle = '#48627b'; cx.fillRect(12, 18, 40, 24);
  const source = sourceCanvas.toDataURL(), plan = { width: 96, height: 64, paddedWidth: 96, paddedHeight: 64, left: 0, top: 0, applyUserPreset: false, colorMatchIntent: 'creative-lighting' };
  const image = new Image(); await new Promise((resolve, reject) => { image.onload = resolve; image.onerror = reject; image.src = source; });
  const expected = (await realCompose(image, null, null, plan, { fullImage: true })).image;
  let serial = 0, traceEvents = [], replies = [];
  const post = chrome.webview.postMessage.bind(chrome.webview);
  chrome.webview.postMessage = message => { if (message.command === 'normalize-trace') traceEvents.push(message.data); if (message.command === 'normalized') replies.push(message.data); return post(message); };
  globalThis.Worker = function (url, options) {
    if (url !== 'patch-compose-worker.js' || mode === 'real') return new RealWorker(url, options);
    if (mode === 'construction') throw Error('injected worker construction failure');
    const selected = mode;
    if (selected === 'first-hangs') mode = 'real';
    const worker = { terminated: 0, terminate() { this.terminated++; }, postMessage() {
      if (selected === 'post') throw Error('injected post failure');
      if (['hang', 'first-hangs', 'timeout'].includes(selected)) { onCreated?.(); return; }
      realTimeout(() => {
        if (selected === 'load') worker.onerror?.({ preventDefault() {} });
        else if (selected === 'message') worker.onmessageerror?.({});
        else if (selected === 'algorithm') worker.onmessage?.({ data: { type: 'error', error: 'injected worker processing failure' } });
        else worker.onmessage?.({ data: { type: 'complete', result: { image: expected } } });
      }, 0);
    } };
    constructed.push(worker); return worker;
  };
  function start(extra = {}) {
    const id = 'offscreen-lifecycle-' + (++serial);
    const done = new Promise(resolve => {
      const on = event => { if (event.data.testNormalized?.normalizeId === id) { chrome.webview.removeEventListener('message', on); resolve(event.data.testNormalized); } };
      chrome.webview.addEventListener('message', on);
    });
    send('test-compose', { data: { normalizeId: id, operation: 'compose', images: [source], width: 96, height: 64, fullImage: true, plan, ...extra } });
    return { id, done };
  }
  function clean(worker) { return worker.terminated === 1 && worker.onmessage === null && worker.onerror === null && worker.onmessageerror === null; }
  const first = await start().done;
  check(!first.error && first.images[0] === expected && foreground === 0, 'actual normalizer uses worker and preserves PNG');
  check(first.width === 96 && first.height === 64 && traceEvents.some(e => e.phase === 'image-loaded' && e.width === 96 && e.height === 64 && e.path === 'offscreen'), 'native dimensions and image-loaded trace come from decoded image');
  for (const fault of ['construction', 'load', 'post', 'message', 'malformed', 'algorithm', 'timeout']) {
    mode = fault; foreground = 0; const before = constructed.length;
    if (fault === 'timeout') globalThis.setTimeout = (fn, ms, ...args) => realTimeout(fn, ms === patchComposeWorkerTimeout ? 5 : ms, ...args);
    const result = await start().done; globalThis.setTimeout = realTimeout;
    check(!result.error && result.images[0] === expected && foreground === 1, fault + ': actual normalized reply uses identical foreground algorithm once');
    check(constructed.slice(before).every(clean), fault + ': worker handlers/timer lifetime retired');
    report.cases.push({ fault, pngEqual: true, foregroundCalls: foreground });
  }
  mode = 'real'; foreground = 0;
  const offscreenDescriptor = Object.getOwnPropertyDescriptor(globalThis, 'OffscreenCanvas');
  Object.defineProperty(globalThis, 'OffscreenCanvas', { configurable: true, value: undefined });
  const unsupported = await start().done; Object.defineProperty(globalThis, 'OffscreenCanvas', offscreenDescriptor);
  check(!unsupported.error && unsupported.images[0] === expected && foreground === 1, 'unsupported OffscreenCanvas keeps original composition');
  const cancelled = new AbortController(); cancelled.abort(); foreground = 0; const beforeCancelled = constructed.length;
  let aborted = false; try { await composePatchSource(source, null, null, plan, { fullImage: true, signal: cancelled.signal }); } catch (error) { aborted = error.name === 'AbortError'; }
  check(aborted && foreground === 0 && constructed.length === beforeCancelled, 'already stopped work starts neither worker nor fallback');
  mode = 'hang'; foreground = 0;
  const created = new Promise(resolve => { onCreated = resolve; });
  const stopped = start(); await created; onCreated = null;
  const retired = constructed.at(-1), lateMessage = retired.onmessage;
  send('test-compose', { data: { cancelNormalizationId: stopped.id } });
  const stoppedResult = await stopped.done;
  check(stoppedResult.cancelled === true && !stoppedResult.images && foreground === 0 && clean(retired), 'host cancel message terminates only this worker without fallback or result');
  lateMessage({ data: { type: 'complete', result: { image: expected, width: 96, height: 64, correction: {} } } });
  await new Promise(resolve => realTimeout(resolve, 10));
  check(replies.filter(r => r.normalizeId === stopped.id).length === 1, 'late reply after Stop cannot deliver another result');
  mode = 'first-hangs'; foreground = 0;
  const parallelCreated = new Promise(resolve => { onCreated = resolve; });
  const old = start(); await parallelCreated; onCreated = null;
  const next = start(); send('test-compose', { data: { cancelNormalizationId: old.id } });
  const [oldResult, nextResult] = await Promise.all([old.done, next.done]);
  check(oldResult.cancelled === true && !nextResult.error && nextResult.images[0] === expected && foreground === 0, 'cancelled result does not stop independent normalization');
  mode = 'real'; foreground = 0;
  const prepare = await start({ operation: 'prepare' }).done;
  check(!prepare.error && foreground === 0, 'prepare still uses original preparation branch');
  const recovered = await start().done;
  check(!recovered.error && recovered.images[0] === expected && foreground === 0, 'normalizer remains usable after faults and cancellation');
  check(constructed.every(clean), 'all injected workers retired exactly once');
  globalThis.Worker = RealWorker; composePatch = realCompose; globalThis.setTimeout = realTimeout;
  send('test-save-json', { name: 'responsiveness-' + moveMaskFixtures.label + '-lifecycle.json', value: report }); send('test-complete');
} catch (error) { chrome.webview.postMessage({ command: 'test-error', error: error.stack || String(error) }); } })();
