"""Use a disposable document in the real Photoshop instance and an isolated UI profile."""
import json
import shutil
import subprocess
import sys
import uuid
from pathlib import Path

from PIL import Image

ROOT=Path(__file__).resolve().parents[1]
folder=ROOT/'test-results'/('clipboard-entries-'+uuid.uuid4().hex[:8])
folder.mkdir()
runtime=ROOT/'dist/AI-Fill'
for name in ['PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll']:
    shutil.copy2(runtime/name,folder/name)
for name in ['web','presets']:
    shutil.copytree(runtime/name,folder/name)
image=folder/'clipboard-entry-fixture.png'
im=Image.new('RGB',(192,128))
im.putdata([((17*x)%256,(23*y)%256,(x+y)%256) for y in range(128) for x in range(192)])
im.save(image)
exe=folder/'ClipboardEntryTests.exe'
refs=['System.Windows.Forms.dll','System.Drawing.dll','System.Core.dll','System.Web.Extensions.dll',
      *map(str,folder.glob('*.dll')),str(folder/'PSAIFill.exe')]
refs=[r for r in refs if not r.endswith('WebView2Loader.dll')]
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe),
                *['/r:'+r for r in refs],str(ROOT/'tests/ClipboardEntryTests.cs')],check=True)
def ps(js):
    command="$ErrorActionPreference='Stop'; (New-Object -ComObject Photoshop.Application).DoJavaScript('"+js.replace("'","''")+"')"
    return subprocess.check_output(['powershell','-NoProfile','-Command',command],text=True).strip()
ids=ps('var prev=app.documents.length?app.activeDocument.id:0;var doc=app.open(File('+json.dumps(image.as_posix())+'));prev+","+doc.id').split(',')
previous,opened=map(int,ids)
print(folder,flush=True)
try:
    subprocess.run([str(exe),str(folder),str(ROOT/'tests/read_installed_clipboard.py')],check=True,timeout=120)
    taskbar,chat=[json.loads((folder/(k+'.json')).read_text()) for k in ('taskbar','chat')]
    assert taskbar['pixelSha256']==chat['pixelSha256']
    assert taskbar['sequence']!=chat['sequence']
finally:
    ps(f'for(var i=app.documents.length-1;i>=0;i--)if(app.documents[i].id=={opened})app.documents[i].close(SaveOptions.DONOTSAVECHANGES);for(var i=0;i<app.documents.length;i++)if(app.documents[i].id=={previous})app.activeDocument=app.documents[i];true')

