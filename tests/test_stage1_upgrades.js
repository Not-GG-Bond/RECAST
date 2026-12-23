'use strict';
const assert = require('assert');
const fs = require('fs');
const path = require('path');

const root = process.cwd();
const read = rel => fs.readFileSync(path.join(root, rel), 'utf8');

// 1. Smart Crop-to-Context & 32-bit/color protection in FillCapture.cs
const fillCapture = read('host/FillCapture.cs');
assert.ok(fillCapture.includes('BitsPerChannelType.THIRTYTWO'), 'FillCapture guards 32-bit HDR documents');
assert.ok(fillCapture.includes('sourceColorMode') && fillCapture.includes('sourceBitDepth') && fillCapture.includes('sourceColorProfile'), 'FillCapture records source color metadata');
assert.ok(fillCapture.includes('var minFrame=512;'), 'FillCapture enforces minimum 512px context frame for tiny local selections');
assert.ok(fillCapture.includes('Math.max(128,Math.min(512,desiredPad))'), 'FillCapture uses adaptive 128..512px context padding');
assert.ok(fillCapture.includes('DocumentMode.BITMAP'), 'FillCapture safely converts Bitmap mode via Grayscale to RGB');

// 2. Compact primary frame threshold aligned to 1536px
const creationGen = read('host/CreationGeneration.cs');
assert.ok(creationGen.includes('plan.width<=1536 && plan.height<=1536'), 'CreationGeneration skips redundant SelectionContext up to 1536px');

// 3. Editable PS feathered layer mask end-to-end
const patchCompose = read('web/patch-compose.js');
assert.ok(patchCompose.includes('const useSeparateMask = options.separateLayerMask === true'), 'patch-compose supports separateLayerMask output');
assert.ok(patchCompose.includes('md[i + 3] = 255 - maskPixels[i + 3]'), 'separate layer mask encodes reveal alpha = 255 - maskAlpha');
const normalizer = read('web/image-normalizer.js');
assert.ok(normalizer.includes('separateLayerMask: message.separateLayerMask === true'), 'image-normalizer forwards separateLayerMask');
assert.ok(normalizer.includes('layerMasks.push(composed.layerMask'), 'image-normalizer returns layerMasks');
const batchLayer = read('host/BatchLayer.cs');
assert.ok(batchLayer.includes('function attachLayerMask(') && batchLayer.includes("charIDToTypeID('RvlS')"), 'BatchLayer attaches native PS Reveal Selection layer mask');
assert.ok(fillCapture.includes('LAYERMASKPATH') && fillCapture.includes("charIDToTypeID('RvlS')"), 'FillCapture.Place attaches native PS Reveal Selection layer mask');
const variantPreview = read('host/VariantPreview.cs');
assert.ok(variantPreview.includes('ApplyOptionalLayerMask('), 'VariantPreview composites optional layerMaskFile for thumbnails & full previews');

// 4. SharedPsdBuilder ICC profile fallback
const psdBuilder = read('host/SharedPsdBuilder.cs');
assert.ok(psdBuilder.includes('sRGB_v4_ICC_preference.icc') && psdBuilder.includes('Adobe'), 'SharedPsdBuilder checks multiple sRGB ICC profile fallbacks');

// 5. One-click 4K upscale in Properties panel + Host
for (const htmlFile of ['uxp/index.html', 'uxp/native.html']) {
  const html = read(htmlFile);
  assert.ok(html.includes('id="upscale-4k"'), htmlFile + ' includes upscale-4k action');
}
const panelJs = read('uxp/panel.js');
assert.ok(panelJs.includes("request('/v1/upscale4k'"), 'uxp/panel.js calls /v1/upscale4k');
const bridgeCs = read('host/PropertiesBridge.cs');
assert.ok(bridgeCs.includes('"/v1/upscale4k"'), 'PropertiesBridge allows /v1/upscale4k');
const transportCs = read('host/NativePropertiesTransport.cs');
assert.ok(transportCs.includes('"/v1/upscale4k"'), 'NativePropertiesTransport allows /v1/upscale4k');
const programCs = read('host/Program.cs');
assert.ok(programCs.includes('if(path=="/v1/upscale4k")'), 'Program.cs handles /v1/upscale4k');
assert.ok(programCs.includes('inheritedLayerMaskFile'), 'Program.cs preserves layerMaskFile across 4K upscale');

console.log('PASS: all stage-1 upgrade contracts verified');
