"""Verify real PS exports, not only a helper exit code. No Photoshop calls."""
from pathlib import Path
import hashlib
import json
import sys
import numpy as np
from PIL import Image

folder=Path(sys.argv[1]).resolve()
report={'checks':[],'files':{}}
def load(name):
    path=folder/name
    image=Image.open(path)
    report['files'][name]={'sha256':hashlib.sha256(path.read_bytes()).hexdigest(),'iccBytes':len(image.info.get('icc_profile',b''))}
    return np.asarray(image.convert('RGBA')).astype(np.int16)
def check(value,message):
    report['checks'].append({'passed':bool(value),'message':message})
    print(('PASS' if value else 'FAIL')+': '+message)
def bounds(mask):
    yy,xx=np.where(mask)
    return [int(xx.min()),int(yy.min()),int(xx.max()+1),int(yy.max()+1)] if len(xx) else None

production=json.loads((folder/'production-report.json').read_text('utf8'))
before=load('before.png');noop=load('noop-composite.png');changed=load('changed-composite.png')
patch=load('changed-patch.png');nooppatch=load('noop-patch.png');captured=load('captured.png')
check(before.shape==noop.shape==changed.shape==(384,512,4),'exports retain 512 by 384 document grid')
selected=np.zeros(before.shape[:2],dtype=bool);selected[107:244,143:292]=True
selection=production.get('selection','rectangle')
if selection=='stepped-hole':
    selected[154:244,254:292]=False
    selected[136:168,174:207]=False
elif selection!='rectangle':
    raise ValueError('Unknown authored selection')
report['selection']=selection
delta=np.abs(noop-before)
profile=production.get('profile','srgb')
report['profile']=profile;report['effectiveProfile']=production.get('effectiveProfile')
report['noop']={'maxDelta':int(delta.max()),'meanSignedRGB':(noop-before)[:,:,:3][selected].mean(axis=0).tolist(),'changedPixels':int(np.any(delta,axis=2).sum()),'changedProtected':int(np.any(delta,axis=2)[~selected].sum())}
check(not np.any(delta[~selected]),'no-op leaves every protected RGBA pixel unchanged')
check(int(delta.max()) <= (0 if profile=='srgb' else 2),'no-op color is exact in sRGB or within 2 code values after profile roundtrip')
mask=np.any(before!=changed,axis=2)
report['changed']={'changedPixels':int(mask.sum()),'bounds':bounds(mask),'protectedChanges':int(mask[~selected].sum())}
check(not np.any(mask[~selected]),f'changed result leaves all {int((~selected).sum())} protected pixels unchanged')
check(np.array_equal(mask,selected),'edit exactly covers authored selection and no other pixels')
meta=json.loads((folder/'capture-meta.json').read_text('utf8'))
left,top,right,bottom=map(int,meta['bounds'])
local=selected[top:bottom,left:right]
check(np.array_equal(patch[:,:,3],local.astype(np.int16)*255),'patch alpha has only exact hard selection, without soft seams')
visible=nooppatch[:,:,3]>0
check(np.array_equal(nooppatch[:,:,:3][visible],captured[:,:,:3][visible]),'Canvas no-op preserves captured visible RGB')
check(report['files']['changed-patch.png']['iccBytes']>0 and report['files']['noop-patch.png']['iccBytes']>0,'final patches carry production sRGB ICC')
expected=load('expected-patch.png')
actual=changed[top:bottom,left:right]
reference_delta=np.abs(actual[local]-expected[local])
report['expectedConversion']={'maxDelta':int(reference_delta.max()),'meanSignedRGB':(actual[local]-expected[local])[:,:3].mean(axis=0).tolist()}
check(int(reference_delta.max())<=1,'placed color agrees with independent PS target-profile conversion within one code value')
check(production.get('workingUnchanged') is True,'helper verifies B document, layer and history restoration')
check(production.get('targetAfter',{}).get('transform')==[79,43,356,43,356,308,79,308],'complete smart-object transform matches captured context at 300 DPI')
check(production.get('firstLayerId',production.get('layerId'))==production.get('layerId'),'two variants share one outer smart-object layer')
if selection=='stepped-hole':
    check(not np.any(mask[136:168,174:207]),'all 1056 internal-hole pixels remain protected')
    check(not np.any(mask[154:244,254:292]),'all 3420 concave-corner pixels remain protected')
report['passed']=all(c['passed'] for c in report['checks'])
(folder/'pixel-report.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),'utf8')
if not report['passed']: raise SystemExit(1)
