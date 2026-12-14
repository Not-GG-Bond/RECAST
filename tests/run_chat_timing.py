"""Run an opt-in real chat benchmark on both packaged WebView builds."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import uuid
import zipfile

ROOT = Path(__file__).resolve().parents[1]

def measure(version, root, codex, image):
    target = root/version
    target.mkdir()
    dlls = ['Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll']
    with zipfile.ZipFile(ROOT/f'dist/AI-Fill-{version}-Windows-x64.zip') as package:
        for entry in package.namelist():
            name = entry.removeprefix('AI-Fill/')
            if entry.endswith('/') or not (name.startswith('web/') or name in ['PSAIFill.exe','WebView2Loader.dll',*dlls]):
                continue
            file = target/name
            file.parent.mkdir(exist_ok=True,parents=True)
            file.write_bytes(package.read(entry))
    probe = target/'ChatTimingProbe.exe'
    references = ['System.Core.dll','System.Windows.Forms.dll','System.Drawing.dll','System.Web.Extensions.dll']
    references.extend(str(target/name) for name in ['PSAIFill.exe',*dlls])
    subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(probe),
                    *['/r:'+ref for ref in references],str(ROOT/'tests/ChatTimingProbe.cs')],check=True)
    profile=target/'profile'
    subprocess.run([str(probe),str(profile),str(codex),str(image.resolve())],timeout=1100,check=True)
    for case in ['text','long','image']:
        data=json.loads((profile/(case+'.json')).read_text('utf-8-sig'))
        record=data['timing']
        print(version,case,'first visible body (ms)',record['painted']-record['clicked'],flush=True)

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('image',type=Path)
    parser.add_argument('versions',nargs='+')
    args=parser.parse_args()
    root=ROOT/'test-results'/('chat-timing-'+uuid.uuid4().hex[:8])
    root.mkdir()
    print(root,flush=True)
    codex=max((Path(os.environ['LOCALAPPDATA'])/'OpenAI/Codex/bin').glob('*/codex.exe'),key=lambda p:p.stat().st_mtime)
    for version in args.versions:
        measure(version,root,codex,args.image)
