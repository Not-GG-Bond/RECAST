'use strict';
(async()=>{try{
  const send=(command,extra={})=>chrome.webview.postMessage({command,...extra}),label=moveMaskFixtures.label;
  const check=(ok,text)=>{if(!ok)throw Error(text);send('test-pass',{text});};
  const W=160,H=120,c=document.createElement('canvas');c.width=W;c.height=H;
  const cx=c.getContext('2d'),p=cx.createImageData(W,H);
  for(let y=0;y<H;y++)for(let x=0;x<W;x++){const i=(y*W+x)*4;p.data[i]=90+Math.round(30*Math.sin(x/7)+20*Math.cos(y/11));p.data[i+1]=130+Math.round(21*Math.cos(x/9)+15*Math.sin(y/5));p.data[i+2]=150+Math.round(20*Math.sin((x+y)/8));p.data[i+3]=255;}cx.putImageData(p,0,0);
  const reference=c.toDataURL();for(let i=0;i<p.data.length;i+=4){p.data[i]+=12;p.data[i+1]-=4;p.data[i+2]+=7;}cx.putImageData(p,0,0);const raw=c.toDataURL();
  const plan={width:W,height:H,paddedWidth:W,paddedHeight:H,left:0,top:0,colorMatchIntent:'preserve-original',applyUserPreset:false};
  let serial=0;
  function normalize(){const normalizeId='worker-failure-'+label+'-'+(++serial),done=new Promise(resolve=>{const on=e=>{if(e.data.testNormalized?.normalizeId===normalizeId){chrome.webview.removeEventListener('message',on);resolve(e.data.testNormalized);}};chrome.webview.addEventListener('message',on);});send('test-compose',{data:{normalizeId,operation:'compose',images:[raw],reference,width:W,height:H,fullImage:true,plan}});return done;}
  const NativeWorker=Worker,nativeTimeout=setTimeout,expected=await normalize();
  check(!expected.error&&patchAnalysisWorker instanceof NativeWorker,'baseline actually uses the packaged analysis worker');
  const evidence={boundary:'Production app normalize and real WebView Canvas. Failure at worker boundaries only; no PS/provider.',cases:[]};
  async function fault(name,workerClass,shortTimeout=false){
    stopPatchAnalysis(new Error('test reset'));patchAnalysisDisabled=false;window.Worker=workerClass;
    let realError=false,realTimeout=false;
    window.setTimeout=function(fn,ms,...args){if(shortTimeout&&ms===10000){realTimeout=true;return nativeTimeout(fn,20,...args);}return nativeTimeout(fn,ms,...args);};
    const r=await normalize();window.Worker=NativeWorker;window.setTimeout=nativeTimeout;
    check(!r.error&&r.images[0]===expected.images[0]&&patchAnalysisPending.size===0&&patchAnalysisDisabled,name+' preserves the final PNG byte-for-byte and retires all worker waiters');
    if(shortTimeout)check(realTimeout,name+' traverses the real production timeout callback with only its duration injected');
    const recovered=await normalize();check(!recovered.error&&recovered.images[0]===expected.images[0],name+' permits a subsequent normalization on the pure fallback');
    evidence.cases.push({name,pngIdentical:r.images[0]===expected.images[0],pending:patchAnalysisPending.size,timeoutInjected:realTimeout});
  }
  await fault('missing worker script',class extends NativeWorker{constructor(){super('deliberately-missing-analysis-worker.js');}});
  await fault('constructor denied',class{constructor(){throw Error('injected Worker constructor denial');}});
  await fault('worker response timeout',class extends NativeWorker{constructor(url){super(url);this.postMessage=()=>{};}},true);
  send('test-save-json',{name:'responsiveness-'+label+'-worker-failures.json',value:evidence});send('test-complete');
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.stack||String(e)});}})();
