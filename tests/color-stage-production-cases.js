'use strict';
(async()=>{try{
  chrome.webview.postMessage({command:'test-phase',text:'color stage cases started'});
  const check=(ok,name)=>{if(!ok)throw Error(name);chrome.webview.postMessage({command:'test-pass',text:name});};
  const W=160,H=120,canvas=(w=W,h=H)=>Object.assign(document.createElement('canvas'),{width:w,height:h});
  const pixels=c=>c.getContext('2d',{willReadFrequently:true}).getImageData(0,0,c.width,c.height).data;
  const decode=async url=>{const im=new Image();im.src=url;await im.decode();const c=canvas(im.naturalWidth,im.naturalHeight);c.getContext('2d').drawImage(im,0,0);return c;};
  const make=(shift=[0,0,0])=>{const c=canvas(),ctx=c.getContext('2d'),p=ctx.createImageData(W,H);for(let y=0;y<H;y++)for(let x=0;x<W;x++){const i=(y*W+x)*4;for(let k=0;k<3;k++)p.data[i+k]=Math.round(120+28*Math.sin(x/8.3+k*.8)+21*Math.cos(y/7.1+k*.3)+16*Math.sin((x+y)/13.1))+shift[k];p.data[i+3]=255;}ctx.putImageData(p,0,0);return c;};
  let serial=0,encodes=0;const nativeBlob=HTMLCanvasElement.prototype.toBlob;
  HTMLCanvasElement.prototype.toBlob=function(...args){encodes++;return nativeBlob.apply(this,args);};
  const source=make(),raw=make([12,-4,7]),mask=canvas(),base={width:W,height:H,paddedWidth:W,paddedHeight:H,left:0,top:0,applyUserPreset:true,colorMatchIntent:'preserve-original'};
  async function process(plan,retain,reference=source,input=raw,operation='compose',fullImage=true){
    const normalizeId='color-stages-'+(++serial),done=new Promise(resolve=>{const on=e=>{if(e.data.testNormalized?.normalizeId===normalizeId){chrome.webview.removeEventListener('message',on);resolve(e.data.testNormalized);}};chrome.webview.addEventListener('message',on);});
    chrome.webview.postMessage({command:'test-compose',data:{normalizeId,operation,images:[input.toDataURL()],mask:mask.toDataURL(),reference:reference.toDataURL(),plan,width:W,height:H,autoExpand:false,fullImage,retainColorStages:retain}});
    const r=await done;if(r.error)throw Error(r.error);return r;
  }
  const off=await process(base,false),afterOff=encodes,on=await process(base,true);
  const fp=pixels(await decode(on.images[0])),offp=pixels(await decode(off.images[0])),pre=pixels(await decode(on.colorStages[0].beforePreset)),sp=pixels(source);
  check(fp.every((v,i)=>v===offp[i]),'LUT+verified cast: diagnostic switch leaves every final RGBA byte identical through actual app normalization');
  check(off.colorStages.length===0&&afterOff===1&&encodes===3,'ordinary full-frame composition encodes only the final PNG; retained diagnostics add exactly one auxiliary encoding');
  check(on.corrections[0].colorApplied&&pre.every((v,i)=>v===sp[i]),'retained PNG is after the same verified cast and geometry, before the LUT');
  const lut=await userPresetPixels(),graded=pre.slice();for(let i=0;i<graded.length;i+=4){const at=(graded[i+2]<<16|graded[i+1]<<8|graded[i])*4;for(let k=0;k<3;k++)graded[i+k]=lut[at+k];}
  check(fp.every((v,i)=>v===graded[i])&&fp.some((v,i)=>i%4!==3&&v!==pre[i]),'actual selected LUT explains final RGB while the retained stage remains ungraded');
  check(on.colorStages.length===1&&!on.colorStages[0].error&&on.colorStages[0].encodingMilliseconds>=0,'normalization response carries one associated stage and encoding duration');
  const plainPlan={...base,applyUserPreset:false},plainOff=await process(plainPlan,false),plainOn=await process(plainPlan,true);
  check(plainOff.images[0]===plainOn.images[0]&&pixels(await decode(plainOn.colorStages[0].beforePreset)).every((v,i)=>v===pixels(source)[i]),'without a LUT the opaque pre-stage and unchanged final both match the cast-corrected source');
  const transparent=make();transparent.getContext('2d').clearRect(30,20,28,24);const matPlan={...base,material:true};
  const matOff=await process(matPlan,false,transparent),matOn=await process(matPlan,true,transparent),matPixels=pixels(await decode(matOn.images[0])),matPre=pixels(await decode(matOn.colorStages[0].beforePreset));
  check(matOff.images[0]===matOn.images[0],'material alpha/coverage path is byte-identical with diagnostics on and off');
  check(matPixels[(25*W+35)*4+3]===0&&matPre[(25*W+35)*4+3]===255,'stage is explicitly pre-final-alpha; material transparency is only applied to the final result');
  const beforePartial=encodes;const partial=await process({...plainPlan,colorMatchIntent:'creative-lighting'},true,source,raw,'compose',false);
  check(encodes===beforePartial+1&&!partial.colorStages[0].beforePreset,'even an unexpected retention flag only encodes the final image on a partial path');
  const beforePrepare=encodes,prepareOff=await process(plainPlan,false,source,source,'prepare',true),requiredPrepareEncodes=encodes-beforePrepare;
  const beforeRetainedPrepare=encodes,prepared=await process(plainPlan,true,source,source,'prepare',true);
  check(requiredPrepareEncodes>0&&encodes-beforeRetainedPrepare===requiredPrepareEncodes&&!prepared.colorStages&&!prepareOff.colorStages&&JSON.stringify(prepared.images)===JSON.stringify(prepareOff.images)&&prepared.mask===prepareOff.mask,'actual prepare path retains identical required asynchronous PNGs and does not add optional diagnostic encodes or stage payload');
  let failOptional=true;
  HTMLCanvasElement.prototype.toBlob=function(callback,...args){encodes++;if(failOptional){failOptional=false;setTimeout(()=>callback(null),0);return;}return nativeBlob.call(this,callback,...args);};
  const failed=await process(base,true);
  check(failed.images[0]===off.images[0]&&failed.colorStages[0].error==='before-preset-encoding-failed'&&!failed.colorStages[0].beforePreset,'asynchronous diagnostic encoder failure preserves the successful final image and reports only diagnostic unavailability');
  HTMLCanvasElement.prototype.toBlob=nativeBlob;
  const budget=boundedColorStageReply;boundedColorStageReply=reply=>budget(reply,off.images[0].length+4096);
  const oversized=await process(base,true);boundedColorStageReply=budget;
  check(oversized.images[0]===off.images[0]&&!oversized.colorStages[0].beforePreset&&oversized.colorStages[0].error==='before-preset-protocol-budget-exceeded','actual normalized protocol drops only optional evidence when an injected small message budget is exceeded');
  chrome.webview.postMessage({command:'test-save-json',name:'0182-color-stages-bounded-response.json',value:oversized});
  for(const [name,url]of[['source',source.toDataURL()],['raw',raw.toDataURL()],['before-preset',on.colorStages[0].beforePreset],['final',on.images[0]]])chrome.webview.postMessage({command:'test-save',name:'0182-color-stages-'+name+'.png',image:url});
  chrome.webview.postMessage({command:'test-save-json',name:'0182-color-stages-evidence.json',value:{width:W,height:H,verifiedPixels:W*H,encodingMilliseconds:on.colorStages[0].encodingMilliseconds,correction:on.corrections[0],boundary:'Real production app normalize -> composePatch on an unswitched private desktop. No Photoshop, account, network or paid generation.'}});
  chrome.webview.postMessage({command:'test-complete'});
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.stack||String(e)});}})();
