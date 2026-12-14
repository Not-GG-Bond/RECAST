(function(root) {
  'use strict';
  // Inverse alpha: 255 protects the source, 0 accepts the generated result.
  // Preserve every selected pixel and add only a soft overlap OUTSIDE it.
  // The model edits a larger, solid region. Its mask boundary must never be
  // the same boundary we blend back into the document: visual-guide models
  // can paint the guide's gray rim as a real outline or cutout.
  // This is deliberately separate from outpainting, whose overlap goes into
  // the existing picture because its selected region is the new blank canvas.
  function prepare(alpha, width, height, fraction = .1, generationAlpha = null, preserveBoundary = false) {
    if (!(alpha instanceof Uint8Array) || !Number.isSafeInteger(width) || !Number.isSafeInteger(height) || width < 1 || height < 1 || width * height > 64000000 || alpha.length !== width * height) throw new RangeError('Invalid selection mask dimensions.');
    if (!Number.isFinite(fraction) || fraction <= 0 || fraction > .1) throw new RangeError('Invalid selection transition fraction.');
    if (generationAlpha !== null && (!(generationAlpha instanceof Uint8Array) || generationAlpha.length !== alpha.length || generationAlpha === alpha)) throw new RangeError('Invalid generation mask.');
    if (generationAlpha) generationAlpha.fill(255);
    let left = width, top = height, right = 0, bottom = 0, selected = 0, fullySelected = 0;
    for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) if (alpha[y * width + x] < 255) {
      selected++; if (alpha[y * width + x] === 0) fullySelected++;
      left = Math.min(left, x); top = Math.min(top, y); right = Math.max(right, x + 1); bottom = Math.max(bottom, y + 1);
    }
    if (!selected) throw new Error('选区没有可编辑像素，请重新框选。');
    const bounds = { left, top, right, bottom };
    const hardRectangle = fullySelected === (right - left) * (bottom - top);
    if (selected === alpha.length) { if (generationAlpha) generationAlpha.fill(0); return { fraction, band: 0, generationBand: 0, selectedPixels: selected, overlapPixels: 0, bounds, hardRectangle }; }
    const band = Math.min(80, Math.max(1, Math.min(right - left, bottom - top) * fraction));
    // Work only around the selection. Captures already include surrounding
    // source context, so coordinates and document bounds stay unchanged.
    const generationBand = generationAlpha ? Math.min(160, band * 2 + 2) : band;
    const pad = Math.ceil(generationBand), x0 = Math.max(0, left - pad), y0 = Math.max(0, top - pad);
    const x1 = Math.min(width, right + pad), y1 = Math.min(height, bottom + pad);
    const w = x1 - x0, h = y1 - y0, limit = Math.ceil(generationBand * 3) + 4;
    const distances = limit < 255 ? new Uint8Array(w * h) : new Uint16Array(w * h); distances.fill(limit);
    // Existing soft edges seed the distance at their current coverage rather
    // than as fully selected pixels. Otherwise a 1% selected edge would grow
    // a nearly opaque ring outside an already feathered selection.
    const seeds = new Uint8Array(256);
    for (let a = 0; a < 255; a++) {
      const t = .5 - Math.sin(Math.asin(1 - 2 * a / 255) / 3);
      seeds[a] = Math.round(t * 3 * band);
    }
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
      const a = alpha[(y + y0) * width + x + x0];
      if (a < 255) distances[y * w + x] = seeds[a];
    }
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
      const p = y * w + x; let d = distances[p];
      if (x) d = Math.min(d, distances[p - 1] + 3);
      if (y) { d = Math.min(d, distances[p - w] + 3); if (x) d = Math.min(d, distances[p - w - 1] + 4); if (x + 1 < w) d = Math.min(d, distances[p - w + 1] + 4); }
      distances[p] = d;
    }
    for (let y = h - 1; y >= 0; y--) for (let x = w - 1; x >= 0; x--) {
      const p = y * w + x; let d = distances[p];
      if (x + 1 < w) d = Math.min(d, distances[p + 1] + 3);
      if (y + 1 < h) { d = Math.min(d, distances[p + w] + 3); if (x) d = Math.min(d, distances[p + w - 1] + 4); if (x + 1 < w) d = Math.min(d, distances[p + w + 1] + 4); }
      distances[p] = d;
    }
    let overlapPixels = 0;
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
      const at = (y + y0) * width + x + x0;
      if (generationAlpha && (alpha[at] < 255 || distances[y * w + x] < generationBand * 3)) generationAlpha[at] = 0;
      if (alpha[at] < 255 || preserveBoundary) continue;
      const t = Math.min(1, distances[y * w + x] / (3 * band));
      const value = Math.round(255 * t * t * (3 - 2 * t));
      if (value < 255) { alpha[at] = value; overlapPixels++; }
    }
    return { fraction, band: preserveBoundary ? 0 : band, contextBand: band, generationBand, selectedPixels: selected, overlapPixels, bounds, hardRectangle, exactBoundary: preserveBoundary };
  }
  const api = { prepare };
  if (typeof module !== 'undefined' && module.exports) module.exports = api; else root.selectionTransition = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
