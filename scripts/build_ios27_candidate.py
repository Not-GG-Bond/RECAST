"""Compile an isolated installable review candidate; never deploy or mutate dist."""
from pathlib import Path
import hashlib
import json
import shutil
import subprocess
import zipfile
import prepare_ios27_review as review

ROOT=review.ROOT
APP=review.APP
framework=Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319')
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll',
      'System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll',
      'System.IO.Compression.dll','System.IO.Compression.FileSystem.dll',
      str(APP/'Microsoft.Web.WebView2.Core.dll'),str(APP/'Microsoft.Web.WebView2.WinForms.dll')]
subprocess.run([str(framework/'csc.exe'),'/nologo','/target:winexe','/platform:x64','/optimize+',
                '/win32manifest:'+str(ROOT/'host/app.manifest'),'/out:'+str(APP/'PSAIFill.exe')]+
               ['/reference:'+r for r in refs]+[str(p) for p in (ROOT/'host').glob('*.cs')],check=True)
shutil.copytree(ROOT/'host',APP/'host',dirs_exist_ok=True)
# Runtime, presets, launcher and notices come from the installed-behaviour baseline.
for name in ['flowith-runtime','flowith-cowork','presets','updates','photoshop']:
    if (ROOT/'dist/AI-Fill'/name).exists():shutil.copytree(ROOT/'dist/AI-Fill'/name,APP/name,dirs_exist_ok=True)
for p in (ROOT/'dist/AI-Fill').iterdir():
    if p.is_file() and p.name!='PSAIFill.exe' and not p.name.startswith('Previous-Version-'):shutil.copy2(p,APP/p.name)
# Do not retain the baseline CCX copied above: its registered Adobe component
# must contain the same reviewed files and version as the candidate UXP source.
panel_files={p.relative_to(APP/'uxp').as_posix():p for p in (APP/'uxp').rglob('*') if p.is_file()}
panel_version=json.loads((APP/'uxp/manifest.json').read_text('utf-8'))['version']
assert 'PanelVersion="'+panel_version+'"' in (ROOT/'host/PanelInstaller.cs').read_text('utf-8')
with zipfile.ZipFile(APP/'AI-Fill-Properties.ccx','w',zipfile.ZIP_DEFLATED) as panel:
    for name,path in panel_files.items():panel.write(path,name)
with zipfile.ZipFile(APP/'AI-Fill-Properties.ccx') as panel:
    assert set(panel.namelist())==set(panel_files)
    assert all(panel.read(name)==path.read_bytes() for name,path in panel_files.items())
files={p.relative_to(APP).as_posix():hashlib.sha256(p.read_bytes()).hexdigest()
       for p in APP.rglob('*') if p.is_file() and 'test-results' not in p.relative_to(APP).parts}
(APP.parent/'candidate-manifest.json').write_text(json.dumps({'version':'0.3.108','reviewOnly':True,'files':files},indent=2),'utf-8')
archive=APP.parent/'AI-Fill-0.3.108-review-Windows-x64.zip'
with zipfile.ZipFile(archive,'w',zipfile.ZIP_DEFLATED) as z:
    for name in files:z.write(APP/name,'AI-Fill/'+name)
print('Candidate only, not installed:',archive)
