'use strict';
const assert = require('node:assert/strict');
const { register, color, applyColor } = require('../web/patch-match');
const w = 256, h = 192, reference = new Uint8ClampedArray(w * h * 4), generated = reference.slice(), mask = reference.slice();
function scene(x, y, c) { return 120 + 30 * Math.sin(x / 8.3 + c * .8) + 22 * Math.cos(y / 7.1 + c * .3) + 18 * Math.sin((x + y) / 13.1) + 16 * Math.cos((x - y) / 4.7); }
function fill(m, bias = [0, 0, 0]) {
  const det = m.a * m.d - m.b * m.c;
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const i = (y * w + x) * 4, sx = (m.d * (x - m.tx) - m.c * (y - m.ty)) / det, sy = (-m.b * (x - m.tx) + m.a * (y - m.ty)) / det;
    for (let c = 0; c < 3; c++) { reference[i + c] = scene(x, y, c); generated[i + c] = scene(sx, sy, c) + bias[c]; }
    reference[i + 3] = generated[i + 3] = 255;
    mask[i + 3] = x > 60 && x < 205 && y > 45 && y < 150 ? 0 : 255;
    if (!mask[i + 3]) { generated[i] = 230; generated[i + 1] = 45; generated[i + 2] = 130; }
  }
}
function sample(x, y, c) { const ix = Math.floor(x), iy = Math.floor(y), dx = x - ix, dy = y - iy, at = (iy * w + ix) * 4 + c; return generated[at] * (1 - dx) * (1 - dy) + generated[at + 4] * dx * (1 - dy) + generated[at + w * 4] * (1 - dx) * dy + generated[at + w * 4 + 4] * dx * dy; }
const expected = { a: 1.018, b: -.006, c: .004, d: .986, tx: 2.6, ty: -1.8 };
fill(expected, [9, -4, 6]);
const aligned = register(reference, generated, mask, w, h);
assert(aligned.applied, JSON.stringify(aligned));
for (const [x, y] of [[30, 30], [220, 30], [30, 165], [220, 165]]) {
  assert(Math.abs((aligned.a - expected.a) * x + (aligned.c - expected.c) * y + aligned.tx - expected.tx) < .75, JSON.stringify(aligned));
  assert(Math.abs((aligned.b - expected.b) * x + (aligned.d - expected.d) * y + aligned.ty - expected.ty) < .75, JSON.stringify(aligned));
}
console.log('PASS: masked-out new content does not bias affine translation/scale/rotation registration');
const corrected = generated.slice(), usable = mask.slice();
for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) { const i = (y * w + x) * 4, u = aligned.a * x + aligned.c * y + aligned.tx, v = aligned.b * x + aligned.d * y + aligned.ty; if (u < 0 || v < 0 || u >= w - 1 || v >= h - 1) { usable[i + 3] = 0; continue; } for (let c = 0; c < 3; c++) corrected[i + c] = sample(u, v, c); }
const colors = color(reference, corrected, usable); assert(colors.applied, JSON.stringify(colors)); applyColor(corrected, colors);
let error = 0, n = 0; for (let i = 0; i < reference.length; i += 4) if (usable[i + 3] && (i % (w * 4) < 45 * 4)) { for (let c = 0; c < 3; c++) error += Math.abs(corrected[i + c] - reference[i + c]); n += 3; }
assert(error / n < 2.2, String(error / n)); console.log('PASS: reliable unedited context corrects model color cast while retaining edited content');
fill({ a: 1, b: 0, c: 0, d: 1, tx: 0, ty: 0 });
assert(!register(reference, generated, mask, w, h).applied); assert(!color(reference, generated, mask).applied);
console.log('PASS: unchanged geometry/color stays unchanged');
mask.fill(0); assert(!register(reference, generated, mask, w, h).applied); assert(!color(reference, generated, mask).applied);
console.log('PASS: empty protected context does not enable geometry or color matching implicitly');
const fullReference = reference.slice(), fullGenerated = reference.slice();
for (let i = 0; i < fullGenerated.length; i += 4) { fullGenerated[i] += 12; fullGenerated[i + 1] -= 4; fullGenerated[i + 2] += 7; }
const fullColor = color(fullReference, fullGenerated); assert(fullColor.applied, JSON.stringify(fullColor)); applyColor(fullGenerated, fullColor);
let fullError = 0; for (let i = 0; i < fullGenerated.length; i += 4) for (let c = 0; c < 3; c++) fullError += Math.abs(fullGenerated[i + c] - fullReference[i + c]);
assert(fullError / (w * h * 3) < 1); assert(!color(fullReference, fullReference).applied);
console.log('PASS: explicit full-frame matching removes an RGB cast without protected pixels and leaves neutral output unchanged');
mask.fill(255); for (let i = 0; i < generated.length; i += 4) { generated[i] = 30 + (i * 17 % 201); generated[i + 1] = 40; generated[i + 2] = 120; }
assert(!register(reference, generated, mask, w, h).applied); assert(!color(reference, generated, mask).applied);
assert(!color(reference, generated).applied);
console.log('PASS: unrelated output is rejected instead of guessing an alignment or color transform');
 
// Only connected, unchanged background may supply the small residual field.
{
  const {backgroundField, correctBackground}=require('../web/patch-match');
  const width=120,height=72,original=new Uint8ClampedArray(width*height*4);
  const result=original.slice(),edge=original.slice();
  for(let y=0;y<height;y++)for(let x=0;x<width;x++){
    const i=4*(y*width+x);
    original.set([104,112,124,255],i);
    result.set(x>=60&&x<84?[45,105,223,255]:[107,111,126,255],i);
    edge[i+3]=x<12?128:255;
  }
  const fit={gain:[1,1,1],offset:[0,0,0]};
  const field=backgroundField(original,result,edge,width,height,fit);
  correctBackground(result,original,fit,field,width,height);
  const pixel=x=>Array.from(result.slice(4*(width*30+x),4*(width*30+x)+3));
  assert.deepEqual(pixel(32),[104,112,124]);
  assert.deepEqual(pixel(72),[45,105,223]);
  assert.deepEqual(pixel(106),[107,111,126]);
  console.log('PASS: connected background residual corrected, new subject and isolated subtle colour preserved');
}