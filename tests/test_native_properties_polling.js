'use strict';
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const Controller=require('../uxp/controller.js');
let now=100000,lifecycle,healths=0,contexts=0,views=0,writes=0,matched=false,deferred=false;
const requests=[],intervals=new Map(),timers=new Map(),nodes=new Map();let serial=0;
const target={docId:7,layerId:8,selectedCount:1,fileReference:'existing.psd',compID:1};
function element(){return {hidden:false,textContent:'',className:'',attrs:{},addEventListener(){},focus(){},getAttribute(k){return this.attrs[k];},setAttribute(k,v){this.attrs[k]=String(v);},removeAttribute(k){delete this.attrs[k];}};}
const scope={Date:{now:()=>now},AIFillPropertiesController:Controller,
 document:{documentElement:element(),body:element(),getElementById(id){if(!nodes.has(id))nodes.set(id,element());return nodes.get(id);}},
 aiFillPropertiesPlatform:{setup(v){lifecycle=v;},async readHealth(){healths++;return {ok:true,activity:{},uiTheme:'dark'};},async request(path,data){
   requests.push({path,data});
   if(path==='/v1/context'){contexts++;return data.passive && deferred?{contextDeferred:true}:matched?target:null;}
   if(path==='/v1/view'){views++;return {matched:true,context:target,total:1,canSelect:true,items:[{id:'r',number:1,selected:true,thumbnail:'fixture'}]};}
   if(path==='/v1/select'){writes++;return {matched:true,context:target,total:1,canSelect:true,items:[{id:'r',number:1,selected:true,thumbnail:'fixture'}]};}
   throw Error(path);
 }},
 setInterval(fn){intervals.set(++serial,fn);return serial;},clearInterval(id){intervals.delete(id);},
 setTimeout(fn){timers.set(++serial,fn);return serial;},clearTimeout(id){timers.delete(id);}
};
vm.createContext(scope);vm.runInContext(fs.readFileSync(require.resolve('../uxp/panel.js'),'utf8'),scope);
const tick=async()=>{for(let i=0;i<25;i++)await Promise.resolve();};
const poll=async()=>{now+=1200;for(const fn of intervals.values())fn();await tick();};
function check(value,label){assert.ok(value,label);console.log('PASS: '+label);}
(async()=>{
 lifecycle.show();await tick();check(contexts===1,'show reads current context once');
 for(let i=0;i<9;i++)await poll();check(contexts===4 && healths===14,'unmatched visible window reads context once per 3.6s, health stays responsive');
 matched=true;for(let i=0;i<3;i++)await poll();check(views===1,'new layer is discovered after bounded idle interval');
 const before=contexts;await poll();check(contexts===before+1,'matched result keeps normal 1.2s refresh');
 deferred=true;await poll();check(vm.runInContext('controller.view.matched && controller.view.canSelect',scope),'passive input deferral retains selectable existing preview');
 await vm.runInContext("controller.select('r')",scope);check(writes===1,'explicit choice still reaches selection without waiting for passive idle');
 check(requests.filter(x=>x.path==='/v1/context').some(x=>x.data.passive===false),'explicit choice carries non-passive validation');
 const stalePoll=[...intervals.values()][0];lifecycle.hide();const stopped=contexts;stalePoll();await tick();check(contexts===stopped && intervals.size===0,'hidden window cannot keep or restart context polling');
 deferred=false;lifecycle.show();await tick();check(contexts===stopped+1,'reopening refreshes immediately without extra timers');
 lifecycle.destroy();const stoppedHealth=healths;stalePoll();await tick();check(contexts===stopped+1 && healths===stoppedHealth,'destroy suppresses late timer callback');
 check(writes===1,'passive polling never writes or submits generation');
 console.log('LIMIT: actual renderer/controller lifecycle with simulated transport; not Photoshop input acceptance.');
})().catch(e=>{console.error(e);process.exitCode=1;});
