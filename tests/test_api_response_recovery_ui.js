'use strict';
// Actual provider UI handlers with a minimal DOM/bridge; no WebView or Photoshop.
const fs=require('fs'),vm=require('vm'),assert=require('assert');
let checks=0;const check=(ok,label)=>{assert(ok,label);console.log('PASS '+(++checks)+' '+label);};
const nodes={};
class Element {
  constructor(tag){this.tagName=tag;this.children=[];this.disabled=false;this._text='';}
  set textContent(value){this._text=String(value);this.children=[];}
  get textContent(){return this._text+this.children.map(c=>c.textContent).join('');}
  get childNodes(){return this.children;}
  append(child){this.children=this.children.filter(c=>c!==child);this.children.push(child);}
  replaceChildren(){this._text='';this.children=[];}
  set innerHTML(html){for(const match of html.matchAll(/id="([^"]+)"/g))nodes[match[1]]=new Element('div');}
}
const card=new Element('section');nodes.baseUrl={closest:()=>card};
let response,error,pending,calls=[];
const request=async(command,data)=>{calls.push({command,data});if(pending)await pending;if(error)throw Error(error);return response;};
const context={document:{createElement:tag=>new Element(tag)},$:id=>{assert(nodes[id],'unexpected node '+id);return nodes[id];},api:()=>({request})};
vm.createContext(context);
const source=fs.readFileSync('web/flowith-channel.js','utf8');
vm.runInContext(source.slice(source.indexOf('  const apiCard = '),source.indexOf('  let bridge,')),context);
const refresh=()=>nodes['api-responses-refresh'].onclick(),list=()=>nodes['api-responses-list'];
const job={requestId:'original-batch-id',created:'2026-12-12T01:00:00Z',count:2,received:1,saved:0,recoverable:1};
const row=()=>list().children.find(e=>e.children.some(c=>c.tagName==='button'));
const button=()=>row().children[0];
(async()=>{
  response={warnings:['damaged record retained'],batches:[job,{...job,requestId:'completed',saved:2}]};await refresh();
  check(calls[0].command==='api-responses'&&list().children.length===2,'actual list handler displays warnings and only unfinished original batches');
  check(row().textContent.includes('已返回 1/2')&&!button().disabled,'returned subset is visible and can be composed without claiming full batch completion');
  const firstRow=row(),firstButton=button();let release;pending=new Promise(resolve=>release=resolve);
  const waiting=firstButton.onclick();
  check(firstButton.disabled&&calls.at(-1).data.requestId===job.requestId,'actual recovery handler freezes its original batch ID and disables while waiting');
  error='injected compose failure';release();await waiting;pending=null;
  check(firstRow.textContent.includes('恢复未完成：injected compose failure')&&!firstButton.disabled,'failure stays on its API row and permits explicit retry');
  error=null;response={message:'原请求已保存 1/2 张；未返回方案仍未完成；未重新生图。',saved:1,count:2,recoverable:0};await firstButton.onclick();
  check(firstButton.disabled&&firstRow.textContent.includes('1/2')&&firstRow.textContent.includes('未完成'),'saving all received local images disables recovery without declaring unreturned siblings complete');
  check(calls.slice(1).every(c=>c.command==='api-response-recover'&&c.data.requestId===job.requestId),'list/retry never submits a model or changes the original request');
  response={warnings:[],batches:[{...job,received:2}]};await refresh();const partialRow=row(),partialButton=button();
  response={message:'原请求已保存 1/2 张；方案1合成失败',saved:1,count:2,recoverable:1};await partialButton.onclick();
  check(!partialButton.disabled&&partialRow.textContent.includes('方案1合成失败'),'one failed local slot remains explicitly recoverable after its sibling saves');
  response={warnings:[],batches:[{...job,received:1,saved:1,recoverable:0}]};await refresh();
  check(button().disabled&&button().textContent==='已返回图片均已保存','returned-and-saved subset is labelled accurately while missing remote response remains unresolved');
  error='journal unavailable';await refresh();check(list().textContent==='读取失败：journal unavailable','list failure is visible without opening another provider status');
  error=null;response={warnings:[],batches:[]};await refresh();check(list().textContent==='暂无待恢复的本地结果。','empty local queue can be refreshed after a read failure');
  console.log('RESULT '+checks+' PASS / 0 FAIL; production handlers only, no GUI/PS/provider');
})().catch(e=>{console.error(e);process.exitCode=1;});
