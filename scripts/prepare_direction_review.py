"""Prepare the standalone direction review; never touches the installed plugin."""
from pathlib import Path
import json
import shutil
from PIL import Image

ROOT=Path(__file__).resolve().parents[1]
APP=ROOT/'build/direction-r1/app'
WEB=APP/'web'
ASSETS=WEB/'assets'
ASSETS.mkdir(parents=True,exist_ok=True)
for p in (ROOT/'design/direction-r1').iterdir():
    if p.is_file():shutil.copy2(p,WEB/p.name)
shutil.copy2(ROOT/'web/window-drag.js',WEB/'window-drag.js')
motion=APP/'test-results/ios-preview/motion/interaction.webp'
if motion.exists():shutil.copy2(motion,ASSETS/'interaction.webp')
for name in ['PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll']:
    shutil.copy2(ROOT/'build/ios27-review/app'/name,APP/name)
data=ROOT/'test-results/ios27-refinement-r1/backend'
des=json.loads((data/'real-des-catalog.json').read_text('utf-8'))['models']
flow=json.loads((data/'real-flowith-catalog.json').read_text('utf-8'))['models']
audit=ROOT/'test-results/direction-r1'
live=json.loads((audit/'free-audit-des-current-directory.json').read_text('utf-8'))
direct=json.loads((audit/'direct-api-directory-current.json').read_text('utf-8'))
des=[m for m in des if m['channel']=='libtv']
for m in direct['apiModels']:
    if m.get('kind')!='image' or m.get('payloadAdapter') not in ('banana','gpt-image'):continue
    des.append({'id':m['upstreamModelId'],'title':m['label'],'channel':'api','supported':True,'payloadAdapter':m['payloadAdapter'],'upstreamModel':m['upstreamModelId'],'capabilities':{'supportedImageSizes':['2K','4K'],'supportedAspectRatios':[],'maxReferenceImages':None}})
for m in live['localModels']:
    if m['channel']=='dreamina':
        des.append({'id':m['id'],'title':m['label'],'channel':'dreamina','supported':True,'capabilities':{'supportedImageSizes':m['sizes'],'supportedAspectRatios':m['ratios'],'maxReferenceImages':m.get('maxReferences'),'generationBatchSize':m.get('generationBatchSize')}})
models=[]
for m in des:
    if m['channel'] not in ('api','dreamina','libtv'):continue
    clean={k:m[k] for k in ['id','title','channel','supported','capabilities']}
    clean['route']='api-direct' if m['channel']=='api' else 'designflow-local'
    upstream=m.get('upstreamModel',m['id'])
    if m['channel']=='dreamina' or upstream.startswith('seedream-'):
        clean['brand']='jimeng'
    elif m.get('payloadAdapter')=='banana':
        clean['brand']='gemini'
    elif upstream.startswith('gpt-image'):
        clean['brand']='openai'
    else:
        clean['brand']='custom'
    models.append(clean)
for m in flow:
    latest=next((x for x in live['localModels'] if x['channel']=='flowith' and x['upstreamModel']==m['id']),None)
    cap={k:m.get(k) for k in ['supportedAspectRatios','supportedImageSizes','sizesByAspect','maxReferenceImages','supportsImageInput']}
    if latest:cap.update(supportedImageSizes=latest['sizes'],supportedAspectRatios=latest['ratios'],maxReferenceImages=latest.get('maxReferences',cap.get('maxReferenceImages')))
    models.append({'id':m['id'],'title':m['title'],'channel':'flowith','supported':True,'brand':'gemini' if m['id'].startswith('gemini') else 'openai' if m['id'].startswith('gpt-image') else 'jimeng' if m['id'].startswith('dola-seedream') else 'custom','capabilities':cap})
checks=json.loads((audit/'free-audit-flowith.json').read_text('utf-8'))['rows']
checks+=json.loads((audit/'free-audit-flowith-gpt-recheck.json').read_text('utf-8'))['rows']
diagnosis={r['model']:r['status'] for r in json.loads((audit/'free-audit-flowith-diagnosis.json').read_text('utf-8'))['rows']}
approved={r['model'] for r in checks if r['status']=='approved' and diagnosis.get(r['model'])=='approved'}
params=json.loads((audit/'free-audit-flowith-parameters.json').read_text('utf-8'))['rows']
for m in models:
    if m['channel']=='flowith' and m['id'] in approved:
        sizes=sorted({r['size'] for r in params if r['model']==m['id'] and r['parameterAccepted']})
        m['freeMode']={'state':'supported','mode':'unlimited','route':'flowith-independent-unlimited','operations':['text-to-image','image-to-image','edit','outpaint'],'sizes':sizes,'maxReferences':m['capabilities'].get('maxReferenceImages'),'evidence':'2026-12-01: installed independent account broker approved count 1/3; official CLI dry-run accepted sizes with 0/2 refs. No new image submitted. Per-request live gate remains required.','note':'当前账号无限预检通过；本预览模拟实时预检，非新实图验证。'}
    elif m['channel']=='flowith' and diagnosis.get(m['id'])=='UNLIMITED_NOT_ELIGIBLE':
        m['freeMode']={'state':'unsupported','reason':'当前账号无此模型的无限权益；标准计费路径未授权，不会自动转积分。'}
    elif m['channel']=='api':
        m['freeMode']={'state':'unknown','reason':'云端 API 独立计费，尚未确认免费权益。'}
    else:
        m['freeMode']={'state':'unknown','reason':'即梦仅免费开关只是拒绝非零报价，尚未取得当前模型/参数的 0 积分报价。' if m['channel']=='dreamina' else '免费能力暂未确认；不自动转积分。'}
(WEB/'catalogue.js').write_text('const reviewCatalogue='+json.dumps(models,ensure_ascii=False)+';','utf-8')
source=Path('D:/PS生成插件缓存文件/.ai-fill-previews/1c2125b250054eba82b5f89f5d4b6449-base.png')
im=Image.open(source).convert('RGBA')
# Existing real fixture, not an AI-created replacement or current PS capture.
im.crop((111,111,911,911)).save(ASSETS/'scene.png')
im.crop((270,380,640,670)).save(ASSETS/'ref1.png')
im.crop((370,130,820,490)).save(ASSETS/'ref2.png')
temp=Path.home()/Path('AppData/Local/Temp')
refs=temp/'codex-ios-recheck-20261201'
for name,target in [('apple-toolbar-grouping.png','reference-apple.png'),('apple-siri-actual.png','reference-ios.png'),('apple-menu-groups.png','reference-menu.png')]:
    shutil.copy2(refs/name,ASSETS/target)
shutil.copy2(temp/'codex-plugin-ui-reference-20261201/radix-select-grouped.png',ASSETS/'reference-radix.png')
shutil.copytree(ROOT/'build/ios27-review/app/web/vendor/model-logos',ASSETS/'model-logos',dirs_exist_ok=True)
old=ROOT/'build/ios27-review/app/test-results/ios-preview'
for name,target in [('taskbar-dark.png','before-taskbar.png'),('real-model-grouped.png','before-menu.png'),('settings-connections.png','before-settings.png'),('chat-light.png','before-chat.png')]:
    shutil.copy2(old/name,ASSETS/target)
print(WEB/'index.html')
