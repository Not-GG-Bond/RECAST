'use strict';
const fs=require('fs'),vm=require('vm'),assert=require('assert');
const controls=fs.readFileSync('web/select-controls.js','utf8');
const picker=fs.readFileSync('design/ios27/channel-picker.js','utf8');
const getFunction=(text,name)=>text.slice(text.indexOf(`function ${name}(`),text.indexOf('\n  }',text.indexOf(`function ${name}(`))+4);
const context={window:{}};vm.createContext(context);
vm.runInContext(getFunction(controls,'modelBrand')+';this.modelBrand=modelBrand;',context);
context.window.aiFillSelects={modelBrand:context.modelBrand};
vm.runInContext(getFunction(picker,'brandFor')+';this.brandFor=brandFor;',context);
for(const [name,value] of [
  ['actual select brand maps verified Banana 3 ID',context.modelBrand({value:'gemini-nano-banana-3'})==='gemini'],
  ['actual grouped picker reuses Banana 3 brand',context.brandFor({value:'gemini-nano-banana-3'},'cloud')==='gemini'],
  ['other API icon remains OpenAI',context.brandFor({value:'gpt-image-2.5-sunburst'},'cloud')==='openai'],
  ['local Dreamina icon preserved',context.brandFor({value:'local:dreamina:fixture'},'dreamina')==='jimeng'],
  ['local LibTV icon preserved',context.brandFor({value:'local:libtv:fixture'},'libtv')==='libtv']
]){assert(value,name);console.log('PASS: '+name);}
