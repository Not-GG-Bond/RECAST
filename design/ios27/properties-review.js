'use strict';
// Layout fixture only; the production UXP controller and its four stable slots
// are unchanged. No Photoshop bridge or selection writes in this review page.
(() => {
  const $=id=>document.getElementById(id),image=document.createElement('canvas');image.width=720;image.height=480;
  const x=image.getContext('2d');x.fillStyle='#d0cec5';x.fillRect(0,0,720,480);
  const metal=x.createLinearGradient(160,0,560,0);for(const [p,c] of [[0,'#738080'],[.2,'#e2e6e0'],[.4,'#99a4a0'],[.7,'#f5f6ec'],[1,'#727f7b']])metal.addColorStop(p,c);
  x.fillStyle=metal;x.fillRect(160,180,400,150);x.beginPath();x.ellipse(360,330,200,50,0,0,Math.PI);x.fill();x.fillStyle='#e1e5de';x.beginPath();x.ellipse(360,180,200,50,0,0,Math.PI*2);x.fill();
  const data=image.toDataURL();$('empty').hidden=true;$('properties').hidden=false;$('count').textContent='4';$('selected-image').src=data;$('selected-label').textContent='方案 1 / 4';
  for(let i=1;i<=4;i++){const row=$('variant-'+i);row.hidden=false;$('variant-image-'+i).src=data;row.onclick=()=>{for(let j=1;j<=4;j++){ $('variant-'+j).classList.toggle('selected',i===j);$('variant-mark-'+j).hidden=i!==j;}$('selected-label').textContent='方案 '+i+' / 4';};}
  $('variant-1').click();
  window.addEventListener('message',e=>{if(e.source===parent&&e.data?.review==='theme'){document.documentElement.className=document.body.className='ios theme-'+e.data.theme;}});
})();
