'use strict';
// Read only the active document composite. The host maps its screen pixels
// using Photoshop's view transform. Only the pixel read requires a modal scope.
module.exports = function startMaterial(ps) {
  let revision = 0, imageKey = '', timer, running = false, stopped = false;
  let contentRevision = 0, lastSession = '', dirty = true, checking = false, lastView = -1;
  const url = 'http://localhost:35867/v1/';
  async function post(data) {
    const reply = await fetch(url+'material', {method:'POST', headers:{'Content-Type':'application/json','X-RECAST-Panel':'1'},
      body:JSON.stringify({...data,panelRevision:'paged-cards-0145'})});
    if (!reply.ok || !(await reply.json()).ok) throw new Error('Host unavailable');
  }
  async function refresh() {
    if (running || stopped) return;
    running = true;
    const ticket = revision;
    let stage = 'health';
    try {
      const reply = await fetch(url+'health');
      const health = await reply.json(), activity = health.activity || {};
      if (!reply.ok || !health.ok || health.product !== 'RECAST' || health.uiAppearance === 'classic' || activity.placing || activity.photoshopExecuting || activity.capturingReference) return;
      stage = 'document';
      if (!ps.app.documents.length) {imageKey=''; await post({clear:true}); dirty=false; lastSession=health.materialSession;lastView=activity.materialViewRevision;return;}
      const doc = ps.app.activeDocument, id = doc.id;
      stage = 'view';
      const props = await ps.action.batchPlay(['viewInfo','viewTransform'].map(_property=>({_obj:'get',
        _target:[{_property},{_ref:'document',_id:id}],_options:{dialogOptions:'dontDisplay'}})),{});
      const bounds=props[0].viewInfo.activeView.globalBounds, transform=props[1].viewTransform;
      const number=v=>Number(v && v._value !== undefined ? v._value : v);
      const data={id,width:doc.width,height:doc.height,view:[bounds.left,bounds.top,bounds.right,bounds.bottom].map(number),matrix:transform.map(number)};
      data.viewRevision=activity.materialViewRevision;
      const key=[id,contentRevision,health.materialSession,activity.materialViewRevision].join('/');
      if (key !== imageKey) {
        stage = 'pixels';
        const scale=Math.min(1,1400/Math.max(doc.width,doc.height));
        const pixels=await ps.core.executeAsModal(()=>ps.imaging.getPixels({documentID:id,sourceBounds:{left:0,top:0,right:doc.width,bottom:doc.height},
          targetSize:{width:Math.max(1,Math.round(doc.width*scale)),height:Math.max(1,Math.round(doc.height*scale))},
          componentSize:8,colorSpace:'RGB',colorProfile:'sRGB IEC61966-2.1',applyAlpha:true}),
          {commandName:'RECAST · 读取玻璃背景',timeOut:1});
        try {
          stage = 'encode';
          data.jpeg=await ps.imaging.encodeImageData({imageData:pixels.imageData,base64:true});
          data.source=pixels.sourceBounds;
        } finally { pixels.imageData.dispose(); }
      }
      stage = 'deliver';
      if (!stopped && ticket === revision && ps.app.activeDocument.id === id) {
        await post(data); imageKey=key; dirty=ticket!==revision; lastSession=health.materialSession;lastView=activity.materialViewRevision;
      }
    } catch(error) {
      imageKey='';
      if(stage!=='health')try{await post({clear:true,stage,error:String(error.message||error).slice(0,160)});}catch{}
    }
    finally { running=false; if (!stopped && ticket!==revision) schedule(); }
  }
  function schedule() { clearTimeout(timer); timer=setTimeout(refresh,200); }
  function change(name) {
    if (!['select','zoom','scroll','rotateView'].includes(name)) contentRevision++;
    revision++; dirty=true; schedule();
  }
  const events=['open','close','select','historyStateChanged','zoom','scroll','rotateView','canvasSize','crop'];
  ps.action.addNotificationListener(events,change);
  // Host restarts are independent from panel lifetime. Retry the handshake
  // without inspecting any Photoshop properties while the host is offline.
  const retry=setInterval(async()=>{
    if (checking || running || stopped) return;
    if (dirty) {schedule();return;}
    checking=true;
    try {
      const health=await (await fetch(url+'health')).json();
      if (health.ok && health.product==='RECAST' && (lastSession!==health.materialSession || lastView!==health.activity?.materialViewRevision) && health.uiAppearance!=='classic') {dirty=true;schedule();}
    } catch {} finally {checking=false;}
  },850);
  schedule();
  return ()=>{stopped=true;clearTimeout(timer);clearInterval(retry);ps.action.removeNotificationListener(events,change);};
};
