'use strict';
// The host owns all placement decisions. This adapter only describes the visible
// run and activates existing guarded actions; no polling, generation or PS writes.
(() => {
  function describe(m, canvas='', seconds=0) {
    const target=m.linkTarget || (m.busy ? m.taskList?.[0]?.document : '') || '';
    const idle={phase:'idle',target:canvas};
    const state=(phase,text,action='',detail='',progress=null)=>({phase,text,action,detail,progress,target});
    const loaded=Number(m.batchLoaded)||0, cached=Number(m.linkCached)||0, failed=Number(m.batchFailed)||0;
    const saved=Math.max(0,Number(m.batchSaved??(m.busy?0:loaded+cached))||0), total=Number(m.batchTotal)||0;
    if(m.busy){
      if(m.linkQueued)return state('queued','排队中','队列');
      const n=Math.max(0,Math.floor((Number(m.elapsedSeconds)||0)+seconds));
      const clock=[Math.floor(n/60),n%60].map(v=>String(v).padStart(2,'0')).join(':');
      const name=({capture:'读取画面',canvas:'等待读取画面',prepare:'准备图片',refine:'优化提示词',layering:'分层中',compose:'合成中',place:'正在回填',download:'下载中'})[m.stage]||'生成中';
      const countable=['generate','download'].includes(m.stage)&&total>0;
      return state('generating',`${name}  ${clock}`,'',countable?`${saved} / ${total} 张`:'',countable?Math.min(1,saved/total):null);
    }
    if(m.linkReview)return state('paused','写入结果待核对 · 已暂停','打开目录');
    if(m.pending>0){
      if(m.placementRunning)return state('placing',loaded?'正在回填':'正在回填首张','队列');
      if(m.placementPaused)return state('failed','图片已保存 · 回填暂停','重试回填');
      return state('waiting',window.recastPlacementText(m),'队列');
    }
    if(m.placementStopped)return state('paused','已停止回填 · 图片已保留','打开目录');
    if(m.stage==='error'||m.stage==='layer-error')return state('failed',m.status||'任务未完成','查看');
    if(m.linkCreation&&m.stage==='saved')return state('done',`创作已保存 ${saved} 张 · 请在创作中选图`,'打开目录');
    if(!m.batchId||!loaded||!['complete','partial'].includes(m.stage))return idle;
    const action=total>1?'看方案':'打开目录';
    if(failed)return state('partial',`已生成 ${saved} 张 · ${failed} 张失败`,action);
    const label=m.linkSelected>0&&loaded>1?`已应用方案 ${String(m.linkSelected).padStart(2,'0')}`:`已回填 ${loaded} 张`;
    return state('done',label+(cached?` · 缓存 ${cached} 张`:''),action);
  }
  if(typeof module!=='undefined'&&module.exports){module.exports=describe;return;}
  const $=id=>document.getElementById(id);
  let receiving=null,latest={}, canvas='', received=0, thumb='', current={}, dismissed='', afterRestore=null;
  const key=m=>[m.jobId,m.batchId,m.stage,m.linkSelected,m.linkCached,m.batchFailed,m.status].join('|');
  function paint(){
    const m=latest;
    current=describe(m,canvas,(performance.now()-received)/1000);
    if(dismissed===key(m)&&!m.busy&&!m.pending)current={phase:'idle',target:canvas};
    if(current.phase==='done'||current.phase==='partial'){
      current.thumbnail=thumb;
      if(current.target)current.target='结果位置 · '+current.target;
    }
    if(receiving&&!latest.busy&&!latest.pending)current=receiving;
    window.LinkShell.render(current);
  }
  function receive(m){
    if(typeof m.canvasLabel==='string'){canvas=m.canvasLabel;paint();}
    if(typeof m.busy!=='boolean'||m.status===undefined)return;
    if(m.batchId!==latest.batchId||m.linkSelected!==latest.linkSelected||m.busy)thumb='';
    if(m.busy||m.pending)dismissed='';
    latest=m;received=performance.now();paint();
  }
  function preview(id,item){
    if(id!==latest.batchId||latest.busy||!item?.selected||latest.linkSelected&&latest.linkSelected!==item.number)return;
    thumb=item.thumbnail||'';paint();
  }
  function reveal(){
    if(!afterRestore||window.aiFillResting?.active())return;
    const {action,id,job}=afterRestore;afterRestore=null;
    if(id!==latest.batchId||job!==latest.jobId)return;
    if(action==='队列'&&!$('queue-open')?.hidden&&$('queue-list')?.hidden)$('queue-open').click();
    if(action==='看方案')window.aiFillLayout?.showBatch(id);
    if(action==='查看')$('task-fix')?.focus();
  }
  window.addEventListener('link-status-action',e=>{
    if(!current.action||e.detail?.action!==current.action||e.detail?.phase!==current.phase)return;
    const action=current.action;
    if(action==='重试回填'){
      if(latest.placementPaused&&!latest.linkReview&&!$('place').hidden&&!$('place').disabled)$('place').click();
      return;
    }
    if(action==='打开目录'){$('outputs').click();return;}
    afterRestore={action,id:latest.batchId,job:latest.jobId};
    if(window.aiFillResting?.active())window.aiFillResting.restore(false);else reveal();
  });
  document.addEventListener('taskbar-resting-change',()=>requestAnimationFrame(reveal));
  $('prompt').addEventListener('input',()=>{if(!latest.busy&&!latest.pending){dismissed=key(latest);paint();}});
  window.chrome?.webview?.addEventListener('message',e=>receive(e.data));
  // Piggyback the existing clock, rather than adding a second timer or bridge call.
  window.LinkState={preview,inbox:value=>{receiving=value;paint();},tick:()=>{if(latest.busy)paint();}};
})();
