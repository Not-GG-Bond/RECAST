"""Read-only pixel/evidence audit for the single already-submitted formal move."""
from pathlib import Path
import hashlib,json
import numpy as np
from PIL import Image,ImageDraw

OUT=Path('D:/AI-Fill-build-cache/formal-move-0181')
SESSION=Path.home()/Path('AppData/Local/PSAIFill/move-repair/c3cbd5154cd14191b849b69f2c8c2b4b')
PROFILE=SESSION.parents[1]
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def rgba(p):return np.array(Image.open(p).convert('RGBA'))
def file(p):return {'path':str(p),'sha256':sha(p),'bytes':p.stat().st_size}
session=json.loads((SESSION/'session.json').read_text('utf8'))
results=[r for r in json.loads((PROFILE/'results.json').read_text('utf-8-sig')) if r.get('Meta',{}).get('moveRepairId')==session['id']]
assert len(results)==2 and {r['Meta']['variant'] for r in results}=={1,2}
results.sort(key=lambda r:r['Meta']['variant'])
before=rgba(SESSION/'before.png');after=rgba(SESSION/'after.png')
coverage=rgba(SESSION/'mask.png')[:,:,0]
protect=coverage==0
panels=[('Before move',Image.fromarray(before)),('After move / submitted base',Image.fromarray(after))]
records=[]
for r in results:
    path=Path(r['OutputDirectory'])/r['File'];patch=rgba(path)
    assert patch.shape==after.shape
    composite=Image.alpha_composite(Image.fromarray(after),Image.fromarray(patch))
    comp=np.array(composite);changed=np.any(comp!=after,axis=2)
    flat=np.any(comp[:,:,:3]!=after[:,:,:3],axis=2)
    target=OUT/('composite-'+str(r['Meta']['variant'])+'.png');composite.save(target)
    records.append({'id':r['Id'],'variant':r['Meta']['variant'],'pending':r['Pending'],'selected':r['Selected'],
        'layerId':r['Meta'].get('layerId'),'container':r['Meta'].get('containerFile'),'comp':r['Meta'].get('containerCompName'),
        'patch':file(path),'composite':file(target),'original':file(path.with_name(r['Meta']['originalFile'])),
        'protectedPixels':int(protect.sum()),'protectedRgbaChanged':int(np.count_nonzero(protect&changed)),
        'outsidePatchAlphaNonzero':int(np.count_nonzero(protect&(patch[:,:,3]>0))),
        'originalHolePixels':int(np.count_nonzero(after[:,:,3]==0)),
        'originalHolePixelsStillTransparent':int(np.count_nonzero((after[:,:,3]==0)&(comp[:,:,3]<255))),
        'rgbChangedWithinEditable':int(np.count_nonzero((coverage>0)&flat)),
        'meta':r['Meta']})
    panels.append(('Result '+str(r['Meta']['variant']),composite))
sheet=Image.new('RGB',(1600,1260),(35,35,35));d=ImageDraw.Draw(sheet)
for i,(name,img) in enumerate(panels):
    x=(i%2)*800;y=(i//2)*630;sheet.paste(img.convert('RGB'),(x,y+30));d.text((x+12,y+8),name,fill='white')
sheet.save(OUT/'before-after-results.jpg',quality=94)
(OUT/'formal-results.json').write_text(json.dumps(results,ensure_ascii=False,indent=2),'utf8')
report={'version':'0.3.181','session':session,'click':json.loads((OUT/'click.json').read_text('utf8')),
    'sourceFiles':{n:file(SESSION/n) for n in ['before.png','after.png','mask.png','work.json','session.json']},
    'maskPixels':int(coverage.size),'editable':int(np.count_nonzero(coverage)),'protected':int(protect.sum()),
    'results':records,'video':file(OUT/'move-resumed-1.mp4'),
    'limits':['One same-layer translation with a real source hole; no hand/food interaction.',
              'Pixel audit uses saved patch composited over the real submitted after image, not a fresh PS export.',
              'No B continuous input during placement; no automatic color-match acceptance.']}
(OUT/'evidence.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),'utf8')
print(json.dumps({k:v for k,v in report.items() if k not in ['session','sourceFiles','results']},ensure_ascii=False,indent=2))
for r in records:print(json.dumps({k:v for k,v in r.items() if k not in ['meta','patch','original','composite']},ensure_ascii=False))
