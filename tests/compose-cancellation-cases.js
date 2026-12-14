'use strict';
(async()=>{try{
 const send=(command,extra={})=>chrome.webview.postMessage({command,...extra}),label=moveMaskFixtures.label;
 const c=document.createElement('canvas');c.width=c.height=256;const ctx=c.getContext('2d');ctx.fillStyle='#7890a8';ctx.fillRect(0,0,256,256);const image=c.toDataURL();
 const original=typeof patchAnalysis==='function'?patchAnalysis:null;
 const id='cancel-composition-'+label;let cancels=0;
 if(original)patchAnalysis=async function(...args){if(!cancels++){send('test-compose',{data:{cancelNormalizationId:id}});await new Promise(r=>setTimeout(r,40));}return original(...args);};
 const done=new Promise(resolve=>{const listener=e=>{if(e.data.testNormalized?.normalizeId===id){chrome.webview.removeEventListener('message',listener);resolve(e.data.testNormalized);}};chrome.webview.addEventListener('message',listener);});
 if(!original)setTimeout(()=>send('test-compose',{data:{cancelNormalizationId:id}}),20);
 send('test-compose',{data:{normalizeId:id,operation:'compose',images:[image],reference:image,width:256,height:256,fullImage:true,plan:{width:256,height:256,paddedWidth:256,paddedHeight:256,left:0,top:0,colorMatchIntent:'preserve-original',applyUserPreset:true}}});
 const r=await done;if(original)patchAnalysis=original;
 send('test-save-json',{name:'responsiveness-'+label+'-cancel.json',value:{cancelRequested:true,cancelled:r.cancelled===true,successImages:r.images?.length||0,error:r.error||'',boundary:'Actual app normalizer receives native cancellation message; no Photoshop/provider.'}});
 if(r.cancelled===true&&!r.images)send('test-pass',{text:'cancelled normalizer does not encode or return a successful result'});else send('test-phase',{text:'BASELINE: cancellation ignored; successful result still returned'});
 send('test-complete');
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.stack||String(e)});}})();
