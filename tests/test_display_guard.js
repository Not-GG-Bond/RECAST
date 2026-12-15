'use strict';
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const source=name=>fs.readFileSync(`${__dirname}/../host/${name}.cs`,'utf8');
const code=(name,start,end)=>source(name).split(start)[1].split(end)[0];
const validation=code('BatchLayer','const string PreviewValidation=@"','";');
const cleanup=code('ReturnPixels','if(!app.documents.length||app.activeDocument.id!==req.doc)', '"));');
const check=vm.compileFunction(validation+'\nvalidatePreview(); return previewLayer;', ['doc','preview','oldLayer','ActionReference','charIDToTypeID','stringIDToTypeID','executeActionGet','LayerKind']);
const retire=vm.compileFunction('if(!app.documents.length||app.activeDocument.id!==req.doc)'+cleanup,['app','req','ActionReference','charIDToTypeID','stringIDToTypeID','executeActionGet','LayerKind']);
const label='RECAST · '+'7'.repeat(32);
const doc={id:8,name:'B',activeLayer:{id:2},artLayers:[]};
const proof={doc:8,layer:9,marker:label,history:71,name:'B',written:true};
let removed=0,history=71;
const layer={id:9,name:label,kind:1,bounds:[0,0,0,0].map(value=>({as:()=>value})),remove(){removed++}};
doc.artLayers.push(layer);
const args=[function Ref(){this.putEnumerated=()=>{};},s=>s,s=>s,()=>({getInteger:()=>history}),{NORMAL:1}];
const validate=()=>check(doc,proof,doc.activeLayer,...args);
const discard=()=>retire({documents:[doc],activeDocument:doc},proof,...args);
assert.equal(validate(),layer);assert.equal(removed,0);
for(const [obj,key,value] of [[layer,'name','user'],[layer,'kind',2],[layer,'allLocked',true],[doc,'activeLayer',layer]]){
  const original=obj[key];obj[key]=value;assert.throws(validate);assert.equal(discard(),'changed');obj[key]=original;
}
history++;assert.throws(validate);assert.equal(discard(),'changed');proof.written=false;assert.equal(validate(),null);
history--;layer.bounds[2].as=()=>2;layer.bounds[3].as=()=>3;assert.equal(discard(),'changed');assert.equal(removed,0);
layer.bounds[2].as=()=>0;assert.equal(discard(),'removed');assert.equal(removed,1);
doc.artLayers=[];assert.equal(discard(),'absent');assert.equal(validate(),null);assert.equal(removed,1);
console.log('PASS actual JSX guards, user edits, changed history, missing/empty slots and syntax');
