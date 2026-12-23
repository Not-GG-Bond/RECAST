'use strict';
const assert = require('assert');
const fs = require('fs');
const path = require('path');

const root = path.resolve(__dirname, '..');
const desJs = fs.readFileSync(path.join(root, 'web', 'designflow-channel.js'), 'utf8');
const genCs = fs.readFileSync(path.join(root, 'host', 'CreationGeneration.cs'), 'utf8');
const appJs = fs.readFileSync(path.join(root, 'web', 'app.js'), 'utf8');
const dsJs = fs.readFileSync(path.join(root, 'web', 'design-system.js'), 'utf8');
const profJs = fs.readFileSync(path.join(root, 'web', 'api-profiles.js'), 'utf8');

// 1. DesignFlow startup probe error must NOT pollute taskbar status on API/Flowith PCs
assert.ok(
  desJs.includes("if((bridge().settings()?.generationChannel||'api')==='designflow')bridge().reportStatus?.(error.message)"),
  'designflow-channel.js must guard reportStatus with generationChannel === designflow'
);

// 2. StainlessWorkflow must run on current model when not using designflow channel
assert.ok(
  genCs.includes('if(Json.Str(snapshot,"generationChannel","api")=="designflow")') &&
  genCs.includes('workflow.Configure(snapshot);'),
  'CreationGeneration.cs must use workflow.Configure(snapshot) for non-designflow channels'
);
assert.ok(
  !appJs.includes("$('model').disabled = opening || busy || switching || importing || initializing || $('workflow').value === 'stainless'"),
  'app.js must not lock model dropdown when stainless skill is active'
);

// 3. Unlinked third-party providers (Flowith/Dreamina/LibTV) hidden on clean PCs unless searched
assert.ok(dsJs.includes('entry.button.dataset.unlinked='), 'design-system.js must track dataset.unlinked');
assert.ok(dsJs.includes("provider-visibility-sync"), 'design-system.js must notify provider-visibility-sync');
assert.ok(
  profJs.includes("if(!q&&row.dataset.unlinked==='true'){row.hidden=true;continue;}"),
  'api-profiles.js must hide unlinked providers when search query is empty'
);

console.log('PASS: clean-PC channel silence, stainless current-model routing & unlinked provider hiding verified');
