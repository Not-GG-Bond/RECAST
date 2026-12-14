'use strict';
const vm=require('vm'),fs=require('fs'),assert=require('assert');
const context={window:{}};vm.createContext(context);vm.runInContext(fs.readFileSync('web/product-skills.js','utf8'),context);
const skills=context.window.aiFillProductSkills;let checks=0;
function check(value,text){assert(value,text);console.log('PASS: '+text);checks++;}
check(skills.definitions().length===3&&skills.supports('move-repair'),'the three agreed product skills are exposed');
check(skills.count('remove-product')===2 && skills.count('product-lighting')===2,'both skills default to two independently of ordinary count');
check(skills.count('move-repair')===2,'move repair defaults to two independently of ordinary count');
skills.setCount('remove-product',3);check(skills.count('remove-product')===3 && skills.count('product-lighting')===2,'per-skill count is separate');
check(skills.count('stainless')===null,'stainless keeps its existing four-variant workflow');
for(const value of [0,5,1.5,'2',NaN]){let threw=false;try{skills.setCount('remove-product',value);}catch{threw=true;}check(threw,'invalid count rejected: '+value);}
const app=fs.readFileSync('web/app.js','utf8'),layout=fs.readFileSync('web/taskbar-layout.js','utf8');
check(app.includes('productSkill || $(\'count\').dataset.countExplicit'), 'skill count becomes an explicit request, not ordinary saved count');
check(layout.includes('setCount(skill,Number(option.value));sync();return;'),'skill quantity clicks bypass ordinary channel-count persistence');
check(fs.readFileSync('web/index.html','utf8').indexOf('product-skills.js')<fs.readFileSync('web/index.html','utf8').indexOf('src="app.js"'),'skill module loads before the real application');
console.log('Checks: '+checks+'; console state and source wiring only, not rendered UI acceptance.');
