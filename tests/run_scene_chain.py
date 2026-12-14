"""Opt-in paid PS regression. Re-capture the previous returned image for each round."""
import argparse
from pathlib import Path
import shutil
import subprocess
import uuid

from scene_comparison import compare

ROOT = Path(__file__).resolve().parents[1]
CSC = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'


def run(image, fixture, runtime):
    folder = ROOT/'test-results'/('scene-chain-'+uuid.uuid4().hex[:8])
    folder.mkdir()
    print(folder, flush=True)
    dlls = ['PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']
    for filename in [*dlls,'WebView2Loader.dll']:
        shutil.copy2(runtime/filename,folder/filename)
    refs = [str(folder/n) for n in dlls] + ['System.Windows.Forms.dll','System.Drawing.dll',
              'System.Web.Extensions.dll','System.Security.dll','System.Net.Http.dll']
    for name, cs in [('Scene','LiveSelectionSeamTests'),('Place','ScenePlacementTests')]:
        subprocess.run([CSC,'/nologo','/platform:x64','/out:'+str(folder/(name+'.exe')),
                        *['/r:'+r for r in refs],str(ROOT/'tests'/(cs+'.cs'))],check=True)
    source = image.resolve()
    for number in range(1,4):
        case = folder/f'round-{number}'
        case.mkdir()
        for name in ('meta.json','selection.json'):
            shutil.copy2(fixture/name,case/name)
        subprocess.run([str(folder/'Place.exe'),str(case),str(source),'--recapture'],check=True, timeout=90)
        subprocess.run([str(folder/'Scene.exe'),str(ROOT),str(case)],check=True,timeout=600)
        subprocess.run([str(folder/'Place.exe'),str(case),str(source)],check=True,timeout=90)
        print(number,compare(case),flush=True)
        source=case/'photoshop.png'


if __name__ == '__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('image',type=Path)
    p.add_argument('fixture',type=Path,help='Directory with the recorded rectangular selection and placement metadata')
    p.add_argument('--runtime',type=Path,default=ROOT/'dist/AI-Fill')
    args=p.parse_args()
    run(args.image,args.fixture,args.runtime)
