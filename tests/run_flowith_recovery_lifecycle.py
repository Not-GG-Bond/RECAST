"""Production FlowithJobs with an offline transport; never invokes PS or the account broker."""
from pathlib import Path
import subprocess
import sys
import uuid

root=Path(__file__).resolve().parents[1]
out=root/'test-results/flowith-recovery-0160'/('run-'+uuid.uuid4().hex[:8])
out.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(root/'.deps/webview2/lib/net462'/name) for name in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
exe=out/'FlowithRecoveryLifecycleTests.exe'
sources=list((root/'host').glob('*.cs'))
if len(sys.argv)>1 and sys.argv[1]=='--baseline':
    sources=[root/'test-results/flowith-recovery-0160/before/host/FlowithJobs.cs' if p.name=='FlowithJobs.cs' else p for p in sources]
result=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:FlowithRecoveryLifecycleTests','/out:'+str(exe),*['/r:'+r for r in refs],*map(str,sources),str(root/'tests/FlowithRecoveryLifecycleTests.cs')],capture_output=True)
(out/'compile.log').write_bytes(result.stdout+result.stderr)
result.check_returncode()
result=subprocess.run([str(exe),str(out/'profile')],capture_output=True,timeout=45)
(out/'run.log').write_bytes(result.stdout+result.stderr)
print((result.stdout+result.stderr).decode('utf8','replace'))
print(out)
result.check_returncode()
