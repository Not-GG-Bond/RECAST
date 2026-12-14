'use strict';
// Actual shortcut handlers, local bridge stub only. No WebView, PS or network.
const fs=require('fs'),vm=require('vm'),assert=require('assert'),path=require('path');
const assetRoot=path.resolve(process.argv[2]||'.'),packetFile=process.argv[3];
const app=fs.readFileSync(path.join(assetRoot,'web/app.js'),'utf8');
const start=app.indexOf('  async function smartOutpaint() {');
const end=app.indexOf('  // The host freezes input',start);
assert(start>=0&&end>start,'real smart expansion handler must be present');
const layout=fs.readFileSync(path.join(assetRoot,'web/taskbar-layout.js'),'utf8');
const resting=fs.readFileSync(path.join(assetRoot,'web/taskbar-resting.js'),'utf8');
const expanded=layout.match(/outpaint\.onclick = \(\) => \{[^\n]+\};/)[0];
assert(resting.includes("['generate',actions]"),'the capsule reuses the main generation button');
let checks=0;const packets=[];
function check(ok,label){assert(ok,label);checks++;console.log('PASS: '+label);}
function fixture(channel,count,explicit){
  const nodes={count:{value:String(count),dataset:{countExplicit:String(explicit)}},
    prompt:{value:'保留普通草稿'},workflow:{value:'stainless'},mode:{value:'auto'},
    generate:{},cancel:{},indicator:{classList:{toggle(){}}},model:{},resolution:{}};
  const settings={generationChannel:channel,baseUrl:'https://example.invalid',imageModel:'virtual-api',
    designflowModel:'virtual-des',flowithModel:'virtual-flow',flowithFreeMode:true};
  const references=[{name:'ref',dataUrl:'local-fixture',role:'identity',note:'keep',mentionId:7,source:'upload'}];
  let release;const pending=new Promise(resolve=>{release=resolve;});const sent=[];
  const context={window:{aiFillLayout:{closeOptions(){},closeSkills(){}}},outpaint:{},chat:{disabled:false},
    closeOptions(){},syncJob(){context.busy=context.smartOutpaintInFlight;},generationError(e){context.lastStatus=e.message;},$:id=>nodes[id],settings,references,opening:false,settingsLoaded:true,composing:false,busy:false,switching:false,importing:false,initializing:false,
    smartOutpaintInFlight:false,hostTaskBusy:false,hostPendingCount:0,smartOutpaintPrompt:'智能扩图：测试私有提示',
    isDesignFlow:()=>channel==='designflow',isFlowith:()=>channel==='flowith',mentions:{close(){}},referenceBusy(){},
    status(text){context.lastStatus=text;},request:async(command,data)=>{sent.push({command,data});await pending;}};
  vm.createContext(context);vm.runInContext(app.slice(start,end)+'\n'+expanded,context);
  return {context,nodes,sent,release,references,settings,snapshot:()=>JSON.stringify({
    draft:{count:nodes.count.value,countData:nodes.count.dataset,prompt:nodes.prompt.value,workflow:nodes.workflow.value,mode:nodes.mode.value},settings,references})};
}
(async()=>{
  for(const channel of ['api','flowith','designflow'])for(const explicit of [false,true])for(const count of [1,2,3,4]){
    const f=fixture(channel,count,explicit),before=f.snapshot();
    f.context.outpaint.onclick();f.context.window.aiFillSmartOutpaint.run();
    check(f.sent.length===1,`${channel}/${count}/${explicit}: repeated submissions share one in-flight guard`);
    const packet=JSON.parse(JSON.stringify(f.sent[0]));
    check(packet.command==='generate'&&packet.data.count===2&&packet.data.countExplicit===true,
      `${channel}/${count}/${explicit}: dedicated shortcut sends an explicit two-image batch`);
    check(packet.data.smartOutpaint===true&&packet.data.mode==='expand'&&packet.data.promptMode==='direct'&&!('workflow' in packet.data),
      `${channel}/${count}/${explicit}: shortcut cannot inherit the ordinary stainless workflow`);
    check(packet.data.references[0].mentionId===7&&packet.data.prompt.startsWith('智能扩图：'),
      `${channel}/${count}/${explicit}: private instruction and original reference numbering survive`);
    packets.push({caseName:`${channel}/${count}/${explicit}`,data:packet.data});
    f.release();await new Promise(resolve=>setImmediate(resolve));
    check(!f.context.window.aiFillSmartOutpaint.blocked()&&f.snapshot()===before,
      `${channel}/${count}/${explicit}: completion preserves ordinary count, skill, draft and channel settings`);
  }
  const f=fixture('api',2,true),before=f.snapshot();
  f.context.request=async()=>{throw Error('simulated submit rejection');};
  await f.context.window.aiFillSmartOutpaint.run();
  check(f.context.lastStatus==='simulated submit rejection'&&!f.context.window.aiFillSmartOutpaint.blocked()&&f.snapshot()===before,
    'rejection unlocks only the shortcut and preserves the ordinary draft');
  if(packetFile)fs.writeFileSync(packetFile,JSON.stringify(packets,null,2));
  console.log(`${checks} PASS; actual JavaScript handlers with a local bridge stub, not Photoshop acceptance.`);
})().catch(error=>{console.error(error);process.exitCode=1;});
