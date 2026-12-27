'use strict';
// Only a user click in Link may consume a ticket. DES cannot request writes,
// send arbitrary paths, or replace the captured document and layer identifiers.
(() => {
  const $=id=>document.getElementById(id), top=document.querySelector('.composer-top');
  if(!top||!window.chrome?.webview)return;
  const create=(tag,id,text='',parent=top)=>{
    const el=document.createElement(tag);el.id=id;el.textContent=text;
    if(tag==='button')el.type='button';parent.append(el);return el;
  };
  const receive=create('button','link-receive','接收图片');
  receive.title='从 DesignFlow 画布或僚机接收一张原图';
  const panel=create('section','link-inbox','',document.querySelector('.taskbar'));
  window.LinkInbox={active:()=>!panel.hidden};
  panel.hidden=true;panel.setAttribute('aria-label','接收图片');
  const preview=create('img','link-inbox-preview','',panel);preview.alt='待插入原图预览';preview.hidden=true;
  const copy=create('div','link-inbox-copy','',panel);
  const title=create('strong','link-inbox-title','',copy), target=create('div','link-inbox-target','',copy);
  title.setAttribute('role','status');
  const close=create('button','link-inbox-close','取消',panel), apply=create('button','link-inbox-apply','插入 PS',panel);
  const routes=create('div','link-inbox-routes','',copy);
  routes.hidden=true;
  routes.setAttribute('aria-label','改为接收助手投递的单张图片');
  for(const [route,label] of [['codex','Codex'],['antigravity','反重力']]){
    const button=create('button','link-route-'+route,'从'+label+'接收',routes);
    button.title='仅本次接收一张图片，仍需核对后插入';
    button.onclick=async()=>{
      if(working||!ticket||!armed||!preview.hidden)return;
      busy(true);
      try{
        const next=await window.aiFillChannelBridge.request('link-route',{ticket,route});
        if(!/^[a-f0-9]{32}$/.test(next?.ticket)||next.ticket===ticket)throw Error('未能切换来源，请重新接收。');
        ticket=next.ticket;routes.hidden=true;
        title.textContent='等待'+label+'投递一张图片 · 90 秒内有效';
        window.LinkState?.inbox({phase:'waiting',text:'等待'+label+'投图',target:target.textContent,action:'展开'});
      }catch(e){if(armed&&preview.hidden){try{await request('link-release');}catch{}end(e.message);}}
      finally{busy(false);}
    };
  }
  let ticket='',working=false,armed=false;
  const request=(command)=>window.aiFillChannelBridge.request(command,{ticket});
  function busy(flag){working=flag;close.disabled=apply.disabled=flag;receive.disabled=flag||!panel.hidden;}
  function end(msg=''){
    ticket='';armed=false;routes.hidden=true;panel.hidden=!msg;apply.hidden=preview.hidden=true;preview.removeAttribute('src');
    title.textContent=msg;target.textContent=target.title='';close.textContent='关闭';busy(false);
    window.LinkState?.inbox(null);
  }
  receive.onclick=async()=>{
    if(working||!panel.hidden)return;
    end('正在核对 Photoshop 目标…');busy(true);document.activeElement?.blur();
    try{
      const result=await request('link-arm');
      if(!/^[a-f0-9]{32}$/.test(result?.ticket)||!result.target)throw Error('未能锁定目标');
      ticket=result.ticket;armed=true;routes.hidden=false;close.textContent='取消';target.textContent=target.title=result.target;
      title.textContent='90 秒内，在画布或僚机点「发到 PS」';
      window.LinkState?.inbox({phase:'waiting',text:'等待接收图片',target:result.target,action:'展开'});
    }catch(e){end(e.message);}finally{busy(false);}
  };
  close.onclick=async()=>{
    if(working)return;
    if(!ticket){end();return;}
    busy(true);try{await request('link-release');end();}catch(e){end(e.message);}finally{busy(false);}
  };
  apply.onclick=async()=>{
    if(!armed||!ticket||working||preview.hidden)return;
    armed=false;busy(true);title.textContent='正在插入新图层…';
    window.LinkState?.inbox({phase:'placing',text:'正在插入新图层',target:target.textContent});
    try{
      const result=await request('link-apply');
      if(!Number.isInteger(result?.layerId)||result.layerId<=0)throw Error('未收到图层编号，请先核对 PS，不要重复插入。');
      end('已插入新图层 · 可在 PS 一步撤销');
    }catch(e){end(e.outcomeUnknown?'未确认写入结果，请先核对 PS，不要重复插入。':e.message);}
    finally{busy(false);}
  };
  chrome.webview.addEventListener('message',({data:m})=>{
    if(!ticket||!armed)return;
    if(m.linkEnded===ticket){end(m.reason||'已停止接收');return;}
    if(m.linkPreview!==ticket||!/^data:image\/(png|jpeg);base64,/i.test(m.thumbnail))return;
    routes.hidden=true;preview.src=m.thumbnail;preview.hidden=false;apply.hidden=false;title.textContent='确认位置 · 等比居中，新建图层';
    window.LinkState?.inbox({phase:'done',text:'已收到图片 · 待确认',target:target.textContent,thumbnail:m.thumbnail,action:'核对位置'});
  });
  document.addEventListener('keydown',e=>{
    if(panel.hidden)return;
    if(e.key==='Escape'||(e.key==='Enter'&&(e.ctrlKey||e.metaKey))){e.preventDefault();e.stopImmediatePropagation();if(!working&&e.key==='Escape')close.click();}
  },true);
})();
