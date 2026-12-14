"""Run the existing release regressions against the contents of a built candidate."""
import hashlib
import json
import shutil
import subprocess
import sys
import zipfile
from datetime import datetime,timezone
from pathlib import Path

ROOT=Path(__file__).resolve().parents[1]
CHECKS={
    'flowith-channel':['run_flowith_tests.py'],
    'flowith-ui':['run_flowith_ui_review.py'],
    'smart-recovery':['run_smart_outpaint_review.py'],
    'existing':['run_tests.py','--background'],
    'crop-selection':['run_tests.py','selection-transition'],
    'capture-cycle':['run_tests.py','generation-capture-packaged'],
    'preset-table':['../scripts/check_color_table.py'],
    'preset-assets':['../scripts/check_color_table.py','--offline'],
    'idle-properties':['run_tests.py','properties'],
    'outpaint':['run_tests.py','outpaint-context'],
    'scene-returns':['replay_scene_review.py','test-results/0392','test-results/scene-chain-bb8bca42'],
    'recorded-returns':['offline_scene_review.py'],
    'foreground-legacy':['run_screen_switch_tests.py'],
    'foreground-single':['run_screen_switch_tests.py','--observe','--target','--single'],
    'foreground-batch':['run_screen_switch_tests.py','--observe','--target'],
    'other-document':['run_screen_switch_tests.py','--observe'],
    'detached-target':['run_screen_switch_tests.py','--observe','--target','--floating'],
    'detached-working':['run_screen_switch_tests.py','--observe','--floating'],
    'motion':['run_theme_tests.py'],
    'rest-latency':['run_taskbar_rest_tests.py'],
    'deployment-transactions':['test_deployment_transactions.py'],
    'taskbar-material':['run_taskbar_material_review.py'],
    'clipboard-payload':['run_canvas_clipboard_tests.py'],
    'clipboard':['run_canvas_clipboard_tests.py','--windows'],
    'clipboard-entrypoints':['run_clipboard_entry_tests.py'],
}
REVIEWS=('outpaint-scenes','rectangle-input','return-display','background-color','glass-motion',
         'chat-first-text','selection-geometry','clipboard-entrypoints','clipboard-feishu','clipboard-wechat')
BACKGROUND_CHECKS=('flowith-channel','flowith-ui','smart-recovery','existing','preset-assets','outpaint','motion','rest-latency','taskbar-material','deployment-transactions','clipboard-payload','recorded-returns')

def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream,'sha256').hexdigest()

def inventory(archive):
    with zipfile.ZipFile(archive) as package:
        members={}
        for item in package.infolist():
            if item.is_dir():continue
            if not item.filename.startswith('AI-Fill/'):
                raise ValueError('Unexpected package root: '+item.filename)
            key=item.filename[len('AI-Fill/'):]
            if key in members:raise ValueError('Duplicate package member: '+key)
            with package.open(item) as stream:
                members[key]=hashlib.file_digest(stream,'sha256').hexdigest()
    return members

def verify_release(version,files):
    from prepare_update import release_path
    archive=ROOT/f'dist/AI-Fill-{version}-Windows-x64.zip'
    folder=ROOT/'test-results/candidates'/digest(archive)
    audited=inventory(archive)
    if {name:value for name,value in audited.items() if release_path(name)}!=files:
        raise ValueError('Signing payload differs from the candidate tested in Photoshop.')
    auto=json.loads((folder/'checks.json').read_text('utf-8'))
    if auto['package']!=folder.name or set(auto['checks'])!=set(CHECKS):
        raise ValueError('Incomplete candidate regression.')
    for name,record in auto['checks'].items():
        if record['exit']!=0 or digest(folder/(name+'.log'))!=record['logSha256']:
            raise ValueError('Failed or changed regression: '+name)
    review=json.loads((folder/'front-panel.json').read_text('utf-8'))
    if review['package']!=folder.name:raise ValueError('Photoshop review used a different package.')
    if review.get('loadedVersion')!=version:raise ValueError('Actual Photoshop loaded version has not been verified for this candidate.')
    for name in REVIEWS:
        entry=review['items'].get(name,{})
        if entry.get('status')!='passed' or not entry.get('evidence'):
            raise ValueError('Outstanding Photoshop acceptance item: '+name)
        for file,checksum in entry['evidence'].items():
            if digest(Path(file))!=checksum:raise ValueError('Evidence differs: '+file)

def run(version,retry_failed=False,background_only=False):
    archive=ROOT/f'dist/AI-Fill-{version}-Windows-x64.zip'
    files=inventory(archive)
    def check_dist():
        actual={p.relative_to(ROOT/'dist/AI-Fill').as_posix() for p in (ROOT/'dist/AI-Fill').rglob('*') if p.is_file()}
        if set(files)!=actual:
            raise ValueError('Candidate ZIP inventory differs from the distribution folder.')
        for name,sha in files.items():
            if digest(ROOT/'dist/AI-Fill'/name)!=sha:raise ValueError('Rebuild or restore tested files: '+name)
        for source in (ROOT/'web').rglob('*'):
            if source.is_file() and files.get('web/'+source.relative_to(ROOT/'web').as_posix())!=digest(source):
                raise ValueError('Source-based test would exercise a different web asset: '+str(source))
    check_dist()
    sha=digest(archive)
    folder=ROOT/'test-results/candidates'/sha
    if background_only:folder=folder/'background'
    folder.mkdir(parents=True,exist_ok=True)
    report={'package':sha,'version':version,'started':datetime.now(timezone.utc).isoformat(),'checks':{}}
    selected={name:CHECKS[name] for name in BACKGROUND_CHECKS} if background_only else CHECKS
    if retry_failed:
        report=json.loads((folder/'checks.json').read_text('utf-8'))
        if report['package']!=sha or set(report['checks'])!=set(CHECKS):
            raise ValueError('A complete run for this candidate is required before retry.')
        for name,entry in report['checks'].items():
            if digest(folder/(name+'.log'))!=entry['logSha256']:
                raise ValueError('Existing result changed: '+name)
        selected={name:spec for name,spec in CHECKS.items() if report['checks'][name]['exit']}
        if not selected:return 0
        attempt=folder/'attempts'/datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ')
        attempt.mkdir(parents=True)
        shutil.copy2(folder/'checks.json',attempt/'checks.json')
        for name in selected:shutil.copy2(folder/(name+'.log'),attempt/(name+'.log'))
    def save(): (folder/'checks.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
    save()
    for name,(script,*args) in selected.items():
        path=folder/(name+'.log')
        print(name,flush=True)
        with path.open('wb') as log:
            result=subprocess.run([sys.executable,'-X','utf8',str(ROOT/'tests'/script),*args],cwd=ROOT,stdout=log,stderr=subprocess.STDOUT)
        report['checks'][name]={'exit':result.returncode,'logSha256':digest(path)}
        save()
    check_dist()
    review=folder/'front-panel.json'
    if not review.exists():
        review.write_text(json.dumps({'package':sha,'loadedVersion':None,'scope':'offline-only' if background_only else 'full','items':{k:{'status':'pending','evidence':{}} for k in REVIEWS}},indent=2),encoding='utf-8')
    print(folder,flush=True)
    if any(entry['exit'] for entry in report['checks'].values()):
        return 1
    print('Automated checks complete. Photoshop acceptance is recorded independently before signing.',flush=True)
    return 0

if __name__=='__main__':
    import argparse
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('version')
    parser.add_argument('--retry-failed',action='store_true',help='Preserve the failed evidence and repeat failed checks against the same ZIP')
    parser.add_argument('--background-only',action='store_true',help='Offline/offscreen checks only; no Photoshop automation, native clipboard access, foreground activation or installation')
    options=parser.parse_args()
    if options.background_only and options.retry_failed:parser.error('Use a fresh background-only run; retry-failed belongs to the full candidate suite.')
    sys.exit(run(options.version,options.retry_failed,options.background_only))
