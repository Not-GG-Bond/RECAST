'use strict';
(() => {
  const $=id=>document.getElementById(id),frame=$('surface');let page='taskbar',theme='dark',rest=false,busy=false;
  function post(data){frame.contentWindow.postMessage(data,location.origin==='null'?'*':location.origin);}
  function loaded(){post({review:'theme',theme});if(page==='settings')setTimeout(()=>post({review:'settings'}),120);}
  frame.addEventListener('load',loaded);
  function select(next){
    if(!['taskbar','chat','settings','properties'].includes(next))return;
    page=next;rest=busy=false;$('rest').textContent='收起';$('busy').textContent='生成状态';
    $('stage').className='stage '+(page==='taskbar'?'':page);$('task-controls').hidden=page!=='taskbar';
    $('scene-label').textContent=({taskbar:'任务栏 · 真实控件，隔离演示',chat:'对话 · 真实控件，隔离演示',settings:'设置 · 可切换全部现有子页',properties:'属性栏 · 布局样板，未连接 PS'})[page];
    document.querySelectorAll('[data-page]').forEach(b=>b.setAttribute('aria-selected',String(b.dataset.page===page)));
    frame.style.height='';frame.src=page==='properties'?'properties/index.html':page==='chat'?'chat.html':'index.html';
  }
  document.querySelectorAll('[data-page]').forEach(b=>b.onclick=()=>select(b.dataset.page));
  $('theme').onclick=()=>{theme=theme==='dark'?'light':'dark';$('theme').textContent=theme==='dark'?'浅色':'深色';post({review:'theme',theme});};
  $('rest').onclick=()=>{rest=!rest;post({review:'rest',value:rest});frame.style.height=rest?'44px':'';$('rest').textContent=rest?'展开':'收起';};
  $('busy').onclick=()=>{busy=!busy;post({review:'busy',value:busy});$('busy').textContent=busy?'恢复待机':'生成状态';};
  $('error').onclick=()=>post({review:'error'});
  window.addEventListener('message',e=>{if(e.source!==frame.contentWindow)return;if(e.data?.review==='page')select(e.data.page);});
})();
