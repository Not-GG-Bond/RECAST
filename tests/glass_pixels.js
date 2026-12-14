// Sample actual WebGL pixels before the default framebuffer is released.
(() => {
  const original = WebGLRenderingContext.prototype.drawArrays;
  window.restoreGlassPixelProbe=()=>{WebGLRenderingContext.prototype.drawArrays=original;};
  window.glassSample = null;
  WebGLRenderingContext.prototype.drawArrays = function (...args) {
    original.apply(this, args);
    if (!this.canvas.matches('.taskbar > .canvas-glass')) return;
    const w=this.drawingBufferWidth,h=this.drawingBufferHeight,n=256;
    if(w<n+2 || h<48)return;
    const x0=Math.round(w/2)-n/2,dpr=devicePixelRatio;
    function sample(y){
      const pixels=new Uint8Array(n*4);
      this.readPixels(x0,h-Math.round(y*dpr)-1,n,1,this.RGBA,this.UNSIGNED_BYTE,pixels);
      const red=Array.from({length:n},(_,i)=>pixels[4*i]);
      const blue=Array.from({length:n},(_,i)=>pixels[4*i+2]);
      let c=0,s=0;
      for(let i=0;i<n;i++){const angle=2*Math.PI*i/(64*dpr);c+=red[i]*Math.cos(angle);s+=red[i]*Math.sin(angle);}
      return {span:Math.max(...red)-Math.min(...red),phase:Math.atan2(s,c),amplitude:2*Math.hypot(s,c)/n,blue:Math.min(...blue)-Math.max(...red)};
    }
    const rim=sample.call(this,2),center=sample.call(this,22);
    let shift=(rim.phase-center.phase)*64/(2*Math.PI)+2-22;
    shift=((shift%64)+96)%64-32;
    window.glassSample={document:Number(this.canvas.dataset.glassDocument),span:center.span,rimShift:Math.abs(shift),blue:center.blue,amplitude:center.amplitude};
  };
})();
