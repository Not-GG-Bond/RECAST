'use strict';
// Isolated review controls only. No host, file, clipboard or generation bridge.
(() => {
  const stack=[],menus=new Map(),motion=new WeakMap(),motionMetrics=[],$=id=>document.getElementById(id);
  const reduced=()=>matchMedia('(prefers-reduced-motion: reduce)').matches;
  function position(el,anchor){
    const a=anchor.getBoundingClientRect(),margin=10,topMargin=58,gap=6;
    const heightLimit=el.hasAttribute('data-compact')?216:280;
    const below=innerHeight-a.bottom-margin-gap,above=a.top-topMargin-gap;
    const wantedHeight=Math.min(el.scrollHeight+2,heightLimit);
    const down=below>=wantedHeight||below>=above;
    el.style.maxHeight=`${Math.max(0,Math.min(heightLimit,down?below:above))}px`;
    el.style.left=`${Math.max(margin,Math.min(a.left,innerWidth-el.offsetWidth-margin))}px`;
    el.style.top=`${Math.max(topMargin,down?a.bottom+gap:a.top-el.offsetHeight-gap)}px`;
    el.style.transformOrigin=down?'top left':'bottom left';
  }
  function transition(el,visible,immediate=false){
    const current=motion.get(el),opacity=el.hidden?0:Number(getComputedStyle(el).opacity),transform=el.hidden?'translateY(3px) scale(.985)':getComputedStyle(el).transform;
    current?.cancel();el.hidden=false;el.inert=!visible;el.style.pointerEvents=visible?'':'none';
    if(immediate||reduced()){el.hidden=!visible;motion.delete(el);return;}
    const record={visible,at:performance.now(),interrupted:!!current};motionMetrics.push(record);
    const animation=el.animate([{opacity,transform},{opacity:visible?1:0,transform:visible?'none':'translateY(3px) scale(.985)'}],{duration:visible?110:90,easing:'cubic-bezier(.2,.7,.2,1)',fill:'both'});motion.set(el,animation);
    animation.finished.then(()=>{if(motion.get(el)!==animation)return;el.hidden=!visible;animation.cancel();motion.delete(el);record.completeMs=performance.now()-record.at;},()=>{record.cancelled=true;});
  }
  function close(restore=true,immediate=false){const layer=stack.pop();if(!layer)return;
    transition(layer.el,false,immediate);
    layer.anchor?.setAttribute('aria-expanded','false');layer.onClose?.();
    if(restore&&layer.focus?.isConnected&&!layer.focus.closest('[hidden],[inert],.view:not(.active)'))layer.focus.focus({preventScroll:true});
  }
  function closeAll(restore=false){while(stack.length)close(restore,true);}
  function open(el,anchor,options={}){
    const existing=stack.findIndex(x=>x.el===el);
    if(existing>=0){while(stack.length>existing)close();return;}
    const parent=stack.findIndex(x=>x.el.contains(anchor));
    while(stack.length>parent+1)close(false);
    const focus=options.returnFocus||anchor||document.activeElement;
    const wasHidden=el.hidden;el.hidden=false;el.inert=false;el.style.zIndex=String(70+stack.length*2);
    const layer={el,anchor,focus,onClose:options.onClose,modal:options.modal};stack.push(layer);
    anchor?.setAttribute('aria-expanded','true');if(anchor&&!options.modal)position(el,anchor);
    if(wasHidden)el.hidden=true;transition(el,true);
    const target=options.focus||el.querySelector('input:not([type=hidden]),button:not([disabled]),[tabindex="0"]');target?.focus({preventScroll:true});
  }
  function owns(target){return stack.some(x=>x.el.contains(target)||x.anchor?.contains(target));}
  document.addEventListener('pointerdown',e=>{
    const top=stack.at(-1);if(!top||top.el.contains(e.target)||top.anchor?.contains(e.target))return;
    close(false);e.preventDefault();e.stopImmediatePropagation();
  },true);
  document.addEventListener('keydown',e=>{
    const top=stack.at(-1);if(!top||e.isComposing)return;
    if(e.key==='Escape'){e.preventDefault();e.stopImmediatePropagation();close();return;}
    if(e.key==='Tab'&&top.modal){
      const items=[...top.el.querySelectorAll('button:not([disabled]),input:not([disabled]),textarea:not([disabled]),[tabindex="0"]')].filter(x=>!x.closest('[hidden]'));
      const first=items[0],last=items.at(-1);
      if(e.shiftKey&&document.activeElement===first){e.preventDefault();last?.focus();}
      if(!e.shiftKey&&document.activeElement===last){e.preventDefault();first?.focus();}
    }
  },true);
  function reposition(){for(const l of [...stack]){
    if(l.anchor&&!l.modal){if(!l.anchor.isConnected||l.anchor.closest('[hidden],[inert]')){closeAll(false);return;}position(l.el,l.anchor);}
  }}
  addEventListener('resize',reposition);document.addEventListener('scroll',e=>{if(!stack.some(l=>l.el.contains(e.target)))reposition();},true);
  const layers={open,close,closeAll,owns,position,reposition,motionMetrics,get depth(){return stack.length;},get top(){return stack.at(-1)?.el;}};window.reviewLayers=layers;
  let sequence=0;
  function enhance(select){if(menus.has(select))return;
    const button=document.createElement('button');button.type='button';button.className='select-trigger';button.id=select.id+'-trigger';button.setAttribute('aria-haspopup','listbox');button.setAttribute('aria-expanded','false');
    const label=document.querySelector(`label[for="${CSS.escape(select.id)}"]`);
    button.setAttribute('aria-label',select.getAttribute('aria-label')||label?.textContent||'选择选项');button.setAttribute('role','combobox');button.setAttribute('aria-autocomplete','none');
    const list=document.createElement('div');list.className='popover choice-menu';list.hidden=true;list.id='choice-'+(++sequence);list.setAttribute('role','listbox');list.setAttribute('aria-label',button.getAttribute('aria-label'));button.setAttribute('aria-controls',list.id);
    if(select.id==='ratio')list.dataset.compact='';
    document.body.append(list);select.after(button);select.hidden=true;select.tabIndex=-1;
    let rows=[],active=-1,typed='',typedAt=0;
    function sync(){button.disabled=select.disabled;button.title=select.title;button.replaceChildren();const text=document.createElement('span');text.textContent=select.selectedOptions[0]?.textContent||'暂无可选项';button.append(text);const c=document.createElement('i');c.className='chevron';button.append(c);}
    function highlight(n,scroll=true){active=n;rows.forEach((r,i)=>{r.classList.toggle('keyboard',i===n);r.tabIndex=-1;});if(rows[n]){button.setAttribute('aria-activedescendant',rows[n].id);if(scroll){const a=rows[n].getBoundingClientRect(),b=list.getBoundingClientRect();if(a.top<b.top+6)list.scrollTop-=b.top+6-a.top;if(a.bottom>b.bottom-6)list.scrollTop+=a.bottom-b.bottom+6;}}else button.removeAttribute('aria-activedescendant');}
    function rebuild(){list.replaceChildren();rows=[];for(const option of select.options){if(option.hidden)continue;const row=document.createElement('button');row.type='button';row.className='choice-row';row.id=list.id+'-'+rows.length;row.setAttribute('role','option');row.setAttribute('aria-selected',String(option.selected));row.disabled=option.disabled||!!option.closest('optgroup[disabled]');row.title=option.textContent;const label=document.createElement('span');label.className='choice-label';label.textContent=option.textContent;row.append(label);
      const check=document.createElement('span');check.className='check';check.setAttribute('aria-hidden','true');row.append(check);row.onclick=()=>{if(row.disabled)return;select.value=option.value;select.dispatchEvent(new Event('input',{bubbles:true}));select.dispatchEvent(new Event('change',{bubbles:true}));sync();layers.close();};row.onpointermove=()=>{if(!row.disabled)highlight(rows.indexOf(row),false);};list.append(row);rows.push(row);
    }}
    function show(){
      if(button.disabled)return;
      rebuild();
      const measure=document.createElement('canvas').getContext('2d');
      measure.font=getComputedStyle(button).font;
      const textWidth=Math.max(0,...[...select.options].filter(o=>!o.hidden).map(o=>measure.measureText(o.textContent).width));
      list.style.setProperty('--choice-width',`${Math.ceil(Math.max(148,button.offsetWidth,textWidth+54))}px`);
      layers.open(list,button,{focus:button,onClose:()=>button.removeAttribute('aria-activedescendant')});
      if(layers.top===list)highlight(Math.max(0,rows.findIndex(row=>row.getAttribute('aria-selected')==='true')));
    }
    function step(delta){let n=active;for(let i=0;i<rows.length;i++){n=(n+delta+rows.length)%rows.length;if(!rows[n].disabled){highlight(n);return;}}}
    function key(e){if(e.isComposing||e.ctrlKey||e.metaKey||e.altKey)return;const isOpen=layers.top===list;
      if(['ArrowDown','ArrowUp','Enter',' '].includes(e.key)){e.preventDefault();e.stopPropagation();if(!isOpen){show();return;}if(e.key==='Enter'||e.key===' ')rows[active]?.click();else step(e.key==='ArrowDown'?1:-1);}
      else if(isOpen&&['Home','End'].includes(e.key)){e.preventDefault();highlight(e.key==='Home'?rows.findIndex(x=>!x.disabled):rows.findLastIndex(x=>!x.disabled));}
      else if(isOpen&&e.key==='Tab'){layers.close(false);}
      else if(isOpen&&e.key.length===1){typed=performance.now()-typedAt>650?'':typed;typed+=e.key.toLowerCase();typedAt=performance.now();const n=rows.findIndex(x=>!x.disabled&&x.textContent.toLowerCase().startsWith(typed));if(n>=0)highlight(n);}
    }
    const focusLabel=e=>{e.preventDefault();button.focus();};
    button.onclick=show;button.onkeydown=key;list.onkeydown=key;list.onpointerdown=e=>e.preventDefault();label?.addEventListener('click',focusLabel);
    const observer=new MutationObserver(()=>{sync();if(layers.top===list){if(select.disabled){layers.close();return;}rebuild();highlight(rows.findIndex(x=>x.getAttribute('aria-selected')==='true'));}});
    select.addEventListener('change',sync);observer.observe(select,{childList:true,subtree:true,attributes:true,attributeFilter:['disabled','selected','label','value']});
    function dispose(){const index=stack.findIndex(x=>x.el===list);if(index>=0)while(stack.length>index)close(false,true);observer.disconnect();select.removeEventListener('change',sync);label?.removeEventListener('click',focusLabel);list.remove();button.remove();menus.delete(select);}
    menus.set(select,{show,sync,list,button,dispose});sync();
  }
  function scan(){for(const [select,control] of menus)if(!select.isConnected||!control.button.isConnected)control.dispose();document.querySelectorAll('select').forEach(enhance);}
  let queued=false;new MutationObserver(()=>{if(queued)return;queued=true;queueMicrotask(()=>{queued=false;scan();});}).observe(document.body,{childList:true,subtree:true});scan();
  window.reviewSelect={scan,open:id=>menus.get($(id))?.show(),get:id=>menus.get($(id))};
})();
