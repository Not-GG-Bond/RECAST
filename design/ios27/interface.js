'use strict';
(() => {
  const $=id=>document.getElementById(id);
  // Rounded, optically aligned 20-unit icons. Original artwork, not Apple assets.
  const paths={
    copy:'M7 7.5h9a1.5 1.5 0 0 1 1.5 1.5v7a1.5 1.5 0 0 1-1.5 1.5H9A1.5 1.5 0 0 1 7.5 16V7.5ZM12.5 7.5v-4H4a.5.5 0 0 0-.5.5v8.5h4',
    pin:'m12 2.5 5.5 5.5-3 1-1.5 4-2-2-5 5m5-5-2-2 4-1.5 1-3Z',
    chat:'M5.4 3.4h9.2a2.6 2.6 0 0 1 2.6 2.6v6.1a2.6 2.6 0 0 1-2.6 2.6H8.2l-3.9 2.5.7-2.5a2.6 2.6 0 0 1-2.2-2.6V6a2.6 2.6 0 0 1 2.6-2.6ZM6.6 7.3h6.8m-6.8 3.4h4.5',
    layers:'m3 6.4 6.2-3.1a1.8 1.8 0 0 1 1.6 0L17 6.4l-6.2 3.1a1.8 1.8 0 0 1-1.6 0L3 6.4Zm0 4.1 6.2 3.1a1.8 1.8 0 0 0 1.6 0l6.2-3.1m-14 4.1 6.2 3.1a1.8 1.8 0 0 0 1.6 0l6.2-3.1',
    spark:'m10 2.5 1.9 5.6 5.6 1.9-5.6 1.9-1.9 5.6-1.9-5.6L2.5 10l5.6-1.9L10 2.5Z',
    clearPrompt:'M18 10a8 8 0 1 1-16 0 8 8 0 1 1 16 0M7.5 7.5l5 5M12.5 7.5l-5 5',
    clear:'M3 5.5h14m-10 0v-3h6v3m-8.5 0 1 12h9l1-12M8 8.5v5.5m4-5.5v5.5',
    expand:'M12 3h5v5m0-5-5.5 5.5M8 17H3v-5m0 5 5.5-5.5',
    outpaint:'M6.8 2.8H4.4a1.6 1.6 0 0 0-1.6 1.6v2.4m10.4-4.0h2.4a1.6 1.6 0 0 1 1.6 1.6v2.4M2.8 13.2v2.4a1.6 1.6 0 0 0 1.6 1.6h2.4m10.4-4v2.4a1.6 1.6 0 0 1-1.6 1.6h-2.4M6 12.8l3-3.5 2.5 2.8 1.5-1.5 1.3 2.2',
    send:'M10 15.5v-11m-4 4 4-4 4 4', stop:'M6 6h8v8H6Z',
    plus:'M10 4v12M4 10h12', grip:'M7 5h.01M13 5h.01M7 10h.01M13 10h.01M7 15h.01M13 15h.01',
    settings:'m8 2-.5 2-2 .7-1.7-.5L2 7l1.5 1.5v3L2 13l1.8 2.8 1.7-.5 2 .7.5 2h4l.5-2 2-.7 1.7.5L18 13l-1.5-1.5v-3L18 7l-1.8-2.8-1.7.5-2-.7L12 2H8ZM10 7a3 3 0 1 1 0 6 3 3 0 0 1 0-6',
    sidebar:'M4 3h12a1.5 1.5 0 0 1 1.5 1.5v11A1.5 1.5 0 0 1 16 17H4a1.5 1.5 0 0 1-1.5-1.5v-11A1.5 1.5 0 0 1 4 3Zm3 0v14',
    image:'M5 3.6h10a2.4 2.4 0 0 1 2.4 2.4v8a2.4 2.4 0 0 1-2.4 2.4H5A2.4 2.4 0 0 1 2.6 14V6A2.4 2.4 0 0 1 5 3.6ZM3 13.5l4.1-4.3 4.3 4.3 2.2-2.5 3.4 3.5M13.5 6.8h.01',
    connection:'m7 12-1 1a3 3 0 0 1-4-4l3-3a3 3 0 0 1 4 0m2 2 1-1a3 3 0 0 1 4 4l-3 3a3 3 0 0 1-4 0M7 13l6-6',
    new:'M9 3H4a1 1 0 0 0-1 1v12a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1v-5M8 12l1-4 6-6 3 3-6 6-4 1Z',
    refresh:'M16.2 8A6.4 6.4 0 1 0 15 14.6m1.2-11.2V8h-4.6',
    folder:'M2.8 6.4V5a1.8 1.8 0 0 1 1.8-1.8H8l2 2h5.4a1.8 1.8 0 0 1 1.8 1.8v7.8a1.8 1.8 0 0 1-1.8 1.8H4.6a1.8 1.8 0 0 1-1.8-1.8V6.4Zm.3.6h13.8',
    rename:'m4 13.1 8.6-8.6a1.6 1.6 0 0 1 2.3 0l.6.6a1.6 1.6 0 0 1 0 2.3L6.9 16l-3.7 1 0.8-3.9ZM11.8 5.3l2.9 2.9',
    minus:'M4 10h12',
    more:'M4 10h.01M10 10h.01M16 10h.01', down:'M10 4v12m-4-4 4 4 4-4', use:'M4 3.5h8m-8 4h5m-5 4h3m3 2h7m-3-3 3 3-3 3',
    close:'m5 5 10 10M5 15 15 5',moon:'M17 11A7.2 7.2 0 0 1 9 3a7.2 7.2 0 1 0 8 8',
    sun:'M10 6.5a3.5 3.5 0 1 1 0 7 3.5 3.5 0 0 1 0-7M10 1v2m0 14v2M1 10h2m14 0h2M3.6 3.6 5 5m10 10 1.4 1.4M3.6 16.4 5 15M15 5l1.4-1.4'
  };
  function icon(el,name,label=false){
    if(!el||!paths[name])return;
    const stroke=({clearPrompt:1.4,expand:1.4,settings:1.4,send:2.1,plus:1.9,spark:1.65,grip:2.3,close:1.9}[name]||1.75);
    const svg='<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 20 20" fill="none" stroke="black" stroke-width="'+stroke+'" stroke-linecap="round" stroke-linejoin="round"><path d="'+paths[name]+'"/></svg>';
    el.style.setProperty('--symbol','url("data:image/svg+xml,'+encodeURIComponent(svg)+'")');
    el.dataset.symbol=name;el.classList.toggle('symbol-only',!label);el.classList.toggle('symbol-label',label);
    el.style.setProperty('--glyph-size',({chat:'21px',layers:'21px',outpaint:'21px',image:'21px',spark:'21px',plus:'20px',copy:'19px',clear:'18px',expand:'18px',close:'17px',send:'21px',settings:'19px',pin:'20px',grip:'15px'}[name]||'20px'));
    if(!el.getAttribute('aria-label'))el.setAttribute('aria-label',el.title||el.textContent.trim());
  }
  const ids={'count-more':'plus','count-less':'minus','history-trash':'clear','conversation-undo-close':'close','stainless-remove':'close','canvas-copy':'copy',pin:'pin','draft-clear':'clearPrompt','editor-expand':'expand','generate':'send',cancel:'stop','chat-open':'chat','skills-open':'spark','references-open':'image','settings-open':'settings','reference-add':'plus','reference-canvas':'image',grip:'grip','resting-chat':'outpaint','resting-expand':'copy','hide':'close','settings-close':'close','sidebar-toggle':'sidebar','sidebar-close':'sidebar','new':'new','new-inline':'new',attach:'plus','capture-current':'image','copy-current':'copy',send:'send',stop:'stop','skill-clear':'close','connection-toggle':'connection','designflow-toggle':'layers'};
  for(const [id,name] of Object.entries(ids))icon($(id),name,['designflow-toggle','history-trash'].includes(id));
  if($('settings-open')){$('settings-open').title='设置';$('settings-open').setAttribute('aria-label','设置');}
  icon($('composer-outpaint'),'outpaint');
  for(const [mode,name] of Object.entries({direct:'image',codex:'spark'}))icon(document.querySelector('#generation-mode-menu [data-mode="'+mode+'"]'),name,true);
  for(const [id,name] of Object.entries({'effort-reset':'refresh','skills-refresh':'refresh','flowith-check':'refresh','des-check':'refresh','output-directory-choose':'folder','des-cli':'folder','choose-path':'folder','reconnect':'refresh','conversation-rename':'rename','conversation-remove':'clear','skill-toggle':'spark'}))icon($(id),name,!['effort-reset'].includes(id));
  // Upgrade only newly inserted tool containers. Streamed text is deliberately
  // excluded: no whole-page rescans or per-token animation/observer work.
  const dynamicRules=[
    ['.reference-remove,.skill-remove,.attachment > button','close',false],
    ['.conversation-more','more',false],['.chat-jump','down',false],
    ['.message .tools > button:nth-child(1)','copy',true],
    ['.message .tools > button:nth-child(2)','use',true],
    ['.message .tools > .chat-generate','spark',true]
  ];
  function upgrade(node){
    if(node.nodeType!==1)return;
    for(const [selector,name,label] of dynamicRules){
      if(node.matches(selector))icon(node,name,label);
      for(const el of node.querySelectorAll(selector))icon(el,name,label);
    }
  }
  upgrade(document.body);
  const dynamicObserver=new MutationObserver(records=>{
    for(const record of records)for(const node of record.addedNodes)upgrade(node);
  });
  for(const id of ['reference-list','conversation-list','chat-content']){
    const container=$(id);if(container)dynamicObserver.observe(container,{childList:true,subtree:true});
  }
  // Exposed mapping supports focused audits; manufacturer logos remain separate.
  const iconMap={static:ids,dynamic:dynamicRules};
  // Group inserted channel cards by stable fields, never incidental order.
  // Provider cards are already placed inside the connection detail surface by
  // design-system.js. Moving them again here detached them into the overview.
  // The advanced card already owns its parameter fields.  Do not move it a
  // second time here: doing so detaches the parameter groups from the page
  // created by design-system.js and exposes them in the connections overview.
  const settingsCards=[['outputDirectory',1],['plugin-updates',2]];
  for(const [id,page] of settingsCards){const card=$(id)?.closest('.settings-card'),target=$('settings-page-'+page);if(card&&target)target.append(card);}
  const note=$('settings-form')?.querySelector(':scope > .note');if(note)$('settings-page-0')?.append(note);
  for(const [id,adapter] of [['flowith-state','aiFillFlowith'],['des-state','aiFillDesignFlow']]){
    const original=$(id);if(!original)continue;
    const line=document.createElement('div');line.className='connection-readout';
    const summary=document.createElement('span');summary.className='connection-summary';summary.setAttribute('role','status');
    const detail=document.createElement('details');detail.className='connection-detail';const title=document.createElement('summary');title.textContent='连接详情';detail.append(title);
    original.before(line);detail.append(original);line.append(summary,detail);
    function refresh(){const state=window[adapter]?.connectionState?.() || {phase:'loading'};const channel=line.closest('.settings-provider-detail')?.dataset.channel;const provider=id==='des-state'&&['dreamina','libtv'].includes(channel)?state.providers?.[channel]:null;
      const phase=provider?.connected===true?'ready':provider?.connected===false?'disconnected':state.phase;
      summary.dataset.phase=phase;summary.textContent=provider?.connected===false?'未连接':provider?.connected===true?'已连接':phase==='ready'?(state.text || '已连接'):phase==='error'?'连接失败':'正在检查';}
    document.addEventListener('channel-catalog-state',refresh);document.addEventListener('settings-channel-detail',refresh);refresh();
    const card=line.closest('.settings-card');const heading=card?.querySelector('.settings-card-heading small');if(heading)heading.textContent=id==='flowith-state'?'独立账号服务':'本机渠道与画布';
    for(const note of card?.querySelectorAll(':scope > .note,:scope > #flowith-options > .note') || []){
      if(note.id)continue;const help=document.createElement('details');help.className='settings-help';const label=document.createElement('summary');label.textContent=note.textContent.includes('停止')?'生成与恢复说明':'账号与画布说明';note.before(help);help.append(label,note);
    }
  }
  // Keep existing nodes, order, hit targets and event handlers. This iteration
  // refines the familiar layout rather than introducing new navigation.
  function theme(){icon($('theme'),document.documentElement.dataset.theme==='dark'?'sun':'moon');}
  theme();new MutationObserver(theme).observe(document.documentElement,{attributes:true,attributeFilter:['data-theme']});
  // Performance collection is event scoped; no permanent animation loop.
  const samples={actions:[],frames:[],longTasks:[]};let observer;
  if(window.PerformanceObserver&&PerformanceObserver.supportedEntryTypes?.includes('longtask')){
    observer=new PerformanceObserver(list=>{for(const e of list.getEntries())samples.longTasks.push({start:e.startTime,duration:e.duration});});observer.observe({type:'longtask',buffered:true});
  }
  document.addEventListener('pointerdown',e=>{if(!e.target.closest('button,select,input,[contenteditable]'))return;const start=performance.now();requestAnimationFrame(()=>{samples.actions.push({target:e.target.closest('[id]')?.id||'',nextFrame:performance.now()-start});});},{passive:true});
  window.aiFillReview={samples,icon,iconMap,async measureFrames(n=60){const frames=[];let before;for(let i=0;i<n;i++)await new Promise(resolve=>requestAnimationFrame(t=>{if(before!==undefined)frames.push(t-before);before=t;resolve();}));samples.frames=frames;return frames;}};
})();
