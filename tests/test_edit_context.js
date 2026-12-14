'use strict';
const assert = require('node:assert/strict');
const context = require('../web/edit-context');
function fixture(width, height, background = [255, 255, 255, 255]) {
  const source = new Uint8ClampedArray(width * height * 4), mask = new Uint8ClampedArray(source.length);
  for (let at = 0; at < source.length; at += 4) source.set(background, at);
  return { source, mask, width, height };
}
function rectangle(f, left, top, right, bottom, paint = (x, y) => [20 + x, 40 + y, 60, 255]) {
  for (let y = top; y < bottom; y++) for (let x = left; x < right; x++) {
    const at = (y * f.width + x) * 4; f.source.set(paint(x, y), at); f.mask[at + 3] = 255;
  }
}
function run(f) { return context.prefill(f.source, f.mask, f.width, f.height); }
function pixel(f, pixels, x, y) { const at = (y * f.width + x) * 4; return Array.from(pixels.slice(at, at + 4)); }
{
  const f = fixture(12, 8); rectangle(f, 3, 0, 9, 8, (x, y) => y < 4 ? [30 + y, 60, 90, 255] : [130 + y, 160, 190, 255]);
  const before = f.source.slice(), savedMask = f.mask.slice(), result = run(f);
  assert.equal(result.isEdgeFill, true); assert.deepEqual(result.directions, ['left', 'right']);
  assert.deepEqual(result.bounds, { left: 3, top: 0, right: 9, bottom: 8 }); assert.equal(result.changedPixels, 48);
  for (let y = 0; y < f.height; y++) for (let x = 0; x < f.width; x++) assert.deepEqual(pixel(f, result.pixels, x, y), pixel(f, before, Math.max(3, Math.min(8, x)), y), 'side prefill moved the water line or retained a white margin');
  assert.deepEqual(f.source, before); assert.deepEqual(f.mask, savedMask);
  console.log('PASS: white side margins use same-row scene context, preserve the water line and never mutate input or mask');
}
{
  for (const side of ['left', 'right', 'top', 'bottom']) {
    const f = fixture(9, 7, [128, 128, 128, 255]);
    const b = side === 'left' ? [2, 0, 9, 7] : side === 'right' ? [0, 0, 7, 7] : side === 'top' ? [0, 2, 9, 7] : [0, 0, 9, 5];
    rectangle(f, ...b); const result = run(f);
    assert.deepEqual(result.directions, [side]);
    for (let y = 0; y < f.height; y++) for (let x = 0; x < f.width; x++) assert.deepEqual(pixel(f, result.pixels, x, y), pixel(f, f.source, Math.max(b[0], Math.min(b[2] - 1, x)), Math.max(b[1], Math.min(b[3] - 1, y))), side + ' changed a protected pixel or retained the gray matte');
  }
  console.log('PASS: independent left, right, top and bottom strips extend original context without gray placeholders');
}
{
  const f = fixture(10, 9, [128, 128, 128, 0]); rectangle(f, 2, 2, 8, 7);
  const result = run(f); assert.deepEqual(result.directions, ['left', 'right', 'top', 'bottom']);
  for (let y = 0; y < f.height; y++) for (let x = 0; x < f.width; x++) assert.deepEqual(pixel(f, result.pixels, x, y), pixel(f, f.source, Math.max(2, Math.min(7, x)), Math.max(2, Math.min(6, y))), 'transparent outer fill copied its hidden matte or moved the source');
  console.log('PASS: transparent four-sided expansion and corners use original opaque context, with fixed source coordinates');
}
{
  const f = fixture(10, 8); rectangle(f, 0, 0, 10, 8);
  for (let y = 2; y < 6; y++) for (let x = 3; x < 7; x++) f.mask[(y * f.width + x) * 4 + 3] = 0;
  const result = run(f); assert.equal(result.isEdgeFill, false); assert.strictEqual(result.pixels, f.source);
  // A local edit touching just one side still has protected context above and below it.
  for (let y = 2; y < 6; y++) for (let x = 0; x < 3; x++) f.mask[(y * f.width + x) * 4 + 3] = 0;
  assert.equal(run(f).isEdgeFill, false);
  console.log('PASS: interior selections and local edge-touching edits do not trigger the outpaint preparation');
}
{
  const f = fixture(10, 8, [255, 255, 255, 0]); rectangle(f, 3, 0, 7, 8);
  // Explicitly protected transparent pixels may not supply white hidden RGB,
  // and must remain unchanged even though they cannot serve as context.
  const at = (4 * f.width + 1) * 4; f.mask[at + 3] = 255;
  const result = run(f); assert.deepEqual(result.directions, ['right']); assert.deepEqual(result.bounds, { left: 3, top: 0, right: 7, bottom: 8 });
  assert.deepEqual(pixel(f, result.pixels, 1, 4), [255, 255, 255, 0]);
  for (let y = 0; y < f.height; y++) for (let x = 7; x < f.width; x++) assert.deepEqual(pixel(f, result.pixels, x, y), pixel(f, f.source, 6, y));
  const onlyTransparent = fixture(5, 5, [128, 128, 128, 0]); onlyTransparent.mask.fill(255);
  assert.equal(run(onlyTransparent).isEdgeFill, false);
  const allSelected = fixture(5, 5, [40, 60, 80, 255]); assert.equal(run(allSelected).isEdgeFill, false);
  console.log('PASS: protected transparent mattes never become context, and missing trusted context leaves the original input untouched');
}
{
  const f = fixture(10, 8); rectangle(f, 2, 0, 8, 8);
  // A gray feather / internal selected pixel inside the protected bounding
  // rectangle is neither a context donor nor part of an outside strip.
  const at = (3 * f.width + 4) * 4; f.mask[at + 3] = 128; f.source.set([190, 30, 40, 120], at);
  const original = f.source.slice(), result = run(f);
  for (let y = 0; y < f.height; y++) for (let x = 2; x < 8; x++) assert.deepEqual(pixel(f, result.pixels, x, y), pixel(f, original, x, y));
  assert.equal(context.analyze(f.source, f.mask, f.width, f.height).protectedPixels, 47);
  console.log('PASS: protected RGBA, internal selections and their original transparency remain byte-exact');
}
{
  const source = new Uint8ClampedArray(16), mask = source.slice();
  for (const [width, height] of [[0, 2], [-1, 2], [2.5, 2], [NaN, 2], [2, Infinity], [32768, 1], [10000, 10000], [4, 4]]) {
    const result = context.prefill(source, mask, width, height); assert.equal(result.isEdgeFill, false); assert.strictEqual(result.pixels, source);
  }
  for (const bad of [null, [], new Float32Array(16), new Uint8Array(15), new DataView(new ArrayBuffer(16))]) assert.equal(context.prefill(source, bad, 2, 2).isEdgeFill, false);
  const tiny = fixture(3, 3); rectangle(tiny, 1, 1, 2, 2); assert.equal(run(tiny).isEdgeFill, false);
  console.log('PASS: invalid dimensions, mismatched buffers and insufficient context return the unchanged source without allocation or throws');
}
{
  const f = fixture(240, 80); rectangle(f, 16, 0, 224, 80);
  // The existing side selection already overlaps the non-white scene by 4px.
  for (let y = 0; y < f.height; y++) for (let x = 0; x < f.width; x++) if (x < 20 || x >= 220) f.mask[(y * f.width + x) * 4 + 3] = 0;
  const at = (40 * f.width + 34) * 4; f.mask.set([77, 88, 99, 255], at);
  // An existing partial / interior edit must never become less editable.
  f.mask[(30 * f.width + 34) * 4 + 3] = 64;
  f.mask[(40 * f.width + 120) * 4 + 3] = 128;
  const original = f.mask.slice(), source = f.source.slice(), analysis = context.analyze(f.source, f.mask, f.width, f.height);
  assert.deepEqual(analysis.bounds, { left: 20, top: 0, right: 220, bottom: 80 });
  const expanded = context.overlap(f.mask, f.width, f.height, analysis, .08);
  assert.notStrictEqual(expanded, f.mask); assert.deepEqual(f.mask, original); assert.deepEqual(f.source, source);
  assert.equal(pixel(f, expanded, 32, 40)[3], 0); assert.equal(pixel(f, expanded, 33, 40)[3], 40);
  assert.equal(pixel(f, expanded, 34, 40)[3], 128); assert.equal(pixel(f, expanded, 35, 40)[3], 215); assert.equal(pixel(f, expanded, 36, 40)[3], 255);
  assert.equal(pixel(f, expanded, 207, 40)[3], 0); assert.equal(pixel(f, expanded, 206, 40)[3], 40); assert.equal(pixel(f, expanded, 203, 40)[3], 255);
  assert.deepEqual(pixel(f, expanded, 34, 40).slice(0, 3), [77, 88, 99]);
  assert.equal(pixel(f, expanded, 34, 30)[3], 64); assert.equal(pixel(f, expanded, 120, 40)[3], 128);
  for (let i = 3; i < expanded.length; i += 4) assert(expanded[i] <= original[i], 'overlap shrank the original edit region');
  console.log('PASS: explicitly requested legacy 8% side overlap retains exact smoothstep feather/core, mask RGB and original edit coverage');
}
{
  const f = fixture(100, 100); rectangle(f, 0, 20, 100, 100);
  const analysis = context.analyze(f.source, f.mask, f.width, f.height), expanded = context.overlap(f.mask, f.width, f.height, analysis, .08);
  assert.deepEqual(analysis.directions, ['top']); assert.equal(pixel(f, expanded, 50, 20)[3], 0);
  assert(pixel(f, expanded, 50, 25)[3] > 0 && pixel(f, expanded, 50, 25)[3] < 255);
  assert.equal(pixel(f, expanded, 50, 27)[3], 255);
  for (let x = 0; x < f.width; x++) assert.equal(pixel(f, expanded, x, 99)[3], 255, 'top-only overlap edited the opposite edge');
  assert.equal(pixel(f, expanded, 0, 40)[3], 255); assert.equal(pixel(f, expanded, 99, 40)[3], 255);
  const inner = fixture(12, 10); rectangle(inner, 0, 0, 12, 10); inner.mask[(5 * inner.width + 6) * 4 + 3] = 0;
  assert.deepEqual(context.overlap(inner.mask, inner.width, inner.height, context.analyze(inner.source, inner.mask, inner.width, inner.height)), inner.mask);
  assert.deepEqual(context.overlap(f.mask, f.width, f.height, { ...analysis, bounds: { left: -1, top: 20, right: 100, bottom: 100 } }), f.mask);
  console.log('PASS: only detected outer sides open inward; ordinary internal edits and invalid bounds retain their original mask');
}
{
  const f = fixture(8, 8); rectangle(f, 2, 0, 6, 8); const analysis = context.analyze(f.source, f.mask, f.width, f.height);
  for (const fraction of [0, -.01, .18001, Infinity, NaN, '0.15', null]) assert.throws(() => context.overlap(f.mask, f.width, f.height, analysis, fraction), RangeError);
  assert.equal(context.overlap(f.mask, f.width, f.height, analysis, .18).length, f.mask.length);
  assert.strictEqual(context.overlap(f.mask, 0, 8, analysis), f.mask);
  assert.strictEqual(context.overlap(f.mask.slice(1), 8, 8, analysis).length, f.mask.length - 1);
  console.log('PASS: overlap rejects invalid fractions and safely retains invalid-size input without allocation');
}
{
  const f = fixture(240, 140); rectangle(f, 20, 20, 220, 120);
  const analysis = context.analyze(f.source, f.mask, f.width, f.height), before = f.mask.slice();
  const defaultMask = context.overlap(f.mask, f.width, f.height, analysis);
  assert.deepEqual(defaultMask, context.overlap(f.mask, f.width, f.height, analysis, .1), 'default overlap must be exactly 10%');
  assert.equal(pixel(f, defaultMask, 35, 70)[3], 0); assert.equal(pixel(f, defaultMask, 36, 70)[3], 27);
  assert.equal(pixel(f, defaultMask, 38, 70)[3], 165); assert.equal(pixel(f, defaultMask, 40, 70)[3], 255);
  for (const fraction of [.1, .12, .15, .18]) {
    const expanded = context.overlap(f.mask, f.width, f.height, analysis, fraction);
    const insetX = 200 * fraction, insetY = 100 * fraction;
    for (let y = Math.ceil(20 + insetY); y < Math.floor(120 - insetY); y++) for (let x = Math.ceil(20 + insetX); x < Math.floor(220 - insetX); x++) assert.equal(pixel(f, expanded, x, y)[3], 255, fraction + ' eroded its protected core');
    assert.equal(pixel(f, expanded, 120, 70)[3], 255, fraction + ' lost the center');
    for (let i = 0; i < expanded.length; i++) if (i % 4 !== 3) assert.equal(expanded[i], before[i], fraction + ' changed mask RGB');
    const stripMask = f.mask.slice();
    for (let y = 0; y < f.height; y += 64) {
      const strip = stripMask.subarray(y * f.width * 4, Math.min(f.height, y + 64) * f.width * 4);
      if (fraction === .1) context.overlapRows(strip, f.width, f.height, y, analysis);
      else context.overlapRows(strip, f.width, f.height, y, analysis, fraction);
    }
    assert.deepEqual(stripMask, expanded, fraction + ' differs between full-frame and streamed masks');
  }
  assert.deepEqual(f.mask, before);
  assert.throws(() => context.overlapRows(f.mask.slice(), f.width, f.height, 0, analysis, .180001), RangeError);
  console.log('PASS: default 10% equals explicit 10%; 10/12/15/18% retain exact protected cores and RGB through streamed masks while values above 18% are rejected');
}
{
  let seed = 314159;
  const random = max => { seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0; return seed % max; };
  const alphas = [0, 1, 128, 250, 251, 254, 255];
  for (let test = 0; test < 80; test++) {
    const f = fixture(37 + random(29), 129 + random(73));
    rectangle(f, 7, test % 3 ? 0 : 61, f.width - 9, test % 5 ? f.height : Math.min(f.height, 136));
    for (let n = 0; n < 40; n++) {
      const at = random(f.width * f.height) * 4;
      f.source[at + 3] = alphas[random(alphas.length)]; f.mask[at + 3] = alphas[random(alphas.length)];
    }
    const expected = context.analyze(f.source, f.mask, f.width, f.height);
    for (const stripHeight of [1, 7, 63, 64, 65, 127, f.height]) {
      const analyzer = context.createAnalyzer(f.width, f.height);
      for (let y = 0; y < f.height; y += stripHeight) {
        const first = y * f.width * 4, last = Math.min(f.height, y + stripHeight) * f.width * 4;
        analyzer.addRows(f.source.subarray(first, last), f.mask.subarray(first, last), y);
      }
      assert.deepEqual(analyzer.finish(), expected, 'strip accumulator differs from full-array detection at test ' + test + ', strip ' + stripHeight);
    }
  }
  for (const allProtected of [false, true]) {
    const f = fixture(33, 131); if (allProtected) f.mask.fill(255);
    const analyzer = context.createAnalyzer(f.width, f.height);
    analyzer.addRows(f.source, f.mask, 0); assert.deepEqual(analyzer.finish(), context.analyze(f.source, f.mask, f.width, f.height));
  }
  console.log('PASS: streamed detection exactly matches full-array analysis across strip boundaries, partial alpha, protected transparent pixels and all-protected/all-editable masks');
}
{
  const f = fixture(241, 197); rectangle(f, 17, 62, 218, 135);
  for (let y = 0; y < f.height; y++) for (let x = 0; x < f.width; x++) {
    const at = (y * f.width + x) * 4; f.mask[at] = x % 256; f.mask[at + 1] = y % 256;
  }
  f.mask[(64 * f.width + 20) * 4 + 3] = 1; f.mask[(128 * f.width + 200) * 4 + 3] = 64;
  const original = f.mask.slice(), analysis = context.analyze(f.source, f.mask, f.width, f.height);
  for (const fraction of [.08, .12, .15, .18]) for (const stripHeight of [1, 7, 63, 64, 65, 127]) {
    const expected = context.overlap(f.mask, f.width, f.height, analysis, fraction), actual = f.mask.slice();
    for (let y = 0; y < f.height; y += stripHeight) {
      const first = y * f.width * 4, last = Math.min(f.height, y + stripHeight) * f.width * 4, strip = actual.subarray(first, last);
      assert.strictEqual(context.overlapRows(strip, f.width, f.height, y, analysis, fraction), strip, 'strip overlap allocated a second full/strip buffer');
    }
    assert.deepEqual(actual, expected, 'feather changed at strip boundary ' + stripHeight);
  }
  assert.deepEqual(f.mask, original);
  const incomplete = context.createAnalyzer(f.width, f.height); incomplete.addRows(f.source.subarray(0, f.width * 4), f.mask.subarray(0, f.width * 4), 0); assert.equal(incomplete.finish().isEdgeFill, false);
  const unordered = context.createAnalyzer(f.width, f.height); unordered.addRows(f.source.subarray(0, f.width * 4), f.mask.subarray(0, f.width * 4), 1); assert.equal(unordered.finish().reason, 'invalid-pixels');
  const invalid = context.createAnalyzer(32768, 1); assert.equal(invalid.finish().reason, 'invalid-size');
  const strip = f.mask.subarray(0, f.width * 4), saved = strip.slice(); context.overlapRows(strip, f.width, f.height, f.height, analysis); assert.deepEqual(strip, saved);
  assert.throws(() => context.overlapRows(strip, f.width, f.height, 0, analysis, NaN), RangeError);
  console.log('PASS: in-place strip feathering is byte-identical at 63/64/65 and 127/128 boundaries, retains mask RGB, and rejects incomplete or invalid streams safely');
}
