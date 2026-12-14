"""Pin file identity and actual app-server handoff; private mock, no paid API or Photoshop."""
from pathlib import Path
import shutil
import subprocess
import uuid

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / ('pinned-chat-' + uuid.uuid4().hex[:8])
out.mkdir()
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Net.Http.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
        'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll', 'Microsoft.CSharp.dll']
for name in ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(root / '.deps/webview2/lib/net462' / name, out / name)
    refs.append(str(out / name))
csc = ['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64']
sources = [str(p) for p in (root / 'host').glob('*.cs')]
for name in ('FakeCodexServer', 'PinnedChatReferenceTests'):
    subprocess.run(csc + ['/main:' + name, '/out:' + str(out / (name + '.exe'))]
                   + ['/r:' + ref for ref in refs] + sources + [str(root / 'tests' / (name + '.cs'))], check=True)
result = subprocess.run([str(out / 'PinnedChatReferenceTests.exe'), str(out / 'profile'),
                         str(out / 'FakeCodexServer.exe')], capture_output=True, timeout=45)
(out / 'tests.log').write_bytes(result.stdout + result.stderr)
print((result.stdout + result.stderr).decode('utf-8-sig', errors='replace'))
print('ARTIFACTS:', out)
result.check_returncode()
