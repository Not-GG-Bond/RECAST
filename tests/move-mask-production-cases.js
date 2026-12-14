'use strict';
(async()=>{try{
  const check=(v,m)=>{if(!v)throw Error(m);chrome.webview.postMessage({command:'test-pass',text:m});};
  const canvas=(w,h)=>Object.assign(document.createElement('canvas'),{width:w,height:h});
  const pixels=c=>c.getContext('2d',{willReadFrequently:true}).getImageData(0,0,c.width,c.height).data;
  const decode=async data=>{const i=new Image();i.src=data;await i.decode();const c=canvas(i.naturalWidth,i.naturalHeight);c.getContext('2d').drawImage(i,0,0);return c;};
  let serial=0;
  async function process(f,operation,input,mask){
    const done=new Promise(resolve=>{const on=e=>{if(e.data.testNormalized){chrome.webview.removeEventListener('message',on);resolve(e.data.testNormalized);}};chrome.webview.addEventListener('message',on);});
    chrome.webview.postMessage({command:'test-compose',data:{normalizeId:'move-mask-'+(++serial),operation,width:f.plan.width,height:f.plan.height,plan:f.plan,autoExpand:false,fullImage:false,images:[input],mask,reference:operation==='prepare'?f.capture.image:null}});
    const result=await done;if(result.error)throw Error(result.error);return result;
  }
  for(const f of window.moveMaskFixtures){
    const coverage=await decode(f.coverage),g=pixels(coverage),alpha=await decode(f.capture.mask),a=pixels(alpha);
    check(a.every((v,i)=>i%4!==3||v===255-g[i-3]),f.name+': production Capture inverse alpha matches original coverage');
    const prepared=await process(f,'prepare',f.capture.image,f.capture.mask),returned=await decode(prepared.mask),r=pixels(returned);
    check(r.every((v,i)=>i%4!==3||v===a[i]),f.name+': actual prepare preserves every alpha, hole and soft edge');
    check(prepared.context.selectionTransition.selected>0||prepared.context.selectionTransition.bounds,f.name+': actual prepare accepts nonempty A/B editing region');
    const raw=canvas(f.plan.paddedWidth*2,f.plan.paddedHeight*2);raw.getContext('2d').fillStyle='#c04030';raw.getContext('2d').fillRect(0,0,raw.width,raw.height);
    const composed=await process(f,'compose',raw.toDataURL(),prepared.mask),patch=await decode(composed.images[0]),p=pixels(patch),source=await decode(f.capture.image),s=pixels(source);
    check(patch.width===f.plan.width&&patch.height===f.plan.height,f.name+': 2x model output returns on original document grid');
    check(p.every((v,i)=>i%4!==3||Math.abs(v-g[i-3])<=1),f.name+': final patch exactly retains A/B shape, gray edge and protected holes');
    const merged=canvas(patch.width,patch.height),ctx=merged.getContext('2d');ctx.drawImage(source,0,0);ctx.drawImage(patch,0,0);const m=pixels(merged);
    check(m.every((v,i)=>g[i-i%4]!==0||v===s[i]),f.name+': every protected source RGBA pixel remains unchanged after composite');
    check(p.some((v,i)=>i%4===0&&g[i]===255&&v===192),f.name+': actual generated content reaches editable region');
  }
  chrome.webview.postMessage({command:'test-complete'});
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.stack||String(e)});}})();
