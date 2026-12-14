'use strict';
const assert = require('node:assert/strict');
const { prepare } = require('../web/selection-transition.js');
function selection(w, h, pixel) {
  return Uint8Array.from({ length: w * h }, (_, i) => pixel(i % w, Math.floor(i / w)));
}
function verify(original, output, w, h, result) {
  let overlaps = 0;
  for (let i = 0; i < original.length; i++) {
    if (original[i] < 255) assert.equal(output[i], original[i], 'The authored selection must retain every pixel and its exact alpha');
    else if (output[i] < 255) {
      overlaps++;
      const x = i % w, y = Math.floor(i / w), b = result.bounds;
      assert(x > b.left - result.band - 1 && x < b.right + result.band && y > b.top - result.band - 1 && y < b.bottom + result.band, 'Overlap escaped the bounded transition');
    }
  }
  assert.equal(overlaps, result.overlapPixels);
}
{
  const w = 160, h = 130, a = selection(w, h, (x, y) => x >= 30 && x < 130 && y >= 25 && y < 105 ? 0 : 255), before = a.slice();
  const result = prepare(a, w, h);
  assert.equal(result.hardRectangle, true);
  assert.equal(result.band, 8);
  verify(before, a, w, h, result);
  assert(a[65 * w + 29] > 0 && a[65 * w + 29] < 255);
  for (let x = 22; x < 30; x++) assert(a[65 * w + x] >= a[65 * w + x + 1], 'Outer feather must converge monotonically to the fully selected edge');
  assert.equal(a[65 * w + 22], 255);
  assert.equal(a[25 * w + 30], 0, 'Original boundary remains fully editable');
}
for (const [name, w, h, pixel] of [
  ['single pixel', 9, 9, (x, y) => x === 4 && y === 4 ? 0 : 255],
  ['one-pixel lasso', 120, 100, (x, y) => x === y && y > 4 && y < 95 ? 0 : 255],
  ['narrow irregular lasso', 200, 120, (x, y) => Math.abs(y - (35 + .2 * x + 5 * Math.sin(x / 11))) < 2 && x > 20 && x < 180 ? 0 : 255],
  ['document boundary', 80, 60, (x, y) => x < 40 && y < 30 ? 0 : 255],
  ['disjoint regions and hole', 80, 60, (x, y) => ((x > 5 && x < 25 && y > 5 && y < 25 && !(x > 12 && x < 18 && y > 12 && y < 18)) || (x > 50 && y > 40)) ? 0 : 255],
  ['existing soft selection', 100, 100, (x, y) => Math.round(255 * Math.max(0, Math.min(1, (Math.hypot(x - 50, y - 50) - 20) / 10)))]
]) {
  const a = selection(w, h, pixel), before = a.slice(), result = prepare(a, w, h);
  assert.equal(result.hardRectangle, ['single pixel', 'document boundary'].includes(name), name);
  assert(result.selectedPixels > 0, name);
  verify(before, a, w, h, result);
  console.log('PASS', name);
}
{
  const a = selection(120, 120, (x, y) => x >= 20 && x < 100 && y >= 20 && y < 100 ? 250 : 255);
  prepare(a, 120, 120);
  assert(a[60 * 120 + 19] >= 250, 'A weak feather must not grow a strong opaque halo');
}
for (const alpha of [0, 120]) {
  const a = new Uint8Array(40).fill(alpha), before = a.slice(), result = prepare(a, 8, 5);
  assert.equal(result.band, 0); assert.deepEqual(a, before);
}
{
  const w=240,h=140,a=selection(w,h,(x,y)=>x>=40&&x<200&&y>=30&&y<110?0:255),api=new Uint8Array(w*h);
  const info=prepare(a,w,h,.1,api);
  assert(info.generationBand>info.band);
  for(let i=0;i<a.length;i++) {
    assert(api[i]===0||api[i]===255,'Model mask must have no feather shades');
    if(a[i]<255)assert.equal(api[i],0,'Model must edit all pixels that will be blended back');
  }
  assert(a[70*w+30]>0 && a[70*w+30]===255,'Return must stay bounded');
  assert.equal(api[70*w+30],0,'Model boundary must sit beyond the visible return edge');
  assert.equal(api[70*w+2],255,'Far context remains protected');
  assert.throws(()=>prepare(a,w,h,.1,a),RangeError);
  console.log('PASS Solid generation mask extends beyond the return feather without shrinking the user selection');
}
assert.throws(() => prepare(new Uint8Array(64).fill(255), 8, 8), /可编辑像素/);
assert.throws(() => prepare(new Uint8Array(64), 9, 8), RangeError);
assert.throws(() => prepare(new Uint8Array(64), 8, 8, .11), RangeError);
assert.throws(() => prepare(new Uint8Array(64), 8, 8, NaN), RangeError);
for (const soft of [false, true]) {
  const w=240,h=140,a=selection(w,h,(x,y)=>x>=20&&x<220&&y>=20&&y<120?(soft?128:0):255),before=a.slice(),api=new Uint8Array(w*h);
  const result=prepare(a,w,h,.1,api,true);
  assert.deepEqual(a,before,'Authored return mask must remain byte-identical, including outside pixels and original soft edges');
  assert.equal(result.band,0);assert.equal(result.overlapPixels,0);assert.equal(result.exactBoundary,true);
  assert(api[70*w+19]===0 && a[70*w+19]===255,'Extra context is editable only in the generation mask');
  console.log('PASS exact authored '+(soft?'soft':'zero-feather hard')+' boundary with independent generation context');
}
console.log('PASS Selection coverage, small/irregular masks, existing feather and bounded outside transition');
