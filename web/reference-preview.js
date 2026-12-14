'use strict';
// Preview never inserts a mention, rewrites a prompt or changes image order.
function createReferencePreview({ input, resolve, open, onError }) {
  let saved = null, opening = false;
  document.addEventListener('pointerdown', event => {
    if (!resolve(event.target)) return;
    saved = document.activeElement === input ? { value: input.value, start: input.selectionStart, end: input.selectionEnd } : null;
  }, true);
  document.addEventListener('dblclick', async event => {
    const image = resolve(event.target); if (!image) return;
    event.preventDefault(); event.stopPropagation(); if (opening) return;
    opening = true; const caret = saved;
    try { await open(image); }
    catch (error) { onError(error.message); }
    finally {
      opening = false;
      if (caret && input.value === caret.value && document.activeElement === input) input.setSelectionRange(caret.start, caret.end);
    }
  }, true);
}
