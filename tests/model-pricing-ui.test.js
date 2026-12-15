'use strict';
const fs=require('fs'),vm=require('vm'),assert=require('assert'),path=require('path');
const root=path.resolve(__dirname,'..');
const context={window:{},document:{getElementById:()=>null}};
vm.createContext(context);
vm.runInContext(fs.readFileSync(path.join(root,'design/ios27/channel-picker.js'),'utf8'),context);
const pricing=context.window.aiFillPricing;
const catalogue=JSON.parse(fs.readFileSync(path.join(root,'test-results/flowith-live-0142/catalog.json'),'utf8'));
let checks=0;
function check(value,message){assert(value,message);checks++;console.log('PASS '+message);}
check(pricing.builtinPrice('gemini-nano-banana-3','https://api.juaihub.cn/v1',2)==='¥0.12/次 · 本次约 ¥0.24','built-in API price in quantity popover');
check(!pricing.builtinPrice('gemini-nano-banana-3','https://example.invalid/v1',2),'custom API never inherits built-in prices');
for(const model of catalogue){
  const info=pricing.fromModel(model,'flowith',{resolution:'4k'});
  check(info.confidence==='reference'&&info.credits===model.estimatedCredits,model.id+' reads actual normalized official price');
  check(pricing.display(info,2).includes('本次约'+model.estimatedCredits*2+'积分'),model.id+' scales task reference by count');
}
check(pricing.fromModel({creditCost:8},'libtv').state==='unknown','LibTV unknown cost is not reclassified as Flowith credits');
check(pricing.fromModel({price:{prompt:0,completion:45000}},'flowith').state==='unknown','raw API/token fields are not image credit prices');
check(pricing.fromModel({estimatedCredits:0},'flowith').state==='unknown','zero reference does not mark free');
check(pricing.display(pricing.fromModel({creditsPerGroup:28,generationBatchSize:4},'dreamina'),2)==='28 积分/组 · 每组4张 · 本次56积分','fixed batch follows requested jobs');
for(const invalid of [true,false,{}, {valueOf:()=>8},[]])check(pricing.fromModel({creditsPerImage:invalid},'dreamina').state==='unknown','non-numeric price metadata rejected: '+typeof invalid);
check(pricing.display(pricing.fromModel({creditsPerImage:0.1},'dreamina'),3)==='0.1 积分/张 · 本次0.3积分','fractional task total has no floating point tail');
check(pricing.fromModel({creditsPerImage:8,byResolution:{'4k':{creditsPerImage:16}}},'dreamina',{resolution:'4k'}).credits===16,'resolution-specific price overrides base');
check(pricing.fromModel({creditsPerGroup:8,byMode:{edit:{creditsPerImage:12}}},'dreamina',{mode:'edit'}).credits===12,'mode-specific unit and price override base');
check(pricing.display(pricing.fromModel({creditsPerImage:100},'dreamina'),3).includes('本次300积分'),'integer formatting retains trailing integer zeroes');
console.log('TOTAL '+checks+' targeted UI pricing assertions; no network or generation');
