'use strict';
// Exercise actual page handlers with a local fake WebView, never a provider.
const fs = require('node:fs'), vm = require('node:vm'), assert = require('node:assert/strict');
const {realm} = require('./test_product_skill_draft');
const source = fs.readFileSync('web/app.js','utf8');
function run(ctx, start, end, code = source) {
  const i = code.indexOf(start), j = code.indexOf(end, i);
  assert(i >= 0 && j > i); vm.runInContext(code.slice(i,j),ctx);
}
const local = p => JSON.parse(p.storage.get('recast-taskbar-draft'));
function type(p,text) { p.nodes.prompt.value=text; p.nodes.prompt.dispatchEvent(new p.ctx.Event('input')); }
function key(p,key,extra={}) {
  p.ctx.document.dispatchEvent({type:'keydown',key,ctrlKey:true,target:p.nodes.prompt,
    preventDefault(){this.defaultPrevented=true;},stopImmediatePropagation(){},...extra});
}
async function checks() {
  const p=realm(); p.receive({}); type(p,'first'); p.ctx.window.recastFlushDraft();
  const first=p.sent.at(-1); assert.equal(first.data.prompt,'first');
  const long='修改局部，不改变色调。'.repeat(8000); type(p,long);
  p.message({id:first.id,ok:true}); assert(local(p).pendingId);
  const reopened=realm(local(p)); reopened.receive({prompt:'old',mode:'expand'});
  assert.equal(reopened.nodes.prompt.value,long); assert.equal(reopened.nodes.mode.value,'expand');
  reopened.flush(); reopened.message({id:reopened.sent.at(-1).id,ok:true}); assert(!local(reopened).pendingId);
  const later=realm(local(reopened)); later.receive({prompt:'new host'}); assert.equal(later.nodes.prompt.value,'new host');
  const q=realm(); q.receive({}); q.nodes.prompt.contains=()=>true;
  q.ctx.references=[{mentionId:1,name:'a'},{mentionId:2,name:'b'}];type(q,'@参考图2');
  await q.nodes['draft-clear'].onclick();key(q,'z');assert.equal(q.nodes.prompt.value,'@参考图2');assert.equal(q.ctx.references[1].name,'b');
  const before=q.ctx.snapshotDraft();q.ctx.promptEditor=null;
  run(q.ctx,'  function replaceReferences(', '  function referenceBusy()');
  q.ctx.replaceReferences([q.ctx.references[1]]); assert.equal(q.nodes.prompt.value,'@参考图1');
  q.ctx.rememberRemoval(before); key(q,'z'); assert.equal(q.nodes.prompt.value,'@参考图2');assert.equal(q.ctx.references[0].name,'a');
  await q.nodes['draft-clear'].onclick();type(q,'edited after clear');key(q,'z');assert.equal(q.nodes.prompt.value,'edited after clear');
  const g=realm(); g.receive({}); const {ctx,nodes}=g;
  for(const id of ['cancel','resolution','indicator'])nodes[id]={classList:{toggle(){}},setAttribute(){}};
  Object.assign(ctx,{smartOutpaintInFlight:false,hostTaskBusy:false,hostPendingCount:0,stopping:false,mentionsOpen:false,settingsSaving:false});
  ctx.window.aiFillLayout.optionsOpen=()=>false;
  run(ctx,'  function syncJob()', '  let moveRepairSession');
  run(ctx,"  document.addEventListener('keydown', event => {\n    if (event.defaultPrevented || composing",'  function channelAspect()',source.replaceAll('\r',''));
  let attempts=0,fail;ctx.request=()=>{attempts++;return new Promise((_,reject)=>{fail=reject;});};
  for(const flags of [{repeat:true},{isComposing:true},{keyCode:229}]) key(g,'Enter',flags);
  assert.equal(attempts,0);const result=ctx.generate();ctx.syncJob();key(g,'Enter');assert.equal(attempts,1);
  type(g,'newer input');ctx.hostPendingCount=1;fail(new Error('429'));await result;
  assert(ctx.busy && nodes.cancel.disabled);assert.equal(nodes.prompt.value,'newer input');assert.equal(attempts,1);
  ctx.hostPendingCount=0;ctx.syncJob();assert(!ctx.busy);
  run(ctx,'  function restoreChannelCount()', '  let catalogPending');
  Object.assign(ctx.settings,{flowithCount:'1',flowithCountExplicit:true,designflowCount:'3'});
  ctx.restoreChannelCount();assert.equal(nodes.count.dataset.countExplicit,'true');
  ctx.settings.generationChannel='designflow';ctx.restoreChannelCount();assert.equal(nodes.count.value,'3');
  ctx.settings.generationChannel='api';ctx.restoreChannelCount();assert.equal(nodes.count.value,'1');assert.equal(nodes.count.dataset.countExplicit,'false');
  const chat=fs.readFileSync('web/chat.js','utf8').replaceAll('\r','');let handler;
  const c=vm.createContext({document:{addEventListener:(_,h)=>handler=h},$:id=>({hidden:id!=='conversation-menu'}),
    menuConversation:{id:'abc'},sidebarOpen:true,closeConversationMenu(){c.closed=true;},focusConversation(id){c.focus=id;},setSidebar(){c.sidebarOpen=false;}});
  run(c,"  document.addEventListener('keydown',event=>{",'  function renderConversations()',chat);
  handler({key:'Escape',preventDefault(){}});assert(c.closed && c.sidebarOpen && c.focus==='abc');
  console.log('Passed: draft recovery, undo, remapping, IME, job lock, pending placement, channels and chat Escape');
}
checks().catch(error=>{console.error(error);process.exitCode=1;});
