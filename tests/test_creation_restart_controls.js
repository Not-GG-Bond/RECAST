const fs=require('fs'),vm=require('vm'),assert=require('assert');
const source=fs.readFileSync('web/chat.js','utf8');
const start=source.indexOf('  function creationRecoveryAction('),end=source.indexOf('  function renderCreation(',start);
const context={};vm.createContext(context);vm.runInContext(source.slice(start,end),context);
let n=0;
for(const [phase,captureFile,command] of [
 ['generation-unknown','snapshot','creation-recover'],
 ['failed-discussion','snapshot','creation-retry-discussion'],
 ['failed-planning','snapshot','creation-retry-planning'],
 ['failed-planning',null,'creation-restore-request'],
 ['failed-discussion',null,'creation-restore-request'],
 ['failed-before-submit',null,'creation-restore-request'],
 ['failed-generation',null,'creation-restore-request'],
 ['complete','snapshot',null],['generation-submitted','snapshot',null]]){
 const action=context.creationRecoveryAction({phase,captureFile});assert.strictEqual(action?.command??null,command);console.log(`PASS ${++n} ${phase} routes to ${command}`);
 if(action)assert(!['creation-generate','chat-send'].includes(action.command));
}
assert(source.includes('button.onclick=()=>creationCommand(action.command,{requestId:turn.id})'));console.log(`PASS ${++n} visible recovery buttons use original request id and safe action`);
const host=fs.readFileSync('host/CodexChatWindow.cs','utf8');
for(const action of ['creation-retry-planning','creation-restore-request']){
 assert(host.includes(`case "${action}":`));console.log(`PASS ${++n} actual host message dispatcher accepts ${action}`);
}
async function testDraft(){
 const input={value:'',dispatchEvent:()=>{}},rules={value:''};let resolve;
 const c={view:{busy:false,conversationId:'conversation'},creationState:{sceneId:'scene',selectedVersion:'v2'},creationActionPending:false,sending:false,conversationPending:false,files:[],savedDraftFiles:[],rulesDirty:false,$:id=>id==='input'?input:rules,notice:()=>{},controls:()=>{},attachments:()=>{},renderCreation:s=>{c.creationState=s;},Event:function(){},request:()=>new Promise(r=>resolve=r)};
 vm.createContext(c);vm.runInContext(source.slice(source.indexOf('  async function creationCommand('),source.indexOf("  $('creation-next').onclick")),c);
 let pending=c.creationCommand('creation-restore-request',{requestId:'original'});resolve({sceneId:'scene',draft:'original request'});await pending;
 assert.strictEqual(input.value,'original request');console.log(`PASS ${++n} actual command displays restored request in the input`);
 input.value='';pending=c.creationCommand('creation-restore-request',{requestId:'original'});input.value='newly typed';resolve({sceneId:'scene',draft:'original request'});await pending;
 assert.strictEqual(input.value,'newly typed');console.log(`PASS ${++n} late draft response preserves newer typing`);
 input.value='';pending=c.creationCommand('creation-restore-request',{requestId:'original'});c.view.conversationId='other';resolve({sceneId:'scene',draft:'original request'});await pending;
 assert.strictEqual(input.value,'');console.log(`PASS ${++n} restored draft never leaks into a different conversation`);
}
testDraft().catch(e=>{console.error(e);process.exitCode=1;});
