'use strict';
// Execute the actual picker sync/mode handler and provider save code. No GUI.
const vm=require('vm'),fs=require('fs'),assert=require('assert');
const src=fs.readFileSync('design/ios27/channel-picker.js','utf8');
const provider=fs.readFileSync('web/flowith-channel.js','utf8');
let checks=0;const check=(ok,label)=>{assert(ok,label);checks++;console.log('PASS '+label);};
function button(){return {attributes:{},setAttribute(k,v){this.attributes[k]=v;},after(other){nodes[other.id]=other;}};}
const nodes={'channel-free-mode':button(),'.channel-free-notice':{hidden:true,textContent:''}};
const trigger=button(),parts={'.channel-tag':{},'.model-logo':{dataset:{}},'.channel-model-name':{}};
trigger.querySelector=id=>parts[id];trigger.dataset={};trigger.getAttribute=k=>trigger.attributes[k];
let settings={flowithFreeMode:true,flowithAllowCredits:false},confirmed=false,channel='flowith',pending,fail=false,requests=[];
const select={value:'flowith:model',disabled:false};
const bridge={settings:()=>settings,request:async(command,data)=>{requests.push({command,data});if(pending)await pending;if(fail)throw Error('eligibility expired');return {...settings,flowithFreeMode:data.enabled};},acceptSettings:s=>settings=s,reportStatus:t=>bridge.lastStatus=t};
const context={window:{aiFillChannelBridge:bridge},document:{createElement:()=>button(),getElementById:()=>null},select,committed:select.value,trigger,
  menu:{hidden:true,querySelector:id=>nodes[id.replace(/^#/, '')]||nodes[id]},freeScope:'scope',capabilityScope:()=> 'scope',freeModels:new Set(),selectedOption:()=>({label:'Model',value:'flowith:model'}),
  source:()=>channel,label:o=>o.label,brandFor:()=> 'custom',names:{flowith:'Flowith'},titles:{flowith:'Flowith'},isConfirmedFree:()=>confirmed,modeChanging:false,close(){throw Error('mode must not open settings or close picker');},render(){}};
vm.createContext(context);
vm.runInContext(src.slice(src.indexOf('  function sync(){'),src.indexOf('  function schedule(){')),context);
vm.runInContext(src.slice(src.indexOf('  async function setFlowithMode('),src.indexOf("  menu.querySelector('#channel-model-close').onclick")),context);
(async()=>{
  context.sync();let paid=nodes['channel-paid-mode'],free=nodes['channel-free-mode'];
  check(!paid.hidden&&!paid.disabled&&paid.textContent==='使用积分模式','model without confirmed free entitlement has explicit actionable paid mode');
  check(settings.flowithFreeMode===true,'opening picker does not silently switch a free preference');
  let release;pending=new Promise(resolve=>release=resolve);
  const changing=paid.onclick();paid.onclick();
  check(requests.length===1&&!requests[0].data.enabled,'one paid click sends explicit mode choice, repeated click cannot race');
  check(paid.disabled&&free.disabled,'both mode controls stay disabled only while mode request is pending');
  release();await changing;pending=null;
  check(settings.flowithFreeMode===false&&settings.flowithAllowCredits===false,'paid mode works without mutating obsolete authorization field');
  check(paid.textContent==='积分模式'&&paid.disabled&&paid.attributes['aria-pressed']==='true','selected paid mode is clear and needs no settings checkbox');
  check(bridge.lastStatus.includes('官方估价'),'paid mode reports real estimate semantics');
  confirmed=true;context.sync();
  check(!free.hidden&&free.textContent==='免费 · 已关闭','eligible model keeps free switch when paid is selected');
  await free.onclick();
  check(settings.flowithFreeMode===true&&paid.hidden,'explicit free selection uses existing mode control');
  await free.onclick();fail=true;await free.onclick();
  check(settings.flowithFreeMode===false&&nodes['.channel-free-notice'].textContent==='eligibility expired','failed free enable preserves original mode and shows server error');
  fail=false;select.disabled=true;const before=requests.length;await context.setFlowithMode(true);
  check(requests.length===before,'busy picker does not submit mode changes');
  select.disabled=false;channel='cloud';context.sync();await context.setFlowithMode(false);
  check(paid.hidden&&requests.length===before,'non-Flowith model cannot change hidden Flowith mode');
  const fields={'generation-channel':{value:'flowith'},'flowith-aspect':{value:'auto'},'flowith-size':{value:'1k'},count:{dataset:{},value:'3'}};
  const cfg={generationChannel:'flowith',flowithModel:'model',flowithAspect:'auto',flowithSize:'1k',flowithCount:'3',apiCount:'1',flowithAllowCredits:false};
  const cx={window:{},$:id=>{assert(fields[id],'unexpected setting input '+id);return fields[id];},api:()=>({settings:()=>cfg}),document:{getElementById:id=>fields[id]},open(){},check(){},freeCapabilities(){},catalog:[],connectionState:{}};
  vm.createContext(cx);const object=provider.slice(provider.indexOf('  window.aiFillFlowith = '),provider.lastIndexOf('})();'));
  vm.runInContext(object,cx);const saved=cx.window.aiFillFlowith.save({...cfg});
  check(saved.flowithCount==='3'&&saved.flowithAllowCredits===false,'actual settings save needs no removed checkbox and preserves count/legacy data');
  check(!cx.window.aiFillFlowith.dirty(cfg),'removed fee checkbox cannot create a phantom dirty form');
  check(!provider.includes('flowith-paid')&&!provider.includes('允许消耗积分'),'live provider form contains no redundant permission gate');
  const generation=fs.readFileSync('host/CreationGeneration.cs','utf8'),host=fs.readFileSync('host/Program.cs','utf8');
  check(generation.includes('PreflightIndependentBatch(batchPrompts')&&!generation.includes('EnforceCostProtection(costPreview,Json.Bool(snapshot,"flowithAllowCredits"))'),'production generation uses tested batch billing helper');
  check(host.includes('VerifyIndependentUnlimited(freeModel,GenerationBatch.Count(freeQuantity),freeIdentity)'),'mode enable validates independent requests while preserving total quantity');
  console.log('TOTAL '+checks+' production-handler assertions; offline, no Photoshop or paid calls.');
})().catch(e=>{console.error(e);process.exitCode=1;});
