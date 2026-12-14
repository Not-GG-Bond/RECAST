"""Compile all production host sources; exercise only unsubmitted retry boundaries."""
from pathlib import Path
import json, hashlib, subprocess, uuid
root=Path(__file__).resolve().parents[1]
out=root/'test-results/move-prepared-retry-0171'/('logic-'+uuid.uuid4().hex[:8]);out.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(root/'.deps/webview2/lib/net462'/n) for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']]
sources=list((root/'host').glob('*.cs'))+[root/'tests/MoveRepairPreparedRetryTests.cs']
cmd=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:MoveRepairPreparedRetryTests','/out:'+str(out/'MoveRepairPreparedRetryTests.exe')]
r=subprocess.run(cmd+['/r:'+n for n in refs]+[str(p) for p in sources],capture_output=True)
(out/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(out/'MoveRepairPreparedRetryTests.exe')],capture_output=True,timeout=30)
(out/'checks.log').write_bytes(r.stdout+r.stderr)
(out/'inputs.json').write_text(json.dumps({str(p.relative_to(root)):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources},indent=2),'utf8')
print((r.stdout+r.stderr).decode('utf8',errors='replace'));print(out);r.check_returncode()
