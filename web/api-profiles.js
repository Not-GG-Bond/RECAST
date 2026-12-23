'use strict';
// Only encrypted credentials enter the settings draft. Non-remembered credentials
// stay in memory, keyed by the profile identity and its exact endpoint.
window.createApiProfiles=function({overview,detail,overviewEntries,showConnection,form}){
  const $=id=>document.getElementById(id), bridge=()=>window.aiFillChannelBridge;
  const fields=['baseUrl','imageModel','imageProtocol','textModel','editPath','chatPath','extra','geminiPath','geminiExtra'];
  const bar=document.createElement('div');bar.className='profile-tools';
  bar.innerHTML='<input type="search" id="provider-search" aria-label="搜索平台或模型" placeholder="搜索平台或模型"><button type="button" id="provider-add">＋ 添加 API</button>';
  overview.prepend(bar);
  const empty=document.createElement('p');empty.hidden=true;empty.textContent='没有匹配的平台或模型';overview.append(empty);
  const pane=document.createElement('section');pane.id='profile-editor';pane.hidden=true;
  pane.innerHTML=`<header><button type="button" id="profile-cancel">‹ 管理平台</button><strong>添加 API</strong></header>
    <label>平台名称<input id="profile-name" maxlength="30" autocomplete="off"></label>
    <label>基础地址<input id="profile-url" type="text" autocomplete="off" placeholder="https://api.example.com/v1"></label>
    <label>API 密钥<input id="profile-key" type="password" autocomplete="off" placeholder="API Key"></label>
    <label>在本机记住密钥<input id="profile-remember" type="checkbox"></label>
    <label>接口格式<select id="profile-protocol"><option value="openai">GPT 官方格式</option><option value="gemini">Gemini 官方格式</option></select></label>
    <label>图片模型 ID<input id="profile-model" autocomplete="off" placeholder="平台提供的图片模型 ID"></label>
    <p id="profile-notice" role="status"></p><div class="profile-actions"><button type="button" id="profile-test">测试连接</button><button type="button" id="profile-save">保留为备用</button><button type="button" id="profile-use">切换使用</button></div>`;
  detail.after(pane);
  const icons={dreamina:'jimeng',libtv:'libtv',flowith:'flowith',cloud:'api'};
  function decorate(row,id){const i=document.createElement('i');i.className='model-logo';i.dataset.modelBrand=icons[id];i.setAttribute('aria-hidden','true');row.prepend(i);}
  for(const entry of overviewEntries)decorate(entry.button,entry.id);
  const cloud=overviewEntries.find(e=>e.id==='cloud');
  let profiles=[],active,editing,match,epoch=0,revision=0,busy=false,session=new Map(),draft;
  const token=p=>JSON.stringify([p.id,p.baseUrl]);
  const error=msg=>{$('profile-notice').textContent=msg;};
  const directory=document.createElement('details');directory.className='platform-directory';
  const summary=document.createElement('summary'),rows=document.createElement('div');directory.append(summary,rows);
  detail.querySelector('.settings-channel-meta').after(directory);
  function refreshDirectory(){
    const channel=detail.dataset.channel;if(!channel||detail.hidden)return;
    const settings=bridge()?.settings()||{},cloud=channel==='cloud',flow=channel==='flowith';
    const catalog=cloud?($('baseUrl').value.trim()===active?.originalUrl?active.apiModelCatalog:[]):flow?window.aiFillFlowith?.models():window.aiFillDesignFlow?.models().filter(m=>m.channel===channel);
    const models=(catalog||[]).filter(m=>m.supported!==false);
    const resolution=cloud?$('resolution').value:flow?settings.flowithSize:settings.designflowSize;
    summary.textContent='模型与积分 · '+models.length+(resolution&&resolution!=='auto'?' · '+resolution:'');
    rows.replaceChildren();
    if(!models.length){rows.textContent='尚未读取到该平台的可用模型。';return;}
    for(const model of models){
      const row=document.createElement('div'),title=document.createElement('span'),price=document.createElement('span');
      title.textContent=model.title||model.label||model.id;title.title=model.id;
      const info=window.aiFillPricing?.fromModel(model,channel,{resolution,mode:$('mode').value});
      price.textContent=info?window.aiFillPricing.display(info,1).split(' · 本次')[0]:'价格未知';if(cloud&&info?.state==='unknown')price.textContent=window.aiFillPricing?.builtinPrice?.(model.id,$('baseUrl').value)||price.textContent;price.title=info?.reason||'';
      row.append(title,price);rows.append(row);
    }
  }
  document.addEventListener('settings-channel-detail',()=>{directory.open=false;refreshDirectory();});
  document.addEventListener('channel-catalog-state',refreshDirectory);
  document.addEventListener('provider-visibility-sync',()=>filter());
  function filter(){
    const q=$('provider-search').value.trim().toLowerCase();let any=false;
    for(const row of overview.querySelectorAll('.settings-provider-row')){
      const id=row.id.replace('settings-provider-','');
      if(!q&&row.dataset.unlinked==='true'){row.hidden=true;continue;}
      const models=id==='flowith'?window.aiFillFlowith?.models():id==='cloud'?active?.apiModelCatalog:window.aiFillDesignFlow?.models().filter(m=>m.channel===id);
      const names=(models||[]).map(m=>[m.id,m.title,m.label].join(' ')).join(' ');
      row.hidden=![row.querySelector('strong').textContent,row.dataset.search,names].join(' ').toLowerCase().includes(q);any||=!row.hidden;
    }
    empty.hidden=any;
  }
  function draw(){
    cloud.title=active.name;cloud.button.querySelector('strong').textContent=active.name;cloud.button.dataset.search=$('imageModel').value;
    for(const row of overview.querySelectorAll('[data-backup-api]'))row.remove();
    let anchor=cloud.button;
    for(const p of profiles){
      const row=cloud.button.cloneNode(true);row.id='';row.dataset.backupApi=p.id;row.dataset.search=p.imageModel;
      row.querySelector('strong').textContent=p.name;row.querySelector('span').textContent=p.sealedKey||draft.has(token(p))?'已配置':'需填写密钥';
      row.onclick=()=>edit(p);anchor.after(row);anchor=row;
    }
    filter();
  }
  function reset(){epoch++;editing=null;busy=false;pane.inert=false;pane.hidden=true;$('profile-key').value='';showConnection(null);}
  async function edit(p){
    $('profile-test').disabled=false;const seq=++epoch;backupEndpoint=p?.baseUrl||'';editing=p||{id:crypto.randomUUID(),name:'',imageProtocol:'openai',remember:false};
    overview.hidden=true;detail.hidden=true;pane.hidden=false;pane.querySelector('strong').textContent=p?'编辑 API':'添加 API';
    for(const [name,k] of Object.entries({name:'name',url:'baseUrl',protocol:'imageProtocol',model:'imageModel'}))$('profile-'+name).value=editing[k]||'';
    $('profile-remember').checked=!!editing.remember;$('profile-key').value='';error('完成后点击下方「保存设置」生效。');
    busy=pane.inert=true;
    try{
      const secret=p?.sealedKey?await bridge().request('api-profile-unlock',{baseUrl:p.baseUrl,sealedKey:p.sealedKey}):draft.get(token(editing));
      if(seq===epoch)$('profile-key').value=secret||'';
    }catch(e){if(seq===epoch)error(e.message);}
    finally{if(seq===epoch){busy=pane.inert=false;$('profile-name').focus();}}
  }
  async function lock(p,key){
    const sealedKey=p.remember&&key?await bridge().request('api-profile-lock',{baseUrl:p.baseUrl,apiKey:key}):'';
    if(p.remember&&key&&(!sealedKey||typeof sealedKey!=='string'||sealedKey===key))throw Error('密钥未能加密，平台未保存。');
    return {...p,sealedKey};
  }
  function checkAddress(url){let u;try{u=new URL(url);}catch{}if(!u||u.username||u.password||u.search||u.hash||!(u.protocol==='https:'||u.protocol==='http:'&&['localhost','127.0.0.1','[::1]'].includes(u.hostname)))throw Error('请填写不含账号、查询参数或片段的 HTTPS 地址。');}
  async function apply(use){
    if(busy||!editing)return;
    const seq=epoch;probe++;busy=pane.inert=true;
    try{
      const name=$('profile-name').value.trim(),baseUrl=$('profile-url').value.trim(),imageModel=$('profile-model').value.trim(),imageProtocol=$('profile-protocol').value,key=$('profile-key').value;
      if(!name||!imageModel)throw Error('请填写平台名称和图片模型 ID。');
      if([active,...profiles].some(p=>p.id!==editing.id&&p.name.toLowerCase()===name.toLowerCase()))throw Error('此平台名称已使用，请换一个名称。');
      if(['custom',''].includes(imageModel)||/^(flowith|designflow):/.test(imageModel))throw Error('此模型 ID 与渠道标识冲突。');
      checkAddress(baseUrl);if(!key.trim())throw Error('请填写 API 密钥。');
      const changed=baseUrl!==editing.baseUrl||imageModel!==editing.imageModel||imageProtocol!==editing.imageProtocol;
      const p={editPath:'/images/edits',chatPath:'/chat/completions',extra:'{}',geminiPath:'/v1beta/models/{model}:generateContent',geminiExtra:'{}',...editing,name,baseUrl,imageModel,imageProtocol,remember:$('profile-remember').checked};
      if(changed)p.apiModelCatalog=[{id:imageModel,label:imageModel,protocol:imageProtocol}];
      const next=profiles.filter(x=>x.id!==p.id),keys=new Map(draft);keys.delete(token(editing));
      if(use){
        guardAddress();const old={...active,remember:$('remember').checked};for(const k of fields)old[k]=$(k).value.trim();
        if(old.baseUrl)checkAddress(old.baseUrl);
        if(old.baseUrl!==active.originalUrl)old.apiModelCatalog=[{id:old.imageModel,label:old.imageModel,protocol:old.imageProtocol}];
        delete old.originalUrl;
        next.push(await lock(old,$('apiKey').value));if(seq!==epoch)return;
        if(!old.remember&&$('apiKey').value)keys.set(token(old),$('apiKey').value);
        active={...p,originalUrl:p.baseUrl};endpoint=p.baseUrl;for(const k of fields)$(k).value=p[k]||'';
        $('remember').checked=p.remember;$('apiKey').value=key;$('generation-channel').value='api';match();
      }else{
        next.push(await lock(p,key));if(seq!==epoch)return;
        if(!p.remember)keys.set(token(p),key);
      }
      draft=keys;profiles=next;revision++;reset();$('provider-search').value='';draw();document.dispatchEvent(new Event('channel-catalog-state'));
    }catch(e){if(seq===epoch)error(e.message);}finally{if(seq===epoch)busy=pane.inert=false;}
  }
  let probe=0;
  pane.addEventListener('input',()=>{probe++;$('profile-test').disabled=false;error('完成后点击下方「保存设置」生效。');});
  $('profile-test').onclick=async()=>{
    const seq=++probe,version=epoch,baseUrl=$('profile-url').value.trim(),apiKey=$('profile-key').value;
    try{
      checkAddress(baseUrl);if(!apiKey.trim())throw Error('请填写 API 密钥。');
      $('profile-test').disabled=true;error('正在读取模型目录…');
      const result=await bridge().request('api-profile-test',{baseUrl,apiKey,imageProtocol:$('profile-protocol').value});
      if(version===epoch&&seq===probe)error(result);
    }catch(e){if(version===epoch&&seq===probe)error(e.message);}
    finally{if(seq===probe)$('profile-test').disabled=false;}
  };
  $('provider-add').onclick=()=>edit(null);$('provider-search').oninput=filter;
  let endpoint='',backupEndpoint='';
  function guardAddress(){
    const url=$('baseUrl').value.trim();
    if(!active || url===endpoint)return;
    if(endpoint)$('apiKey').value='';
    endpoint=url;
  }
  $('baseUrl').addEventListener('input',guardAddress);
  $('baseUrl').addEventListener('change',guardAddress);
  $('profile-url').oninput=()=>{const url=$('profile-url').value.trim();if(backupEndpoint&&url!==backupEndpoint)$('profile-key').value='';backupEndpoint=url;};
  $('profile-cancel').onclick=reset;$('profile-save').onclick=()=>apply(false);$('profile-use').onclick=()=>apply(true);
  pane.onkeydown=e=>{if(e.key==='Enter'&&!e.isComposing&&e.target.tagName==='INPUT'){e.preventDefault();apply(false);}};
  document.addEventListener('channel-catalog-state',()=>{if(active&&!overview.hidden)filter();});
  return {
    open(s,models,refresh){reset();match=refresh;revision=0;draft=new Map(session);profiles=[...(s.apiProfiles||[])];endpoint=$('baseUrl').value.trim();active={originalUrl:endpoint,id:s.apiProfileId||'builtin',name:s.apiProfileName||'内置 API',generationPath:s.generationPath,apiModelCatalog:s.apiModelCatalog||models};$('provider-search').value='';draw();window.recastSettingsHome?.();},
    close(){reset();draft=null;active=null;profiles=[];},
    signature(){return JSON.stringify([revision,editing&&Array.from(pane.querySelectorAll('input,select'),n=>[n.value,n.checked])]);},
    hasSessionKeys:()=>session.size>0,
    async prepareSwitch(s,currentKey,models,id,modelId,protocol){
      const p=s.apiProfiles?.find(item=>item.id===id);
      if(!p || id===s.apiProfileId)throw Error('平台目录已有更新，请重新选择。');
      checkAddress(p.baseUrl);
      const model=p.apiModelCatalog?.find(m=>m.id===modelId&&m.protocol===protocol);
      if(!model||!['openai','gemini'].includes(protocol))throw Error('该平台的模型目录已变化，请重新选择。');
      const key=p.sealedKey?await bridge().request('api-profile-unlock',{baseUrl:p.baseUrl,sealedKey:p.sealedKey}):session.get(token(p));
      if(!key||typeof key!=='string')throw Error('请在管理平台中填写此平台的密钥。');
      const old={id:s.apiProfileId||'builtin',name:s.apiProfileName||'内置 API',remember:!!s.remember,generationPath:s.generationPath,apiModelCatalog:s.apiModelCatalog||models};
      for(const k of fields)old[k]=s[k]||'';
      const next={...s,apiProfileId:id,apiProfileName:p.name,remember:!!p.remember,apiModelCatalog:p.apiModelCatalog,generationChannel:'api',apiRouting:'direct-v1',generationPath:p.generationPath||'/images/generations',resolution:'auto'};
      for(const k of fields)next[k]=p[k]||'';
      next.imageModel=modelId;next.imageProtocol=protocol;
      next.apiProfiles=s.apiProfiles.filter(item=>item.id!==id);
      next.apiProfiles.push(await lock(old,currentKey));
      const keys=new Map(session);keys.delete(token(p));keys.delete(token(old));
      if(!old.remember&&currentKey)keys.set(token(old),currentKey);
      return {next,key,commit(){session=keys;}};
    },
    commit(){if(draft)session=new Map(draft);},
    save(s){if(editing||busy)throw Error('请先选择「保留为备用」「切换使用」或返回管理平台。');const changed=s.baseUrl!==undefined && s.baseUrl!==active.originalUrl;
      if(changed && s.baseUrl!==endpoint)throw Error('地址已变化，请重新填写密钥。');
      if(changed){
        const baseCatalog=Array.isArray(active.apiModelCatalog)&&active.apiModelCatalog.length?active.apiModelCatalog.slice():[];
        if(s.imageModel&&!baseCatalog.some(m=>m.id===s.imageModel&&m.protocol===s.imageProtocol))baseCatalog.unshift({id:s.imageModel,label:s.imageModel,protocol:s.imageProtocol||'gemini'});
        s.apiModelCatalog=baseCatalog;
      }
      if(!revision)return;
      if(active.baseUrl){if(!changed)s.apiModelCatalog=active.apiModelCatalog;s.generationPath=active.generationPath||'/images/generations';s.resolution='auto';s.generationChannel='api';s.apiRouting='direct-v1';}
      s.apiProfileId=active.id;s.apiProfileName=active.name;s.apiProfiles=profiles;
    }
  };
};
