 'use strict';
(() => {
  const $=id=>document.getElementById(id),chat=!!$('attachments');
  const trigger=$(chat?'attach':'reference-add'),list=$(chat?'attachments':'reference-list'),canvas=$(chat?'capture-current':'reference-canvas');
  if(!trigger||!list)return;
  const addFiles=trigger.onclick, marker=document.createComment('reference-list-home');list.before(marker);
  const panel=document.createElement('dialog');panel.id='reference-manager';panel.className='reference-manager';panel.setAttribute('aria-labelledby','reference-manager-title');
  panel.innerHTML='<header><h2 id="reference-manager-title">参考图</h2><button type="button" class="manager-close" aria-label="关闭参考图管理">×</button></header><div class="manager-list-slot"></div><p class="manager-empty">暂未添加参考图</p><footer><button type="button" class="manager-add">添加图片</button><button type="button" class="manager-canvas">当前画面</button></footer>';
  document.body.append(panel);const slot=panel.querySelector('.manager-list-slot'),add=panel.querySelector('.manager-add'),capture=panel.querySelector('.manager-canvas'),exit=panel.querySelector('.manager-close');
  trigger.setAttribute('aria-haspopup','dialog');trigger.setAttribute('aria-controls',panel.id);trigger.setAttribute('aria-expanded','false');trigger.title='管理参考图 · 添加、排序与移除';
  function sync(){
    panel.querySelector('.manager-empty').hidden=!!list.children.length;
    add.disabled=trigger.disabled;capture.disabled=!canvas||canvas.disabled;
    if(panel.open&&trigger.disabled)close(false);
  }
  function close(restore=true){
    if(!panel.open)return;
    window.aiFillSelects?.close();panel.close();marker.after(list);list.removeAttribute('data-manager-axis');trigger.setAttribute('aria-expanded','false');
    if(restore&&!trigger.disabled)trigger.focus({preventScroll:true});
  }
  function open(){
    if(trigger.disabled)return;
    if(panel.open){close();return;}
    document.dispatchEvent(new CustomEvent('taskbar-popover-open',{detail:panel.id}));
    window.aiFillLayout?.closeOptions();window.aiFillLayout?.closeSkills();window.aiFillSelects?.close();window.aiFillChannelPicker?.close();
    list.dataset.managerAxis='y';slot.append(list);sync();panel.showModal();trigger.setAttribute('aria-expanded','true');exit.focus({preventScroll:true});
  };
  trigger.onclick=open;
  if(!chat&&window.aiFillLayout?.bindMenu){
    const tray=$('references-panel');
    // Keep the corner action stationary when approached directly.
    const size=()=>{const cards=[...list.children];cards.forEach((card,i)=>card.style.setProperty('--index',i));tray.style.setProperty('--spread',Math.min(6,cards.length)*50+'px');};
    new MutationObserver(size).observe(list,{childList:true});size();
    let expandTimer;
    list.addEventListener('pointerenter',()=>{expandTimer=setTimeout(()=>{if(list.matches(':hover')&&trigger.getAttribute('aria-expanded')!=='true')tray.classList.add('refs-expanded');},25);});
    list.addEventListener('pointerleave',()=>clearTimeout(expandTimer));
    tray.addEventListener('pointerleave',()=>tray.classList.remove('refs-expanded'));
    const menu=document.createElement('div');menu.className='composer-flyout';menu.id='reference-source';menu.hidden=true;
    menu.innerHTML='<button type="button"><span></span><small>图 1</small></button><button type="button">从电脑添加图片</button>';
    document.body.append(menu);
    const [read,upload]=menu.children;
    function refresh(){
      const update=!!list.querySelector('[data-source="canvas"]');
      read.firstChild.textContent=update?'更新 PS 画面':'读取当前 PS 画面';
      read.disabled=!canvas||canvas.disabled;upload.disabled=trigger.disabled;
      if(trigger.disabled&&!menu.hidden)window.aiFillLayout.closeMenu();
    }
    read.onclick=()=>canvas.click();upload.onclick=()=>addFiles.call(trigger);
    window.aiFillLayout.bindMenu(trigger,menu);
    const toggle=trigger.onclick;trigger.onclick=()=>window.aiFillLayout.active()?toggle():open();
    trigger.title='添加参考图 · 读取 PS 画面或选择本地图片';
    const observer=new MutationObserver(refresh);observer.observe(list,{childList:true});
    for(const el of [canvas,trigger])observer.observe(el,{attributes:true,attributeFilter:['disabled']});
    refresh();
  }
  exit.onclick=()=>close();add.onclick=()=>{if(!trigger.disabled&&addFiles)addFiles.call(trigger);};
  capture.onclick=()=>{if(canvas&&!canvas.disabled){close(false);canvas.click();}};
  panel.addEventListener('cancel',event=>{event.preventDefault();close();});
  panel.addEventListener('click',event=>{if(event.target===panel){const r=panel.getBoundingClientRect();if(event.clientX<r.left||event.clientX>r.right||event.clientY<r.top||event.clientY>r.bottom)close();}});
  panel.addEventListener('keydown',event=>{
    if(event.defaultPrevented||event.isComposing||event.keyCode===229)return;
    if(event.ctrlKey&&event.key==='Enter'){event.preventDefault();event.stopPropagation();return;}
    if(event.key==='Escape'){event.preventDefault();event.stopPropagation();if(!event.repeat)close();}
    // Keep keyboard focus inside the management surface, including its cards.
    if(event.key==='Tab'){
      const targets=[...panel.querySelectorAll('button:not(:disabled),[tabindex="0"]')].filter(e=>e.getClientRects().length),at=targets.indexOf(document.activeElement);
      if(event.shiftKey&&at<=0){event.preventDefault();targets.at(-1)?.focus();}else if(!event.shiftKey&&at===targets.length-1){event.preventDefault();targets[0]?.focus();}
    }
  });
  // The existing @ callback focuses the editor, so return its real list first.
  list.addEventListener('click',event=>{if(panel.open&&event.target.closest('.reference-mention'))close(false);},true);
  list.addEventListener('dblclick',()=>{if(panel.open)close(false);},true);
  new MutationObserver(sync).observe(list,{childList:true});
  new MutationObserver(sync).observe(trigger,{attributes:true,attributeFilter:['disabled']});
  if(canvas)new MutationObserver(sync).observe(canvas,{attributes:true,attributeFilter:['disabled']});
  document.addEventListener('taskbar-resting-change',()=>close(false));
  document.addEventListener('taskbar-popover-open',event=>{if(event.detail!==panel.id)close(false);});
  window.aiFillReferenceManager={open,close,isOpen:()=>panel.open};sync();
})();
