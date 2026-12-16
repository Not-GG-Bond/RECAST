'use strict';
const fs=require('fs'),vm=require('vm'),assert=require('assert');
const app=fs.readFileSync('web/app.js','utf8');let checks=0;
function check(value,label){assert(value,label);checks++;console.log('PASS: '+label);}
function node(value=''){return {value,hidden:true,disabled:false,dataset:{},handlers:{},addEventListener(name,cb){(this.handlers[name]??=[]).push(cb);},dispatchEvent(e){return Promise.all((this.handlers[e.type]||[]).map(fn=>fn(e)));},focus(){}};}
const elements={generate:node(),workflow:node(),count:node('4'),prompt:node('参考 @参考图7'),mode:node('auto')};
elements.count.dataset.countExplicit='true';
const requests=[],statuses=[],queue=[];
const settings={generationChannel:'flowith',flowithModel:'actual-original',flowithFreeMode:true};
const ctx={window:{aiFillLayout:{active:()=>true,closeOptions(){},closeSkills(){}}},$:id=>elements[id],moveRepairSession:'',moveRepairPreparing:false,moveRepairSelection:0,opening:false,initializing:false,settingsLoaded:true,composing:false,submission:0,generating:false,syncJob(){},busy:false,switching:false,importing:false,settings,
 document:{dispatchEvent(){}},references:[{name:'品牌参考',mentionId:7,dataUrl:'data:image/png;base64,test',source:'upload'}],mentions:{close(){}},referenceBusy(){},refreshModel(){},status:text=>statuses.push(text),isDesignFlow:()=>false,isFlowith:()=>true,openSettings(){throw Error('unexpected settings');},Event:function(type){this.type=type;},
 request(command,data){requests.push({command,data});if(command==='move-repair-begin')return new Promise((resolve,reject)=>queue.push({resolve,reject}));return Promise.resolve({});}};
vm.createContext(ctx);vm.runInContext(fs.readFileSync('web/reference-prompt.js','utf8'),ctx);vm.runInContext(fs.readFileSync('web/product-skills.js','utf8'),ctx);
vm.runInContext(app.slice(app.indexOf("  $('workflow').addEventListener('change',async(event)=>{"),app.indexOf("  if (!$('count').dataset.countExplicit)")),ctx);
vm.runInContext(app.slice(app.indexOf("  async function generate(chatRequestId = '')"),app.indexOf('  // A task-local shortcut:')),ctx);
vm.runInContext('function consume(message){'+app.slice(app.indexOf('    if(message.moveRepairConsumed'),app.indexOf('    if (message.referenceMentionPick'))+'}',ctx);
(async()=>{
 const original=JSON.stringify(settings);elements.workflow.value='move-repair';const begin=elements.workflow.dispatchEvent({type:'change'});
 check(ctx.moveRepairPreparing&&requests.length===1&&requests[0].command==='move-repair-begin','selecting skill requests one before snapshot without generation');
 await ctx.generate();check(requests.length===1,'Generate cannot race baseline capture');
 queue.shift().resolve({id:'baseline-1'});await begin;
 check(!ctx.moveRepairPreparing&&ctx.moveRepairSession==='baseline-1','accepted before snapshot enables normal Generate');
 await ctx.generate();const submitted=requests.at(-1);
 check(submitted.command==='generate'&&submitted.data.workflow==='move-repair'&&submitted.data.moveRepairSession==='baseline-1','normal Generate sends bound baseline identity');
 check(submitted.data.count===2&&submitted.data.countExplicit===true&&submitted.data.references[0].mentionId===7,'default two and existing reference IDs survive');
 check(JSON.stringify(settings)===original&&elements.count.value==='4','ordinary channel/mode/count are unchanged');
 ctx.consume({moveRepairConsumed:'older-session'});check(ctx.moveRepairSession==='baseline-1','stale consumption cannot clear newer baseline');
 ctx.consume({moveRepairConsumed:'baseline-1'});
 check(ctx.moveRepairSession===''&&elements.workflow.value==='','submitted/unknown generation clears consumed skill without recapturing moved image');
 const submits=requests.filter(x=>x.command==='generate').length;elements.workflow.value='move-repair';await ctx.generate();
 check(requests.filter(x=>x.command==='generate').length===submits,'missing baseline never generates');
 const stale=elements.workflow.dispatchEvent({type:'change'});elements.workflow.value='';await elements.workflow.dispatchEvent({type:'change'});queue.shift().resolve({id:'obsolete'});await stale;
 check(!ctx.moveRepairSession&&!ctx.moveRepairPreparing,'late capture reply cannot resurrect a removed skill');
 elements.workflow.value='move-repair';const failed=elements.workflow.dispatchEvent({type:'change'});queue.shift().reject(new Error('capture failed'));await failed;
 check(!ctx.moveRepairPreparing&&!ctx.moveRepairSession&&elements.workflow.value==='','capture failure restores ordinary usable state');
 // Execute the real draft-restoration/save module, not a regex assertion.
 const controls={prompt:node(''),mode:node('auto'),workflow:node(''),promptMode:node('direct'),count:node('1')},messages=[],listeners=[];
 const storage=new Map([['recast-taskbar-draft',JSON.stringify({workflow:'move-repair',prompt:'保留草稿',count:'3'})]]);
 const docListeners={};const document={documentElement:{dataset:{}},getElementById:id=>controls[id]||null,addEventListener:(n,f)=>(docListeners[n]??=[]).push(f),dispatchEvent(e){for(const f of docListeners[e.type]||[])f(e);}};
 const chrome={webview:{postMessage:m=>messages.push(m),addEventListener:(type,fn)=>listeners.push(fn)}};
 const d={window:{chrome,addEventListener(){}},chrome,document,Event:function(type){this.type=type;},localStorage:{getItem:k=>storage.get(k)||null,setItem:(k,v)=>storage.set(k,v)},setTimeout(fn){fn();return 1;},clearTimeout(){}};
 vm.createContext(d);vm.runInContext(fs.readFileSync('web/ui.js','utf8'),d);
 check(controls.workflow.value===''&&controls.prompt.value==='保留草稿'&&controls.count.value==='3','local draft restoration preserves text/count but cannot recapture after as before');
 for(const fn of listeners)fn({data:{id:'ui-ui-init',ok:true,value:{appearance:'ios',theme:'dark',taskbar:{workflow:'move-repair',prompt:'宿主草稿',count:'4'}}}});
 check(controls.workflow.value===''&&controls.prompt.value==='宿主草稿','host draft restoration also drops live-only move skill');
 controls.workflow.value='move-repair';await controls.workflow.dispatchEvent({type:'change'});
 check(JSON.parse(storage.get('recast-taskbar-draft')).workflow===''&&messages.at(-1).data.workflow==='move-repair'&&messages.at(-1).data.moveRepairSession==='','local draft cannot authorize a baseline; host receives workflow with explicit ID field');
 // Exercise the production checkpoint restore function and ensure no Begin.
 vm.runInContext(app.slice(app.indexOf('  window.aiFillMoveRepairState ='),app.indexOf('  // The host freezes input')),ctx);
 const valid='123456789012345678901234567890ab';const beforeRestore=requests.length;
 check(ctx.window.aiFillRestoreMoveRepair(valid)&&ctx.moveRepairSession===valid&&elements.workflow.value==='move-repair','verified host ID restores workflow and exact session');
 check(requests.length===beforeRestore,'restore performs no capture, analysis or generation');
 check(!ctx.window.aiFillRestoreMoveRepair('../bad')&&!ctx.moveRepairSession,'invalid checkpoint UI ID cannot restore');
 d.window.aiFillRestoreMoveRepair=id=>{controls.workflow.value='move-repair';return id===valid;};
 d.window.aiFillMoveRepairState=()=>valid;
 // A second init reply must not supersede local edits. Use a fresh document for a valid checkpoint.
 listeners.length=0;storage.clear();
 vm.runInNewContext(fs.readFileSync('web/ui.js','utf8'),{...d});
 for(const fn of listeners)fn({data:{id:'ui-ui-init',ok:true,value:{appearance:'ios',theme:'dark',taskbar:{workflow:'move-repair',moveRepairSession:valid,prompt:'same before',count:'2'}}}});
 check(controls.workflow.value==='move-repair'&&controls.prompt.value==='same before','ui-init restores only the host-approved baseline without change event');
 document.dispatchEvent({type:'move-repair-ready'});
 check(messages.at(-1).data.moveRepairSession===valid&&JSON.parse(storage.get('recast-taskbar-draft')).workflow==='','accepted Begin persists exact host ID but never local authority');
 const requestCount=requests.length;elements.workflow.value='';await elements.workflow.dispatchEvent({type:'change',localDraftRestore:true});
 check(requests.length===requestCount,'local draft init cannot send Leave before verified ui-init returns');
 console.log('Checks: '+checks+'; production JavaScript handlers, no PS/image/planner requests.');
})().catch(e=>{console.error(e);process.exitCode=1;});
