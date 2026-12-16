'use strict';
// Exercise queue and draft handlers with a local bridge. Never contact a model.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const source = fs.readFileSync(require('node:path').join(__dirname,'../web/app.js'),'utf8');
function block(a,b) {
  const start=source.indexOf(a),end=source.indexOf(b,start);
  assert(start>=0 && end>start);
  return source.slice(start,end);
}
function element() {
  return {dataset:{},value:'',children:[],append(...children){this.children.push(...children);},
    get firstChild(){return this.children[0];},dispatchEvent(){},setSelectionRange(){}};
}
const nodes={}, get=id=>nodes[id]??=element(), calls=[], noop=()=>{}, click={stopPropagation:noop};
const ctx={ $:get, document:{createElement:element,body:{classList:{contains:()=>false}}},
  window:{aiFillProductSkills:{supports:()=>true}}, Event:class {}, setTimeout:noop, syncJob:noop,
  status:text=>ctx.notice=text, tasks:[{id:'queued',document:'A'}], interrupted:[],
  returnList:[{id:'B',document:'B',count:2}], composing:false,importing:false,references:[],
  renderReferences:noop, activeJobId:'first',hostTaskBusy:true,stopUntil:0,stopFor:'',stopping:false,
  hostPendingCount:2,placementLocked:false,requestingPlacement:false,returnBatch:'B',
  request:async(name,data)=>{calls.push([name,data]);return false;},
  opening:false,busy:false,switching:false,initializing:false,native:true,referencesOpen:true,
  snapshotDraft:()=>({prompt:get('prompt').value,references:ctx.references}),referenceBusy:noop,
  mentions:{close:noop},rememberRemoval:noop,updateLayout:noop,waitForInitialDraft:noop};
vm.runInNewContext(fs.readFileSync(require('node:path').join(__dirname,'../web/reference-prompt.js'),'utf8')+'\n'+block('  function renderQueue()', '  let referenceDragDepth')+
  block("  $('cancel').onclick = async", "  $('outputs').onclick")+
  block("  $('draft-clear').onclick",'\n  };')+'\n  };',ctx);
(async()=>{
  ctx.renderQueue();
  const row=get('queue-list').firstChild;
  await row.children[1].onclick(click);
  assert.equal(calls.at(-1)[1].batchId,'B');assert.equal(calls.at(-1)[1].stop,false);
  await row.children[2].onclick(click);assert.equal(calls.length,1);
  await row.children[2].onclick(click);assert.equal(calls.at(-1)[1].stop,true);
  assert.equal(calls.at(-1)[1].batchId,'B');
  await get('cancel').onclick();assert.equal(calls.length,2);
  ctx.activeJobId='next';await get('cancel').onclick();assert.equal(calls.length,2);
  await get('cancel').onclick();assert.equal(calls.at(-1)[1].jobId,'next');
  assert.equal(ctx.stopping,false);assert.match(ctx.notice,/未停止其他任务/);
  await get('place').onclick();assert.equal(calls.at(-1)[1].batchId,'B');assert.equal(get('place').disabled,false);
  ctx.interrupted=[{receipt:'old',prompt:'主图1 参考图1 @图2'},{receipt:'new',referenceCount:1,workflow:'example',prompt:'@图1'}];
  ctx.renderQueue();
  const restore=id=>get('queue-list').children.find(r=>r.dataset.id===id).children[1].onclick();
  await restore('old');assert.equal(get('prompt').value,'主图1 （参考图已移除） （参考图已移除）');
  get('prompt').value='';let respond;
  ctx.request=()=>new Promise(resolve=>{respond=resolve;});
  const pending=restore('new');get('prompt').value='新的草稿';respond([{mentionId:1}]);await pending;
  assert.equal(get('prompt').value,'新的草稿');assert.equal(ctx.references.length,0);
  get('prompt').value='';ctx.request=async()=>[{mentionId:1}];await restore('new');
  assert.equal(ctx.references.length,1);assert.equal(get('workflow').value,'example');
  ctx.composing=true;await get('draft-clear').onclick();assert.equal(ctx.references.length,1);
  ctx.composing=false;await get('draft-clear').onclick();assert.equal(ctx.references.length,0);
  assert.equal(get('prompt').value,'');assert.equal(get('workflow').value,'example');
  console.log('PASS: queue identity, stop confirmation, stale responses, reference recovery and IME-safe clear');
})().catch(error=>{console.error(error);process.exitCode=1;});
