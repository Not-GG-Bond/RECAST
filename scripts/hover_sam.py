"""Local point segmentation. Model: Xenova/slimsam-77-uniform, ONNX quantized."""
import base64, io, sys
from functools import lru_cache
from pathlib import Path
import numpy as np
import onnxruntime as ort
from PIL import Image, ImageFilter, ImageDraw

root = Path(sys.argv[1]).resolve() if __name__ == '__main__' and len(sys.argv)>1 else Path(__file__).resolve().parent
options = ort.SessionOptions()
options.intra_op_num_threads = 4
def load(name):
    return ort.InferenceSession(str(root / (name+'_quantized.onnx')), options, providers=['CPUExecutionProvider'])

def embedding(image):
    scale = 1024/max(image.size)
    width, height = [max(1,round(d*scale)) for d in image.size]
    px = np.asarray(image.convert('RGB').resize((width,height),Image.Resampling.BILINEAR),dtype=np.float32)/255
    tensor = np.zeros((1,3,1024,1024),np.float32)
    tensor[0,:,:height,:width] = ((px-[.485,.456,.406])/[.229,.224,.225]).transpose(2,0,1)
    features = dict(zip(('image_embeddings','image_positional_embeddings'),encoder.run(None,{'pixel_values':tensor})))
    return width,height,features

def encode(image):
    global original,full,local,grid_rgb
    original=image.convert('RGB')
    candidates.cache_clear()
    boxed.cache_clear()
    thin_cache.clear()
    local=None
    full=embedding(original)
    grid_rgb=np.asarray(original.resize(full[:2],Image.Resampling.BILINEAR))

def predict(x,y,frame):
    width,height,features=frame
    points = np.array([[[[x*width,y*height],[0,0]]]],np.float32)
    scores,masks = decoder.run(None,dict(features,input_points=points,input_labels=np.array([[[1,-1]]],np.int64)))
    return scores[0,0],masks[0,0]

thin_cache=[]

def refine_thin(mask,width,height):
    # Work in the preview grid, across the short axis. A single decoder
    # pixel spans four preview pixels and can bridge folds and pairs of rods.
    scaled=Image.fromarray(mask).resize((width,height),Image.Resampling.BILINEAR,
                                        box=(0,0,width/4,height/4))
    result=np.asarray(scaled)>0
    y,x=np.nonzero(result)
    if not len(y): return result
    rows,rgb=(result,grid_rgb) if np.ptp(y)>=np.ptp(x) else (result.T,grid_rgb.transpose(1,0,2))
    lines=np.flatnonzero(rows.any(axis=1))
    left=rows[lines].argmax(1)
    right=rows.shape[1]-1-rows[lines,::-1].argmax(1)
    span=right-left+1
    valid=(span>=9)&(span<=65)&(left>=3)&(right+3<rows.shape[1])
    if not valid.any(): return result
    lines,left,right,span=(v[valid,None] for v in (lines,left,right,span))
    # Trim an overhang only when the outer strip continues the neighbouring
    # colour up to a pronounced edge. Keep the darker outline on the product.
    steps=np.arange(8)
    for edge,sign in ((left,1),(right,-1)):
        pos=edge+sign*steps
        samples=rgb[lines,pos].astype(np.int16)
        bg=rgb[lines,edge-sign].astype(np.int16)
        diff=np.abs(samples-bg).max(2)
        gradient=np.abs(samples[:,2:]-samples[:,:-2]).max(2)
        trim=(np.maximum.accumulate(diff[:,:-2],axis=1)<25)&(gradient>40)&(steps[:6]<span*.32)
        # Do not trim a dark rim against a rapidly changing background.
        trim &= np.abs(bg-rgb[lines,edge-3*sign]).max(2)<30
        remove=np.maximum.accumulate(trim[:,::-1],axis=1)[:,::-1]
        rows[lines,pos[:,:6]] &= ~remove
    # A single protruding scanline can pick up an occluding finger. Limit
    # spikes only between adjacent rows with consistent outer edges.
    if len(lines)>2:
        continuous=(lines[2:]-lines[:-2]==2)
        edges=rows[lines[:,0]]
        for edge,sign in ((edges.argmax(1)[:,None],1),(rows.shape[1]-1-edges[:,::-1].argmax(1)[:,None],-1)):
            lo,hi=edge[:-2],edge[2:]
            stable=continuous & (abs(lo-hi)<=2)
            bound=(lo+hi)//2
            spike=stable & ((bound-edge[1:-1])*sign>=3)
            pos=np.clip(edge[1:-1]+sign*steps,0,rows.shape[1]-1)
            rr,cc=np.nonzero(spike & ((bound-pos)*sign>0))
            rows[lines[1:-1][rr,0],pos[rr,cc]]=False
    # Only extend a gap already open at one end of a pair. Require a
    # background-coloured valley between two strong, distinct highlights.
    offsets=np.arange(span.max())
    pos=np.minimum(left+offsets,rows.shape[1]-1)
    stripe=rgb[lines,pos].astype(np.int16)
    bg1=rgb[lines,left-3].astype(np.int16)
    bg2=rgb[lines,right+3].astype(np.int16)
    mid=(offsets>=span*.26)&(offsets<span*.74)
    matches=np.minimum(np.abs(stripe-bg1).max(2),np.abs(stripe-bg2).max(2))<17
    lum=stripe.mean(2)
    high=np.where(offsets<span,lum,-1)
    peaks=np.minimum(np.maximum.accumulate(high,axis=1),np.maximum.accumulate(high[:,::-1],axis=1)[:,::-1])
    # A one-pixel transition beside a highlight belongs to the edge, not
    # the gap. Keep it to avoid eating the rim of a single glossy shaft.
    valley=mid & matches & (peaks>lum+45) & (peaks>190)
    valley &= np.roll(matches,1,axis=1) & np.roll(matches,-1,axis=1)
    open_gap=(mid & ~rows[lines,pos]).sum(1)>=2
    # Grow through consecutive rows only, never across an occluding hand.
    extend=open_gap.copy()
    viable=valley.any(1)
    adjacent=np.diff(lines[:,0])==1
    for i in range(1,len(lines)):
        extend[i] |= adjacent[i-1] and extend[i-1] and viable[i]
    for i in range(len(lines)-2,-1,-1):
        extend[i] |= adjacent[i] and extend[i+1] and viable[i]
    # Keep the core test strict. Once a gap is connected, also exclude its
    # neighbouring background samples so bilinear upsampling stays transparent.
    core=valley & extend[:,None]
    fringe=mid & matches & (peaks>lum+45) & (peaks>190)
    r,c=np.nonzero(core | (fringe & (np.roll(core,1,axis=1) | np.roll(core,-1,axis=1))))
    rows[lines[r,0],pos[r,c]]=False
    # Remove detached dots and smooth single-cell notches within the rough
    # mask. Never fill a one-pixel gap running between two separate shafts.
    padded=np.pad(result,1)
    count=np.zeros(len(y),np.uint8)
    for dy in range(3):
        for dx in range(3):
            count+=padded[y+dy,x+dx]
    result[y,x]=(result[y,x] & (count>=3)) | (count>=7)
    return result

def elongated(masks,scores,px,py,width,height):
    # Estimate direction near the pointer. Other instances occasionally leak
    # into a proposal, so exclude outliers before fitting its full axis.
    best=None
    for score,mask in zip(scores,masks):
        if score<.63 or mask[py,px]<=0:
            continue
        region=mask[:(height+3)//4,:(width+3)//4]>0
        if not 75<=region.sum()<=region.size*.06:
            continue
        y,x=np.where(region)
        z=np.column_stack((x-px,y-py))
        near=z[(z*z).sum(1)<36**2]
        if len(near)<40: continue
        v,d=np.linalg.eigh(np.cov(near.T))
        # A handle can be much wider than the metal shaft. Prefer the global
        # axis when the full proposal is already very straight.
        global_v,global_d=np.linalg.eigh(np.cov(z.T))
        if global_v[1]>80*global_v[0]:
            d=global_d
        elif v[1]<6*v[0]: continue
        close=np.abs((z-np.median(near,axis=0))@d[:,0])<9
        if close.mean()<.8: continue
        v,d=np.linalg.eigh(np.cov(z[close].T))
        if v[1]<50*v[0]: continue
        lo,hi=np.percentile(z[close]@d[:,1],[1,99]);span=hi-lo
        if span<48 or span<7*np.sqrt(v[0]): continue
        quality=score+min(span,140)*.003
        if best is None or quality>best[0]:
            best=quality,mask,d[:,1],z[close],np.array([px,py]),span
    return best

def remove_specks(mask,px,py):
    # Flood only sparse low-resolution predictions. Preserve separated long
    # parts of a gripped object and never remove the component under the cursor.
    h,w=mask.shape
    on=np.pad(mask>0,1).ravel()
    stride=w+2
    cutoff=max(10,int(on.sum()*.065))
    start=(py+1)*stride+px+1
    offsets=(-stride,-1,1,stride)
    for seed in np.flatnonzero(on).tolist():
        if not on[seed]: continue
        component=[seed];on[seed]=False
        for pixel in component:
            for delta in offsets:
                p=pixel+delta
                if on[p]:
                    component.append(p);on[p]=False
        if len(component)<cutoff and start not in component:
            for p in component: mask[p//stride-1,p%stride-1]=-10
    return mask

def whole_item(px,py,width,height,masks,scores):
    a=elongated(masks,scores,px,py,width,height)
    if a is None: return None
    _,mask,axis,z,origin,span=a
    center=z.mean(0)+origin
    yy,xx=np.ogrid[:mask.shape[0],:mask.shape[1]]
    corridor=np.abs((xx-center[0])*axis[1]-(yy-center[1])*axis[0])<8
    # Re-query a point away from the cursor. Merge only aligned predictions
    # with real common foreground. Do not paint the occluder between pieces.
    # Follow evidence for a continuation in any of the three proposals.
    iy,ix=np.where(corridor & (masks.max(0)>0))
    cloud=np.column_stack((ix,iy))-origin
    distances=cloud@axis
    base=mask>0
    for remote in np.percentile(distances,[3,93]):
        if abs(remote)<12: continue
        window=abs(distances-remote)<3
        if not window.any(): continue
        qx,qy=np.rint(cloud[window].mean(0)).astype(int)+origin
        s2,m2=predict(min(1,(qx*4+2)/width),min(1,(qy*4+2)/height),full)
        for score,other in zip(s2,m2):
            fg=other>0
            if score<.54 or np.count_nonzero(fg&corridor)<.89*fg.sum(): continue
            if np.count_nonzero(base&fg)>.46*len(z):
                # Extend the axis, without widening the middle of a detected
                # shaft into neighbouring objects at its contact points.
                distance=(xx-origin[0])*axis[0]+(yy-origin[1])*axis[1]
                proj=z@axis
                if score<.68 and (proj.min()<=remote if remote<0 else proj.max()>=remote):
                    if abs(remote)<span*.72: continue
                extension=distance<proj.min()+5 if remote<0 else distance>proj.max()-5
                if score>.72 and np.count_nonzero(fg&corridor)>.98*fg.sum():
                    extension |= distance<0 if remote<0 else distance>0
                mask=np.where(extension,np.maximum(mask,other),mask)
    return remove_specks(np.where(corridor,mask,-10),px,py)

def include_attached_top(parent):
    # Test a missing upper corner only on a compact upright item. A separate
    # cap must touch the object and stay within its footprint. Retain the
    # unmerged mask as the next candidate for deliberate detail selection.
    fg=parent>0
    yy,xx=np.nonzero(fg)
    l,t=xx.min(),yy.min();w,h=np.ptp(xx)+1,np.ptp(yy)+1
    if not (16<=w<=54 and 1.12*w<h<2.6*w):return parent
    width,height,_=full
    for f in (.68,.32):
        x,y=int(l+f*w),int(t+.105*h)
        if fg[y,x] or not fg[y:y+h//3,x-2:x+3].any():continue
        scores,regions=predict((4*x+2)/width,(4*y+2)/height,full)
        i=np.argmax(scores);extra=regions[i]>0
        if scores[i]<.84 or not extra[y,x] or not .05*len(xx)<extra.sum()<.36*len(xx):continue
        ey,ex=np.nonzero(extra)
        if ex.min()<l-3 or ex.max()>l+w+3 or ey.min()<t-3 or ey.max()>t+.47*h:continue
        around=np.asarray(Image.fromarray(fg.astype('uint8')).filter(ImageFilter.MaxFilter(7)))>0
        if (extra&around).sum()<.13*extra.sum():continue
        # Include adjoining trim if the same probe finds a second, overlapping
        # part, but never allow it to grow down into the support under the item.
        whole=np.maximum(parent,regions[i])
        for j,part in enumerate(regions):
            if j==i or scores[j]<.68:continue
            keep=part>0
            if keep.sum()>.45*len(xx) or (keep&extra).sum()<.8*extra.sum():continue
            sy,sx=np.nonzero(keep)
            if sx.min()>=l-5 and sx.max()<=l+w+5 and sy.min()>=t-3 and sy.max()<=t+.57*h:
                whole=np.maximum(whole,part)
        both=Image.fromarray((whole>0).astype('uint8')).filter(ImageFilter.MaxFilter(5)).filter(ImageFilter.MinFilter(5))
        return np.maximum(whole,np.where(np.asarray(both),1.,-10.)).astype(np.float32)
    return parent

def compact_object(masks,scores,order,px,py):
    # The most confident mask on a small object is often just its lid or
    # face. Prefer a compact parent with a similar footprint and score.
    # Keep the original alternatives available for right-click cycling.
    first=order[0]
    child=masks[first]>0
    area=child.sum()
    if not child[py,px] or not 32<=area<=1500: return masks[order]
    for i in sorted(order[1:],key=lambda j: -(masks[j]>0).sum()):
        if scores[i]<max(.71,scores[first]-.15) or masks[i,py,px]<=0: continue
        fg=masks[i]>0
        if not area*1.3<fg.sum()<area*6 or (fg&child).sum()<area*.89: continue
        parent=remove_specks(masks[i].copy(),px,py)
        yy,xx=np.nonzero(parent>0)
        w,h=np.ptp(xx)+1,np.ptp(yy)+1
        if max(w,h)>70 or len(xx)<.52*w*h or max(w,h)>2.8*min(w,h): continue
        merged=include_attached_top(parent)
        if merged is not parent:return merged,parent,masks[first]
        return (parent,)+tuple(masks[j] for j in order if j!=i)
    return masks[order]

@lru_cache(maxsize=24)
def candidates(px,py):
    width,height,_=full
    scores,masks=predict(px/width,py/height,full)
    # Prefer masks containing the pointer. Keep all three for manual cycling.
    inside=masks[:,py//4,px//4]>0
    order=np.argsort(-(scores+inside.astype(np.float32)))
    item=whole_item(px//4,py//4,width,height,masks,scores)
    if item is not None:
        refined=refine_thin(item,width,height)
        if not refined[py,px]: return masks[order]
        thin_cache.insert(0,refined)
        del thin_cache[10:]
        return refined,masks[order[0]],masks[order[1]]
    return compact_object(masks,scores,order,px//4,py//4)

@lru_cache(maxsize=40)
def boxed(left,top,right,bottom):
    # Labels 2/3 are SAM's top-left and bottom-right prompts.
    w,h,features=full
    rect=np.array([[[[left*w,top*h],[right*w,bottom*h]]]],np.float32)
    scores,masks=decoder.run(None,dict(features,input_points=rect,input_labels=np.array([[[2,3]]],np.int64)))
    result=masks[0,0]
    inside=np.zeros(result.shape[1:],bool)
    inside[int(top*h/4):int(np.ceil(bottom*h/4)),int(left*w/4):int(np.ceil(right*w/4))]=True
    fg=result>0
    overlap=(fg & inside).sum(axis=(1,2))/np.maximum(1,(fg | inside).sum(axis=(1,2)))
    return result[np.argmax(scores[0,0]+overlap*.65)].copy()

def selection(x,y,rank,box=None):
    global local
    width,height,_=full
    px,py=min(width-1,int(x*width)),min(height-1,int(y*height))
    area=(0,0,width,height)
    if box is not None:
        mask=boxed(*box)
        rw,rh=width,height
    elif rank==3:
        # Explicit detail mode re-encodes a crop once. Never do this on pointer motion.
        w,h=original.size
        cw,ch=max(1,w//2),max(1,h//2)
        left=max(0,min(w-cw,round(x*w)-cw//2)); top=max(0,min(h-ch,round(y*h)-ch//2))
        box=left,top,left+cw,top+ch
        if local is None or local[0]!=box:
            local=box,embedding(original.crop(box))
        scores,masks=predict((x*w-left)/cw,(y*h-top)/ch,local[1])
        mask=masks[np.argmax(scores)]
        area=round(left*width/w),round(top*height/h),round((left+cw)*width/w),round((top+ch)*height/h)
        rw,rh=local[1][:2]
    else:
        mask=next((m for m in thin_cache if m[py,px]),None) if rank==0 else None
        if mask is None: mask=candidates(px,py)[rank]
        if mask.dtype==np.bool_:
            return base64.b64encode(np.packbits(mask,bitorder='little')).decode('ascii')
        rw,rh=width,height
    # Crop out model padding before mapping to the document.
    target=(max(1,area[2]-area[0]),max(1,area[3]-area[1]))
    scaled=Image.fromarray(mask).resize(target,Image.Resampling.BILINEAR,box=(0,0,rw/4,rh/4))
    binary=np.zeros((height,width),dtype=bool)
    binary[area[1]:area[3],area[0]:area[2]]=np.asarray(scaled)>0
    if box is None and rank in (0,1):
        # If the primary pick is a loaded shallow dish, retain the unmodified
        # rim as the first right-click alternative. Never alter a drawn mask.
        primary=binary
        if rank==1:
            proposal=candidates(px,py)[0]
            if proposal.dtype==np.bool_:return packed(binary)
            primary=np.asarray(Image.fromarray(proposal).resize(target,Image.Resampling.BILINEAR,box=(0,0,rw/4,rh/4)))>0
        filled=loaded_dish(primary)
        if filled is not None:binary=filled if rank==0 else primary
    return packed(binary)


def packed(binary):
    return base64.b64encode(np.packbits(binary,bitorder='little')).decode('ascii')


def loaded_dish(binary):
    # Require a broad elliptic contour, a textured enclosed object and an
    # actual support shadow. Do not fill arbitrary holes in text or handles.
    mask=Image.fromarray(binary)
    bounds=mask.getbbox()
    if not bounds:return None
    l,t,r,b=bounds;w,h=r-l,b-t
    if w<90 or h<34 or not h<w<5*h:return None
    # A few disconnected glints can inflate the candidate bounds. Trim only
    # low-mass outliers separated by a completely empty row or column.
    section=binary[t:b,l:r]
    def dense_span(counts):
        middle=counts.cumsum().searchsorted(counts.sum()//2)
        gaps=np.flatnonzero(counts==0)
        i=np.searchsorted(gaps,middle)
        return (gaps[i-1]+1 if i else 0,gaps[i] if i<len(gaps) else len(counts))
    x1,x2=dense_span(section.sum(axis=0));y1,y2=dense_span(section.sum(axis=1))
    if section[y1:y2,x1:x2].sum()<.95*section.sum():return None
    l,t,r,b=l+x1,t+y1,l+x2,t+y2;w,h=r-l,b-t
    if w<90 or h<34 or not 1.65*h<w<4.8*h:return None
    inside=binary[t:b,l:r]
    if not .29<inside.mean()<.62:return None
    # Seal only narrow breaks in the rim for the interior connectivity test.
    pad=4
    # Test connectivity on a small grid so the cost stays bounded on hover.
    small=mask.crop((l,t,r,b)).resize((112,64),Image.Resampling.NEAREST)
    canvas=Image.fromarray(np.pad(np.asarray(small,dtype=np.uint8)*255,pad))
    closed=canvas.filter(ImageFilter.MaxFilter(7)).filter(ImageFilter.MinFilter(7))
    ImageDraw.floodfill(closed,(0,0),127)
    closed=closed.crop((pad,pad,112+pad,64+pad)).resize((w,h),Image.Resampling.NEAREST)
    interior=np.asarray(closed)==0
    if not .11<interior.mean()<.47 or not .63<(inside|interior).mean()<.86:return None
    if not interior[h//3:2*h//3,w//3:2*w//3].mean()>.54:return None
    content=grid_rgb[t:b,l:r][interior].astype(np.float32).mean(axis=1)
    if np.percentile(content,90)-np.percentile(content,10)<45:return None
    result=np.zeros_like(binary);result[t:b,l:r]=inside|interior
    if contact_shadow(Image.fromarray(grid_rgb),Image.fromarray(result).convert('L')) is None:return None
    # Fill tiny seams left by the low-resolution connectivity test without
    # changing the outline of the original selection.
    hull=np.asarray(closed)!=127
    core=np.asarray(Image.fromarray(hull.astype(np.uint8)).filter(ImageFilter.MinFilter(5)))>0
    result[t:b,l:r]|=core
    return result

def contact_shadow(grid,mask):
    """Estimate a soft opacity field on the support surface below a resting object.

    Work in silhouette-relative coordinates. A cast shadow recovers towards the
    local surface colour over many adjacent scanlines. Never transfer the source
    texture or expand a repair over a high-contrast neighbouring object.
    """
    left,top,right,bottom=mask.getbbox()
    width,height=right-left,bottom-top
    if width<26 or height<12 or width<height*.42:return None
    shape=np.asarray(mask.crop((left,top,right,bottom)))>0
    if shape.mean()<.29:return None
    edge=bottom-1-shape[::-1].argmax(axis=0)
    support=shape.any(axis=0)&(edge>=bottom-height*.53)
    depth=min(100,max(12,round(min(width*.275,height*.75))))
    u=np.arange(width);v=np.arange(1,depth+1)[:,None]
    yy=edge+v
    support &= yy[-1]<grid.height
    if support.sum()<width*.39:return None
    rgb=np.asarray(grid.filter(ImageFilter.GaussianBlur(1.05)),np.float32)[np.minimum(yy,grid.height-1),left+u]
    light=rgb @ np.array([.25,.60,.15],np.float32)
    start=max(2,depth//29);near=light[start:start+max(2,depth//12)].mean(axis=0)
    # Reject a discrete boundary, texture or colour change masquerading as shade.
    delta=np.diff(light[start:],axis=0)
    far=np.percentile(light[depth//3:],85,axis=0)
    gain=far-near
    knee=light[depth//4:depth//2].mean(axis=0)-near
    chroma=rgb-light[:,:,None]
    hue=np.linalg.norm(chroma[start:start+3].mean(axis=0)-chroma[-depth//4:].mean(axis=0),axis=1)
    # A global lighting ramp continues rising. A contact shadow levels out.
    tail=light[-max(2,depth//7):].mean(axis=0)-light[depth*2//3:depth*3//4+1].mean(axis=0)
    valid=support & (tail<gain*.22+1) & (gain>12) & (gain>far*.082) & (knee>gain*.115) & (hue<42) & (near>18)
    valid &= (np.abs(delta).max(axis=0)<gain*.31+4) & (np.abs(delta).sum(axis=0)<2.3*gain+9)
    if valid.sum()<max(12,width*.34) or valid[width//4:3*width//4].mean()<.38:return None
    # Smooth the measured falloff across columns to remove surface grain. Bridge
    # only short gaps in the evidence, with a soft taper at the footprint ends.
    radius=max(2,width//15)
    def smooth(data):
        values=np.pad(data,((0,0),(radius+1,radius)),mode='constant').cumsum(axis=1)
        return (values[:,2*radius+1:]-values[:,:-2*radius-1])/(2*radius+1)
    density=smooth(valid[None,:].astype(float))
    opacity=np.clip((far-light-3)/np.maximum(far,20),0,.76)
    opacity[:start]=opacity[start]
    opacity=np.minimum.accumulate(opacity,axis=0)
    weight=np.clip((density-.12)/.58,0,1)*np.clip(np.minimum(u,width-1-u)/radius,0,1)
    profile=smooth(opacity*valid)/np.maximum(.01,density)*weight
    # Bridge internal gaps from occlusion while leaving exterior columns alone.
    anchors=np.flatnonzero(density[0]>.62)
    if anchors.size>1:
        a,b=anchors[0],anchors[-1]
        blend=np.clip((.62-density[0,a:b])/.46,0,1)
        for row in profile:
            row[a:b]+=blend*(np.interp(u[a:b],anchors,row[anchors])-row[a:b])
    profile*=np.clip((depth-v)/(.23*depth),0,1)*support
    if profile[0].mean()<.055:return None
    # A wide occluder's contact patch shrinks and softens with distance.
    extent=np.clip(np.minimum(u,width-1-u)/(width*.19),0,1)
    profile*=np.clip((extent[None,:]-.55*v/depth)*1.8,0,1)
    profile*=np.exp(-.62*v/depth)
    # Extend slightly under the object so subpixel transforms never open a seam.
    field=np.zeros((grid.height,grid.width),np.uint8)
    values=np.rint(230*profile).astype(np.uint8)
    field[np.minimum(yy,grid.height-1),left+u]=values
    for offset in range(min(14,depth//6+3)):field[np.maximum(edge-offset,0),left+u]=values[0]
    soft=Image.fromarray(field)
    close=soft.filter(ImageFilter.GaussianBlur(1.2))
    distant=soft.filter(ImageFilter.GaussianBlur(max(2,depth*.105)))
    # Carry a little of the source light's tint, without repainting the new surface.
    tint=np.median(chroma[start:start+3,valid,:],axis=(0,1))
    ink=tuple(int(c) for c in np.clip(18+1.25*tint,0,56))
    return Image.blend(close,distant,.78),ink


def restore_grain(patch,original,cut):
    # Estimate noise from low-contrast, unmasked surface samples.
    # No shapes/edges are copied. Keep flat studio sweeps and small images clean.
    w,h=cut.size
    if min(w,h)<320:return patch
    # Estimate from a bounded region even on multi-megapixel documents.
    roi=(0,0,min(w,1536),min(h,1536))
    gray=original.crop(roi).convert('L');low=gray.filter(ImageFilter.GaussianBlur(1.3))
    sx,sy=gray.width//16,gray.height//16
    score=np.asarray(low.resize((sx,sy)),np.float32)
    band=np.asarray(gray,dtype=np.float32)-np.asarray(low)
    tiles=band[:sy*16,:sx*16].reshape(sy,16,sx,16).transpose(0,2,1,3)
    sigma=tiles.std(axis=(2,3))
    clean=(np.asarray(cut.crop(roi).resize((sx,sy),Image.Resampling.BOX))==0) & (score>55) & (sigma<11)
    if clean.sum()<24:return patch
    strength=np.clip(np.percentile(sigma[clean],65),0,5)
    if strength<.9:return patch
    # Transparent pixels need neither grain nor model output.
    result=np.asarray(patch).copy();rng=np.random.default_rng(71)
    l,t,r,b=cut.getbbox()
    for y in range(t,b,128):
        row=result[y:min(b,y+128),l:r];grain=rng.normal(0,strength,(len(row),r-l,1)).astype(np.float32)
        row[:]=np.clip(row+grain+.5,0,255).astype(np.uint8)
    return Image.fromarray(result)


def png_line(image):
    buf=io.BytesIO();image.save(buf,format='PNG',compress_level=2)
    return base64.b64encode(buf.getvalue()).decode('ascii')



# Optional second process: slow semantic classification and inpainting never
# block the SAM pointer loop. The only inputs are this snapshot and packed masks.
def assistant():
    folder=root/'objects-v1'
    def session(file):
        return ort.InferenceSession(str(folder/file),options,providers=['CPUExecutionProvider'])
    photo=None
    vision=repair=None
    @lru_cache(maxsize=32)
    def classify(raw):
        nonlocal vision,labels,vectors
        mask=unpack(raw)
        a,b,c,d=mask.getbbox(); side=max(c-a,d-b)
        if side<12 or mask.histogram()[255]<90: return '-'
        if vision is None:
            with np.load(folder/'names.npz',allow_pickle=False) as data:
                labels,vectors=data['labels'],data['vectors']
            vision=session('vision_model_quantized.onnx')
        batch=[]
        for pad,mix in ((.10,0),(.06,.75),(.20,.6)):
            span=round(side*(1+2*pad));x=(a+c-span)//2;y=(b+d-span)//2
            box=x,y,x+span,y+span
            rgb=np.asarray(grid.crop(box).resize((224,224)),dtype=np.float32)
            alpha=np.asarray(mask.crop(box).resize((224,224)))[:,:,None]/255
            rgb=rgb+(125-rgb)*(mix*(1-alpha))
            batch.append(((rgb/255-[.48145466,.4578275,.40821073])/[.26862954,.26130258,.27577711]).transpose(2,0,1))
        out=vision.run(None,{'pixel_values':np.array(batch,np.float32)})[0]
        scores=((out/np.linalg.norm(out,axis=1,keepdims=True))@vectors.T).mean(axis=0)
        best=scores.argmax();name=labels[best]
        gap=scores[best]-max(scores[labels!=name])
        # Two separate text prompts winning together are also evidence for text.
        agree=np.all(labels[np.argsort(-scores)[:2]]==name)
        if scores[best]<.265 or (not agree and (gap<.004 or (scores[best]<.29 and gap<.006))):return '-'
        return base64.b64encode(name.encode('utf8')).decode('ascii')
    def unpack(raw):
        w,h=grid.size
        bits=np.unpackbits(np.frombuffer(base64.b64decode(raw),np.uint8),bitorder='little')[:w*h]
        return Image.fromarray(bits.reshape(h,w)*255)
    def fill(raw,move):
        nonlocal repair
        fields=raw.split(' ',2)
        core_mask=mask=unpack(fields[0])
        x0,y0,x1,y1=mask.getbbox()
        # Hide bright edge fringes from the model. Composite just the inner
        # repair on top of the snapshot, retaining the undisturbed outside.
        rim=min(8,max(2,round(min(x1-x0,y1-y0)*.065)))
        # The previous subject can hide the old shadow. When the selection is
        # independent, estimate from the unobstructed base and preserve existing
        # edits in the final patch. A reselected subject uses the current image.
        base=photo;sampling=grid;locked=None
        if len(fields)==3:
            prior=unpack(fields[1]);occupied=np.asarray(prior)>0
            if not np.any(occupied & (np.asarray(mask)>0)):
                with Image.open(io.BytesIO(base64.b64decode(fields[2]))) as original:
                    if original.size==photo.size:
                        locked=prior.filter(ImageFilter.MaxFilter(5))
                        base=Image.composite(original.convert('RGB'),photo,locked.resize(photo.size,Image.Resampling.BILINEAR))
                        sampling=original.convert('RGB').resize(grid.size,Image.Resampling.BILINEAR)
        shadow=contact_shadow(sampling,mask)
        if shadow is None:base=photo;locked=None
        else:shadow,ink=shadow
        if shadow is not None:
            expanded=np.maximum(np.asarray(mask),np.uint8(np.asarray(shadow)>6)*255)
            mask=Image.fromarray(expanded)
        m=mask.filter(ImageFilter.MaxFilter(2*rim+1)).resize(photo.size,Image.Resampling.NEAREST)
        a,b,c,d=m.getbbox();w,h=photo.size
        span=min(max(w,h),max(64,round(max(c-a,d-b)*2.1)))
        x=max(0,min(w-span,(a+c-span)//2));y=max(0,min(h-span,(b+d-span)//2))
        box=x,y,min(w,x+span),min(h,y+span)
        rgb=base.crop(box).resize((512,512),Image.Resampling.LANCZOS)
        cut=m.crop(box); alpha=cut.resize((512,512),Image.Resampling.BILINEAR).filter(ImageFilter.MaxFilter(7 if shadow is not None else 11))
        if repair is None:repair=session('lama.onnx')
        result=repair.run(None,{'image':np.asarray(rgb,np.float32).transpose(2,0,1)[None]/255,
            'mask':(np.asarray(alpha)>12).astype(np.float32)[None,None]})[0][0]
        patch=Image.fromarray(np.clip(result.transpose(1,2,0),0,255).astype(np.uint8)).resize(cut.size,Image.Resampling.BICUBIC)
        # Keep the object fully covered. Feather the outer rim only to avoid
        # printing the model's crop boundary into the original texture.
        feather=max(.65,min(12,rim*max(w,h)/1024*.31))
        cut=cut.filter(ImageFilter.GaussianBlur(feather))
        if shadow is not None:
            # Keep neighbouring foreground edges out of the shadow-only repair.
            original=base.crop(box)
            # Expand the core independently: the subject rim must stay opaque
            # even if its edge colour is highly saturated.
            core=core_mask.filter(ImageFilter.MaxFilter(2*rim+1)).resize(photo.size,Image.Resampling.NEAREST).crop(box)
            keep=original.resize((512,512),Image.Resampling.BILINEAR)
            pixels=np.asarray(keep,dtype=np.float32)
            colour=pixels.max(2)-pixels.min(2)
            keep=Image.fromarray(np.uint8(np.clip((colour-76)*9,0,255))).resize(cut.size)
            cut=Image.fromarray(np.maximum(np.asarray(core.filter(ImageFilter.GaussianBlur(feather))),np.minimum(np.asarray(cut),255-np.asarray(keep))))
            if locked is not None:
                # The opacity must be exactly 255 over prior subject pixels.
                # Feather outward only. A symmetric blur lightens existing edits.
                outward=locked.filter(ImageFilter.MaxFilter(3)).filter(ImageFilter.GaussianBlur(1.5))
                protected=Image.fromarray(np.maximum(np.asarray(locked),np.asarray(outward)))
                protected=protected.resize(photo.size,Image.Resampling.BILINEAR).crop(box)
                cut=Image.fromarray(np.minimum(np.asarray(cut),255-np.asarray(protected)))
            patch=restore_grain(patch,original,cut)
        patch.putalpha(cut);out=Image.new('RGBA',photo.size)
        out.paste(patch,(x,y),cut.point(lambda a:255 if a else 0))
        answer=png_line(out)
        if move and shadow is not None:
            opacity=shadow.resize(photo.size,Image.Resampling.BILINEAR)
            bounds=opacity.getbbox()
            if bounds:
                crop=opacity.crop(bounds)
                layer=Image.new('RGBA',crop.size,ink+(0,));layer.putalpha(crop)
                answer+=f' {bounds[0]} {bounds[1]} '+png_line(layer)
        return answer
    labels=vectors=None
    for line in sys.stdin:
        try:
            cmd,data=line.strip().split(' ',1)
            if cmd=='I':
                with Image.open(io.BytesIO(base64.b64decode(data))) as im:photo=im.convert('RGB')
                s=1024/max(photo.size);grid=photo.resize(tuple(max(1,round(v*s)) for v in photo.size),Image.Resampling.BILINEAR)
                classify.cache_clear(); print('ready',flush=True)
            elif cmd=='N':print(classify(data),flush=True)
            elif cmd in ('R','M'):print(fill(data,cmd=='M'),flush=True)
            else:print('error',flush=True)
        except Exception:print('error',flush=True)
        line=data=None


if __name__ == '__main__':
    if '--assist' in sys.argv:
        assistant();sys.exit()
    encoder=load('vision_encoder')
    decoder=load('prompt_encoder_mask_decoder')
    for line in sys.stdin:
        if line.startswith('I '):
            with Image.open(io.BytesIO(base64.b64decode(line[2:]))) as image:
                encode(image)
            print('ready',*full[:2],flush=True)
            del line
            continue
        x,y,rank,*box=map(float,line.split())
        print(selection(x,y,int(rank),box or None),flush=True)
