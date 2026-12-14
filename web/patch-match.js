'use strict';
// Registration uses protected context; color matching can also explicitly use
// an opaque full frame. Low-confidence fits leave geometry/colors alone.
(() => {
  const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
  function gray(rgba, mask, w, h) {
    const pixels = new Float32Array(w * h), valid = new Uint8Array(w * h);
    for (let i = 0; i < pixels.length; i++) { const p = i * 4; pixels[i] = (rgba[p] * .299 + rgba[p + 1] * .587 + rgba[p + 2] * .114) / 255; valid[i] = rgba[p + 3] > 250 && (!mask || mask[p + 3] > 250) ? 1 : 0; }
    return { pixels, valid, w, h };
  }
  function half(image) {
    const w = Math.floor(image.w / 2), h = Math.floor(image.h / 2), pixels = new Float32Array(w * h), valid = new Uint8Array(w * h);
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) { const a = y * 2 * image.w + x * 2, b = a + image.w, i = y * w + x; pixels[i] = (image.pixels[a] + image.pixels[a + 1] + image.pixels[b] + image.pixels[b + 1]) / 4; valid[i] = image.valid[a] && image.valid[a + 1] && image.valid[b] && image.valid[b + 1]; }
    return { pixels, valid, w, h };
  }
  function sample(p, w, x, y) { const ix = Math.floor(x), iy = Math.floor(y), a = iy * w + ix, dx = x - ix, dy = y - iy; return p[a] * (1 - dx) * (1 - dy) + p[a + 1] * dx * (1 - dy) + p[a + w] * (1 - dx) * dy + p[a + w + 1] * dx * dy; }
  function opaque(image, x, y) {
    const ix = Math.floor(x), iy = Math.floor(y);
    for (let dy = -1; dy <= 2; dy++) for (let dx = -1; dx <= 2; dx++) if (!image.valid[(iy + dy) * image.w + ix + dx]) return false;
    return true;
  }
  function matrix(p, w, h) { const a = 1 + p[2] / w, d = 1 + p[3] / h, c = p[4] / h, b = p[5] / w; return { a, b, c, d, tx: p[0] - (a - 1) * (w - 1) / 2 - c * (h - 1) / 2, ty: p[1] - (d - 1) * (h - 1) / 2 - b * (w - 1) / 2 }; }
  function points(ref) {
    const out = [], step = ref.w > 300 ? 2 : 1, { w, h, pixels: r, valid: v } = ref;
    for (let y = 3; y < h - 3; y += step) for (let x = 3; x < w - 3; x += step) { const i = y * w + x; if (v[i] && v[i - 2] && v[i + 2] && v[i - w * 2] && v[i + w * 2] && Math.abs(r[i + 1] - r[i - 1]) + Math.abs(r[i + w] - r[i - w]) > .014) out.push([x, y, r[i], (x - (w - 1) / 2) / w, (y - (h - 1) / 2) / h]); }
    return out;
  }
  function statistics(ref, gen, list, p) {
    const m = matrix(p, ref.w, ref.h), pairs = []; let sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
    for (const point of list) { const [x, y, r] = point, u = m.a * x + m.c * y + m.tx, v = m.b * x + m.d * y + m.ty; if (u < 2 || v < 2 || u >= gen.w - 3 || v >= gen.h - 3 || !opaque(gen, u, v)) continue; const g = sample(gen.pixels, gen.w, u, v); pairs.push([point, u, v, g]); sx += g; sy += r; sxx += g * g; syy += r * r; sxy += g * r; }
    if (!pairs.length) return { pairs, gain: 1, bias: 0, cost: Infinity, correlation: 0 };
    const n = pairs.length, vx = sxx - sx * sx / n, vy = syy - sy * sy / n, cov = sxy - sx * sy / n;
    const gain = clamp(cov / Math.max(vx, 1e-8), .65, 1.5), bias = clamp((sy - gain * sx) / n, -.25, .25); let cost = 0;
    for (const [point, u, v, g] of pairs) { const e = point[2] - gain * g - bias; cost += Math.log1p(e * e / .0025); }
    return { pairs, gain, bias, cost: n ? cost / n : Infinity, correlation: cov / Math.sqrt(Math.max(vx * vy, 1e-12)) };
  }
  function solve(a, b) {
    const n = b.length, rows = a.map((row, i) => [...row, b[i]]);
    for (let i = 0; i < n; i++) { let pivot = i; for (let j = i + 1; j < n; j++) if (Math.abs(rows[j][i]) > Math.abs(rows[pivot][i])) pivot = j; [rows[i], rows[pivot]] = [rows[pivot], rows[i]]; if (Math.abs(rows[i][i]) < 1e-9) return null; const div = rows[i][i]; for (let k = i; k <= n; k++) rows[i][k] /= div; for (let j = 0; j < n; j++) if (j !== i) { const mul = rows[j][i]; for (let k = i; k <= n; k++) rows[j][k] -= mul * rows[i][k]; } }
    return rows.map(row => row[n]);
  }
  const identity = () => ({ a: 1, b: 0, c: 0, d: 1, tx: 0, ty: 0, applied: false, correlation: 0, samples: 0 });
  function register(refRgba, genRgba, mask, w, h) {
    const refs = [gray(refRgba, mask, w, h)], gens = [gray(genRgba, null, w, h)];
    while (Math.min(refs[refs.length - 1].w, refs[refs.length - 1].h) >= 100) { refs.push(half(refs[refs.length - 1])); gens.push(half(gens[gens.length - 1])); }
    let p = [0, 0, 0, 0, 0, 0], lastW = refs[refs.length - 1].w, lastH = refs[refs.length - 1].h;
    for (let level = refs.length - 1; level >= 0; level--) {
      const ref = refs[level], gen = gens[level], list = points(ref); if (list.length < 80) continue;
      p = p.map((v, i) => v * ([0, 2, 4].includes(i) ? ref.w / lastW : ref.h / lastH)); lastW = ref.w; lastH = ref.h;
      for (let iter = 0; iter < 30; iter++) {
        const stat = statistics(ref, gen, list, p); if (stat.pairs.length < 80) break;
        const a = Array.from({ length: 6 }, () => Array(6).fill(0)), b = Array(6).fill(0);
        for (const [point, u, v, g] of stat.pairs) {
          const gx = stat.gain * (sample(gen.pixels, gen.w, u + 1, v) - sample(gen.pixels, gen.w, u - 1, v)) / 2, gy = stat.gain * (sample(gen.pixels, gen.w, u, v + 1) - sample(gen.pixels, gen.w, u, v - 1)) / 2;
          const e = point[2] - stat.gain * g - stat.bias, weight = 1 / (1 + e * e / .0025), j = [gx, gy, gx * point[3], gy * point[4], gx * point[4], gy * point[3]];
          for (let i = 0; i < 6; i++) { b[i] += weight * j[i] * e; for (let k = 0; k < 6; k++) a[i][k] += weight * j[i] * j[k]; }
        }
        for (let i = 0; i < 6; i++) a[i][i] += .0001;
        const delta = solve(a, b); if (!delta) break; let accepted = false;
        for (let factor = 1; factor >= .125; factor /= 2) {
          const next = p.map((v, i) => v + clamp(delta[i], -2, 2) * factor);
          if (Math.abs(next[0]) > ref.w * .06 || Math.abs(next[1]) > ref.h * .06 || Math.abs(next[2]) > ref.w * .06 || Math.abs(next[3]) > ref.h * .06 || Math.abs(next[4]) > ref.h * .04 || Math.abs(next[5]) > ref.w * .04) continue;
          if (statistics(ref, gen, list, next).cost < stat.cost) { p = next; accepted = true; break; }
        }
        if (!accepted || Math.max(...delta.map(Math.abs)) < .015) break;
      }
    }
    const ref = refs[0], gen = gens[0], list = points(ref), before = statistics(ref, gen, list, [0, 0, 0, 0, 0, 0]);
    if (lastW !== w) p = p.map((v, i) => v * ([0, 2, 4].includes(i) ? w / lastW : h / lastH));
    const after = statistics(ref, gen, list, p), m = matrix(p, w, h);
    if (after.pairs.length < 200 || after.correlation < .75 || !(after.cost < before.cost * .8) || Math.max(...p.map(Math.abs)) < .12) {
      const rejected = after.pairs.length < 200 ? 'insufficient-samples' : after.correlation < .75 ? 'low-correlation' : 'weak-fit';
      return { ...identity(), correlation: before.correlation, samples: before.pairs.length, rejected };
    }
    return { ...m, applied: true, correlation: after.correlation, samples: after.pairs.length };
  }
  function color(ref, generated, mask = null) {
    const pairs = [];
    for (let i = 0; i < ref.length; i += 16) if ((!mask || mask[i + 3] > 250) && ref[i + 3] > 250 && generated[i + 3] > 250) {
      if ([0, 1, 2].every(c => ref[i + c] > 8 && ref[i + c] < 247 && generated[i + c] > 8 && generated[i + c] < 247)) pairs.push([i, .299 * (ref[i] - generated[i]) + .587 * (ref[i + 1] - generated[i + 1]) + .114 * (ref[i + 2] - generated[i + 2])]);
    }
    const none = { gain: [1, 1, 1], offset: [0, 0, 0], applied: false };
    if (pairs.length < 150) return none;
    const gains = [], offsets = []; let initial = 0, final = 0, corrMin = 1;
    for (let c = 0; c < 3; c++) {
      let gain = 1, offset = 0;
      for (let iter = 0; iter < 4; iter++) {
        let n = 0, sx = 0, sy = 0, xx = 0, yy = 0, xy = 0;
        for (const [i] of pairs) { const x = generated[i + c], y = ref[i + c], e = y - gain * x - offset, weight = 1 / (1 + e * e / 100); n += weight; sx += weight * x; sy += weight * y; xx += weight * x * x; yy += weight * y * y; xy += weight * x * y; }
        const vx = xx - sx * sx / n, vy = yy - sy * sy / n, cov = xy - sx * sy / n;
        gain = vx / n > 20 ? clamp(cov / vx, .8, 1.25) : 1; offset = clamp((sy - gain * sx) / n, -24, 24);
        if (iter === 3 && vx / n > 20) corrMin = Math.min(corrMin, cov / Math.sqrt(Math.max(vx * vy, 1e-8)));
      }
      gains.push(gain); offsets.push(offset);
      for (const [i] of pairs) { initial += Math.min(30, Math.abs(ref[i + c] - generated[i + c])); final += Math.min(30, Math.abs(ref[i + c] - gain * generated[i + c] - offset)); }
    }
    if (corrMin < .85 || initial / pairs.length < 3 || !(final < initial * .8) || final / pairs.length > 18) return none;
    return { gain: gains, offset: offsets, applied: true };
  }
  function applyColor(pixels, correction) { if (!correction.applied) return; for (let i = 0; i < pixels.length; i += 4) if (pixels[i + 3]) for (let c = 0; c < 3; c++) pixels[i + c] = pixels[i + c] * correction.gain[c] + correction.offset[c]; }
  // A new subject has no source counterpart. Only propagate a bounded constant
  // cast when independent, distributed texture correspondences agree. Never
  // infer a foreground palette or contrast curve from the old subject.
  function globalCast(reference, generated, mask, w, h) {
    const none = reason => ({ applied:false, reason, gain:[1,1,1], offset:[0,0,0] });
    if (reference.length !== w*h*4 || generated.length !== reference.length || (mask && mask.length !== reference.length)) return none('invalid-evidence');
    const rows=[],hist=Array.from({length:3},()=>new Uint32Array(49));
    const step=Math.max(1,Math.ceil(Math.sqrt(w*h/32000)));let candidates=0;
    const valid = i => reference[i+3]>250 && generated[i+3]>250 && (!mask || mask[i+3]>250);
    for(let y=2;y<h-2;y+=step)for(let x=2;x<w-2;x+=step){
      const i=4*(y*w+x),neighbors=[i-4,i+4,i-w*4,i+w*4];
      if(!valid(i) || neighbors.some(j=>!valid(j)))continue;
      if([0,1,2].some(c=>reference[i+c]<12 || reference[i+c]>243 || generated[i+c]<12 || generated[i+c]>243))continue;
      let texture=0,error=0;
      for(let c=0;c<3;c++)for(const [a,b] of [[i-4,i+4],[i-w*4,i+w*4]]){
        const r=reference[b+c]-reference[a+c],g=generated[b+c]-generated[a+c];texture+=r*r;error+=(r-g)*(r-g);
      }
      // Flat swatches and moved/changed structures cannot establish a cast.
      if(texture<36)continue;candidates++;
      if(error>54)continue;
      const d=[0,1,2].map(c=>reference[i+c]-generated[i+c]);
      if(d.some(v=>Math.abs(v)>24))continue;
      rows.push({i,x,y,d});for(let c=0;c<3;c++)hist[c][d[c]+24]++;
    }
    if(rows.length<200 || rows.length<candidates*.7)return none('insufficient-correspondence');
    // Average the two central samples for an even population. Choosing the
    // lower median would mistake symmetric +/-1 noise for a -1 cast.
    const median=hist.map(values=>{let sum=0,lower;for(let j=0;j<49;j++){sum+=values[j];if(lower===undefined&&sum>Math.floor((rows.length-1)/2))lower=j-24;if(sum>Math.floor(rows.length/2))return (lower+j-24)/2;}return 0;});
    const agreed=rows.filter(p=>p.d.every((v,c)=>Math.abs(v-median[c])<=2));
    if(agreed.length<200 || agreed.length<candidates*.8)return none('nonuniform-cast');
    // Texture selection may slightly unbalance otherwise symmetric noise.
    // The median locates the robust cluster; its bounded inlier mean estimates
    // the centre, rather than choosing either noisy endpoint as the shift.
    const offset=[0,1,2].map(c=>agreed.reduce((sum,p)=>sum+p.d[c],0)/agreed.length);
    if(Math.max(...offset.map(Math.abs))<.75)return none('neutral');
    const cells=new Uint32Array(16),sums=Array.from({length:16},()=>[0,0,0]),lo=[255,255,255],hi=[0,0,0];
    for(const p of agreed){const cell=Math.min(3,Math.floor(p.y*4/h))*4+Math.min(3,Math.floor(p.x*4/w));cells[cell]++;for(let c=0;c<3;c++){sums[cell][c]+=p.d[c];lo[c]=Math.min(lo[c],reference[p.i+c]);hi[c]=Math.max(hi[c],reference[p.i+c]);}}
    const used=Array.from(cells.keys()).filter(i=>cells[i]>=Math.max(8,agreed.length*.015));
    if(used.length<6 || new Set(used.map(i=>i%4)).size<3 || new Set(used.map(i=>i>>2)).size<3 || Math.max(...hi.map((v,c)=>v-lo[c]))<32)return none('localized-evidence');
    if(used.filter(i=>sums[i].every((v,c)=>Math.abs(v/cells[i]-offset[c])<=.75)).length<used.length*.8)return none('inconsistent-tile-means');
    return {applied:true,gain:[1,1,1],offset,method:'distributed-context-offset',samples:agreed.length,candidates,agreement:agreed.length/candidates,tiles:used.length,evidence:mask?'protected-context':'unchanged-texture'};
  }
  // The outer return feather lies outside the authored selection but inside
  // the model's editable mask. Small casts here can differ from protected
  // pixels far away. Estimate a translation only when both the upper and
  // lower half of the residual distribution support the same sign.
  function seamColor(reference, generated, mask) {
    const hist = Array.from({length:3}, () => new Uint32Array(49));
    // A warm wooden surface and a neutral wall can respond differently to the
    // same model/preset. Learn only from the corresponding outer overlap.
    const bins=new Map();
    const materialKey=(r,g,b)=>Math.round(g/32)*17+Math.round((r-b+256)/32);
    let count = 0;
    for (let i=0;i<reference.length;i+=4) {
      if (mask[i+3]<8 || mask[i+3]>246 || reference[i+3]<250 || generated[i+3]<250) continue;
      const dr=reference[i]-generated[i], dg=reference[i+1]-generated[i+1], db=reference[i+2]-generated[i+2];
      if (Math.max(Math.abs(dr),Math.abs(dg),Math.abs(db))>24) continue;
      hist[0][24+dr]++; hist[1][24+dg]++; hist[2][24+db]++; count++;
      const key=materialKey(reference[i],reference[i+1],reference[i+2]);
      if(!bins.has(key))bins.set(key,{n:0,hist:Array.from({length:3},()=>new Uint32Array(49))});
      const bin=bins.get(key);
      bin.n++;bin.hist[0][24+dr]++;bin.hist[1][24+dg]++;bin.hist[2][24+db]++;
    }
    if (count<200) return null;
    const median = (values,n) => { let sum=0; for(let j=0;j<49;j++){sum+=values[j];if(sum>=n/2)return j-24;}return 0; };
    const offset=hist.map(h=>median(h,count));
    const agrees=hist.every((values,c)=>values.reduce((n,v,j)=>n+(Math.abs(j-24-offset[c])<=3?v:0),0)>=count*.68);
    if(!agrees)return null;
    const palette={};
    for(const [key,bin] of bins){
      if(bin.n<80)continue;
      const local=bin.hist.map(h=>median(h,bin.n));
      const stable=bin.hist.every((h,c)=>h.reduce((n,v,j)=>n+(Math.abs(j-24-local[c])<=4?v:0),0)>=.68*bin.n);
      if(stable)palette[key]=local;
    }
    if(!offset.some(Boolean) && !Object.values(palette).some(values=>values.some(Boolean)))return null;
    return {gain:[1,1,1],offset,applied:true,samples:count,method:'outer-overlap-median',palette};
  }
  // Refine small, spatially varying residuals only on contiguous background
  // that agrees with the fit learned in the feather outside the selection.
  function backgroundField(source, generated, mask, w, h, fit) {
    const matched = generated.slice();
    correctBackground(matched, source, fit);
    const step = 12, cols = Math.ceil(w / step), rows = Math.ceil(h / step);
    const cells = new Array(cols * rows), connected = new Uint8Array(cells.length), queue = [];
    for (let cy = 0; cy < rows; cy++) for (let cx = 0; cx < cols; cx++) {
      const sum = [0, 0, 0], squared = [0, 0, 0];
      let total = 0, n = 0, anchors = 0;
      for (let y = cy * step; y < Math.min(h, (cy + 1) * step); y++) {
        for (let x = cx * step; x < Math.min(w, (cx + 1) * step); x++) {
          const i = 4 * (y * w + x);
          total++;
          if (source[i+3] < 250 || matched[i+3] < 250) continue;
          const residual = [source[i]-matched[i], source[i+1]-matched[i+1], source[i+2]-matched[i+2]];
          if (residual.some(v => Math.abs(v) > 10)) continue;
          n++;
          if (mask[i+3] > 8 && mask[i+3] < 247) anchors++;
          for (let c = 0; c < 3; c++) {
            sum[c] += residual[c];
            squared[c] += residual[c] * residual[c];
          }
        }
      }
      if (n < total * .84 || !n) continue;
      const mean = sum.map(v => v/n);
      if (mean.some((v,c) => Math.abs(v) > 4 || squared[c]/n-v*v > 12)) continue;
      const index = cy * cols + cx;
      cells[index] = mean;
      if (anchors >= n/4) { connected[index] = 1; queue.push(index); }
    }
    for (let head = 0; head < queue.length; head++) {
      const i = queue[head], x = i % cols;
      for (const j of [x ? i-1 : -1, x+1<cols ? i+1 : -1, i-cols, i+cols]) {
        if (!cells[j] || connected[j] || cells[i].some((v,c) => Math.abs(v-cells[j][c]) > 2.5)) continue;
        connected[j] = 1; queue.push(j);
      }
    }
    const values = new Float32Array(cells.length * 3);
    for (const i of queue) values.set(cells[i],i*3);
    return {values, cols, rows, step, width:w, height:h};
  }
  function correctBackground(pixels, source, fit, field, width, height, firstY = 0) {
    for (let i = 0; i < pixels.length; i += 4) {
      if (!pixels[i+3] || source[i+3] < 250) continue;
      let difference = 0;
      const l=source[i+1]/32, h=(source[i]-source[i+2]+256)/32;
      const li=Math.floor(l),hi=Math.floor(h),dl=l-li,dh=h-hi;
      const key=li*17+hi, palette=fit.palette;
      const a=palette && palette[key] || fit.offset,b=palette && palette[key+1] || fit.offset;
      const d=palette && palette[key+17] || fit.offset,e=palette && palette[key+18] || fit.offset;
      let i00=0,i01=0,i10=0,i11=0,fx=0,fy=0;
      if(field){
        const x=clamp(((i/4%width)+.5)*field.width/(width*field.step)-.5,0,field.cols-1);
        const y=clamp((firstY+Math.floor(i/4/width)+.5)*field.height/(height*field.step)-.5,0,field.rows-1);
        const ix=Math.floor(x),iy=Math.floor(y);
        fx=x-ix;fy=y-iy;
        i00=3*(iy*field.cols+ix);i01=i00+(ix+1<field.cols?3:0);
        i10=i00+(iy+1<field.rows?3*field.cols:0);i11=i10+i01-i00;
      }
      function delta(c){
        let offset=(1-dl)*((1-dh)*a[c]+dh*b[c])+dl*((1-dh)*d[c]+dh*e[c]);
        if(field){const v=field.values;offset+=(1-fy)*((1-fx)*v[i00+c]+fx*v[i01+c])+fy*((1-fx)*v[i10+c]+fx*v[i11+c]);}
        return pixels[i+c]*(fit.gain[c]-1)+offset;
      }
      for (let c = 0; c < 3; c++) difference = Math.max(difference, Math.abs(pixels[i+c] + delta(c) - source[i+c]));
      const t = clamp((36 - difference) / 26, 0, 1), weight = t * t * (3-2*t);
      for (let c = 0; c < 3; c++) pixels[i+c] += weight * delta(c);
    }
  }
  const api = { register, color, seamColor, globalCast, applyColor, correctBackground, backgroundField, matrix };
  if (typeof module !== 'undefined') module.exports = api; else globalThis.patchMatch = api;
})();
