"""Measure packaged host idle-to-start and idle-to-finished offscreen.

No Photoshop, input injection, clipboard, installation or foreground activation.
--baseline extracts the unmodified 0.3.95 archive into a private fixture.
"""
from pathlib import Path
import argparse
import shutil
import subprocess
import uuid
import zipfile

ROOT=Path(__file__).resolve().parents[1]
CSC=Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('build',type=Path,nargs='?',default=ROOT/'dist/RECAST')
    parser.add_argument('--baseline',action='store_true')
    args=parser.parse_args()
    out=ROOT/'test-results'/('rest-baseline-' if args.baseline else 'rest-candidate-')
    out=out.with_name(out.name+uuid.uuid4().hex[:8]);out.mkdir(parents=True)
    if args.baseline:
        with zipfile.ZipFile(ROOT/'dist/AI-Fill-0.3.95-Windows-x64.zip') as z:
            for entry in z.infolist():
                if entry.is_dir():continue
                name=entry.filename.removeprefix('AI-Fill/')
                if name.startswith('Previous-Version-'):continue
                target=out/name;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(z.read(entry))
    else:
        for name in ('RECAST.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll'):
            shutil.copy2(args.build/name,out/name)
        for name in ('web','presets','updates'):
            shutil.copytree(args.build/name,out/name)
    refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll',
          *[str(out/n) for n in ('PSAIFill.exe' if args.baseline else 'RECAST.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]]
    exe=out/'TaskbarRestHostTests.exe'
    subprocess.run([str(CSC),'/nologo','/platform:x64','/out:'+str(exe),*['/r:'+r for r in refs],str(ROOT/'tests/TaskbarRestHostTests.cs')],check=True)
    result=subprocess.run([str(exe),str(out.with_name(out.name+'-profile'))],capture_output=True,timeout=70)
    (out/'host.log').write_bytes(result.stdout+result.stderr)
    print((result.stdout+result.stderr).decode('utf-8',errors='replace'),end='')
    print('Rest timing artifacts:',out)
    result.check_returncode()

if __name__=='__main__':main()
