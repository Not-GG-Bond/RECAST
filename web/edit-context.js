(function(root) {
  'use strict';
  const maximumPixels = 64000000;
  const defaultOverlap = .1;
  const edgeNames = ['left', 'right', 'top', 'bottom'];
  function empty(reason) {
    return { isEdgeFill: false, bounds: null, edges: { left: false, right: false, top: false, bottom: false }, directions: [], protectedPixels: 0, reason };
  }
  function bytePixels(value, length) {
    return value != null && ArrayBuffer.isView(value) && value.BYTES_PER_ELEMENT === 1 && value.length === length;
  }
  function validSize(width, height) {
    return Number.isSafeInteger(width) && Number.isSafeInteger(height) && width > 0 && height > 0 && width <= 32767 && height <= 32767 && width * height <= maximumPixels;
  }
  // Only two bounding boxes and a count are needed for edge detection. Keep
  // strips in their original pixel coordinates without retaining their bytes.
  function createAnalyzer(width, height) {
    let failure = validSize(width, height) ? '' : 'invalid-size', nextRow = 0;
    let left = width, top = height, right = 0, bottom = 0, count = 0;
    let maskLeft = width, maskTop = height, maskRight = 0, maskBottom = 0;
    function addRows(source, mask, startY) {
      if (failure) return;
      const rows = source && source.length / (width * 4);
      if (startY !== nextRow || !Number.isInteger(rows) || rows < 1 || startY + rows > height || !bytePixels(source, width * rows * 4) || !bytePixels(mask, width * rows * 4)) { failure = 'invalid-pixels'; return; }
      for (let row = 0; row < rows; row++) for (let x = 0; x < width; x++) {
        const at = (row * width + x) * 4 + 3, y = startY + row;
        if (mask[at] <= 250) continue;
        maskLeft = Math.min(maskLeft, x); maskTop = Math.min(maskTop, y); maskRight = Math.max(maskRight, x + 1); maskBottom = Math.max(maskBottom, y + 1);
        if (source[at] <= 250) continue;
        left = Math.min(left, x); top = Math.min(top, y); right = Math.max(right, x + 1); bottom = Math.max(bottom, y + 1); count++;
      }
      nextRow += rows;
    }
    function finish() {
      if (failure || nextRow !== height) return empty(failure || 'incomplete-rows');
      if (count < 4 || right - left < 2 || bottom - top < 2) return empty('no-protected-context');
      const bounds = { left, top, right, bottom };
      const edges = { left: left > 0 && maskLeft >= left, right: right < width && maskRight <= right, top: top > 0 && maskTop >= top, bottom: bottom < height && maskBottom <= bottom };
      const directions = edgeNames.filter(name => edges[name]);
      return { isEdgeFill: directions.length > 0, bounds, edges, directions, protectedPixels: count, reason: directions.length ? '' : 'not-edge-strips' };
    }
    return { addRows, finish };
  }
  function inspect(source, mask, width, height) {
    if (!Number.isSafeInteger(width) || !Number.isSafeInteger(height) || width < 1 || height < 1 || width > 32767 || height > 32767 || width * height > maximumPixels) return empty('invalid-size');
    if (!bytePixels(source, width * height * 4) || !bytePixels(mask, width * height * 4)) return empty('invalid-pixels');
    let left = width, top = height, right = 0, bottom = 0, count = 0;
    const first = new Int32Array(height), last = new Int32Array(height); first.fill(-1); last.fill(-1);
    // Transparent RGB often contains black, white or a previous preview matte.
    // Only actual opaque, protected source pixels may supply scene context.
    for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) {
      const at = (y * width + x) * 4 + 3;
      if (source[at] <= 250 || mask[at] <= 250) continue;
      if (first[y] < 0) first[y] = x; last[y] = x;
      left = Math.min(left, x); top = Math.min(top, y); right = Math.max(right, x + 1); bottom = Math.max(bottom, y + 1); count++;
    }
    if (count < 4 || right - left < 2 || bottom - top < 2) return empty('no-protected-context');
    const bounds = { left, top, right, bottom };
    const edges = { left: left > 0, right: right < width, top: top > 0, bottom: bottom < height };
    // Require a complete editable side strip. A local selection touching one
    // corner must not turn a normal interior edit into an outpaint operation.
    for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) {
      if (mask[(y * width + x) * 4 + 3] <= 250) continue;
      if (x < left) edges.left = false;
      if (x >= right) edges.right = false;
      if (y < top) edges.top = false;
      if (y >= bottom) edges.bottom = false;
    }
    const directions = edgeNames.filter(name => edges[name]);
    return { isEdgeFill: directions.length > 0, bounds, edges, directions, protectedPixels: count, reason: directions.length ? '' : 'not-edge-strips', first, last };
  }
  function publicAnalysis(value) {
    const { first, last, ...result } = value; return result;
  }
  function analyze(source, mask, width, height) { return publicAnalysis(inspect(source, mask, width, height)); }
  function overlap(mask, width, height, analysis, fraction = defaultOverlap) {
    if (typeof fraction !== 'number' || !Number.isFinite(fraction) || fraction <= 0 || fraction > .18) throw new RangeError('Overlap fraction must be greater than zero and at most 0.18.');
    if (!Number.isSafeInteger(width) || !Number.isSafeInteger(height) || width < 1 || height < 1 || width > 32767 || height > 32767 || width * height > maximumPixels || !bytePixels(mask, width * height * 4)) return mask;
    return overlapRows(new Uint8ClampedArray(mask), width, height, 0, analysis, fraction);
  }
  // Mutate only this strip; the feather still uses the full-size source bounds.
  function overlapRows(pixels, width, height, startY, analysis, fraction = defaultOverlap) {
    if (typeof fraction !== 'number' || !Number.isFinite(fraction) || fraction <= 0 || fraction > .18) throw new RangeError('Overlap fraction must be greater than zero and at most 0.18.');
    const rows = pixels && pixels.length / (width * 4);
    if (!validSize(width, height) || !Number.isInteger(startY) || startY < 0 || !Number.isInteger(rows) || rows < 1 || startY + rows > height || !bytePixels(pixels, width * rows * 4)) return pixels;
    const bounds = analysis && analysis.bounds, edges = analysis && analysis.edges;
    if (!analysis || !analysis.isEdgeFill || !bounds || !edges) return pixels;
    const { left, top, right, bottom } = bounds;
    if (![left, top, right, bottom].every(Number.isSafeInteger) || left < 0 || top < 0 || right > width || bottom > height || right <= left || bottom <= top) return pixels;
    const insetX = Math.max(1, (right - left) * fraction), insetY = Math.max(1, (bottom - top) * fraction);
    for (let y = Math.max(top, startY); y < Math.min(bottom, startY + rows); y++) for (let x = left; x < right; x++) {
      let t = 1;
      if (edges.left === true && left > 0) t = Math.min(t, (x - left) / insetX);
      if (edges.right === true && right < width) t = Math.min(t, (right - 1 - x) / insetX);
      if (edges.top === true && top > 0) t = Math.min(t, (y - top) / insetY);
      if (edges.bottom === true && bottom < height) t = Math.min(t, (bottom - 1 - y) / insetY);
      if (t >= 1) continue;
      // Match the captured outpaint rim: three quarters fully editable,
      // then smoothstep to exact protection at the new inner boundary.
      t = Math.max(0, (t - .75) / .25); t = t * t * (3 - 2 * t);
      const at = ((y - startY) * width + x) * 4 + 3;
      pixels[at] = Math.min(pixels[at], Math.round(255 * t));
    }
    return pixels;
  }
  function prefill(source, mask, width, height) {
    const analysis = inspect(source, mask, width, height), result = publicAnalysis(analysis);
    if (!analysis.isEdgeFill) return { ...result, pixels: source, changedPixels: 0 };
    const pixels = new Uint8ClampedArray(source), { bounds, edges, first, last } = analysis;
    const trusted = at => source[at + 3] > 250 && mask[at + 3] > 250;
    const editable = (x, y, at) => mask[at + 3] <= 250 && ((edges.left && x < bounds.left) || (edges.right && x >= bounds.right) || (edges.top && y < bounds.top) || (edges.bottom && y >= bounds.bottom));
    function copy(at, from) { for (let channel = 0; channel < 4; channel++) pixels[at + channel] = source[from + channel]; }
    // Horizontal nearest context preserves row coordinates, such as a water
    // line or a background's vertical illumination gradient. All reads remain
    // from the original source; a prefilled pixel never becomes a new fact.
    for (let y = 0; y < height; y++) {
      let donor = -1;
      for (let x = 0; x < width; x++) {
        const at = (y * width + x) * 4;
        if (trusted(at)) donor = at; else if (donor >= 0 && editable(x, y, at)) copy(at, donor);
      }
      donor = -1;
      for (let x = width - 1; x >= 0; x--) {
        const at = (y * width + x) * 4;
        if (trusted(at)) donor = at; else if (donor >= 0 && editable(x, y, at)) copy(at, donor);
      }
    }
    function rowOrigin(x, y, at) {
      if (trusted(at)) return at;
      // Corner extension uses the original row endpoint's coordinates, not
      // copied RGB. This needs only two height-sized arrays, not a pixel map.
      if (first[y] < 0) return -1;
      if (edges.left && x < bounds.left) return (y * width + first[y]) * 4;
      if (edges.right && x >= bounds.right) return (y * width + last[y]) * 4;
      return -1;
    }
    for (let x = 0; x < width; x++) {
      let donor = -1;
      for (let y = 0; y < height; y++) {
        const at = (y * width + x) * 4, origin = rowOrigin(x, y, at);
        if (origin >= 0) donor = origin; else if (donor >= 0 && editable(x, y, at)) copy(at, donor);
      }
      donor = -1;
      for (let y = height - 1; y >= 0; y--) {
        const at = (y * width + x) * 4, origin = rowOrigin(x, y, at);
        if (origin >= 0) donor = origin; else if (donor >= 0 && editable(x, y, at)) copy(at, donor);
      }
    }
    let changedPixels = 0;
    for (let at = 0; at < pixels.length; at += 4) if (pixels[at] !== source[at] || pixels[at + 1] !== source[at + 1] || pixels[at + 2] !== source[at + 2] || pixels[at + 3] !== source[at + 3]) changedPixels++;
    return { ...result, pixels, changedPixels };
  }
  const api = { analyze, createAnalyzer, overlap, overlapRows, prefill, defaultOverlap };
  if (typeof module !== 'undefined' && module.exports) module.exports = api; else root.editContext = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
