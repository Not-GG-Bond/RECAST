'use strict';
// Review-only bridge. Never uses the real host, network, credentials or clipboard.
(() => {
  if(window.chrome?.webview)return;
  const listeners=new Set();
  function emit(data){for(const f of listeners)f({data});}
  const settings={baseUrl:'https://example.invalid/v1',imageModel:'gemini-nano-banana-2.1',imageProtocol:'gemini',generationChannel:'designflow',resolution:'auto',apiCount:'2',flowithCount:'1',flowithModel:'banana',flowithSize:'2k',flowithAspect:'auto',flowithAllowCredits:false,designflowModel:'des-banana',designflowCount:'3',designflowSize:'2K',designflowAspect:'auto'};
  const models=[['gemini-nano-banana-2.1','Banana 2.1'],['gemini-3-pro-image-preview','Banana Pro'],['gpt-image-2','GPT Image 2']].map(([id,label])=>({id,label,protocol:id.startsWith('gpt')?'openai':'gemini'}));
  const caps={id:'banana',name:'Banana 2',title:'Banana 2',supportedImageSizes:['1K','2K','4K'],supportedAspectRatios:['1:1','4:3','3:2','16:9']};
  const capabilities=[caps,{...caps,id:'gpt-image-2',name:'GPT Image 2',title:'GPT Image 2'}];
  // Isolated fixtures mirror the real catalogue's structured channels. They are
  // demonstrative states, never claims that this page is connected to a service.
  const desModels=[
    {id:'local:dreamina:jm_image_model_anycook',title:'Anycook 1.0',channel:'dreamina'},
    {id:'local:dreamina:jm_image_model_yc_mj82',title:'图片美学模型 V8.2',channel:'dreamina'},
    {id:'local:dreamina:seedream_5.0_pro',title:'Seedream 5.0 Pro',channel:'dreamina'},
    {id:'local:dreamina:seedream_5.5',title:'Seedream 5.5',channel:'dreamina'},
    {id:'des-banana',title:'Banana 2',channel:'api',payloadAdapter:'banana'},
    {id:'des-banana21',title:'Banana 2.1',channel:'api',payloadAdapter:'banana'},
    {id:'des-image',title:'Image 2.5',channel:'api',payloadAdapter:'gpt-image'},
    {id:'des-jimeng',title:'即梦 API',channel:'api'},
    {id:'local:flowith:banana',title:'Banana 2 · 不应重复显示',channel:'flowith'},
  ].map(m=>({...m,supported:true,capabilities:{...caps,id:m.id}}));
  const now=new Date().toISOString();
  const conversations=[{id:'steel',title:'不锈钢质感优化',preview:'保留结构，优化反射与层次',updatedAt:now},{id:'expand',title:'厨房场景扩图',preview:'自然延续台面与墙面',updatedAt:now},{id:'light',title:'产品布光方向',preview:'大面积柔光与干净的高光',updatedAt:'2026-11-28T08:00:00Z'},{id:'detail',title:'详情页画面',preview:'讨论构图和参考图',updatedAt:'2026-11-25T08:00:00Z'}];
  const messages=[{id:'u1',role:'user',text:'保留产品不变，让不锈钢表面更通透自然。'}, {id:'a1',role:'assistant',text:'可以。保留原有的光线和场景，只优化金属表面的反射与层次。\n\n### 这次修改的重点\n\n- 保留产品轮廓、结构与标识\n- 整理杂乱反光，让高光自然过渡\n- 保持环境色，避免过度提亮\n\n**建议提示词**\n\n优化不锈钢表面的通透度和细节，呈现干净、自然的长条柔光反射。保持产品外形、位置、原有光照和场景不变。'}];
  let selected='steel',busy=false,timer;
  const chat=()=>({connected:true,busy:false,status:'已连接 · 就绪',conversationId:selected,conversations,removedConversations:[],draft:'',draftImages:[],model:'gpt-6.1-sol',effort:'high',models:[{model:'gpt-6.1-sol',displayName:'GPT-6.1 Sol',defaultReasoningEffort:'medium',supportedReasoningEfforts:['low','medium','high','max'].map(reasoningEffort=>({reasoningEffort}))}],messages:selected==='new'?[]:messages,skills:[{name:'metal',label:'不锈钢质感优化',description:'保持产品不变，优化金属反射与细节',path:'review/metal'}]});
  const refs=[];
  function image(i){const c=document.createElement('canvas');c.width=180;c.height=120;const x=c.getContext('2d');x.fillStyle=['#b5bab2','#b4a38c','#7d9183','#bbb6ad'][i%4];x.fillRect(0,0,180,120);const g=x.createLinearGradient(35,0,140,0);g.addColorStop(0,'#67716c');g.addColorStop(.3,'#e3e7e0');g.addColorStop(.45,'#959f98');g.addColorStop(.7,'#f7f6ef');g.addColorStop(1,'#7f8981');x.fillStyle=g;x.beginPath();x.ellipse(90,73,52,24,0,0,7);x.fill();x.fillRect(38,42,104,30);x.fillStyle='#e4e8e0';x.beginPath();x.ellipse(90,42,52,14,0,0,7);x.fill();return c.toDataURL('image/png');}
  for(let i=0;i<3;i++)refs.push({name:'参考图'+(i+1)+'.png',dataUrl:image(i),width:180,height:120,mentionId:i+1});
  let theme='dark';
  function task(state){busy=state;emit({status:state?'正在生成 · 样板演示，不会提交真实任务':'就绪 · 样板未连接真实生成',stage:state?'generate':'idle',busy:state,pending:0,progressPercent:state?38:0,batchTotal:2,batchCurrent:1,batchLoaded:0});}
  const calls=[];
  const bridge={addEventListener(type,fn){if(type==='message')listeners.add(fn);},removeEventListener(type,fn){listeners.delete(fn);},postMessage(m){calls.push({command:m.command});setTimeout(()=>{let value=true;const d=m.data||{};
    switch(m.command){
      case 'init':value={settings,models,references:refs,apiKey:'isolated-review-only',panel:{pinned:false}};break;
      case 'ui-init':value={appearance:'ios',theme,panelSetupStatus:'样板 · 未连接 Photoshop',taskbar:{count:'2',mode:'auto',prompt:'让金属反光更干净，保留原有结构与场景。',promptMode:'direct',workflow:''}};break;
      case 'ui-theme':theme=d.theme;emit({uiTheme:theme});break;
      case 'flowith-state':value={available:true,authenticated:true,message:'样板连接 · 不提交真实任务',models:capabilities};break;
      case 'designflow-state':value={available:true,message:'隔离样板 · 不连接真实服务',version:'0.7.22',models:desModels,providers:{dreamina:{connected:true},libtv:{connected:false}},canvases:[]};break;
      case 'select-model':if(window.aiFillSandbox.failNext){window.aiFillSandbox.failNext=false;emit({id:m.id,ok:false,error:'样板切换失败，保留上次选择。'});return;}settings[settings.generationChannel+'Count']=d.count;settings.generationChannel=d.channel||'api';if(d.channel==='flowith')settings.flowithModel=d.model;else if(d.channel==='designflow')settings.designflowModel=d.model;else settings.imageModel=d.model;value={...settings};break;
      case 'select-resolution':settings[settings.generationChannel==='flowith'?'flowithSize':settings.generationChannel==='designflow'?'designflowSize':'resolution']=d.resolution;value={...settings};break;
      case 'channel-count':settings[(d.channel||settings.generationChannel)+'Count']=d.count;value={...settings};break;
      case 'flowith-settings':case 'designflow-settings':Object.assign(settings,d);value={...settings};break;
      case 'settings':Object.assign(settings,d.settings);value={...settings};break;
      case 'ui-taskbar':case 'expand':case 'reference-draft':case 'composer-metrics':case 'taskbar-activity':case 'taskbar-focus':case 'taskbar-size':break;
      case 'pin':value={pinned:!!d.pinned};break;
      case 'chat-init':value=chat();break;
      case 'chat-switch':selected=d.conversationId;value=chat();break;
      case 'chat-new':selected='new';value=chat();break;
      case 'chat-options':value=chat();break;
      case 'chat-draft':break;
      case 'taskbar-rest-state':value={taskbarResting:false};break;
      case 'taskbar-restore':emit({taskbarResting:false});break;
      case 'generate':task(true);clearTimeout(timer);timer=setTimeout(()=>task(false),3200);break;
      case 'cancel':clearTimeout(timer);task(false);break;
      case 'chat-open':parent.postMessage({review:'page',page:'chat'},location.origin==='null'?'*':location.origin);value={visible:true};break;
      case 'properties-open':parent.postMessage({review:'page',page:'properties'},location.origin==='null'?'*':location.origin);break;
      case 'designflow-toggle':value={visible:true};break;
      case 'copy-current-canvas':case 'chat-copy-current':value={width:2400,height:1600,bitDepth:8};break;
      case 'preview-current-canvas':value=refs[0];break;
      case 'update-state':case 'updates-state':case 'updates-init':value={currentVersion:'0.3.107',status:'样板不执行更新',busy:false};break;
      case 'chat-send':emit({chatState:{...chat(),status:'样板不调用语言模型'}});break;
      default:emit({id:m.id,ok:false,error:'此操作未在样板中启用，不会执行真实操作。'});return;
    }
    emit({id:m.id,ok:true,value});
  },0);}};
  window.chrome=window.chrome||{};window.chrome.webview=bridge;
  window.aiFillSandbox={emit,task,refs,image,calls,settings};
  window.addEventListener('message',e=>{if(e.source!==parent)return;const m=e.data||{};if(m.review==='theme'){theme=m.theme;emit({uiTheme:theme});}if(m.review==='rest')emit({taskbarResting:m.value});if(m.review==='busy')task(m.value);if(m.review==='settings')document.getElementById('settings-open')?.click();if(m.review==='error')emit({status:'连接中断，请检查服务后重试。草稿与参考图已保留。',busy:false,pending:0,stage:'error'});});
})();
