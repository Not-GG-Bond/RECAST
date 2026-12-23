'use strict';
const assert = require('assert');
const fs = require('fs');
const path = require('path');

const root = process.cwd();
const read = rel => fs.readFileSync(path.join(root, rel), 'utf8');

// 1. CustomSkills & Team Bundle backend
const customSkills = read('host/CustomSkills.cs');
assert.ok(customSkills.includes('recast-team-bundle-v1'), 'CustomSkills defines team bundle format');
assert.ok(!customSkills.includes('apiKey') && !customSkills.includes('sealedKey'), 'Team bundle export never includes API keys or sealedKey');
assert.ok(customSkills.includes('ExportTeamBundle') && customSkills.includes('ImportTeamBundle'), 'CustomSkills supports export & import');

// 2. EnvironmentCheck backend
const envCheck = read('host/EnvironmentCheck.cs');
assert.ok(envCheck.includes('CoreWebView2Environment.GetAvailableBrowserVersionString'), 'EnvironmentCheck verifies WebView2');
assert.ok(envCheck.includes('com.local.psaifill') && envCheck.includes('com.local.recast.properties_'), 'EnvironmentCheck scans legacy UXP remnants');
assert.ok(envCheck.includes('RECAST-Updater.exe') && envCheck.includes('channel.json'), 'EnvironmentCheck verifies updater binary and channel.json RSA public key');

// 3. Program.cs command wiring
const programCs = read('host/Program.cs');
for (const cmd of ['custom-skills-list', 'custom-skills-save', 'custom-skills-delete', 'team-config-export', 'team-config-import', 'env-check']) {
  assert.ok(programCs.includes(`case "${cmd}":`), 'Program.cs wires ' + cmd);
}

// 4. Taskbar & Settings UI integration
const taskbarJs = read('web/taskbar-layout.js');
assert.ok(taskbarJs.includes('custom-skills-slot') && taskbarJs.includes('custom-skills-updated'), 'taskbar-layout renders custom skills');
const dsJs = read('web/design-system.js');
assert.ok(dsJs.includes("envBtn.id='env-check-run'"), 'design-system adds one-click environment check');
assert.ok(dsJs.includes("skSave.id='custom-skill-save'") && dsJs.includes("teamExport.id='team-config-export'") && dsJs.includes("teamImport.id='team-config-import'"), 'design-system adds custom skill workshop & team bundle actions');

console.log('PASS: all stage-3 workshop, team bundle & environment check contracts verified');
