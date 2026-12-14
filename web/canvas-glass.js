'use strict';
(() => {
  if (!window.chrome?.webview) return;
  const selector='.taskbar.composer-layout,#taskbar-rest-bar,#liquid-select-menu,#composer-skills-panel,#reference-mentions,.motion-exit[data-taskbar-glass]';
  const surfaces=new Map(), accessibility=matchMedia('(prefers-reduced-transparency: reduce), (forced-colors: active), (prefers-contrast: more)');
  let origin, view, image, loading=0, frame=0, animateUntil=0;
  // Bounded CPU submission telemetry; GPU/compositor timing is measured by
  // WebView2's Performance domain in the separate offscreen regression.
  const metrics={frames:0,draws:0,uploads:0,cpuMs:[],maxCpuMs:0};
  const vertex='attribute vec2 pos;void main(){gl_Position=vec4(pos,0.,1.);}';
  const fragment=`precision highp float;
    uniform sampler2D photo;
    uniform vec2 size,origin,extent,offset;
    uniform vec4 axes,viewport;
    uniform float radius,light,dpr,menu;
    vec3 background(vec2 screen){
      vec2 v=screen-viewport.xy;
      vec2 uv=(vec2(dot(v,axes.xz),dot(v,axes.yw))+offset)/extent;
      if(any(lessThan(v,vec2(0.)))||any(greaterThan(screen,viewport.zw))||any(lessThan(uv,vec2(0.)))||any(greaterThan(uv,vec2(1.))))return vec3(.15);
      return texture2D(photo,uv).rgb;
    }
    float weight(int n){return n==0?6.:(abs(float(n))==1.?4.:1.);}
    vec3 frosted(vec2 screen,float spread){
      vec3 sum=vec3(0.);
      // Screen-space blur keeps the grain and frosting stable when PS zooms.
      for(int y=-2;y<=2;y++)for(int x=-2;x<=2;x++){
        sum+=background(screen+vec2(float(x),float(y))*spread)*weight(x)*weight(y);
      }
      return sum/256.;
    }
    void main(){
      vec2 p=vec2(gl_FragCoord.x,size.y-gl_FragCoord.y), local=p-size*.5;
      vec2 q=abs(local)-size*.5+radius;
      float dist=length(max(q,vec2(0.)))+min(max(q.x,q.y),0.)-radius;
      vec2 normal=sign(local)*(max(q.x,q.y)>0.?normalize(max(q,vec2(.00001))): (q.x>q.y?vec2(1.,0.):vec2(0.,1.)));
      float depth=max(0.,-dist)/dpr, rim=exp(-depth/7.);
      vec2 screen=origin+p-normal*(12.*dpr*rim);
      // The body diffuses fine detail. The bevel stays clearer to show the bend.
      vec3 base=frosted(screen,mix(9.+3.*menu,1.8,rim)*dpr);
      vec3 tint=mix(vec3(.16),vec3(.96),light);
      float density=mix(.30,.34,light)+.02*menu;
      vec3 glass=mix(base,tint,density);
      // Keep the centre readable over polished steel/white canvas without
      // turning every background into the same dense gray slab. The bevel
      // remains clear; only centre luminance is bounded for the chosen ink.
      float luminance=dot(glass,vec3(.2126,.7152,.0722));
      float centre=1.-smoothstep(.12,.8,rim);
      if(light<.5)glass*=mix(1.,min(1.,.43/max(luminance,.001)),centre);
      else glass=mix(glass,vec3(1.),max(0.,(.72-luminance)/max(1.-luminance,.001))*centre);
      float spec=dot(normal,normalize(vec2(-.55,-.84)))*.5+.5;
      glass+=vec3(exp(-abs(depth-.8)*1.8)*(.055+.15*spec)+rim*.018);
      glass-=vec3(exp(-abs(depth-3.)*.8)*(.016+.035*(1.-spec)));
      glass+=vec3(.006*(1.-p.y/size.y));
      gl_FragColor=vec4(glass,1.);
    }`;
  function setup(element){
    const canvas=document.createElement('canvas');canvas.className='canvas-glass';canvas.setAttribute('aria-hidden','true');
    const gl=canvas.getContext('webgl',{alpha:false,antialias:false,depth:false,stencil:false});
    if(!gl)return null;
    const program=gl.createProgram();
    for(const [type,source] of [[gl.VERTEX_SHADER,vertex],[gl.FRAGMENT_SHADER,fragment]]){
      const shader=gl.createShader(type);gl.shaderSource(shader,source);gl.compileShader(shader);
      if(!gl.getShaderParameter(shader,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(shader));
      gl.attachShader(program,shader);gl.deleteShader(shader);
    }
    gl.linkProgram(program);if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(program));
    gl.useProgram(program);const buffer=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,buffer);
    gl.bufferData(gl.ARRAY_BUFFER,new Float32Array([-1,-1,1,-1,-1,1,1,1]),gl.STATIC_DRAW);
    const position=gl.getAttribLocation(program,'pos');gl.enableVertexAttribArray(position);gl.vertexAttribPointer(position,2,gl.FLOAT,false,0,0);
    const texture=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,texture);
    for(const axis of [gl.TEXTURE_WRAP_S,gl.TEXTURE_WRAP_T])gl.texParameteri(gl.TEXTURE_2D,axis,gl.CLAMP_TO_EDGE);
    for(const filter of [gl.TEXTURE_MIN_FILTER,gl.TEXTURE_MAG_FILTER])gl.texParameteri(gl.TEXTURE_2D,filter,gl.LINEAR);
    const uniform={};for(const key of ['size','origin','extent','offset','axes','viewport','radius','light','dpr','menu'])uniform[key]=gl.getUniformLocation(program,key);
    return {canvas,gl,uniform,last:null};
  }
  function draw(){
    const started=performance.now();let draws=0;
    frame=0;
    for(const [element,surface] of surfaces){
      if(element.isConnected)continue;
      surface?.gl.getExtension('WEBGL_lose_context')?.loseContext();
      surfaces.delete(element);
    }
    const active=!!image&&!!origin&&!!view&&!accessibility.matches&&document.documentElement.dataset.ui==='ios';
    document.body.classList.toggle('canvas-glass-active',active);
    if(!active)return;
    const dpr=devicePixelRatio, light=document.documentElement.dataset.theme==='light';
    for(const el of document.querySelectorAll(selector)){
      const rect=el.getBoundingClientRect();if(el.hidden||!rect.width||!rect.height||!el.getClientRects().length)continue;
      if(!surfaces.has(el)){try{surfaces.set(el,setup(el));}catch{surfaces.set(el,null);}}
      const surface=surfaces.get(el);if(!surface)continue;
      const {canvas,gl,uniform:u}=surface;
      if(canvas.parentNode!==el)el.prepend(canvas);
      canvas.style.top=el.scrollTop+'px';
      const w=Math.round(rect.width*dpr),h=Math.round(rect.height*dpr);
      if(!w||!h)continue;
      if(canvas.width!==w||canvas.height!==h){canvas.width=w;canvas.height=h;gl.viewport(0,0,w,h);}
      if(surface.last!==image){gl.texImage2D(gl.TEXTURE_2D,0,gl.RGB,gl.RGB,gl.UNSIGNED_BYTE,image);surface.last=image;metrics.uploads++;}
      const radius=Math.min(parseFloat(getComputedStyle(el).borderTopLeftRadius)||0,rect.height/2,rect.width/2);
      gl.uniform2f(u.size,w,h);gl.uniform2f(u.origin,origin[0]+rect.left*dpr,origin[1]+rect.top*dpr);
      gl.uniform4fv(u.axes,view.matrix.slice(0,4));gl.uniform2fv(u.offset,view.matrix.slice(4));
      gl.uniform2f(u.extent,view.width,view.height);gl.uniform4fv(u.viewport,view.view);
      gl.uniform1f(u.radius,radius*dpr);gl.uniform1f(u.dpr,dpr);gl.uniform1f(u.light,light?1:0);
      gl.uniform1f(u.menu,el.matches('#liquid-select-menu,#composer-skills-panel,#reference-mentions,.motion-exit')?1:0);
      canvas.dataset.glassDocument=String(view.id);
      gl.drawArrays(gl.TRIANGLE_STRIP,0,4);
      draws++;
      if(!el.classList.contains('glass-ready'))el.classList.add('glass-ready');
    }
    if(draws){const elapsed=performance.now()-started;metrics.frames++;metrics.draws+=draws;metrics.cpuMs.push(elapsed);if(metrics.cpuMs.length>512)metrics.cpuMs.shift();metrics.maxCpuMs=Math.max(metrics.maxCpuMs,elapsed);}
    if(performance.now()<animateUntil)requestDraw();
  }
  function requestDraw(){if(!frame)frame=requestAnimationFrame(draw);}
  function transition(){animateUntil=performance.now()+300;requestDraw();}
  window.aiFillGlass={
    metrics,
    transfer(element,ghost){
      const surface=surfaces.get(element);
      if(!surface)return;
      surfaces.delete(element);surfaces.set(ghost,surface);
      ghost.dataset.taskbarGlass='true';ghost.classList.add('glass-ready');
      ghost.append(surface.canvas);transition();
    }
  };
  chrome.webview.addEventListener('message',async({data})=>{
    if(data.glassOrigin){origin=data.glassOrigin;requestDraw();}
    const next=data.canvasMaterial;if(!next)return;
    if(next.clear){loading++;view=image=null;requestDraw();return;}
    if(!Array.isArray(next.matrix)||next.matrix.length!==6||!next.matrix.every(Number.isFinite))return;
    if(next.jpeg){
      const ticket=++loading,bitmap=new Image();bitmap.src='data:image/jpeg;base64,'+next.jpeg;
      try{await bitmap.decode();}catch{return;}if(ticket!==loading)return;
      image=bitmap;view=next;
    }else if(view?.id===next.id)view=next;
    requestDraw();
  });
  new MutationObserver(transition).observe(document.body,{subtree:true,attributes:true,attributeFilter:['class','hidden','aria-expanded','data-theme']});
  new MutationObserver(transition).observe(document.documentElement,{attributes:true,attributeFilter:['data-theme','data-ui']});
  addEventListener('resize',transition);addEventListener('scroll',requestDraw,true);accessibility.addEventListener('change',requestDraw);
})();
