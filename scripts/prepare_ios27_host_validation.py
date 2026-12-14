"""Prepare review rollback and machine preflight. Never stop or install anything."""
from pathlib import Path
import ast
import hashlib
import json
import zipfile

ROOT=Path(__file__).resolve().parents[1]
REVIEW=ROOT/'build/ios27-review'
TARGET=Path(r'C:\RuanJian\PS2026\Adobe Photoshop 2026\Plug-ins\AI-Fill')
ARCHIVE=ROOT/'dist/AI-Fill-0.3.107-Windows-x64.zip'
ROLLBACK=REVIEW/'rollback-0.3.107/app'
digest=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()

with zipfile.ZipFile(ARCHIVE) as z:
    files={n.removeprefix('AI-Fill/'):z.read(n) for n in z.namelist() if not n.endswith('/')}
    assert all(not Path(n).is_absolute() and '..' not in Path(n).parts for n in files)
    assert all((TARGET/n).is_file() and digest(TARGET/n)==hashlib.sha256(data).hexdigest() for n,data in files.items()),'Current installation no longer matches the .107 rollback archive'
    for name,data in files.items():
        p=ROLLBACK/name;p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(data)

candidate=REVIEW/'app'
assert digest(candidate/'AI Fill.8li')==digest(TARGET/'AI Fill.8li'),'Native launcher differs: PS must not be hot-updated'
with zipfile.ZipFile(candidate/'AI-Fill-Properties.ccx') as z:
    new_panel=json.loads(z.read('manifest.json'))['version']
with zipfile.ZipFile(ROLLBACK/'AI-Fill-Properties.ccx') as z:
    old_panel=json.loads(z.read('manifest.json'))['version']

# Prepare, but NEVER import/run, the previously used idle-host-only lifecycle.
# No generic Restore-Previous.ps1: it force-stops the host and has no .107 entry.
template=(ROOT/'build/install_designflow_03107_background.py').read_text('utf-8')
template=template.replace("SOURCE=ROOT/'dist/AI-Fill'; PACKAGE=ROOT/'dist/AI-Fill-0.3.107-Windows-x64.zip'", "SOURCE=ROOT/'build/ios27-review/rollback-0.3.107/app'; PACKAGE=ROOT/'dist/AI-Fill-0.3.107-Windows-x64.zip'")
template=template.replace("'designflow-03107-install-'", "'ios27-review-rollback-03107-'")
template=template.replace("record['healthBefore']['version']=='0.3.106'", "record['healthBefore']['version']=='0.3.108'")
template=template.replace("assert record['serviceHealthBefore']['pid']==broker0['ProcessId'] and record['serviceHealthBefore']['version']=='0.3.106'", "assert record['serviceHealthBefore']['pid']==broker0['ProcessId']")
template=template.replace("rollback,changed=deploy(stage,TARGET,ROOT/'build',PROFILE);record['pluginBackup']=str(rollback)", '''rollback,changed=deploy(stage,TARGET,ROOT/'build',PROFILE);record['pluginBackup']=str(rollback)
    # Revert the Adobe component too; copying a CCX cannot downgrade registration.
    installer=Path(os.environ['CommonProgramFiles'])/'Adobe/Adobe Desktop Common/RemoteComponents/UPI/UnifiedPluginInstallerAgent/UnifiedPluginInstallerAgent.exe'
    assert installer.is_file(),'Adobe installer unavailable; panel registration requires attention'
    panel_info=Path(os.environ['CommonProgramFiles'])/'Adobe/UXP/PluginsInfo/v1/PS.json'
    registered=json.loads(panel_info.read_text('utf-8-sig')).get('plugins',[])
    entry=next((p for p in registered if p.get('pluginId')=='com.local.psaifill.properties'),None)
    if entry and entry.get('versionString')!='0.3.93':
        subprocess.run([str(installer),'/remove','AI Fill 属性'],creationflags=subprocess.CREATE_NO_WINDOW,capture_output=True,timeout=60,check=True)
    subprocess.run([str(installer),'/install',str(TARGET/'AI-Fill-Properties.ccx')],creationflags=subprocess.CREATE_NO_WINDOW,capture_output=True,timeout=60,check=True)
    registered=json.loads(panel_info.read_text('utf-8-sig')).get('plugins',[])
    assert any(p.get('pluginId')=='com.local.psaifill.properties' and p.get('versionString')=='0.3.93' and p.get('status')=='enabled' for p in registered),'Old panel registration not verified'
    record['panelRegistration']='0.3.93; Photoshop runtime reload still needs verification' ''')
# Adobe registration failure must not leave the successfully restored host off.
panel_start=template.index('    # Revert the Adobe component too;')
panel_end=template.index('    before_log=',panel_start)
panel_code=template[panel_start:panel_end]
template=template[:panel_start]+'    try:\n'+''.join('    '+line+'\n' for line in panel_code.splitlines())+'''    except Exception as panel_error:
        record['panelRegistrationError']=str(panel_error)
        record['panelRegistration']='pending; restored host will still be started'
'''+template[panel_end:]
template=template.replace("record.update(status='loaded',changedFiles=changed", "record.update(status='loaded-panel-registration-pending' if 'panelRegistrationError' in record else 'loaded',changedFiles=changed")
# Keep this a deliberate execution entry. Preparation/compilation cannot deploy.
guard='''import sys
if __name__ != '__main__' or sys.argv[1:] != ['--apply']:
    raise SystemExit('Prepared rollback only. Execute with --apply only after installation/test authorization; closes idle AI Fill host, never Photoshop.')
'''
entry=ROOT/'build/rollback_ios27_review_to_03107_background.py'
source=guard+template
ast.parse(source);entry.write_text(source,'utf-8')
record={
 'candidateVersion':'0.3.108','candidatePackage':str(REVIEW/'AI-Fill-0.3.108-review-Windows-x64.zip'),
 'rollbackVersion':'0.3.107','rollbackPackage':str(ARCHIVE),'rollbackPackageSha256':digest(ARCHIVE),
 'rollbackFilesVerifiedAgainstInstallation':len(files),'rollbackEntry':str(entry),
 'rollbackExecution':'python -X utf8 build/rollback_ios27_review_to_03107_background.py --apply',
 'rollbackEntryValidation':'Python syntax/guard checked only; no rollback executed',
 'nativeLauncherIdentical':True,'panelVersionBefore':old_panel,'panelVersionCandidate':new_panel,
 'stopsOnly':'Idle installed PSAIFill.exe UI thread via WM_QUIT; no force kill',
 'untouchedProcesses':['Photoshop.exe','independent Flowith account service'],
 'actualHostPending':['authorized host replacement/reload','real settings migration and route verification','UXP registered and actually loaded build','foreground focus/input/menus/drag/resize','real DES page coexistence','no-generation fixture placement with continuous foreground observation'],
 'deployed':False,
}
(REVIEW/'host-validation-preflight.json').write_text(json.dumps(record,ensure_ascii=False,indent=2),'utf-8')
print(json.dumps(record,ensure_ascii=False,indent=2))
