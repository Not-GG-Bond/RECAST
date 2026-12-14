'use strict';
(async()=>{
 const checks=[],rows=[],images=[];let error=null;
 const check=(v,name)=>{if(!v)throw Error(name);checks.push(name);};
 try{
  const W=160,H=120,make=shift=>{
   const c=Object.assign(document.createElement('canvas'),{width:W,height:H}),ctx=c.getContext('2d'),p=ctx.createImageData(W,H);
   for(let y=0;y<H;y++)for(let x=0;x<W;x++){
    const i=4*(y*W+x);
    for(let k=0;k<3;k++)p.data[i+k]=Math.round(120+28*Math.sin(x/8.3+k*.8)+21*Math.cos(y/7.1+k*.3)+16*Math.sin((x+y)/13.1))+shift[k];
    p.data[i+3]=255;
   }
   ctx.putImageData(p,0,0);return c;
  };
  const image=async c=>{const im=new Image();await new Promise((ok,no)=>{im.onload=ok;im.onerror=no;im.src=typeof c==='string'?c:c.toDataURL();});return im;};
  const decode=async url=>{const c=make([0,0,0]);c.getContext('2d').drawImage(await image(url),0,0);return c;};
  const pixels=c=>c.getContext('2d').getImageData(0,0,W,H).data;
  const plans=await(await fetch('plans.json')).json(),reference=make([0,0,0]),ref=pixels(reference),mask=make([0,0,0]);
  for(let index=0;index<plans.rows.length;index++){
   const r=plans.rows[index],raw=make(r.shift),rp=pixels(raw),base=await composePatch(await image(raw),await image(mask),await image(reference),r.baseline,{fullImage:true}),fixed=await composePatch(await image(raw),await image(mask),await image(reference),r.fixedPlan,{fullImage:true});
   const bc=await decode(base.image),fc=await decode(fixed.image),bp=pixels(bc),fp=pixels(fc);
   check(r.baseline.colorMatchIntent==='preserve-original','case '+index+': shipped 177 misclassifies explicit scene grade');
   check(base.correction.colorApplied && bp.every((v,i)=>v===ref[i]),'case '+index+': real compose baseline removes the requested scene RGB direction');
   check(r.fixedPlan.colorMatchIntent==='creative-lighting','case '+index+': fixed classifier freezes explicit scene grade');
   check(!fixed.correction.colorApplied,'case '+index+': fixed real compose does not undo creative grading');
   check(fp.every((v,i)=>v===rp[i]),'case '+index+': every fixed output RGBA byte preserves the requested direction');
   check(fixed.width===W&&fixed.height===H,'case '+index+': unchanged output pixel geometry');
   rows.push({prompt:r.prompt,shift:r.shift,baseline:base.correction,fixed:fixed.correction,verifiedPixels:W*H});
   images.push({name:'case-'+index+'-reference',data:reference.toDataURL()},{name:'case-'+index+'-raw',data:raw.toDataURL()},{name:'case-'+index+'-177',data:bc.toDataURL()},{name:'case-'+index+'-fixed',data:fc.toDataURL()});
  }
 }catch(e){error=String(e.stack||e);}
 chrome.webview.postMessage({checks,rows,images,error,boundary:'Two synthetic scene-grading cases. Exact 177 classifier vs complete fixed host classifier, production composePatch and actual WebView Canvas. No PS/API/paid generation.'});
})();
