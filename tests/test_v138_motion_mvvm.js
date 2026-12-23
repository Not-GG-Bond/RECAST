'use strict';
const assert = require('assert');
const fs = require('fs');
const path = require('path');

const root = process.cwd();
const read = rel => fs.readFileSync(path.join(root, rel), 'utf8');

// 1. MVVM isolated Model services
const usageSvc = read('host/UsageStatsService.cs');
assert.ok(usageSvc.includes('public static Dictionary<string, object> Compute('), 'UsageStatsService exposes stable Compute contract');
const pingSvc = read('host/ApiDiagnosticsService.cs');
assert.ok(pingSvc.includes('public static Task<object> PingAsync('), 'ApiDiagnosticsService exposes stable PingAsync contract');
const programCs = read('host/Program.cs');
assert.ok(programCs.includes('ApiDiagnosticsService.PingAsync(') && programCs.includes('UsageStatsService.Compute('), 'Program.cs delegates api-ping and usage-stats to Model services');

// 2. 6-Principle Fluid Motion System (pure View layer)
const ifaceCss = read('design/ios27/interface.css');
assert.ok(ifaceCss.includes('--motion-fast:130ms') && ifaceCss.includes('--motion-mid:220ms') && ifaceCss.includes('--motion-heavy:280ms'), 'interface.css defines 3-tier motion weight tokens');
assert.ok(ifaceCss.includes('--ease-instant:cubic-bezier(.22,1,.36,1)') && ifaceCss.includes('--ease-spring:cubic-bezier(.34,1.38,.64,1)'), 'interface.css defines instant & restrained spring curves');
assert.ok(ifaceCss.includes('recastStaggerRise') && ifaceCss.includes('animation-delay:35ms'), 'interface.css defines 35ms staggered entrances');
assert.ok(ifaceCss.includes('transition:transform var(--motion-fast) var(--ease-instant) 30ms'), 'interface.css defines 30ms follow-through on inner icons/titles');

const panelCss = read('uxp/design-panel.css');
assert.ok(panelCss.includes('transform:scale(.95)') && panelCss.includes('cubic-bezier(.34,1.38,.64,1)'), 'design-panel.css applies press rhythm and restrained spring to Properties panel');

console.log('PASS: all v1.3.8 MVVM service & 6-principle motion contracts verified');
