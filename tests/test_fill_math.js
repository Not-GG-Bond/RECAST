'use strict';
const assert = require('node:assert/strict');
const apply = require('../web/selection-alpha.js');
const pixels = new Uint8ClampedArray([90,120,150,255, 10,20,30,255, 40,50,60,255, 80,90,100,0]);
const mask = new Uint8ClampedArray([255,255,255,255, 255,255,255,0, 255,255,255,128, 255,255,255,0]);
apply(pixels,mask);
assert.equal(pixels[3],0,'outside selection must be fully transparent');
assert.equal(pixels[7],255,'inside selection keeps generated content');
assert.equal(pixels[11],127,'feathered selection keeps fractional opacity');
assert.equal(pixels[15],0,'transparent model output stays transparent');
assert.deepEqual([pixels[0],pixels[1],pixels[2]],[90,120,150],'color channels are preserved');
assert.throws(()=>apply(new Uint8ClampedArray(4),new Uint8ClampedArray(8)));
console.log('PASS: selection exterior, interior, feathering, transparency and size validation');
{
  const width = 80, height = 40, mask = new Uint8ClampedArray(width * height * 4);
  for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) mask[(y * width + x) * 4 + 3] = x < 10 || x >= 70 || y < 5 || y >= 35 ? 255 : 0;
  const before = mask.slice();
  assert.equal(apply.featherInward(mask, width, height, 8), true);
  const alpha = (x,y) => 255-mask[(y*width+x)*4+3];
  assert(alpha(10,20)<4 && alpha(11,20)>alpha(10,20) && alpha(14,20)>alpha(11,20));
  assert.equal(alpha(25,20),255,'generated center remains fully opaque');
  for (let p=0;p<width*height;p++) {
    assert(mask[p*4+3]>=before[p*4+3],'feather cannot expand outside the selection');
    for(let c=0;c<3;c++)assert.equal(mask[p*4+c],before[p*4+c],'feather changes alpha only');
  }
  assert.equal(alpha(9,20),0,'protected pixels remain untouched');
  assert.equal(apply.featherInward(mask,width,height,NaN),false);
  console.log('PASS: inward selection feather removes the hard join without changing RGB, the generated center or protected pixels');
}
{
  const {patchCanvasDimensions} = require('../web/patch-compose.js');
  const g = patchCanvasDimensions({width:960,height:683},{width:480,height:320},true);
  assert.deepEqual(g,{width:960,height:683,padX:4,padY:5,paddedWidth:968,paddedHeight:693});
  assert.throws(()=>patchCanvasDimensions({width:8000,height:8000},{width:1,height:1},true),/边缘延展后超过/,'padding must be validated before allocating a 40000x40000 surface');
  assert.throws(()=>patchCanvasDimensions({width:32768,height:1},{width:32768,height:1},false),/单边/);
  assert.throws(()=>patchCanvasDimensions({width:32766,height:1},{width:32766,height:1},true),/边缘延展后超过/);
  for(const width of [0,-1,Infinity,NaN])assert.throws(()=>patchCanvasDimensions({width,height:100},{width:100,height:100},true));
  assert.throws(()=>patchCanvasDimensions({width:100,height:100},{width:0,height:100},true),/边缘延展后超过/);
  console.log('PASS: base and padded canvas limits reject huge or nonfinite surfaces before any browser allocation');
}
{
  const width = 36, height = 8, mask = new Uint8ClampedArray(width * height * 4), source = mask.slice(), result = mask.slice();
  for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) {
    const i = (y * width + x) * 4; mask[i + 3] = x < 4 ? 255 : 0;
    source.set([70, 90, 110, 255], i); result.set([100, 120, 140, 255], i);
  }
  const before = mask.slice(), d = apply.edgeDistances(mask, width, height, false);
  assert.equal(apply.blendEdge(result, mask, source, d, 0, 8, false), false); apply(result, mask);
  assert.deepEqual(mask, before, 'manual selection alpha must never be changed');
  assert.equal(result[4 * 4], 100, 'first selected pixel keeps the generated color');
  assert.equal(result[20 * 4], 100, 'generated content outside the narrow join is retained');
  assert.equal(result[3], 0, 'outside selection remains untouched');
  console.log('PASS: manual selection preserves API RGB at the edge and center without reference color blending');
}
{
  const width = 36, height = 8, mask = new Uint8ClampedArray(width * height * 4), source = mask.slice(), result = mask.slice();
  for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) {
    const i = (y * width + x) * 4, alpha = x < 4 ? 0 : x === 4 ? 128 : 255;
    mask[i + 3] = alpha; source.set([70, 90, 110, alpha], i); result.set([100, 120, 140, 255], i);
  }
  const d = apply.edgeDistances(mask, width, height, true);
  apply.blendEdge(result, mask, source, d, 0, 8, true); apply(result, mask);
  for (let i = 0; i < result.length; i += 4) assert.deepEqual(Array.from(result.slice(i, i + 3)), [100, 120, 140], 'outpaint changes only alpha, never RGB');
  for (let x = 0; x < width; x++) {
    const i = x * 4, compositeAlpha = result[i + 3] / 255 + source[i + 3] / 255 * (1 - result[i + 3] / 255);
    assert.equal(compositeAlpha, 1, 'outpaint must cover every blank or antialiased boundary pixel at x=' + x);
  }
  assert.equal(result[20 * 4 + 3], 0, 'source well inside the image remains protected');
  assert(result[5 * 4 + 3] > 0 && result[5 * 4 + 3] < 255, 'transition continues inside opaque source, avoiding a pinhole');
  console.log('PASS: transparent outpaint overlaps inside source and leaves no alpha gap at half-transparent edges');
}
{
  const width = 128, height = 8, mask = new Uint8ClampedArray(width * height * 4), source = mask.slice(), result = mask.slice();
  for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) {
    const i = (y * width + x) * 4, alpha = x < 4 ? 0 : x === 4 || x === 30 || x === 100 ? 128 : 255;
    mask[i + 3] = alpha; source.set([70, 90, 110, alpha], i); result.set([100, 120, 140, 255], i);
  }
  const d = apply.edgeDistances(mask, width, height, true);
  apply.blendEdge(result, mask, source, d, 0, 8, true); apply(result, mask);
  assert.equal(result[4 * 4 + 3], 255, 'antialiased original canvas boundary gains full coverage');
  for (const x of [30, 100]) assert.equal(result[x * 4 + 3], 127, 'intentional distant source transparency is not promoted to full generated opacity at x=' + x);
  assert.equal(result[29 * 4 + 3], 0, 'a distant translucent source object cannot seed an extra overlap');
  console.log('PASS: outpaint overlap is restricted to blank canvas boundaries and preserves distant source transparency');
}
{
  const width=128,height=8,mask=new Uint8ClampedArray(width*height*4),source=mask.slice(),result=mask.slice();
  for(let y=0;y<height;y++)for(let x=0;x<width;x++){
    const i=(y*width+x)*4,alpha=x<4?0:255;mask[i+3]=alpha;source.set([70,90,110,alpha],i);result.set([100,120,140,255],i);
  }
  const distances=apply.edgeDistances(mask,width,height,true);
  apply.blendEdge(result,mask,source,distances,0,16,true,4.3);apply(result,mask);
  for(let x=4;x<=8;x++)assert.equal(result[x*4+3],255,'noninteger native scale retains a full two-target-pixel inner plateau at x='+x);
  assert(result[10*4+3]<255 && result[10*4+3]>0,'smooth fade starts after the fully covered plateau');
  assert.equal(result[26*4+3],0,'plateau plus transition remains a finite edge band');
  console.log('PASS: outpaint keeps full inner coverage through the Photoshop resampling footprint before fading');
}
{
  const width=128,height=8,mask=new Uint8ClampedArray(width*height*4),source=mask.slice(),result=mask.slice();
  for(let y=0;y<height;y++)for(let x=0;x<width;x++){
    const i=(y*width+x)*4,alpha=x<4?0:255;mask[i+3]=alpha;source.set([70,90,110,alpha],i);result.set([100,120,140,255],i);
  }
  const distances=apply.edgeDistances(mask,width,height,true);
  apply.blendEdge(result,mask,source,distances,0,80,true,200);apply(result,mask);
  assert.equal(result[24*4+3],255,'extreme scales cap the native plateau at 20 pixels');
  assert.equal(result[84*4+3],0,'extreme-scale transition reaches zero before distance saturation');
  for(let x=5;x<width;x++)assert(result[x*4+3]<=result[(x-1)*4+3],'capped profile has no sentinel jump');
  console.log('PASS: extreme-scale plateau and fade stay within 80 native pixels without a Uint8 sentinel discontinuity');
}
