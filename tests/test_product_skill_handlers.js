'use strict';
// Execute production handlers without a WebView, window handle, PS or network.
const vm=require('vm'),fs=require('fs'),assert=require('assert');
const layout=fs.readFileSync('web/taskbar-layout.js','utf8'),app=fs.readFileSync('web/app.js','utf8');
let checks=0;function check(ok,label){assert(ok,label);console.log('PASS: '+label);checks++;}
function button(){return {disabled:false,attributes:{},setAttribute(k,v){this.attributes[k]=v;},focus(){doc.activeElement=this;},scrollIntoView(){this.scrolled=true;}};}
const doc={activeElement:null,events:[],dispatchEvent(e){this.events.push(e.type);}};
const opener=button();let anchor={left:20,top:125,bottom:150};opener.getBoundingClientRect=()=>anchor;
const choices=[button(),button(),button()];let keyHandler;
const skills={hidden:true,style:{},offsetWidth:320,offsetHeight:250,querySelector:()=>choices[1],addEventListener(type,cb){keyHandler=cb;}};
const ctx={document:doc,window:{aiFillSelects:{close(){}},aiFillChannelPicker:{close(){}}},innerHeight:530,innerWidth:600,skills,chooseSkill:choices[0],productChoices:[['remove-product',choices[1]],['product-lighting',choices[2]]],$:()=>opener,queuePopupSurfaces(){},closeOptions(){},requestAnimationFrame:()=>1,cancelAnimationFrame(){},CustomEvent:function(type){this.type=type;}};
vm.createContext(ctx);vm.runInContext(layout.slice(layout.indexOf('  let skillsFrame=0;'),layout.indexOf('  const shells =')),ctx);
opener.onclick();check(!skills.hidden&&opener.attributes['aria-expanded']==='true','real skill opener opens existing panel');
check(doc.events.includes('taskbar-options-change'),'skill opening requests shared temporary popup space');
check(doc.activeElement===choices[1],'current skill receives keyboard focus');
check(parseFloat(skills.style.top)>=8&&parseFloat(skills.style.top)+skills.offsetHeight<=522,'panel uses expanded viewport instead of compact composer height');
anchor={left:590,top:500,bottom:524};vm.runInContext('positionSkills()',ctx);
check(skills.style.left==='272px'&&parseFloat(skills.style.top)<anchor.top,'right/bottom edge clamps and opens above anchor');
let prevented=false;keyHandler({key:'End',preventDefault(){prevented=true;},stopPropagation(){}});
check(prevented&&doc.activeElement===choices[2]&&choices[2].scrolled,'End reveals final skill');
keyHandler({key:'Escape',preventDefault(){},stopPropagation(){}});
check(skills.hidden&&doc.activeElement===opener&&opener.attributes['aria-expanded']==='false','Escape closes and restores trigger focus');
check(doc.events.length===2,'close releases shared popup space exactly once');
vm.runInContext('closeSkills()',ctx);check(doc.events.length===2,'repeated close has no extra native request');
const ordinary={value:'4',dataset:{countExplicit:'true'},dispatchEvent(){throw Error('must not persist channel count');}};
const nodes={generate:{dataset:{}},count:ordinary,workflow:{value:'remove-product'},prompt:{value:'保留手指'},mode:{value:'expand'}};
const sent=[],config={generationChannel:'flowith',flowithModel:'original-model',flowithFreeMode:true,baseUrl:'http://example.invalid',imageModel:'original-api'};
const cx={window:{aiFillLayout:{active:()=>true,closeOptions(){},closeSkills(){}},aiFillProductSkills:null},$:id=>nodes[id],settings:config,opening:false,initializing:false,settingsLoaded:true,composing:false,submission:0,generating:false,syncJob(){},busy:false,switching:false,importing:false,moveRepairPreparing:false,moveRepairSession:'',references:[],mentions:{close(){}},referenceBusy(){},isDesignFlow:()=>false,isFlowith:()=>true,openSettings(){throw Error('unexpected settings');},status(){},request:async(command,data)=>{sent.push({command,data});}};
vm.createContext(cx);vm.runInContext(fs.readFileSync('web/reference-prompt.js','utf8'),cx);vm.runInContext(fs.readFileSync('web/product-skills.js','utf8'),cx);
vm.runInContext('const button={};const option={value:"3"};const sync=()=>{};'+layout.slice(layout.indexOf('    button.onclick = () => {'),layout.indexOf('    return button;'))+'globalThis.changeSkillCount=button.onclick;',cx);
cx.changeSkillCount();check(ordinary.value==='4'&&ordinary.dataset.countExplicit==='true','actual quantity handler leaves ordinary count and explicit flag intact');
const before=JSON.stringify(config);
vm.runInContext(app.slice(app.indexOf("  async function generate(chatRequestId = '')"),app.indexOf('  // A task-local shortcut:')),cx);
(async()=>{await cx.generate();check(sent.length===1&&sent[0].command==='generate','real submit handler emits one batch request');
check(sent[0].data.workflow==='remove-product'&&sent[0].data.count===3&&sent[0].data.countExplicit===true&&sent[0].data.mode==='material','selected skill count and scope reach host request');
check(JSON.stringify(config)===before&&ordinary.value==='4'&&!ordinary.dataset.requestedCount,'submit preserves channel/model/free settings and ordinary count');
nodes.workflow.value='';await cx.generate();check(sent[1].data.count===4&&!sent[1].data.workflow,'removing skill restores ordinary generation count');
console.log('Checks: '+checks+'; production handler logic only, no native geometry or image quality acceptance.');})().catch(error=>{console.error(error);process.exitCode=1;});
