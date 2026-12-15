'use strict';
// The host issues exactly one claim per prepared display. No commands, paths,
// source images or prompts flow from the network into the Photoshop API.
const integer=x=>Number.isSafeInteger(x)&&x>0;
async function state(ps,s){
  const docs=Array.from(ps.app.documents),target=docs.find(d=>d.id===s.document);
  const active=ps.app.activeDocument;
  if(s.fixtureOnly!==false&&(docs.length!==2||target?.name!=='RECAST fixture B 115'||active?.name!=='RECAST fixture A 115'||
    docs.some(d=>!integer(d.width)||!integer(d.height)||d.width>512||d.height>512)))return null;
  if(!target||!target.name||target.name!==s.name||!integer(s.active)||s.active===s.document||ps.app.activeDocument.id!==s.active||
    target.width!==s.width||target.height!==s.height||!integer(s.layer)||!integer(s.history))return null;
  const doc={_ref:'document',_id:s.document};
  const [layer,history]=await ps.action.batchPlay([
    {_obj:'get',_target:[{_ref:'layer',_id:s.layer},doc]},
    {_obj:'get',_target:[{_ref:'historyState',_enum:'ordinal',_value:'targetEnum'},doc]}
  ],{continueOnError:false});
  if(layer?.layerID!==s.layer||layer.layerKind!==1||!/^RECAST · [a-f0-9]{32}$/.test(layer.name)||
    layer.hasUserMask||layer.hasVectorMask||layer.visible!==true||layer.layerLocking?.protectAll||
    !integer(history?.ID)||ps.app.activeDocument.id!==s.active)return null;
  return {marker:layer.name,history:history.ID};
}
async function readback(ps,s,bounds,expected){
  const {left,top,width,height}=bounds;
  const result=await ps.imaging.getPixels({documentID:s.document,layerID:s.layer,sourceBounds:{left,top,right:left+width,bottom:top+height},colorSpace:'RGB',colorProfile:'sRGB IEC61966-2.1',componentSize:8,applyAlpha:false});
  const image=result.imageData;
  try{
    const position=result.sourceBounds;
    if(position?.left!==left||position?.top!==top||image.width!==width||image.height!==height||![3,4].includes(image.components))return false;
    const pixels=new Uint8Array(await image.getData({chunky:true}));
    if(pixels.length!==width*height*image.components)return false;
    for(let i=0,j=0;i<expected.length;i+=4,j+=image.components){
      if(i && i%1048576===0)await new Promise(resolve=>setTimeout(resolve,0));
      const alpha=expected[i+3];
      if((image.components===4?pixels[j+3]:255)!==alpha)return false;
      if(alpha)for(let n=0;n<3;n++)if(Math.abs(pixels[j+n]-expected[i+n])>1)return false;
    }
    return true;
  }finally{image.dispose();}
}
async function display(ps,send,s,current){
  if(!s||!current())return false;
  const first=await state(ps,s);if(!first)return false;
  const request=(displayRequest,extras={})=>send('/v1/context',{displayRequest,marker:first.marker,lease:s.lease,...extras});
  if(first.history!==s.history){await request('reject');return false;}
  const data=await request('pixels');if(!data||!current())return false;
  const {width,height,left,top,rgba}=data;
  if(!integer(width)||!integer(height)||width*height>16777216||![left,top].every(n=>Number.isSafeInteger(n)&&n>=0)||
    left+width>s.width||top+height>s.height||typeof rgba!=='string'||rgba.length!==Math.ceil(width*height*4/3)*4)return false;
  const bytes=new Uint8Array(width*height*4);
  let offset=0;
  for(let start=0;start<rgba.length;start+=262144){
    const chunk=atob(rgba.slice(start,start+262144));
    for(let i=0;i<chunk.length;i++)bytes[offset++]=chunk.charCodeAt(i);
    if(start%2097152===0 && start>0){await new Promise(resolve=>setTimeout(resolve,0));if(!current())return false;}
  }
  if(offset!==bytes.length)return false;
  const image=await ps.imaging.createImageDataFromBuffer(bytes,{width,height,components:4,colorSpace:'RGB',colorProfile:'sRGB IEC61966-2.1'});
  let issued=false,attempted=false,verified=false,history=0;
  try{
    if(!current()||ps.app.activeDocument.id!==s.active)return false;
    const started=Date.now();
    if(!await request('claim'))return false;
    issued=true;
    if(!current()||ps.app.activeDocument.id!==s.active||Date.now()-started>250)return false;
    await ps.core.executeAsModal(async ctx=>{
      const next=await state(ps,s);
      // Acquiring executeAsModal itself can emit modalStateChanged. The
      // exclusive scope still must not overlap a drawing or type session.
      if(!next||next.marker!==first.marker||next.history!==s.history||ctx.isCancelled||!current(true)||Date.now()-started>250)return;
      attempted=true;
      await ps.imaging.putPixels({documentID:s.document,layerID:s.layer,imageData:image,targetBounds:{left,top},replace:true});
      if(ctx.isCancelled||ps.app.activeDocument.id!==s.active)return;
      const after=await state(ps,s);
      if(!ctx.isCancelled&&after&&after.history!==first.history&&after.marker===first.marker)history=after.history;
    },{commandName:'RECAST · 后台回填',timeOut:1,interactive:true});
    // Read-only pixel verification must not hold Photoshop's modal lease.
    // Never consume an edit made after the write as our own history state.
    if(history && ps.app.activeDocument.id===s.active && await readback(ps,s,data,bytes)){
      const finalState=await state(ps,s);
      verified=!!finalState && finalState.marker===first.marker && finalState.history===history;
    }
    return verified;
  }finally{
    try{image.dispose();}finally{if(issued)await request('finish',{verified,history,untouched:!attempted});}
  }
}
function subscribe(ps,send,current,revision=()=>0){
  let stopped=false,timer;
  async function listen(){
    if(stopped)return;
    let delay=1500;
    try{
      const offer=await send('/v1/context',{displayRequest:'listen',protocol:2});
      if(stopped)return;
      if(offer?.disabled){timer=setTimeout(listen,15000);return;}
      delay=offer?900:250;
      if(offer){const before=revision();await display(ps,send,offer,inside=>!stopped&&before===revision()&&current(inside));}
    }catch(_){delay=4500;}
    if(!stopped)timer=setTimeout(listen,delay);
  }
  listen();return ()=>{stopped=true;clearTimeout(timer);};
}
module.exports={display,subscribe};
