"""Selection/expansion masks through the real WebView bridge; no Photoshop or paid API."""
from pathlib import Path
import shutil
import subprocess
import uuid
import sys

root=Path(__file__).resolve().parents[1]
out=root/'test-results'/('selection-transition-'+uuid.uuid4().hex[:8])
out.mkdir()
refs=['System.dll','System.Core.dll','System.Net.Http.dll','System.Drawing.dll','System.Web.Extensions.dll','System.Windows.Forms.dll']
for name in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(root/'.deps/webview2/lib/net462'/name,out/name)
    refs.append(str(out/name))
shutil.copy2(root/'dist/AI-Fill/WebView2Loader.dll',out/'WebView2Loader.dll')
csc=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64']
sources=['host/ApiClient.cs','host/ModelCatalog.cs','host/GenerationPlan.cs','host/PsdSelectionMask.cs','tests/WebViewPatchTests.cs']
exe=out/'WebViewPatchTests.exe'
subprocess.run(csc+['/out:'+str(exe)]+['/r:'+ref for ref in refs]+[str(root/p) for p in sources],check=True)
result=subprocess.run([str(exe),str(root),*sys.argv[1:]],capture_output=True,timeout=80)
(out/'patch.log').write_bytes(result.stdout+result.stderr)
print((result.stdout+result.stderr).decode('utf-8-sig',errors='replace'))
print('ARTIFACTS:',out)
result.check_returncode()
