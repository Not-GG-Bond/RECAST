'use strict';
(() => {
  const root = document.documentElement, reduced = matchMedia('(prefers-reduced-motion: reduce)');
  const paths = {
    plus:'M12 5v14M5 12h14', minus:'M5 12h14', close:'m6 6 12 12M6 18 18 6',
    send:'M12 18.5V5.5M6.5 11 12 5.5 17.5 11', stop:'M7 7h10v10H7z',
    copy:'M8 8h12v13H8zM16 8V3H3v13h5',
    canvas:'M4 4h16v15H4zM8 22h8m-4-3v3M5 14l4-4 4 4 3-3 3 4',
    image:'M4 4h16v16H4zM4 16l5-5 4 4 3-3 4 4M16 8h.01',
    clear:'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0M9 9l6 6M15 9l-6 6',
    settings:'m9 3-1 3-3 1v4l-2 1 2 2v4l3 1 1 3h6l1-3 3-1v-4l2-2-2-1V7l-3-1-1-3zM15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0',
    pin:'m15 3 6 6-4 1-2 5-3-3-6 6m6-6-3-3 5-2z',
    grip:'M8 5h.01M16 5h.01M8 12h.01M16 12h.01M8 19h.01M16 19h.01',
    chat:'M5 4h14a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2h-8l-5 3v-3H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2zM7 9h10M7 13h6',
    expand:'M14 4h6v6M20 4l-7 7M10 20H4v-6M4 20l7-7',
    sidebar:'M5 4.5h14a2 2 0 0 1 2 2v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-11a2 2 0 0 1 2-2zM9 5v14',
    new:'M13 5H6a2 2 0 0 0-2 2v11a2 2 0 0 0 2 2h11a2 2 0 0 0 2-2v-7M10 14l1-4 7-7 3 3-7 7-4 1z',
    sun:'M12 8a4 4 0 1 1 0 8 4 4 0 0 1 0-8M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.4 1.4m11.2 11.2L19 19M5 19l1.4-1.4M17.6 6.4 19 5',
    moon:'M20.5 13.1A8.5 8.5 0 0 1 10.9 3a8.5 8.5 0 1 0 9.6 10.1',
    spark:'m12 3 2.2 6.8L21 12l-6.8 2.2L12 21l-2.2-6.8L3 12l6.8-2.2z',
    down:'M12 5v14m-6-6 6 6 6-6', check:'m5 12 4 4L19 6',
    refresh:'M20 11a8 8 0 1 0-2 6M20 4v7h-7',
    connection:'M8 12a4 4 0 0 1 0-6l2-2a4 4 0 0 1 6 6l-2 2m2 0a4 4 0 0 1 0 6l-2 2a4 4 0 0 1-6-6l2-2'
  };
  const symbols = Object.fromEntries(Object.entries(paths).map(([name,path]) => [name,
    'url("data:image/svg+xml,' + encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="black" stroke-width="'+(name==='send'?'2.5':'1.4')+'" stroke-linecap="round" stroke-linejoin="round"><path d="'+path+'"/></svg>') + '")']));
  function icon(element, name, label = false) {
    if (!element || !symbols[name]) return;
    element.dataset.symbol=name; element.style.setProperty('--symbol',symbols[name]);
    element.classList.toggle('symbol-only',!label);element.classList.toggle('symbol-label',label);
    if (element.tagName==='BUTTON' && !element.getAttribute('aria-label')) element.setAttribute('aria-label',element.title||element.textContent.trim());
  }
  const ids = {'grip':'grip','pin':'pin','canvas-copy':'copy','draft-clear':'clear','settings-open':'settings','hide':'close',
    'generate':'send','cancel':'stop','reference-add':'plus','reference-canvas':'canvas','chat-open':'chat','editor-expand':'expand',
    'settings-close':'close','sidebar-toggle':'sidebar','attach':'plus','capture-current':'canvas','copy-current':'copy','skill-clear':'close',
    'send':'send','stop':'stop','effort-reset':'refresh','stainless-remove':'close'};
  for (const [id,name] of Object.entries(ids)) icon(document.getElementById(id),name);
  icon(document.getElementById('new'),'new');
  icon(document.getElementById('connection-toggle'),'connection',true);
  icon(document.getElementById('skills-open'),'spark',true);
  for (const el of document.querySelectorAll('.empty-logo')) icon(el,'spark');
  const theme=document.getElementById('theme');
  function themeIcon(){icon(theme,root.dataset.theme==='dark'?'sun':'moon');}
  themeIcon();new MutationObserver(themeIcon).observe(root,{attributes:true,attributeFilter:['data-theme']});

  /* Open/close feedback never postpones a command or captures focus. Closing
     uses an inert visual copy: the real menu is hidden and keyboard-ready now. */
  const running=new WeakMap(), states=new WeakMap(), ghosts=new Map();
  const metrics={opened:0,closed:0,cancelled:0};
  function cancel(el){const a=running.get(el);if(a){a.cancel();running.delete(el);metrics.cancelled++;}}
  function animate(el, keyframes, duration=220){
    cancel(el);if(reduced.matches||root.dataset.ui!=='ios')return;
    const a=el.animate(keyframes,{duration,easing:'cubic-bezier(.22,1,.36,1)'});running.set(el,a);
    a.finished.then(()=>{if(running.get(el)===a)running.delete(el);},()=>{});
  }
  const panels = {
    'composer-skills-panel': '#skills-open',
    'reference-mentions': '#prompt',
    'liquid-select-menu': 'select[aria-expanded=true]',
    'skills-panel': '#skill-toggle',
    'effort-panel': '#effort-toggle',
    'connection': '#connection-toggle',
    'conversation-menu': '.conversation-more[aria-expanded=true]',
    'conversation-dialog': null
  };
  function materialState(panel, trigger) {
    const rect = panel.getBoundingClientRect();
    if (!rect.width || !rect.height) return null;
    const anchor = trigger && document.querySelector(trigger)?.getBoundingClientRect();
    const clamp = (n, max) => Math.max(0, Math.min(max, n));
    const x = anchor ? clamp(anchor.left + anchor.width / 2 - rect.left, rect.width) : rect.width / 2;
    const y = anchor ? clamp(anchor.top + anchor.height / 2 - rect.top, rect.height) : rect.height / 2;
    const style = getComputedStyle(panel);
    return {rect, origin: x + 'px ' + y + 'px', background: style.backgroundColor,
            radius: style.borderRadius, border: style.border, shadow: style.boxShadow};
  }
  function removeGhost(el) {
    const ghost = ghosts.get(el);
    if (ghost) { ghost.remove(); ghosts.delete(el); }
  }
  function exit(el, state) {
    if (!state || reduced.matches || root.dataset.ui !== 'ios') return;
    // The menu's contents may already have been cleared. Fade just its material
    // rather than cloning images or measuring every row during pointer input.
    const ghost = document.createElement('div');
    const rect = state.rect;
    ghost.inert = true;
    ghost.className = 'motion-exit';
    ghost.setAttribute('aria-hidden','true');
    Object.assign(ghost.style, {
      left: rect.left + 'px', top: rect.top + 'px', width: rect.width + 'px',
      height: rect.height + 'px', background: state.background, border: state.border,
      borderRadius: state.radius, boxShadow: state.shadow, transformOrigin: state.origin
    });
    document.body.append(ghost);
    window.aiFillGlass?.transfer(el,ghost);
    ghosts.set(el, ghost);
    const animation = ghost.animate([{opacity: .38, transform: 'scale(1)'}, {opacity: 0, transform: 'scale(.97)'}],
                                    {duration: 100, easing: 'ease-out'});
    const done = () => { if (ghosts.get(el) === ghost) removeGhost(el); };
    animation.finished.then(done, done);
  }
  for (const [id, trigger] of Object.entries(panels)) {
    const el = document.getElementById(id);
    if (!el) continue;
    const surface = id === 'conversation-dialog' ? el.querySelector('form') : el;
    states.set(el, {hidden: el.hidden});
    new MutationObserver(() => {
      const old = states.get(el);
      if (old.hidden === el.hidden) return;
      cancel(surface);
      removeGhost(el);
      const state = el.hidden || reduced.matches || root.dataset.ui !== 'ios' ? null : materialState(surface, trigger);
      states.set(el, {hidden: el.hidden, state});
      if (el.hidden) {
        metrics.closed++;
        if (id !== 'conversation-dialog' && id !== 'connection') exit(el, old.state);
      } else {
        metrics.opened++;
        if (!state) return;
        surface.style.transformOrigin = state.origin;
        animate(surface, [{opacity: .48, transform: 'scale(.96)'}, {opacity: 1, transform: 'none'}], 195);
      }
    }).observe(el,{attributes:true,attributeFilter:['hidden']});
  }
  window.addEventListener('blur',()=>{for(const [el] of ghosts)removeGhost(el);});
  reduced.addEventListener('change',()=>{if(reduced.matches){document.getAnimations().forEach(a=>a.cancel());for(const [el] of ghosts)removeGhost(el);}});
  window.aiFillMotion={icon,metrics,animate,cancel};

  /* Section pages keep the original fields mounted, including hidden values. */
  const settings=document.getElementById('settings');
  if(settings){
    const cardFor=id=>document.getElementById(id).closest('.settings-card');
    const form=document.getElementById('settings-form'),workspace=document.createElement('div');workspace.className='settings-workspace';
    const providers=[
      {id:'cloud',title:'API 直连',card:cardFor('baseUrl'),state:'baseUrl'},
      {id:'flowith',title:'Flowith',card:cardFor('flowith-state'),state:'flowith-state'},
      {id:'des',title:'DesignFlow',card:cardFor('des-state'),state:'des-state'}
    ];
    const overviewEntries=[
      {id:'cloud',title:'API 直连',description:'API 模型与请求设置',provider:'cloud'},
      {id:'flowith',title:'Flowith',description:'独立账号服务',provider:'flowith'},
      {id:'dreamina',title:'即梦',description:'通过 DES 连接',provider:'des',channel:'dreamina'},
      {id:'libtv',title:'LibTV',description:'通过 DES 连接',provider:'des',channel:'libtv'}
    ];
    const advancedCard=settings.querySelector('details.settings-card');
    let advancedViews=null;
    if(advancedCard){
      advancedCard.classList.add('settings-advanced-card');
      advancedCard.open=true;
      const summary=advancedCard.querySelector('summary');
      if(summary){summary.firstChild.textContent='高级参数';summary.querySelector('span').textContent='编辑与回填、接口参数和诊断';summary.setAttribute('aria-hidden','true');}
      const legacyAdvancedNote=advancedCard.querySelector(':scope > .note');
      if(legacyAdvancedNote)legacyAdvancedNote.hidden=true;
      // Keep the existing field nodes (and their event handlers), but expose
      // them through real subpages.  The advanced landing page stays compact;
      // paths/JSON and diagnostics are entered explicitly instead of being
      // rendered as one long form.
      const group=(parent,label,description)=>{const section=document.createElement('section');section.className='settings-row-group';const heading=document.createElement('h3');heading.textContent=label;section.append(heading);if(description){const note=document.createElement('p');note.className='settings-group-note';note.textContent=description;section.append(note);}parent.append(section);return section;};
      const home=document.createElement('section');home.className='settings-subpage settings-advanced-home';
      const homeHeading=document.createElement('div');homeHeading.className='settings-subpage-heading';const homeTitle=document.createElement('h2');homeTitle.tabIndex=-1;homeTitle.textContent='高级';const homeNote=document.createElement('p');homeNote.textContent='常用的编辑选项在这里，其余参数按用途分开。';homeHeading.append(homeTitle,homeNote);home.append(homeHeading);
      const edit=group(home,'编辑与回填','控制是否向接口发送选区蒙版。');
      const editChecks=document.getElementById('refine')?.closest('.checkboxes');
      document.getElementById('refine').closest('label').hidden=true;
      document.getElementById('textModel').closest('.two-columns').hidden=true;
      if(editChecks)edit.append(editChecks);
      const links=document.createElement('div');links.className='settings-subpage-links';
      const link=(id,title,description)=>{const button=document.createElement('button');button.type='button';button.className='settings-subpage-link';button.id=id;const copy=document.createElement('span');const strong=document.createElement('strong');strong.textContent=title;const small=document.createElement('small');small.textContent=description;copy.append(strong,small);const arrow=document.createElement('i');arrow.setAttribute('aria-hidden','true');arrow.textContent='›';button.append(copy,arrow);links.append(button);return button;};
      const parametersLink=link('settings-open-parameters','接口参数','路径、附加 JSON 和文本模型');
      const diagnosticsLink=link('settings-open-diagnostics','诊断','宿主状态与属性面板检查');
      home.append(links);
      const parametersPage=document.createElement('section');parametersPage.className='settings-subpage settings-nested-page';parametersPage.hidden=true;parametersPage.id='settings-parameters-page';
      const diagnosticsPage=document.createElement('section');diagnosticsPage.className='settings-subpage settings-nested-page';diagnosticsPage.hidden=true;diagnosticsPage.id='settings-diagnostics-page';
      const makeBack=(label)=>{const button=document.createElement('button');button.type='button';button.className='settings-subpage-back';button.textContent='‹  '+label;return button;};
      const parametersBack=makeBack('高级');const diagnosticsBack=makeBack('高级');
      const parametersHeading=document.createElement('div');parametersHeading.className='settings-subpage-heading';const parametersTitle=document.createElement('h2');parametersTitle.tabIndex=-1;parametersTitle.textContent='接口参数';const parametersNote=document.createElement('p');parametersNote.textContent='修改后点击底部保存；返回时会保留当前未保存值。';parametersHeading.append(parametersTitle,parametersNote);parametersPage.append(parametersBack,parametersHeading);
      const diagnosticsHeading=document.createElement('div');diagnosticsHeading.className='settings-subpage-heading';const diagnosticsTitle=document.createElement('h2');diagnosticsTitle.tabIndex=-1;diagnosticsTitle.textContent='诊断';const diagnosticsNote=document.createElement('p');diagnosticsNote.textContent='查看当前宿主与属性面板的连接状态。';diagnosticsHeading.append(diagnosticsTitle,diagnosticsNote);diagnosticsPage.append(diagnosticsBack,diagnosticsHeading);
      const appendRow=(target,node)=>{if(!node)return;const row=document.createElement('div');row.className='settings-detail-row';row.append(node);target.append(row);};
      const parameters=group(parametersPage,'服务商路径与附加参数','仅在服务商文档要求时修改。');
      appendRow(parameters,document.getElementById('openai-options'));
      appendRow(parameters,document.getElementById('gemini-options'));
      appendRow(parameters,document.getElementById('textModel')?.closest('.two-columns'));
      const diagnosticsGroup=group(diagnosticsPage,'宿主检查','当前安装状态和检查入口。');
      const panel=document.querySelector('.panel-install');if(panel)appendRow(diagnosticsGroup,panel);
      // One-click new-device environment health check
      const envBox=document.createElement('div');envBox.className='env-check-box';
      const envBtn=document.createElement('button');envBtn.type='button';envBtn.id='env-check-run';envBtn.className='secondary env-check-btn';envBtn.textContent='一键环境体检';
      const envSummary=document.createElement('div');envSummary.id='env-check-summary';envSummary.className='env-check-summary';envSummary.hidden=true;
      const envList=document.createElement('div');envList.id='env-check-list';envList.className='env-check-list';
      envBtn.onclick=async()=>{
        if(!window.aiFillSend)return;
        envBtn.disabled=true;envBtn.textContent='体检中…';envList.replaceChildren();envSummary.hidden=true;
        try{
          const report=await window.aiFillSend('env-check',{});
          envSummary.textContent=(report.summary||'体检完成')+'（'+report.checkedAt+'）';envSummary.hidden=false;
          for(const item of (report.items||[])){
            const row=document.createElement('div');row.className='env-check-item';row.dataset.status=item.status||'ok';
            const titleEl=document.createElement('strong');titleEl.textContent=(item.status==='fail'?'✕ ':item.status==='warn'?'! ':'✓ ')+item.name;
            const detailEl=document.createElement('span');detailEl.textContent=item.detail||'';
            row.append(titleEl,detailEl);envList.append(row);
          }
        }catch(err){envSummary.textContent='体检失败：'+(err?.message||'请求异常');envSummary.hidden=false;}
        finally{envBtn.disabled=false;envBtn.textContent='重新体检';}
      };
      envBox.append(envBtn,envSummary,envList);
      appendRow(diagnosticsGroup,envBox);

      // Custom Skills Workshop & Team Bundle Import/Export in Advanced Home
      const workshopGroup=group(home,'自定义技能工坊与团队配置','保存高频提示词为团队技能，支持一键导出/导入（不含 API 密钥）。');
      const skillListEl=document.createElement('div');skillListEl.id='custom-skills-list';skillListEl.className='custom-skills-list';
      const skillForm=document.createElement('div');skillForm.className='custom-skill-form';
      const skName=document.createElement('input');skName.type='text';skName.id='custom-skill-name';skName.placeholder='技能名称（如：瓶身去杂乱反光）';
      const skDesc=document.createElement('input');skDesc.type='text';skDesc.id='custom-skill-desc';skDesc.placeholder='简短说明（可选）';
      const skCount=document.createElement('select');skCount.id='custom-skill-count';
      for(const n of [1,2,3,4])skCount.append(new Option('默认 '+n+' 张',String(n)));
      skCount.value='2';
      const skPrompt=document.createElement('textarea');skPrompt.id='custom-skill-prompt';skPrompt.rows=2;skPrompt.placeholder='输入核心提示词模板…';
      const skActions=document.createElement('div');skActions.className='custom-skill-actions';
      const skSave=document.createElement('button');skSave.type='button';skSave.id='custom-skill-save';skSave.className='primary';skSave.textContent='保存技能';
      const teamExport=document.createElement('button');teamExport.type='button';teamExport.id='team-config-export';teamExport.className='secondary';teamExport.textContent='导出团队包';
      const teamImport=document.createElement('button');teamImport.type='button';teamImport.id='team-config-import';teamImport.className='secondary';teamImport.textContent='导入团队包';
      const skStatus=document.createElement('div');skStatus.id='custom-skill-status';skStatus.className='custom-skill-status';skStatus.hidden=true;
      const bundleBox=document.createElement('div');bundleBox.id='team-bundle-box';bundleBox.className='team-bundle-box';bundleBox.hidden=true;
      const bundleText=document.createElement('textarea');bundleText.id='team-bundle-text';bundleText.rows=3;bundleText.placeholder='粘贴团队配置 JSON 后点确认导入…';
      const bundleConfirm=document.createElement('button');bundleConfirm.type='button';bundleConfirm.id='team-bundle-confirm';bundleConfirm.className='primary';bundleConfirm.textContent='确认导入';
      bundleBox.append(bundleText,bundleConfirm);
      skActions.append(skSave,teamExport,teamImport);
      skillForm.append(skName,skDesc,skCount,skPrompt,skActions,skStatus,bundleBox);
      workshopGroup.append(skillListEl,skillForm);

      const paintSkills=(list)=>{
        skillListEl.replaceChildren();
        document.dispatchEvent(new CustomEvent('custom-skills-updated',{detail:list||[]}));
        if(!list||!list.length){const empty=document.createElement('p');empty.className='settings-group-note';empty.textContent='暂无自定义技能，可在下方创建或导入团队配置包。';skillListEl.append(empty);return;}
        for(const item of list){
          const row=document.createElement('div');row.className='custom-skill-row';
          const info=document.createElement('div');info.className='custom-skill-info';
          const t=document.createElement('strong');t.textContent=item.name+'（'+item.count+' 张）';
          const d=document.createElement('small');d.textContent=item.description||item.prompt;
          info.append(t,d);
          const del=document.createElement('button');del.type='button';del.className='secondary custom-skill-del';del.textContent='删除';
          del.onclick=async()=>{
            if(!window.aiFillSend)return;
            try{const r=await window.aiFillSend('custom-skills-delete',{id:item.id});paintSkills(r.skills);skStatus.textContent='已删除技能：'+item.name;skStatus.hidden=false;}catch(e){skStatus.textContent=e.message||'删除失败';skStatus.hidden=false;}
          };
          row.append(info,del);skillListEl.append(row);
        }
      };
      const loadWorkshopSkills=async()=>{if(!window.aiFillSend)return;try{const r=await window.aiFillSend('custom-skills-list',{});paintSkills(r.skills);}catch{}};
      document.addEventListener('settings-opened',loadWorkshopSkills);
      skSave.onclick=async()=>{
        if(!window.aiFillSend)return;
        try{
          const r=await window.aiFillSend('custom-skills-save',{name:skName.value,description:skDesc.value,count:skCount.value,prompt:skPrompt.value});
          paintSkills(r.skills);skName.value='';skDesc.value='';skPrompt.value='';
          skStatus.textContent='已保存技能，任务栏「技能」菜单已同步更新';skStatus.hidden=false;
        }catch(e){skStatus.textContent=e.message||'保存失败';skStatus.hidden=false;}
      };
      teamExport.onclick=async()=>{
        if(!window.aiFillSend)return;
        try{
          const r=await window.aiFillSend('team-config-export',{});
          bundleText.value=r.bundleJson||'';bundleBox.hidden=false;bundleConfirm.hidden=true;
          try{await navigator.clipboard.writeText(bundleText.value);skStatus.textContent='已复制团队配置包（不含任何密钥），可直接发给同事导入';}
          catch{skStatus.textContent='已生成团队配置包（不含密钥），请复制下方 JSON';}
          skStatus.hidden=false;
        }catch(e){skStatus.textContent=e.message||'导出失败';skStatus.hidden=false;}
      };
      teamImport.onclick=()=>{bundleText.value='';bundleBox.hidden=false;bundleConfirm.hidden=false;bundleText.focus();};
      bundleConfirm.onclick=async()=>{
        if(!window.aiFillSend)return;
        try{
          const r=await window.aiFillSend('team-config-import',{bundleJson:bundleText.value});
          paintSkills(r.skills);bundleBox.hidden=true;
          skStatus.textContent='导入成功：新增 '+r.addedSkills+' 个、更新 '+r.updatedSkills+' 个技能'+(r.updatedEndpoint?'，已同步团队接口地址':'');skStatus.hidden=false;
        }catch(e){skStatus.textContent=e.message||'导入失败';skStatus.hidden=false;}
      };
      advancedCard.append(home,parametersPage,diagnosticsPage);
      advancedViews={card:advancedCard,home,parameters:parametersPage,diagnostics:diagnosticsPage,parametersLink,diagnosticsLink,parametersBack,diagnosticsBack};
      const showAdvancedView=(view,focusTarget)=>{for(const [name,node] of [['home',home],['parameters',parametersPage],['diagnostics',diagnosticsPage]])node.hidden=name!==view; if(focusTarget)focusTarget.focus({preventScroll:true}); advancedCard.dataset.view=view;};
      parametersLink.onclick=()=>showAdvancedView('parameters',parametersTitle);diagnosticsLink.onclick=()=>showAdvancedView('diagnostics',diagnosticsTitle);parametersBack.onclick=()=>showAdvancedView('home',parametersLink);diagnosticsBack.onclick=()=>showAdvancedView('home',diagnosticsLink);showAdvancedView('home',null);
    }
    const pages=[[],[cardFor('outputDirectory'),cardFor('autostart')],[document.getElementById('plugin-updates')],[advancedCard]].map((cards,i)=>{const page=document.createElement('div');page.className='settings-page';page.id='settings-page-'+i;page.setAttribute('role','tabpanel');for(const card of cards)if(card)page.append(card);form.prepend(page);return page;});
    for(const card of [cardFor('outputDirectory'),cardFor('autostart'),document.getElementById('plugin-updates')])if(card)card.classList.add('settings-compact-card');
    // Keep the familiar form labels but put checkbox text on the left and the
    // switch on the right.  This also applies to the compact startup row.
    for(const label of form.querySelectorAll('label.check')){
      const input=label.querySelector('input'); if(!input || label.dataset.rowReady)continue;
      const copy=document.createElement('span'); copy.className='settings-check-copy';
      for(const node of Array.from(label.childNodes)) if(node!==input) copy.append(node);
      label.replaceChildren(copy,input); label.dataset.rowReady='true';
    }
    const updates=document.getElementById('plugin-updates');
    if(updates && !updates.dataset.grouped){
      const heading=updates.querySelector('.settings-card-heading');
      const versions=updates.querySelector('.updates-versions');
      const checks=updates.querySelector('.updates-checks');
      const actions=updates.querySelector('.updates-actions');
      const progress=updates.querySelector('.updates-progress-row');
      const status=updates.querySelector('#updates-status');
      const error=updates.querySelector('#updates-error');
      const note=updates.querySelector('#updates-install-note');
      const release=updates.querySelector('#updates-release');
      const section=(title,description)=>{const node=document.createElement('section');node.className='settings-update-group';const h=document.createElement('h3');h.textContent=title;node.append(h);if(description){const p=document.createElement('p');p.className='settings-group-note';p.textContent=description;node.append(p);}updates.append(node);return node;};
      const current=section('当前版本','查看已加载版本和可用版本。'); if(versions)current.append(versions);
      const currentActions=document.createElement('div');currentActions.className='updates-inline-actions';
      const preferences=section('更新偏好','控制检查和后台下载行为。'); if(checks)preferences.append(checks);
      const savePreference=actions?.querySelector('#updates-save');if(savePreference)preferences.append(savePreference);
      const checkUpdate=actions?.querySelector('#updates-check');if(checkUpdate)currentActions.append(checkUpdate);
      for(const id of ['updates-download','updates-install','updates-rollback']){const button=actions?.querySelector('#'+id);if(button)currentActions.append(button);}
      current.append(currentActions);
      for(const node of [status,progress,error,note])if(node)current.append(node);
      if(actions)actions.hidden=true;
      const notes=section('版本说明','查看本次发布的变更。'); if(release)notes.append(release);
      if(heading)heading.querySelector('small').textContent='版本、偏好与恢复';
      updates.dataset.grouped='true';
    }
    const connections=pages[0],overview=document.createElement('section'),detail=document.createElement('section');
    overview.className='settings-card settings-provider-overview';detail.className='settings-provider-detail';detail.hidden=true;
    // Usage stats bar inside provider overview
    const usageBar=document.createElement('div');usageBar.id='usage-stats-bar';usageBar.className='usage-stats-bar';usageBar.hidden=true;
    const refreshUsage=async()=>{
      if(!window.aiFillSend)return;
      try{
        const s=await window.aiFillSend('usage-stats',{});
        if(s && typeof s.todayCount==='number'){
          usageBar.textContent='今日生成 '+s.todayCount+' 张'+(s.today4k?'（含 4K '+s.today4k+' 张）':'')+' · 近 7 天 '+s.weekCount+' 张 · 累计 '+s.totalCount+' 张';
          usageBar.hidden=false;
        }
      }catch{}
    };
    document.addEventListener('settings-opened',refreshUsage);
    // API latency ping button right next to baseUrl field
    const baseUrlInput=document.getElementById('baseUrl');
    if(baseUrlInput && !document.getElementById('api-ping-btn')){
      const pingRow=document.createElement('div');pingRow.className='api-ping-row';
      const pingBtn=document.createElement('button');pingBtn.type='button';pingBtn.id='api-ping-btn';pingBtn.className='secondary api-ping-btn';pingBtn.textContent='线路测速';
      const pingResult=document.createElement('span');pingResult.id='api-ping-result';pingResult.className='api-ping-result';
      pingBtn.onclick=async()=>{
        if(!window.aiFillSend)return;
        pingBtn.disabled=true;pingBtn.textContent='测速中…';pingResult.textContent='';pingResult.dataset.grade='';
        try{
          const res=await window.aiFillSend('api-ping',{baseUrl:baseUrlInput.value.trim()});
          if(res && res.ok){
            pingResult.textContent=res.ms+' ms · '+res.grade;
            pingResult.dataset.grade=res.ms<300?'fast':res.ms<800?'ok':'slow';
          }else{
            pingResult.textContent='连接失败：'+(res?.error||'无法访问');
            pingResult.dataset.grade='fail';
          }
        }catch(err){
          pingResult.textContent='测速失败：'+(err?.message||'请求异常');
          pingResult.dataset.grade='fail';
        }finally{pingBtn.disabled=false;pingBtn.textContent='线路测速';}
      };
      pingRow.append(pingBtn,pingResult);
      const urlWrap=baseUrlInput.closest('label')||baseUrlInput.parentElement;
      if(urlWrap)urlWrap.after(pingRow);
    }
    const back=document.createElement('button');back.type='button';back.className='settings-provider-back';back.setAttribute('aria-label','返回模型与连接');back.append('管理平台');
    const title=document.createElement('h2');title.tabIndex=-1;
    const channelMeta=document.createElement('div');channelMeta.className='settings-channel-meta';channelMeta.setAttribute('role','status');
    const channelMetaState=document.createElement('strong');const channelMetaNote=document.createElement('span');
    channelMeta.append(channelMetaState,channelMetaNote);
    detail.append(back,title,channelMeta,...providers.map(provider=>provider.card));connections.append(overview,usageBar,detail);
    let activeEntry=null;
    function showConnection(provider,focus=false,entry=null){
      if(entry)activeEntry=entry;
      overview.hidden=false;detail.hidden=!provider;
      if(provider && activeEntry?.button?.isConnected)activeEntry.button.after(detail);
      else if(!provider)connections.append(detail);
      for(const item of providers)item.card.hidden=item!==provider;
      if(provider){
        const channel=entry?.channel||entry?.id||provider.id;
        const channelTitle=entry?.channel==='dreamina'?'即梦（通过 DES）':entry?.channel==='libtv'?'LibTV（通过 DES）':entry?.title||provider.title;
        title.textContent=channelTitle;
        detail.dataset.channel=channel;
        channelMeta.hidden=false;
        channelMetaState.textContent=entry?.channel==='dreamina'?'即梦模型与 DES 连接':entry?.channel==='libtv'?'LibTV 模型与 DES 连接':provider.title;
        channelMetaNote.textContent=entry?.channel==='libtv'?'仅显示 LibTV 自身连接状态；DES 总连接不会代替它。':entry?.channel==='dreamina'?'模型目录与能力来自即梦通道；DES 只负责接入。':entry?.id==='flowith'?'独立账号与模型目录，不固定画布。':'接口地址、模型和请求参数。';
        provider.card.dataset.channel=channel;
        const stateLine=provider.card.querySelector('#des-state');
        if(stateLine)stateLine.hidden=!!entry?.channel;
        const heading=provider.card.querySelector('.settings-card-heading>span');
        if(heading)heading.textContent=entry?.channel==='dreamina'?'即梦 · DesignFlow':entry?.channel==='libtv'?'LibTV · DesignFlow':provider.title;
        document.dispatchEvent(new CustomEvent('settings-channel-detail',{detail:{channel,entry}}));
      }else{
        detail.removeAttribute('data-channel');channelMeta.hidden=true;
        for(const item of providers){item.card.removeAttribute('data-channel');const stateLine=item.card.querySelector('#des-state');if(stateLine)stateLine.hidden=false;}
        document.dispatchEvent(new CustomEvent('settings-channel-detail',{detail:{channel:null}}));
      }
      if(provider)activeEntry?.button?.scrollIntoView({block:"nearest"});
      if(focus)(provider?title:activeEntry?.button)?.focus({preventScroll:true});
      for(const item of overviewEntries)item.button.setAttribute('aria-expanded',String(!!provider&&item===activeEntry));
    }
    back.onclick=()=>showConnection(null,true);
    for(const entry of overviewEntries){
      const provider=providers.find(item=>item.id===entry.provider);const button=document.createElement('button');button.type='button';button.id='settings-provider-'+entry.id;button.className='settings-provider-row';entry.button=button;
      const label=document.createElement('strong');label.textContent=entry.title;
      const description=document.createElement('span');description.textContent=entry.description;
      const chevron=document.createElement('i');chevron.className='channel-chevron';chevron.setAttribute('aria-hidden','true');
      button.append(label,description,chevron);overview.append(button);button.onclick=()=>showConnection(button.getAttribute('aria-expanded')==='true'?null:provider,true,entry);
    }
    document.addEventListener('channel-catalog-state',()=>{
      for(const entry of overviewEntries){
        const provider=providers.find(item=>item.id===entry.provider);
        if(entry.id==='cloud'){
          const configured=!!document.getElementById('baseUrl').value.trim()&&!!document.getElementById('imageModel').value.trim();
          entry.button.querySelector('span').textContent=configured?'已配置':'待配置';
          continue;
        }
        const service=provider.id==='des'?window.aiFillDesignFlow:window.aiFillFlowith;
        if(!service)continue;
        const state=service.connectionState();
        const substate=entry.channel?state.providers?.[entry.channel]:null;
        const activeCh=window.aiFillChannelBridge?.settings?.()?.generationChannel||'api';
        const isActiveCh=(entry.id==='flowith'&&activeCh==='flowith')||(entry.channel&&activeCh==='designflow');
        if(entry.channel&&state.phase==='ready'){
          const negative=substate?.authenticated===false||substate?.available===false||substate?.connected===false;
          const connected=!negative&&substate?.connected===true;
          entry.button.querySelector('span').textContent=negative?'未连接':connected?'已连接':'连接待确认';
          entry.button.dataset.connection=negative?'disconnected':connected?'connected':'unknown';
          entry.button.dataset.unlinked=String(!connected&&!isActiveCh);continue;
        }
        const linked=substate?.connected===true||(state.phase==='ready'&&!entry.channel);
        entry.button.querySelector('span').textContent=substate?.connected===false?'未连接':substate?.connected===true?'已连接':state.phase==='ready'?(state.text||'已读取目录'):state.phase==='error'?'检查失败':state.phase==='disconnected'?'未连接':entry.description;
        entry.button.dataset.connection=substate?.connected===false?'disconnected':substate?.connected===true?'connected':state.phase;
        entry.button.dataset.unlinked=String(!linked&&!isActiveCh);
      }
      document.dispatchEvent(new Event('provider-visibility-sync'));
    });
    for(const id of ['baseUrl','imageModel'])document.getElementById(id).addEventListener('input',()=>document.dispatchEvent(new Event('channel-catalog-state')));
    window.apiProfiles=window.createApiProfiles({overview,detail,overviewEntries,showConnection,form});
    showConnection(null);
    const byId=id=>document.getElementById(id);
    const heading=settings.querySelector('.settings-heading'),headingTitle=heading.querySelector('h1');
    const home=document.createElement('nav');home.id='preferences-home';home.setAttribute('aria-label','设置分组');
    const previous=document.createElement('button');previous.type='button';previous.id='preferences-back';previous.textContent='‹  设置';heading.prepend(previous);
    const appearance=document.createElement('div');appearance.className='settings-page';appearance.id='settings-page-4';pages.push(appearance);form.prepend(appearance);
    const themes=['dark','light'].map((mode,i)=>{
      const b=document.createElement('button');b.type='button';b.dataset.appearance=mode;
      b.innerHTML=`<span class="sample-bar" aria-hidden="true">
        <span class="sample-prompt"><span>保留金属质感，</span>背景改为浅灰</span>
        <span class="sample-tools"><span class="sample-model">Banana 3</span><span class="sample-params">2K · 1 张</span><span class="sample-action">生成</span></span>
      </span><span class="sample-label"><svg aria-hidden="true" width="16" height="16" viewBox="0 0 16 16"><circle cx="8" cy="8" r="7.25"/><path d="M4.6 8.2 7 10.6l4.5-5"/></svg>${i?'浅色':'深色'}</span>`;
      b.onclick=()=>{if(root.dataset.theme!==mode)theme.click();};appearance.append(b);return b;
    });
    const names=['管理平台','结果保存目录','插件更新','高级参数','外观'];
    const rows=names.map((name,i)=>{
      const b=document.createElement('button');b.type='button';b.id='settings-tab-'+i;b.setAttribute('aria-controls',pages[i].id);
      b.append(name,document.createElement('span'));b.onclick=()=>selectPage(pages[i].hidden?i:-1);pages[i].setAttribute('role','region');pages[i].setAttribute('aria-label',name);return b;
    });
    const startup=cardFor('autostart');startup.id='preferences-startup';
    const rest=document.createElement('label');rest.id='rest-option';rest.innerHTML='离开任务栏后自动收缩<input type="checkbox" id="auto-rest" checked>';
    home.append(rows[0],rows[4],rows[1],startup,rest,rows[2],rows[3]);
    form.prepend(home);rows.forEach((row,i)=>row.after(pages[i]));
    function updateHome(){
      const label=(i,text)=>{rows[i].lastChild.textContent=text;rows[i].lastChild.title=text;};
      label(0,overview.querySelectorAll('.settings-provider-row').length+' 个平台');
      label(1,byId('outputDirectory').value.trim()||'默认文件夹');label(2,byId('updates-current').textContent);
      label(4,root.dataset.theme==='light'?'浅色':'深色');
      for(const b of themes)b.setAttribute('aria-pressed',String(root.dataset.theme===b.dataset.appearance));
    }
    new MutationObserver(updateHome).observe(root,{attributes:true,attributeFilter:['data-theme']});
    new MutationObserver(updateHome).observe(byId('updates-current'),{childList:true,subtree:true,characterData:true});
    function selectPage(i){
      pages.forEach((p,n)=>{p.hidden=n!==i;rows[n].setAttribute('aria-expanded',String(n===i));});home.hidden=false;previous.hidden=i<0;
      settings.dataset.section=i<0?'home':String(i);headingTitle.textContent='设置';
      if(i===3&&advancedViews){for(const [name,node] of [['home',advancedViews.home],['parameters',advancedViews.parameters],['diagnostics',advancedViews.diagnostics]])node.hidden=name!=='home';advancedViews.card.dataset.view='home';}
      updateHome();
      if(i>=0){rows[i].scrollIntoView({block:'nearest'});if(!reduced.matches)pages[i].animate([{opacity:.25,transform:'translateY(-5px)'},{opacity:1,transform:'none'}],{duration:240,easing:'ease-out'});}
      else settings.scrollTop=workspace.scrollTop=form.scrollTop=0;
    }
    previous.onclick=()=>{const row=rows[Number(settings.dataset.section)];selectPage(-1);row?.focus({preventScroll:true});};
    heading.after(workspace);workspace.append(form);form.prepend(home);selectPage(-1);
    window.recastSettingsHome=()=>selectPage(-1);
    form.addEventListener('invalid',event=>{
      const index=pages.findIndex(page=>page.contains(event.target));
      if(index<0)return;
      selectPage(index);
      if(index===0)showConnection(providers.find(provider=>provider.card.contains(event.target)));
    },true);
  }
  for(const group of document.querySelectorAll('.composer-segments,.settings-nav')){
    group.classList.add('sliding-selection');let frame=0;
    const update=()=>{
      frame=0;const active=group.querySelector('button[aria-pressed=true],button[aria-current=true]');
      if(!active||!group.offsetWidth||!active.offsetWidth)return;
      // Local offsets are independent of the popover's opening transform.
      for(const [key,value] of Object.entries({x:active.offsetLeft,y:active.offsetTop,width:active.offsetWidth,height:active.offsetHeight}))group.style.setProperty('--lens-'+key,value+'px');
    };
    const schedule=()=>{if(!frame)frame=requestAnimationFrame(update);};
    new MutationObserver(schedule).observe(group,{subtree:true,attributes:true,attributeFilter:['aria-pressed','aria-current']});
    new ResizeObserver(schedule).observe(group);schedule();
  }
  // A visible way back to the newest reply; never pull the reader down while
  // they are inspecting an earlier message.
  const log=document.getElementById('messages');
  if(log){
    const jump=document.createElement('button');jump.className='chat-jump';jump.type='button';jump.hidden=true;jump.title='回到最新回复';jump.setAttribute('aria-label',jump.title);icon(jump,'down');
    const content=document.getElementById('creation-content');
    let scroller=log;
    if(content){scroller=content;content.append(jump);}
    else {const wrap=document.createElement('div');wrap.style.position='relative';wrap.style.display='flex';wrap.style.flex='1';wrap.style.minHeight='0';log.before(wrap);wrap.append(log,jump);}
    const update=()=>{jump.hidden=scroller.scrollHeight-scroller.scrollTop-scroller.clientHeight<120;};
    scroller.addEventListener('scroll',update,{passive:true});new ResizeObserver(update).observe(scroller);
    jump.onclick=()=>{scroller.scrollTo({top:scroller.scrollHeight,behavior:reduced.matches?'instant':'smooth'});};
    new MutationObserver(update).observe(log,{childList:true,subtree:true,characterData:true});
  }
})();
