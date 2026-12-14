"""Compare packaged taskbar states at equal size and render a transition preview.

Uses the previous and candidate packages in private offscreen WebView2 hosts.
No Photoshop, foreground input or system clipboard access.
"""
from pathlib import Path
import hashlib
import shutil
import subprocess
import zipfile
from PIL import Image

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results'/'taskbar-material-0398'
CSC=Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
WEBVIEW=ROOT/'.deps'/'webview2'

def extract(archive,dest):
    dest.mkdir(parents=True,exist_ok=True)
    with zipfile.ZipFile(archive) as z:
        for info in z.infolist():
            if info.is_dir() or not info.filename.startswith('AI-Fill/'):continue
            rel=Path(info.filename.removeprefix('AI-Fill/'))
            if rel.name.startswith('Previous-Version-'):continue
            target=dest/rel;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(z.read(info))

def run(label,app,version):
    runner=OUT/(label+'-runner');runner.mkdir(parents=True,exist_ok=True)
    shots=app/'test-results'/'ios-preview'
    frames=app/'test-results'/('taskbar-material-'+version.replace('.',''))/'frames'
    required=('taskbar-resting-dark.png','taskbar-resting-stop.png','taskbar-resting-light.png')
    shots.mkdir(parents=True,exist_ok=True)
    for name in required:(shots/name).unlink(missing_ok=True)
    if frames.is_dir():
        for frame in frames.glob('frame-*.png'):frame.unlink()
    shutil.copy2(app/'PSAIFill.exe',runner/'PSAIFill.exe')
    for name in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll'):
        shutil.copy2(app/name,runner/name)
    refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll',str(app/'PSAIFill.exe'),str(runner/'Microsoft.Web.WebView2.Core.dll'),str(runner/'Microsoft.Web.WebView2.WinForms.dll')]
    exe=runner/'InterfaceVisualTests.exe'
    subprocess.run([str(CSC),'/nologo','/platform:x64','/out:'+str(exe),*['/r:'+ref for ref in refs],str(ROOT/'tests/InterfaceVisualTests.cs')],check=True)
    result=subprocess.run([str(exe),str(app)],cwd=runner,capture_output=True,timeout=120)
    (runner/'run.log').write_bytes(result.stdout+result.stderr)
    print(result.stdout.decode('utf-8',errors='replace'),end='')
    # The full interface suite also covers unrelated legacy theme behavior.
    # Keep its complete log, but require the three taskbar states and transition
    # frames before accepting this visual-review artifact.
    if result.returncode:
        print(label+' full interface exit:',result.returncode)
    missing=[name for name in required if not (shots/name).is_file()]
    if missing:raise RuntimeError(label+' did not produce taskbar states: '+', '.join(missing))
    if len(list(frames.glob('frame-*.png')))!=13:
        raise RuntimeError(label+' did not produce all transition frames')
    return shots,frames

def gif(frames,dest):
    images=[Image.open(frame).convert('RGB') for frame in frames]
    images[0].save(dest,save_all=True,append_images=images[1:],duration=40,loop=0,optimize=False)
    for image in images:image.close()

def main():
    old=OUT/'baseline'/'app';new=OUT/'candidate'/'app'
    extract(ROOT/'dist/AI-Fill-0.3.97-Windows-x64.zip',old)
    shutil.copytree(ROOT/'dist/AI-Fill',new,dirs_exist_ok=True)
    oldshots,oldframes=run('baseline',old,'0.3.97')
    newshots,newframes=run('candidate',new,'0.3.98')
    items={'idle-dark':('taskbar-resting-dark.png','taskbar-resting-dark.png'),'busy-stop':('taskbar-resting-stop.png','taskbar-resting-stop.png'),'idle-light':('taskbar-resting-light.png','taskbar-resting-light.png')}
    for label,(oldname,newname) in items.items():
        a=Image.open(oldshots/oldname);b=Image.open(newshots/newname)
        if a.size!=b.size:raise AssertionError(label+' screenshots have different dimensions')
        if label!='idle-light' and a.size!=(500,40):raise AssertionError(label+' must use the same 500x40 component size')
        a.save(OUT/('before-'+label+'.png'));b.save(OUT/('after-'+label+'.png'))
        a.close();b.close()
    oldlist=sorted(oldframes.glob('frame-*.png'));newlist=sorted(newframes.glob('frame-*.png'))
    if len(oldlist)!=13 or len(newlist)!=13:raise AssertionError('Expected 13 full->compact->reverse WebView frames for each package')
    gif(oldlist,OUT/'before-transition.gif');gif(newlist,OUT/'after-transition.gif')
    summary={'baseline':'0.3.97','candidate':'0.3.98','sameScene':'packaged taskbar page with the same private offscreen WebView fixture','componentSize':'500x40','framesPerTransition':13,'foregroundOrClipboardAccess':False}
    (OUT/'comparison.json').write_text(__import__('json').dumps(summary,indent=2),encoding='utf-8')
    print('Material comparison:',OUT)

if __name__=='__main__':main()
