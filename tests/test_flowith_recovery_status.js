const fs = require('fs');
const vm = require('vm');
const assert = require('assert');
const path = require('path');
const source = fs.readFileSync(path.join(__dirname, '../web/flowith-channel.js'), 'utf8');
const start = source.indexOf("$('flowith-jobs-refresh').onclick = ");
const end = source.indexOf('\n  window.aiFillFlowith', start);
assert(start > 0 && end > start);
function element(tag) {
  return { tag, textContent: '', childNodes: [], disabled: false,
    replaceChildren() { this.childNodes = []; },
    append(value) { this.childNodes.push(value); } };
}
const list = element('list'), refresh = element('refresh');
let requests = [], notices = [], recoverReply, jobs = [
  {requestId:'paused-original',created:'2026-12-11T10:00:00Z',state:'recovery-paused',found:1,count:1},
  {requestId:'delivered-original',created:'2026-12-11T09:00:00Z',state:'delivered',found:1,count:1}
];
const context = vm.createContext({document:{createElement:element}, $: id => id === 'flowith-jobs' ? list : refresh,
  inform: text => notices.push(text), api: () => ({request:async (command,data) => {
    requests.push({command,data});
    if(command === 'flowith-jobs') return jobs;
    if(command === 'flowith-recover') { if(recoverReply)return recoverReply; throw new Error('Local recovery stopped'); }
    throw new Error('Unexpected command '+command);
  }})});
vm.runInContext(source.slice(start,end),context);
(async () => {
  await refresh.onclick();
  assert.strictEqual(list.childNodes.length,1,'Delivered records stay excluded');
  const row = list.childNodes[0];
  assert(row.textContent.includes('本地恢复已暂停，远端任务可能仍在进行'),'Paused recovery is clearly distinguished from remote cancellation');
  assert(!row.textContent.includes('已取消'),'UI never claims the server stopped');
  const button = row.childNodes[0];
  await button.onclick();
  assert.strictEqual(button.disabled,false,'Failed recovery releases the real retry button');
  assert.strictEqual(requests[1].command,'flowith-recover');
  assert.strictEqual(requests[1].data.requestId,'paused-original','Retry uses the same request id');
  assert(requests.every(r=>r.command==='flowith-jobs'||r.command==='flowith-recover'),'UI never invokes generation while recovering');
  assert.strictEqual(notices[0],'Local recovery stopped');
  jobs=[{requestId:'mixed-original',created:'2026-12-11T10:00:00Z',state:'partial-failed',found:3,count:3}];
  await refresh.onclick();
  const partialRow=list.childNodes[0],partialButton=partialRow.childNodes[0];
  assert(partialRow.textContent.includes('部分方案失败，成功图片可恢复'));
  recoverReply={message:'成功图片已保存；失败方案已记录，未重新生成',state:'partial-failed'};
  await partialButton.onclick();
  assert.strictEqual(partialRow.textContent,recoverReply.message);
  assert(partialRow.childNodes.includes(partialButton),'Retry remains accessible after partial recovery');
  assert.strictEqual(partialButton.disabled,false);
  assert(!partialRow.textContent.includes('已载入'),'Saving partial results cannot pretend PS placement succeeded');
  assert.strictEqual(requests[requests.length-1].data.requestId,'mixed-original');
  jobs=[{...jobs[0],state:'partial-pending'}];await refresh.onclick();
  assert(list.childNodes[0].textContent.includes('部分方案已取回，其余可继续恢复'));
  assert(requests.every(r=>r.command==='flowith-jobs'||r.command==='flowith-recover'));
  console.log('PASS 16 Flowith task-list recovery status and retry checks; production handler in offline DOM');
})().catch(error=>{console.error(error);process.exitCode=1;});
