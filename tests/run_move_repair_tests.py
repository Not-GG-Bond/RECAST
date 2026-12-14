"""Compile the complete production host; exercise PNG/journal/request paths without PS."""
from pathlib import Path
import subprocess
root=Path(__file__).resolve().parents[1]
out=root/'test-results/move-repair-0162/logic'
out.mkdir(parents=True,exist_ok=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(root/'.deps/webview2/lib/net462'/n) for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']]
cmd=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:MoveRepairTests','/out:'+str(out/'MoveRepairTests.exe')]
r=subprocess.run(cmd+['/r:'+n for n in refs]+[str(p) for p in (root/'host').glob('*.cs')]+[str(root/'tests/MoveRepairTests.cs')],capture_output=True)
(out/'compile.log').write_bytes(r.stdout+r.stderr)
r.check_returncode()
r=subprocess.run([str(out/'MoveRepairTests.exe')],capture_output=True,timeout=60)
(out/'tests.log').write_bytes(r.stdout+r.stderr)
print((r.stdout+r.stderr).decode('utf-8',errors='replace'))
r.check_returncode()
