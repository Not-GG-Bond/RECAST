'use strict';
(async()=>{
 const checks=[],rows=[],images=[];let failure;
 const check=(ok,name)=>{if(!ok)throw Error(name);checks.push(name);};
 try{
 const W=160,H=120,subject=[38,175,215],bias=[12,-4,7];
 const canvas=()=>Object.assign(document.createElement('canvas'),{width:W,height:H});
 const load=async c=>{const im=new Image();await new Promise((yes,no)=>{im.onload=yes;im.onerror=no;im.src=typeof c==='string'?c:c.toDataURL();});return im;};
 const scene=(x,y,k)=>Math.round(120+28*Math.sin(x/8.3+k*.8)+21*Math.cos(y/7.1+k*.3)+16*Math.sin((x+y)/13.1));
 const isSubject=(x,y)=>x>=65&&x<95&&y>=45&&y<75;
 const make=(generated,b,driftOnlyLeft=false)=>{const c=canvas(),ctx=c.getContext('2d'),p=ctx.createImageData(W,H);for(let y=0;y<H;y++)for(let x=0;x<W;x++){const i=4*(y*W+x);for(let k=0;k<3;k++)p.data[i+k]=(generated&&isSubject(x,y)?subject[k]:scene(x,y,k))+(driftOnlyLeft&&x>=W/2?0:b[k]);p.data[i+3]=255;}ctx.putImageData(p,0,0);return c;};
 const pixels=c=>c.getContext('2d').getImageData(0,0,c.width,c.height).data;
 const plan={width:W,height:H,paddedWidth:W,paddedHeight:H,left:0,top:0,sourceSize:true,selectionFeatherFraction:0,colorMatchIntent:'preserve-original'};
 const mask=canvas(),mc=mask.getContext('2d');mc.fillRect(0,0,W,H);mc.clearRect(30,24,100,72);mc.fillRect(46,38,4,5);
 const ref=make(false,[0,0,0]);
 for(const mode of ['partial','full','smart-expand','material'])for(const drift of [bias,[0,0,0]]){
  const source=canvas(),sc=source.getContext('2d');sc.drawImage(ref,0,0);
  const currentMask=canvas(),cmc=currentMask.getContext('2d');cmc.drawImage(mask,0,0);
  const full=mode==='full'||mode==='material';
  if(mode==='smart-expand'){sc.clearRect(130,0,30,H);cmc.fillRect(0,0,W,H);cmc.clearRect(130,0,30,H);}
  const raw=make(true,drift),result=await composePatch(await load(raw),await load(currentMask),await load(source),{...plan,material:mode==='material'}, {fullImage:full,autoExpand:mode==='smart-expand',smartOutpaint:mode==='smart-expand'});
  const output=await load(result.image),out=canvas(),ctx=out.getContext('2d');const bleed=result.correction.bleed;
  if(bleed)ctx.drawImage(output,bleed.nativeX,bleed.nativeY,W,H,0,0,W,H);else ctx.drawImage(output,0,0);
  const p=pixels(out),rawPixels=pixels(raw),zones={subject:{n:0,error:0},background:{n:0,error:0}};
  // At feathered edges the WebView canvas quantizes premultiplied channels.
  // Compare the visible contribution, keeping the same tolerance for opaque RGB.
  let maxVisible=0;
  for(let y=0;y<H;y++)for(let x=0;x<W;x++){const i=4*(y*W+x);if(!p[i+3])continue;const s=isSubject(x,y),z=s?zones.subject:zones.background;for(let k=0;k<3;k++){
    const delta=Math.abs(p[i+k]-(s?subject[k]:scene(x,y,k)))*p[i+3]/255;
    z.error+=delta;if(!s)maxVisible=Math.max(maxVisible,delta);
  }z.n+=3;}
  check(result.correction.colorApplied===drift.some(Boolean),mode+': only nonzero proven drift enables correction');
  const mean=zones.background.error/zones.background.n;
  check(maxVisible<=1 && mean<.1,mode+': background RGB target retained, mean='+mean+' maxVisible='+maxVisible);
  if(mode!=='smart-expand')check(zones.subject.error/zones.subject.n<.1,mode+': new subject corrected without matching its old colour');
  if(mode==='partial'){const alpha=pixels(currentMask);check(p.every((v,i)=>i%4!==3||v===255-alpha[i]),'partial: exact authored mask and protected hole unchanged');}
  if(!drift.some(Boolean))check(p.every((v,i)=>i%4===3||!p[i-i%4+3]||(p[i-i%4+3]===255?v===rawPixels[i]:Math.abs(v-rawPixels[i])*p[i-i%4+3]/255<=1)),mode+': no drift keeps every visible generated RGB value');
  check(result.width===W&&result.height===H,mode+': raw returned dimensions remain original');
  rows.push({mode,drift,correction:result.correction,zones});
  if(drift.some(Boolean)){images.push({name:mode+'-before',data:raw.toDataURL()},{name:mode+'-after',data:out.toDataURL()});}
 }
 for(const intent of ['creative-lighting','unverified-intent']){
  const raw=make(true,bias),result=await composePatch(await load(raw),await load(mask),await load(ref),{...plan,colorMatchIntent:intent},{fullImage:true});
  check(!result.correction.colorApplied,intent+': no reference-colour override');
  const expected=pixels(raw);check(pixels(await decode(result.image)).every((v,i)=>v===expected[i]),intent+': deliberate lighting RGB is untouched');
 }
 async function decode(url){const c=canvas();c.getContext('2d').drawImage(await load(url),0,0);return c;}
 // Spatially conflicting shifts cannot license recolouring a new subject.
 const uneven=await composePatch(await load(make(true,bias,true)),await load(mask),await load(ref),plan,{fullImage:true});
 check(!uneven.correction.colorApplied,'nonuniform lighting is not a global cast');
 const transparent=canvas(),missing=await composePatch(await load(make(true,bias)),await load(mask),await load(transparent),plan,{fullImage:true});
 check(!missing.correction.colorApplied,'transparent/missing reference has no colour evidence');
 // Explicit LUT follows cast removal rather than being cancelled by matching.
 const originalPreset=userPresetPixels,table=await userPresetPixels();
 const raw=make(true,bias),result=await composePatch(await load(raw),await load(mask),await load(ref),{...plan,applyUserPreset:true},{fullImage:true});
 const expected=pixels(make(true,[0,0,0]));grade(expected,table);
 const out=pixels(await decode(result.image));check(out.every((v,i)=>v===expected[i]),'explicit user preset is applied after proven drift correction');
 userPresetPixels=originalPreset;
 let current=ref;
 for(let pass=0;pass<6;pass++){
  const raw=canvas(),rc=raw.getContext('2d');rc.drawImage(current,0,0);const rp=rc.getImageData(0,0,W,H);for(let i=0;i<rp.data.length;i+=4)for(let c=0;c<3;c++)rp.data[i+c]+=[2,-1,1][c];rc.putImageData(rp,0,0);
  const r=await composePatch(await load(raw),await load(mask),await load(current),plan,{fullImage:true});current=await decode(r.image);
  check(r.correction.colorApplied,'small consistent cast corrected on pass '+(pass+1));
 }
 const originalPixels=pixels(ref);check(pixels(current).every((v,i)=>v===originalPixels[i]),'six small per-request casts do not accumulate');
 const noisy=canvas(),nc=noisy.getContext('2d');nc.drawImage(ref,0,0);const np=nc.getImageData(0,0,W,H);for(let y=0;y<H;y++)for(let x=0;x<W;x++)for(let c=0;c<3;c++)np.data[4*(y*W+x)+c]+=(x+y)%2?1:-1;nc.putImageData(np,0,0);
 const noiseResult=await composePatch(await load(noisy),await load(mask),await load(ref),plan,{fullImage:true});
 check(!noiseResult.correction.colorApplied,'symmetric zero-mean pixel noise is not a small cast');
 check(pixels(await decode(noiseResult.image)).every((v,i)=>v===np.data[i]),'zero-mean noise remains untouched');
 const noisyCast=canvas(),ncc=noisyCast.getContext('2d'),ncp=new ImageData(np.data.slice(),W,H);for(let i=0;i<ncp.data.length;i+=4)for(let c=0;c<3;c++)ncp.data[i+c]+=[2,-1,1][c];ncc.putImageData(ncp,0,0);
 const noisyCorrection=await composePatch(await load(noisyCast),await load(mask),await load(ref),plan,{fullImage:true});
 check(noisyCorrection.correction.colorApplied,'small cast plus zero-mean texture noise is corrected');
 check(pixels(await decode(noisyCorrection.image)).every((v,i)=>v===np.data[i]),'small noisy cast corrected without denoising or changing texture');
 check(!patchMatch.globalCast(pixels(ref),pixels(make(false,bias)),null,W,H).reason,'distributed RGB evidence is recorded rather than a fixed a-star offset');
 }catch(e){failure=String(e.stack||e);}
 chrome.webview.postMessage({checks,rows,images,error:failure||null,boundary:'Real WebView Canvas + production composePatch. Synthetic known pixels; no PS/API/account/generation.'});
})();
