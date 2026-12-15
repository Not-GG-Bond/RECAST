'use strict';
(() => {
  const strip=document.getElementById('taskbar-rest-bar');
  if(!strip || !window.aiFillResting)return;
  const box=document.createElement('section');box.className='recast-tools';box.hidden=true;
  box.setAttribute('aria-label','Photoshop 上下文工具');box.dataset.noWindowDrag='';strip.append(box);
  const send=(name,data)=>window.aiFillChannelBridge.request(name,data);
  let scene=null,version=0,mode='',rows=0,busy=false,modal=false,held=false,delayed=null,fonts=[],notice='',noticeTimer,focus=false;
  const active=()=>window.aiFillResting.active() && document.documentElement.dataset.ui!=='classic';
  function resize(n){
    strip.dataset.toolRows=String(n);box.hidden=!n;
    if(rows===n)return;rows=n;
    if(active())send('scene-rows',{rows:n}).catch(()=>{});
  }
  function node(parent,tag,text,cls){const el=document.createElement(tag);if(cls)el.className=cls;if(text!=null)el.textContent=text;parent.append(el);return el;}
  function message(text){clearTimeout(noticeTimer);notice=text;draw();noticeTimer=setTimeout(()=>{notice='';draw();},2900);}
  function setFocus(value){if(focus===value)return;focus=value;send('scene-focus',{editing:focus}).catch(()=>{});}
  let modalTool='',repaint=false, generation=0;
  const pending=[];
  const same=(a,b)=>a && b && a.docId===b.docId && a.layerId===b.layerId && a.kind===b.kind;
  function flush(){
    if(held || focus || busy)return;
    if(delayed){const data=delayed;delayed=null;receive(data);}
    if(repaint)draw();
  }
  function receive(data){
    if(!data || !Object.hasOwn(data,'contextTools') || !Number.isInteger(data.sceneRevision) || data.sceneRevision<Math.max(version,delayed?.sceneRevision??0))return;
    if(held || busy || focus){
      if(data.sceneModal || !same(scene,data.contextTools))pending.length=0;
      delayed=data;return;
    }
    const next=data.contextTools;
    if(!same(scene,next) || next?.mixed || data.sceneModal){mode='';notice='';}
    version=data.sceneRevision;scene=next;modal=!!data.sceneModal;modalTool=data.modalTool||'';draw();
  }
  async function act(action,value=''){
    if(!active() || !scene)return;
    if(modal && (busy || !['confirmEdit','cancelEdit','flipX','flipY','turnLeft','turnRight'].includes(action)))return;
    if(busy){if(delayed && (delayed.sceneModal || !same(scene,delayed.contextTools)))return;pending.push({action,value,target:scene});return;}
    if(delayed && delayed.sceneRevision!==version){flush();message('画布已变化，请重新选择');return;}
    const epoch=generation;
    busy=true;box.setAttribute('aria-busy','true');
    try{
      const response=await send('scene-command',{action,value:String(value),revision:version});
      if(epoch!==generation)return;
      if(action==='fonts')fonts=response?.fonts||[];
      else if(mode!=='spacing' && mode!=='shape')mode='';
      // Only an acknowledgement for our own write may advance an in-progress edit.
      if(delayed && (response?.revision===delayed.sceneRevision || version===delayed.sceneRevision) && !delayed.sceneModal && same(scene,delayed.contextTools)){
        version=delayed.sceneRevision;scene=delayed.contextTools;delayed=null;
      }
    }catch(error){if(epoch===generation)notice=error.message||'此操作暂不可用';pending.length=0;}
    finally{
      busy=false;box.removeAttribute('aria-busy');const queued=pending.shift();
      const safe=epoch===generation && !delayed && queued && same(scene,queued.target);
      if(safe)act(queued.action,queued.value);
      else {pending.length=0;flush();if(notice)message(notice);else draw();}
    }
  }
  function button(row,label,click,cls,tip=label){const b=node(row,'button',label,cls);b.type='button';b.title=tip;b.setAttribute('aria-label',tip);b.onclick=click;return b;}
  function action(row,label,key,value,cls,tip){return button(row,label,()=>act(key,value),cls,tip);}
  function toggle(row,label,key,tip){const b=button(row,label,async()=>{mode=mode===key?'':key;if((mode==='font'||mode==='face')&&!fonts.length)await act('fonts');else draw();},'ct-toggle',tip||label);b.setAttribute('aria-expanded',mode===key);return b;}
  const typeUnitKey='recast.context.typeUnit';
  let typeUnit='px';
  try{if(localStorage.getItem(typeUnitKey)==='pt')typeUnit='pt';}catch(_){}
  function switchTypeUnit(){
    typeUnit=typeUnit==='px'?'pt':'px';
    try{localStorage.setItem(typeUnitKey,typeUnit);}catch(_){}
    draw(); // Changing the view must never send a Photoshop command.
  }
  function typeField(row,title,key,raw,min,max){
    const ppi=Number(scene.ppi),known=Number.isFinite(ppi)&&ppi>0;
    const unit=known?typeUnit:'pt';
    const format=(points,u)=>Number((u==='px'?points*ppi/72:points).toFixed(2));
    const initial=Number.isFinite(raw)?String(format(raw,unit)):String(raw??'');
    const input=field(row,title,key,initial,'',min,max,commit);
    const wrap=input.parentElement;wrap.classList.add('ct-type-field');
    const tip=known?'切换为 '+(unit==='px'?'pt':'px'):'未读取到画布分辨率，暂用 pt';
    const suffix=button(wrap,unit,switchTypeUnit,'ct-unit',tip);
    suffix.disabled=!known||!!scene.mixed;
    input.title=title+' · 可输入 px 或 pt';
    function commit(){
      const text=input.value.trim();
      if(text===initial)return;
      const m=/^([+]?(?:\d+\.?\d*|\.\d+))\s*(px|pt)?$/i.exec(text);
      const u=m?.[2]?.toLowerCase()||unit;
      const n=m?Number(m[1]):NaN,points=u==='px'?n*72/ppi:n;
      if(u==='px'&&!known){input.value=initial;message(tip);return;}
      if(!Number.isFinite(n) || !Number.isFinite(points) || points<min || points>max){
        const scale=u==='px'?ppi/72:1;
        const low=Math.ceil(min*scale*1000)/1000,high=Math.floor(max*scale*1000)/1000;
        input.value=initial;message(title+'请输入 '+low+'–'+high+' '+u);return;
      }
      input.value=initial;
      if(Number.isFinite(raw) && ((u===unit && n===Number(initial)) || Math.abs(points-raw)<1e-9))return;
      act(key,m[1]+(u==='px'?'px':''));
    }
    return input;
  }
  function field(row,title,key,raw,unit='',min=0,max=1000,customCommit){
    const label=node(row,customCommit?'div':'label',null,'ct-field');const input=node(label,'input');input.type='text';input.inputMode='decimal';input.autocomplete='off';input.spellcheck=false;
    const initial=String(raw??'');input.value=initial;input.setAttribute('aria-label',title);input.title=title;input.placeholder='—';
    if(unit && initial!=='自动')node(label,'span',unit);
    input.onfocus=()=>{setFocus(true);input.select();};
    function commit(){const text=input.value.trim().replace(/[%％]|pt|px/gi,'').trim();if(text===initial || (initial!=='' && text!=='' && Number(text)===Number(initial))){input.value=initial;return;}
      if(!/^[+-]?(\d+\.?\d*|\.\d+)$/.test(text)||Number(text)<min||Number(text)>max || (key==='tracking'&&!Number.isInteger(+text))){input.value=initial;message('请输入 '+min+' 到 '+max+' 之间的数值');return;}
      act(key,text);
    }
    input.onkeydown=e=>{e.stopPropagation();if(e.isComposing)return;if(e.key==='Escape'){input.value=initial;input.blur();}else if(e.key==='Enter'){e.preventDefault();input.blur();}};
    input.onblur=()=>{if(active()&&input.isConnected)(customCommit||commit)();else input.value=initial;setFocus(false);queueMicrotask(flush);};return input;
  }
  function lockPicker(el){
    el.onfocus=()=>setFocus(true);
    el.onblur=()=>{setFocus(false);queueMicrotask(flush);};
    el.addEventListener('change',()=>queueMicrotask(()=>el.blur()));
  }
  function swatch(row,title,key,hex){const el=node(row,'input',null,'ct-color');el.type='color';lockPicker(el);el.value=/^#[a-f\d]{6}$/i.test(hex)?hex:'#000000';el.classList.toggle('ct-empty',!hex);el.title=title;el.setAttribute('aria-label',title);el.onchange=()=>act(key,el.value);return el;}
  function textTools(row,extra){
    const family=toggle(row,scene.font||'字体','font','字体');family.classList.add('ct-family','ct-chevron');
    const face=toggle(row,scene.face||'字重','face','字重');face.classList.add('ct-face','ct-chevron');
    const size=typeField(row,'字号','size',scene.size,0.1,1296);const color=swatch(row,'文字颜色','color',scene.color);
    for(const [key,label] of [['left','左对齐'],['center','居中'],['right','右对齐']]){
      const b=action(row,'','align',key,'ct-align',label);b.dataset.align=key;b.setAttribute('aria-pressed',scene.align===key);for(let i=0;i<4;i++)node(b,'i');
    }
    const more=toggle(row,'•••','spacing','行距、字距和字高');more.classList.add('ct-more');
    if(scene.mixed){for(const item of [family,face,size,color,more])item.disabled=true;}
    if(modal && modalTool==='text'){
      for(const el of row.querySelectorAll('input,button'))el.disabled=true;
      modalActions(row);
    }else{node(row,'span',null,'ct-line');action(row,'编辑文字','edit','','ct-link','切换到文字工具，点击画布文字编辑');}
    if(!scene.mixed && mode==='spacing'){
      node(extra,'span','行距');typeField(extra,'行距','leading',scene.leading,0.01,5000);
      node(extra,'span','字距');field(extra,'字距','tracking',scene.tracking,'',-1000,10000);
      node(extra,'span','字高');field(extra,'字高','vertical',scene.vertical,'%',1,1000);action(extra,'重置间距','reset');
    }else if(!scene.mixed && (mode==='font'||mode==='face')){
      node(extra,'span',mode==='font'?'字体':'字重');const sel=node(extra,'select');lockPicker(sel);sel.setAttribute('aria-label','选择字体样式');
      const choices=new Map();for(const f of fonts){if(mode==='face'&&f[0]!==scene.font)continue;const label=mode==='font'?f[0]:f[1];if(!choices.has(label)||f[1]===scene.face)choices.set(label,f[2]);}
      for(const [label,id] of choices){const o=node(sel,'option',label);o.value=id;o.selected=id===scene.fontId;}
      sel.onchange=()=>act('font',sel.value);button(extra,'收起',()=>{mode='';draw();});
    }
  }
  function modalActions(row){
    action(row,'取消','cancelEdit','','ct-modal');action(row,'完成','confirmEdit','','ct-modal ct-link');
  }
  function draw(){
    if(active() && (held||busy||focus)){repaint=true;return;}
    repaint=false;
    if(!active()||!scene?.kind){mode='';resize(0);box.replaceChildren();return;}
    const extra=document.createElement('div'),row=document.createElement('div');extra.className='ct-row ct-extra';row.className='ct-row ct-'+scene.kind;
    switch(scene.kind){
      case 'text':textTools(row,extra);break;
      case 'selection':
        action(row,'反选','inverse');toggle(row,'修改选区','modify').classList.add('ct-chevron');action(row,'建蒙版','mask');toggle(row,'填充','paint').classList.add('ct-chevron');action(row,'移除','clear');action(row,'取消选择','deselect');
        if(mode==='modify')for(const [k,label] of [['feather','羽化'],['grow','扩展'],['shrink','收缩'],['smooth','平滑']]){node(extra,'span',label);field(extra,label,k,'','px',k==='feather'?0.1:1,k==='feather'?1000:100);}
        if(mode==='paint'){action(extra,'填充前景色','fg');action(extra,'填充背景色','bg');action(extra,'内容识别填充','content');}break;
      case 'pixel':action(row,'选择主体','subject');action(row,'移除背景','remove');action(row,'色相 / 饱和度','hue');action(row,'添加图像','place');break;
      case 'shape':node(row,'span','填色');swatch(row,'填色','fill',scene.fill);node(row,'span','描边');swatch(row,'描边','stroke',scene.stroke);field(row,'描边宽度','width',scene.width,'px');action(row,scene.dash?'┄┄':'━━','dash',scene.dash?'solid':'dashed','','切换实线和虚线');
        if(scene.radius!=null){node(row,'span','圆角');field(row,'圆角','radius',scene.radius,'px',0,10000);}toggle(row,'•••','shape','更多形状选项');if(mode==='shape'){action(extra,'无描边','noStroke');action(extra,'复制图层','copyLayer');}break;
      case 'mask':action(row,'反相','invertMask');node(row,'span','密度');field(row,'蒙版密度','density',scene.density,'%',0,100);node(row,'span','羽化');field(row,'蒙版羽化','feather',scene.feather,'px');action(row,'载入选区','load');break;
      case 'crop':
        node(row,'span',scene.preview?'裁剪预览':'裁剪工具');
        if(scene.preview){node(row,'span','完成裁剪或在下方扩图');action(row,'取消','cancelCrop');action(row,'完成裁剪','finishCrop','','ct-link');}
        else {node(row,'span','在画布调整范围后点「扩图」');action(row,'退出裁剪工具','exitCrop');}break;
      case 'transform':
        if(!modal || modalTool!=='transform'){resize(0);return;}
        action(row,'水平翻转','flipX');action(row,'垂直翻转','flipY');action(row,'向左旋转','turnLeft');action(row,'向右旋转','turnRight');modalActions(row);break;
      default:resize(0);return;
    }
    if(modal){
      if(scene.kind!==modalTool)row.inert=true;
      extra.replaceChildren();
    }
    if(notice){extra.replaceChildren();node(extra,'span',notice,'ct-notice');}
    const expanded=!!extra.childElementCount;extra.hidden=!expanded;
    box.replaceChildren(extra,row);resize(expanded?2:1);
  }
  box.addEventListener('pointerdown',()=>{held=true;});
  function release(){if(!held)return;setTimeout(()=>{held=false;flush();},0);}
  window.addEventListener('pointerup',release,true);window.addEventListener('pointercancel',release,true);window.addEventListener('blur',release);
  box.addEventListener('keydown',e=>{if(e.key==='Escape'&&!e.isComposing && e.target.tagName!=='INPUT'){mode='';draw();}e.stopPropagation();});
  document.addEventListener('taskbar-resting-change',()=>{generation++;held=false;pending.length=0;delayed=null;mode='';notice='';setFocus(false);rows=0;if(!active())scene=null;draw();});
  window.chrome?.webview?.addEventListener('message',({data})=>receive(data));
})();
