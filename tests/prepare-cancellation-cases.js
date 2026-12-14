'use strict';
(async()=>{try{
 const send=(command,extra={})=>chrome.webview.postMessage({command,...extra}),label=moveMaskFixtures.label;
 const check=(ok,text)=>{if(!ok)throw Error(text);send('test-pass',{text});},sleep=ms=>new Promise(r=>setTimeout(r,ms));
 const W=384,H=256,canvas=()=>Object.assign(document.createElement('canvas'),{width:W,height:H});
 const source=canvas(),sc=source.getContext('2d'),p=sc.createImageData(W,H);
 for(let i=0;i<p.data.length;i+=4){p.data[i]=80+i%113;p.data[i+1]=110+(i/4)%53;p.data[i+2]=130+(i/4)%29;p.data[i+3]=255;}sc.putImageData(p,0,0);
 const mask=canvas(),mc=mask.getContext('2d');mc.fillStyle='white';mc.fillRect(0,0,W,H);mc.clearRect(80,60,160,120);mc.fillRect(140,90,24,18);
 const plan={width:W,height:H,paddedWidth:W,paddedHeight:H,left:0,top:0,colorMatchIntent:'preserve-original',applyUserPreset:false};
 let serial=0;
 async function normalize(kind='partial',id='prepare-'+(++serial)){
  const fullImage=kind==='full',extra=kind==='feather'?{selectionContextFraction:.1,selectionFeatherFraction:.1}:kind==='expand'?{outpaintOverlap:.15}:{};
  const done=new Promise(resolve=>{const listener=e=>{if(e.data.testNormalized?.normalizeId===id){chrome.webview.removeEventListener('message',listener);resolve(e.data.testNormalized);}};chrome.webview.addEventListener('message',listener);});
  send('test-compose',{data:{normalizeId:id,operation:'prepare',images:[source.toDataURL()],mask:mask.toDataURL(),reference:source.toDataURL(),width:W,height:H,fullImage,autoExpand:kind==='expand',plan:{...plan,...extra}}});return done;
 }
 for(const kind of ['full','partial','feather','expand']){
  const r=await normalize(kind);check(!r.error,kind+' actual prepare returns image and authored mask');
  for(let i=0;i<r.images.length;i++)send('test-save',{name:'responsiveness-'+label+'-'+kind+'-'+i+'.png',image:r.images[i]});
  send('test-save',{name:'responsiveness-'+label+'-'+kind+'-mask.png',image:r.mask});
  if(r.selectionContext)send('test-save',{name:'responsiveness-'+label+'-'+kind+'-context.png',image:r.selectionContext});
  send('test-save-json',{name:'responsiveness-'+label+'-'+kind+'.json',value:{context:r.context,width:r.width,height:r.height,effectiveWidth:r.effectiveWidth,effectiveHeight:r.effectiveHeight}});
 }
 const id='prepare-stop-'+label,read=CanvasRenderingContext2D.prototype.getImageData;let cancelSent=false;
 CanvasRenderingContext2D.prototype.getImageData=function(...args){const result=read.apply(this,args);if(!cancelSent&&this.canvas.width===W){cancelSent=true;send('test-compose',{data:{cancelNormalizationId:id}});}return result;};
 const stopped=await normalize('partial',id);CanvasRenderingContext2D.prototype.getImageData=read;
 send('test-save-json',{name:'responsiveness-'+label+'-stop.json',value:{cancelSent,cancelled:stopped.cancelled===true,successImages:stopped.images?.length||0,error:stopped.error||'',boundary:'Production prepare message and Canvas; no PS/provider.'}});
 check(cancelSent&&stopped.cancelled===true&&!stopped.images,'Stop during actual prepare pixel pass prevents successful reply');
 const next=await normalize('partial');check(!next.error,'prepare recovers after Stop without stale cancellation');
 const blob=HTMLCanvasElement.prototype.toBlob;let once=true;
 HTMLCanvasElement.prototype.toBlob=function(callback,...args){if(once){once=false;setTimeout(()=>callback(null),0);return;}return blob.call(this,callback,...args);};
 const failed=await normalize('full');HTMLCanvasElement.prototype.toBlob=blob;
 check(!!failed.error&&!failed.images,'prepare PNG failure returns error without partial success');
 const recovered=await normalize('full');check(!recovered.error,'prepare recovers after PNG failure');
 send('test-complete');
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.stack||String(e)});}})();
