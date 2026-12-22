'use strict';
// Production quantity handler, update snapshot, UI draft restore and submit.
// No Photoshop, window handles, user settings or network are used.
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const root=process.env.AIFILL_SKILL_SOURCE || '.';
const read=n=>fs.readFileSync(root+'/'+n,'utf8');
const app=read('web/app.js'),layout=read('web/taskbar-layout.js');
let checks=0;
function check(ok,label){assert(ok,label);checks++;console.log('PASS: '+label);}
function realm(saved={}){
  const listeners={},receivers=[],sent=[],timers=new Map(),storage=new Map([['recast-taskbar-draft',JSON.stringify(saved)]]);let sequence=0;
  const nodes=Object.fromEntries(['prompt','count','mode','workflow','promptMode','draft-clear','generate'].map(id=>[id,{
    value:id==='count'?'1':id==='mode'?'auto':id==='promptMode'?'direct':'',dataset:{},listeners:{},
    addEventListener(type,fn){(this.listeners[type]??=[]).push(fn);},
    dispatchEvent(e){for(const fn of this.listeners[e.type]||[])fn(e);},focus(){},setAttribute(){},setSelectionRange(){}
  }]));
  const document={body:{classList:{contains(){return false;},toggle(){}}},querySelector:()=>null,documentElement:{dataset:{}},getElementById:id=>nodes[id]||null,
    addEventListener(type,fn){(listeners[type]??=[]).push(fn);},dispatchEvent(e){for(const fn of listeners[e.type]||[])fn(e);}};
  const ready=new Promise(resolve=>document.addEventListener('taskbar-draft-restored',resolve));
  const chrome={webview:{addEventListener(type,fn){receivers.push(fn);},postMessage:m=>sent.push(m)}};
  const ctx={document,chrome,window:{chrome,addEventListener(){},aiFillLayout:{active:()=>true,apply(){},sync(){},closeOptions(){},closeSkills(){}}},
    Event:function(type){this.type=type;},localStorage:{getItem:k=>storage.get(k)??null,setItem:(k,v)=>storage.set(k,v)},
    setTimeout(fn){timers.set(++sequence,fn);return sequence;},clearTimeout(id){timers.delete(id);},
    native:true,submission:0,draftUndo:null, referencesOpen:false,settingsLoaded:true, composing:false, settingsAttempt:null,settingsDirty:()=>false,
    syncJob(){ctx.busy=ctx.generating;},acceptsNext:false,generating:false,
    $:id=>nodes[id],moveRepairSession:'',moveRepairPreparing:false,busy:false,importing:false,switching:false,initializing:false,opening:false,
    waitForInitialDraft:()=>ready,references:[],settings:{generationChannel:'flowith',flowithModel:'original',flowithFreeMode:true},defaults:{},fields:[],key:'',
    mentions:{close(){}},referenceBusy(){},renderReferences(){},updateLayout:async()=>{},isDesignFlow:()=>false,isFlowith:()=>true,status(){},
    request:async(command,data)=>{sent.push({command,data});return {};}};
  vm.createContext(ctx);vm.runInContext(read('web/reference-prompt.js'),ctx);vm.runInContext(read('web/product-skills.js'),ctx);
  vm.runInContext(app.slice(app.indexOf('  window.aiFillUpdateSnapshot ='),app.indexOf("  $('generate').onclick")),ctx);
  vm.runInContext(app.slice(app.indexOf('  function snapshotDraft()'),app.indexOf("  $('references-open').onclick")),ctx);
  vm.runInContext(app.slice(app.indexOf("  async function generate(chatRequestId = '')"),app.indexOf('  // A task-local shortcut:')),ctx);
  vm.runInContext(read('web/ui.js'),ctx);
  return {ctx,nodes,sent,storage,message(data){for(const f of receivers)f({data});},receive(taskbar){for(const f of receivers)f({data:{id:'ui-ui-init',ok:true,value:{appearance:'ios',theme:'dark',taskbar}}});},
    choose(skill,count){nodes.workflow.value=skill;ctx.option={value:String(count)};ctx.button={};ctx.sync=()=>{};
      vm.runInContext(layout.slice(layout.indexOf('    button.onclick = () => {'),layout.indexOf('    return button;'))+'button.onclick();',ctx);},
    flush(){for(const [id,f] of timers){timers.delete(id);f();}}};
}
module.exports={realm};
if(require.main===module)(async()=>{
 const old=realm();old.receive({});old.nodes.count.value='4';old.nodes.count.dataset.countExplicit='true';
 old.choose('remove-product',3);old.choose('product-lighting',1);old.choose('move-repair',4);old.nodes.workflow.value='remove-product';
 const snapshot=JSON.parse(JSON.stringify(old.ctx.window.aiFillUpdateSnapshot()));
 const page=realm();page.receive(snapshot);
 console.log('OBSERVED: quantity before update=3, after update='+page.ctx.window.aiFillProductSkills.count('remove-product'));
 check(page.ctx.window.aiFillProductSkills.count('remove-product')===3,'explicit skill quantity survives actual update snapshot and native draft restore');
 check(page.ctx.window.aiFillProductSkills.count('product-lighting')===1&&page.ctx.window.aiFillProductSkills.count('move-repair')===4,'each skill quantity is restored independently');
 check(page.nodes.count.value==='4'&&page.nodes.count.dataset.countExplicit==='true','ordinary quantity and explicit choice remain separate');
 await page.ctx.generate();const submitted=page.sent.findLast(x=>x.command==='generate');
 check(submitted.data.workflow==='remove-product'&&submitted.data.count===3&&submitted.data.countExplicit,'restored quantity reaches production generation request');
 check(submitted.data.mode==='material'&&page.ctx.settings.flowithFreeMode,'restore does not change scope, model, channel or billing mode');
 old.flush();const saved=JSON.parse(old.storage.get('recast-taskbar-draft'));
 const nativeSave=old.sent.findLast(x=>x.command==='ui-taskbar');
 check(nativeSave?.data.productSkillCounts?.['remove-product']===3,'quantity choice alone persists to native taskbar draft');
 check(saved.productSkillCounts?.['product-lighting']===1,'quantity choice alone persists local draft');
 const reopened=realm(saved);
 check(reopened.ctx.window.aiFillProductSkills.count('remove-product')===3,'local page reload restores selected skill quantity');
 check(reopened.ctx.window.aiFillProductSkills.count('move-repair')===4&&reopened.nodes.workflow.value!=='move-repair','quantities cannot restore a PS baseline or begin a skill');
 const defaults=realm({count:'4',workflow:'remove-product'});
 check(defaults.ctx.window.aiFillProductSkills.count('remove-product')===2,'legacy draft does not confuse ordinary four with default skill two');
 const invalid=realm({productSkillCounts:{'remove-product':0,'product-lighting':'4','move-repair':5,stainless:1,constructor:3}});
 check(['remove-product','product-lighting','move-repair'].every(id=>invalid.ctx.window.aiFillProductSkills.count(id)===2),'corrupt, unknown and nonnumeric saved counts cannot alter valid defaults');
 const copied=page.ctx.window.aiFillProductSkills.snapshot();copied['remove-product']=1;
 check(page.ctx.window.aiFillProductSkills.count('remove-product')===3,'snapshot is detached from live quantity state');
 const nativeBefore=page.sent.length;page.receive({...snapshot,productSkillCounts:{'remove-product':2}});page.flush();
 check(page.sent.length===nativeBefore,'native restoration itself does not emit a write-back or submit');
 check(page.ctx.window.aiFillProductSkills.count('remove-product')===3&&page.ctx.window.aiFillProductSkills.count('product-lighting')===1,'duplicate initialization cannot replace already restored skill preferences');
 check(page.ctx.window.aiFillProductSkills.count('stainless')===null,'stainless four variants remain outside product count state');
 const clear=realm();clear.receive({});clear.nodes.count.value='4';clear.nodes.count.dataset.countExplicit='true';
 clear.choose('remove-product',3);clear.choose('product-lighting',1);clear.choose('move-repair',4);
 clear.nodes.prompt.value='old text';clear.nodes.workflow.value='remove-product';
 let release,waiting=false;
 clear.ctx.request=async(command,data)=>{clear.sent.push({command,data});if(command==='reference-draft'){waiting=true;await new Promise(resolve=>{release=resolve;});}return {};};
 const clearing=clear.nodes['draft-clear'].onclick();
 await new Promise(setImmediate);
 check(waiting,'clear waits on the real reference-draft request');
 clear.flush();
 check(clear.sent.findLast(x=>x.command==='ui-taskbar').data.productSkillCounts['remove-product']===3,'debounced native save completes before slow reference removal');
 release();await clearing;
 const final=clear.sent.findLast(x=>x.command==='ui-taskbar').data;
 const nativeReopen=realm();nativeReopen.receive(final);
 check(nativeReopen.ctx.window.aiFillProductSkills.count('remove-product')===3&&nativeReopen.ctx.window.aiFillProductSkills.count('product-lighting')===1&&nativeReopen.ctx.window.aiFillProductSkills.count('move-repair')===4,'late direct clear save preserves all skill quantities on native reopen');
 check(final.prompt===''&&final.workflow==='remove-product'&&final.count==='4'&&final.countExplicit,'clear removes text and retains the active skill without resetting ordinary quantity');
 console.log('Checks: '+checks+'; production JavaScript entry paths only, not Photoshop acceptance.');
})().catch(e=>{console.error(e);process.exitCode=1;});
