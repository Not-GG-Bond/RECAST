'use strict';
// Real production ui-init receiver and draft handlers. These are isolated DOM
// boundary tests; actual trusted editor input is checked separately in WebView.
const assert=require('node:assert/strict');
const {realm}=require('./test_product_skill_draft');
let passed=0,failed=0;
function check(test,label){try{assert(test,label);passed++;console.log('PASS: '+label);}catch(e){failed++;console.log('FAIL: '+label);}}
const nativeDraft={prompt:'OLD HOST PROMPT',count:'4',countExplicit:true,mode:'expand',promptMode:'codex',workflow:'product-lighting',productSkillCounts:{'remove-product':4,'product-lighting':3,'move-repair':1}};
function edit(p,id,value,type='input'){p.nodes[id].value=value;p.nodes[id].dispatchEvent(new p.ctx.Event(type));}
{
 const p=realm();edit(p,'prompt','NEW UNSENT TEXT');p.flush();p.receive(nativeDraft);p.flush();
 check(p.nodes.prompt.value==='NEW UNSENT TEXT','late native draft cannot replace newly typed prompt');
 check(p.nodes.mode.value==='expand'&&p.nodes.promptMode.value==='codex'&&p.nodes.workflow.value==='product-lighting','editing prompt does not discard other native preferences');
 const saved=p.sent.findLast(x=>x.command==='ui-taskbar')?.data;
 check(saved?.prompt==='NEW UNSENT TEXT'&&saved?.count==='4'&&saved?.workflow==='product-lighting','post-init native save contains merged fields, not early defaults');
}
{
 const p=realm();edit(p,'prompt','EDIT BEFORE TIMER');p.receive(nativeDraft);p.flush();
 const saved=p.sent.findLast(x=>x.command==='ui-taskbar')?.data,q=realm();q.receive(saved);
 check(saved?.prompt==='EDIT BEFORE TIMER'&&saved?.count==='4'&&saved?.mode==='expand','init merges before the old 250ms deadline without stale whole-draft write');
 check(q.nodes.prompt.value==='EDIT BEFORE TIMER'&&q.nodes.count.value==='4'&&q.ctx.window.aiFillProductSkills.count('move-repair')===1,'native reopen after delayed save keeps the complete merged draft');
}
{
 const p=realm({prompt:'local text'});edit(p,'prompt','');p.receive(nativeDraft);
 check(p.nodes.prompt.value==='','explicit prompt deletion remains empty after native reply');
}
for(const [id,value] of [['mode','selection'],['promptMode','direct'],['workflow','remove-product'],['workflow','']]){
 const p=realm();edit(p,id,value,'change');p.receive(nativeDraft);
 check(p.nodes[id].value===value,'late reply retains explicit '+id+'='+JSON.stringify(value));
 check(p.nodes.prompt.value===nativeDraft.prompt,'unchanged prompt still restores when editing '+id);
}
{
 const p=realm();edit(p,'count','1','change');p.nodes.count.dataset.countExplicit='true';p.receive(nativeDraft);p.flush();
 check(p.nodes.count.value==='1'&&p.nodes.count.dataset.countExplicit==='true','explicit ordinary count one is not overwritten');
 check(p.ctx.window.aiFillProductSkills.count('product-lighting')===3,'ordinary count edit does not block skill count restore');
}
{
 const p=realm();p.choose('remove-product',3);p.choose('remove-product',2);p.receive(nativeDraft);p.flush();
 check(p.ctx.window.aiFillProductSkills.count('remove-product')===2,'skill count changed back to default remains an explicit edit');
 check(p.ctx.window.aiFillProductSkills.count('product-lighting')===3&&p.ctx.window.aiFillProductSkills.count('move-repair')===1,'untouched skill counts still restore from native draft');
}
{
 const p=realm();p.choose('remove-product',2);p.receive({...nativeDraft,workflow:'remove-product'});p.flush();
 const saved=p.sent.findLast(x=>x.command==='ui-taskbar')?.data;
 check(p.ctx.window.aiFillProductSkills.count('remove-product')===2,'direct default-two button choice survives late native quantity four');
 check(saved?.productSkillCounts?.['remove-product']===2&&saved?.productSkillCounts?.['product-lighting']===3,'explicit unchanged default is persisted while untouched skill preferences restore');
}
{
 const p=realm();let ready=0;p.ctx.document.addEventListener('taskbar-draft-restored',()=>ready++);p.receive({});edit(p,'prompt','FIRST USE');p.flush();
 check(ready===1&&p.sent.findLast(x=>x.command==='ui-taskbar')?.data.prompt==='FIRST USE','legitimate empty first-use host draft releases readiness and permits native saving');
}
{
 const p=realm();let restored=0;const id='c'.repeat(32);
 p.ctx.window.aiFillRestoreMoveRepair=()=>{restored++;p.nodes.workflow.value='move-repair';return true;};
 edit(p,'workflow','','change');p.receive({...nativeDraft,workflow:'move-repair',moveRepairSession:id});
 check(restored===0&&p.nodes.workflow.value==='','late host checkpoint cannot revive a deliberately cleared workflow');
 const q=realm();q.ctx.window.aiFillRestoreMoveRepair=value=>{restored++;q.nodes.workflow.value='move-repair';return value===id;};
 edit(q,'prompt','new prompt');q.receive({...nativeDraft,workflow:'move-repair',moveRepairSession:id});
 check(restored===1&&q.nodes.workflow.value==='move-repair'&&q.nodes.prompt.value==='new prompt','untouched workflow still accepts only host-validated checkpoint while preserving prompt');
 check(!q.sent.some(x=>x.command==='generate'||x.command==='move-repair-begin'),'checkpoint restoration never captures or submits');
 check(!q.sent.some(x=>x.command==='move-repair-leave'),'host checkpoint restore does not leave the active skill');
 const r=realm();let replaced=0;r.ctx.window.aiFillRestoreMoveRepair=()=>{replaced++;return true;};
 edit(r,'workflow','move-repair','change');r.ctx.moveRepairSession='d'.repeat(32);r.receive({...nativeDraft,workflow:'move-repair',moveRepairSession:id});
 check(replaced===0&&r.ctx.moveRepairSession==='d'.repeat(32),'newly selected live move session cannot be replaced by old validated checkpoint');
}
{
 const p=realm();edit(p,'prompt','still new');let ready=0;p.ctx.document.addEventListener('taskbar-draft-restored',()=>ready++);
 for(const m of [{ok:false},{ok:true,value:null},{ok:true,value:{}},{ok:true,value:{taskbar:[]}},{ok:true,value:{taskbar:'invalid'}}])p.message({id:'ui-ui-init',...m});
 check(ready===0&&p.nodes.prompt.value==='still new','failed or malformed receipt cannot consume initialization or erase local draft');
 p.receive(nativeDraft);p.flush();
 check(ready===1&&p.nodes.prompt.value==='still new'&&p.nodes.count.value==='4','valid native receipt can still merge after invalid or failed ones');
}
{
 const p=realm();edit(p,'prompt','new');p.flush();
 check(!p.sent.some(x=>x.command==='ui-taskbar'),'uninitialized full draft is not written over host preferences');
 let ready=0;p.ctx.document.addEventListener('taskbar-draft-restored',()=>ready++);p.receive(nativeDraft);
 check(ready===1,'merged restoration releases the production draft-ready event');
 edit(p,'prompt','latest');p.receive({...nativeDraft,prompt:'DUPLICATE OLD'});
 check(p.nodes.prompt.value==='latest','duplicate initialization receipt cannot overwrite a later edit');
}
{
 const p=realm();p.receive(nativeDraft);p.flush();
 check(p.nodes.prompt.value===nativeDraft.prompt&&p.nodes.workflow.value===nativeDraft.workflow&&p.nodes.count.value==='4','untouched page restores native draft normally');
 check(!p.sent.some(x=>x.command==='ui-taskbar'),'untouched restoration does not write back or submit');
}
(async()=>{
 const p=realm();edit(p,'prompt','UNSAVED');const clearing=p.nodes['draft-clear'].onclick();await new Promise(setImmediate);p.flush();
 check(p.nodes.prompt.value===''&&!p.sent.some(x=>x.command==='ui-taskbar'),'real clear handler clears text immediately without writing early default host preferences');
 p.receive(nativeDraft);await clearing;p.flush();const saved=p.sent.findLast(x=>x.command==='ui-taskbar')?.data,q=realm();q.receive(saved);
 check(saved.prompt===''&&saved.workflow===''&&saved.count==='4'&&saved.mode==='expand'&&saved.productSkillCounts['product-lighting']===3,'clear final atomic save waits for merged untouched native preferences');
 check(q.nodes.workflow.value===''&&q.nodes.count.value==='4'&&q.ctx.window.aiFillProductSkills.count('product-lighting')===3,'native reopen of early clear preserves preferences without reviving cleared skill');
 const timeout=realm(),messages=[];
 timeout.ctx.draftReady=new Promise(()=>{});timeout.ctx.status=text=>messages.push(text);
 const app=require('node:fs').readFileSync('web/app.js','utf8');
 require('node:vm').runInContext(app.slice(app.indexOf('  function waitForInitialDraft('),app.indexOf('  async function loadInitial(')),timeout.ctx);
 edit(timeout,'prompt','DELETE ON TIMEOUT');const waiting=timeout.nodes['draft-clear'].onclick();await new Promise(setImmediate);timeout.flush();await waiting;
 check(timeout.nodes.prompt.value===''&&timeout.nodes.workflow.value===''&&!timeout.sent.some(x=>x.command==='ui-taskbar'),'production draft-ready timeout retains clear intent without writing uninitialized preferences');
 check(!timeout.ctx.importing&&messages.at(-1)==='草稿尚未恢复，暂未覆盖已保存的数量和生成偏好。','clear timeout releases controls and reports pending preferences without claiming references remain');
 timeout.receive(nativeDraft);timeout.flush();const recovered=timeout.sent.findLast(x=>x.command==='ui-taskbar')?.data;
 check(recovered?.prompt===''&&recovered?.workflow===''&&recovered?.count==='4'&&recovered?.productSkillCounts['product-lighting']===3,'late valid receipt after clear timeout persists merged preferences without resurrecting text or skill');
 console.log(`Checks: ${passed} PASS / ${failed} FAIL; isolated production JavaScript, not Photoshop acceptance.`);
 if(failed)process.exitCode=1;
})().catch(e=>{console.error(e);process.exitCode=1;});
