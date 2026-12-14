(function(root) {
  'use strict';
  function applySelectionAlpha(pixels, mask) {
    if (pixels.length !== mask.length || pixels.length % 4) throw new Error('蒙版与图像尺寸不同。');
    for (let i = 3; i < pixels.length; i += 4) pixels[i] = Math.round(pixels[i] * (255 - mask[i]) / 255);
    return pixels;
  }
  // A capped chamfer distance keeps the work linear and uses one byte per
  // native pixel. It never changes the saved Photoshop selection.
  function edgeDistances(mask, width, height, expand) {
    const alphaOnly = mask.length === width * height;
    if (!alphaOnly && mask.length !== width * height * 4) throw new Error('蒙版与图像尺寸不同。');
    const d = new Uint8Array(width * height);
    // For outpaint, grow only from genuine blank canvas. A translucent shadow
    // or object inside the source is not a new canvas edge.
    for (let i = 0; i < d.length; i++) d[i] = (alphaOnly ? mask[i] < 255 : expand ? mask[i * 4 + 3] < 5 : mask[i * 4 + 3] > 250) ? 0 : 255;
    for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) {
      const i = y * width + x; let n = d[i];
      if (x) n = Math.min(n, d[i - 1] + 3);
      if (y) { n = Math.min(n, d[i - width] + 3); if (x) n = Math.min(n, d[i - width - 1] + 4); if (x + 1 < width) n = Math.min(n, d[i - width + 1] + 4); }
      d[i] = n;
    }
    for (let y = height - 1; y >= 0; y--) for (let x = width - 1; x >= 0; x--) {
      const i = y * width + x; let n = d[i];
      if (x + 1 < width) n = Math.min(n, d[i + 1] + 3);
      if (y + 1 < height) { n = Math.min(n, d[i + width] + 3); if (x) n = Math.min(n, d[i + width - 1] + 4); if (x + 1 < width) n = Math.min(n, d[i + width + 1] + 4); }
      d[i] = n;
    }
    return d;
  }
  function featherInward(mask, width, height, band) {
    if (!Number.isFinite(band) || band <= 0) return false;
    band = Math.min(80, band);
    const distances = edgeDistances(mask, width, height, false);
    let changed = false;
    for (let p = 0; p < distances.length; p++) {
      const i = p * 4 + 3, alpha = mask[i];
      if (alpha === 255 || distances[p] === 255) continue;
      const t = Math.min(1, Math.max(0, (distances[p] / 3 - .5) / band));
      const coverage = Math.round((255 - alpha) * t * t * (3 - 2 * t));
      const next = 255 - coverage;
      if (next !== alpha) { mask[i] = next; changed = true; }
    }
    return changed;
  }
  function blendEdge(pixels, mask, reference, distances, offset, band, expand, plateau = 0) {
    // Color blending is disabled. Only transparent outpaint needs additional
    // alpha coverage; neither mode changes the generated RGB channels.
    if (!expand) return false;
    if (expand) {
      // A small fully covered inner rim survives Photoshop's downsampling
      // footprint at the original canvas edge. Keep the total native reach
      // below the Uint8 chamfer sentinel (255 / 3), including the seed pixel.
      plateau = Math.min(20, Math.max(0, plateau));
      band = Math.min(band, 80 - plateau);
    } else plateau = 0;
    let changed = false;
    for (let local = 0; local < reference.length; local += 4) {
      const i = offset * 4 + local, at = i / 4, distance = distances[at];
      if ((!distance && !expand) || distance === 255 || !pixels[i + 3]) continue;
      const t = Math.min(1, Math.max(0, (distance / 3 - 1 - plateau) / band)), weight = 1 - t * t * (3 - 2 * t);
      if (expand) {
        // A complementary alpha over a half-transparent source only covers
        // 75% of the canvas. New canvas must stay fully covered; the transition
        // belongs inside the already opaque source instead.
        if (t >= 1) continue;
        const coverage = reference[local + 3] < 255 ? 1 : weight;
        const alpha = Math.min(mask[i + 3], Math.round(255 * (1 - coverage)));
        if (alpha !== mask[i + 3]) { mask[i + 3] = alpha; changed = true; }
      }
    }
    return changed;
  }
  applySelectionAlpha.edgeDistances = edgeDistances;
  applySelectionAlpha.featherInward = featherInward;
  applySelectionAlpha.blendEdge = blendEdge;
  if (typeof module !== 'undefined' && module.exports) module.exports = applySelectionAlpha;
  else root.applySelectionAlpha = applySelectionAlpha;
})(typeof globalThis !== 'undefined' ? globalThis : this);
