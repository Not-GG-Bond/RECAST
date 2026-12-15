'use strict';
// Startup panel. No modal lease, pixel reads, selection changes or timer polling.
module.exports = function subscribe(ps, request) {
  const app = ps.app;
  let ticket=0, timer, stopped=false, modal=false, sending=Promise.resolve(), topologyChanged=false;
  function send(payload) {
    sending=sending.then(()=>!stopped&&request('/v1/context',{canvasSignal:true,...payload})).catch(()=>{});
  }
  // No active layer, text style, shape or mask inspection. These flags drive
  // the original selection indicator and crop-specific Generate button.
  async function read(id){
    if(stopped||id!==ticket||modal)return;
    try{
      const docCount=app.documents.length,doc=docCount?app.activeDocument:null;
      const activeId=doc?doc.id:0;
      const payload={activeId,docCount,topologyChanged,modal:false};
      if(doc){
        payload.docName=doc.name;
        try{
          const [sel]=await ps.action.batchPlay([{_obj:'get',_target:[{_property:'selection'},{_ref:'document',_id:activeId}],_options:{dialogOptions:'dontDisplay'}}],{});
          if(stopped||id!==ticket||modal||app.activeDocument.id!==activeId)return;
          payload.flags=(sel?.selection?'1':'0')+(app.currentTool?.id==='cropTool'?'1':'0');
        }catch(_){ /* Document identity still wakes queued placement. */ }
      }
      if(stopped||id!==ticket||modal)return;
      topologyChanged=false;send(payload);
    }catch(_){ /* A closing document will send another notification. */ }
  }
  let dialog=false, toolSession='', inputRevision=0;
  function changed(event,detail){
    if(stopped)return;
    clearTimeout(timer);const id=++ticket;
    if(event==='close'||event==='open'){
      topologyChanged=true;
      // A completed document change ends any tool state left on the old canvas.
      if(toolSession){toolSession='';modal=dialog;send({modal});}
    }
    if(event==='modalStateChanged'||event==='toolModalStateChanged'){
      const state=detail?.state?._value??detail?.state;
      const entered=state==='enter'||(state==null && detail?.level>0);
      if(event==='toolModalStateChanged')inputRevision++;
      if(entered||state==='exit'||detail?.level===0){
        if(event==='modalStateChanged')dialog=Number.isFinite(detail?.level)?detail.level>0:entered;
        else toolSession=entered?String(detail?.tool?.ID||detail?.tool?.id||'unknown'):'';
        modal=dialog||!!toolSession;
        send({modal});
      }
    }
    if(!modal)timer=setTimeout(()=>read(id),190);
  }
  const events=['select','close','open','deselect','inverse','historyStateChanged','modalStateChanged','toolModalStateChanged','crop'];
  ps.action.addNotificationListener(events,changed);changed();
  const stopDisplay=require('./background-display.js').subscribe(ps,request,inside=>!toolSession && (inside || !dialog),()=>inputRevision);
  const stop=()=>{stopped=true;stopDisplay();++ticket;clearTimeout(timer);ps.action.removeNotificationListener(events,changed);};
  // A COM script can replace the active document without a notification.
  // Observe the host's cached caption revision only. No idle PS polling.
  let observed='';
  stop.observeHost=state=>{
    const a=state?.activity;
    if(stopped||modal||!state?.materialSession||state.canvasEventsProtocol!==1||!Number.isInteger(a?.materialViewRevision)||
       a.placing||a.photoshopExecuting||a.capturingReference)return;
    const key=state.materialSession+'/'+a.materialViewRevision;
    if(key===observed)return;
    observed=key;changed();
  };
  return stop;
};
