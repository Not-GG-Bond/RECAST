'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const { outpaintSeamPolicy, smartOutpaintAlignmentError, coverSmartOutpaintExterior } = require('../web/patch-compose.js');
const composeSource = fs.readFileSync(require.resolve('../web/patch-compose.js'), 'utf8');
const matcherSource = fs.readFileSync(require.resolve('../web/patch-match.js'), 'utf8');

assert.deepEqual(
  outpaintSeamPolicy({ autoExpand: true, smartOutpaint: true }, { outpaintOverlap: 0 }),
  { capturedOverlap: false, blendFallback: false },
  'smart expansion skips both legacy overlap erosion and fallback seam blending'
);
assert.deepEqual(
  outpaintSeamPolicy({ autoExpand: true }, { outpaintOverlap: 0.1 }),
  { capturedOverlap: true, blendFallback: false },
  'ordinary captured overlap keeps its existing path'
);
assert.deepEqual(
  outpaintSeamPolicy({ autoExpand: true }, { outpaintOverlap: 0 }),
  { capturedOverlap: false, blendFallback: true },
  'ordinary expansion without captured overlap keeps its existing fallback'
);
assert.match(composeSource, /options\.smartOutpaint === true \|\| \(!options\.autoExpand && plan\.selectionFeatherFraction > 0\)/,
  'smart expansion scales its alpha protection mask without smoothing, preserving original pixels');
assert.match(composeSource, /options\.smartOutpaint === true && options\.autoExpand === true && plan\.manualEdgeFill !== true/,
  'exterior coverage is confined to automatic transparent outpaint, never a manual edge selection');
assert.match(composeSource, /const alignmentError = smartOutpaintAlignmentError\(options, alignment\);\s*if \(alignmentError\) throw new Error\(alignmentError\);/,
  'unsafe smart expansion is stopped before returning an image to Photoshop');
assert.match(matcherSource, /samples: before\.pairs\.length/,
  'registration exposes evidence count so flat or textureless images are not mistaken for bad matches');
assert.match(smartOutpaintAlignmentError({smartOutpaint:true},{samples:640,correlation:.472}), /匹配度过低/,
  'the historical 0.472 match is blocked');
assert.equal(smartOutpaintAlignmentError({smartOutpaint:true},{samples:640,correlation:.996}), '',
  'a high-correlation identity fit is accepted even when no transform is needed');
assert.equal(smartOutpaintAlignmentError({smartOutpaint:true},{samples:12,correlation:0}), '',
  'a low-evidence flat scene is not blocked');
assert.match(smartOutpaintAlignmentError({smartOutpaint:true},{samples:640,correlation:.996,rejected:'edge-coverage'}), /无法覆盖/,
  'edge coverage rejection is blocked even if the underlying correlation is high');
assert.equal(smartOutpaintAlignmentError({smartOutpaint:false},{samples:640,correlation:.472}), '',
  'ordinary fill matching behavior remains unchanged');
{
  const sw=9,sh=9,w=13,h=13,sourceRgba=new Uint8ClampedArray(sw*sh*4),mask=new Uint8ClampedArray(w*h*4),pixels=new Uint8ClampedArray(w*h*4);
  for(let i=0;i<sw*sh;i++){sourceRgba[i*4]=200;sourceRgba[i*4+1]=160;sourceRgba[i*4+2]=120;}
  for(let y=2;y<7;y++)for(let x=2;x<7;x++)sourceRgba[(y*sw+x)*4+3]=255;
  sourceRgba[(4*sw+7)*4+3]=9; // alpha fringe connected to outside, unlike the enclosed hole
  sourceRgba[(4*sw+4)*4+3]=0; // enclosed transparent hole must not be mistaken for expanded canvas
  for(let y=0;y<h;y++)for(let x=0;x<w;x++){const p=(y*w+x)*4,sx=Math.floor(x*sw/w),sy=Math.floor(y*sh/h),sourceOpaque=sourceRgba[(sy*sw+sx)*4+3]===255;pixels[p]=41;pixels[p+1]=72;pixels[p+2]=103;pixels[p+3]=219;mask[p+3]=sourceOpaque?255:0;}
  const protectedIndex=(5*w+5)*4,beforeProtected=Array.from(pixels.slice(protectedIndex,protectedIndex+4));
  coverSmartOutpaintExterior(pixels,mask,sourceRgba,sw,sh,w,h,{left:0,top:0,width:sw,height:sh,nativeWidth:sw,nativeHeight:sh});
  for(let y=0;y<h;y++)for(let x=0;x<w;x++){const sx=Math.floor(x*sw/w),sy=Math.floor(y*sh/h),sourceAlpha=sourceRgba[(sy*sw+sx)*4+3],exterior=sourceAlpha<255&&(sx<2||sx>6||sy<2||sy>6||sx===7&&sy===4);if(exterior)assert.equal(pixels[(y*w+x)*4+3],255,`edge-connected transparent canvas covered at ${x},${y}`);}
  assert.deepEqual(Array.from(pixels.slice(protectedIndex,protectedIndex+4)),beforeProtected,'nontransparent source pixels remain protected byte-for-byte');
  const holeX=Math.round(4*w/sw),holeY=Math.round(4*h/sh);assert.equal(pixels[(holeY*w+holeX)*4+3],219,'isolated transparent hole remains untouched after non-integer scaling');
  const fringeX=11,fringeY=6,fringe=(fringeY*w+fringeX)*4;assert.equal(pixels[fringe+3],255,'edge-connected semi-transparent source fringe receives an opaque generated underlay');assert.notDeepEqual(Array.from(pixels.slice(fringe,fringe+3)),[41,72,103],'semi-transparent source foreground contributes to the flattened edge pixel');
}
// Verify the native and scaled alpha ramps independently of any API call.
{
  const alpha=require('../web/selection-alpha.js');
  const scope={applySelectionAlpha:alpha};vm.createContext(scope);vm.runInContext(composeSource,scope);
  for(const w of [60,120,240]){
    const sw=120,sh=80,h=w*2/3;
    const source=new Uint8ClampedArray(sw*sh*4).fill(255);
    for(let y=0;y<sh;y++)for(let x=0;x<24;x++)source[(y*sw+x)*4+3]=0;
    source[(40*sw+30)*4+3]=0;
    const pixels=new Uint8ClampedArray(w*h*4).fill(255),mask=pixels.slice();
    const edge=coverSmartOutpaintExterior(pixels,mask,source,sw,sh,w,h,{left:0,top:0,width:sw,height:sh,nativeWidth:sw,nativeHeight:sh});
    const band=scope.softenOutpaint(pixels,mask,source,w,h,edge.exterior,sw,sh);
    alpha(pixels,mask);
    const opacity=(x,y=h/4)=>pixels[(y*w+x)*4+3],start=w/5;
    assert.equal(opacity(start-1),255);assert.equal(opacity(start),255);
    assert.equal(opacity(w/4,h/2),0,'enclosed hole');assert.equal(opacity(w-2),0,'interior');
    for(let x=start+1;x<=start+band;x++)assert.ok(opacity(x)<=opacity(x-1),'monotonic ramp');
    assert.ok(opacity(start+band/2)>90 && opacity(start+band/2)<160);
    console.log('PASS: protected outpaint alpha ramp at '+w+'px');
  }
}
// Run the real compose entry to its first canvas allocation. This checks the
// chosen pixel grid, rather than requiring one particular spelling of its
// condition. Pixel/alpha behavior above is checked separately with real arrays.
(async()=>{
  const stop = new Error('canvas allocation observed');
  let allocated;
  const scope = { document: { createElement(name) {
    assert.equal(name,'canvas');
    allocated = { width:0,height:0,getContext(){throw stop;} };return allocated;
  } },sourceCrop:()=>({left:0,top:0,width:760,height:570}) };
  vm.createContext(scope);vm.runInContext(composeSource+';this.composeEntry=composePatch;',scope);
  for(const c of [
    {name:'smart transparent expansion',options:{smartOutpaint:true,autoExpand:true},plan:{},expected:[380,285]},
    {name:'ordinary expansion',options:{autoExpand:true},plan:{},expected:[760,570]},
    {name:'authored hard selection',options:{},plan:{selectionFeatherFraction:0},expected:[380,285]},
    {name:'legacy soft selection',options:{},plan:{selectionFeatherFraction:.1},expected:[760,570]},
    {name:'source-size return',options:{},plan:{sourceSize:true,selectionFeatherFraction:.1},expected:[380,285]}
  ]){
    await assert.rejects(scope.composeEntry({naturalWidth:760,naturalHeight:570},null,null,{width:380,height:285,...c.plan},c.options),e=>e===stop);
    assert.deepEqual([allocated.width,allocated.height],c.expected,c.name+' allocates the correct document/model grid');
    console.log('PASS: '+c.name+' production compose grid');
  }
  console.log('PASS: smart and ordinary outpaint seam paths, exterior alpha, protected pixels and enclosed holes remain isolated');
})().catch(e=>{console.error(e);process.exitCode=1;});
