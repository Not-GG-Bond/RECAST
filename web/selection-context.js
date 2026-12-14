(function(root) {
  'use strict';

  function sourceSize(image) {
    const width = Number(image && (image.naturalWidth || image.width));
    const height = Number(image && (image.naturalHeight || image.height));
    if (!Number.isSafeInteger(width) || !Number.isSafeInteger(height) || width < 1 || height < 1 || width * height > 64e6) throw new RangeError('Invalid source image dimensions.');
    return { width, height };
  }

  function outputSize(width, height, minimum = 768, maximum = 1536) {
    if (!Number.isSafeInteger(width) || !Number.isSafeInteger(height) || width < 1 || height < 1 || width * height > 64e6 ||
        !Number.isSafeInteger(minimum) || !Number.isSafeInteger(maximum) || minimum < 1 || maximum < minimum) throw new RangeError('Invalid selection context output size.');
    const edge = Math.max(width, height);
    const scale = edge < minimum ? minimum / edge : edge > maximum ? maximum / edge : 1;
    return { width: Math.max(1, Math.round(width * scale)), height: Math.max(1, Math.round(height * scale)) };
  }

  const api = { sourceSize, outputSize };
  if (typeof module !== 'undefined' && module.exports) module.exports = api; else root.selectionContext = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
