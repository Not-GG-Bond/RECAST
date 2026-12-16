"""Regression for startup corruption, cancellation and chat recovery.

Builds current sources into a private fixture. No Photoshop, real Codex,
production profile, external network or generation API is accessed.
"""
from pathlib import Path
import shutil
import subprocess
import uuid
import tempfile
import time

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / ('resilience-' + uuid.uuid4().hex[:8])
out.mkdir(parents=True)
webview = root / '.deps/webview2'
for name in ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(webview / 'lib/net462' / name, out / name)
shutil.copy2(webview / 'build/native/x64/WebView2Loader.dll', out / 'WebView2Loader.dll')
csc = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Net.Http.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
        'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll', 'Microsoft.CSharp.dll']
refs += [str(out / name) for name in ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll')]
exe = out / 'HostResilienceTests.exe'
subprocess.run([csc, '/nologo', '/platform:x64', '/main:HostResilienceTests', '/out:' + str(exe)]
               + ['/r:' + ref for ref in refs] + [str(p) for p in (root / 'host').glob('*.cs')]
               + [str(root / 'tests/HostResilienceTests.cs')], check=True)
fake = out / 'FakeCodexServer.exe'
subprocess.run([csc, '/nologo', '/platform:x64', '/out:' + str(fake)]
               + ['/r:' + ref for ref in refs] + ['/r:' + str(exe)]
               + [str(root / 'tests/FakeCodexServer.cs')], check=True)
shutil.copytree(root / 'web', out / 'web')
with tempfile.TemporaryDirectory(prefix='recast-resilience-') as profiles:
    result = subprocess.run([str(exe), profiles, str(fake)], capture_output=True, timeout=60)
    # WebView2 may release the profile lock shortly after the parent exits.
    for _ in range(60):
        if not any(Path(profiles).rglob('lockfile')): break
        time.sleep(.1)
log = result.stdout + result.stderr
(out / 'tests.log').write_bytes(log)
print(log.decode('utf-8', errors='replace').replace('\r\n', '\n'), end='')
print('Resilience artifacts:', out)
result.check_returncode()
