'use strict';
const assert=require('node:assert/strict');
const {display}=require('../uxp/background-display');
const subscribe=require('../uxp/context-events');
async function test(fault,regular=false){
  const s={name:'RECAST fixture B 115',document:20,active:11,width:40,height:50,layer:3,history:32,lease:'lease'};
  const a={id:11,name:'RECAST fixture A 115',width:128,height:128},b={id:20,name:fault==='real'?'user.psd':'RECAST fixture B 115',width:40,height:50};
  if(fault==='large')a.width=513;let writes=0,finished,disposed=0,history=32,valid=true,claimed=false;
  if(regular){s.fixtureOnly=false;s.name=b.name='样本 B.psd';a.name='样本 A.psd';s.width=b.width=2000;s.height=b.height=1920;}
  const marker='RECAST · '+'f'.repeat(32);
  const ps={app:{documents:regular?[a,b,{id:23,name:"C.psd"}]:[a,b],activeDocument:a},action:{async batchPlay(cmds){
    for(const cmd of cmds){assert.equal(cmd._obj,'get');assert.deepEqual(cmd._target.at(-1),{_ref:'document',_id:20});}
    return [{layerID:3,layerKind:1,visible:true,name:fault==='renamed'?'user':marker,hasUserMask:fault==='mask'},{ID:history}];
  }},core:{async executeAsModal(fn){if(fault==='layerChanged')history++;await fn({isCancelled:fault==='cancel'});}},imaging:{
    async createImageDataFromBuffer(bytes){assert.deepEqual([...bytes],[31,45,88,128]);return {dispose(){disposed++;}};},
    async putPixels(options){writes++;assert.equal(options.documentID,20);assert.equal(options.layerID,3);assert.deepEqual(options.targetBounds,{left:5,top:2});if(fault==='unknown')throw Error('unknown');history++;if(fault==='interrupted')ps.app.activeDocument=b;},
    async getPixels(opts){assert.equal(opts.documentID,20);assert.equal(opts.layerID,3);assert.deepEqual(opts.sourceBounds,{left:5,top:2,right:6,bottom:3});return {sourceBounds:{left:5,top:fault==='offset'?3:2},imageData:{width:1,height:1,components:4,async getData(){return [31,45,fault==='mismatch'?98:88,128];},dispose(){}}};}
  }};
  async function send(path,data){assert.equal(path,'/v1/context');assert.equal(data.marker,marker);
    if(data.displayRequest==='pixels')return {width:1,height:1,left:5,top:2,rgba:'Hy1YgA=='};
    if(data.displayRequest==='claim'){
      if(fault==='changed')ps.app.activeDocument=b;
      if(fault==='busy')valid=false;
      if(claimed||fault==='duplicate')return false;
      claimed=true;return true;
    }
    if(data.displayRequest==='finish')finished=data;
  }
  if(fault==='unknown')await assert.rejects(display(ps,send,s,()=>valid),/unknown/);
  else assert.equal(await display(ps,send,s,()=>valid),!fault);
  assert.equal(writes,!fault||['unknown','mismatch','offset','interrupted'].includes(fault)?1:0);assert.equal(disposed,['renamed','mask','real','large'].includes(fault)?0:1);
  if(claimed){assert.equal(finished.verified,!fault);assert.equal(finished.untouched,writes===0);}
  console.log('PASS display',fault||'success');
}
async function events(){
  const sent=[];let listener,reads=0;
  const doc={id:8,name:'fixture',activeLayers:[{id:4}]};
  const ps={app:{documents:[doc],activeDocument:doc,currentTool:{id:'moveTool'}},action:{addNotificationListener(events,fn){listener=fn;},removeNotificationListener(){listener=null;},async batchPlay(cmds){reads++;assert(cmds.every(c=>c._obj==='get'));return [{layerID:4,textKey:{textStyleRange:[{textStyle:{verticalScale:85,tracking:22,color:{red:0,grain:10,blue:255}}}]}},{},{}];}}};
  const stop=subscribe(ps,async(path,data)=>{if(data.displayRequest)return {disabled:true};sent.push(data);});
  const wait=()=>new Promise(resolve=>setTimeout(resolve,245));
  listener('select');listener('select');listener('select');await wait();assert.equal(reads,1);assert.equal(sent[0].scene.vertical,85);assert.equal(sent[0].scene.color,'#000aff');
  listener('toolModalStateChanged',{tool:{ID:'crop'},state:{_value:'enter'}});listener('modalStateChanged',{level:1});listener('modalStateChanged',{level:0});await wait();assert.equal(reads,1);assert.equal(sent.at(-1).modal,true);
  listener('toolModalStateChanged',{state:{_value:'exit'}});listener('close');await wait();assert.equal(reads,2);assert.equal(sent.at(-1).topologyChanged,true);assert.equal(sent.at(-1).activeId,8);assert.equal(sent.at(-1).scene.kind,'text');
  let index=4;
  ps.action.batchPlay=async cmds=>{
    assert(cmds.every(c=>c._obj==='get'));
    if(cmds.length===1){assert.equal(cmds[0]._target[1]._value,'mask');return [{itemIndex:4}];}
    return [{layerID:4,layerKind:1,hasUserMask:true,targetChannels:[{_index:index}],userMaskDensity:178,userMaskFeather:3},{}];
  };
  listener('historyStateChanged');await wait();assert.equal(sent.at(-1).scene.kind,'mask');assert.equal(sent.at(-1).scene.density,70);assert.equal(sent.at(-1).scene.feather,3);
  index=1;listener('select');await wait();assert.equal(sent.at(-1).scene.kind,'pixel');
  const h={contextToolsProtocol:1,materialSession:'one',activity:{materialViewRevision:1}};
  const before=sent.length;
  stop.observeHost(h);stop.observeHost(h);await wait();assert.equal(sent.length,before+1);
  stop.observeHost(h);await wait();assert.equal(sent.length,before+1);
  h.activity.materialViewRevision++;h.activity.placing=true;stop.observeHost(h);await wait();assert.equal(sent.length,before+1);
  h.activity.placing=false;stop.observeHost(h);await wait();assert.equal(sent.length,before+2);
  stop();assert(!listener);console.log('PASS merged notifications, nested modal, close, indexed mask, caption refresh and cleanup');
}
(async()=>{for(const f of ['','changed','busy','renamed','mask','cancel','duplicate','layerChanged','unknown','real','large','interrupted','offset','mismatch'])await test(f);await test('',true);await test('interrupted',true);await events();})().catch(e=>{console.error(e);process.exitCode=1;});
