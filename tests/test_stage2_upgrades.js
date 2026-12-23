'use strict';
const assert = require('assert');
const fs = require('fs');
const path = require('path');

const root = process.cwd();
const read = rel => fs.readFileSync(path.join(root, rel), 'utf8');

// 1. Properties panel compare original & reuse prompt
for (const htmlFile of ['uxp/index.html', 'uxp/native.html']) {
  const html = read(htmlFile);
  assert.ok(html.includes('id="compare-original"'), htmlFile + ' includes compare-original');
  assert.ok(html.includes('id="reuse-group"'), htmlFile + ' includes reuse-group');
  assert.ok(html.includes('id="compare-badge"'), htmlFile + ' includes compare-badge');
  assert.ok(html.includes('panel-actions-bar'), htmlFile + ' uses unified panel-actions-bar');
}
const panelJs = read('uxp/panel.js');
assert.ok(panelJs.includes('original:true'), 'panel.js requests original preview on hold');
assert.ok(panelJs.includes("request('/v1/reuse'"), 'panel.js calls /v1/reuse');
const variantPreview = read('host/VariantPreview.cs');
assert.ok(variantPreview.includes('public static object OriginalPreview('), 'VariantPreview exposes OriginalPreview');
assert.ok(read('host/PropertiesBridge.cs').includes('"/v1/reuse"'), 'PropertiesBridge allows /v1/reuse');
assert.ok(read('host/NativePropertiesTransport.cs').includes('"/v1/reuse"'), 'NativePropertiesTransport allows /v1/reuse');

// 2. Stage timing breakdown & reusePrompt receiver in app.js
const appJs = read('web/app.js');
assert.ok(appJs.includes('function trackStageTiming('), 'app.js tracks per-stage timing breakdown');
assert.ok(appJs.includes("typeof message.reusePrompt === 'string'"), 'app.js handles reusePrompt from Properties panel');
assert.ok(appJs.includes('window.aiFillSend = request;'), 'app.js exposes aiFillSend bridge');

// 3. 4K batch high-cost guard in taskbar-layout.js
const taskbarJs = read('web/taskbar-layout.js');
assert.ok(taskbarJs.includes('high-cost-warn'), 'taskbar-layout toggles high-cost-warn on 4K >=3 batch');

// 4. API ping & usage stats
const programCs = read('host/Program.cs');
assert.ok(programCs.includes('case "api-ping":'), 'Program.cs implements api-ping');
assert.ok(programCs.includes('case "usage-stats":'), 'Program.cs implements usage-stats');
const dsJs = read('web/design-system.js');
assert.ok(dsJs.includes('id=\'api-ping-btn\'') || dsJs.includes("pingBtn.id='api-ping-btn'"), 'design-system adds api-ping button');
assert.ok(dsJs.includes("usageBar.id='usage-stats-bar'"), 'design-system adds usage-stats-bar');

// 5. CSS polish
const ifaceCss = read('design/ios27/interface.css');
assert.ok(ifaceCss.includes('.high-cost-warn') && ifaceCss.includes('.api-ping-row') && ifaceCss.includes('.usage-stats-bar'), 'interface.css styles Stage 2 components');

console.log('PASS: all stage-2 UI & interaction contracts verified');
