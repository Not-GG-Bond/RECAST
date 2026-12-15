'use strict';
// Startup panel. No modal lease, pixel reads, selection changes or timer polling.
module.exports = function subscribe(ps, request) {
  const app = ps.app;
  let ticket=0, timer, stopped=false, modal=false, sending=Promise.resolve(), topologyChanged=false;
  function send(payload) {
    sending=sending.then(()=>!stopped&&request('/v1/context',{sceneSignal:true,...payload})).catch(()=>{});
  }
  const num=(v,f)=>Number.isFinite(Number(v?._value??v))?Number(v?._value??v):f;
  function rgb(c){return c && [c.red,c.grain??c.green,c.blue].every(Number.isFinite)?'#'+[c.red,c.grain??c.green,c.blue].map(x=>Math.max(0,Math.min(255,Math.round(x))).toString(16).padStart(2,'0')).join(''):null;}
  async function read(id){
    try {
      if(id!==ticket||modal)return;
      const topology=topologyChanged;
      // Repeat the non-modal state with every complete snapshot. This also
      // recovers a lost exit notification after the local bridge reconnects.
      const snapshot=payload=>send({idleSnapshot:true,...payload});
      if(!app.documents.length){topologyChanged=false;snapshot({scene:null,activeId:0,docCount:0,topologyChanged:topology});return;}
      const doc=app.activeDocument, layers=doc.activeLayers;
      const identity={activeId:doc.id,docCount:app.documents.length,topologyChanged:topology};
      if(layers.length!==1){topologyChanged=false;snapshot({scene:null,...identity});return;}
      const layer=layers[0], docId=doc.id, layerId=layer.id;
      const target=[{_ref:'document',_id:docId}];
      const [q,sel]=await ps.action.batchPlay([
        [{_ref:'layer',_id:layerId},...target],[{_property:'selection'},...target]
      ].map(_target=>({_obj:'get',_target,_options:{dialogOptions:'dontDisplay'}})),{});
      if(id!==ticket||modal||app.activeDocument.id!==docId||doc.activeLayers[0]?.id!==layerId)return;
      topologyChanged=false;
      if(q.layerID!==layerId || q._obj==='error'){snapshot({scene:null,...identity});return;}
      const tool=app.currentTool?.id, crop=tool==='cropTool', selected=!!sel?.selection;
      // Photoshop 27 reports selected channel indices on the layer. The same
      // index can designate a different channel after changing layers.
      const channel=q.targetChannels?.length===1?q.targetChannels[0]:null;
      let isMask=!!q.hasUserMask && channel?._value==='mask';
      if(!crop && !selected && q.hasUserMask && Number.isInteger(channel?._index)){
        const [mask]=await ps.action.batchPlay([{_obj:'get',_target:[{_property:'itemIndex'},{_ref:'channel',_enum:'channel',_value:'mask'},...target],_options:{dialogOptions:'dontDisplay'}}],{});
        if(id!==ticket||modal||app.activeDocument.id!==docId||doc.activeLayers[0]?.id!==layerId)return;
        isMask=mask?.itemIndex===channel._index;
      }
      const kind=crop?'crop':selected?'selection':isMask?'mask':q.textKey?'text':q.layerKind===4?'shape':[1,5].includes(q.layerKind)?'pixel':'';
      const scene={docId,layerId,docName:doc.name,kind,flags:(selected?'1':'0')+(crop?'1':'0')};
      if(kind==='text'){
        const t=q.textKey,style=t.textStyleRange?.[0]?.textStyle||{},para=t.paragraphStyleRange?.[0]?.paragraphStyle;
        // Match the host snapshot: text metrics in points, document resolution in pixels/inch.
        let ppi;
        try{ppi=num(doc.resolution,null);}catch(_){}
        if(ppi>0)scene.ppi=ppi;
        function points(value,fallback){
          const n=num(value,fallback);
          if(value?._unit!=='pixelsUnit')return n;
          return scene.ppi && Number.isFinite(n)?n*72/scene.ppi:fallback;
        }
        Object.assign(scene,{font:style.fontName,face:style.fontStyleName,fontId:style.fontPostScriptName,size:points(style.size,null),color:rgb(style.color),align:para?.align?._value,
          leading:style.autoLeading?'自动':points(style.leading,'自动'),tracking:num(style.tracking,0),vertical:num(style.verticalScale,100),mixed:t.textStyleRange?.length>1});
      }else if(kind==='shape'){
        const stroke=q.AGMStrokeStyleInfo||{};
        const corners=q.keyOriginType?.length===1 && q.keyOriginType[0]?.keyOriginRRectRadii;
        if(corners)scene.radius=num(corners.topLeft,null);
        Object.assign(scene,{fill:rgb(q.adjustment?.[0]?.color),stroke:stroke.strokeEnabled?rgb(stroke.strokeStyleContent?.color):null,width:num(stroke.strokeStyleLineWidth,0),dash:!!stroke.strokeStyleLineDashSet?.length});
      }else if(kind==='mask')Object.assign(scene,{density:Math.round(num(q.userMaskDensity,255)*100/255),feather:num(q.userMaskFeather,0)});
      snapshot({scene,...identity});
    }catch(_){if(id===ticket)send({scene:null});}
  }
  let dialog=false, toolSession='';
  function changed(event,detail){
    if(stopped)return;
    clearTimeout(timer);const id=++ticket;
    if(event==='close'||event==='open'){
      topologyChanged=true;
      // A completed document change ends any tool state left on the old canvas.
      if(toolSession){toolSession='';modal=dialog;send({modal,tool:'',dialog});}
    }
    if(event==='modalStateChanged'||event==='toolModalStateChanged'){
      const state=detail?.state?._value??detail?.state;
      const entered=state==='enter'||(state==null && detail?.level>0);
      if(entered||state==='exit'||detail?.level===0){
        if(event==='modalStateChanged')dialog=Number.isFinite(detail?.level)?detail.level>0:entered;
        else toolSession=entered?String(detail?.tool?.ID||detail?.tool?.id||'unknown'):'';
        modal=dialog||!!toolSession;
        send({modal,tool:dialog?'':toolSession,dialog});
      }
    }
    if(!modal)timer=setTimeout(()=>read(id),190);
  }
  const events=['select','make','delete','close','open','set','deselect','inverse','undo','redo','historyStateChanged','imageSize','modalStateChanged','toolModalStateChanged','crop','transform','placedLayerReplaceContents'];
  ps.action.addNotificationListener(events,changed);changed();
  const stopDisplay=require('./background-display.js').subscribe(ps,request,inside=>!toolSession && (inside || !dialog));
  const stop=()=>{stopped=true;stopDisplay();++ticket;clearTimeout(timer);ps.action.removeNotificationListener(events,changed);};
  // A COM script can replace the active document without a notification.
  // Observe the host's cached caption revision only. No idle PS polling.
  let observed='';
  stop.observeHost=state=>{
    const a=state?.activity;
    if(stopped||modal||!state?.materialSession||state.contextToolsProtocol!==1||!Number.isInteger(a?.materialViewRevision)||
       a.placing||a.photoshopExecuting||a.capturingReference)return;
    const key=state.materialSession+'/'+a.materialViewRevision;
    if(key===observed)return;
    observed=key;changed();
  };
  return stop;
};
