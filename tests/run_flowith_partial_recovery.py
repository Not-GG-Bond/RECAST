"""Compiles production recovery/host with an offline mock transport only."""
from pathlib import Path
import subprocess
import sys
import uuid
sys.stdout.reconfigure(encoding='utf-8',errors='replace')

root=Path(__file__).resolve().parents[1]
out=root/'test-results/flowith-partial-0161'/('run-'+uuid.uuid4().hex[:8])
out.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(root/'.deps/webview2/lib/net462'/name) for name in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
exe=out/'FlowithPartialRecoveryTests.exe'
result=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/utf8output','/platform:x64','/main:FlowithPartialRecoveryTests','/out:'+str(exe),*['/r:'+r for r in refs],*map(str,(root/'host').glob('*.cs')),str(root/'tests/FlowithPartialRecoveryTests.cs')],capture_output=True)
(out/'compile.log').write_bytes(result.stdout+result.stderr)
if result.returncode:
    print((result.stdout+result.stderr).decode('utf8','replace'))
    sys.exit(result.returncode)
result=subprocess.run([str(exe),str(out/'profile')],capture_output=True,timeout=35)
(out/'run.log').write_bytes(result.stdout+result.stderr)
print((result.stdout+result.stderr).decode('utf8','replace'))
print(out)
result.check_returncode()
