'use strict';
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const subscribe=require('../uxp/context-events');
const source=fs.readFileSync(path.join(__dirname,'../host/ContextTools.cs'),'utf8');
const code=source.slice(source.indexOf('function num(min,max,integer)'),source.indexOf('function solid()'));
const write=Function('v','now','UnitValue','min','max',code+'\nreturn typeMeasure(min,max);');
const pt=(n,u)=>{assert.equal(u,'pt');return n;};
const size=(v,ppi)=>write(v,{ppi},pt,0.1,1296);
for(const [ppi,px,expected] of [[72,60,60],[96,60,45],[144,60,30],[300,60,14.4],[300,211.2,50.688],[300,5400,1296]]){
  assert.ok(Math.abs(size(px+'px',ppi)-expected)<1e-10);assert.equal(size('24',ppi),24);
}
assert.equal(write('125px',{ppi:300},pt,.01,5000),30);
for(const [v,ppi] of [['1px',0],['1px',undefined],['5401px',300],['0px',72],['2pxpx',300],['1e30',72],['-1px',144]])assert.throws(()=>size(v,ppi));
console.log('PASS host type size, explicit points, leading and bounds');
(async()=>{
  let send,listener,style;
  const doc={id:9,name:'type',activeLayers:[{id:7}]};
  const ps={app:{documents:[doc],activeDocument:doc,currentTool:{id:'moveTool'}},action:{addNotificationListener(_,f){listener=f;},removeNotificationListener(){},async batchPlay(){return [{layerID:7,textKey:{textStyleRange:[{textStyle:style}]}},{}];}}};
  const stop=subscribe(ps,async(_,data)=>{if(data.displayRequest)return {disabled:true};if(data.scene)send(data.scene);});
  try{
    for(const [ppi,unit,size,leading,expected,expectedLeading] of [[300,'pointsUnit',24,30,24,30],[300,'pixelsUnit',100,125,24,30],[144,'pixelsUnit',48,60,24,30],[72,'pointsUnit',60,null,60,'自动'],[undefined,'pointsUnit',24,30,24,30],[undefined,'pixelsUnit',24,30,null,'自动']]){
      doc.resolution=ppi;style={size:{_unit:unit,_value:size},autoLeading:leading===null,leading:{_unit:unit,_value:leading}};
      let timeout;const next=new Promise((resolve,reject)=>{send=resolve;timeout=setTimeout(()=>reject(Error('no snapshot')),1500);});
      listener('imageSize');const s=await next;clearTimeout(timeout);
      assert.equal(s.ppi,ppi);assert.equal(s.size,expected);assert.equal(s.leading,expectedLeading);
    }
    console.log('PASS UXP document resolution, image size changes, unit normalization and fallback');
  }finally{stop();}
})().catch(e=>{console.error(e);process.exitCode=1;});
