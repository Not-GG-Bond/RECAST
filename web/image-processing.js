
'use strict';
(() => {
  const processor = createImageNormalizer({ native: true, request: async (command, data) => {
    if (command !== 'normalized') throw new Error('Unexpected image-processing command');
    chrome.webview.postMessage({ command, data });
    return true;
  }});
  chrome.webview.addEventListener('message', ({ data }) => {
    if (data.cancelNormalizationId) processor.cancel(data.cancelNormalizationId);
    else if (data.normalizeId) processor.normalize(data);
  });
  addEventListener('pagehide', () => processor.cancelAll());
  chrome.webview.postMessage({ command: 'image-processing-ready', protocol: 1 });
})();
