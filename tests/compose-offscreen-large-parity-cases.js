'use strict';
(async()=>{try {
  const send=(command,extra={})=>chrome.webview.postMessage({command,...extra});
  const report={boundary:'Same-run actual app normalize versus original foreground Canvas; no PS/provider/input',cases:[]};
  const canonical=value=>JSON.stringify((function sort(v){return Array.isArray(v)?v.map(sort):v&&typeof v==='object'?Object.fromEntries(Object.keys(v).sort().map(k=>[k,sort(v[k])])):v;})(value));
  const canvas=(w,h)=>Object.assign(document.createElement('canvas'),{width:w,height:h});
  function make(w,h,shift){const c=canvas(w,h),ctx=c.getContext('2d'),p=ctx.createImageData(w,h);for(let y=0;y<h;y++)for(let x=0;x<w;x++){const at=(y*w+x)*4;for(let k=0;k<3;k++)p.data[at+k]=Math.round(120+28*Math.sin(x/8.3+k*.8)+21*Math.cos(y/7.1+k*.3)+16*Math.sin((x+y)/13.1))+shift[k];p.data[at+3]=255;}ctx.putImageData(p,0,0);return c;}
  const load=async src=>{const im=new Image();await new Promise((r,j)=>{im.onload=r;im.onerror=j;im.src=src;});return im;};
  const bitmap=async src=>{const b=await createImageBitmap(new Blob([Uint8Array.from(atob(src.split(',')[1]),c=>c.charCodeAt(0))],{type:'image/png'}));Object.defineProperties(b,{naturalWidth:{value:b.width},naturalHeight:{value:b.height}});return b;};
  const fixture=window.moveMaskFixtures;
  for(const [w,h,shift,factor] of [[4096,4096,[12,-4,7],1],[2689,1937,[2,-1,1],1],[1201,857,[12,-4,7],.7]]){
    send('test-phase',{text:'Same-run large comparison '+w+'x'+h});
    const r=make(w,h,[0,0,0]),g=make(w,h,shift),reference=r.toDataURL(),raw=g.toDataURL();r.width=0;g.width=0;
    const pw=Math.round(w*factor),ph=Math.round(h*factor),options={fullImage:factor===1};
    const plan={width:pw,height:ph,paddedWidth:pw,paddedHeight:ph,left:0,top:0,colorMatchIntent:'preserve-original',applyUserPreset:false,sourceSize:factor===1?null:{width:pw,height:ph}};
    const mask=canvas(pw,ph),mc=mask.getContext('2d');mc.fillStyle='#fff';mc.fillRect(0,0,pw,ph);mc.clearRect(pw*.2,ph*.2,pw*.6,ph*.6);const ms=factor===1?null:mask.toDataURL();
    const a=await composePatch(await load(raw),ms?await load(ms):null,await load(reference),plan,options);
    const gi=await bitmap(raw),ri=await bitmap(reference);
    const b=await composePatch(gi,ms?await bitmap(ms):null,ri,plan,options);gi.close();ri.close();
    const normalizeId='large-parity-'+report.cases.length;
    const reply=new Promise(resolve=>{const on=e=>{if(e.data.testNormalized?.normalizeId===normalizeId){chrome.webview.removeEventListener('message',on);resolve(e.data.testNormalized);}};chrome.webview.addEventListener('message',on);});
    send('test-compose',{data:{normalizeId,operation:'compose',images:[raw],reference,mask:ms,width:pw,height:ph,...options,plan}});
    const normalized=await reply;if(normalized.error)throw Error(normalized.error);
    const c={image:normalized.images[0],correction:normalized.corrections[0]};
    const entry={w,h,shift,factor,html:a.correction,bitmap:b.correction,offscreen:c.correction,htmlBitmapPng:a.image===b.image,htmlWorkerPng:a.image===c.image,bitmapWorkerPng:b.image===c.image,htmlBitmapCorrection:canonical(a.correction)===canonical(b.correction),htmlWorkerCorrection:canonical(a.correction)===canonical(c.correction),bitmapWorkerCorrection:canonical(b.correction)===canonical(c.correction)};
    report.cases.push(entry);
    send('test-save-json',{name:'responsiveness-'+fixture.label+'-large.json',value:report});
    send('test-phase',{text:JSON.stringify(entry)});
  }
  send('test-complete');
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.stack||String(e)});}})();
