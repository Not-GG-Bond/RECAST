'use strict';
(() => {
  const card=document.createElement('section');card.className='settings-card';
  card.innerHTML=`<div class="settings-card-heading"><span>DesignFlow</span><small>仅承接即梦、LibTV 账号渠道；云端 API 直接连接</small></div>
    <section class="settings-row-group"><h3>渠道连接</h3><div class="settings-detail-row"><div class="settings-row-copy"><strong id="des-provider-name">本机 DesignFlow</strong><p id="des-state" class="note" role="status">正在检查本机 DesignFlow…</p></div><button id="des-check" type="button">重新检查</button></div><div class="settings-detail-row"><div class="settings-row-copy"><strong>程序位置</strong><small>使用本机已安装的 DesignFlow</small></div><button id="des-cli" type="button">选择…</button></div></section>
    <section class="settings-row-group"><h3>任务选项</h3><div class="settings-detail-row"><label for="des-canvas">任务画布<small>跟随可用画布</small></label><select id="des-canvas"><option value="">跟随当前目标（自动）</option></select></div><div class="settings-detail-row"><label for="des-aspect">画幅比例<small>由当前模型能力决定</small></label><select id="des-aspect"><option value="auto">跟随画面</option></select></div></section>
    <section class="settings-row-group"><h3>任务恢复</h3><div class="settings-detail-row"><div class="settings-row-copy"><strong>可恢复任务</strong><small>只查原任务，不创建新任务</small></div><button id="des-jobs" type="button">查看…</button></div><div id="des-job-list"></div></section>
    <p class="note">需要 DesignFlow 正在运行。即梦按账号实际积分规则生成，不启用免费模式；其他渠道保留原费用保护。支持后台画布时无需打开目标画布。停止仅结束本地等待，远端可能继续。</p>`;
  document.getElementById('settings-form').prepend(card);
  const $=id=>document.getElementById(id),bridge=()=>window.aiFillChannelBridge;
  let catalog=[],canvases=[],current={},loading=false,lastVersion='',connectionState={phase:'loading'};
  let detailChannel=null;
  function renderChannelDetail(){
    const heading=card.querySelector('.settings-card-heading>span');
    const small=card.querySelector('.settings-card-heading>small');
    const stateLine=$('des-state');
    if(!detailChannel){
      if(heading)heading.textContent='DesignFlow';
      if(small)small.textContent='仅承接即梦、LibTV 账号渠道；云端 API 直接连接';
      if(stateLine)stateLine.hidden=false;
      return;
    }
    const name=detailChannel==='dreamina'?'即梦':'LibTV', provider=connectionState.providers?.[detailChannel];
    $('des-provider-name').textContent=name+' 连接';
    if(heading)heading.textContent=name+' · DesignFlow';
    if(small)small.textContent=detailChannel==='dreamina'?'即梦模型目录与能力；DesignFlow 仅负责接入。':'LibTV 模型目录与能力；DesignFlow 仅负责接入。';
    if(stateLine){
      stateLine.hidden=false;
      const offline=provider?.authenticated===false||provider?.available===false||provider?.connected===false;
      stateLine.textContent=connectionState.phase!=='ready'?(connectionState.message||'正在读取 '+name+' 连接状态…'):offline?name+' 未连接':provider?.connected===true?name+' 已连接'+(Number.isFinite(provider.remainingCredits)?' · 剩余 '+provider.remainingCredits+' 积分':''):name+' 账号连接待确认';
    }
  }
  function choices(element,items,value){element.replaceChildren();for(const [id,title] of items)element.add(new Option(title,id));if([...element.options].some(o=>o.value===value))element.value=value;}
  function open(settings,preserve=false){
    current=settings;
    const aspect=preserve?$('des-aspect').value:settings.designflowAspect || 'auto',canvas=preserve?$('des-canvas').value:settings.designflowCanvas || '';
    const model=catalog.find(m=>m.id===settings.designflowModel);
    choices($('des-aspect'),[['auto','跟随画面'],...(model?.capabilities?.supportedAspectRatios || (aspect && aspect!=='auto'?[aspect]:[])).map(r=>[r,r])],aspect);
    const targets=canvases.map(c=>[c.target.canvasId,(c.title || c.target.canvasId)+(c.online?'':' · 后台')]);
    if(canvas && !targets.some(t=>t[0]===canvas))targets.push([canvas,'所选画布当前离线']);
    choices($('des-canvas'),[['','跟随当前目标（自动）'],...targets],canvas);
  }
  async function check(){
    if(loading)return;loading=true;$('des-check').disabled=true;
    try{
      const state=await bridge().request('designflow-state');
      if(!state.available)throw new Error(state.message || 'DesignFlow 未连接');
      connectionState={phase:'ready',text:'已连接',message:state.message,providers:state.providers || {}};
      const changed=lastVersion && lastVersion!==state.version;
      catalog=state.models || [];canvases=state.canvases || [];
      let migrationMessage='';
      try{const imported=await bridge().request('cloud-api-import');if(imported?.settings)bridge().acceptSettings(imported.settings);}
      catch(error){migrationMessage=' 云端目录未更新：'+error.message;}
      catalog=catalog.filter(m=>m.channel==='dreamina'||m.channel==='libtv');
      open(bridge().settings(),true);$('des-state').textContent=(changed?'检测到 DES 版本变化，已重新核对接口和模型。':'')+state.message+migrationMessage;lastVersion=state.version || '';bridge().refresh();
    }catch(error){connectionState={phase:'error',message:error.message};catalog=[];canvases=[];bridge().refresh();$('des-state').textContent=error.message;if((bridge().settings()?.generationChannel||'api')==='designflow')bridge().reportStatus?.(error.message);}
    finally{loading=false;$('des-check').disabled=false;renderChannelDetail();document.dispatchEvent(new Event('channel-catalog-state'));}
  }
  $('des-check').onclick=check;
  $('des-cli').onclick=()=>window.aiFillPathDialog({
    title:'DesignFlow 程序路径',label:'DesignFlow CLI',action:'采用',
    value:bridge().settings().designflowCli || '',placeholder:'选择本机的 designflow.exe',required:true,
    browse:()=>bridge().request('designflow-cli-path'),
    apply:async path=>{
      bridge().acceptSettings(await bridge().request('designflow-settings',{designflowCli:path}));
      await check();
    }
  });
  $('des-aspect').onchange=$('des-canvas').onchange=async()=>{
    const next={designflowAspect:$('des-aspect').value,designflowCanvas:$('des-canvas').value};
    try{current=await bridge().request('designflow-settings',next);bridge().acceptSettings(current);}
    catch(error){open(bridge().settings());$('des-state').textContent=error.message;}
  };
  $('des-jobs').onclick=async()=>{
    const list=$('des-job-list'); list.textContent='正在读取可恢复任务…';
    try{
      const jobs=await bridge().request('designflow-jobs');list.replaceChildren();
      for(const job of jobs.filter(j=>!['delivered','not-submitted'].includes(j.state))){
        const row=document.createElement('p'),button=document.createElement('button');button.type='button';button.textContent='恢复原任务';button.disabled=!job.canRecover;
        row.textContent=`${job.created.slice(0,19)} · ${job.state} · 已取回 ${job.delivered}/${job.count} `;
        button.onclick=async()=>{button.disabled=true;try{await bridge().request('designflow-recover',{requestId:job.requestId});row.textContent='原任务已取回，已进入回填流程';}catch(error){$('des-state').textContent=error.message;}finally{button.disabled=false;}};
        row.append(button);list.append(row);
      }
      if(!list.childNodes.length)list.textContent='暂无待恢复任务。';
    }catch(error){list.textContent='读取失败：'+error.message;$('des-state').textContent=error.message;}
  };
  window.aiFillDesignFlow={check,open,models:()=>catalog,connectionState:()=>({...connectionState}),save(next){next.designflowAspect=$('des-aspect').value || current.designflowAspect || 'auto';next.designflowCanvas=$('des-canvas').value || '';next.designflowCount=next.designflowCount || '1';return next;}};
  document.addEventListener('settings-channel-detail',event=>{detailChannel=event.detail?.channel==='dreamina'||event.detail?.channel==='libtv'?event.detail.channel:null;renderChannelDetail();});
})();
