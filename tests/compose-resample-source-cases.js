'use strict';
(async()=>{try{
const send=(command,extra={})=>chrome.webview.postMessage({command,...extra});
const c=Object.assign(document.createElement('canvas'),{width:4096,height:4096}),ctx=c.getContext('2d'),p=ctx.createImageData(4096,4096);
for(let y=0;y<4096;y++)for(let x=0;x<4096;x++){const at=(y*4096+x)*4;for(let k=0;k<3;k++)p.data[at+k]=Math.round(120+28*Math.sin(x/8.3+k*.8)+21*Math.cos(y/7.1+k*.3)+16*Math.sin((x+y)/13.1));p.data[at+3]=255;}ctx.putImageData(p,0,0);
const src=c.toDataURL(),im=new Image();await new Promise((r,j)=>{im.onload=r;im.onerror=j;im.src=src;});
const blob=new Blob([Uint8Array.from(atob(src.split(',')[1]),c=>c.charCodeAt(0))],{type:'image/png'}),bm=await createImageBitmap(blob),report=[];
function sample(source,quality='low'){const cc=Object.assign(document.createElement('canvas'),{width:640,height:640}),g=cc.getContext('2d',{willReadFrequently:true,colorSpace:'srgb'});g.imageSmoothingQuality=quality;g.drawImage(source,0,0,640,640);const d=g.getImageData(0,0,640,640).data;cc.width=0;return d;}
const expected=sample(im);
function compare(name,d){let changed=0,max=0,sum=0;for(let i=0;i<d.length;i++){const delta=Math.abs(d[i]-expected[i]);if(delta)changed++;max=Math.max(max,delta);sum+=delta;}report.push({name,changed,max,sum});}
compare('HTMLImage low',sample(im));compare('HTMLCanvas low',sample(c));compare('ImageBitmap low',sample(bm));
for(const q of ['low','medium','high']){compare('HTMLImage '+q,sample(im,q));compare('ImageBitmap '+q,sample(bm,q));const resized=await createImageBitmap(blob,{resizeWidth:640,resizeHeight:640,resizeQuality:q});compare('resized bitmap '+q,sample(resized));resized.close();}
const fromImage=await createImageBitmap(im);compare('Bitmap from HTMLImage',sample(fromImage));fromImage.close();
const oc=new OffscreenCanvas(640,640),og=oc.getContext('2d',{willReadFrequently:true,colorSpace:'srgb'});og.drawImage(im,0,0,640,640);compare('HTMLImage into Offscreen',og.getImageData(0,0,640,640).data);
for(const q of ['low','medium','high']){const resized=await createImageBitmap(im,{resizeWidth:640,resizeHeight:640,resizeQuality:q});compare('HTMLImage resized bitmap '+q,sample(resized));resized.close();}
const copy=new OffscreenCanvas(4096,4096);copy.getContext('2d',{willReadFrequently:true,colorSpace:'srgb'}).drawImage(bm,0,0);compare('Offscreen copy low',sample(copy));
send('test-save-json',{name:'responsiveness-'+moveMaskFixtures.label+'-samples.json',value:report});send('test-phase',{text:JSON.stringify(report)});bm.close();send('test-complete');
}catch(e){chrome.webview.postMessage({command:'test-error',error:e.stack||String(e)});}})();
