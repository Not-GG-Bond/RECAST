'use strict';
(async()=>{try{
  const check=(v,m)=>{if(!v)throw Error(m);chrome.webview.postMessage({command:'test-pass',text:m});};
  const canvas=(w,h)=>Object.assign(document.createElement('canvas'),{width:w,height:h});
  const pixels=c=>c.getContext('2d').getImageData(0,0,c.width,c.height).data;
  const decode=async data=>{const i=new Image();i.src=data;await i.decode();const c=canvas(i.naturalWidth,i.naturalHeight);c.getContext('2d').drawImage(i,0,0);return c;};
  const plan=window.nativeCapturedSelectionPlan;
  check(plan.selectionContextFraction===.1 && plan.selectionFeatherFraction===0,'Production capture configuration separates 10% model context from authored return geometry');
  async function process(operation,input,mask){
    const done=new Promise(resolve=>{const on=e=>{if(e.data.testNormalized){chrome.webview.removeEventListener('message',on);resolve(e.data.testNormalized);}};chrome.webview.addEventListener('message',on);});
    chrome.webview.postMessage({command:'test-compose',data:{normalizeId:'production-selection',operation,width:plan.width,height:plan.height,plan,autoExpand:false,fullImage:false,images:[input.toDataURL()],mask:mask.toDataURL(),reference:operation==='prepare'?input.toDataURL():null}});
    const result=await done;if(result.error)throw Error(result.error);return result;
  }
  const source=canvas(240,140);source.getContext('2d').fillStyle='#607080';source.getContext('2d').fillRect(0,0,240,140);
  for(const soft of [false,true]){
    const mask=canvas(240,140),m=mask.getContext('2d');m.fillStyle='white';m.fillRect(0,0,240,140);m.clearRect(30,25,180,90);m.fillRect(95,55,30,30);
    if(soft){m.clearRect(29,25,1,90);m.fillStyle='rgba(255,255,255,.5)';m.fillRect(29,25,1,90);}
    const before=pixels(mask),prepared=await process('prepare',source,mask),returned=await decode(prepared.mask),after=pixels(returned);
    check(prepared.context.selectionContextFraction===.1 && prepared.context.selectionTransition.exactBoundary===true && after.every((v,i)=>i%4!==3 || v===before[i]),'Production prepare preserves every authored alpha including hole and '+(soft?'soft':'hard')+' edge');
    const guide=await decode(prepared.images[1]),g=pixels(guide);
    check(g[((70+plan.top)*guide.width+29+plan.left)*4+3]===0 && before[(70*240+28)*4+3]===255,'Only model input receives surrounding context; protected return pixels stay protected');
    const raw=canvas(plan.paddedWidth*2,plan.paddedHeight*2);raw.getContext('2d').fillStyle='#c04030';raw.getContext('2d').fillRect(0,0,raw.width,raw.height);
    const composed=await process('compose',raw,mask),patch=await decode(composed.images[0]),p=pixels(patch);
    check(patch.width===240 && patch.height===140,'Production return geometry is on document grid after resampling 2x model output');
    check(p.every((v,i)=>i%4!==3 || Math.abs(v-(255-before[i]))<=1),'Final patch exactly limits protection/hole and preserves authored '+(soft?'soft':'zero-feather')+' boundary');
    check(p[(70*240+160)*4]===192 && p[(70*240+160)*4+3]===255,'Selected interior contains actual generated RGB without shrinking');
  }
  chrome.webview.postMessage({command:'test-complete'});
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.stack||String(e)});}})();
