'use strict';
// Json.Serializer accepts at most 160 Mi characters. Optional PNG evidence
// must never make a previously valid final result exceed that protocol limit.
function boundedColorStageReply(reply, maxCharacters = 160 * 1024 * 1024 - 8192) {
  const stages = reply.colorStages || [];
  if (!stages.some(stage => stage.beforePreset)) return reply;
  // Images are generated data URLs (ASCII, no JSON escaping). Measure the
  // small metadata separately instead of allocating another huge JSON string.
  const images = reply.images || [];
  const metadata = { ...reply, images: [], colorStages: stages.map(stage => ({ ...stage, beforePreset: '' })) };
  let length = JSON.stringify(metadata).length + images.reduce((sum, value) => sum + value.length + 2, 0) + Math.max(0, images.length - 1);
  for (const stage of stages) {
    if (!stage.beforePreset) continue;
    if (length + stage.beforePreset.length > maxCharacters) {
      stage.beforePreset = ''; stage.error = 'before-preset-protocol-budget-exceeded';
      length += 128; // reserve the explicit diagnostic reason added above
    } else length += stage.beforePreset.length;
  }
  return reply;
}
function createImageNormalizer({ request, native = false, getSmartOutpaint = () => false }) {
  function loadImage(src) { return new Promise((resolve, reject) => { const image = new Image(); image.onload = () => resolve(image); image.onerror = () => reject(new Error('无法读取生成图片或选区蒙版。')); image.src = src; }); }
  async function selectionContextImage(image, signal) {
    patchCheck(signal);
    const { width, height } = window.selectionContext.sourceSize(image), output = window.selectionContext.outputSize(width, height);
    const result = document.createElement('canvas'); result.width = output.width; result.height = output.height;
    const context = result.getContext('2d', { colorSpace: 'srgb' });
    if (!context) throw new Error('无法准备选区周边上下文。');
    context.imageSmoothingEnabled = true; context.imageSmoothingQuality = 'high';
    context.drawImage(image, 0, 0, width, height, 0, 0, output.width, output.height);
    try { return await patchPngDataUrl(result, signal); }
    finally { result.width = 0; }
  }
  const normalizing = new Map();
  async function normalize(message) {
    const controller = new AbortController(), signal = controller.signal;
    const smartOutpaintInFlight = !!getSmartOutpaint();
    normalizing.set(message.normalizeId, controller);
    const check = () => patchCheck(signal);
    const trace = (phase, detail = {}) => { if (native) try { chrome.webview.postMessage({ command: 'normalize-trace', data: { normalizeId: message.normalizeId, phase, time: performance.now(), ...detail } }); } catch (_) {} };
    try {
      const { width, height } = message;
      trace('received', { operation: message.operation, fullImage: message.fullImage === true, imageCount: message.images?.length || 0, imageLengths: (message.images || []).map(v => v?.length || 0), referenceLength: message.reference?.length || 0 });
      if (!Number.isInteger(width) || !Number.isInteger(height) || width < 1 || height < 1 || width * height > 64e6) throw new Error('选区上下文尺寸过大，请缩小选区后重试。');
      const plan = message.plan, fullImage = message.fullImage === true;
      const mask = fullImage ? null : await patchAwait(loadImage(message.mask), signal); check();
      if (message.operation === 'prepare') {
        const canvas = document.createElement('canvas');
        canvas.width = plan.paddedWidth; canvas.height = plan.paddedHeight;
        let sourceCanvas = null, prepared;
        try {
          const context = canvas.getContext('2d', { willReadFrequently: true, colorSpace: 'srgb' });
          if (!context) throw new Error('无法创建图片合成画面。');
          context.imageSmoothingEnabled = true; context.imageSmoothingQuality = 'high';
          const image = await patchAwait(loadImage(message.images[0]), signal); check();
          const smartOutpaintTask = smartOutpaintInFlight || message.smartOutpaint === true || message.plan?.smartOutpaint === true;
          const smartTransparentOutpaint = smartOutpaintTask && message.autoExpand === true && !fullImage;
          const capturedOverlap = !smartOutpaintTask && message.fullImage !== true && Number(plan.outpaintOverlap) > 0;
          const automatic = !fullImage && (message.autoExpand === true || capturedOverlap);
          const fastReason = message.fullImage === true ? 'full-image' : (plan.material === true || plan.objectEdit === true) && !automatic ? 'object-workflow' : Array.isArray(plan.canvasEdges) && !plan.canvasEdges.length && !automatic ? 'not-document-edge-strips' : '';
          let analysis = { isEdgeFill: false, bounds: null, edges: { left: false, right: false, top: false, bottom: false }, directions: [], protectedPixels: 0, reason: fastReason };
          let sourceContext = null;
          // Known global/material/interior requests use the original preparation
          // directly. Edge candidates retain only two canvases and small strips.
          const stripRows = Math.max(1, Math.min(64, Math.floor(262144 / width)));
          if (!fastReason) {
            sourceCanvas = document.createElement('canvas'); sourceCanvas.width = width; sourceCanvas.height = height;
            sourceContext = sourceCanvas.getContext('2d', { willReadFrequently: true, colorSpace: 'srgb' });
            if (!sourceContext || !window.editContext) throw new Error('无法准备图片编辑上下文，请检查插件资源。');
            sourceContext.drawImage(image, 0, 0, width, height);
            context.fillStyle = '#ffffff'; context.fillRect(0, 0, canvas.width, canvas.height);
            context.clearRect(plan.left, plan.top, width, height); context.drawImage(mask, plan.left, plan.top, width, height);
            const analyzer = window.editContext.createAnalyzer(width, height);
            for (let y = 0; y < height; y += stripRows) {
              await patchYield(signal);
              const rows = Math.min(stripRows, height - y), sourceRows = sourceContext.getImageData(0, y, width, rows), maskRows = context.getImageData(plan.left, plan.top + y, width, rows);
              if (smartTransparentOutpaint) for (let i = 3; i < sourceRows.data.length; i += 4) {
                const protect = sourceRows.data[i] > 0 ? 255 : 0;
                maskRows.data[i - 3] = maskRows.data[i - 2] = maskRows.data[i - 1] = protect; maskRows.data[i] = protect;
              }
              analyzer.addRows(sourceRows.data, maskRows.data, y);
              if (smartTransparentOutpaint) context.putImageData(maskRows, plan.left, plan.top + y);
            }
            analysis = analyzer.finish();
            if (Array.isArray(plan.canvasEdges)) {
              for (const side of ['left', 'right', 'top', 'bottom']) analysis.edges[side] = analysis.edges[side] && plan.canvasEdges.includes(side);
              analysis.directions = analysis.directions.filter(side => analysis.edges[side]); analysis.isEdgeFill = analysis.directions.length > 0;
              if (!analysis.isEdgeFill) analysis.reason = 'not-document-edge-strips';
            }
          }
          const edgeFill = message.fullImage !== true && ((analysis.isEdgeFill && plan.material !== true && plan.objectEdit !== true) || automatic);
          // This one-shot action must never fall back to a global/interior edit.
          // Require the existing pixel/mask analyzer to confirm an edge target
          // even when capture labels the request as automatic expansion.
          if (smartOutpaintTask && !analysis.isEdgeFill) throw new Error('未找到可扩图的边缘区域，请先扩大画布，或框选边缘补白区域。');
          const overlapApplied = edgeFill && analysis.isEdgeFill && !capturedOverlap;
          const appliedOverlapFraction = smartOutpaintTask ? 0.04 : window.editContext.defaultOverlap;
          // The 10% local-selection value is a feather allowance, not a
          // request to remove 10% of the user's selected area. Keep the
          // authored return mask exactly. Only the API gets the extra context
          // and a larger solid editing area, with no gray feather to paint.
          // Old saved deliveries use selectionFeatherFraction as this allowance.
          // New plans name it explicitly; neither path changes the authored mask.
          const selectionFeather = message.fullImage !== true && !edgeFill ? Number(plan.selectionContextFraction ?? plan.selectionFeatherFraction) || 0 : 0;
          const editContextInfo = { ...analysis, isEdgeFill: edgeFill, smartOutpaint: smartOutpaintTask, overlapFraction: capturedOverlap ? Number(plan.outpaintOverlap) : overlapApplied ? appliedOverlapFraction : 0, overlapApplied, capturedOverlap, transparentTarget: edgeFill, selectionFeatherFraction: Number(plan.selectionFeatherFraction) || 0, selectionContextFraction: selectionFeather };
          let reference, sharedMask = message.mask, selectionGenerationAlpha = null;
          if (edgeFill) {
            // Read each original source/mask strip before swapping their canvas
            // roles: the padded canvas becomes the target, the source the mask.
            for (let y = 0; y < height; y += stripRows) {
              await patchYield(signal);
              const rows = Math.min(stripRows, height - y), sourcePixels = sourceContext.getImageData(0, y, width, rows), maskPixels = context.getImageData(plan.left, plan.top + y, width, rows);
              if (smartTransparentOutpaint) for (let i = 3; i < sourcePixels.data.length; i += 4) {
                const protect = sourcePixels.data[i] > 0 ? 255 : 0;
                maskPixels.data[i - 3] = maskPixels.data[i - 2] = maskPixels.data[i - 1] = protect; maskPixels.data[i] = protect;
              }
              // Keep the last real slat, rail or grout line visible to the model.
              // A genuine extension already has transparent source pixels.
              if (!automatic) {
                for (let i = 3; i < sourcePixels.data.length; i += 4) if (maskPixels.data[i] === 0) sourcePixels.data[i] = 0;
              }
              if (overlapApplied) window.editContext.overlapRows(maskPixels.data, width, height, y, analysis, appliedOverlapFraction);
              context.putImageData(sourcePixels, plan.left, plan.top + y); sourceContext.putImageData(maskPixels, 0, y);
            }
            context.clearRect(0, 0, canvas.width, plan.top); context.clearRect(0, plan.top + height, canvas.width, canvas.height - plan.top - height);
            context.clearRect(0, plan.top, plan.left, height); context.clearRect(plan.left + width, plan.top, canvas.width - plan.left - width, height);
            // Softly extend ONLY the outermost 16px border strip touching each expanded
            // edge into the blank outpaint canvas, so distant subjects (e.g. a bottle or
            // tomato at the opposite end) never bleed color into the expanded background.
            if (analysis.bounds && analysis.bounds.right > analysis.bounds.left && analysis.bounds.bottom > analysis.bounds.top) {
              const b = analysis.bounds, bx = plan.left + b.left, by = plan.top + b.top, bw = b.right - b.left, bh = b.bottom - b.top;
              const strip = Math.max(4, Math.min(16, Math.floor(Math.min(bw, bh) * 0.08)));
              const backdrop = document.createElement('canvas'); backdrop.width = canvas.width; backdrop.height = canvas.height;
              const bctx = backdrop.getContext('2d', { colorSpace: 'srgb' });
              if (bctx) {
                bctx.imageSmoothingEnabled = true; bctx.imageSmoothingQuality = 'high';
                // Stretch each 16px border strip cleanly into its corresponding blank margin.
                if (by > 0) bctx.drawImage(canvas, bx, by, bw, strip, bx, 0, bw, by);
                if (by + bh < backdrop.height) bctx.drawImage(canvas, bx, by + bh - strip, bw, strip, bx, by + bh, bw, backdrop.height - (by + bh));
                if (bx > 0) bctx.drawImage(canvas, bx, by, strip, bh, 0, by, bx, bh);
                if (bx + bw < backdrop.width) bctx.drawImage(canvas, bx + bw - strip, by, strip, bh, bx + bw, by, backdrop.width - (bx + bw), bh);
                // Fill the four corners from their adjacent 16x16 corner patches.
                if (bx > 0 && by > 0) bctx.drawImage(canvas, bx, by, strip, strip, 0, 0, bx, by);
                if (bx + bw < backdrop.width && by > 0) bctx.drawImage(canvas, bx + bw - strip, by, strip, strip, bx + bw, 0, backdrop.width - (bx + bw), by);
                if (bx > 0 && by + bh < backdrop.height) bctx.drawImage(canvas, bx, by + bh - strip, strip, strip, 0, by + bh, bx, backdrop.height - (by + bh));
                if (bx + bw < backdrop.width && by + bh < backdrop.height) bctx.drawImage(canvas, bx + bw - strip, by + bh - strip, strip, strip, bx + bw, by + bh, backdrop.width - (bx + bw), backdrop.height - (by + bh));
                bctx.drawImage(canvas, 0, 0);
                context.clearRect(0, 0, canvas.width, canvas.height);
                context.drawImage(backdrop, 0, 0);
              }
              backdrop.width = 0;
            }
            reference = await patchPngDataUrl(canvas, signal); sharedMask = await patchPngDataUrl(sourceCanvas, signal);
          } else {
            if (sourceCanvas) sourceCanvas.width = 0;
            context.clearRect(0, 0, canvas.width, canvas.height); context.fillStyle = '#808080'; context.fillRect(0, 0, canvas.width, canvas.height);
            context.drawImage(image, plan.left, plan.top, width, height); reference = await patchPngDataUrl(canvas, signal);
            if (selectionFeather > 0) {
              if (!window.selectionTransition) throw new Error('选区衔接组件缺失，请重新安装完整插件。');
              sourceCanvas = sourceCanvas || document.createElement('canvas'); sourceCanvas.width = width; sourceCanvas.height = height;
              sourceContext = sourceCanvas.getContext('2d', { willReadFrequently: true, colorSpace: 'srgb' });
              sourceContext.drawImage(mask, 0, 0, width, height);
              const alpha = new Uint8Array(width * height);
              for (let y = 0; y < height; y += stripRows) {
              await patchYield(signal);
                const rows = Math.min(stripRows, height - y), rgba = sourceContext.getImageData(0, y, width, rows).data;
                for (let i = 3; i < rgba.length; i += 4) alpha[y * width + (i - 3) / 4] = rgba[i];
              }
              selectionGenerationAlpha = new Uint8Array(width * height);
              const transition = window.selectionTransition.prepare(alpha, width, height, selectionFeather, selectionGenerationAlpha, true);
              for (let y = 0; y < height; y += stripRows) {
              await patchYield(signal);
                const rows = Math.min(stripRows, height - y), pixels = sourceContext.getImageData(0, y, width, rows);
                for (let i = 3; i < pixels.data.length; i += 4) pixels.data[i] = alpha[y * width + (i - 3) / 4];
                sourceContext.putImageData(pixels, 0, y);
              }
              sharedMask = await patchPngDataUrl(sourceCanvas, signal);
              editContextInfo.selectionTransition = transition;
              if (transition.hardRectangle) {
                const b = transition.bounds;
                editContextInfo.rectangleGuide = `图片1尺寸 ${canvas.width}×${canvas.height}，左上角为原点。编辑范围为 x=[${b.left + plan.left},${b.right + plan.left})、y=[${b.top + plan.top},${b.bottom + plan.top}) 像素。文中的选区或蒙版均指这组坐标。直接输出完整编辑照片，保持范围外的场景、画幅及位置。`;
              }
            }
          }
          context.clearRect(0, 0, canvas.width, canvas.height); context.fillStyle = '#ffffff'; context.fillRect(0, 0, canvas.width, canvas.height);
          context.clearRect(plan.left, plan.top, width, height);
          if (!fullImage) context.drawImage(edgeFill || selectionFeather > 0 ? sourceCanvas : mask, plan.left, plan.top, width, height);
          else {
            // Output an unpadded, fully editable return mask for bridge callers.
            sourceCanvas = document.createElement('canvas'); sourceCanvas.width = width; sourceCanvas.height = height;
            sharedMask = await patchPngDataUrl(sourceCanvas, signal);
          }
          if (selectionGenerationAlpha) {
            for (let y = 0; y < height; y += stripRows) {
              await patchYield(signal);
              const rows = Math.min(stripRows, height - y), pixels = context.getImageData(plan.left, plan.top + y, width, rows);
              for (let i = 3; i < pixels.data.length; i += 4) pixels.data[i] = selectionGenerationAlpha[y * width + (i - 3) / 4];
              context.putImageData(pixels, plan.left, plan.top + y);
            }
          }
          const selectionContext = !edgeFill && !plan.material && message.fullImage !== true ? await selectionContextImage(image, signal) : '';
          prepared = { normalizeId: message.normalizeId, images: [reference, await patchPngDataUrl(canvas, signal)], mask: sharedMask, context: editContextInfo, detailAnchor: edgeFill ? message.images[0] : '', selectionContext: selectionContext, width: canvas.width, height: canvas.height, effectiveWidth: width, effectiveHeight: height };
        } finally {
          // Release backing stores before waiting for the cross-process ACK.
          canvas.width = 0; if (sourceCanvas) sourceCanvas.width = 0;
        }
        check(); await request('normalized', prepared); return;
      }
      const images = [], layerMasks = [], corrections = [], colorStages = [], reference = message.reference ? await patchAwait(loadImage(message.reference), signal) : null; let nativeWidth = 0, nativeHeight = 0, effectiveWidth = 0, effectiveHeight = 0;
      check();
      for (const source of message.images) {
        const started = performance.now();
        const image = await patchAwait(loadImage(source), signal); check();
        trace('image-loaded', { milliseconds: performance.now() - started, width: image.naturalWidth, height: image.naturalHeight, mime: source.slice(0, 32) });
        const composing = performance.now();
        const composed = await composePatch(image, mask, reference, plan, { signal, autoExpand: message.autoExpand, fullImage: message.fullImage, separateLayerMask: message.separateLayerMask === true, retainColorStages: message.retainColorStages === true, smartOutpaint: smartOutpaintInFlight || message.smartOutpaint === true || message.plan?.smartOutpaint === true, trace });
        check();
        trace('patch-composed', { milliseconds: performance.now() - composing, width: composed.width, height: composed.height, pngLength: composed.image?.length || 0 });
        if (!nativeWidth) { nativeWidth = composed.width; nativeHeight = composed.height; effectiveWidth = composed.effectiveWidth; effectiveHeight = composed.effectiveHeight; }
        images.push(composed.image); layerMasks.push(composed.layerMask || ''); corrections.push(composed.correction);
        if (message.retainColorStages === true) colorStages.push({ beforePreset: composed.beforePreset, error: composed.colorStageError, encodingMilliseconds: composed.colorStageMilliseconds });
      }
      check(); trace('post-normalized', { width: nativeWidth, height: nativeHeight });
      await request('normalized', boundedColorStageReply({ normalizeId: message.normalizeId, images, layerMasks, corrections, colorStages, width: nativeWidth, height: nativeHeight, effectiveWidth, effectiveHeight }));
    } catch (error) { trace('error', { error: error?.message || String(error) }); await request('normalized', { normalizeId: message.normalizeId, error: error.message, cancelled: signal.aborted }); }
    finally { if (normalizing.get(message.normalizeId) === controller) normalizing.delete(message.normalizeId); }
  }
  return { normalize, cancel: id => normalizing.get(id)?.abort(), cancelAll: () => { for (const controller of normalizing.values()) controller.abort(); } };
}
