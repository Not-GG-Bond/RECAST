"""Record production route correspondence without changing independent acceptance."""
from pathlib import Path
import hashlib, json, sys, zipfile
ROOT=Path(__file__).resolve().parents[1]
record_path=Path(sys.argv[1]) if len(sys.argv)>1 else ROOT/'test-results/release-0.3.119/current.json'
record=json.loads(record_path.read_text('utf-8'))
APP=Path(record['app'])
evidence118=json.loads((ROOT/'test-results/release-0.3.118/current.json').read_text('utf-8'))
APP118=Path(evidence118['app'])
prior=json.loads((ROOT/'test-results/acceptance-20261201-163926/route-coverage.json').read_text('utf-8'))
changes={
 'taskbar-mode':('index.html → #generation-mode-toggle → #generation-mode-menu','mode-light-170.png','isolated-passed','Opens a menu without changing mode; source #promptMode receives selection. Title/aria-label says 打开生图方式.'),
 'taskbar-generation-method':('模式菜单 → #generation-method-menu → shared #liquid-select-menu → original #mode','mode-light-216.png','isolated-passed','Nested selector uses the original mode event; layered Escape returns focus.'),
 'taskbar-references':('index.html → #reference-add → #reference-manager; original #reference-list temporarily moved','reference-manager-light.png','isolated-passed','Original list/data handlers retained; add cancellation, reorder/number mapping, remove and mention verified.'),
 'chat-attachments':('chat.html → #attach → #reference-manager; original #attachments temporarily moved','chat-attachments.png','isolated-passed','Shares manager and original attachment model; close restores node, draft and images.'),
 'properties-empty':('AI-Fill-Properties.ccx/index.html → #empty, production panel.js render(matched:false)','properties-empty-light.png','isolated-passed','Exact CCX extracted; controller, require and fetch isolated. No Photoshop UXP runtime validation.'),
 'properties-single':('AI-Fill-Properties.ccx/index.html → #properties / #selected-image / #variant-1','properties-single-light.png','isolated-passed','Exact CCX production renderer, single visible candidate and contain preview verified.'),
 'properties-preview':('AI-Fill-Properties.ccx → #preview-open → #full-preview /v1/preview','properties-full-light.png','isolated-passed','Exact panel.js request path with mock response; four candidates 2×2 also captured. No real PS switching.'),
 'settings-detail-api':('设置 → #settings-provider-cloud → cloud direct settings; former DES API route replaced',None,'mapped-alternative','User requested cloud direct models. Current cloud fields and original API submit remain; no duplicate DES API route.'),
 'settings-jobs-api':('No separate cloud asynchronous job recovery route',None,'not-applicable','Old DES API recovery route does not apply to direct cloud requests. Existing returned-result retry remains; no fake remote recovery entry.'),
 'settings-flowith-model':('任务栏 → #channel-model-trigger → Flowith group; no duplicate settings model chooser',None,'mapped-alternative','Shared real catalogue selection updates Flowith settings; supported size/aspect fields remain in detail.'),
 'settings-flowith-login':('设置 → #settings-provider-flowith → #flowith-login → flowith-login host command',None,'source-mapped-external-unverified','Real account action intentionally not invoked: no new login/authorization permitted.'),
 'settings-des-path':('即梦/LibTV详情 → #des-cli → .path-dialog; 浏览 → designflow-cli-path; 采用 → designflow-settings','des-path-dreamina-light.png','isolated-passed','Uses the shared path dialog with the current saved path. Opening/cancelling does not invoke the OS picker or save settings. Real browse remains Windows native.'),
 'des-shell':('chat.html → #designflow-toggle → CodexChatWindow.ToggleDesignFlow → owned split container',None,'source-mapped-host-unverified','Plugin owns split/chrome only. Official DES internal UI and actual coexistence performance remain unverified.'),
 'image-preview':('Reference double click → host ImagePreviewWindow; +/−/fit/100% are textual zoom controls',None,'source-mapped-host-unverified','Uniform 32px controls/accessibility in owned native preview; actual Photoshop coexistence and foreground behavior not tested this round.'),
}
evidence_root=APP118/'test-results/ios-preview'
prior_root=ROOT/'test-results/acceptance-20261201-163926/followup/AI-Fill-0.3.117-Windows-x64-3591e206def4/AI-Fill/test-results/ios-preview'
prior_package=ROOT/'dist/AI-Fill-0.3.117-Windows-x64.zip'
prior_sha=hashlib.sha256(prior_package.read_bytes()).hexdigest()
prior_images={
 'taskbar-options':'controls-quantity','options-size':'controls-resolution','options-color':'controls-color-preset',
 'taskbar-skills':'controls-skills','settings-connections':'surface-settings-0',
 'settings-detail-dreamina':'surface-provider-dreamina','settings-detail-libtv':'surface-provider-libtv',
 'settings-detail-api':'surface-provider-cloud','settings-detail-flowith':'surface-provider-flowith',
 'settings-save':'settings-save-row','settings-updates':'settings-update-groups','settings-release-notes':'updates-release-notes',
 'settings-advanced':'settings-advanced-home','settings-parameters':'settings-parameters','settings-diagnostics':'settings-diagnostics',
 'chat-history-menu':'surface-chat-history','chat-rename':'surface-chat-rename','chat-trash':'surface-chat-trash',
 'chat-delete-confirm':'surface-chat-delete-confirm','chat-skills':'surface-chat-skills-light',
 'chat-skills-manage':'surface-chat-skills-manage','chat-reasoning':'surface-chat-effort','chat-model':'surface-chat-model',
 'chat-codex-path':'surface-chat-path','settings-directory-dialog':'surface-directory',
 'settings-protocol':'surface-provider-cloud-dropdown',
 'settings-color':'controls-color-preset','chat-connection':'surface-chat-path',
 'settings-des-canvas':'surface-provider-dreamina-dropdown',
}
remaining_images={
 'taskbar-mentions':'remaining-taskbar-mentions','chat-empty':'remaining-chat-empty-attachments',
 'chat-mentions':'remaining-chat-mentions','chat-loading':'remaining-chat-loading','chat-error':'remaining-chat-error',
 'settings-jobs-dreamina':'remaining-dreamina-jobs','settings-jobs-libtv':'remaining-libtv-jobs',
 'settings-jobs-flowith':'remaining-flowith-jobs','settings-flowith-ratio':'remaining-flowith-flowith-aspect',
 'settings-flowith-size':'remaining-flowith-flowith-size','settings-des-ratio':'remaining-dreamina-des-aspect'
}
routes=[]
for old in prior['routes']:
    route=dict(old)
    route['independentReviewStatus']=route.pop('status')
    route['prototypeRoute']=route['route']
    route['productionEntry']=route.get('currentImplementation','')
    route['candidateStatus']='inherited-review-evidence'
    route['hostVerification']='pending'
    route['evidence']=[]
    route['evidencePackages']=[]
    pattern=prior_images.get(route['route'])
    if pattern:
        route['evidence']=[str(p) for p in sorted(prior_root.glob(pattern+'*.png'))]
        if route['evidence']:route['evidencePackages'].append({'version':'0.3.117','sha256':prior_sha,'scope':'Inherited independent isolated screenshots; not a new 119 run.'})
    pattern=remaining_images.get(route['route'])
    if pattern:
        # Remaining-surface checks were run separately; preserve their actual
        # paths rather than pretending they were rendered from this candidate.
        found=sorted((ROOT/'test-results/acceptance-20261201-163926').rglob(pattern+'*.png'))
        # The most recent remaining-state captures are from frozen 116, not
        # 117. Keep that provenance; do not relabel old images as a new run.
        found=[p for p in found if '0.3.116-Windows-x64-dde48206af08' in str(p)]
        route['evidence'].extend(str(p) for p in found)
        if found:
            route['evidencePackages'].append({'version':'0.3.116','sha256':'dde48206af08c688d62ea0c663c8a82a86ba30c48ec6135c1fb202db95912b79','scope':'Inherited remaining-state replay, not a new 119 run.'})
            route['candidateNote']='Inherited runtime-state replay; images carry their original paths/version. Not Photoshop runtime acceptance.'
    if route['route'] in changes:
        entry,image,state,note=changes[route['route']]
        route.update(productionEntry=entry,candidateStatus=state,candidateNote=note)
        if image:
            image=(APP/'test-results/ios-preview'/image) if route['route']=='settings-des-path' else evidence_root/image
            assert image.is_file(),image
            route['evidence'].append(str(image))
            route['evidencePackages'].append({'version':record['version'] if route['route']=='settings-des-path' else '0.3.118','sha256':record['sha256'] if route['route']=='settings-des-path' else evidence118['sha256'],'scope':'Isolated production assets, not Photoshop.'})
    if route['route']=='taskbar-mode':
        route['evidence'].extend(str(p) for p in sorted((APP/'test-results/ios-preview').glob('mode-symbols-*.png')))
    if route['route']=='taskbar-references':
        route['evidence'].extend(str(p) for p in sorted((APP/'test-results/ios-preview').glob('reference-manager-single-at-*.png')))
    if route['route']=='settings-free-capabilities':
        free_root=ROOT/'test-results/acceptance-20261201-163926/followup/AI-Fill-0.3.113-Windows-x64-a43c6998b219/AI-Fill/test-results/ios-preview'
        route['evidence']=[str(p) for p in sorted(free_root.glob('free-*.png'))]
        route['candidateNote']='Inherited independent free-mode checks from 113. Eligibility remains account/model/mode/count dependent and rechecked before submission. No new live generation.'
    if route['route'] in ('options-ratio','settings-des-ratio','settings-flowith-size','settings-flowith-ratio','settings-des-canvas'):
        route['requiredState']='Options are constrained by the current real model/canvas capabilities; disabled states are not treated as an exercised selectable branch.'
    if route['route']=='chat-connection':
        route['candidateNote']='Connection container is visible behind the path dialog in inherited evidence; no standalone 119 connection screenshot or real reconnection claimed.'
    route['approvedReference']=prior['approvedSource']+' :: '+route['route']
    if route['route'].startswith('properties-'):
        route['productionSourceFiles']=['uxp/index.html','uxp/panel.js','uxp/controller.js']
    elif route['route'].startswith('chat-'):
        route['productionSourceFiles']=['web/chat.html','web/chat.js','web/reference-manager.js','design/ios27/interface.css']
    elif route['route']=='des-shell':
        route['productionSourceFiles']=['host/CodexChatDesignFlow.cs','web/chat.js']
    elif route['route']=='image-preview':
        route['productionSourceFiles']=['host/ImagePreviewWindow.cs','uxp/panel.js']
    else:
        route['productionSourceFiles']=['web/index.html','web/app.js','web/design-system.js','design/ios27/interface.js','design/ios27/interface.css']
    assert all((ROOT/p).is_file() for p in route['productionSourceFiles']),route['route']
    route['visualAcceptance']='pending independent/user review unless explicitly stated in independentReviewStatus'
    routes.append(route)
assert len(routes)==55 and len({r['route'] for r in routes})==55
with zipfile.ZipFile(ROOT/'dist/AI-Fill-0.3.117-Windows-x64.zip') as a,zipfile.ZipFile(record['package']) as b:
    unchanged=[];changed=[]
    for name in b.namelist():
        if name.startswith('AI-Fill/web/') and name in a.namelist():
            (unchanged if a.read(name)==b.read(name) else changed).append(name)
result={'candidate':record,'approvedSource':prior['approvedSource'],'scope':'Production-entry correspondence, inherited independent evidence and this candidate isolated checks; not final visual approval or PS host acceptance.',
 'routes':routes,'unchangedWebResourcesSince117':unchanged,'changedWebResourcesSince117':changed,
 'newEvidenceLogs':[str(ROOT/'test-results/interactions-118/interactions.log'),str(ROOT/'test-results/interactions-118/properties/packaged-properties.log'),str(ROOT/'test-results/interactions-119/menu-management-visual.log'),str(ROOT/'test-results/interactions-119/des-path.log')],
 'remainingBoundaries':['Reviewer visual confirmation across inherited pages','Flowith login not executed; its official external authorization cannot be restyled by the plugin','Real DES coexistence, Photoshop UXP, foreground focus, motion and return placement not validated','System file pickers remain Windows-native after the plugin-owned path dialogs','No cloud async remote recovery exists; old DES API route is explicitly not applicable','Current installation intentionally unchanged at 0.3.110']}
with zipfile.ZipFile(APP118/'AI-Fill-Properties.ccx') as a,zipfile.ZipFile(APP/'AI-Fill-Properties.ccx') as b:
    differences=[name for name in b.namelist() if name not in a.namelist() or a.read(name)!=b.read(name)]
    assert differences==['manifest.json'],differences
    result['ccxEvidenceReuse']={'from':evidence118['sha256'],'changedFiles':differences,'note':'Exact production CCX renderer/controller/styles unchanged. Isolated empty/single/multiple/full-preview evidence inherited; PS UXP runtime is still pending.'}
result['routeCount']=len(routes)
result['allRoutesPassed']=False
result['noScreenshotEvidence']=[r['route'] for r in routes if not r['evidence']]
target=APP.parent/'route-map.json'
target.write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
print(target)
from collections import Counter
print(json.dumps(dict(Counter(r['candidateStatus'] for r in routes)),ensure_ascii=False))
