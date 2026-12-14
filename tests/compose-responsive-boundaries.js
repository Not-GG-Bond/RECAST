'use strict';
(async()=>{try{
  const send=(command,extra={})=>chrome.webview.postMessage({command,...extra}),label=window.moveMaskFixtures.label;
  const check=(ok,name)=>{if(!ok)throw Error(name);send('test-pass',{text:name});};
  const W=192,H=128,canvas=()=>Object.assign(document.createElement('canvas'),{width:W,height:H});
  function make(shift=0){const c=canvas(),ctx=c.getContext('2d'),p=ctx.createImageData(W,H);for(let i=0;i<p.data.length;i+=4){p.data[i]=80+(i%100)+shift;p.data[i+1]=100+((i/4)%70);p.data[i+2]=120+((i/4)%50);p.data[i+3]=255;}ctx.putImageData(p,0,0);return c;}
  const source=make(),raw=make(6),mask=canvas(),mc=mask.getContext('2d');mc.fillStyle='white';mc.fillRect(0,0,W,H);mc.clearRect(24,24,144,80);mc.fillRect(70,52,12,10);
  const base={width:W,height:H,paddedWidth:W,paddedHeight:H,left:0,top:0,colorMatchIntent:'preserve-original',applyUserPreset:true};
  let serial=0;
  async function normalize(plan=base,extra={}){const normalizeId='boundaries-'+(++serial),done=new Promise(resolve=>{const on=e=>{if(e.data.testNormalized?.normalizeId===normalizeId){chrome.webview.removeEventListener('message',on);resolve(e.data.testNormalized);}};chrome.webview.addEventListener('message',on);});send('test-compose',{data:{normalizeId,operation:'compose',images:[raw.toDataURL()],reference:source.toDataURL(),mask:mask.toDataURL(),width:W,height:H,fullImage:true,plan,...extra}});return done;}
  for(const [name,plan,extra] of [
    ['full',base,{}],['hard-holes',base,{fullImage:false}],
    ['feather',{...base,selectionFeatherFraction:.1},{fullImage:false}],
    ['material',{...base,material:true},{}],['expand',{...base,outpaintOverlap:.15},{fullImage:false,autoExpand:true}]
  ]){const r=await normalize(plan,extra);check(!r.error,name+' normalizes through the real app protocol');send('test-save',{name:'responsiveness-'+label+'-'+name+'.png',image:r.images[0]});send('test-save-json',{name:'responsiveness-'+label+'-'+name+'.json',value:r.corrections});}
  if(typeof patchAnalysis==='function'){
    const current=await normalize(),worker=patchAnalysisWorker;
    check(worker instanceof Worker,'local worker actually loads under the production CSP');
    const simultaneous=await Promise.all([normalize(),normalize({...base,applyUserPreset:false})]);
    check(!simultaneous.some(x=>x.error)&&simultaneous[0].images[0]===current.images[0],'concurrent normalizers preserve response ownership and pixel data');
    stopPatchAnalysis(new Error('injected unavailable worker'));const fallback=await normalize();
    check(!fallback.error&&fallback.images[0]===current.images[0]&&patchAnalysisPending.size===0,'worker unavailable uses identical pure algorithm and clears pending jobs');
    const original=HTMLCanvasElement.prototype.toBlob;
    HTMLCanvasElement.prototype.toBlob=function(callback){setTimeout(()=>callback(null),0);};
    const failed=await normalize();HTMLCanvasElement.prototype.toBlob=original;
    check(!!failed.error&&!failed.images,'failed PNG encoder returns an error, never an empty success');
    const recovered=await normalize();check(!recovered.error&&recovered.images[0]===current.images[0],'next normalization succeeds after an encoder failure');
    const NativeReader=FileReader;
    window.FileReader=class{readAsDataURL(){queueMicrotask(()=>this.onerror());}};
    const readFailed=await normalize();window.FileReader=NativeReader;
    check(!!readFailed.error&&!readFailed.images,'FileReader error reaches the actual normalized response');
    const readRecovered=await normalize();check(!readRecovered.error&&readRecovered.images[0]===current.images[0],'next normalization succeeds after a FileReader failure');
    // No animation-frame dependency or scheduler API is required when hidden.
    const small=new Uint8ClampedArray(2*256*1024*4);let calls=0;
    const schedulerDescriptor=Object.getOwnPropertyDescriptor(globalThis,'scheduler');
    Object.defineProperty(globalThis,'scheduler',{configurable:true,value:undefined});
    await patchPixelPass(small,part=>{part[0]=19;calls++;});
    if(schedulerDescriptor)Object.defineProperty(globalThis,'scheduler',schedulerDescriptor);else delete globalThis.scheduler;
    check(calls===2&&small[0]===19&&small[256*1024*4]===19,'hidden-compatible timer fallback visits each chunk exactly once');
  }
  send('test-complete');
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.stack||String(e)});}})();
