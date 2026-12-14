from pathlib import Path
import subprocess
import uuid

root=Path(__file__).resolve().parents[1]
out=root/'test-results'/('image-preview-'+uuid.uuid4().hex[:8]);out.mkdir()
csc='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Net.Http.dll']
for name in ('ImagePreviewTests','TaskbarSizingTests'):
    sources=['host/ApiClient.cs','host/InterfacePreferences.cs','host/ImagePreviewWindow.cs','host/PreviewButton.cs','host/TaskbarSizing.cs','tests/'+name+'.cs']
    exe=out/(name+'.exe')
    subprocess.run([csc,'/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+r for r in refs]+[str(root/s) for s in sources],check=True)
    result=subprocess.run([str(exe)],capture_output=True,timeout=25);(out/(name+'.log')).write_bytes(result.stdout+result.stderr);print(result.stdout.decode('utf-8','replace'));result.check_returncode()
print('ARTIFACTS:',out)
