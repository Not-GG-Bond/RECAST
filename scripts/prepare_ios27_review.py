"""Build an isolated, interactive UI review. Does not modify installed resources."""
from pathlib import Path
import shutil
import json

ROOT=Path(__file__).resolve().parents[1]
APP=ROOT/'build/ios27-review/app'
APP.mkdir(parents=True,exist_ok=True)
for name in ['PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll']:
    shutil.copy2(ROOT/'dist/AI-Fill'/name,APP/name)
shutil.copytree(ROOT/'dist/AI-Fill/web',APP/'web',dirs_exist_ok=True)
for name in ['index.html','app.js','window-drag.js','taskbar-resting.css','flowith-channel.js','designflow-channel.js']:
    shutil.copy2(ROOT/'web'/name,APP/'web'/name)
for name in ['interface.css','interface.js','sandbox.js','channel-picker.js','channel-picker.css']:
    shutil.copy2(ROOT/'design/ios27'/name,APP/'web'/('review-'+name))
# A review uses the already-read, sanitized catalogue snapshot, never a new
# service call. Real WebView hosts skip sandbox.js before this data is used.
backend=ROOT/'test-results/ios27-refinement-r1/backend'
if (backend/'real-des-catalog.json').exists() and (backend/'real-flowith-catalog.json').exists():
    des=json.loads((backend/'real-des-catalog.json').read_text('utf-8'))
    flow=json.loads((backend/'real-flowith-catalog.json').read_text('utf-8'))
    snapshot=json.dumps({'des':des['models'],'flowith':flow['models']},ensure_ascii=False)
    sandbox=APP/'web/review-sandbox.js'
    script=sandbox.read_text('utf-8')
    injection='  const catalogueSnapshot='+snapshot+';\n  desModels.splice(0,desModels.length,...catalogueSnapshot.des);capabilities.splice(0,capabilities.length,...catalogueSnapshot.flowith);settings.designflowModel=desModels[0].id;settings.flowithModel=capabilities[0].id;settings.desApiMigration="v1";\n'
    script=script.replace('  const now=',injection+'  const now=')
    sandbox.write_text(script,'utf-8')
for name in ['index.html','chat.html']:
    p=APP/'web'/name
    text=p.read_text('utf-8-sig')
    text=text.replace('<head>','<head><script src="review-sandbox.js"></script>',1)
    text=text.replace('</head>','<link rel="stylesheet" href="review-interface.css"><link rel="stylesheet" href="review-channel-picker.css"></head>')
    text=text.replace('</body>','<script src="review-interface.js"></script><script src="review-channel-picker.js"></script></body>')
    # Complex cross-window glass is deliberately not part of this UI iteration.
    text=text.replace('<script src="canvas-glass.js"></script>','')
    p.write_text(text,encoding='utf-8')
shutil.copy2(ROOT/'design/ios27/review.html',APP/'web/review.html')
shutil.copy2(ROOT/'design/ios27/review.css',APP/'web/review.css')
shutil.copy2(ROOT/'design/ios27/review.js',APP/'web/review.js')
shutil.copytree(ROOT/'uxp',APP/'uxp',dirs_exist_ok=True)
shutil.copytree(ROOT/'uxp',APP/'web/properties',dirs_exist_ok=True)
properties=(ROOT/'uxp/index.html').read_text('utf-8').replace('<script src="panel.js"></script>','<script src="properties-review.js"></script>')
(APP/'web/properties/index.html').write_text(properties,'utf-8')
shutil.copy2(ROOT/'design/ios27/properties-review.js',APP/'web/properties/properties-review.js')
surfaces={
  'baseline':'0.3.107; existing node order, entry points and keyboard semantics retained',
  'candidate':'ios27-refinement-r1; review only, not installed',
  'web':{
    'taskbar':['expanded','compact','direct','intelligent','busy','cancelled','error','reference strip','reference mentions','model/size/count menus','skill picker','draft clear','input focus'],
    'settings':['model and connections','legacy API migration/read-only blocked state','Flowith connection/jobs','DES connection/capabilities/jobs','save and startup','updates/progress/rollback','advanced parameters','validation and connection errors'],
    'chat':['navigation/search','new/empty','conversation/context menu','rename/confirm/undo','markdown/messages','attachments/mentions','skills/search/manage','model and reasoning popup','connection/errors','busy/stop','canvas entry'],
  },
  'owned_additional':{
    'UXP properties':'Production CSS plus browser layout fixture: full contain preview, stable 2x2 slots; actual Photoshop UXP rendering not yet verified',
    'native image preview':'Candidate WinForms viewer on unswitched private desktop; themes, toolbar sizing, fit/100% and narrow layout; not Photoshop foreground',
    'DES split container':'Actual candidate native split and header tested on unswitched private desktop; chat Form Load never invoked, no Codex request; third-party content not restyled',
  },
  'pending_actual_host':['Photoshop native focus/property input','foreground expand/collapse and menu dismissal','real window drag/resize performance','PS/DES coexisting frame times','generation-to-placement transition'],
  'system_boundary':'Native file/folder pickers and OS window chrome remain system-rendered',
  'third_party_boundary':'DES official page content belongs to DES; only plugin-owned entry and host container will be refined',
  'validation':'Isolated WebView2 and owned WinForms fixtures on unswitched private desktop only. Real model catalogue read-only; selection/migration in-memory. No Photoshop foreground, clipboard, generation or live chat requests.',
}
(APP.parent/'surfaces.json').write_text(json.dumps(surfaces,ensure_ascii=False,indent=2),encoding='utf-8')
print(APP/'web/review.html')
