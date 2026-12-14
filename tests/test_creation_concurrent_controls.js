'use strict';
// Exact production functions; fake DOM/bridge, no browser, PS or provider.
const fs=require('fs'),vm=require('vm'),assert=require('assert');
const source=fs.readFileSync(process.argv[2]||require('path').join(__dirname,'../web/chat.js'),'utf8');
function section(a,b){const start=source.indexOf(a),end=source.indexOf(b,start);assert(start>=0&&end>start);return source.slice(start,end);}
let passed=0;function check(value,text){assert(value,text);console.log('PASS: '+text);passed++;}
async function main(){
  const elements={input:{value:'next draft'},'creation-rules':{value:'project rules'},'creation-generate':{}};
  const select={dataset:{creationAction:'select'}},fill={dataset:{creationAction:'fill'}};
  const c={view:{busy:true,conversationId:'chat-a'},sending:false,creationActionPending:false,conversationPending:false,
    creationState:{sceneId:'scene-a',selectedVersion:'version-b',canFill:true},files:[{name:'ref'}],savedDraftFiles:[],rulesDirty:false,
    document:{querySelectorAll:s=>s==='#creation-results button'?[select,fill]:[elements['creation-generate']]},
    $:id=>elements[id]||null,disabled:(e,v)=>{if(e)e.disabled=!!v;},notice:()=>{},attachments:()=>{}};
  let calls=[],resolve,rendered,sendCalls=[];
  c.request=(command,data)=>{calls.push({command,data});return new Promise(r=>resolve=r);};
  c.renderCreation=state=>{rendered=state;c.creationState=state;};
  c.sendMessage=async(...args)=>{sendCalls.push({args,text:elements.input.value});};
  vm.createContext(c);
  vm.runInContext(section('  function creationControls(){','  function renderCreation(')+section('  async function creationCommand(','  $(\'creation-next\').onclick')+section("  $('creation-generate').onclick=async()=>{","  $('creation-rules-toggle').onclick"),c);
  c.controls=()=>c.creationControls();c.creationControls();
  check(!select.disabled&&!fill.disabled,'Network generation leaves existing select and fill buttons enabled');
  check(elements['creation-generate'].disabled,'Another generation remains disabled during an active request');
  c.creationState.canFill=false;c.creationControls();check(!select.disabled&&fill.disabled,'Actual PS lock disables fill while preview selection remains available');
  c.creationState.canFill=true;c.creationControls();check(!fill.disabled,'Fill automatically re-enables when the actual PS lock releases');
  let pending=c.creationCommand('creation-fill',{versionId:'version-b'});
  check(calls.length===1&&calls[0].command==='creation-fill','Actual fill command dispatches while network generation is busy');
  check(calls[0].data.sceneId==='scene-a'&&calls[0].data.versionId==='version-b'&&calls[0].data.conversationId==='chat-a','Fill carries original scene, conversation and version identity');
  check(calls[0].data.draft==='next draft'&&calls[0].data.draftVersionId==='version-b','Fill preserves the version-specific draft');
  check(select.disabled&&fill.disabled,'A pending result action prevents duplicate clicks');
  resolve({...c.creationState});await pending;check(!c.creationActionPending&&!fill.disabled,'Completed fill releases local action state during ongoing generation');
  pending=c.creationCommand('creation-select-version',{versionId:'version-a'});
  check(calls.length===2,'Actual version-selection command dispatches while generation is busy');
  resolve({...c.creationState,selectedVersion:'version-a',draft:'saved a draft',draftImages:[]});await pending;
  check(elements.input.value==='saved a draft'&&rendered.selectedVersion==='version-a','Selection restores the chosen version draft');
  c.creationState.canFill=false;await c.creationCommand('creation-fill',{versionId:'version-a'});check(calls.length===2,'Actual locked fill does not dispatch');
  c.creationState.canFill=true;c.sending=true;c.creationControls();check(select.disabled&&fill.disabled,'Initial unacknowledged send remains protected');c.sending=false;
  c.view.busy=false;c.creationState.versions=[{id:'version-a',unavailable:true}];c.creationState.generationBasis='version';fill.dataset.unavailable='true';c.creationControls();
  check(!select.disabled&&fill.disabled&&elements['creation-generate'].disabled,'Unavailable result retains preview selection but blocks fill and reuse as generation base');
  await c.creationCommand('creation-fill',{versionId:'version-a'});check(calls.length===2,'Unavailable fill never dispatches through actual command handler');
  c.creationState.versions[0].unavailable=false;fill.dataset.unavailable='false';c.creationControls();check(!fill.disabled&&!elements['creation-generate'].disabled,'Restored result clears fill and generation restrictions');
  c.view.busy=false;elements.input.value='';await elements['creation-generate'].onclick();
  check(sendCalls.length===1&&sendCalls[0].args[0]===true&&sendCalls[0].text==='生成','Empty generate button uses acknowledged send lifecycle instead of a long action lock');
  console.log('RESULT: '+passed+' PASS / 0 FAIL');
}
main().catch(e=>{console.error(e);process.exitCode=1;});
