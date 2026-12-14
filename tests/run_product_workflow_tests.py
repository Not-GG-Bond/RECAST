"""Console-only production prompt/count checks. No host/window/PS/API launch."""
from pathlib import Path
import subprocess

root=Path(__file__).resolve().parents[1]
out=root/'test-results/product-workflow-20261211'
out.mkdir(parents=True,exist_ok=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll',
      'System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(root/'.deps/webview2/lib/net462'/name) for name in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
command=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:ProductWorkflowTests','/out:'+str(out/'ProductWorkflowTests.exe')]
result=subprocess.run(command+['/r:'+ref for ref in refs]+[str(p) for p in (root/'host').glob('*.cs')]+[str(root/'tests/ProductWorkflowTests.cs')],capture_output=True)
(out/'compile.log').write_bytes(result.stdout+result.stderr)
result.check_returncode()
result=subprocess.run([str(out/'ProductWorkflowTests.exe')],capture_output=True,timeout=20)
(out/'tests.log').write_bytes(result.stdout+result.stderr)
print((result.stdout+result.stderr).decode('utf-8',errors='replace'))
result.check_returncode()
