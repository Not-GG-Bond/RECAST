'use strict';
(async () => { try {
  const send = (command, extra = {}) => chrome.webview.postMessage({ command, ...extra });
  const check = (ok, text) => { if (!ok) throw Error(text); send('test-pass', { text }); };
  const size = 2048, canvas = Object.assign(document.createElement('canvas'), { width: size, height: size }), context = canvas.getContext('2d');
  const rgba = context.createImageData(size, size);
  for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
    const i = (y * size + x) * 4;
    rgba.data[i] = 120 + Math.round(35 * Math.sin(x / 8)); rgba.data[i + 1] = 125 + Math.round(25 * Math.cos(y / 9)); rgba.data[i + 2] = 100 + Math.round(30 * Math.sin((x + y) / 11)); rgba.data[i + 3] = 255;
  }
  context.putImageData(rgba, 0, 0); const source = canvas.toDataURL(); canvas.width = 0;
  const RealWorker = Worker, realPost = chrome.webview.postMessage.bind(chrome.webview);
  let terminated = 0, foreground = 0, cancelEpoch = 0, cancelPhase, received = [];
  const originalCompose = composePatch;
  composePatch = async (...args) => { foreground++; return originalCompose(...args); };
  globalThis.Worker = function (url, options) {
    const worker = new RealWorker(url, options);
    if (url === 'patch-compose-worker.js') { const terminate = worker.terminate.bind(worker); worker.terminate = () => { terminated++; return terminate(); }; }
    return worker;
  };
  chrome.webview.postMessage = message => {
    if (message.command === 'normalize-trace' && message.data.normalizeId === 'offscreen-real-stop') {
      received.push(message.data.phase);
      if (!cancelEpoch && message.data.phase === 'preset-ready') {
        cancelPhase = message.data.phase; cancelEpoch = performance.now();
        realPost({ command: 'test-compose', data: { cancelNormalizationId: 'offscreen-real-stop' } });
      }
    }
    return realPost(message);
  };
  const done = new Promise(resolve => {
    const on = event => { if (event.data.testNormalized?.normalizeId === 'offscreen-real-stop') { chrome.webview.removeEventListener('message', on); resolve(event.data.testNormalized); } };
    chrome.webview.addEventListener('message', on);
  });
  send('test-compose', { data: { normalizeId: 'offscreen-real-stop', operation: 'compose', images: [source], reference: source, width: size, height: size, fullImage: true, plan: { width: size, height: size, paddedWidth: size, paddedHeight: size, left: 0, top: 0, applyUserPreset: true, colorMatchIntent: 'preserve-original' } } });
  const result = await done, latencyMs = performance.now() - cancelEpoch;
  check(cancelEpoch > 0 && received.includes('image-loaded') && received.includes('preset-ready'), 'Stop delivered during actual worker processing after real decode and LUT load');
  check(result.cancelled === true && !result.images, 'actual worker Stop acknowledges cancellation without a final image');
  check(terminated === 1 && foreground === 0, 'actual busy worker terminated once with no foreground fallback');
  await new Promise(resolve => setTimeout(resolve, 100));
  check(!received.includes('post-normalized') && !received.includes('patch-composed'), 'cancelled real worker never delivers a late success');
  globalThis.Worker = RealWorker; composePatch = originalCompose;
  send('test-save-json', { name: 'responsiveness-' + moveMaskFixtures.label + '-stop.json', value: { boundary: 'Actual app cancel message + actual busy worker and Canvas; hidden desktop; no PS/provider/input.', size, cancelPhase, latencyMs, terminated, foreground, resultCancelled: result.cancelled, received } });
  send('test-complete');
} catch (error) { chrome.webview.postMessage({ command: 'test-error', error: error.stack || String(error) }); } })();
