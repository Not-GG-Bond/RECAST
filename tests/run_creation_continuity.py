"""Private fake stdio only; no Photoshop, production profile or network."""
from pathlib import Path
import shutil
import subprocess
import uuid

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / 'repair-20261210-r2' / ('continuity-' + uuid.uuid4().hex[:8])
out.mkdir(parents=True)
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Net.Http.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
        'Microsoft.CSharp.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll']
for name in ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll'):
    p = root / '.deps/webview2/lib/net462' / name
    shutil.copy2(p, out / name)
    refs.append(str(p))
print('ARTIFACTS:', out, flush=True)
for name in ('FakeCreationPlannerServer', 'CreationContinuityTests'):
    cmd = ['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64',
           '/main:' + name, '/out:' + str(out / (name + '.exe')), *['/r:' + r for r in refs],
           *map(str, (root / 'host').glob('*.cs')), str(root / 'tests' / (name + '.cs'))]
    r = subprocess.run(cmd, capture_output=True)
    (out / (name + '-compile.log')).write_bytes(r.stdout + r.stderr)
    if r.returncode:
        print((r.stdout + r.stderr).decode('utf-8', 'replace'))
        r.check_returncode()
r = subprocess.run([str(out / 'CreationContinuityTests.exe'), str(out / 'profile'),
                    str(out / 'FakeCreationPlannerServer.exe')], capture_output=True, timeout=40)
(out / 'tests.log').write_bytes(r.stdout + r.stderr)
print((r.stdout + r.stderr).decode('utf-8-sig', 'replace'))
r.check_returncode()
