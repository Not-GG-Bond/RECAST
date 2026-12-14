const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const path=require('node:path');
const text=fs.readFileSync(path.join(__dirname,'../host/FillCapture.cs'),'utf8');
const match=text.match(/\n if\(previewHistory &&[\s\S]*?\n return meta;/);
assert.ok(match,'production preview branch found');const script='(function(){'+match[0]+'})()';
function run({bounds=[400,250,600,450],history=true,retired=false,wrongSize=false}={}){
 const calls=[],meta={},copy={width:{as:()=>wrongSize?100:2000},height:{as:()=>1400},mode:'rgb',componentChannels:['R','G','B'],selection:{deselect:()=>calls.push('deselect')},changeMode:()=>calls.push('mode'),convertProfile:()=>calls.push('profile'),resizeImage:(w,h)=>calls.push(['resize',w.value,h.value]),saveAs:()=>calls.push('save')};
 Object.defineProperty(copy,'activeHistoryState',{set:()=>{calls.push('history');if(retired)throw new Error('retired history state');}});
 const scope={previewHistory:history?{}:null,b:bounds,docWidth:2000,docHeight:1400,copy,meta,DocumentMode:{RGB:'rgb'},BitsPerChannelType:{EIGHT:8},ChangeMode:{RGB:'rgb'},Intent:{RELATIVECOLORIMETRIC:0},ResampleMethod:{BICUBIC:0},Extension:{LOWERCASE:0},File:function(path){this.path=path;},UnitValue:function(value){return {value};},PREVIEWPATH:'preview.png',options:{}};
 const result=vm.runInNewContext(script,scope);return {calls,result};
}
let value=run();assert.deepEqual(value.calls,['history','deselect','profile',['resize',1280,896],'save']);assert.equal(JSON.stringify(value.result.previewBounds),'[0,0,2000,1400]');
value=run({retired:true});assert.deepEqual(value.calls,['history']);assert.equal(value.result.previewBounds,undefined);
value=run({wrongSize:true});assert.deepEqual(value.calls,['history']);assert.equal(value.result.previewBounds,undefined);
value=run({history:false});assert.deepEqual(value.calls,[]);assert.equal(value.result.previewBounds,undefined);
value=run({bounds:[0,0,2000,1400]});assert.deepEqual(value.calls,[]);assert.equal(value.result.previewBounds,undefined);
console.log('PASS: 5 production preview-branch cases (success, retired history, geometry failure, no history, full-frame reuse); no Photoshop calls');
