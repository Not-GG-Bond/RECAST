'use strict';
const fs=require('fs'),vm=require('vm'),assert=require('assert');
const script=fs.readFileSync(process.argv[2],'utf8');let checks=0;
function check(ok,name){assert(ok,name);console.log('PASS: '+name);checks++;}
function run(change=()=>{}){
  const state={doc:{id:80,name:'AI Fill boundary TEST A',width:{as:()=>256},height:{as:()=>256}},layer:4,current:105,before:90,calls:[]};
  change(state);const app={documents:state.closed?[]:[state.doc]};
  Object.defineProperty(app,'activeDocument',{get(){throw Error('Global activeDocument accessed');},set(){throw Error('Target activation attempted');}});
  for(const k of ['activeLayer','activeHistoryState','historyStates'])Object.defineProperty(state.doc,k,{get(){throw Error('Nonactive DOM accessed: '+k);}});
  function ActionReference(){this.parts=[];}
  ActionReference.prototype.putIdentifier=function(t,id){this.parts.push({t,id});};
  ActionReference.prototype.putEnumerated=function(t,ord,value){this.parts.push({t,ord,value});};
  const executeActionGet=r=>{
    state.calls.push(r.parts);assert(r.parts.some(x=>x.t==='Dcmn'&&x.id===80),'Every AM read must specify frozen A80');
    const q=r.parts[0];let value;
    if(q.t==='Lyr '){if(state.deleted)throw Error('Layer missing');value=state.layer;}
    else if(q.value==='Trgt')value=state.current;
    else {if(state.missingBefore)throw Error('History missing');value=state.before;assert.equal(q.id,90);}
    return {getInteger:()=>value};
  };
  const value=vm.runInNewContext('(function(){'+script+'})()',{app,ActionReference,executeActionGet,charIDToTypeID:x=>x,stringIDToTypeID:x=>x});
  return {value,state};
}
check(run().value,'unchanged nonactive A accepted without global active/selected layer or DOM history');
check(run(s=>{s.activeElsewhere=true;}).value,'user selection elsewhere does not invalidate frozen target');
check(!run(s=>{s.current=106;}).value,'A edit after capture rejected');
check(!run(s=>{s.current=90;}).value,'A undo to before rejected');
check(!run(s=>{s.closed=true;}).value,'A closed rejected');
check(!run(s=>{s.deleted=true;}).value,'frozen layer deleted rejected');
check(!run(s=>{s.layer=5;}).value,'unexpected layer descriptor rejected');
check(!run(s=>{s.missingBefore=true;}).value,'original before history removed rejected');
check(!run(s=>{s.before=89;}).value,'wrong history descriptor rejected');
check(!run(s=>{s.doc.name='Different';}).value,'renamed target rejected');
check(!run(s=>{s.doc.width.as=()=>257;}).value,'canvas changed rejected');
check(!run(s=>{s.doc.id=81;}).value,'other document with same name rejected');
check(run().state.calls.length===3,'only three scoped AM reads, no recapture or write');
console.log('Checks: '+checks+'; script boundary fixture only; actual PS API capability separately recorded.');
