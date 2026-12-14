const fs = require('node:fs'), vm = require('node:vm'), assert = require('node:assert/strict');
const source = fs.readFileSync(require('node:path').join(__dirname, '../web/chat.js'), 'utf8');
const timers = new Set(); let change, ticks = 0;
const document = {hidden:false, addEventListener(name, fn){ assert.equal(name,'visibilitychange'); change=fn; }};
const context = { document, setInterval(fn, ms){assert.equal(ms,1000); timers.add(fn); return fn;}, clearInterval(fn){timers.delete(fn);} };
vm.runInNewContext(source.slice(source.indexOf('  function activityLabel'),source.indexOf('  function updateActivity')) +
  source.slice(source.indexOf('  const runningActivities'),source.indexOf('  function setSidebar'))+'\nthis.running=runningActivities;', context);
context.syncActivityTimer(); assert.equal(timers.size,0);
const card = {activity:{state:'running',startedAt:new Date().toISOString()},querySelector(){ticks++; return {};}};
context.running.add(card);context.syncActivityTimer();context.syncActivityTimer();assert.equal(timers.size,1); assert.equal(ticks,1);
[...timers][0]();assert.equal(ticks,2);
document.hidden=true;change();assert.equal(timers.size,0);
document.hidden=false;change();assert.equal(timers.size,1);assert.equal(ticks,3);
context.running.clear();context.syncActivityTimer();assert.equal(timers.size,0);
console.log('Passed: activity timer idle, active, hidden, resumed and stopped');
