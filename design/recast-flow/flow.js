'use strict';
const $=id=>document.getElementById(id),bar=$('bar'),input=$('prompt');
const drafts=new Map();
let mini=false,long=false,job=null,timer,notice,drag;
function draft(){
  const key=$('doc').selectedIndex+':'+($('tool').selectedIndex>0);
  if(!drafts.has(key))drafts.set(key,{text:'',photos:[]});
  return drafts.get(key);
}
function flash(msg){
  clearTimeout(notice);$('toast').textContent=msg;
  notice=setTimeout(()=>$('toast').textContent='',1600);
}
function render(){
  const crop=$('tool').selectedIndex>0,none=$('doc').selectedIndex===2;
  bar.classList.toggle('mini',mini);bar.classList.toggle('long',long);
  bar.classList.toggle('busy',!!job);bar.classList.toggle('error',!!job?.error);
  $('summary').textContent=draft().text.trim()||(crop?'自然延展':'展开编辑提示词');
  input.placeholder=crop?'自然延展（可选填提示词）':'描述你想修改的内容';
  $('height').textContent=long?'↙':'↗';
  $('state').textContent=job?.state||'';$('state').hidden=!job;
  const send=$('send');send.title=job?.action||(crop?'扩图':'生成');
  send.setAttribute('aria-label',send.title);
  send.textContent=job?.action||(mini?(crop?'⤢':'↑'):send.title);
  send.disabled=!job&&(none||$('tool').selectedIndex===2);
  if(send.disabled)send.title=none?'请打开文档':'请先向外扩展裁剪框';
  $('copy').disabled=none;input.disabled=none;
}
function restore(){
  input.value=draft().text;
  const add=document.createElement('button');add.title='添加参考图';add.textContent='＋';
  add.disabled=$('doc').selectedIndex===2;add.onclick=()=>$('file').click();
  $('refs').replaceChildren(...draft().photos.map((src,i)=>{
    const el=document.createElement('button'),im=new Image();im.src=src;el.append(im);el.title='移除参考图 '+(i+1);
    el.onclick=()=>{URL.revokeObjectURL(src);draft().photos.splice(i,1);restore()};return el;
  }),add);render();
}
function addFiles(files){
  if(input.disabled)return;
  for(const f of files)if(f.type.startsWith('image/'))draft().photos.push(URL.createObjectURL(f));
  mini=false;restore();
}
$('file').onchange=e=>{addFiles(e.target.files);e.target.value=''};
bar.ondragover=e=>e.preventDefault();bar.ondrop=e=>{e.preventDefault();addFiles(e.dataTransfer.files)};
$('doc').onchange=$('tool').onchange=restore;
input.oninput=()=>draft().text=input.value;
$('count').onclick=()=>{$('count').textContent=({1:2,2:4,4:1})[parseInt($('count').textContent)]+' 张'};
$('height').onclick=()=>{long=!long;render();input.focus()};
$('small').onclick=()=>{mini=true;render()};$('summary').onclick=()=>{mini=false;render();input.focus()};
$('copy').onclick=()=>flash('模拟复制成功');
function finish(message){clearTimeout(timer);job=null;render();flash(message)}
function pause(state,action){Object.assign(job,{state,action,error:true});render()}
function place(){
  if(job.doc!==$('doc').selectedIndex)return pause('请返回原文档','重试回填');
  finish('已回填');
}
function run(){
  if(job){
    if(job.action==='停止')return finish('已停止');
    if(job.action==='重试回填'||job.action==='查询状态')return place();
    if(job.action==='返回编辑'){mini=false;return finish('草稿已保留')}
    return;
  }
  if($('send').disabled)return;
  mini=true;job={doc:$('doc').selectedIndex,outcome:$('outcome').selectedIndex,state:$('tool').selectedIndex?'确认裁剪':'等待响应',action:'停止',percent:0};render();
  timer=setTimeout(function tick(){
    if(job.outcome===1)return pause('生成失败','返回编辑');
    if(job.outcome===2)return pause('请求超时','查询状态');
    job.percent+=20;job.state='生成中 '+job.percent+'%';render();
    if(job.percent<100)timer=setTimeout(tick,480);
    else if(job.outcome===3)pause('回填失败','重试回填');else place();
  },950);
}
$('send').onclick=run;
const grip=$('grip');
grip.onpointerdown=e=>{
  if(e.button!==0)return;
  grip.setPointerCapture(e.pointerId);const r=bar.getBoundingClientRect();
  drag={x:e.clientX,y:e.clientY,c:r.left+r.width/2,b:innerHeight-r.bottom};
};
grip.onpointermove=e=>{
  if(!drag||!e.buttons)return;
  const dx=e.clientX-drag.x,dy=e.clientY-drag.y;
  if(!drag.moved&&Math.hypot(dx,dy)<5)return;
  drag.moved=true;
  const half=Math.min(270,innerWidth*.48);
  bar.style.left=Math.max(half,Math.min(innerWidth-half,drag.c+dx))+'px';
  bar.style.bottom=Math.max(0,Math.min(innerHeight-300,drag.b-dy))+'px';
};
grip.onpointercancel=()=>drag=null;
grip.onclick=e=>{if(!e.detail||!drag?.moved){mini=!mini;render()}drag=null};
restore();
