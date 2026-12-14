"""Re-compose saved model returns in the packaged WebView and place them in Photoshop."""
import argparse
import json
import shutil
import subprocess
import uuid
from pathlib import Path

from PIL import Image, ImageChops
from scene_comparison import compare

ROOT=Path(__file__).resolve().parents[1]
CSC='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'

def run(scenes,chain):
    folder=ROOT/'test-results'/('candidate-scenes-'+uuid.uuid4().hex[:8])
    folder.mkdir()
    runtime=ROOT/'dist/AI-Fill'
    refs=['System.Windows.Forms.dll','System.Drawing.dll','System.Web.Extensions.dll','System.Security.dll','System.Net.Http.dll']
    for name in ['PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll']:
        shutil.copy2(runtime/name,folder/name)
        if name!='WebView2Loader.dll':refs.append(str(folder/name))
    for name,cs in [('Scene','LiveSelectionSeamTests'),('Place','ScenePlacementTests')]:
        subprocess.run([CSC,'/nologo','/platform:x64','/out:'+str(folder/(name+'.exe')),*['/r:'+r for r in refs],str(ROOT/'tests'/(cs+'.cs'))],check=True)
    cases=[(scenes/label,scenes/(label+'.png')) for label in ['window','tiles']]
    source=scenes/'bowl.png'
    for number in range(1,4):
        case=chain/f'round-{number}'
        cases.append((case,source))
        source=folder/case.name/'photoshop.png'
    records={}
    print(folder,flush=True)
    for fixture,source in cases:
        case=folder/fixture.name
        case.mkdir()
        for name in ['meta.json','source.png','mask.png','raw.png','preview.png']:
            if name=='preview.png' and not (fixture/name).exists():continue
            shutil.copy2(fixture/name,case/name)
        # raw.png must exist before calling the live harness so no API request is made.
        subprocess.run([str(folder/'Scene.exe'),str(ROOT),str(case)],check=True,timeout=180)
        subprocess.run([str(folder/'Place.exe'),str(case),str(source.resolve())],check=True,timeout=180)
        before=Image.open(fixture/'photoshop.png').convert('RGB')
        after=Image.open(case/'photoshop.png').convert('RGB')
        assert before.size==after.size
        records[fixture.name]={'size':after.size,'equalToVerifiedReturn':ImageChops.difference(before,after).getbbox() is None}
        if fixture.parent==chain:
            stats=compare(case)
            records[fixture.name]['RGB']=stats
            assert all(max(map(abs,s['returnMinusSource']))<=.5 for s in stats.values()),stats
        print(fixture.name,records[fixture.name]['equalToVerifiedReturn'],flush=True)
        (folder/'replay.json').write_text(json.dumps(records,ensure_ascii=False,indent=2),'utf-8')
        if not records[fixture.name]['equalToVerifiedReturn']:
            raise AssertionError('Candidate Photoshop pixels differ from the reviewed return for '+fixture.name+'. Inspect the saved images before accepting a new baseline.')
    return folder

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('scenes',type=Path,help='Folder of window, tiles and bowl Photoshop fixtures')
    p.add_argument('chain',type=Path,help='Three recorded rounds, each with the real raw return')
    args=p.parse_args()
    run(args.scenes.resolve(),args.chain.resolve())

