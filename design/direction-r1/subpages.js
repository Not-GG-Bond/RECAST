'use strict';
// R1 secondary-surface review. Everything below mutates this page's sample state only.
(() => {
  const $=id=>document.getElementById(id),all=(q,root=document)=>[...root.querySelectorAll(q)],D=directionReview,L=reviewLayers;
  const escape=s=>String(s).replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
  const action=(id,label,extra='')=>`<button type="button" class="quiet" id="${id}" ${extra}>${label}</button>`;
  const field=(id,value='',placeholder='')=>`<input id="${id}" type="text" value="${escape(value)}" placeholder="${escape(placeholder)}" autocomplete="off">`;
  const select=(id,values,label)=>`<select id="${id}" aria-label="${label}">${values.map(v=>`<option value="${escape(Array.isArray(v)?v[0]:v)}">${escape(Array.isArray(v)?v[1]:v)}</option>`).join('')}</select>`;
  const toggle=(id,label,on=false)=>`<button id="${id}" class="switch" role="switch" aria-label="${label}" aria-checked="${on}"></button>`;
  const row=(title,note,control)=>`<div class="setting-row"><div><strong>${title}</strong>${note?`<small>${note}</small>`:''}</div><div class="row-actions">${control}</div></div>`;
  const group=(title,body)=>`<section class="settings-section"><h2>${title}</h2><div class="setting-rows">${body}</div></section>`;
  const notice=(message,error=false)=>`<div class="inline-feedback${error?' error':''}" role="status">${message}</div>`;
  const seen=new Set(),events=[];let setting='connections';
  const settingsDrafts=new Map();
  function rememberSettings(){
    const root=$('settings-content');if(root.dataset.draftPage!==setting)return;
    const values={};all('input[id],textarea[id],select[id],[role=switch][id]',root).forEach(e=>{values[e.id]=e.getAttribute('role')==='switch'?e.getAttribute('aria-checked'):e.value;});
    settingsDrafts.set(setting,values);
  }
  function renderSettings(page,html){
    rememberSettings();setting=page;const root=$('settings-content');root.dataset.draftPage=page;root.innerHTML=html;
    const category=['advanced','parameters','diagnostics'].includes(page)?'advanced':['save','updates'].includes(page)?page:'connections';
    all('[data-setting]').forEach(b=>b.setAttribute('aria-current',b.dataset.setting===category?'page':'false'));
    for(const [id,value] of Object.entries(settingsDrafts.get(page)||{})){const e=$(id);if(!e||!root.contains(e))continue;if(e.getAttribute('role')==='switch')e.setAttribute('aria-checked',value);else e.value=value;}
    root.scrollTop=0;
  }
  for(const event of ['input','change'])$('settings-content').addEventListener(event,rememberSettings);
  function mark(route){seen.add(route);events.push({route,at:performance.now()});}
  function bind(id,fn){if($(id))$(id).onclick=fn;}
  function renderActions(root){all('.switch',root).forEach(b=>b.onclick=()=>{b.setAttribute('aria-checked',String(b.getAttribute('aria-checked')!=='true'));rememberSettings();});reviewSelect.scan();}
  const surface=document.createElement('section');surface.id='secondary-menu';surface.className='popover subpage-popover';surface.hidden=true;surface.setAttribute('role','dialog');document.body.append(surface);
  const scrim=document.createElement('div');scrim.id='review-dialog';scrim.className='dialog-scrim';scrim.hidden=true;scrim.setAttribute('role','dialog');scrim.setAttribute('aria-modal','true');scrim.setAttribute('aria-labelledby','review-dialog-title');document.body.append(scrim);
  function pop(title,body,anchor,route){L.closeAll(false);surface.innerHTML=`<header><span>${title}</span><button class="icon" id="secondary-close" aria-label="关闭${title}">${D.icon('close')}</button></header>${body}`;surface.setAttribute('aria-label',title);L.open(surface,anchor);bind('secondary-close',()=>L.close());mark(route);return surface;}
  function dialog(title,body,commit='保存',onCommit,anchor=document.activeElement){
    scrim.innerHTML=`<form class="review-dialog"><h2 id="review-dialog-title">${title}</h2>${body}<div class="dialog-actions">${action('dialog-cancel','取消')}<button type="submit" id="dialog-confirm" class="primary">${commit}</button></div></form>`;
    L.open(scrim,anchor,{modal:true});bind('dialog-cancel',()=>L.close());scrim.querySelector('form').onsubmit=e=>{e.preventDefault();if(onCommit?.()===false)return;L.close();};
  }
  function back(title='模型与连接'){return `<button class="breadcrumb" id="settings-back">${D.icon('back')}${title}</button>`;}
  const modelsFor=k=>reviewCatalogue.filter(m=>m.channel===k);
  function modelCount(k){return modelsFor(k).length;}
  function settings(page){
    L.closeAll(false);all('[data-setting]').forEach(b=>b.setAttribute('aria-current',String(b.dataset.setting===page)==='true'?'page':'false'));
    let title='',description='',body='';
    if(page==='connections'){
      title='模型与连接';description='模型按实际渠道分组，连接只配置一次。';
      body=group('通过 DesignFlow',row('即梦',`${modelCount('dreamina')} 个模型`,action('detail-dreamina','详情 <i class="chevron right"></i>'))+row('LibTV','尚未连接',action('detail-libtv','详情 <i class="chevron right"></i>'))+row('DES 模型',`${modelCount('api')} 个模型`,action('detail-api','详情 <i class="chevron right"></i>')))+group('独立渠道',row('Flowith',`${modelCount('flowith')} 个模型 · 使用已绑定账号`,action('detail-flowith','详情 <i class="chevron right"></i>')))+notice('目录与权益是读取快照；这里的操作只改变隔离预览，不连接或修改账号。');
    }else if(page==='save'){
      title='保存与启动';description='保存位置和随 Photoshop 启动。';
      body=group('图片保存',row('保存生成结果','保持接口返回的原尺寸图片',toggle('save-results','保存生成结果',true))+row('结果目录','新图片使用此目录',field('result-directory','D:\\PS生成插件缓存文件'))+row('选择位置','已有图片保留在原位置',action('directory-choose','选择文件夹…')+action('directory-reset','默认')))+group('启动',row('跟随 Photoshop 启动','下次启动 Photoshop 时生效',toggle('autostart','跟随 Photoshop 启动',true)))+notice('预览不打开系统文件夹选择器，也不更改真实保存位置。');
    }else if(page==='updates'){
      title='更新';description='当前安装保持不变，更新由你手动确认。';
      body=group('当前版本',row('AI Fill 0.3.108','已安装版 · 本页未覆盖安装',action('update-check','检查更新'))+row('版本说明','本次为 R1 独立方向预览',action('release-notes','查看…')))+group('更新偏好',row('自动检查更新','发现新版后提醒',toggle('auto-check','自动检查更新',true))+row('后台下载','下载完成后仍需手动安装',toggle('auto-download','后台下载')))+group('安装与恢复',row('安装更新','此预览没有安装包',action('update-install','安装…','disabled'))+row('回退上一版','此预览没有回退包',action('update-rollback','回退…','disabled')))+`<div id="update-feedback"></div>`;
    }else{
      title='高级';description='不常用的参数和诊断集中在这里。';
      body=group('编辑与回填',row('向接口发送选区蒙版','仅对支持该参数的渠道生效',toggle('send-mask','发送选区蒙版',true))+row('调色预设','只影响新生成的结果',select('color-setting',[['none','关闭'],['user-color-20261027-v1','我的调色预设']],'调色预设'))+row('使用文本模型理解要求','直接生图前的原有辅助能力',toggle('refine-setting','使用文本模型理解',true)))+group('接口参数',row('额外请求参数','编辑路径、文本模型与 JSON',action('advanced-parameters','编辑…')))+group('诊断',row('连接与任务状态','查看状态，恢复原任务',action('diagnostics','查看…'))+row('PS 属性面板','检查扩展是否加载',action('panel-check','重新检查')))+notice('桌面文件选择、PS 原生面板及 DES 官方页面属于外部界面。本轮只调整插件自己的控件。');
    }
    renderSettings(page,`<h1>${title}</h1><p class="page-note">${description}</p>${body}`);
    for(const k of ['dreamina','libtv','api','flowith'])bind('detail-'+k,()=>detail(k));
    bind('directory-reset',()=>{$('result-directory').value='';rememberSettings();});bind('directory-choose',()=>dialog('结果保存目录',`<p>预览仅演示路径输入，不读取或创建目录。</p><label for="directory-value">文件夹路径</label>${field('directory-value',$('result-directory').value)}`,'采用此路径',()=>{$('result-directory').value=$('directory-value').value;rememberSettings();}));
    bind('update-check',()=>{$('update-feedback').innerHTML=notice('预览无法检查正式更新。当前安装版与个人数据保持原样。');});
    bind('release-notes',()=>dialog('版本说明','<p>R1：统一任务栏、子页、弹出菜单和状态。此处为隔离预览，尚未安装。</p>','知道了'));
    bind('advanced-parameters',()=>parameters());bind('diagnostics',()=>diagnostics());bind('panel-check',()=>D.toast('隔离预览没有 PS 宿主：属性扩展实机检查待验。'));
    renderActions($('settings-content'));mark('settings-'+page);
  }
  function detail(channel){
    L.closeAll(false);const titles={dreamina:'即梦',libtv:'LibTV',api:'DES 模型',flowith:'Flowith'};
    let body='';
    if(channel==='flowith'){
      body=group('账号连接',row('本机账号服务','沿用既有账号绑定，不固定画布',action('provider-check','重新检查'))+row('连接账号','在真实插件中通过官方工具连接',action('provider-login','连接…')))+group('生成选项',row('默认模型','由任务栏同步',select('provider-model',modelsFor(channel).map(m=>[m.id,m.title]),'Flowith 默认模型'))+row('画幅比例','可在任务栏临时修改',select('provider-ratio',['自动',...modelsFor(channel)[0].capabilities.supportedAspectRatios],'Flowith 画幅比例'))+row('输出尺寸','以返回的实际尺寸为准',select('provider-size',['1K','2K','4K'],'Flowith 输出尺寸')))+group('免费保护',row('当前账号已确认候选','Nano Banana 2、GPT Image 2、Seedream 5.0 Flash',action('free-capabilities','查看条件'))+row('允许积分','预览不会赋予真实消费授权',toggle('provider-paid','允许积分',false)))+group('任务恢复',row('可恢复任务','只查询原任务，不重复提交',action('recover-jobs','查看…')));
    }else{
      body=group('DES 连接',row('读取状态','本次只读检查已恢复；桌面端 0.7.23',action('provider-check','重新检查'))+row('选择程序','真实插件可选择 DesignFlow 程序',action('provider-path','选择…')))+group('任务选项',row('任务画布','自动使用唯一在线画布',select('provider-canvas',[['','唯一在线画布（自动）'],['sample-online','在线画布（示例）'],['sample-offline','所选画布当前离线（示例）']],'DES 任务画布'))+row('画幅比例','跟随画面或按模型能力选择',select('provider-ratio',['自动','1:1','3:4','4:3','16:9','9:16'],'DES 画幅比例')))+group('模型',row('可用目录',`${modelCount(channel)} 个模型`,action('provider-models','查看模型')))+group('任务恢复',row('可恢复任务','只恢复查询，不创建新任务',action('recover-jobs','查看…')))+notice(channel==='libtv'?'LibTV 当前未连接，免费权益未确认。':channel==='dreamina'?'“仅免费”只拦截非零报价；尚未证明已选择畅用模式，不能把估价 0 当作免费。':'DES API 的价格预检存在未知项，免费能力保持待确认。');
    }
    renderSettings('detail-'+channel,back()+`<h1>${titles[channel]}</h1><p class="page-note">${channel==='flowith'?'独立接入':'通过 DesignFlow'} · 本页操作仅用于预览</p>${body}<div id="provider-feedback"></div>`);
    bind('settings-back',()=>settings('connections'));bind('provider-check',()=>$('provider-feedback').innerHTML=notice('预览仅重放已读取的目录快照，没有发起真实连接。'));
    bind('provider-login',()=>dialog('连接 Flowith','<p>正式插件使用原有账号授权流程；独立预览不会登录、退出或改绑账号。</p>','知道了'));
    bind('provider-path',()=>dialog('选择 DesignFlow 程序',`<p>此处只演示路径字段，不启动程序。</p><label for="program-path">程序路径</label>${field('program-path','D:\\画布\\designflow.exe')}`,'采用'));
    bind('provider-models',()=>{D.show('taskbar');D.setMenu(true);$('model-search').value=channel==='dreamina'?'即梦':channel==='libtv'?'LibTV':'DES';$('model-search').dispatchEvent(new Event('input'));});
    bind('free-capabilities',freeTable);bind('recover-jobs',()=>jobs(channel));
    if(channel==='flowith'){
      const model=$('provider-model'),draft=settingsDrafts.get('detail-flowith')||{};model.value=draft['provider-model']||(D.selected.channel==='flowith'?D.selected.id:'gemini-3.1-flash-image');
      const limits=(restore=false)=>{const cap=modelsFor('flowith').find(m=>m.id===model.value).capabilities;for(const [id,values] of [['provider-size',cap.supportedImageSizes],['provider-ratio',['自动',...cap.supportedAspectRatios]]]){const input=$(id),old=restore&&draft[id]!==undefined?draft[id]:input.value;input.replaceChildren(...values.map(v=>new Option(v,v)));if(values.includes(old))input.value=old;}};
      model.onchange=()=>limits();limits(true);
    }
    renderActions($('settings-content'));mark('settings-detail-'+channel);
  }
  function freeTable(){
    const titles={flowith:'独立 Flowith',dreamina:'即梦 · DES',api:'DES 模型',libtv:'LibTV · DES'};
    const rank={supported:0,unknown:1,unsupported:2};const ordered=[...reviewCatalogue].sort((a,b)=>(rank[a.freeMode?.state]??1)-(rank[b.freeMode?.state]??1));
    const rows=ordered.map(m=>{const f=m.freeMode||{state:'unknown'},supported=f.state==='supported';return `<tr data-free-channel="${escape(m.channel)}" data-free-model="${escape(m.id)}"><td>${titles[m.channel]}<br><strong>${escape(m.title)}</strong></td><td><span class="capability-state ${supported?'confirmed':''}">${supported?'无限通道预检通过':f.state==='unsupported'?'当前账号不支持':'待确认'}</span>${supported?`<small>参数试检：${f.sizes.map(escape).join(' / ')} · 0 / 2 张参考<br>文生图、参考改图；选区和扩图经插件合成<br>每次发送仍须权益与队列预检</small>`:`<small>${escape(f.reason||'未取得此模型的明确免费路径，不开启免费提交。')}</small>`}</td></tr>`;}).join('');
    renderSettings('free-capabilities',back('Flowith')+`<h1>免费能力</h1><p class="page-note">${reviewCatalogue.length} 个模型逐项列出 · 未提交新图</p><table class="free-table"><thead><tr><th>渠道 / 模型</th><th>条件与状态</th></tr></thead><tbody>${rows}<tr><td>LibTV · DES</td><td><span class="capability-state">未连接</span><small>连接后才能读取模型与权益。</small></td></tr></tbody></table>`+notice('尺寸及参考图仅完成参数 dry-run；它不证明该次免费。预检通过也不等于已完成新实图验证。'));
    bind('settings-back',()=>detail('flowith'));mark('settings-free-capabilities');
  }
  function parameters(){
    renderSettings('parameters',`<button class="breadcrumb" id="advanced-back">${D.icon('back')}高级</button><h1>接口参数</h1><p class="page-note">只修改本页示例，不写入真实配置。</p>`+group('图片接口',row('接口格式','由模型渠道决定',select('protocol-setting',[['gemini','Gemini 官方格式'],['openai','GPT 官方格式']],'接口格式'))+row('GPT 编辑路径','原有接口配置',field('edit-path','/images/edits'))+row('Gemini 路径','保留模型占位符',field('gemini-path','/v1beta/models/{model}:generateContent')))+`<section class="settings-section"><h2>附加参数 · JSON</h2><textarea id="extra-json" aria-label="附加参数 JSON" spellcheck="false">{}</textarea><div id="json-feedback"></div></section>`+group('文本模型',row('看图文本模型 ID','留空沿用现有默认',field('text-model','','可选'))+row('文本接口路径','原有接口配置',field('text-path','/chat/completions')))+`<div class="settings-subfooter">${action('validate-json','检查 JSON')}</div>`);
    bind('advanced-back',()=>settings('advanced'));bind('validate-json',()=>{try{const v=JSON.parse($('extra-json').value);if(!v||Array.isArray(v)||typeof v!=='object')throw Error();$('json-feedback').innerHTML=notice('格式有效 · 未写入真实配置');}catch{$('json-feedback').innerHTML=notice('请输入有效的 JSON 对象。',true);}});renderActions($('settings-content'));mark('settings-parameters');
  }
  function diagnostics(){
    renderSettings('diagnostics',`<button class="breadcrumb" id="advanced-back">${D.icon('back')}高级</button><h1>诊断</h1><p class="page-note">隔离预览没有宿主回填记录。</p>`+group('实际边界',row('Photoshop 宿主','未连接','<span class="state">待实机</span>')+row('生成提交','本轮只读核查','<span class="state">0 次</span>')+row('模型目录','来自真实只读快照','<span class="state">已读取</span>'))+notice('此处不会调用回填、重启、安装或自动收费。'));bind('advanced-back',()=>settings('advanced'));mark('settings-diagnostics');
  }
  function jobs(channel){pop('可恢复任务',`<div class="empty-content">${D.icon('layers')}<strong>暂无预览任务</strong><p>真实插件只恢复原请求的查询，不会重新提交或扣积分。</p></div>`, $('recover-jobs')||$('settings-open'),'settings-jobs-'+channel);}
  all('[data-setting]').forEach(b=>b.onclick=()=>settings(b.dataset.setting));
  bind('settings-open',()=>{D.show('settings');settings('connections');});
  bind('save-settings',()=>{
    rememberSettings();const draft=settingsDrafts.get('parameters');
    if(draft){try{const value=JSON.parse(draft['extra-json']);if(!value||Array.isArray(value)||typeof value!=='object')throw Error();}catch{parameters();$('json-feedback').innerHTML=notice('请输入有效的 JSON 对象，草稿已保留。',true);$('save-status').textContent='未保存 · 请检查附加参数';$('extra-json').focus();return;}}
    $('save-status').textContent='已保存在当前预览 · 未写入插件';
  });
  // Existing generation choices now share one popup system, including nested selects.
  $('options').insertAdjacentHTML('beforeend',`<div class="option-row"><label for="color-choice">调色</label>${select('color-choice',[['none','关闭'],['user-color-20261027-v1','我的预设']],'生成调色预设')}</div>`);
  $('mode').onclick=()=>{
    const body=['direct','codex'].map((m,i)=>`<button class="menu-action" data-prompt-mode="${m}">${D.icon(i?'spark':'image')}<span>${i?'智能生图':'直接生图'}</span></button>`).join('')+'<div class="separator"></div>'+select('generation-method',[['auto','自动识别'],['fill','选区修改'],['expand','扩图补白']],'生成方式')+'<p class="description">智能生图复用对话所选的模型与推理强度。</p>';
    const root=pop('生图方式',body,$('mode'),'taskbar-mode');renderActions(root);all('[data-prompt-mode]',root).forEach(b=>b.onclick=()=>{$('mode').querySelector('span').textContent=b.dataset.promptMode==='codex'?'智能生图':'直接生图';L.close();});
  };
  let taskReferences=[{id:'t1',src:'assets/ref1.png'},{id:'t2',src:'assets/ref2.png'}],chatReferences=[],mentionOwner=null;
  const refs=chat=>chat?chatReferences:taskReferences;
  function refreshRefs(chat=false){
    const target=chat?$('chat-attachments'):document.querySelector('.references');
    target.querySelectorAll('.thumb').forEach(x=>x.remove());
    for(const [i,ref] of refs(chat).entries()){
      const thumb=document.createElement('button');thumb.className='thumb';thumb.dataset.refId=ref.id;thumb.draggable=true;thumb.title='图'+(i+1)+' · 双击查看';thumb.setAttribute('aria-label',thumb.title);thumb.innerHTML=`<img src="${ref.src}" alt="图${i+1}"><b>${i+1}</b><span class="mention" role="button" tabindex="0" aria-label="引用图${i+1}">@</span>`;
      thumb.ondblclick=()=>D.lightbox(ref.src);
      thumb.querySelector('.mention').onclick=e=>{e.stopPropagation();const input=chat?$('chat-input'):$('prompt');input.value+=' 图'+(i+1);input.focus();};
      thumb.ondragstart=e=>{e.dataTransfer.setData('text/x-ai-fill-review-ref',ref.id);};thumb.ondragover=e=>e.preventDefault();thumb.ondrop=e=>{e.preventDefault();const list=refs(chat),from=list.findIndex(x=>x.id===e.dataTransfer.getData('text/x-ai-fill-review-ref'));if(from<0)return;list.splice(i,0,list.splice(from,1)[0]);refreshRefs(chat);};
      target.insertBefore(thumb,target.querySelector('.icon'));
    }
    if(!chat)D.syncFree();
  }
  const refTools=document.querySelector('.references');const existingRefButtons=all('.references>.icon');
  existingRefButtons[0].id='reference-add';existingRefButtons[1].id='reference-current';
  function manageRefs(chat=false){
    const anchor=chat?$('chat-attach'):$('reference-add'),list=refs(chat);
    let body=list.map((r,i)=>`<div class="reference-menu-row"><img src="${r.src}" alt="图${i+1}"><div><strong>图${i+1}</strong><small>拖动缩略图可排序</small></div><button data-move="${i}" aria-label="图${i+1}前移" ${i===0?'disabled':''}>↑</button><button data-remove="${i}" aria-label="删除图${i+1}">${D.icon('close')}</button></div>`).join('');
    body+=`<div class="separator"></div><button class="menu-action" id="reference-sample-add">${D.icon('plus')}加入示例参考图</button><button class="menu-action" id="reference-sample-current">${D.icon('image')}当前画面作为图1</button><p class="description">预览使用已有测试图，不读取剪贴板或 Photoshop。正式插件保留粘贴、拖入和文件选择。</p>`;
    const root=pop('参考图',body,anchor,chat?'chat-attachments':'taskbar-references');
    all('[data-remove]',root).forEach(b=>b.onclick=()=>{list.splice(Number(b.dataset.remove),1);refreshRefs(chat);manageRefs(chat);});
    all('[data-move]',root).forEach(b=>b.onclick=()=>{const i=Number(b.dataset.move);[list[i-1],list[i]]=[list[i],list[i-1]];refreshRefs(chat);manageRefs(chat);});
    bind('reference-sample-add',()=>{list.push({id:'sample-'+Date.now(),src:'assets/ref1.png'});refreshRefs(chat);L.close();});
    bind('reference-sample-current',()=>{list.unshift({id:'current-'+Date.now(),src:'assets/scene.png'});refreshRefs(chat);L.close();});
  }
  bind('reference-add',()=>manageRefs());bind('reference-current',()=>{taskReferences.unshift({id:'current-'+Date.now(),src:'assets/scene.png'});refreshRefs();});
  bind('clear',()=>{$('prompt').value='';taskReferences=[];refreshRefs();});
  function mention(chat=false){
    const list=refs(chat),input=chat?$('chat-input'):$('prompt');mentionOwner=input;
    const body=`<div class="mention-list" role="listbox" aria-label="引用参考图">${list.length?list.map((r,i)=>`<button role="option" aria-selected="${i===0}" data-reference="${i}"><img src="${r.src}" alt=""><span>图${i+1}</span></button>`).join(''):'<p class="description">暂无参考图。先添加图片。</p>'}</div>`;
    const root=pop('引用图像',body,input,chat?'chat-mentions':'taskbar-mentions');
    all('[data-reference]',root).forEach(b=>b.onclick=()=>{const index=Number(b.dataset.reference),start=input.selectionStart;input.setRangeText('图'+(index+1),Math.max(0,start-1),start,'end');L.close();input.focus();});
    let active=0;root.onkeydown=e=>{const items=all('[data-reference]',root);if(e.isComposing||!items.length)return;if(['ArrowDown','ArrowUp'].includes(e.key)){e.preventDefault();active=(active+(e.key==='ArrowDown'?1:-1)+items.length)%items.length;items.forEach((b,i)=>b.setAttribute('aria-selected',String(i===active)));items[active].focus();}if(e.key==='Enter'){e.preventDefault();items[active].click();}};
  }
  for(const [id,chat] of [['prompt',false],['chat-input',true]])$(id).addEventListener('input',e=>{if(!e.isComposing&&$(id).value[$(id).selectionStart-1]==='@')mention(chat);});
  // Conversation-local skills; the selected skill persists after the picker closes.
  const skills=[{id:'stainless',title:'不锈钢质感优化',note:'整理金属反射与拉丝细节'},{id:'lighting',title:'产品氛围重新打光',note:'设计光影与画面重点'},{id:'direction',title:'图片导演',note:'完善图像提示词'}];
  let activeSkill='',manageSkills=false,removedSkills=new Set();
  function skillPicker(chat=true){
    const anchor=chat?$('skill'):$('taskbar-skill');
    const root=pop('Codex 技能',`${field('skill-search','','搜索技能名称或用途…')}<div id="skill-items"></div><div class="separator"></div><button id="skill-manage" class="menu-action">${manageSkills?'完成管理':'添加与移除技能'}</button><p class="description">技能名称为预览样例。选择后在当前对话持续使用；移除只影响菜单，不删除技能文件。</p>`,anchor,manageSkills?'chat-skills-manage':chat?'chat-skills':'taskbar-skills');
    function render(){const query=$('skill-search').value.toLowerCase();$('skill-items').innerHTML=skills.filter(s=>(manageSkills||!removedSkills.has(s.id))&&(s.title+s.note).toLowerCase().includes(query)).map(s=>`<div class="skill-entry"><button class="menu-action ${activeSkill===s.id?'selected':''}" data-skill="${s.id}"><span>${s.title}<small style="display:block;color:var(--secondary)">${s.note}</small></span></button>${manageSkills?`<button class="quiet" data-skill-manage="${s.id}">${removedSkills.has(s.id)?'加入':'移除'}</button>`:''}</div>`).join('')||'<p class="description">没有匹配的技能。</p>';
      all('[data-skill]',root).forEach(b=>b.onclick=()=>{activeSkill=b.dataset.skill;$('session-skill-label').textContent=skills.find(s=>s.id===activeSkill).title;$('session-skill').hidden=false;L.close();});
      all('[data-skill-manage]',root).forEach(b=>b.onclick=()=>{const id=b.dataset.skillManage;removedSkills.has(id)?removedSkills.delete(id):removedSkills.add(id);render();});}
    $('skill-search').className='search';$('skill-search').oninput=render;bind('skill-manage',()=>{manageSkills=!manageSkills;skillPicker(chat);});render();
  }
  const skillButton=document.createElement('button');skillButton.id='taskbar-skill';skillButton.className='icon';skillButton.title='技能';skillButton.setAttribute('aria-label','选择技能');skillButton.innerHTML=D.icon('spark');refTools.append(skillButton);skillButton.onclick=()=>skillPicker(false);
  $('chat-input').insertAdjacentHTML('beforebegin','<div id="session-skill" class="skill-session" hidden><span id="session-skill-label"></span><button id="skill-session-clear" aria-label="移除当前对话技能">×</button></div><div class="chat-attachment-row" id="chat-attachments"></div>');
  bind('skill-session-clear',()=>{activeSkill='';$('session-skill').hidden=true;});bind('skill',()=>{manageSkills=false;skillPicker(true);});
  document.querySelector('.chat-controls .icon').id='chat-attach';bind('chat-attach',()=>manageRefs(true));
  // Model dropdown inside reasoning popup is also a custom, independently dismissible child.
  $('reasoning-menu').innerHTML=`<strong>模型与推理</strong>${select('chat-model-choice',['gpt-6.1-sol','gpt-6.2-sol','gpt-6.2-astra'],'Codex 模型')}<div id="efforts" class="effort-options"><button>Low</button><button>Medium</button><button>High</button><button aria-pressed="true">Max</button></div><div class="separator"></div><button class="quiet" id="effort-reset">恢复默认</button><p class="description">可选模型是预览样例，正式插件读取本机 Codex 实际目录。</p>`;
  let effort='Max';function syncEffort(){all('#efforts button').forEach(b=>b.setAttribute('aria-pressed',String(b.textContent===effort)));$('reasoning').innerHTML=`${escape($('chat-model-choice').value)} <span>${effort}</span><i class="chevron"></i>`;}
  all('#efforts button').forEach(b=>b.onclick=()=>{effort=b.textContent;syncEffort();});$('chat-model-choice').onchange=syncEffort;bind('effort-reset',()=>{effort='Max';syncEffort();});
  // History actions, rename dialog, trash and undo share the same surface language.
  const baseMessages=$('messages').innerHTML;let history=[{id:'one',title:'不锈钢质感优化',note:'保留结构，改善反射',html:baseMessages,skill:''},{id:'two',title:'厨房场景扩图',note:'延续原有空间与光线',html:baseMessages,skill:''},{id:'three',title:'产品布光方向',note:'拉丝金属的柔光布置',html:baseMessages,skill:''}],trash=[],current='one',lastRemoved=null;
  const sidebar=document.querySelector('.chat-sidebar');const nav=document.createElement('nav');nav.id='review-history';nav.setAttribute('aria-label','历史对话');sidebar.querySelectorAll('.section-label,.conversation').forEach(n=>n.remove());sidebar.insertBefore(nav,sidebar.querySelector('footer'));
  const bottom=document.createElement('div');bottom.className='sidebar-bottom';bottom.innerHTML=`<button id="history-trash">${D.icon('clear')}最近删除 <span id="trash-count"></span></button><button id="chat-connect">${D.icon('connection')}连接设置</button>`;sidebar.insertBefore(bottom,sidebar.querySelector('footer'));
  function stash(){const item=history.find(h=>h.id===current);if(item){item.html=$('messages').innerHTML;item.skill=activeSkill;item.draft=$('chat-input').value;item.caret=[$('chat-input').selectionStart,$('chat-input').selectionEnd];item.references=chatReferences.map(r=>({...r}));item.scroll=$('messages').scrollTop;}}
  function chooseConversation(id){stash();L.closeAll(false);current=id;const h=history.find(x=>x.id===id);$('chat-title').textContent=h?.title||'新对话';$('messages').innerHTML=h?.html||'<div class="empty-content"><strong>有什么想法？</strong><p>聊聊画面，或拖入参考图完善提示词。</p></div>';activeSkill=h?.skill||'';$('session-skill').hidden=!activeSkill;if(activeSkill)$('session-skill-label').textContent=skills.find(s=>s.id===activeSkill)?.title||activeSkill;chatReferences=(h?.references||[]).map(r=>({...r}));refreshRefs(true);$('chat-input').value=h?.draft||'';if(h?.caret)$('chat-input').setSelectionRange(...h.caret);$('messages').scrollTop=h?.scroll||0;renderHistory();messageActions();}
  function renderHistory(){const query=$('chat-search').value.toLowerCase();nav.innerHTML=history.filter(h=>h.title.toLowerCase().includes(query)).map(h=>`<div class="conversation ${h.id===current?'selected':''}" role="button" tabindex="0" data-conversation="${h.id}"><strong>${escape(h.title)}</strong><span>${h.note}</span><button class="history-more" data-more="${h.id}" aria-label="管理${escape(h.title)}">⋯</button></div>`).join('')||'<p class="preview-status">没有匹配的对话。</p>';
    all('[data-conversation]',nav).forEach(b=>{b.onclick=()=>chooseConversation(b.dataset.conversation);b.onkeydown=e=>{if(e.target===b&&e.key==='Enter')chooseConversation(b.dataset.conversation);};});all('[data-more]',nav).forEach(b=>b.onclick=e=>{e.stopPropagation();historyMenu(b.dataset.more,b);});$('trash-count').textContent=trash.length?' '+trash.length:'';
  }
  function historyMenu(id,anchor){pop('管理对话',`<button class="menu-action" id="history-rename">重命名</button><button class="menu-action danger" id="history-remove">移到最近删除</button>`,anchor,'chat-history-menu');
    bind('history-rename',()=>{L.close(false);const h=history.find(x=>x.id===id);dialog('重命名对话',`<label for="conversation-name">对话名称</label><input id="conversation-name" maxlength="80" value="${escape(h.title)}" required>`,'保存名称',()=>{const title=$('conversation-name').value.trim();if(!title){$('conversation-name').setCustomValidity('请输入对话名称');$('conversation-name').reportValidity();return false;}h.title=title;if(current===id)$('chat-title').textContent=title;renderHistory();},anchor);mark('chat-rename');});
    bind('history-remove',()=>{stash();const i=history.findIndex(x=>x.id===id);lastRemoved=history.splice(i,1)[0];trash.unshift(lastRemoved);L.close();if(current===id)chooseConversation(history[0]?.id||'');renderHistory();D.toast('已移到最近删除，可在最近删除中恢复。');});
  }
  function trashPage(){
    const body=trash.length?trash.map((h,i)=>`<div class="reference-menu-row"><div><strong>${escape(h.title)}</strong><small>保留对话内容</small></div><button data-restore="${i}">恢复</button><button class="danger" data-delete="${i}" aria-label="永久删除${escape(h.title)}">删除</button></div>`).join(''):'<div class="empty-content"><strong>最近删除为空</strong><p>移除的对话会出现在这里，可恢复。</p></div>';
    const root=pop('最近删除',body,$('history-trash'),'chat-trash');all('[data-restore]',root).forEach(b=>b.onclick=()=>{history.unshift(trash.splice(Number(b.dataset.restore),1)[0]);renderHistory();trashPage();});all('[data-delete]',root).forEach(b=>b.onclick=()=>{const item=trash[Number(b.dataset.delete)];L.close(false);dialog('永久删除对话？',`<p>只删除此预览中的“${escape(item.title)}”。真实对话不受影响。</p>`,'永久删除',()=>{trash=trash.filter(x=>x!==item);renderHistory();},$('history-trash'));mark('chat-delete-confirm');});
  }
  bind('history-trash',trashPage);$('chat-search').oninput=renderHistory;bind('new-chat',()=>{stash();const id='new-'+Date.now();history.unshift({id,title:'新对话',note:'尚未发送',html:'',skill:''});chooseConversation(id);$('chat-input').focus();mark('chat-empty');});
  function connection(){pop('Codex 连接',`<p class="description">正式插件使用本机 Codex 的登录与模型。本预览不连接 Codex。</p><button class="menu-action" id="codex-reconnect">${D.icon('refresh')}重新连接</button><button class="menu-action" id="codex-path">${D.icon('folder')}选择 codex.exe</button><div id="connection-feedback"></div>`, $('chat-connect'),'chat-connection');bind('codex-reconnect',()=>$('connection-feedback').innerHTML=notice('预览没有真实连接，不会启动或退出 Codex。'));bind('codex-path',()=>dialog('Codex 程序路径',`<label for="codex-path-value">codex.exe</label>${field('codex-path-value','','选择真实插件中的可执行程序')}`,'采用'));}
  bind('chat-connect',connection);
  function messageActions(){
    all('.message-actions .quiet',$('messages')).forEach(b=>{if(b.textContent.includes('复制'))b.onclick=()=>D.toast('此预览不写入系统剪贴板。');if(b.textContent.includes('用作提示词'))b.onclick=()=>{$('prompt').value='保持锅具结构不变，整理金属反射，保留拉丝纹理与自然光。';D.show('taskbar');};if(b.textContent.includes('直接生图'))b.onclick=()=>{taskReferences=chatReferences.map(x=>({...x}));refreshRefs();$('prompt').value='保持锅具结构不变，整理金属反射，保留拉丝纹理与自然光。';D.show('taskbar');D.toast('已带入提示词与参考；预览不提交真实生图。');};});
  }
  messageActions();renderHistory();
  bind('chat-send',()=>{if(!$('chat-input').value.trim())return;const message=document.createElement('div');message.className='message user';message.textContent=$('chat-input').value;$('messages').append(message);$('chat-input').value='';stash();D.toast('消息只加入预览，不发送给 Codex。');});
  $('des-shell').innerHTML=`<header><strong>DES 画布</strong><button class="quiet" id="des-close">收起</button></header><div class="des-shell-state"><strong>画布容器预览</strong><p>正式插件嵌入 DES 官方页面。本轮不连接它，不改第三方页面风格。</p><button id="des-retry">重新连接（演示）</button><small>外部页面效果待实机验收</small></div>`;bind('des-close',()=>$('des-shell').hidden=true);bind('des-retry',()=>D.toast('隔离预览不连接 DES。'));
  // Inspector belongs to the review shell, never the production toolbar.
  const inspector=document.createElement('div');inspector.className='preview-inspector';inspector.innerHTML='<button id="coverage-open" aria-haspopup="dialog">子页与状态</button>';document.body.append(inspector);
  const childRoutes=[
    ['settings-directory-dialog','保存目录弹窗','settings-save','directory-choose'],
    ['settings-release-notes','版本说明','settings-updates','release-notes'],
    ['settings-flowith-login','Flowith 连接说明','settings-detail-flowith','provider-login'],
    ['settings-des-path','DES 路径弹窗','settings-detail-api','provider-path'],
    ['settings-flowith-model','Flowith 模型下拉','settings-detail-flowith',null,'provider-model'],
    ['settings-flowith-ratio','Flowith 比例下拉','settings-detail-flowith',null,'provider-ratio'],
    ['settings-flowith-size','Flowith 尺寸下拉','settings-detail-flowith',null,'provider-size'],
    ['settings-des-canvas','DES 画布下拉','settings-detail-api',null,'provider-canvas'],
    ['settings-des-ratio','DES 比例下拉','settings-detail-api',null,'provider-ratio'],
    ['settings-color','调色预设下拉','settings-advanced',null,'color-setting'],
    ['settings-protocol','接口格式下拉','settings-parameters',null,'protocol-setting'],
    ['chat-codex-path','Codex 路径弹窗','chat-connection','codex-path'],
    ['taskbar-generation-method','生成方式下拉','taskbar-mode',null,'generation-method']
  ];
  const routes=[
    ['taskbar-options','数量与尺寸'],['options-size','尺寸下拉'],['options-ratio','比例下拉'],['options-color','调色下拉'],['taskbar-mode','生图方式'],['taskbar-references','参考图管理'],['taskbar-mentions','引用图像'],['taskbar-skills','任务栏技能'],
    ['settings-connections','模型与连接'],['settings-detail-dreamina','即梦详情'],['settings-detail-libtv','LibTV 详情'],['settings-detail-api','DES 模型详情'],['settings-detail-flowith','Flowith 详情'],['settings-free-capabilities','免费条件'],['settings-jobs-flowith','可恢复任务'],['settings-save','保存与启动'],['settings-updates','更新'],['settings-advanced','高级'],['settings-parameters','接口参数'],['settings-diagnostics','诊断'],
    ['chat-history-menu','对话管理'],['chat-rename','重命名'],['chat-trash','最近删除'],['chat-delete-confirm','删除确认'],['chat-empty','空对话'],['chat-skills','对话技能'],['chat-skills-manage','技能管理'],['chat-attachments','对话参考图'],['chat-mentions','对话引用图像'],['chat-reasoning','模型与推理'],['chat-model','对话模型下拉'],['chat-connection','Codex 连接'],['chat-error','对话异常'],['chat-loading','对话等待'],['des-shell','DES 容器'],['properties-preview','结果属性'],['properties-empty','属性空状态'],['properties-single','单张结果'],['image-preview','完整图片预览'],
    ['settings-jobs-dreamina','即梦任务恢复'],['settings-jobs-api','DES 任务恢复'],['settings-jobs-libtv','LibTV 任务恢复'],...childRoutes.map(([id,title])=>[id,title])
  ];
  let propertyState='results';const savedPreview=document.querySelector('.property-preview').innerHTML;
  function properties(state='results'){
    propertyState=state;const empty=state==='empty';document.querySelector('.property-preview').innerHTML=empty?'<div class="empty-content"><strong>暂无生成方案</strong><p>选中 AI Fill 结果图层后查看和切换方案。</p></div>':savedPreview;
    document.querySelector('.variants').hidden=empty;document.querySelector('.property-meta').hidden=empty;document.querySelector('.property-note').hidden=empty;
    all('.variants button').forEach((b,i)=>{b.hidden=state==='single'&&i>0;b.onclick=()=>{all('.variants button').forEach(x=>x.setAttribute('aria-pressed',String(x===b)));$('variant-label').textContent=`方案 ${i+1} / ${state==='single'?1:4}`;};});$('variant-label').textContent=state==='single'?'方案 1 / 1':'方案 1 / 4';bind('preview-full',()=>{D.lightbox('assets/scene.png');mark('image-preview');});
  }
  function openRoute(route){
    const child=childRoutes.find(([id])=>id===route);if(child){openRoute(child[2]);if(child[3])$(child[3]).click();if(child[4])reviewSelect.open(child[4]);mark(route);return;}
    L.closeAll(false);if(!$('lightbox').hidden)$('lightbox-close').click();
    if(route.startsWith('settings-')){D.show('settings');const key=route.slice(9);if(key.startsWith('detail-'))detail(key.slice(7));else if(key==='free-capabilities')freeTable();else if(key.startsWith('jobs-')){detail(key.slice(5));jobs(key.slice(5));}else if(key==='parameters')parameters();else if(key==='diagnostics')diagnostics();else settings(key);}
    else if(route.startsWith('chat-')||route==='des-shell'){
      D.show('chat');$('des-shell').hidden=route!=='des-shell';
      if(route==='chat-skills'||route==='chat-skills-manage'){manageSkills=route.endsWith('manage');skillPicker(true);}
      else if(route==='chat-attachments')manageRefs(true);
      else if(route==='chat-mentions'){if(!chatReferences.length){chatReferences.push({id:'chat-example',src:'assets/ref1.png'});refreshRefs(true);}$('chat-input').value+='@';mention(true);}
      else if(route==='chat-reasoning'||route==='chat-model'){$('reasoning').click();if(route==='chat-model')reviewSelect.open('chat-model-choice');}
      else if(route==='chat-connection')connection();
      else if(route==='chat-trash')trashPage();
      else if(route==='chat-delete-confirm'){if(!trash.length){trash.push({id:'trash-example',title:'示例对话',html:baseMessages});renderHistory();}trashPage();surface.querySelector('[data-delete]').click();}
      else if(route==='chat-history-menu'||route==='chat-rename'){const first=history[0];if(first){const button=nav.querySelector('[data-more]');historyMenu(first.id,button);if(route==='chat-rename')$('history-rename').click();}}
      else if(route==='chat-empty')$('new-chat').click();
      else if(route==='chat-error'||route==='chat-loading'){$('messages').innerHTML=`<div class="empty-content"><strong>${route==='chat-error'?'连接暂时中断':'正在等待 Codex'}</strong><p>${route==='chat-error'?'草稿与参考图已保留，可重新连接。':'演示等待状态，不向模型发送请求。'}</p><button class="quiet" id="chat-state-action">${route==='chat-error'?'重新连接':'停止等待'}</button></div>`;bind('chat-state-action',()=>{chooseConversation(current);D.toast('已恢复预览。');});}
      else if(route==='des-shell')$('des-shell').hidden=false;
    }else if(route.startsWith('properties-')||route==='image-preview'){
      D.show('properties');properties(route==='properties-empty'?'empty':route==='properties-single'?'single':'results');if(route==='image-preview')$('preview-full').click();
    }else{
      D.show('taskbar');if(D.compact)D.setCompact(false);
      if(route==='taskbar-mode')$('mode').click();else if(route==='taskbar-references')manageRefs();else if(route==='taskbar-skills')skillPicker(false);else if(route==='taskbar-mentions'){$('prompt').value+='@';mention();}
      else{$('options').hidden=true;$('quantity').click();if(route.startsWith('options-'))reviewSelect.open(route==='options-color'?'color-choice':route.slice(8));}
    }
    mark(route);reviewSelect.scan();
  }
  bind('coverage-open',()=>{const root=pop('子页与状态 · 预览工具',`<div class="coverage-list">${routes.map(([id,title])=>`<button data-route="${id}"><span>${title}</span><small>${seen.has(id)?'已打开':''}</small></button>`).join('')}</div><p class="description">这些是预览检查入口，不会加入正式插件。</p>`,$('coverage-open'),'coverage');root.id='coverage-menu';all('[data-route]',root).forEach(b=>b.onclick=()=>openRoute(b.dataset.route));});
  bind('properties-open',()=>{D.show('properties');properties();});
  window.reviewContext={hasSource:true,hasSelection:false};
  window.reviewSubpages={settings,detail,open:openRoute,routes,seen,events,refreshRefs,manageRefs,skillPicker,properties,get setting(){return setting;},get activeSkill(){return activeSkill;},get references(){return {task:taskReferences.length,chat:chatReferences.length};},get propertyState(){return propertyState;},imageSubmits:0,clipboardWrites:0,hostCommands:0};
  refreshRefs();properties();reviewSelect.scan();
})();
