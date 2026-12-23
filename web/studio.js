'use strict';
(() => {
  const $=id=>document.getElementById(id);
  if($('promptMode')){
    const select=$('promptMode');select.value='direct';select.hidden=true;
    const normalize=()=>{select.value='direct';select.hidden=true;};
    select.addEventListener('change',normalize);document.addEventListener('taskbar-draft-restored',normalize);
    const size=$('resolution');size.setAttribute('aria-label','生成尺寸');
    for(const option of size.options)option.textContent=({auto:'自动','1K':'1K','2K':'2K','4K':'4K',default:'默认'})[option.value]||option.textContent;
    const syncSize=()=>{size.title='生成尺寸：'+(size.selectedOptions[0]?.textContent||'自动');};
    size.addEventListener('change',syncSize);document.addEventListener('taskbar-draft-restored',syncSize);syncSize();
    $('reference-list').addEventListener('wheel',event=>{const list=event.currentTarget;if(!event.ctrlKey&&list.scrollWidth>list.clientWidth&&Math.abs(event.deltaY)>Math.abs(event.deltaX)){list.scrollLeft+=event.deltaY;event.preventDefault();}},{passive:false});
  }
  if($('new-inline'))window.aiFillMotion?.icon($('new-inline'),'new');
  if($('sidebar-close'))window.aiFillMotion?.icon($('sidebar-close'),'sidebar');
  if($('connection-toggle'))window.aiFillMotion?.icon($('connection-toggle'),'connection');
  if($('pin')&&$('messages'))window.aiFillMotion?.icon($('pin'),'pin');
})();
