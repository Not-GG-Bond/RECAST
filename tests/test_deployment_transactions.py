"""Exercise real file transactions on isolated copies; process commands are mocked."""
from pathlib import Path
import hashlib
import importlib.util
import json
import os
import shutil
import subprocess
import uuid
import zipfile
from unittest.mock import patch

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results'/('deployment-transactions-'+uuid.uuid4().hex[:8])
OUT.mkdir(parents=True)
assert OUT.resolve().is_relative_to((ROOT/'test-results').resolve())
# Python inherits the bundled PowerShell 7 module path. Windows PowerShell 5
# must load its own system modules, just as it does from the packaged .cmd.
PS_ENV=dict(os.environ)
PS_ENV['PSModulePath']=str(Path(os.environ['WINDIR'])/'System32/WindowsPowerShell/v1.0/Modules')
spec=importlib.util.spec_from_file_location('deploy_update',ROOT/'build/deploy_update.py')
deployment=importlib.util.module_from_spec(spec);spec.loader.exec_module(deployment)
NAMES=['settings.json','credential.bin','panel.json','chat.json','results.json','taskbar.json','interface.json','references.json']

def write(folder,name,value):
    file=folder/name;file.parent.mkdir(parents=True,exist_ok=True);file.write_bytes(value)

def state(folder):
    return {p.relative_to(folder).as_posix():p.read_bytes() for p in folder.rglob('*') if p.is_file()}

def profile(folder):
    for name in NAMES:write(folder,name,('private fixture '+name).encode())
    return state(folder)

def check(value,message):
    assert value,message
    print('PASS:',message,flush=True)

def python_case(mode):
    case=OUT/('upgrade-'+mode);source=case/'source';target=case/'AI-Fill';data=case/'profile'
    for name,contents in {'AI Fill.8li':b'native','10-old.txt':b'old','PSAIFill.exe':b'old exe','web/index.html':b'old page','user-extra.txt':b'leave alone'}.items():write(target,name,contents)
    for name,contents in {'presets/food/SKILL.md':b'retired skill','presets/food/workflow.json':b'retired workflow','presets/food/custom.md':b'user preset','presets/food/user/images.txt':b'user data'}.items():write(target,name,contents)
    for name,contents in {'AI Fill.8li':b'native','00-new.txt':b'new file','10-old.txt':b'new content','PSAIFill.exe':b'new exe','web/index.html':b'new page'}.items():write(source,name,contents)
    if mode=='obsolete-in-package':write(source,'presets/food/workflow.json',b'explicit release workflow')
    original=state(target);saved_profile=profile(data);native_mtime=(target/'AI Fill.8li').stat().st_mtime_ns
    replace=deployment.os.replace;copy=deployment.shutil.copy2;unlink=Path.unlink;count=0;backup=None
    def replacing(src,dst):
        nonlocal count
        if Path(dst).is_relative_to(target):
            count+=1
            if mode=='replace-failure' and count==3:raise OSError('injected replace failure')
        replace(src,dst)
        if mode=='final-checksum' and Path(dst)==target/'web/index.html':Path(dst).write_bytes(b'injected corrupt bytes')
    def copying(src,dst,*args,**kwargs):
        if mode=='partial-copy' and Path(src)==source/'10-old.txt' and '.update-' in Path(dst).name:
            Path(dst).write_bytes(b'partial');raise OSError('injected partial temporary copy')
        return copy(src,dst,*args,**kwargs)
    def unlinking(path,*args,**kwargs):
        if mode=='obsolete-delete-failure' and path==target/'presets/food/workflow.json':raise OSError('injected obsolete deletion failure')
        return unlink(path,*args,**kwargs)
    failure=None
    try:
        with patch.object(deployment.os,'replace',replacing),patch.object(deployment.shutil,'copy2',copying),patch.object(Path,'unlink',unlinking):backup,_=deployment.deploy(source,target,case/'backups',data)
    except (OSError,RuntimeError) as error:failure=error
    if mode in ('normal','obsolete-in-package'):
        check(failure is None and all((target/name).read_bytes()==value for name,value in state(source).items()),'upgrade installs every release file')
        check((target/'user-extra.txt').read_bytes()==original['user-extra.txt'],'upgrade preserves unrelated installed files')
        check(not (target/'presets/food/SKILL.md').exists(),'upgrade removes the retired bundled skill file')
        if mode=='normal':check(not (target/'presets/food/workflow.json').exists(),'upgrade removes the retired bundled workflow file')
        else:check((target/'presets/food/workflow.json').read_bytes()==b'explicit release workflow','upgrade retains an obsolete-listed path when the new release explicitly includes it')
        check(all((backup/name).read_bytes()==original[name] for name in ('presets/food/SKILL.md','presets/food/workflow.json')),'upgrade backs up each removed or replaced bundled food file')
    else:check(failure is not None and state(target)==original,'upgrade '+mode+' restores existing files and removes only its new files')
    check(all((target/name).read_bytes()==original[name] for name in ('presets/food/custom.md','presets/food/user/images.txt')),'upgrade '+mode+' preserves unknown files and subdirectories beside retired presets')
    check(state(data)==saved_profile,'upgrade '+mode+' preserves all eight profile files')
    check((target/'AI Fill.8li').stat().st_mtime_ns==native_mtime,'upgrade '+mode+' never rewrites the native launcher')
    check(not list(target.rglob('*.update-*')),'upgrade '+mode+' cleans only its temporary copies')

def native_case(mode):
    case=OUT/('native-'+mode);source=case/'source';target=case/'AI-Fill';data=case/'profile'
    for name,value in {'AI Fill.8li':b'previous native','PSAIFill.exe':b'previous host','user-extra.txt':b'personal file'}.items():write(target,name,value)
    for name,value in {'AI Fill.8li':b'new native','PSAIFill.exe':b'new host'}.items():write(source,name,value)
    original=state(target);saved_profile=profile(data);checks=0
    replace=deployment.os.replace
    def guard():
        nonlocal checks
        checks+=1
        if mode=='busy' or (mode=='reopened' and checks>=3):raise RuntimeError('fixture PS is running')
    def replacing(src,dst):
        if mode=='replace-failure' and Path(dst)==target/'PSAIFill.exe':raise OSError('fixture host locked')
        replace(src,dst)
    failure=None
    try:
        with patch.object(deployment,'ensure_native_update_allowed',guard),patch.object(deployment.os,'replace',replacing):
            deployment.deploy(source,target,case/'backups',data,allow_native_update=mode!='default-block')
    except (OSError,RuntimeError) as error:failure=error
    if mode=='normal':check(failure is None and (target/'AI Fill.8li').read_bytes()==b'new native' and checks>=3,'explicit closed-Photoshop transaction installs native and host with repeated process checks')
    else:check(failure is not None and state(target)==original,'native '+mode+' blocks or rolls back every previous file')
    check(state(data)==saved_profile and (target/'user-extra.txt').read_bytes()==b'personal file','native '+mode+' preserves profile and unknown plugin files')
    check(not list(target.rglob('*.update-*')),'native '+mode+' leaves no temporary file')

WRAPPER=r'''
param([string]$Restore,[string]$Target,[string]$Data,[string]$Mode,[switch]$UseNoRestart)
$ErrorActionPreference='Stop'
$env:LOCALAPPDATA=$Data
$global:mockTarget=[IO.Path]::GetFullPath($Target)
$global:mockLog=Join-Path $Data 'process.log'
$global:mockMode=$Mode
$global:mockRunning=$true
$global:mockInjected=$false
$global:mockProcess=[PSCustomObject]@{Id=999001;Path=(Join-Path $global:mockTarget 'PSAIFill.exe')}
$global:mockProcess | Add-Member ScriptMethod WaitForExit {param($timeout) Add-Content -LiteralPath $global:mockLog -Value 'wait';return $global:mockMode -ne 'wait-failure'}
function global:Get-Process {
    [CmdletBinding()]param([Parameter(Position=0)][string[]]$Name,[int[]]$Id)
    if($Name -contains 'Photoshop'){return}
    if($Name -contains 'PSAIFill'){if($global:mockRunning){return $global:mockProcess};return}
    throw 'Test blocked an unexpected process query.'
}
function global:Stop-Process {
    [CmdletBinding()]param([int[]]$Id,[switch]$Force)
    if($Id.Count -ne 1 -or $Id[0] -ne 999001){throw 'Test blocked an unexpected process stop.'}
    Add-Content -LiteralPath $global:mockLog -Value 'stop';$global:mockRunning=$false
}
function global:Start-Process {
    [CmdletBinding()]param([string]$FilePath,[string]$WorkingDirectory,[string]$WindowStyle)
    if($FilePath -ne (Join-Path $global:mockTarget 'PSAIFill.exe')){throw 'Test blocked an unexpected program launch.'}
    Add-Content -LiteralPath $global:mockLog -Value 'restart';$global:mockRunning=$true
}
function global:Copy-Item {
    [CmdletBinding()]param([string]$LiteralPath,[string]$Destination,[switch]$Force,[switch]$Recurse)
    $candidate=$LiteralPath.Contains('\previous\plugin\') -and $Destination.StartsWith(($global:mockTarget+'\'),[StringComparison]::OrdinalIgnoreCase) -and $Destination.EndsWith('\z-fail.txt')
    if($candidate -and !$global:mockInjected -and $global:mockMode -eq 'copy-failure'){
        $global:mockInjected=$true;[IO.File]::WriteAllText($Destination,'partial injected data');throw 'injected candidate copy failure'
    }
    Microsoft.PowerShell.Management\Copy-Item -LiteralPath $LiteralPath -Destination $Destination -Force:$Force -Recurse:$Recurse
    if($candidate -and !$global:mockInjected -and $global:mockMode -eq 'checksum-failure'){
        $global:mockInjected=$true;[IO.File]::WriteAllText($Destination,'injected checksum failure')
    }
}
try {
    & $Restore -Target $Target -Version '0.3.29' -SkipPanelRegistration -NoRestart:$UseNoRestart
    exit 0
} catch {Write-Output $_.Exception.Message;exit 9}
'''

def powershell_case(mode,no_restart=False,real_archive=False):
    name='restore-'+mode+('-no-restart' if no_restart else '')+('-real-archive' if real_archive else '')
    case=OUT/name;script=case/'tools'/'Restore-Previous.ps1';script.parent.mkdir(parents=True)
    shutil.copy2(ROOT/'scripts/Restore-Previous.ps1',script)
    archive=script.parent/'Previous-Version-0.3.29.zip';target=case/'AI-Fill';data=case/'local-data';saved_profile=profile(data/'PSAIFill')
    if real_archive:
        shutil.copy2(ROOT/'dist/AI-Fill/Previous-Version-0.3.29.zip',archive)
        shutil.copytree(ROOT/'dist/AI-Fill',target)
        with zipfile.ZipFile(archive) as z:expected={name:z.read('plugin/'+name) for name in json.loads(z.read('manifest.json'))}
    else:
        old={'AI Fill.8li':b'native','PSAIFill.exe':b'current exe','web/index.html':b'current page','a-existing.txt':b'old existing','z-fail.txt':b'old final','user-extra.txt':b'custom untouched'}
        expected={'AI Fill.8li':b'native','PSAIFill.exe':b'previous exe','web/index.html':b'previous page','a-existing.txt':b'previous existing','b-added.txt':b'new in previous version','z-fail.txt':b'previous final'}
        for item,value in old.items():write(target,item,value)
        with zipfile.ZipFile(archive,'w') as z:
            manifest={item:hashlib.sha256(value).hexdigest() for item,value in expected.items()}
            if mode=='archive-checksum':manifest['PSAIFill.exe']='0'*64
            z.writestr('manifest.json',json.dumps(manifest))
            for item,value in expected.items():z.writestr('plugin/'+item,value)
    original=state(target);native_mtime=(target/'AI Fill.8li').stat().st_mtime_ns
    wrapper=case/'mock-process-wrapper.ps1';wrapper.write_text(WRAPPER,encoding='utf-8-sig')
    args=['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',str(wrapper),'-Restore',str(script),'-Target',str(target),'-Data',str(data),'-Mode',mode]+(['-UseNoRestart'] if no_restart else [])
    result=subprocess.run(args,capture_output=True,timeout=35,creationflags=subprocess.CREATE_NO_WINDOW,env=PS_ENV)
    (case/'output.log').write_bytes(result.stdout+b'\n'+result.stderr)
    log=(data/'process.log').read_text(encoding='utf-8-sig').splitlines() if (data/'process.log').exists() else []
    if mode=='normal':check(result.returncode==0 and all((target/item).read_bytes()==value for item,value in expected.items()),name+' restores every archived SHA')
    else:check(result.returncode==9 and state(target)==original,name+' failure restores every original byte and removes only added files')
    check(state(data/'PSAIFill')==saved_profile or {k:v for k,v in state(data/'PSAIFill').items() if not k.startswith('version-recovery/')}==saved_profile,name+' preserves all eight user data files')
    if mode=='normal' and expected['AI Fill.8li']!=original['AI Fill.8li']:
        check((target/'AI Fill.8li').read_bytes()==expected['AI Fill.8li'],name+' restores the archived native launcher while Photoshop is closed')
        recovery=list((data/'PSAIFill/version-recovery').glob('*/before-restore/AI Fill.8li'))
        check(len(recovery)==1 and recovery[0].read_bytes()==original['AI Fill.8li'],name+' retains the newer native launcher in its recovery snapshot')
    else:check((target/'AI Fill.8li').stat().st_mtime_ns==native_mtime,name+' does not rewrite the unchanged native launcher')
    if mode=='archive-checksum':check(not log,name+' fails before any process command')
    else:
        check(log[:2]==['stop','wait'],name+' waits for the exact plugin process before file changes')
        check(log.count('restart')==(0 if no_restart else 1),name+' honors NoRestart and protects restart after failure')
    check(all(line in ('stop','wait','restart') for line in log),name+' never addresses Photoshop or Adobe')

# Every bundled version shortcut must bind successfully before touching files.
# Use a nonexistent target: this must reach the script's target guard, never
# fail at parameter validation or perform an actual restore.
import re
for shortcut in (ROOT/'dist/AI-Fill').glob('Restore-Taskbar-*.cmd'):
    version=re.search(r'-Version "([0-9.]+)"',shortcut.read_text('utf-8-sig'))
    if not version:continue
    result=subprocess.run(['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',
        str(ROOT/'dist/AI-Fill/Restore-Previous.ps1'),'-Target',str(OUT/'absent-plugin'),'-Version',version[1]],
        capture_output=True,timeout=10,creationflags=subprocess.CREATE_NO_WINDOW,env=PS_ENV)
    check(b'Target is not an AI-Fill plugin folder' in result.stderr,
          'packaged rollback shortcut accepts version '+version[1]+' and reaches the safe target guard')

for mode in ('normal','replace-failure','partial-copy','final-checksum','obsolete-delete-failure','obsolete-in-package'):python_case(mode)
for mode in ('normal','default-block','busy','reopened','replace-failure'):native_case(mode)
for mode in ('normal','copy-failure','checksum-failure','wait-failure','archive-checksum'):powershell_case(mode)
powershell_case('normal',True)
powershell_case('copy-failure',True)
powershell_case('normal',True,True)
print('PASS: isolated upgrade/rollback transactions; no real processes, Adobe registration or production profile touched.',flush=True)
print('Artifacts:',OUT)
