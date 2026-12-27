const vm=require('vm'),assert=require('assert/strict');
const source=require('fs').readFileSync(__dirname+'/../host/BatchLayer.cs','utf8');
let jsx=source.slice(source.indexOf('var previous=app.documents.length')).split('}";')[0]+'}';
jsx=jsx.replace('"+PreviewValidation+@"',source.split('PreviewValidation=@"')[1].split('";')[0]);
jsx=jsx.replace('"+TargetGuard+@"',source.split('TargetGuard=@"')[1].split('";')[0]);
const trace=['A'],A={name:'A',id:1},B={name:'B',id:2,layers:[{id:23}],activeLayer:{id:2},suspendHistory(){this.apply();}};
let current=A,exists=false,cache=null;
const app={preferences:{},documents:[A,B],get activeDocument(){return current},set activeDocument(d){if(current!==d)trace.push(d.name);current=d},open(){return app.activeDocument=cache}};
app.documents.add=()=>app.activeDocument={name:'PSD',layerComps:Object.assign([],{add(name){const c={name,apply(){},recapture(){}};this.push(c);return c}}),layers:Object.assign([],{getByName(name){return this.find(l=>l.name===name)}}),saveAs(){cache=this;exists=true},close(){app.activeDocument=B}};
const ctx={assert,app,UnitValue:x=>x,File:function(){this.exists=exists},LayerKind:{SMARTOBJECT:1},Units:{},DialogModes:{},NewDocumentMode:{},DocumentFill:{},BitsPerChannelType:{},SaveOptions:{},Extension:{},PhotoshopSaveOptions:function(){},ActionDescriptor:function(){return {putPath(){},putReference(){},putInteger(){}}},ActionReference:function(){this.putEnumerated=()=>{}},charIDToTypeID:x=>x,stringIDToTypeID:x=>x,executeAction(){},background:true,ElementPlacement:{PLACEBEFORE:2},meta:{sourceLayerId:23,sourceParents:'',docId:2,docName:'B',bounds:[0,0,64,64],containerWidth:64,containerHeight:64},layerId:0,containerPath:'test',imagePath:'test',temporaryPath:'temp',displayCompName:'',allowed:['test']};
jsx=jsx.replace('function apply(){',`doc.apply=apply;place=function(){let l={move(anchor){assert.equal(anchor.id,23)},id:8,kind:1,typename:'ArtLayer'};app.activeDocument.layers.push(l);return l};fit=function(){};findComp=function(){return commitReady?meta.variant:0};descriptor=function(){return {getObjectValue:function(){return {getString:function(){return 'test'},getInteger:function(){return meta.variant}}}}};function apply(){`);
ctx.preview=null;ctx.background=false;assert.throws(()=>vm.runInNewContext('(function(){'+jsx+'})()',ctx),/切回/);ctx.background=true;
for(const v of [1,2]){ctx.meta.variant=v;ctx.meta.containerCompName='comp'+v;for(const commitReady of [false,true]){ctx.commitReady=commitReady;let result=vm.runInNewContext('(function(){'+jsx+'})()',ctx);if(!commitReady)assert(result.requiresCommit);else ctx.layerId=result.layerId;assert.equal(current,A)}console.log('PASS shared JSX simulation',v,trace.join(' -> '));assert.equal(B.layers.length,2);assert.equal(B.layers[0].id,23);trace.splice(1)}
ctx.layerId=999;
assert.throws(()=>vm.runInNewContext('(function(){'+jsx+'})()',ctx),/已删除/);
assert.equal(current,A);
assert.equal(B.layers.length,2);assert.equal(B.layers[0].id,23);
console.log('PASS missing layer restores A without adding a duplicate');
