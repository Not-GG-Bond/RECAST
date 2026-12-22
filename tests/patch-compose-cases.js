'use strict';
(async () => { try {
  const check = (v, m) => { if (!v) throw new Error(m); };
  const pass = text => chrome.webview.postMessage({ command: 'test-pass', text });
  const save = (name, canvas) => chrome.webview.postMessage({ command: 'test-save', name, image: canvas.toDataURL('image/png') });
  const saveJson = (name, value) => chrome.webview.postMessage({ command: 'test-save-json', name, value });
  const canvas = (w, h) => { const c = document.createElement('canvas'); c.width = w; c.height = h; return c; };
  const decode = async data => { const image = new Image(); image.src = data; await image.decode(); const c = canvas(image.naturalWidth, image.naturalHeight); c.getContext('2d').drawImage(image, 0, 0); return c; };
  const pixels = c => c.getContext('2d').getImageData(0, 0, c.width, c.height).data;
  // Legacy journals omit colorMatchIntent: keep their full/expand/material
  // behaviour unchanged. New frozen requests are covered by the production
  // Canvas fixtures in color-cast-compose-cases.js, including global casts.
  const w = 480, h = 320, plan = { width: w, height: h, paddedWidth: 480, paddedHeight: 360, left: 0, top: 20 };
  const radius = (x, y) => Math.hypot((x - 240) / 140, (y - 160) / 100);
  const scene = (x, y, c) => 120 + 29 * Math.sin(x / 11.3 + c * .8) + 23 * Math.cos(y / 9.1 + c * .3) + 18 * Math.sin((x + y) / 17.1) + 16 * Math.cos((x - y) / 6.7);
  const reference = canvas(w, h), mask = canvas(w, h), refCtx = reference.getContext('2d'), mc = mask.getContext('2d');
  const rp = refCtx.createImageData(w, h), mp = mc.createImageData(w, h);
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const i = (y * w + x) * 4; for (let c = 0; c < 3; c++) rp.data[i + c] = scene(x + .5, y + .5, c); rp.data[i + 3] = 255;
    mp.data[i + 3] = Math.max(0, Math.min(255, (radius(x + .5, y + .5) - .91) / .09 * 255));
  }
  refCtx.putImageData(rp, 0, 0); mc.putImageData(mp, 0, 0);
  const maskImage = new Image(); maskImage.src = mask.toDataURL('image/png'); await maskImage.decode();
  function frame(m, bias = [0, 0, 0], edit = false, width = 960, height = 768) {
    const c = canvas(width, height), ctx = c.getContext('2d'), p = ctx.createImageData(width, height), det = m.a * m.d - m.b * m.c;
    for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) {
      const gx = (x + .5) / width * plan.paddedWidth - plan.left, gy = (y + .5) / height * plan.paddedHeight - plan.top;
      const sx = (m.d * (gx - m.tx) - m.c * (gy - m.ty)) / det, sy = (-m.b * (gx - m.tx) + m.a * (gy - m.ty)) / det, i = (y * width + x) * 4;
      for (let ch = 0; ch < 3; ch++) p.data[i + ch] = (edit && radius(sx, sy) < .35 ? [215, 50, 110][ch] : scene(sx, sy, ch)) + bias[ch]; p.data[i + 3] = 255;
    }
    ctx.putImageData(p, 0, 0); return c;
  }
  async function process(operation, input, currentMask = mask, ref = reference, currentPlan = plan, autoExpand = false, fullImage = false) {
    const completed = new Promise(resolve => {
      const listener = e => { if (e.data.testNormalized) { chrome.webview.removeEventListener('message', listener); resolve(e.data.testNormalized); } }; chrome.webview.addEventListener('message', listener);
    });
    chrome.webview.postMessage({ command: 'test-compose', data: { normalizeId: 'patch-test', operation, width: currentPlan.width, height: currentPlan.height, plan: currentPlan, autoExpand, fullImage, images: [input.toDataURL('image/png')], mask: currentMask.toDataURL('image/png'), reference: ref && ref.toDataURL('image/png') } });
    const result = await completed; check(!result.error, result.error); result.canvas = await decode(result.images[0]); result.outputCanvas = result.canvas;
    if (operation === 'compose' && (autoExpand || fullImage)) check(result.corrections.every(c => !c.colorApplied && !c.edgeColorApplied && c.colorScope === 'disabled'), 'A composition path still enables automatic tone adjustment');
    const bleed = result.corrections && result.corrections[0].bleed;
    if (bleed) { const content = canvas(result.canvas.width - bleed.nativeX * 2, result.canvas.height - bleed.nativeY * 2); content.getContext('2d').drawImage(result.canvas, bleed.nativeX, bleed.nativeY, content.width, content.height, 0, 0, content.width, content.height); result.canvas = content; }
    return result;
  }
  const compose = (...args) => process('compose', ...args);
  async function monitoredPrepare(input, currentMask, ref, currentPlan, autoExpand = false, fullImage = false) {
    const reads = [], encoded = new Set(), external = new Set([input, currentMask, ref]);
    const originalRead = CanvasRenderingContext2D.prototype.getImageData, originalEncode = HTMLCanvasElement.prototype.toBlob;
    CanvasRenderingContext2D.prototype.getImageData = function (...args) { reads.push({ width: args[2], height: args[3] }); return originalRead.apply(this, args); };
    HTMLCanvasElement.prototype.toBlob = function (...args) { if (!external.has(this)) encoded.add(this); return originalEncode.apply(this, args); };
    let result;
    try { result = await process('prepare', input, currentMask, ref, currentPlan, autoExpand, fullImage); }
    finally { CanvasRenderingContext2D.prototype.getImageData = originalRead; HTMLCanvasElement.prototype.toBlob = originalEncode; }
    check(encoded.size > 0 && [...encoded].every(c => c.width === 0), 'Prepare retained full canvas backing stores while returning the normalized response');
    return { result, reads };
  }
  {
    const cases=[];
    for(const matte of ['#9c8e75','#000000','#ffffff','#808080']){
      const source=canvas(320,240),sc=source.getContext('2d');
      sc.fillStyle=matte;sc.fillRect(0,0,320,240);
      const gradient=sc.createLinearGradient(160,0,320,240);gradient.addColorStop(0,'#1f1710');gradient.addColorStop(1,'#dec9a5');
      sc.fillStyle=gradient;sc.fillRect(150,0,170,240);sc.fillStyle='#ffffff';sc.fillRect(250,100,40,60);
      cases.push({source,selectedRight:178,name:matte});
    }
    if(window.solidEdgeScreenshot)cases.push({source:await decode(window.solidEdgeScreenshot),selectedRight:519,name:'user-screenshot'});
    for(const f of cases){
      const source=f.source,W=source.width,H=source.height,selection=canvas(W,H),mc=selection.getContext('2d');
      mc.fillStyle='#fff';mc.fillRect(0,0,W,H);mc.clearRect(0,0,f.selectedRight,H);
      const p={width:W,height:H,paddedWidth:W,paddedHeight:H,left:0,top:0,canvasEdges:['left','top','right','bottom'],selectionFeatherFraction:0,selectionContextFraction:.1};
      const original=pixels(source).slice(),prepared=await process('prepare',source,selection,source,p),target=pixels(prepared.canvas),shared=await decode(prepared.mask),sm=pixels(shared);
      check(prepared.context.isEdgeFill&&prepared.context.directions.join(',')==='left'&&prepared.context.selectionFeatherFraction===0,'Solid left extension was not recognized: '+f.name);
      for(let y=0;y<H;y++)for(let x=0;x<W;x++){
        const at=(y*W+x)*4;
        if(x<f.selectedRight)check(sm[at+3]===0&&target[at+3]===0,'Selected matte or seam was preserved as scene content: '+f.name);
        if(sm[at+3]===255)for(let c=0;c<4;c++)check(target[at+c]===original[at+c],'Protected pixels moved or changed: '+f.name);
      }
      check(pixels(source).every((v,i)=>v===original[i]),'Source changed during solid edge preparation');
      if(f.name==='user-screenshot'){save('solid-left-target.png',prepared.canvas);save('solid-left-mask.png',shared);}
    }
    pass('solid beige, black, white and gray left extensions use outpainting, clear the complete selected strip and preserve protected coordinates, including the supplied screenshot when present');
  }
  {
    const source=canvas(240,140),selection=canvas(240,140),sc=source.getContext('2d'),mc=selection.getContext('2d');
    sc.fillStyle='#305070';sc.fillRect(0,0,240,140);mc.fillStyle='#fff';mc.fillRect(0,0,240,140);mc.clearRect(20,20,200,100);
    const p={width:240,height:140,paddedWidth:240,paddedHeight:160,left:0,top:10,canvasEdges:[],selectionFeatherFraction:0,selectionContextFraction:.1};
    const before=pixels(source).slice(),observed=await monitoredPrepare(source,selection,source,p),prepared=observed.result;
    const shared=await decode(prepared.mask),sm=pixels(shared),apiMask=pixels(await decode(prepared.images[1]));
    check(!prepared.context.isEdgeFill && prepared.context.selectionContextFraction===.1 && prepared.context.selectionTransition.band===0 && prepared.context.selectionTransition.contextBand===10,'Ordinary selection preserves its exact boundary and reserves 10% only for model context');
    for(let y=0;y<140;y++)for(let x=0;x<240;x++){
      const a=sm[(y*240+x)*4+3];
      if(x>=20&&x<220&&y>=20&&y<120)check(a===0,'Selection preparation shrank the authored selection');
      else check(a===255,'A zero-feather selection must not change any outside pixel');
      const apiAlpha=apiMask[((y+10)*240+x)*4+3];
      check(apiAlpha===0||apiAlpha===255,'Model guide still contains a gray feather');
      if(a<255)check(apiAlpha===0,'Model guide must include the entire returned transition');
    }
    check(sm[(70*240+19)*4+3]===255 && sm[(20*240+20)*4+3]===0,'The authored hard edge and right-angle corner must remain exact');
    check(pixels(source).every((v,i)=>v===before[i]),'Selection preparation changed source RGB');
    check(observed.reads.every(r=>r.height<=64),'Selection preparation read a full RGBA frame');
    const generated=canvas(480,320);generated.getContext('2d').fillStyle='#b45028';generated.getContext('2d').fillRect(0,0,480,320);
    const returned=await process('compose',generated,shared,null,p),rp=pixels(returned.canvas),rw=returned.canvas.width,rh=returned.canvas.height;
    const scaledMask=canvas(rw,rh);scaledMask.getContext('2d').imageSmoothingEnabled=false;scaledMask.getContext('2d').drawImage(shared,0,0,rw,rh);const scaled=pixels(scaledMask);
    for(let i=3;i<rp.length;i+=4)check(Math.abs(rp[i]-(255-scaled[i]))<=1,'Return shrank or feathered the prepared mask a second time');
    const center=(Math.floor(rh/2)*rw+Math.floor(rw/2))*4;
    check(rp[center+3]===255 && rp[center]===180 && rp[center+1]===80 && rp[center+2]===40,'Return feather changed the center or generated RGB');
    save('selection-transition-source.png',source);save('selection-transition-mask.png',shared);save('selection-transition-return.png',returned.canvas);
    check(apiMask[((70+10)*240+5)*4+3]===0&&sm[(70*240+5)*4+3]===255,'Model boundary must remain outside the returned feather');
    pass('ordinary zero-feather selection: full authored coverage, unchanged outside pixels, larger solid model guide and unchanged generated RGB');
    for(let cycle=0;cycle<8;cycle++){
      const global=await process('prepare',source,selection,source,p,false,true);
      const requestMask=await decode(global.images[1]), requestPixels=pixels(requestMask);
      check(global.context.selectionFeatherFraction===0 && pixels(await decode(global.mask)).every((v,i)=>i%4!==3 || v===0),'Global return mask retained local selection');
      for(let y=0;y<source.height;y++)for(let x=0;x<source.width;x++)
        check(requestPixels[((y+p.top)*requestMask.width+x+p.left)*4+3]===0,'Global request mask retained local selection');
      const whole=await compose(generated,shared,null,p,false,true);
      check(pixels(whole.canvas).every((v,i)=>i%4!==3 || v===255),'Deselected return lost coverage');
      const local=await compose(generated,shared,null,p);
      check(pixels(local.canvas).every((v,i)=>i%4!==3 || v===rp[i]),'Next local return inherited global coverage');
    }
    pass('eight alternating full and local returns preserve every alpha pixel with a previous soft mask');
    const material=await process('prepare',source,selection,source,{...p,material:true});
    check(material.context.selectionContextFraction===.1 && material.mask===prepared.mask,'Material selection must share the same exact authored mask');
    pass('selected stainless/material edits share the authored local mask without being converted to outpainting');
  }
  {
    // Regression: making the return mask exact must not leave calibration
    // sampling only its antialias fringe, or disable small background casts.
    const W=240,H=160,source=canvas(W,H),mask=canvas(W,H),generated=canvas(W,H);
    const sc=source.getContext('2d'),mc=mask.getContext('2d'),gc=generated.getContext('2d');
    sc.fillStyle='#a69890';sc.fillRect(0,0,W,H);
    sc.fillStyle='#a07860';sc.fillRect(0,H/2,W,H/2);
    const input=sc.getImageData(0,0,W,H),returned=sc.getImageData(0,0,W,H);
    for(let y=0;y<H;y++)for(let x=0;x<W;x++){
      const i=4*(y*W+x),added=x>=105&&x<135&&y>=65&&y<95;
      if(added)returned.data.set([35,80,225,255],i);
      else for(let c=0;c<3;c++)returned.data[i+c]+=[4,-2,6][c];
    }
    gc.putImageData(returned,0,0);mc.fillRect(0,0,W,H);mc.clearRect(40,30,160,100);
    const p={width:W,height:H,paddedWidth:W,paddedHeight:H,left:0,top:0,canvasEdges:[],selectionFeatherFraction:0,selectionContextFraction:.1,sourceSize:true};
    const prepared=await process('prepare',source,mask,source,p),shared=await decode(prepared.mask);
    const result=await compose(generated,shared,source,p),out=pixels(result.canvas),originalMask=pixels(mask);
    check(result.corrections[0].colorApplied,'Exact hard mask lost its independent color context');
    for(let i=3;i<out.length;i+=4)check(out[i]===255-originalMask[i],'Calibration enlarged or softened the authored hard return');
    for(const [x,y] of [[65,45],[175,110]]){
      const i=4*(y*W+x);
      for(let c=0;c<3;c++)check(Math.abs(out[i+c]-input.data[i+c])<=1,'Same-position background cast remained after hard-mask calibration');
    }
    const center=4*(80*W+120);
    for(let c=0;c<3;c++)check(out[center+c]===returned.data[center+c],'Calibration altered the new blue subject');
    pass('hard selection calibration uses independent background context, corrects both materials, preserves exact coverage and new subject color');
  }
  {
    const source=canvas(160,120),sc=source.getContext('2d');sc.fillStyle='#305070';sc.fillRect(0,0,160,120);
    for(const kind of ['thin-lasso','single-pixel','full-selection','soft-selection']){
      const m=canvas(160,120),ctx=m.getContext('2d'),data=ctx.createImageData(160,120);
      for(let y=0;y<120;y++)for(let x=0;x<160;x++){
        let a=255;
        if(kind==='thin-lasso' && x>10 && x<150 && Math.abs(y-(25+x*.35))<1.5)a=0;
        if(kind==='single-pixel' && x===80 && y===60)a=0;
        if(kind==='full-selection')a=0;
        if(kind==='soft-selection')a=Math.round(255*Math.max(0,Math.min(1,(Math.hypot(x-80,y-60)-20)/10)));
        data.data[(y*160+x)*4+3]=a;
      }
      ctx.putImageData(data,0,0);
      const plan={width:160,height:120,paddedWidth:160,paddedHeight:120,left:0,top:0,canvasEdges:[],sourceSize:true,selectionFeatherFraction:0,selectionContextFraction:.1};
      const prepared=await process('prepare',source,m,source,plan),shared=await decode(prepared.mask),maskPixels=pixels(shared);
      const returned=await compose(source,shared,null,plan),resultPixels=pixels(returned.canvas);
      for(let i=3;i<data.data.length;i+=4){
        if(data.data[i]<255)check(maskPixels[i]===data.data[i],kind+': original coverage disappeared');
        check(resultPixels[i]===255-maskPixels[i],kind+': return applied a second contraction/feather');
      }
      pass(kind+': actual WebView API and return preserve full original coverage, including small and soft selections');
    }
  }
  {
    const source = canvas(240, 80), sc = source.getContext('2d'); sc.fillStyle = '#fff'; sc.fillRect(0, 0, 240, 80);
    sc.fillStyle = '#304050'; sc.fillRect(16, 0, 208, 40); sc.fillStyle = '#a08060'; sc.fillRect(16, 40, 208, 40);
    const selectedSides = canvas(240, 80); selectedSides.getContext('2d').fillRect(20, 0, 200, 80);
    const sidePlan = { width: 240, height: 80, paddedWidth: 240, paddedHeight: 96, left: 0, top: 8 };
    const original = pixels(source).slice(), observed = await monitoredPrepare(source, selectedSides, source, sidePlan), prepared = observed.result;
    check(observed.reads.length > 0 && observed.reads.every(read => read.height <= 64 && read.width * read.height <= 262144), 'Edge preparation read full-resolution ImageData instead of bounded strips');
    check(prepared.context.isEdgeFill && prepared.context.overlapApplied && !prepared.context.capturedOverlap && prepared.context.overlapFraction === .1, 'Opaque selected sides did not opt into the shared 10% preparation');
    check(prepared.context.directions.join(',') === 'left,right', 'Opaque side selection was classified as the wrong outpaint directions');
    check(prepared.images.length === 2 && prepared.detailAnchor === source.toDataURL('image/png'), 'Prepare added an anchor to API images or changed the original detail anchor');
    const shared = await decode(prepared.mask), sm = pixels(shared), target = pixels(prepared.canvas), padded = pixels(await decode(prepared.images[1]));
    const sourceAlpha = (x, y) => sm[(y * 240 + x) * 4 + 3], targetAt = (x, y) => ((y + 8) * 240 + x) * 4;
    check(sourceAlpha(35, 40) === 0 && sourceAlpha(36, 40) === 27 && sourceAlpha(38, 40) === 165 && sourceAlpha(40, 40) === 255, 'Manual edge preparation did not produce the exact 10% feather and protected core');
    for (let y = 0; y < 80; y++) for (let x = 0; x < 240; x++) {
      const i = (y * 240 + x) * 4, at = targetAt(x, y);
      check(padded[at + 3] === sm[i + 3], 'API / return masks differ in their original source coordinates');
      check(target[at + 3] === (x < 20 || x >= 220 ? 0 : original[i + 3]), 'API target retained selected white matte or deleted a feather pixel');
      if (sm[i + 3] !== 0) for (let c = 0; c < 4; c++) check(target[at + c] === original[i + c], 'Prepare changed retained source RGBA or moved the water line');
    }
    check(target[3] === 0 && padded[3] === 255, 'Outpaint proportional padding did not retain its transparent target / protected mask roles');
    check(pixels(source).every((v, i) => v === original[i]), 'API target preparation changed the original source canvas');
    const repeated = await process('prepare', source, shared, source, { ...sidePlan, outpaintOverlap: .1 }, true);
    const repeatedMask = pixels(await decode(repeated.mask));
    check(repeated.context.capturedOverlap && !repeated.context.overlapApplied && repeated.context.overlapFraction === .1 && repeatedMask.every((v, i) => v === sm[i]), 'An already captured 10% rim was expanded again during preparation');
    pass('actual WebView prepare: opaque white side selections share one 10% mask, retain source RGBA, send transparent targets and never repeat captured overlap');
    const croppedSides = await process('prepare', source, selectedSides, source, { ...sidePlan, canvasEdges: ['top', 'bottom'] });
    const croppedPixels = pixels(croppedSides.canvas), croppedMask = pixels(await decode(croppedSides.mask)), selectedPixels = pixels(selectedSides);
    check(!croppedSides.context.isEdgeFill && !croppedSides.context.overlapApplied && croppedSides.context.directions.length === 0, 'A cropped context edge was mistaken for the Photoshop document edge');
    check(croppedMask.every((v, i) => v === selectedPixels[i]) && croppedPixels[targetAt(0, 40) + 3] === 255, 'A normal selection at the context border was made transparent or expanded');
    const rightOnly = await process('prepare', source, selectedSides, source, { ...sidePlan, canvasEdges: ['right'] }), rightOnlyMask = pixels(await decode(rightOnly.mask));
    check(rightOnly.context.directions.join(',') === 'right' && rightOnlyMask[(40 * 240 + 20) * 4 + 3] === 255 && rightOnlyMask[(40 * 240 + 219) * 4 + 3] === 0, 'Document edge filtering reopened an unrelated protected side');
    pass('actual WebView prepare: only real document edges enter outpainting, while cropped context borders retain ordinary selection behavior');
    const materialSides = await process('prepare', source, selectedSides, source, { ...sidePlan, material: true }), materialMask = pixels(await decode(materialSides.mask)), materialPixels = pixels(materialSides.canvas);
    check(!materialSides.context.isEdgeFill && !materialSides.context.overlapApplied && materialSides.context.reason === 'object-workflow', 'A material edge edit was converted into scene outpainting');
    check(materialMask.every((v, i) => v === selectedPixels[i]) && materialPixels[targetAt(0, 40) + 3] === 255 && !materialSides.detailAnchor, 'Material preparation changed its original mask, source transparency or references');
    pass('actual WebView prepare: material workflows keep normal edge selections and never implicitly activate outpainting');
    for (const fast of [
      { name: 'full image', currentPlan: { ...sidePlan, outpaintOverlap: .15 }, fullImage: true },
      { name: 'material', currentPlan: { ...sidePlan, material: true } },
      { name: 'interior document region', currentPlan: { ...sidePlan, canvasEdges: [] } }
    ]) {
      const measured = await monitoredPrepare(source, selectedSides, source, fast.currentPlan, false, !!fast.fullImage), result = measured.result;
      check(measured.reads.length === 0 && !result.context.isEdgeFill && !result.detailAnchor && (fast.fullImage || result.mask === selectedSides.toDataURL('image/png')), fast.name + ' missed its zero-read preparation path');
      const originalTarget = pixels(result.canvas);
      check(originalTarget[0] === 128 && originalTarget[3] === 255 && originalTarget[targetAt(0, 40) + 3] === 255, fast.name + ' changed original target pixels or padding');
    }
    const automatic = await monitoredPrepare(source, shared, source, { ...sidePlan, canvasEdges: [], material: true, outpaintOverlap: .15 }, true);
    check(automatic.reads.length > 0 && automatic.result.context.isEdgeFill && automatic.result.context.capturedOverlap && !automatic.result.context.overlapApplied, 'Automatic expansion was incorrectly skipped by an ordinary/material fast-path guard');
    pass('actual WebView prepare: global/material/interior fast paths read zero RGBA pixels, expansion still runs, and canvases release before the bridge ACK');
    const interiorSource = canvas(120, 80), isc = interiorSource.getContext('2d'); isc.fillStyle = '#406080'; isc.fillRect(0, 0, 120, 80);
    const interiorMask = canvas(120, 80), imc = interiorMask.getContext('2d'); imc.fillRect(0, 0, 120, 80); imc.clearRect(40, 20, 40, 40);
    const interiorPlan = { width: 120, height: 80, paddedWidth: 120, paddedHeight: 96, left: 0, top: 8 };
    const interior = await process('prepare', interiorSource, interiorMask, interiorSource, interiorPlan), ip = pixels(interior.canvas), originalMask = pixels(interiorMask), returnedMask = pixels(await decode(interior.mask));
    check(!interior.context.isEdgeFill && !interior.context.overlapApplied && interior.context.overlapFraction === 0 && !interior.detailAnchor, 'An ordinary interior selection was silently converted to outpainting');
    check(returnedMask.every((v, i) => v === originalMask[i]), 'An interior selection mask changed in preparation');
    check(ip[0] === 128 && ip[1] === 128 && ip[2] === 128 && ip[3] === 255, 'Ordinary interior preparation lost its original gray frame padding');
    const center = ((40 + 8) * 120 + 60) * 4; check(ip[center] === 64 && ip[center + 1] === 96 && ip[center + 2] === 128 && ip[center + 3] === 255, 'Ordinary selected image content was erased or recolored');
    pass('actual WebView prepare: ordinary interior selections retain their original mask, selected RGB and gray frame padding');
  }
  {
    const wide = 4096, tall = 2177, source = canvas(wide, tall), selected = canvas(wide, tall), sc = source.getContext('2d'), sm = selected.getContext('2d');
    sc.fillStyle = '#fff'; sc.fillRect(0, 0, wide, tall); sc.fillStyle = '#406080'; sc.fillRect(256, 0, wide - 512, tall); sm.fillRect(256, 0, wide - 512, tall);
    const largePlan = { width: wide, height: tall, paddedWidth: wide, paddedHeight: tall + 2, left: 0, top: 1, canvasEdges: ['left', 'right', 'top', 'bottom'] };
    const measured = await monitoredPrepare(source, selected, source, largePlan), result = measured.result, shared = await decode(result.mask), outputMask = await decode(result.images[1]);
    check(result.context.isEdgeFill && result.context.directions.join(',') === 'left,right' && result.context.overlapApplied, '4K edge selection lost exact detection');
    check(measured.reads.length > 100 && measured.reads.every(read => read.height <= 64 && read.width * read.height <= 262144), '4K prepare allocated a full-frame RGBA read');
    const tc = result.canvas.getContext('2d'), mc = shared.getContext('2d'), pc = outputMask.getContext('2d');
    for (const y of [0, 63, 64, 127, 128, 2175, 2176]) for (const x of [0, 255, 256, 470, 480, 500, 543, 544, 2048, 3552, 3553, 3839, 4095]) {
      const alpha = mc.getImageData(x, y, 1, 1).data[3], target = tc.getImageData(x, y + 1, 1, 1).data;
      check(pc.getImageData(x, y + 1, 1, 1).data[3] === alpha && target[3] === (x < 256 || x >= 3840 ? 0 : 255), '4K strip boundary changed the shared mask or target at ' + x + ',' + y);
      if (alpha !== 0) check(target[0] === 64 && target[1] === 96 && target[2] === 128, '4K preparation changed retained RGB');
    }
    check(tc.getImageData(0, 0, 1, 1).data[3] === 0 && pc.getImageData(0, 0, 1, 1).data[3] === 255, '4K preparation changed padding roles');
    for (const c of [source, selected, result.canvas, shared, outputMask]) c.width = 0;
    pass('actual WebView prepare: 4096x2177 edges retain exact mask/RGB across 63/64 and the final row with at most 1 MiB per RGBA read');
  }
  function geometryColor(result, expected, tolerance, bias = [0, 0, 0]) {
    const c = result.canvas, p = pixels(c), expandedMask = canvas(c.width, c.height), ec = expandedMask.getContext('2d', { willReadFrequently: true, colorSpace: 'srgb' }); ec.imageSmoothingEnabled = false; ec.imageSmoothingQuality = 'high'; ec.drawImage(maskImage, 0, 0, c.width, c.height); const alpha = pixels(expandedMask);
    let error = 0, n = 0;
    for (let y = 0; y < c.height; y++) for (let x = 0; x < c.width; x++) {
      const i = (y * c.width + x) * 4, sx = (x + .5) / c.width * w, sy = (y + .5) / c.height * h, r = radius(sx, sy);
      check(Math.abs(p[i + 3] - (255 - alpha[i + 3])) <= 1, 'Irregular / feathered selection alpha moved at ' + x + ',' + y + ': ' + p[i + 3] + ' expected ' + (255 - alpha[i + 3]));
      if (r > .5 && r < .85) { for (let ch = 0; ch < 3; ch++) error += Math.abs(p[i + ch] - scene(sx, sy, ch) - bias[ch]); n += 3; }
    }
    check(error / n < tolerance, 'Aligned ring RGB error ' + error / n + '; ' + JSON.stringify(result.corrections));
    if (expected) {
      const m = result.corrections[0].transform;
      for (const [x, y] of [[30, 30], [440, 30], [30, 290], [440, 290]]) {
        const delta = Math.hypot((m.a - expected.a) * x + (m.c - expected.c) * y + m.tx - expected.tx, (m.b - expected.b) * x + (m.d - expected.d) * y + m.ty - expected.ty);
        check(delta < .65, 'Registration landmark error ' + delta + '; ' + JSON.stringify(m));
      }
    }
    return error / n;
  }
  const identity = { a: 1, b: 0, c: 0, d: 1, tx: 0, ty: 0 };
  const fullMask=canvas(w,h), fullReturn=frame(identity,[16,-7,12],true);
  // A blank mask is the explicit full-image path in production. Keep this
  // case native instead of treating it as a hard local selection.
  const fullResult=await process('compose', fullReturn, fullMask, reference, plan, false, true);
  const fullPixels=pixels(fullResult.canvas), withoutOriginal=await process('compose', fullReturn, fullMask, null, plan, false, true);
  check(fullResult.canvas.width === withoutOriginal.canvas.width && fullResult.canvas.height === withoutOriginal.canvas.height, 'Reference matching changed the native return dimensions');
  const expectedPixels=pixels(withoutOriginal.canvas);
  check(!fullResult.corrections[0].alignmentApplied && !fullResult.corrections[0].colorApplied && !fullResult.corrections[0].seamApplied && !fullResult.corrections[0].bleed,'Manual whole-frame selection must not opt into global color matching');
  for(let i=0;i<fullPixels.length;i+=4){check(fullPixels[i+3]===255,'Full-image output was masked away');for(let c=0;c<3;c++)check(fullPixels[i+c]===expectedPixels[i+c],'Original image altered the full-image generated result');}
  pass('actual WebView bridge: manual whole-frame selection retains every pixel without implicitly enabling global color matching');
  let result = await process('prepare', reference);
  check(result.canvas.width === 480 && result.canvas.height === 360, 'Prepared frame size incorrect');
  let preparedPixels = pixels(result.canvas); check(preparedPixels[0] === 128 && preparedPixels[3] === 255, 'Prepared frame padding changed');
  for (const [x, y] of [[30, 30], [240, 160], [440, 290]]) {
    const at = ((y + plan.top) * 480 + x) * 4, original = (y * w + x) * 4;
    for (let c = 0; c < 4; c++) check(preparedPixels[at + c] === rp.data[original + c], 'Input coordinate mapping changed');
  }
  const preparedMask = pixels(await decode(result.images[1])); check(preparedMask[3] === 255 && preparedMask[((160 + plan.top) * 480 + 240) * 4 + 3] === 0, 'Prepared mask frame mapping changed');
  pass('actual WebView bridge: API reference and mask padding use the same exact input coordinates');
  result = await compose(frame(identity));
  check(result.canvas.width === 960 && result.canvas.height === 683 && result.effectiveWidth===960, 'Native input width or crop geometry lost');
  check(!result.corrections[0].alignmentApplied && !result.corrections[0].colorApplied, 'No-op changed geometry / colors');
  geometryColor(result, null, 1.1); pass('actual WebView bridge: no-op preserves geometry/color, document pixels and irregular feathered alpha');
  const expected = { a: 1.018, b: -.006, c: .004, d: .986, tx: 3.6, ty: -1.8 }, generated = frame(expected, [9, -4, 6], true);
  result = await compose(generated);
  check(result.corrections[0].alignmentApplied && result.corrections[0].colorApplied && result.corrections[0].colorScope === 'protected-background', 'Geometry correction was lost or RGB correction remains enabled: ' + JSON.stringify(result.corrections));
  const error = geometryColor(result, expected, 2.3, [0, 0, 0]), p = pixels(result.canvas), i = (Math.floor(result.canvas.height / 2) * result.canvas.width + result.canvas.width / 2) * 4;
  check(Math.abs(p[i] - 224) < 4 && Math.abs(p[i + 1] - 46) < 4, 'API tone or newly generated center was changed');
  save('reference.png', reference); save('generated.png', generated); save('corrected.png', result.canvas); save('mask.png', mask);
  pass('actual WebView bridge: translation/scale/rotation corrected and protected RGB cast corrected; landmark error <0.65px, ring RGB error ' + error.toFixed(2) + ', new content retained');
  const neutralAligned = await compose(frame(expected, [0, 0, 0], true)); save('aligned-neutral.png', neutralAligned.canvas);
  result = await compose(frame(expected, [9, -4, 6], true, 4096, 3276), mask, reference, { width: 3000, height: 2000, paddedWidth: 3000, paddedHeight: 2250, left: 0, top: 125 });
  check(result.canvas.width === 4096 && result.canvas.height === 2912 && result.effectiveWidth===4096 && result.corrections[0].analysisWidth === 640, '4K native output or bounded analysis lost');
  geometryColor(result, null, 2.3, [0, 0, 0]); pass('actual WebView bridge: 3000x2000 context / 4K output corrects background cast on the document grid with bounded geometry analysis');
  const edgeMask = canvas(w, h), emc = edgeMask.getContext('2d'); emc.fillRect(0, 0, w / 2, h);
  result = await compose(frame({ ...identity, tx: 8 }), edgeMask);
  check(result.corrections[0].alignmentApplied && result.corrections[0].transform.edgeExtended, 'Reliable internal registration was rejected at the far API edge: ' + JSON.stringify(result.corrections));
  let edgePixels = pixels(result.canvas);
  for (let y = 0; y < result.canvas.height; y++) for (let x = Math.ceil(result.canvas.width * .60); x < result.canvas.width; x++) check(edgePixels[(y * result.canvas.width + x) * 4 + 3] === 255, 'Edge registration introduced a transparent hole beyond the intended selection transition at ' + x + ',' + y + ' alpha=' + edgePixels[(y * result.canvas.width + x) * 4 + 3] + '; ' + JSON.stringify(result.corrections));
  pass('actual WebView bridge: reliable registration retains opaque coverage at selected canvas edges');
  result = await compose(frame({ ...identity, tx: 17 }), edgeMask);
  check(!result.corrections[0].alignmentApplied && result.corrections[0].transform.rejected === 'edge-coverage', 'Substantial missing image content was extended: ' + JSON.stringify(result.corrections));
  pass('actual WebView bridge: registration requiring more than 2% of missing API edge content remains rejected');
  const hardMask = canvas(w, h), hmc = hardMask.getContext('2d'); hmc.fillRect(0, 0, w, h); hmc.clearRect(100, 60, 280, 200);
  const localCast = frame(identity), lcc = localCast.getContext('2d'), lcp = lcc.getImageData(0, 0, localCast.width, localCast.height);
  for (let y = 0; y < localCast.height; y++) for (let x = 0; x < localCast.width; x++) {
    const sx = (x + .5) / localCast.width * plan.paddedWidth, sy = (y + .5) / localCast.height * plan.paddedHeight - plan.top;
    if (sx >= 100 && sx < 380 && sy >= 60 && sy < 260) { const i = (y * localCast.width + x) * 4; lcp.data[i] += 24; lcp.data[i + 1] += 16; }
  }
  lcc.putImageData(lcp, 0, 0);
  result = await compose(localCast, hardMask); check(!result.corrections[0].seamApplied && result.corrections[0].selectionFeather === 0 && !result.corrections[0].edgeColorApplied, 'Legacy rectangle must retain its entire authored coverage');
  const rawLocal = await compose(localCast, hardMask, null), rawLocalPixels = pixels(rawLocal.canvas);
  const hardPixels = pixels(result.canvas), scaledSource = canvas(result.canvas.width, result.canvas.height); scaledSource.getContext('2d').drawImage(reference, 0, 0, scaledSource.width, scaledSource.height); const hardReference = pixels(scaledSource);
  const edgeX = Math.floor(100 * result.canvas.width / w), centerX = Math.floor(240 * result.canvas.width / w), sampleY = Math.floor(160 * result.canvas.height / h);
  const edgeAt = (sampleY * result.canvas.width + edgeX) * 4, centerAt = (sampleY * result.canvas.width + centerX) * 4;
  check(hardPixels.every((v, i) => v === rawLocalPixels[i]), 'Local API RGB or exact mask changed due to reference color matching');
  check(hardPixels[edgeAt + 3] === 255 && hardPixels[centerAt + 3] === 255, 'The hard rectangle edge and center must stay opaque');
  check(hardPixels[centerAt] - hardReference[centerAt] > 20, 'Edge blend replaced the newly generated center');
  save('hard-edge-original.png', reference); save('hard-edge-generated.png', localCast); save('hard-edge-corrected.png', result.canvas);
  pass('actual WebView bridge: hard rectangles retain sharp interior corners, preserve generated center RGB, and do not match reference color');
  const authoredMask = canvas(w,h), amc = authoredMask.getContext('2d'); amc.drawImage(hardMask,0,0);
  const authored = amc.getImageData(0,0,w,h); authored.data[(80*w+100)*4+3]=128; amc.putImageData(authored,0,0);
  const authoredResult = await compose(localCast,authoredMask), authoredExpected = canvas(authoredResult.canvas.width,authoredResult.canvas.height);
  const authoredExpectedImage = new Image(); authoredExpectedImage.src=authoredMask.toDataURL('image/png'); await authoredExpectedImage.decode();
  const authoredExpectedContext = authoredExpected.getContext('2d',{willReadFrequently:true,colorSpace:'srgb'}); authoredExpectedContext.imageSmoothingEnabled=false; authoredExpectedContext.imageSmoothingQuality='high';
  authoredExpectedContext.drawImage(authoredExpectedImage,0,0,authoredExpected.width,authoredExpected.height);
  const authoredPixels=pixels(authoredResult.canvas), authoredAlpha=pixels(authoredExpected);
  check(!authoredResult.corrections[0].selectionFeather,'An authored fractional selection received a second feather');
  for(let i=3;i<authoredPixels.length;i+=4)check(Math.abs(authoredPixels[i]-(255-authoredAlpha[i]))<=1,'Authored fractional mask changed at '+((i-3)/4)+' actual='+authoredPixels[i]+' expected='+(255-authoredAlpha[i]));
  pass('actual WebView bridge: even a single authored fractional mask pixel bypasses the automatic hard-rectangle feather');
  const expandedReference = canvas(w, h), erc = expandedReference.getContext('2d'); erc.drawImage(reference, 0, 0); erc.clearRect(0, 0, w, 40); erc.clearRect(0, 280, w, 40); erc.clearRect(0, 40, 64, 240); erc.clearRect(416, 40, 64, 240);
  const erp = erc.getImageData(0, 0, w, h); for (let y = 40; y < 280; y++) erp.data[(y * w + 64) * 4 + 3] = 128; erc.putImageData(erp, 0, 0);
  const expandedMask = canvas(w, h); expandedMask.getContext('2d').drawImage(expandedReference, 0, 0);
  result = await compose(frame({ ...identity, d: 1.009, ty: -1.2 }), expandedMask, expandedReference, plan, true);
  check(result.corrections[0].alignmentApplied && result.corrections[0].seamApplied, 'Transparent expansion lacks alignment / overlap: ' + JSON.stringify(result.corrections));
  const expandedPixels = pixels(result.canvas), sourceAtOutput = canvas(result.canvas.width, result.canvas.height); sourceAtOutput.getContext('2d').drawImage(expandedReference, 0, 0, sourceAtOutput.width, sourceAtOutput.height); const expandedSource = pixels(sourceAtOutput);
  for (let i = 3; i < expandedPixels.length; i += 4) check(expandedPixels[i] + expandedSource[i] * (1 - expandedPixels[i] / 255) >= 254.5, 'Transparent expansion left a seam / coverage gap at pixel ' + ((i - 3) / 4));
  const composite = canvas(result.canvas.width, result.canvas.height), cc = composite.getContext('2d'); cc.drawImage(sourceAtOutput, 0, 0); cc.drawImage(result.canvas, 0, 0); save('outpaint-no-gaps.png', composite);
  const bleed = result.corrections[0].bleed, outputPixels = pixels(result.outputCanvas);
  check(bleed && bleed.targetX >= 2 && bleed.targetY >= 2 && result.outputCanvas.width === result.canvas.width + 2 * bleed.nativeX && result.outputCanvas.height === result.canvas.height + 2 * bleed.nativeY, 'Outpaint bleed padding dimensions are incorrect');
  for (const x of [0, .5, 127, result.canvas.width - .5, result.canvas.width]) check(Math.abs(-bleed.targetX + (bleed.nativeX + x) * (plan.width + 2 * bleed.targetX) / result.outputCanvas.width - x * plan.width / result.canvas.width) < 1e-9, 'Horizontal bleed changed original content coordinates');
  for (const y of [0, .5, 79, result.canvas.height - .5, result.canvas.height]) check(Math.abs(-bleed.targetY + (bleed.nativeY + y) * (plan.height + 2 * bleed.targetY) / result.outputCanvas.height - y * plan.height / result.canvas.height) < 1e-9, 'Vertical bleed changed original content coordinates');
  for (let y = 0; y < result.outputCanvas.height; y++) for (let x = 0; x < result.outputCanvas.width; x++) {
    const sx = Math.max(0, Math.min(result.canvas.width - 1, x - bleed.nativeX)), sy = Math.max(0, Math.min(result.canvas.height - 1, y - bleed.nativeY)), from = (sy * result.canvas.width + sx) * 4, to = (y * result.outputCanvas.width + x) * 4;
    for (let c = 0; c < 4; c++) check(outputPixels[to + c] === expandedPixels[from + c], 'Padded outpaint resampled content or failed to copy an edge pixel');
  }
  save('outpaint-reference.png', expandedReference); save('outpaint-patch.png', result.outputCanvas); saveJson('outpaint-placement.json', { bleed, width: w, height: h, contentWidth: result.canvas.width, contentHeight: result.canvas.height });
  const resizedOutpaint = canvas(w, h), roc = resizedOutpaint.getContext('2d', { willReadFrequently: true, colorSpace: 'srgb' }); roc.imageSmoothingEnabled = true; roc.imageSmoothingQuality = 'high'; roc.drawImage(expandedReference, 0, 0); roc.drawImage(result.outputCanvas, -bleed.targetX, -bleed.targetY, w + bleed.targetX * 2, h + bleed.targetY * 2); const resizedAlpha = pixels(resizedOutpaint);
  for (let i = 3; i < resizedAlpha.length; i += 4) check(resizedAlpha[i] >= 254, 'Separately resized source / patch reopened an inner edge or corner gap at target pixel ' + ((i - 3) / 4));
  save('outpaint-target-composite.png', resizedOutpaint);
  pass('actual WebView bridge: automatic outpaint extends copied native edge pixels outside the document with exact original content mapping');
  pass('actual WebView bridge: outpaint fills all blank / antialiased canvas pixels with alpha overlap inside the source');
  const expandedTone = frame(identity, [12, -4, 7]), toneOutpaint = await compose(expandedTone, expandedMask, expandedReference, plan, true);
  const rawOutpaint = await compose(expandedTone, expandedMask, null, plan, true), toneOutpaintPixels = pixels(toneOutpaint.canvas), rawOutpaintPixels = pixels(rawOutpaint.canvas);
  for (let y = 0; y < Math.floor(toneOutpaint.canvas.height * .08); y++) for (let x = 0; x < toneOutpaint.canvas.width; x++) {
    const at = (y * toneOutpaint.canvas.width + x) * 4;
    for (let ch = 0; ch < 4; ch++) check(toneOutpaintPixels[at + ch] === rawOutpaintPixels[at + ch], 'Outpaint changed API color in transparent canvas area');
  }
  pass('actual WebView bridge: outpaint preserves API RGB tone in new canvas while repairing alpha coverage');
  const overlapMask = await decode(window.capturedOutpaintMask), overlapPlan = { ...plan, outpaintOverlap: .15 };
  const overlapReference=canvas(w,h), orc=overlapReference.getContext('2d');orc.drawImage(expandedReference,0,0);const orp=orc.getImageData(0,0,w,h);orp.data[(160*w+220)*4+3]=128;orc.putImageData(orp,0,0);
  const overlapPrepared = await process('prepare', overlapReference, overlapMask, overlapReference, overlapPlan);
  const overlapForApi = await decode(overlapPrepared.images[1]), overlapApiPixels = pixels(overlapForApi), capturedPixels = pixels(overlapMask);
  for(let y=0;y<h;y++)for(let x=0;x<w;x++)check(overlapApiPixels[((y+plan.top)*plan.paddedWidth+x)*4+3]===capturedPixels[(y*w+x)*4+3],'15% API mask moved or changed after capture');
  result = await compose(frame(identity), overlapMask, overlapReference, overlapPlan, true);
  const exactOverlap = await compose(frame(identity), overlapMask, null, overlapPlan, true), overlapPixels = pixels(result.canvas), exactPixels = pixels(exactOverlap.canvas);
  check(result.corrections[0].overlapFraction===.15 && result.corrections[0].seamWidth===0,'New outpaint did not use captured proportional overlap');
  for(let y=0;y<result.canvas.height;y++)for(let x=0;x<result.canvas.width;x++){
    const sx=x/result.canvas.width*w,sy=y/result.canvas.height*h,i=(y*result.canvas.width+x)*4+3;
    if(Math.abs(sx-220)<5 && Math.abs(sy-160)<5)continue;
    check(overlapPixels[i]===exactPixels[i],'Composition eroded the captured 15% inner boundary a second time');
  }
  const outputAt = (x,y) => (Math.floor(y/h*result.canvas.height)*result.canvas.width+Math.floor(x/w*result.canvas.width))*4+3;
  check(overlapPixels[outputAt(69,160)]===255 && overlapPixels[outputAt(130,160)]===0 && overlapPixels[outputAt(240,160)]===0,'Proportional editable rim or protected core changed');
  const overlapComposite=canvas(w,h), occ=overlapComposite.getContext('2d');occ.imageSmoothingQuality='high';occ.drawImage(overlapReference,0,0);
  const ob=result.corrections[0].bleed;occ.drawImage(result.outputCanvas,-ob.targetX,-ob.targetY,w+ob.targetX*2,h+ob.targetY*2);
  const overlapCoverage=pixels(overlapComposite);for(let i=3;i<overlapCoverage.length;i+=4)check(overlapCoverage[i]>=254,'15% overlap reopened a resampled coverage gap');
  save('outpaint-overlap-15pct.png',overlapComposite);
  pass('actual WebView bridge: captured 15% rim reaches API and return unchanged, core stays protected, and downsampling leaves no alpha gap');
  const overlap4K=await compose(frame(identity,[0,0,0],false,4096,3072),overlapMask,overlapReference,overlapPlan,true), o4=overlap4K.corrections[0].bleed;
  const overlap4KComposite=canvas(w,h), o4c=overlap4KComposite.getContext('2d');o4c.imageSmoothingQuality='high';o4c.drawImage(overlapReference,0,0);o4c.drawImage(overlap4K.outputCanvas,-o4.targetX,-o4.targetY,w+o4.targetX*2,h+o4.targetY*2);
  const o4p=pixels(overlap4KComposite);for(let i=3;i<o4p.length;i+=4)check(o4p[i]>=254,'4K noninteger outpaint downsampling reopened a source transparency seam');
  save('outpaint-overlap-source.png',overlapReference);save('outpaint-overlap-4k.png',overlap4K.outputCanvas);saveJson('outpaint-overlap-4k-placement.json',{bleed:o4,width:w,height:h});
  pass('actual WebView bridge: 4K noninteger return retains full coverage at outer edges and an internal translucent hole');
  {
    const manualSource = canvas(w,h), msc = manualSource.getContext('2d'); msc.drawImage(reference,0,0);
    msc.fillStyle = '#fff'; msc.fillRect(0,0,64,h); msc.fillRect(416,0,64,h); msc.clearRect(216,156,8,8);
    const protectedMask = canvas(w,h), pmc = protectedMask.getContext('2d'); pmc.fillRect(64,0,352,h);
    const manualAnalysis = editContext.analyze(pixels(manualSource),pixels(protectedMask),w,h);
    check(manualAnalysis.isEdgeFill && manualAnalysis.directions.join(',') === 'left,right','Manual white-edge / protected-hole fixture lost its edge selection');
    const manualOverlap = editContext.overlap(pixels(protectedMask),w,h,manualAnalysis), manualData = pmc.createImageData(w,h); manualData.data.set(manualOverlap); pmc.putImageData(manualData,0,0);
    check(manualOverlap[(160*w+220)*4+3] === 255 && pixels(manualSource)[(160*w+220)*4+3] === 0,'Manual fixture does not explicitly protect its transparent core hole');
    const manualPlan = { ...plan, manualEdgeFill:true, outpaintOverlap:.15 };
    const manualResult = await compose(frame(identity,[0,0,0],false,4096,3072),protectedMask,manualSource,manualPlan,true), manualOutput = pixels(manualResult.canvas);
    const manualMaskImage = new Image(); manualMaskImage.src=protectedMask.toDataURL('image/png'); await manualMaskImage.decode();
    const expectedMask = canvas(manualResult.canvas.width,manualResult.canvas.height), emc = expectedMask.getContext('2d',{willReadFrequently:true,colorSpace:'srgb'}); emc.imageSmoothingEnabled=true; emc.imageSmoothingQuality='high'; emc.drawImage(manualMaskImage,0,0,expectedMask.width,expectedMask.height); const expectedAlpha = pixels(expectedMask);
    for(let i=3;i<manualOutput.length;i+=4)check(Math.abs(manualOutput[i]-(255-expectedAlpha[i]))<=1,'Manual edge fill reopened a protected source hole or changed its 15% side mask: pixel '+((i-3)/4)+', alpha '+manualOutput[i]+', expected '+(255-expectedAlpha[i]));
    const manualAt = (x,y) => (Math.floor(y/h*manualResult.canvas.height)*manualResult.canvas.width+Math.floor(x/w*manualResult.canvas.width))*4+3;
    check(manualOutput[manualAt(220,160)]===0 && manualOutput[manualAt(69,160)]===255 && manualOutput[manualAt(130,160)]===0,'Manual edge fill failed to retain its protected transparent core and editable 15% sides');
    check(manualResult.corrections[0].overlapFraction===.15 && manualResult.corrections[0].seamWidth===0,'Manual proportional side overlap metadata changed');
    save('manual-edge-protected-hole-4k.png',manualResult.outputCanvas);
    pass('actual WebView bridge: manual edge fill preserves protected transparent core holes and exact 15% side alpha through a noninteger 4K return');
  }
  result = await compose(frame(identity), expandedMask, expandedReference, plan, false);
  check(!result.corrections[0].bleed && result.outputCanvas === result.canvas, 'Manual selection inherited automatic outer bleed');
  const expandedMaskImage = new Image(); expandedMaskImage.src = expandedMask.toDataURL('image/png'); await expandedMaskImage.decode();
  const manualPixels = pixels(result.canvas), manualMask = canvas(result.canvas.width, result.canvas.height), mmc = manualMask.getContext('2d', { willReadFrequently: true, colorSpace: 'srgb' }); mmc.imageSmoothingEnabled = false; mmc.imageSmoothingQuality = 'high'; mmc.drawImage(expandedMaskImage, 0, 0, manualMask.width, manualMask.height); const manualAlpha = pixels(manualMask);
  for (let i = 3; i < manualPixels.length; i += 4) check(Math.abs(manualPixels[i] - (255 - manualAlpha[i])) <= 1, 'A manual selection inherited automatic outpaint coverage at pixel ' + ((i - 3) / 4) + ': alpha=' + manualPixels[i] + ' expected=' + (255 - manualAlpha[i]) + '; ' + JSON.stringify(result.corrections));
  pass('actual WebView bridge: the same transparent source with a manual selection preserves exact alpha without automatic overlap');
  const opaque = canvas(w, h); opaque.getContext('2d').fillRect(0, 0, w, h);
  const fullSelection = canvas(w, h);
  result = await compose(generated, fullSelection); check(!result.corrections[0].alignmentApplied && !result.corrections[0].colorApplied, 'No-context edit was guessed');
  pass('actual WebView bridge: full-selection edits with no stable context are left alone');
  async function unchangedGlobal(input, currentPlan = plan) {
    const result = await compose(input, fullSelection, reference, currentPlan, false, true);
    const baseline = await compose(input, fullSelection, null, currentPlan, false, true);
    const actual = pixels(result.canvas), expected = pixels(baseline.canvas);
    check(actual.length === expected.length && actual.every((v, i) => v === expected[i]), 'Global output colors differ from normalized API pixels');
    const correction = result.corrections[0];
    check(!correction.colorApplied && correction.colorScope === 'disabled' && correction.color.reason === 'disabled' && !correction.alignmentApplied && !correction.seamApplied, 'Global tone, geometry or edge matching remains active: ' + JSON.stringify(correction));
    return result;
  }
  const globalRed = frame(identity, [12, -4, 7], true);
  result = await unchangedGlobal(globalRed);
  const globalPixels = pixels(result.canvas), globalCenter = (Math.floor(result.canvas.height / 2) * result.canvas.width + Math.floor(result.canvas.width / 2)) * 4;
  check(globalPixels[globalCenter] === 227 && globalPixels[globalCenter + 1] === 46 && globalPixels[globalCenter + 2] === 117, 'Generated subject color was altered');
  save('tone-disabled-original.png', reference); save('tone-disabled-api-red.png', globalRed); save('tone-disabled-result-red.png', result.canvas);
  saveJson('tone-disabled-metadata.json', result.corrections[0]);
  pass('actual WebView bridge: red global API output and edited subject retain exact normalized RGBA values');
  await unchangedGlobal(frame(identity, [-8, 6, 14]));
  pass('actual WebView bridge: blue/green global API tone remains unchanged');
  await unchangedGlobal(frame(identity));
  pass('actual WebView bridge: neutral global output remains unchanged');
  result = await unchangedGlobal(frame(identity, [12, -4, 7], true, 4096, 3276), { width: 3000, height: 2000, paddedWidth: 3000, paddedHeight: 2250, left: 0, top: 125 });
  check(result.canvas.width === 4096, '4K global output lost native resolution');
  pass('actual WebView bridge: 4K global output retains every normalized API pixel without color correction');
  const random = frame(identity), rc = random.getContext('2d'), noise = rc.getImageData(0, 0, random.width, random.height); let seed = 123;
  for (let i = 0; i < noise.data.length; i += 4) for (let ch = 0; ch < 3; ch++) { seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0; noise.data[i + ch] = 20 + seed % 210; } rc.putImageData(noise, 0, 0);
  result = await compose(random); check(!result.corrections[0].alignmentApplied && !result.corrections[0].colorApplied, 'Unrelated output was forced to match');
  result = await compose(random, fullSelection, reference, plan, false, true); check(!result.corrections[0].colorApplied && !result.corrections[0].alignmentApplied, 'Unrelated full-frame pixels were used to guess a color transform');
  pass('actual WebView bridge: unrelated global content does not trigger an unreliable RGB transform');
  result = await compose(random, expandedMask, expandedReference, plan, true);
  check(!result.corrections[0].alignmentApplied && !result.corrections[0].colorApplied && result.corrections[0].seamApplied, 'Unrelated outpaint guessed geometry / colors or omitted alpha repair');
  let unrelatedPixels = pixels(result.canvas);
  for (let i = 3; i < unrelatedPixels.length; i += 4) check(unrelatedPixels[i] + expandedSource[i] * (1 - unrelatedPixels[i] / 255) >= 254.5, 'Low-correlation outpaint reopened an antialiased coverage gap');
  result = await compose(frame({ ...identity, tx: 17 }), expandedMask, expandedReference, plan, true);
  check(!result.corrections[0].alignmentApplied && result.corrections[0].transform.rejected === 'edge-coverage' && result.corrections[0].seamApplied, 'Rejected outpaint registration omitted independent alpha repair');
  unrelatedPixels = pixels(result.canvas);
  for (let i = 3; i < unrelatedPixels.length; i += 4) check(unrelatedPixels[i] + expandedSource[i] * (1 - unrelatedPixels[i] / 255) >= 254.5, 'Rejected registration reopened an antialiased coverage gap');
  pass('actual WebView bridge: automatic alpha coverage survives unrelated model output and rejected registration without guessing color / position');
  result = await compose(canvas(960, 768)); check(!result.corrections[0].alignmentApplied && !result.corrections[0].colorApplied, 'Transparent pixels used as evidence');
  result = await compose(canvas(960, 768), fullSelection, reference, plan, false, true); check(!result.corrections[0].colorApplied && pixels(result.canvas).every((v,i) => i % 4 !== 3 || v === 0), 'Transparent global output used as color evidence or made opaque');
  pass('actual WebView bridge: unrelated and transparent API output cannot trigger guessed transforms');
  result = await compose(generated, mask, null); check(!result.corrections[0].alignmentApplied && !result.corrections[0].colorApplied, 'Legacy no-reference path failed');
  result = await compose(frame(identity, [0, 0, 0], false, 512, 512), mask, reference); geometryColor(result, null, 1.7);
  check(result.canvas.width === 512 && result.canvas.height === 455 && result.effectiveWidth===512, 'Returned aspect was center cropped while retaining native pixels');
  pass('actual WebView bridge: mismatched API aspect removes only input padding; legacy no-reference composition works');
  const materialPlan={width:128,height:64,paddedWidth:128,paddedHeight:64,left:0,top:0,sourceSize:true,material:true};
  const metalSource=canvas(128,64),metalMask=canvas(128,64),metalGenerated=canvas(512,256);
  const metalContext=metalSource.getContext('2d');metalContext.fillStyle='#a08060';metalContext.fillRect(0,0,96,64);metalContext.clearRect(64,0,16,64);
  metalGenerated.getContext('2d').fillStyle='#c0c0c0';metalGenerated.getContext('2d').fillRect(0,0,512,256);
  result=await compose(metalGenerated,metalMask,metalSource,materialPlan,false,true);
  check(result.canvas.width===128 && result.canvas.height===64,'Material workflow changed source pixel dimensions');
  const metalPixels=pixels(result.canvas);for(let y=0;y<64;y++)for(let x=0;x<128;x++)check(metalPixels[(y*128+x)*4+3]===((x>=64&&x<80)||x>=96?0:255),'Material workflow filled source transparency');
  pass('material composition keeps original pixel dimensions and exact source transparency without auto outpainting');
  metalMask.getContext('2d').fillStyle='#fff';metalMask.getContext('2d').fillRect(0,0,32,64);
  result=await compose(metalGenerated,metalMask,metalSource,materialPlan,false,false);
  check(pixels(result.canvas)[3]===0 && pixels(result.canvas)[(40*4)+3]===255,'Material selection protection changed');
  pass('material workflow preserves selection protection while returning at source size');
  result=await compose(metalGenerated,canvas(128,64),metalSource,{...materialPlan,sourceSize:false},false,true);
  check(result.canvas.width===512 && result.canvas.height===256 && pixels(result.canvas)[(300*4)+3]===0,'Explicit high-resolution material output lost source alpha');
  pass('explicit high-resolution material output retains API pixels and source transparency');
  for(const nativePlan of window.nativeGeometryPlans){
    const nw=nativePlan.width,nh=nativePlan.height;
    check(nativePlan.paddedWidth===nw&&nativePlan.paddedHeight===nh&&nativePlan.left===0&&nativePlan.top===0,'Actual GenerationPlan adds padding to a matching native model frame');
    const nativeFrame=canvas(nw,nh),nativeContext=nativeFrame.getContext('2d'),nativeData=nativeContext.createImageData(nw,nh);
    for(let y=0;y<nh;y++)for(let x=0;x<nw;x++){const i=(y*nw+x)*4,gx=Math.floor(x/16),gy=Math.floor(y/16);nativeData.data[i]=(gx*13+gy*3)%256;nativeData.data[i+1]=(gx*5+gy*11)%256;nativeData.data[i+2]=(gx^gy)&255;nativeData.data[i+3]=255;}
    nativeContext.putImageData(nativeData,0,0);
    const nativeMask=canvas(nw,nh);
    const prepared=await process('prepare',nativeFrame,nativeMask,null,nativePlan);
    check(prepared.canvas.width===nw&&prepared.canvas.height===nh,'Preparing a native-ratio canvas changes its dimensions');
    const preparedPixels=pixels(prepared.canvas);
    check(preparedPixels.length===nativeData.data.length&&preparedPixels.every((v,i)=>v===nativeData.data[i]),'Prepare inserted a gray border or resampled native content');
    const nativeResult=await process('compose',prepared.canvas,nativeMask,null,nativePlan,false,true);
    check(nativeResult.canvas.width===nw&&nativeResult.canvas.height===nh,'Matching native output was cropped or resized');
    const nativePixels=pixels(nativeResult.canvas);
    check(nativePixels.length===nativeData.data.length&&nativePixels.every((v,i)=>v===nativeData.data[i]),'Native API return changed landmark pixels');
    pass('actual GenerationPlan + WebView prepare/compose: '+nw+'x'+nh+' retains every RGBA pixel at its original coordinate');
    if(nw===2752){save('native-wide-source.png',nativeFrame);save('native-wide-return.png',nativeResult.canvas);}
  }
  chrome.webview.postMessage({ command: 'test-complete' });
} catch (e) { chrome.webview.postMessage({ command: 'test-error', error: e.stack || e.message }); } })();
