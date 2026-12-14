'use strict';
(async()=>{try {
  const send=(command,extra={})=>chrome.webview.postMessage({command,...extra});
  const fixture=window.moveMaskFixtures||{};
  const report={cases:[],boundary:'Production app normalizer and real WebView Canvas; hidden private desktop; no Photoshop or user input.'};
  let canvasTimings=null,phaseEvents=[];
  const post=chrome.webview.postMessage.bind(chrome.webview);
  chrome.webview.postMessage=function(message){const start=performance.now();try{return post(message);}finally{if(message.command==='normalize-trace')phaseEvents.push({kind:'trace',phase:message.data?.phase,start,end:performance.now()});else if(message.command==='normalized')phaseEvents.push({kind:'normalized-send',start,end:performance.now(),characters:message.data?.images?.reduce((n,s)=>n+s.length,0)});}};
  for(const method of ['drawImage','getImageData','putImageData']){
    const original=CanvasRenderingContext2D.prototype[method];
    CanvasRenderingContext2D.prototype[method]=function(...args){const start=performance.now();try{return original.apply(this,args);}finally{const ms=performance.now()-start;if(canvasTimings&&ms>10)canvasTimings.push({method,start,end:performance.now(),ms,width:this.canvas.width,height:this.canvas.height});}};
  }
  const sleep=ms=>new Promise(resolve=>setTimeout(resolve,ms));
  const canvas=(w,h)=>Object.assign(document.createElement('canvas'),{width:w,height:h});
  const originalURL=HTMLCanvasElement.prototype.toDataURL,originalBlob=HTMLCanvasElement.prototype.toBlob;
  let encoding=null;
  HTMLCanvasElement.prototype.toDataURL=function(...args){const t=performance.now();try{return originalURL.apply(this,args);}finally{if(encoding)encoding.push({kind:'sync',ms:performance.now()-t,width:this.width,height:this.height});}};
  HTMLCanvasElement.prototype.toBlob=function(callback,...args){const t=performance.now();return originalBlob.call(this,blob=>{if(encoding)encoding.push({kind:'async',ms:performance.now()-t,width:this.width,height:this.height});callback(blob);},...args);};
  // Reuse the color-stage fixture's independent texture, with a small RGB cast.
  function make(w,h,shift){const c=canvas(w,h),ctx=c.getContext('2d'),p=ctx.createImageData(w,h);for(let y=0;y<h;y++)for(let x=0;x<w;x++){const at=(y*w+x)*4;for(let k=0;k<3;k++)p.data[at+k]=Math.round(120+28*Math.sin(x/8.3+k*.8)+21*Math.cos(y/7.1+k*.3)+16*Math.sin((x+y)/13.1))+shift[k];p.data[at+3]=255;}ctx.putImageData(p,0,0);return c;}
  let serial=0;
  for(const size of [4096]){
    send('test-phase',{text:'responsiveness '+size+' preparing'});
    const source=make(size,size,[0,0,0]),raw=make(size,size,[12,-4,7]);
    const reference=originalURL.call(source),input=originalURL.call(raw);source.width=0;raw.width=0;
    await sleep(150);
    const normalizeId='responsiveness-'+(++serial),gaps=[],encodes=[],longTasks=[];
    let last=performance.now(),ticks=0,observer;
    const timer=setInterval(()=>{const now=performance.now();gaps.push(now-last);last=now;ticks++;},10);
    if(window.PerformanceObserver)try{observer=new PerformanceObserver(list=>longTasks.push(...list.getEntries().map(e=>({start:e.startTime,ms:e.duration}))));observer.observe({type:'longtask'});}catch(_){}
    encoding=encodes;canvasTimings=[];phaseEvents=[];
    const started=performance.now(),done=new Promise(resolve=>{const on=e=>{if(e.data.testNormalized?.normalizeId===normalizeId){chrome.webview.removeEventListener('message',on);resolve(e.data.testNormalized);}};chrome.webview.addEventListener('message',on);});
    send('test-compose',{data:{normalizeId,operation:'compose',images:[input],reference,width:size,height:size,fullImage:true,autoExpand:false,plan:{width:size,height:size,paddedWidth:size,paddedHeight:size,left:0,top:0,colorMatchIntent:'preserve-original',applyUserPreset:true}}});
    const result=await done,finished=performance.now();encoding=null;
    await sleep(80);clearInterval(timer);observer?.disconnect();
    if(result.error)throw Error(result.error);
    const entry={size,phaseEvents,started,finished,totalMs:finished-started,heartbeatMaxGapMs:Math.max(...gaps),heartbeatTicks:ticks,encodes,longTasks,canvasTimings,correction:result.corrections?.[0],pngCharacters:result.images?.[0]?.length};canvasTimings=null;report.cases.push(entry);
    const prefix='responsiveness-'+fixture.label+'-'+size;
    send('test-save',{name:prefix+'.png',image:result.images[0]});
    send('test-phase',{text:JSON.stringify(entry)});
    await sleep(100);
  }
  HTMLCanvasElement.prototype.toDataURL=originalURL;HTMLCanvasElement.prototype.toBlob=originalBlob;
  send('test-save-json',{name:'responsiveness-'+fixture.label+'.json',value:report});send('test-complete');
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.stack||String(e)});}})();
