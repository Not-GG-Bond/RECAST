'use strict';
const assert = require('assert');
const fs = require('fs');
const path = require('path');

const root = path.resolve(__dirname, '..');
const layoutJs = fs.readFileSync(path.join(root, 'web', 'taskbar-layout.js'), 'utf8');
const unifiedCss = fs.readFileSync(path.join(root, 'web', 'unified-ui.css'), 'utf8');
const nativePlatformJs = fs.readFileSync(path.join(root, 'uxp', 'native-platform.js'), 'utf8');
const restingJs = fs.readFileSync(path.join(root, 'web', 'taskbar-resting.js'), 'utf8');
const programCs = fs.readFileSync(path.join(root, 'host', 'Program.cs'), 'utf8');

// 1. Permanent Properties panel button in taskbar controls
assert.ok(layoutJs.includes("propertiesToggleButton.id='properties-panel-toggle'"), 'taskbar-layout.js must define #properties-panel-toggle');
assert.ok(layoutJs.includes("resizeCommand('properties-docked-open')"), 'properties toggle must invoke properties-docked-open');
assert.ok(unifiedCss.includes('#properties-panel-toggle'), 'unified-ui.css must style #properties-panel-toggle');

// 2. Native properties allowlist includes /v1/upscale4k and /v1/reuse
assert.ok(nativePlatformJs.includes("'/v1/upscale4k'") && nativePlatformJs.includes("'/v1/reuse'"), 'native-platform.js must allow /v1/upscale4k and /v1/reuse');

// 3. Multi-image resting status resets from 'place' back to 'generate' while remaining variants finish
assert.ok(programCs.includes('job!=null && stage=="place" && batchTotal>1 && batchSaved<batchTotal'), 'Program.cs ReturnStatus must restore generate stage after partial placement');
assert.ok(restingJs.includes("data.stage==='generate'&&data.batchTotal>1&&data.batchLoaded>0"), 'taskbar-resting.js must display batch progress in generating state');

console.log('PASS: permanent properties button, native upscale/reuse allowlist & multi-image resting status verified');
