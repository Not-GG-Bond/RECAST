'use strict';
(async()=>{try{
 const send=(command,extra={})=>chrome.webview.postMessage({command,...extra}),label=moveMaskFixtures.label;
 const check=(ok,text)=>{if(!ok)throw Error(text);send('test-pass',{text});},sleep=ms=>new Promise(r=>setTimeout(r,ms));
 const c=document.createElement('canvas');c.width=c.height=256;const ctx=c.getContext('2d');ctx.fillStyle='#7890a8';ctx.fillRect(0,0,256,256);const image=c.toDataURL();
 const plan={width:256,height:256,paddedWidth:256,paddedHeight:256,left:0,top:0,colorMatchIntent:'preserve-original',applyUserPreset:true};
 const replies=new Map();
 chrome.webview.addEventListener('message',e=>{const r=e.data.testNormalized;if(r)replies.set(r.normalizeId,(replies.get(r.normalizeId)||0)+1);});
 const cancel=id=>send('test-compose',{data:{cancelNormalizationId:id}});
 function normalize(id){const done=new Promise(resolve=>{const listener=e=>{if(e.data.testNormalized?.normalizeId===id){chrome.webview.removeEventListener('message',listener);resolve(e.data.testNormalized);}};chrome.webview.addEventListener('message',listener);});send('test-compose',{data:{normalizeId:id,operation:'compose',images:[image],reference:image,width:256,height:256,fullImage:true,plan}});return done;}
 const original=patchAnalysis;let id='cancel-'+label,cancelOnce=false;
 patchAnalysis=async function(...args){if(!cancelOnce){cancelOnce=true;cancel(id);await sleep(40);}return original(...args);};
 const first=await normalize(id);patchAnalysis=original;
 check(first.cancelled===true&&!first.images,'native cancel during analysis prevents final image response');
 const warm=await normalize('warm-'+label);check(!warm.error,'next normalizer succeeds after cancellation');
 const worker=patchAnalysisWorker,post=worker.postMessage;
 worker.postMessage=()=>{};const stop=new AbortController(),data=new Uint8ClampedArray(4*16*16);
 const waiting=patchAnalysis('globalCast',[data,data,null,16,16],()=>{},stop.signal);
 check(patchAnalysisPending.size===1,'analysis is actually waiting at worker boundary');
 stop.abort();let aborted=false;try{await waiting;}catch(e){aborted=e.name==='AbortError';}worker.postMessage=post;
 check(aborted&&patchAnalysisPending.size===0&&!patchAnalysisDisabled&&patchAnalysisWorker===worker,'cancel removes its waiter and timeout without disabling shared worker');
 const other=await normalize('other-'+label);check(!other.error&&other.images[0]===warm.images[0],'unrelated request returns identical output on same worker');
 const chunks=new Uint8ClampedArray(3*256*1024*4),chunkStop=new AbortController();let visits=0,chunkCancelled=false;
 try{await patchPixelPass(chunks,part=>{part[0]=19;visits++;chunkStop.abort();},chunkStop.signal);}catch(e){chunkCancelled=e.name==='AbortError';}
 check(chunkCancelled&&visits===1&&chunks[256*1024*4]===0,'pixel cancellation stops before next chunk');
 const nativeBlob=HTMLCanvasElement.prototype.toBlob;id='png-cancel-'+label;
 HTMLCanvasElement.prototype.toBlob=function(callback,type){const self=this;cancel(id);setTimeout(()=>nativeBlob.call(self,callback,type),50);};
 const encoded=await normalize(id);HTMLCanvasElement.prototype.toBlob=nativeBlob;await sleep(80);
 check(encoded.cancelled===true&&!encoded.images&&replies.get(id)===1,'PNG callback after Stop cannot post late success');
 cancel('unknown-normalizer-id');const after=await normalize('after-'+label);
 check(!after.error&&after.images[0]===warm.images[0],'unknown and stale cancellation IDs preserve later work');
 send('test-save-json',{name:'responsiveness-'+label+'-cancel-boundaries.json',value:{cancelled:first.cancelled,lateSuccess:false,workerPending:patchAnalysisPending.size,boundary:'Real production app normalizer; native message loop; no PS or provider.'}});
 send('test-complete');
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.stack||String(e)});}})();
