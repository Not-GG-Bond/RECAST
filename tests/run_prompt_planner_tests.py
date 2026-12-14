"""Actual stdio planning protocol, model sync and cancellation; no paid service or Photoshop."""
from pathlib import Path
import shutil
import subprocess
import uuid

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / ('prompt-planner-' + uuid.uuid4().hex[:8])
out.mkdir()
shutil.copytree(root / 'presets/stainless', out / 'presets/stainless')
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Net.Http.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
        'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll', 'Microsoft.CSharp.dll']
for name in ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(root / '.deps/webview2/lib/net462' / name, out / name)
    refs.append(str(out / name))
csc = ['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64']
sources = [str(p) for p in (root / 'host').glob('*.cs')]
for name in ('FakePromptServer', 'FakeCodexServer', 'CodexPromptPlannerTests'):
    subprocess.run(csc + ['/main:' + name, '/out:' + str(out / (name + '.exe'))]
                   + ['/r:' + ref for ref in refs] + sources + [str(root / 'tests' / (name + '.cs'))], check=True)
result = subprocess.run([str(out / 'CodexPromptPlannerTests.exe'), str(out / 'profile'),
                         str(out / 'FakePromptServer.exe'), str(out / 'FakeCodexServer.exe')], capture_output=True, timeout=45)
(out / 'tests.log').write_bytes(result.stdout + result.stderr)
print((result.stdout + result.stderr).decode('utf-8-sig', errors='replace'))
print('ARTIFACTS:', out)
result.check_returncode()
