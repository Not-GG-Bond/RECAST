'use strict';
const fs = require('node:fs'), vm = require('node:vm'), assert = require('node:assert/strict');
const read = name => fs.readFileSync(__dirname + '/../host/' + name + '.cs','utf8');
const batch = read('BatchLayer'), single = read('FillCapture'), link = read('LinkInsert');
const guard = batch.split('TargetGuard=@"')[1].split('";')[0];
const linkProbe = link.split('LinkPhotoshopTargetProbe=@"')[1].split('";')[0];
let counts, reads, historyId;
const linkScope = {
 app:{version:'24.0.0'}, charIDToTypeID:v=>v, stringIDToTypeID:v=>v,
 ActionReference:function(){this.putProperty=(_,key)=>{this.key=key;};this.putEnumerated=()=>{};},
 executeActionGet(ref){
  if(!ref.key)return {getInteger(){if(historyId instanceof Error)throw historyId;return historyId;}};
  reads.push(ref.key);
  if(counts[ref.key] instanceof Error)throw counts[ref.key];
  return {hasKey:key=>Object.hasOwn(counts,key),getList:key=>({count:counts[key]})};
 }
};
vm.runInNewContext(linkProbe,linkScope);
reads=[];counts={targetLayersIDs:1};assert.equal(linkScope.linkSelectedLayerCount(),1);assert.deepEqual(reads,['targetLayersIDs']);
reads=[];counts={targetLayersIDs:2,targetLayers:1};assert.equal(linkScope.linkSelectedLayerCount(),2);assert.deepEqual(reads,['targetLayersIDs']);
counts={targetLayersIDs:0,targetLayers:1};assert.equal(linkScope.linkSelectedLayerCount(),0);
counts={targetLayers:1};assert.equal(linkScope.linkSelectedLayerCount(),1);
counts={targetLayersIDs:new Error('missing'),targetLayers:2};assert.equal(linkScope.linkSelectedLayerCount(),2);
counts={targetLayersIDs:undefined,targetLayers:undefined};assert.throws(()=>linkScope.linkSelectedLayerCount(),/LINK_TARGET.*24\.0\.0/);
historyId=57;assert.equal(linkScope.linkHistoryId(),57);
historyId=new Error('history unavailable');assert.throws(()=>linkScope.linkHistoryId(),/LINK_TARGET.*24\.0\.0/);
historyId=0;assert.throws(()=>linkScope.linkHistoryId(),/LINK_TARGET/);
assert.match(link,/string script=LinkPhotoshopTargetProbe\+/);
assert.match(link,/if\(linkSelectedLayerCount\(\)!==1\)/);
assert.match(single,/if\(linkSelectedLayerCount\(\)!==1\|\|doc\.activeLayer\.id!==anchor\.id/);
const doc = {typename:'Document', resolution:72, mode:'DocumentMode.RGB',bitsPerChannel:'8',colorProfileName:'sRGB'};
const board = {typename:'LayerSet',id:7,parent:doc}, group={typename:'LayerSet',id:8,parent:board};
const layer = {parent:group, id:15};doc.activeLayer=layer;
let history=11,hasMask=true;
const scope={app:{activeDocument:doc},descriptor:()=>({hasKey:()=>true,getBoolean:()=>hasMask}),ActionReference:function(){this.putEnumerated=()=>{}},charIDToTypeID:v=>v,stringIDToTypeID:v=>v,executeActionGet:()=>({getInteger:()=>history})};
vm.runInNewContext(guard,scope);
const meta={sourceLayerId:15,sourceParents:'8/7',sourceDpi:72,sourceDepthKey:'8',sourceColorMode:'RGB',sourceColorProfile:'sRGB'};
const get=()=>scope.requireAnchor(doc,meta,()=>layer);
assert.equal(get(),layer);assert.throws(()=>scope.requireAnchor(doc,meta,()=>null),/LINK_TARGET/);
board.id=9;assert.throws(get,/LINK_TARGET/);board.id=7;
for(const key of ['mode','resolution','bitsPerChannel','colorProfileName']){const before=doc[key];doc[key]=12;assert.throws(get,/LINK_TARGET/);doc[key]=before;}
const check=()=>scope.verifyTarget(layer,{...meta,requiresLayerMask:true,expectedContext:{historyId:11,parentPath:'8/7',layerId:15}});
check(); history++;assert.throws(check,/LINK_TARGET/);history--;hasMask=false;assert.throws(check,/LINK_MASK/);hasMask=true;
layer.allLocked=true;assert.throws(check,/LINK_TARGET/);
assert.equal((batch.match(/requireAnchor\(doc,meta,find\);/g)||[]).length,2);
assert.ok(single.indexOf('var anchor=requireAnchor(doc,META,findAnchor)')<single.indexOf('var holder=doc.artLayers.add()'));
assert.doesNotMatch(batch+single,/move\(doc,ElementPlacement\.PLACEATBEGINNING\)/);
const sharedStart=batch.indexOf('function find(parent,id){'),sharedEnd=batch.indexOf('function findComp(',sharedStart);
const helpers=batch.slice(sharedStart,sharedEnd);
let treeReads=0,fullReads=0,amFail=false;
const deepLayer={id:106,typename:'ArtLayer',kind:1};
const smart1={id:201,typename:'ArtLayer',kind:5,fileRef:'b-variants.psd'};
const smart2={id:202,typename:'ArtLayer',kind:5,fileRef:'other.psd'};
const deepTree={typename:'LayerSet',id:99,layers:[deepLayer,smart1,smart2]};
let amLayers=[{id:106,kind:1},{id:201,kind:5,fileRef:'b-variants.psd'},{id:202,kind:5,fileRef:'other.psd'}];
const fastDoc={typename:'Document',activeLayer:deepLayer,get layers(){treeReads++;return [deepTree];}};
function FakeRef(){this.prop=null;this.idx=null;this.id=null;this.putProperty=(_,p)=>{this.prop=p;};this.putEnumerated=()=>{};this.putIndex=(_,i)=>{this.idx=i;};this.putIdentifier=(_,id)=>{this.id=id;};}
const helperScope={
 doc:fastDoc,app:{activeDocument:fastDoc},LayerKind:{SMARTOBJECT:5},meta:{containerFile:'b-variants.psd'},
 ActionReference:FakeRef,charIDToTypeID:v=>v,stringIDToTypeID:v=>v,
 executeActionGet(r){
  if(r.prop==='numberOfLayers')return {getInteger:()=>amLayers.length};
  if(r.prop==='layerKind'){if(amFail)throw new Error('AM_UNAVAILABLE');const item=amLayers[r.idx-1];return {hasKey:k=>k==='layerKind' && item.kind!==undefined,getInteger:()=>item.kind};}
  fullReads++;
  const item=r.idx?amLayers[r.idx-1]:amLayers.find(x=>x.id===r.id);
  return {hasKey:k=>k==='smartObject' && !!item.fileRef,getObjectValue:()=>({getString:()=>item.fileRef}),getInteger:()=>item.id};
 }
};
vm.runInNewContext(helpers,helperScope);
assert.equal(helperScope.find(fastDoc,106),deepLayer);assert.equal(treeReads,0);
assert.equal(helperScope.find(fastDoc,201),smart1);assert.ok(treeReads>0);
treeReads=0;fullReads=0;amLayers=[{id:106,kind:1},{id:202,kind:5,fileRef:'other.psd'}];
assert.equal(helperScope.recoverBinding(fastDoc),null);assert.equal(treeReads,0);assert.equal(fullReads,1);
treeReads=0;fullReads=0;amLayers=[{id:106,kind:1},{id:201,kind:5,fileRef:'b-variants.psd'},{id:202,kind:5,fileRef:'other.psd'}];
assert.equal(helperScope.recoverBinding(fastDoc),smart1);assert.equal(fullReads,2);
amLayers=[{id:201,kind:5,fileRef:'b-variants.psd'},{id:202,kind:5,fileRef:'b-variants.psd'}];
assert.throws(()=>helperScope.recoverBinding(fastDoc),/多个结果图层副本/);
treeReads=0;amFail=true;amLayers=[{id:106,kind:1},{id:201,kind:5,fileRef:'b-variants.psd'},{id:202,kind:5,fileRef:'other.psd'}];
assert.equal(helperScope.recoverBinding(fastDoc),smart1);assert.ok(treeReads>0);
const previewCode=batch.split('PreviewValidation=@"')[1].split('";')[0];
let placeJsx=single.slice(single.indexOf('var previous=app.documents.length',single.indexOf('public static int Place('))).split('";')[0];
placeJsx=placeJsx.replace('"+BatchLayer.PreviewValidation+BatchLayer.TargetGuard+LinkPhotoshopTargetProbe+@"',previewCode+'\n'+guard+'\n'+linkProbe);
function runSinglePlace(opts){
 let suspendCalls=0,rollbacks=0,anchorTreeReads=0,selStored=0,selLoaded=0,chRemoved=0;
 const src={id:15,parent:null},prevDoc={id:99,name:'other.psd'};
 const singleDoc={
  id:7,name:'a.psd',resolution:72,mode:'DocumentMode.RGB',bitsPerChannel:'8',colorProfileName:'sRGB',
  width:{as:()=>100},height:{as:()=>100},activeLayer:src,activeChannels:['RGB'],activeHistoryState:'H0',
  get layers(){anchorTreeReads++;return [src];},artLayers:{add:()=>({id:50,remove(){}})},
  channels:{add:()=>({name:'',remove(){chRemoved++;}})},
  selection:{get bounds(){return [0,0,10,10];},store(){selStored++;},load(){selLoaded++;},deselect(){}},
  suspendHistory(label,code){
   suspendCalls++;singleDoc.activeHistoryState='H1';
   try{assert.equal(code,'applySingle()');singleDoc.applySingle();}catch(e){if(!opts.swallowError)throw e;}
  }
 };
 let activeDoc=prevDoc;
 const appObj={documents:[prevDoc,singleDoc],get activeDocument(){return activeDoc;},set activeDocument(d){activeDoc=d;},preferences:{rulerUnits:'CM'},displayDialogs:'ALL'};
 const placed={id:88,move(){},resize(){if(opts.failResize)throw new Error('RESIZE_BOOM');},translate(){}};
 const ctx={
  app:appObj,META:{docId:7,docName:'a.psd',docWidth:100,docHeight:100,sourceLayerId:15,sourceParents:'',bounds:[0,0,10,10],variant:1,variantCount:1},
  IMAGEPATH:'a.png',LAYERMASKPATH:'',BACKGROUND:true,preview:null,
  Units:{PIXELS:'PX'},DialogModes:{NO:'NO'},ElementPlacement:{PLACEBEFORE:2},AnchorPosition:{MIDDLECENTER:1},SelectionType:{REPLACE:1},
  UnitValue:x=>x,File:function(p){this.path=p;},
  ActionDescriptor:function(){return {putPath(){},putReference(){},putObject(){},putBoolean(){},putClass(){},putEnumerated(){}};},
  ActionReference:function(){return {putProperty(){},putEnumerated(){}};},
  charIDToTypeID:v=>v,stringIDToTypeID:v=>v,
  executeAction(id){if(id==='Plc ')singleDoc.activeLayer=placed;},
  executeActionGet(){return {getObjectValue:()=>({getBoolean:()=>false,getList:()=>({getDouble:i=>i===2?(opts.failResize?20:10):i===7?10:0})})};}
 };
 const wrapped='(function(){'+placeJsx.replace('function applySingle(){','doc.applySingle=applySingle;function applySingle(){')+'})()';
 const sandbox=vm.createContext(ctx);
 let hist='H0';
 Object.defineProperty(singleDoc,'activeHistoryState',{get:()=>hist,set:v=>{if(v==='H0')rollbacks++;hist=v;}});
 let ret=null,err=null;
 try{ret=vm.runInContext(wrapped,sandbox);}catch(e){err=e;}
 return {ret,err,suspendCalls,rollbacks,anchorTreeReads,selStored,selLoaded,chRemoved,activeDoc,activeLayer:singleDoc.activeLayer,units:appObj.preferences.rulerUnits,dialogs:appObj.displayDialogs,prevDoc,src};
}
const okSingle=runSinglePlace({});
assert.equal(okSingle.err,null);assert.equal(okSingle.ret,88);assert.equal(okSingle.suspendCalls,1);assert.equal(okSingle.rollbacks,0);
assert.equal(okSingle.anchorTreeReads,0);assert.equal(okSingle.selStored,1);assert.equal(okSingle.selLoaded,1);assert.equal(okSingle.chRemoved,1);
assert.equal(okSingle.activeDoc,okSingle.prevDoc);assert.equal(okSingle.activeLayer,okSingle.src);assert.equal(okSingle.units,'CM');assert.equal(okSingle.dialogs,'ALL');
const swallowed=runSinglePlace({failResize:true,swallowError:true});
assert.match(swallowed.err.message,/RESIZE_BOOM/);assert.equal(swallowed.suspendCalls,1);assert.equal(swallowed.rollbacks,1);
assert.equal(swallowed.activeDoc,swallowed.prevDoc);assert.equal(swallowed.activeLayer,swallowed.src);assert.equal(swallowed.units,'CM');assert.equal(swallowed.dialogs,'ALL');
console.log('PASS: real placement guard rejects deleted or regrouped sources, color/geometry changes, stale history, missing PS masks and locked results');
