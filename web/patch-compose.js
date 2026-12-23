'use strict';
function patchCanvasDimensions(crop, plan, expand) {
  const valid = (w, h) => Number.isSafeInteger(w) && Number.isSafeInteger(h) && w > 0 && h > 0 && w <= 32767 && h <= 32767 && w * h <= 64e6;
  if (!Number.isFinite(crop.width) || !Number.isFinite(crop.height) || crop.width <= 0 || crop.height <= 0) throw new Error('返回图片尺寸无效。');
  const width = Math.max(1, Math.round(crop.width)), height = Math.max(1, Math.round(crop.height));
  if (!valid(width, height)) throw new Error('返回图片超过合成上限：单边 32767 像素、总计 6400 万像素。');
  const padX = expand ? Math.max(1, Math.ceil(2 * width / plan.width)) : 0, padY = expand ? Math.max(1, Math.ceil(2 * height / plan.height)) : 0;
  const paddedWidth = width + padX * 2, paddedHeight = height + padY * 2;
  // Validate before even allocating the base canvas. Tiny document dimensions
  // can otherwise amplify a large API frame into an enormous padding surface.
  if (!valid(paddedWidth, paddedHeight)) throw new Error('自动扩图边缘延展后超过合成上限：单边 32767 像素、总计 6400 万像素。请缩小处理范围或降低返回分辨率。');
  return { width, height, padX, padY, paddedWidth, paddedHeight };
}
let presetTable;
async function userPresetPixels(trace = () => {}) {
  if (!presetTable) presetTable = (async () => {
    const image = new Image();
    // decode() may remain pending when the native Photoshop parent is hidden
    // or minimized. Pixel processing requires load completion, not a presented
    // compositor frame. Register load/error before starting the resource.
    await new Promise((resolve, reject) => {
      image.onload = () => { trace('preset-loaded', {width:image.naturalWidth,height:image.naturalHeight});resolve(); };
      image.onerror = () => reject(new Error('无法读取调色预设，请重新安装完整插件。'));
      image.src = 'user-color-v1.png';
    });
    const canvas = document.createElement('canvas'); canvas.width = canvas.height = 4096;
    if (image.naturalWidth !== 4096 || image.naturalHeight !== 4096) throw new Error('调色预设数据尺寸有误');
    const context = canvas.getContext('2d', { colorSpace: 'srgb', willReadFrequently: true });
    context.drawImage(image, 0, 0);
    const data = context.getImageData(0, 0, 4096, 4096).data;
    canvas.width = 0;
    return data;
  })().catch(error => { presetTable = null; throw error; });
  return presetTable;
}
function grade(pixels, table) {
  if (!table) return;
  for (let i = 0; i < pixels.length; i += 4) {
    const rgb = (pixels[i + 2] << 16 | pixels[i + 1] << 8 | pixels[i]) * 4;
    pixels[i] = table[rgb]; pixels[i+1] = table[rgb+1]; pixels[i+2] = table[rgb+2];
  }
}
// Large pixel passes must return to the taskbar's event loop between chunks.
// Yield tasks rather than animation frames: normalization also runs hidden.
function patchCheck(signal) {
  if (signal?.aborted) throw new DOMException('图片处理已停止。', 'AbortError');
}
function patchAwait(promise, signal, onAbort) {
  patchCheck(signal);
  if (!signal) return promise;
  return new Promise((resolve, reject) => {
    const abort = () => { try { onAbort?.(); } finally { reject(new DOMException('图片处理已停止。', 'AbortError')); } };
    signal.addEventListener('abort', abort, { once: true });
    promise.then(resolve, reject).finally(() => signal.removeEventListener('abort', abort));
  });
}
async function patchYield(signal) {
  patchCheck(signal);
  if (globalThis.scheduler?.yield) await globalThis.scheduler.yield();
  else await new Promise(resolve => setTimeout(resolve, 0));
  patchCheck(signal);
}
async function patchPixelPass(pixels, transform, signal) {
  const chunk = 256 * 1024 * 4;
  for (let start = 0; start < pixels.length; start += chunk) {
    patchCheck(signal);
    transform(pixels.subarray(start, Math.min(start + chunk, pixels.length)));
    if (start + chunk < pixels.length) {
      await patchYield(signal);
    }
  }
}
async function patchPngDataUrl(canvas, signal) {
  patchCheck(signal);
  const blob = await patchAwait(new Promise((resolve, reject) => canvas.toBlob(value => value ? resolve(value) : reject(new Error('无法编码生成图片。')), 'image/png')), signal);
  patchCheck(signal);
  const reader = new FileReader();
  return patchAwait(new Promise((resolve, reject) => {
    reader.onload = () => resolve(reader.result);
    reader.onerror = () => reject(new Error('无法读取生成图片。'));
    reader.onabort = () => reject(new Error('生成图片读取已中止。'));
    reader.readAsDataURL(blob);
  }), signal, () => { if (reader.readyState === 1) reader.abort(); });
}
let patchAnalysisWorker, patchAnalysisDisabled = false, patchAnalysisId = 0;
const patchAnalysisPending = new Map();
function stopPatchAnalysis(error) {
  patchAnalysisDisabled = true;
  patchAnalysisWorker?.terminate(); patchAnalysisWorker = null;
  for (const pending of patchAnalysisPending.values()) { clearTimeout(pending.timer); pending.reject(error); }
  patchAnalysisPending.clear();
}
async function patchAnalysis(operation, args, trace, signal) {
  patchCheck(signal);
  if (!patchAnalysisDisabled && typeof Worker === 'function') {
    try {
      if (!patchAnalysisWorker) {
        patchAnalysisWorker = new Worker('patch-match-worker.js');
        patchAnalysisWorker.onmessage = ({data}) => {
          const pending = patchAnalysisPending.get(data.id); if (!pending) return;
          clearTimeout(pending.timer); patchAnalysisPending.delete(data.id);
          if (data.error) pending.reject(new Error(data.error)); else pending.resolve(data.result);
        };
        patchAnalysisWorker.onerror = () => stopPatchAnalysis(new Error('Image analysis worker unavailable'));
        patchAnalysisWorker.onmessageerror = () => stopPatchAnalysis(new Error('Image analysis response invalid'));
      }
      let requestId;
      const result = await patchAwait(new Promise((resolve, reject) => {
        const id = requestId = ++patchAnalysisId;
        const timer = setTimeout(() => stopPatchAnalysis(new Error('Image analysis worker timed out')), 10000);
        patchAnalysisPending.set(id, {resolve,reject,timer});
        // Clone the small analysis buffers: later correction still owns them.
        try { patchAnalysisWorker.postMessage({id,operation,args}); }
        catch (error) { clearTimeout(timer); patchAnalysisPending.delete(id); reject(error); }
      }), signal, () => {
        const pending = patchAnalysisPending.get(requestId);
        if (pending) { clearTimeout(pending.timer); patchAnalysisPending.delete(requestId); }
      });
      trace('analysis-worker', {operation});
      return result;
    } catch (error) {
      if (signal?.aborted) throw error;
      stopPatchAnalysis(error); trace('analysis-fallback', {operation});
    }
  }
  // Loading failure must not lose a saved model result. This is the same pure
  // algorithm, never a second provider request or a changed color policy.
  patchCheck(signal);
  return patchMatch[operation](...args);
}
function outpaintSeamPolicy(options = {}, plan = {}) {
  const smart = options.smartOutpaint === true;
  const capturedOverlap = !smart && options.autoExpand === true && Number(plan.outpaintOverlap) > 0;
  return { capturedOverlap, blendFallback: options.autoExpand === true && !smart && !capturedOverlap };
}
function smartOutpaintAlignmentError(options = {}, transform = {}) {
  if (options.smartOutpaint !== true) return '';
  if (transform.rejected === 'edge-coverage') return '智能扩图已停止自动回填：返回图无法覆盖原画面边缘，请保留当前文档并重试。';
  const samples = Number(transform.samples) || 0, correlation = Number(transform.correlation);
  if (samples >= 200 && Number.isFinite(correlation) && correlation < .62) return '智能扩图已停止自动回填：原图与模型返回的匹配度过低，请保留当前文档并重试。';
  return '';
}
// Make the actually empty, edge-connected canvas fully coverable after the
// host rescales the returned layer. Isolated transparent holes stay untouched,
// and the source-alpha protection mask remains authoritative.
function coverSmartOutpaintExterior(pixels, editMask, sourceRgba, sourceWidth, sourceHeight, width, height, crop) {
  if (pixels.length !== width * height * 4 || editMask.length !== pixels.length || sourceRgba.length !== sourceWidth * sourceHeight * 4) throw new Error('智能扩图透明区域数据尺寸无效。');
  const sourceAlpha=new Uint8Array(sourceWidth*sourceHeight);for(let i=0;i<sourceAlpha.length;i++)sourceAlpha[i]=sourceRgba[i*4+3];
  const exterior = new Uint8Array(sourceAlpha.length), queue = new Uint32Array(sourceAlpha.length); let head = 0, tail = 0;
  function seed(x, y) { const at = y * sourceWidth + x; if (sourceAlpha[at]<255 && !exterior[at]) { exterior[at] = 1; queue[tail++] = at; } }
  for (let x = 0; x < sourceWidth; x++) { seed(x, 0); if (sourceHeight > 1) seed(x, sourceHeight - 1); }
  for (let y = 1; y + 1 < sourceHeight; y++) { seed(0, y); if (sourceWidth > 1) seed(sourceWidth - 1, y); }
  while (head < tail) {
    const at = queue[head++], x = at % sourceWidth, y = (at / sourceWidth) | 0;
    if (x && sourceAlpha[at-1]<255 && !exterior[at-1]) { exterior[at-1]=1; queue[tail++]=at-1; }
    if (x+1<sourceWidth && sourceAlpha[at+1]<255 && !exterior[at+1]) { exterior[at+1]=1; queue[tail++]=at+1; }
    if (y && sourceAlpha[at-sourceWidth]<255 && !exterior[at-sourceWidth]) { exterior[at-sourceWidth]=1; queue[tail++]=at-sourceWidth; }
    if (y+1<sourceHeight && sourceAlpha[at+sourceWidth]<255 && !exterior[at+sourceWidth]) { exterior[at+sourceWidth]=1; queue[tail++]=at+sourceWidth; }
  }
  for (let y=0;y<height;y++) for(let x=0;x<width;x++) {
    const sx=Math.max(0,Math.min(sourceWidth-1,Math.floor((x*crop.width/width+crop.left)*sourceWidth/crop.nativeWidth)));
    const sy=Math.max(0,Math.min(sourceHeight-1,Math.floor((y*crop.height/height+crop.top)*sourceHeight/crop.nativeHeight)));
    const i=(y*width+x)*4;
    const sourceIndex=(sy*sourceWidth+sx)*4, alpha=sourceRgba[sourceIndex+3];
    if (exterior[sy*sourceWidth+sx] && alpha<255) {
      if(alpha){const foreground=alpha/255;for(let c=0;c<3;c++)pixels[i+c]=Math.round(sourceRgba[sourceIndex+c]*foreground+pixels[i+c]*(1-foreground));}
      pixels[i+3]=255;
    }
  }
  return { exteriorPixels: tail, exterior };
}
// Extend the transition only inside opaque source pixels bordering exterior canvas.
// Strong edges (e.g. labels, hair and product outlines) get a shorter blend, while
// gentle wall/background grain keeps a wide, seamless transition.
function softenOutpaint(pixels,mask,rgba,w,h,exterior,sw=w,sh=h) {
  const seed=new Uint8Array(w*h);
  // Resample only the exterior membership. Never blur through an enclosed hole.
  for(let y=0;y<h;y++){
    const row=Math.floor(y*sh/h)*sw;
    for(let x=0;x<w;x++){
      const k=y*w+x;
      if(exterior[row+Math.floor(x*sw/w)])mask[k*4+3]=0;
      else seed[k]=255;
    }
  }
  const distance=applySelectionAlpha.edgeDistances(seed,w,h,true);
  const band=Math.max(24,Math.min(120,Math.round(Math.min(w,h)*.08)));
  for(let k=0;k<distance.length;k++){
    const d=distance[k]/3;
    if(!d || d>band)continue;
    const x=Math.floor((k%w)*sw/w),i=(Math.floor(Math.floor(k/w)*sh/h)*sw+x)*4;
    if(rgba[i+3]!==255)continue;
    let edge=0;
    for(let side=0;side<4;side++){
      if((!side && !x) || (side===1 && x===sw-1))continue;
      const p=i+(side===0?-4:side===1?4:side===2?-sw*4:sw*4);
      if(rgba[p+3]===255)for(let c=0;c<3;c++)edge=Math.max(edge,Math.abs(rgba[p+c]-rgba[i+c]));
    }
    const span=band/(1+Math.min(1.5,edge/25)),t=Math.min(1,(d-1)/span);
    mask[k*4+3]=Math.min(mask[k*4+3],Math.round(255*t*t*(3-2*t)));
  }
  return band;
}
// Align generated outpaint tone to the original pixels immediately bordering the
// seam (4..48px inside the protected image), decaying smoothly into far exterior.
function alignOutpaintSeamColor(pixels,rgba,w,h,exterior,sw=w,sh=h) {
  const seed=new Uint8Array(w*h);
  for(let y=0;y<h;y++){
    const row=Math.floor(y*sh/h)*sw;
    for(let x=0;x<w;x++)if(!exterior[row+Math.floor(x*sw/w)])seed[y*w+x]=255;
  }
  const distInside=applySelectionAlpha.edgeDistances(seed,w,h,true);
  let sr=0,sg=0,sb=0,gr=0,gg=0,gb=0,count=0;
  for(let k=0;k<distInside.length;k++){
    const d=distInside[k]/3;
    if(d<4 || d>48)continue;
    const x=Math.floor((k%w)*sw/w),y=Math.floor(Math.floor(k/w)*sh/h);
    const si=(y*sw+x)*4;
    if(rgba[si+3]!==255)continue;
    const gi=k*4;
    sr+=rgba[si];sg+=rgba[si+1];sb+=rgba[si+2];
    gr+=pixels[gi];gg+=pixels[gi+1];gb+=pixels[gi+2];
    count++;
  }
  if(count<64)return false;
  const dr=Math.max(-28,Math.min(28,(sr-gr)/count));
  const dg=Math.max(-28,Math.min(28,(sg-gg)/count));
  const db=Math.max(-28,Math.min(28,(sb-gb)/count));
  if(Math.abs(dr)<1.2 && Math.abs(dg)<1.2 && Math.abs(db)<1.2)return false;
  // Also measure distance outward into exterior so correction gently fades far away.
  const extSeed=new Uint8Array(w*h);
  for(let k=0;k<seed.length;k++)extSeed[k]=seed[k]?0:255;
  const distOutside=applySelectionAlpha.edgeDistances(extSeed,w,h,true);
  const decay=Math.max(200,Math.min(600,Math.round(Math.min(w,h)*.35)));
  for(let k=0;k<distInside.length;k++){
    const gi=k*4;
    let weight=0;
    if(!seed[k]){
      const outD=distOutside[k]/3;
      weight=Math.max(0.25,1-outD/decay*0.75);
    }else{
      const inD=distInside[k]/3;
      if(inD>0 && inD<=120)weight=1;
    }
    if(weight>0){
      pixels[gi]=Math.max(0,Math.min(255,Math.round(pixels[gi]+dr*weight)));
      pixels[gi+1]=Math.max(0,Math.min(255,Math.round(pixels[gi+1]+dg*weight)));
      pixels[gi+2]=Math.max(0,Math.min(255,Math.round(pixels[gi+2]+db*weight)));
    }
  }
  return true;
}
// Full-resolution output stays embedded. Matching runs on a small local copy.
async function composePatch(image, mask, reference, plan, options = {}) {
  const signal = options.signal; patchCheck(signal);
  const trace = typeof options.trace === 'function' ? options.trace : () => {};
  if (options.fullImage === true) options = { ...options, autoExpand: false };
  const crop = sourceCrop(plan, image.naturalWidth, image.naturalHeight);
  const smartTransparentOutpaint = options.smartOutpaint === true && options.autoExpand === true && plan.manualEdgeFill !== true;
  // Keep the returned API frame at its native/cropped pixel size. Photoshop
  // placement already carries the document bounds separately; resizing here
  // would throw away a native 2K/4K result before it reaches the layer. The
  // hard mask still uses nearest-neighbour sampling to preserve its boundary.
  const hardSelection = options.fullImage !== true && options.autoExpand !== true && !(Number(plan.selectionFeatherFraction) > 0);
  const targetDims = (smartTransparentOutpaint || plan.sourceSize || crop.width > plan.width || crop.height > plan.height) ? { width: plan.width, height: plan.height } : crop;
  const geometry = patchCanvasDimensions(targetDims, plan, options.autoExpand === true), { width, height } = geometry;
  const canvas = document.createElement('canvas'); canvas.width = width; canvas.height = height;
  const ctx = canvas.getContext('2d', { willReadFrequently: true, colorSpace: 'srgb' });
  ctx.imageSmoothingEnabled = true; ctx.imageSmoothingQuality = 'high';
  let maskPixels;
  if (options.fullImage !== true) {
    // A hard authored mask is geometry, not image texture. Interpolating it
    // while preparing a higher-resolution return creates a new soft rim.
    if (hardSelection || options.smartOutpaint === true || (!options.autoExpand && plan.selectionFeatherFraction > 0)) ctx.imageSmoothingEnabled = false;
    ctx.drawImage(mask, 0, 0, width, height);
    maskPixels = ctx.getImageData(0, 0, width, height).data;
    ctx.imageSmoothingEnabled = true;
  }
  let alignment = { a: 1, b: 0, c: 0, d: 1, tx: 0, ty: 0, applied: false }, aw = 1, ah = 1;
  trace('preset-start', { enabled: plan.applyUserPreset === true });
  const table = plan.applyUserPreset ? await patchAwait(userPresetPixels(trace), signal) : null;
  patchCheck(signal);
  trace('preset-ready', { enabled: !!table });
  let colors = { applied: false, reason: 'disabled' };
  function draw(context, w, h, transform) {
    context.clearRect(0, 0, w, h); context.save();
    if (transform.applied) {
      const m = transform, det = m.a * m.d - m.b * m.c, a = m.d / det, b = -m.b / det, c = -m.c / det, d = m.a / det;
      context.transform(a, b * (h / ah) / (w / aw), c * (w / aw) / (h / ah), d, (-a * m.tx - c * m.ty) * w / aw, (-b * m.tx - d * m.ty) * h / ah);
    }
    // Include the API frame's padding when registration needs a few extra pixels.
    const left = -crop.left * w / crop.width, top = -crop.top * h / crop.height, iw = image.naturalWidth * w / crop.width, ih = image.naturalHeight * h / crop.height;
    if (transform.applied) {
      // Extend only the outermost API pixels. A reliable small registration
      // must not be discarded just because it needs a few pixels at the far
      // canvas edge; the internal join still needs the measured alignment.
      const ex = w * .04 + 2, ey = h * .04 + 2, sw = image.naturalWidth, sh = image.naturalHeight;
      // Two destination pixels overlap the frame to prevent Canvas antialiasing
      // the adjacent transformed rectangles into a new one-pixel alpha seam.
      context.drawImage(image, 0, 0, 1, sh, left - ex, top - 2, ex + 2, ih + 4);
      context.drawImage(image, sw - 1, 0, 1, sh, left + iw - 2, top - 2, ex + 2, ih + 4);
      context.drawImage(image, 0, 0, sw, 1, left - 2, top - ey, iw + 4, ey + 2);
      context.drawImage(image, 0, sh - 1, sw, 1, left - 2, top + ih - 2, iw + 4, ey + 2);
      for (const [sx, dx] of [[0, left - ex], [sw - 1, left + iw - 2]]) for (const [sy, dy] of [[0, top - ey], [sh - 1, top + ih - 2]]) context.drawImage(image, sx, sy, 1, 1, dx, dy, ex + 2, ey + 2);
    }
    context.drawImage(image, left, top, iw, ih);
    context.restore();
  }
  // Compare registered protected pixels in the same sRGB rendering space.
  let matching = null, backgroundField = null, globalMatching = null;
  const automaticColor = plan.colorMatchIntent !== 'creative-lighting' && plan.colorMatchIntent !== 'unverified-intent';
  const verifyGlobalCast = plan.colorMatchIntent === 'preserve-original';
  if (reference && (options.fullImage !== true || verifyGlobalCast)) {
    const scale = Math.min(1, 640 / Math.max(plan.width, plan.height)); aw = Math.max(1, Math.round(plan.width * scale)); ah = Math.max(1, Math.round(plan.height * scale));
    const analysis = document.createElement('canvas'); analysis.width = aw; analysis.height = ah;
    const ac = analysis.getContext('2d', { willReadFrequently: true, colorSpace: 'srgb' });
    ac.drawImage(reference, 0, 0, aw, ah); const sourcePixels = ac.getImageData(0, 0, aw, ah).data;
    ac.clearRect(0, 0, aw, ah); if (mask && options.fullImage !== true) ac.drawImage(mask, 0, 0, aw, ah); const protectedPixels = ac.getImageData(0, 0, aw, ah).data;
    draw(ac, aw, ah, alignment); const returnedPixels = ac.getImageData(0, 0, aw, ah).data;
    if (options.fullImage !== true) alignment = await patchAnalysis('register', [sourcePixels, returnedPixels, protectedPixels, aw, ah], trace, signal);
    if (alignment.applied) {
      // Permit a bounded edge extension, but still reject registrations that
      // would need substantial missing image content.
      const extension = Math.max(image.naturalWidth, image.naturalHeight) * .02;
      for (let y = 0; y < ah && alignment.applied; y++) for (let x = 0; x < aw; x++) {
        const i = (y * aw + x) * 4; if (protectedPixels[i + 3] > 250) continue;
        const u = (alignment.a * x + alignment.c * y + alignment.tx) / aw * crop.width + crop.left, v = (alignment.b * x + alignment.d * y + alignment.ty) / ah * crop.height + crop.top;
        if (u < -extension || v < -extension || u >= image.naturalWidth + extension - 1 || v >= image.naturalHeight + extension - 1) { alignment.applied = false; alignment.rejected = 'edge-coverage'; break; }
        if (u < 0 || v < 0 || u >= image.naturalWidth - 1 || v >= image.naturalHeight - 1) alignment.edgeExtended = true;
      }
    }
    const alignmentError = smartOutpaintAlignmentError(options, alignment);
    if (alignmentError) throw new Error(alignmentError);
    if (automaticColor && !options.autoExpand && !plan.material && options.fullImage !== true && !table) matching = { ac, sourcePixels, protectedPixels };
    if (verifyGlobalCast) globalMatching = { ac, sourcePixels, mask:options.fullImage === true ? null : protectedPixels };
  }
  const large = width * height >= 1024 * 1024;
  if (large) await patchYield(signal);
  draw(ctx, width, height, alignment);
  if (large) await patchYield(signal);
  const pixels = ctx.getImageData(0, 0, width, height);
  if (large) await patchYield(signal);
  let globalEvidence = { applied:false, reason:automaticColor?'legacy-request':plan.colorMatchIntent };
  if (globalMatching) {
    const { ac, sourcePixels, mask } = globalMatching;
    ac.clearRect(0,0,aw,ah);ac.imageSmoothingQuality='high';ac.drawImage(canvas,0,0,aw,ah);
    globalEvidence=await patchAnalysis('globalCast', [sourcePixels,ac.getImageData(0,0,aw,ah).data,mask,aw,ah], trace, signal);
    patchCheck(signal);
    if (globalEvidence.applied) { colors=globalEvidence;await patchPixelPass(pixels.data,part=>patchMatch.applyColor(part,colors),signal); }
  }
  // Remove a proven model cast BEFORE the user-selected LUT. A preset is an
  // explicit creative operation and must never be fitted back to the source.
  // Opt-in full-frame evidence. Reuse the canvas and existing pixel buffer.
  // This stage precedes the LUT and final alpha/coverage handling below.
  let beforePreset = '', colorStageError = '', colorStageMilliseconds = 0;
  if (options.retainColorStages === true && options.fullImage === true) {
    const started = performance.now();
    try {
      ctx.putImageData(pixels, 0, 0);
      // Let Chromium encode asynchronously; never hold a PS script or allocate
      // a second full-resolution RGBA surface for this optional evidence.
      beforePreset = await patchPngDataUrl(canvas, signal);
    }
    catch (error) { if (signal?.aborted) throw error; colorStageError = 'before-preset-encoding-failed'; }
    colorStageMilliseconds = performance.now() - started;
  }
  if (table) await patchPixelPass(pixels.data,part=>grade(part,table),signal);
  if (matching && !globalEvidence.applied) {
    const { ac, sourcePixels, protectedPixels } = matching;
    // Nonlinear grading and resizing do not commute on textured surfaces.
    // Estimate from the actual graded output that Photoshop will downsample.
    if (table) ctx.putImageData(pixels, 0, 0);
    ac.clearRect(0, 0, aw, ah);
    ac.imageSmoothingQuality = 'high';
    ac.drawImage(canvas, 0, 0, aw, ah);
    const aligned = ac.getImageData(0, 0, aw, ah).data;
    // Color evidence must not depend on whether the return is feathered.
    // A zero-feather authored mask has almost no fractional-alpha samples;
    // fitting just its resampling fringe biases material-specific estimates.
    // Grow an analysis-only outer band. Never use it for return coverage,
    // registration, model masking or Photoshop's actual selection.
    let colorMask = protectedPixels;
    const seamColorEnabled = options.fullImage !== true && options.autoExpand !== true;
    if (plan.selectionFeatherFraction > 0 || seamColorEnabled) {
      const alpha = new Uint8Array(aw * ah);
      for (let i = 0; i < alpha.length; i++) alpha[i] = protectedPixels[i*4+3];
      const frac = plan.selectionFeatherFraction > 0 ? Math.min(.1, plan.selectionFeatherFraction) : .04;
      selectionTransition.prepare(alpha, aw, ah, frac);
      colorMask = protectedPixels.slice();
      for (let i = 0; i < alpha.length; i++) colorMask[i*4+3] = alpha[i];
    }
    colors = ((plan.selectionFeatherFraction > 0 || seamColorEnabled) && patchMatch.seamColor(sourcePixels, aligned, colorMask)) || patchMatch.color(sourcePixels, aligned, protectedPixels);
    if (colors.method === 'outer-overlap-median') {
      backgroundField = patchMatch.backgroundField(sourcePixels, aligned, colorMask, aw, ah, colors);
    }
  }
  if (colors.applied && !globalEvidence.applied) {
    // Trust corresponding unchanged background. A new object or an intentional
    // recoloring must keep its generated appearance even on repetitive walls.
    ctx.clearRect(0, 0, width, height); ctx.drawImage(reference, 0, 0, width, height);
    for (let y = 0; y < height; y += 64) {
      const source = ctx.getImageData(0, y, width, Math.min(64, height - y)).data;
      patchMatch.correctBackground(pixels.data.subarray(y*width*4, y*width*4+source.length), source, colors, backgroundField, width, height, y);
    }
  }
  const smartOutpaint = options.smartOutpaint === true;
  const seamPolicy = outpaintSeamPolicy(options, plan), capturedOverlap = seamPolicy.capturedOverlap;
  const preparedSelection = options.autoExpand !== true && options.fullImage !== true && Number(plan.selectionFeatherFraction) > 0;
  let seamApplied = capturedOverlap || preparedSelection;
  let selectionFeather = 0;
  if (reference && capturedOverlap && !plan.manualEdgeFill) {
    // Native resizing can recreate fractional alpha around transparent holes.
    // Cover the resampling footprint around actual SOURCE transparency only;
    // never grow from the captured inner feather into its protected opaque core.
    ctx.clearRect(0, 0, width, height); ctx.drawImage(reference, 0, 0, width, height);
    const sourceAlpha = new Uint8Array(width * height);
    for (let y = 0; y < height; y += 128) {
      const source = ctx.getImageData(0, y, width, Math.min(128, height - y)).data;
      for (let i=3;i<source.length;i+=4)sourceAlpha[y*width+(i-3)/4]=source[i];
    }
    const distances=applySelectionAlpha.edgeDistances(sourceAlpha,width,height,true);
    const reach=Math.min(80,2*Math.max(width/plan.width,height/plan.height)+1)*3;
    for(let i=0;i<distances.length;i++)if(distances[i]<=reach)maskPixels[i*4+3]=0;
  }
  // Only repair outpaint alpha coverage. Never mix reference RGB into output.
  // Unrelated output or rejected registration must not reopen a pinhole.
  // New captures already carry the proportional overlap and feather in the mask
  // sent to the API. Do not erode that mask a second time after generation.
  if (reference && seamPolicy.blendFallback) {
    const expanding = options.autoExpand === true, distances = applySelectionAlpha.edgeDistances(maskPixels, width, height, expanding);
    const band = Math.min(80, Math.max(2, 8 * Math.min(width / plan.width, height / plan.height)));
    const plateau = expanding ? 2 * Math.max(width / plan.width, height / plan.height) : 0;
    ctx.clearRect(0, 0, width, height); ctx.drawImage(reference, 0, 0, width, height);
    // Read reference pixels in strips, keeping peak memory bounded for 4K.
    for (let y = 0; y < height; y += 128) {
      const source = ctx.getImageData(0, y, width, Math.min(128, height - y)).data;
      seamApplied = applySelectionAlpha.blendEdge(pixels.data, maskPixels, source, distances, y * width, band, expanding, plateau) || seamApplied;
    }
  }
  if(plan.unmaskedOutpaint && smartTransparentOutpaint){
    ctx.clearRect(0,0,width,height);draw(ctx,width,height,{a:1,b:0,c:0,d:1,tx:0,ty:0,applied:false});
    pixels.data.set(ctx.getImageData(0,0,width,height).data);maskPixels=null;
  }
  let smartBand=0, layerMask='';
  // Eliminate 0px hard scissor-cut seams on all unfeathered local selections by
  // applying a subtle inward-only feather band (4..12px) inside the selection.
  if (maskPixels && !smartTransparentOutpaint && options.autoExpand !== true && options.fullImage !== true && !(Number(plan.selectionFeatherFraction) > 0)) {
    const autoFeatherBand = Math.max(4, Math.min(12, Math.round(Math.min(width, height) * 0.015)));
    if (applySelectionAlpha.featherInward(maskPixels, width, height, autoFeatherBand)) {
      selectionFeather = autoFeatherBand;
      seamApplied = true;
    }
  }
  const useSeparateMask = options.separateLayerMask === true && !!maskPixels && !smartTransparentOutpaint && options.autoExpand !== true && options.fullImage !== true && !plan.material;
  if (useSeparateMask) {
    // Keep full context-box pixels opaque inside the smart object so the user
    // can paint white on the PS layer mask to reveal extra generated pixels,
    // and paint black to erase non-destructively without double-feathering.
    const maskCanvas = document.createElement('canvas');
    maskCanvas.width = width; maskCanvas.height = height;
    const maskCtx = maskCanvas.getContext('2d', { colorSpace: 'srgb' });
    const maskImage = maskCtx.createImageData(width, height);
    const md = maskImage.data;
    for (let i = 0; i < md.length; i += 4) {
      md[i] = 255; md[i + 1] = 255; md[i + 2] = 255;
      md[i + 3] = 255 - maskPixels[i + 3];
    }
    maskCtx.putImageData(maskImage, 0, 0);
    layerMask = await patchPngDataUrl(maskCanvas, signal);
    maskCanvas.width = 0;
  } else if (maskPixels && !smartTransparentOutpaint) {
    applySelectionAlpha(pixels.data, maskPixels);
  }
  if (smartTransparentOutpaint && reference && maskPixels) {
    const alphaCanvas=document.createElement('canvas'); alphaCanvas.width=reference.naturalWidth; alphaCanvas.height=reference.naturalHeight;
    const alphaContext=alphaCanvas.getContext('2d',{willReadFrequently:true}); alphaContext.imageSmoothingEnabled=false; alphaContext.drawImage(reference,0,0);
    const rgba=alphaContext.getImageData(0,0,reference.naturalWidth,reference.naturalHeight).data;
    const sourceWidth=reference.naturalWidth,sourceHeight=reference.naturalHeight;
    const edge=coverSmartOutpaintExterior(pixels.data,maskPixels,rgba,sourceWidth,sourceHeight,width,height,{left:0,top:0,width:sourceWidth,height:sourceHeight,nativeWidth:sourceWidth,nativeHeight:sourceHeight});
    if(automaticColor)alignOutpaintSeamColor(pixels.data,rgba,width,height,edge.exterior,sourceWidth,sourceHeight);
    smartBand=softenOutpaint(pixels.data,maskPixels,rgba,width,height,edge.exterior,sourceWidth,sourceHeight);
    seamApplied=edge.exteriorPixels>0;
    applySelectionAlpha(pixels.data,maskPixels);
    alphaCanvas.width=0;
  }
  if (plan.material && reference) {
    ctx.clearRect(0,0,width,height);ctx.drawImage(reference,0,0,width,height);
    const original=ctx.getImageData(0,0,width,height).data;
    for(let i=3;i<pixels.data.length;i+=4)pixels.data[i]=Math.min(pixels.data[i],original[i]);
  }
  let bleed = null;
  if (options.autoExpand === true) {
    // Photoshop samples transparent pixels beyond a smart object's PNG while
    // resizing it, even if the PNG's final row is opaque. Put a copied edge
    // outside the document instead. Content pixels are translated, never scaled.
    const px = geometry.padX, py = geometry.padY;
    bleed = { nativeX: px, nativeY: py, targetX: px * plan.width / width, targetY: py * plan.height / height };
    canvas.width = geometry.paddedWidth; canvas.height = geometry.paddedHeight;
    ctx.putImageData(pixels, px, py);
    // Small strips avoid a second full-resolution canvas or image buffer.
    const left = ctx.createImageData(px, height), right = ctx.createImageData(px, height);
    for (let y = 0; y < height; y++) for (let x = 0; x < px; x++) {
      const to = (y * px + x) * 4, row = y * width * 4;
      for (let c = 0; c < 4; c++) { left.data[to + c] = pixels.data[row + c]; right.data[to + c] = pixels.data[row + (width - 1) * 4 + c]; }
    }
    ctx.putImageData(left, 0, py); ctx.putImageData(right, px + width, py);
    const top = ctx.createImageData(canvas.width, py), bottom = ctx.createImageData(canvas.width, py);
    for (let y = 0; y < py; y++) for (let x = 0; x < canvas.width; x++) {
      const to = (y * canvas.width + x) * 4, sx = Math.max(0, Math.min(width - 1, x - px)) * 4;
      for (let c = 0; c < 4; c++) { top.data[to + c] = pixels.data[sx + c]; bottom.data[to + c] = pixels.data[(height - 1) * width * 4 + sx + c]; }
    }
    ctx.putImageData(top, 0, 0); ctx.putImageData(bottom, 0, py + height);
  } else ctx.putImageData(pixels, 0, 0);
  const encoded = await patchPngDataUrl(canvas, signal);
  return { image: encoded, layerMask, beforePreset, colorStageError, colorStageMilliseconds, width: image.naturalWidth, height: image.naturalHeight, effectiveWidth: Math.floor(crop.width), effectiveHeight: Math.floor(crop.height), correction: { alignmentApplied: alignment.applied, colorApplied: colors.applied, colorScope: globalEvidence.applied ? 'verified-global-cast' : colors.applied ? 'protected-background' : 'disabled', globalEvidence, edgeColorApplied: false, seamApplied, seamWidth: smartBand || selectionFeather || (capturedOverlap ? 0 : seamApplied ? 8 : 0), selectionFeather, separateLayerMask: useSeparateMask, overlapFraction: capturedOverlap ? plan.outpaintOverlap : 0, bleed, correlation: alignment.correlation || 0, transform: alignment, color: colors, analysisWidth: aw, analysisHeight: ah } };
}
if (typeof module !== 'undefined' && module.exports) module.exports = { softenOutpaint, patchCanvasDimensions, outpaintSeamPolicy, smartOutpaintAlignmentError, coverSmartOutpaintExterior };
