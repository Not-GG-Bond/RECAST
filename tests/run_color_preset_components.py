"""Component evidence using a synthetic document and the production PS script gate.

No generation API, CUA, keyboard or mouse automation is used. --compile-only
prepares the isolated harness without touching a running Photoshop session.
"""
from pathlib import Path
import argparse
import shutil
import subprocess
import uuid

ROOT=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('--compile-only',action='store_true')
parser.add_argument('--runtime',type=Path,default=ROOT/'dist/AI-Fill')
args=parser.parse_args()
OUT=ROOT/'test-results'/('color-components-'+uuid.uuid4().hex[:8])
OUT.mkdir(parents=True)
for name in ('PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll'):
    shutil.copy2(args.runtime/name,OUT/name)
shutil.copytree(args.runtime/'presets',OUT/'presets')
EXE=OUT/'ColorPresetComponentTests.exe'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll',OUT/'PSAIFill.exe']
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(EXE)]+['/r:'+str(x) for x in refs]+[str(ROOT/'tests/ColorPresetComponentTests.cs')],check=True)
print('ARTIFACTS:',OUT,flush=True)
if args.compile_only:
    print('PASS: component harness compiled; no Photoshop or API operations performed')
else:
    with (OUT/'native.log').open('w',encoding='utf-8') as log:
        run=subprocess.run([str(EXE),str(OUT/'fixtures')],stdout=log,stderr=subprocess.STDOUT,timeout=120)
    print((OUT/'native.log').read_text('utf-8'),end='')
    run.check_returncode()
