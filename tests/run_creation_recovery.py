"""Compile all production host sources; exercise only unsubmitted retry boundaries."""
from pathlib import Path
import json, hashlib, subprocess, uuid, shutil
root=Path(__file__).resolve().parents[1]
out=root/'test-results/creation-recovery-0172'/('logic-'+uuid.uuid4().hex[:8]);out.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(root/'.deps/webview2/lib/net462'/n) for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']]
sources=list((root/'host').glob('*.cs'))+[root/'tests/CreationRecoveryTests.cs']
cmd=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:CreationRecoveryTests','/out:'+str(out/'CreationRecoveryTests.exe')]
r=subprocess.run(cmd+['/r:'+n for n in refs]+[str(p) for p in sources],capture_output=True)
(out/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']:
    shutil.copy2(root/'.deps/webview2/lib/net462'/n,out/n)
r=subprocess.run([str(out/'CreationRecoveryTests.exe'),str(out/'isolated-profile')],capture_output=True,timeout=30)
(out/'checks.log').write_bytes(r.stdout+r.stderr)
(out/'inputs.json').write_text(json.dumps({str(p.relative_to(root)):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources},indent=2),'utf8')
print((r.stdout+r.stderr).decode('utf8',errors='replace'));print(out);r.check_returncode()
