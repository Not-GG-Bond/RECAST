"""Chat image handoff and conversation storage, private files only; no PS or API."""
from pathlib import Path
import shutil
import subprocess
import uuid

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / ('chat-transfer-history-' + uuid.uuid4().hex[:8])
out.mkdir(parents=True)
webview = root / '.deps/webview2'
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Net.Http.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
        'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll', 'Microsoft.CSharp.dll']
for name in ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(webview / 'lib/net462' / name, out / name)
    refs.append(str(out / name))
exe = out / 'ChatTransferHistoryTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64',
                '/main:ChatTransferHistoryTests', '/out:' + str(exe)] + ['/r:' + ref for ref in refs]
               + [str(p) for p in (root / 'host').glob('*.cs')]
               + [str(root / 'tests/ChatTransferHistoryTests.cs')], check=True)
result = subprocess.run([str(exe), str(out / 'profile')], capture_output=True, timeout=30)
log = result.stdout + result.stderr
(out / 'tests.log').write_bytes(log)
print(log.decode('utf-8', errors='replace'), end='')
print('Artifacts:', out)
result.check_returncode()
